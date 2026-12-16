# LLDB formatters for zero-mode C#: readable strings, character spans and
# auto-property names. Loaded by launch.json (initCommands), or by hand:
#   command script import .vscode/zero_lldb.py
import lldb

MAX_CHARS = 1024


def _read_utf16(process, address, length):
    if address == 0 or length < 0:
        return None
    shown = min(length, MAX_CHARS)
    if shown == 0:
        return '""'
    error = lldb.SBError()
    data = process.ReadMemory(address, shown * 2, error)
    if not error.Success():
        return None
    text = data.decode("utf-16-le", errors="replace")
    # Trailing zeros (an unfilled stackalloc buffer) as a count, not \0\0\0...
    trimmed = text.rstrip("\0")
    zeros = len(text) - len(trimmed)
    text = trimmed.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t").replace("\0", "\\0")
    text = '"' + text + ('..."' if shown < length else '"')
    if zeros:
        text += " + %d \\0" % zeros
    return text


def char_span_summary(valobj, internal_dict):
    value = valobj.GetNonSyntheticValue()
    length = value.GetChildMemberWithName("_length").GetValueAsSigned()
    reference = value.GetChildMemberWithName("_reference")
    address = reference.GetValueAsUnsigned(0)  # a char16_t&: its value is the address
    text = _read_utf16(valobj.GetProcess(), address, length)
    if text is None:
        return "length=%d" % length
    return "%s length=%d" % (text, length)


def string_summary(valobj, internal_dict):
    value = valobj.GetNonSyntheticValue()
    if value.TypeIsPointerType() or value.GetType().IsReferenceType():
        if value.GetValueAsUnsigned(0) == 0:
            return "null"
        value = value.Dereference()
    length = value.GetChildMemberWithName("_stringLength").GetValueAsSigned()
    first = value.GetChildMemberWithName("_firstChar")
    text = _read_utf16(valobj.GetProcess(), first.GetLoadAddress(), length)
    return text if text is not None else "<unreadable string>"


def _property_name(name):
    suffix = ">k__BackingField"
    if name and name.startswith("<") and name.endswith(suffix):
        return name[1:-len(suffix)]
    return None


def has_properties(sbtype, internal_dict):
    # Leave unrelated types to LLDB and other formatters.
    return any(_property_name(field.name) for field in sbtype.fields)


class Properties:
    """Show compiler storage under its C# name without executing getters."""

    def __init__(self, value, internal_dict):
        self.value = value.GetNonSyntheticValue()

    def num_children(self):
        return self.value.GetNumChildren()

    def get_child_at_index(self, index):
        child = self.value.GetChildAtIndex(index)
        name = _property_name(child.GetName())
        return child.Clone(name) if name else child

    def get_child_index(self, name):
        index = self.value.GetIndexOfChildWithName(name)
        if index == lldb.LLDB_INVALID_INDEX32:
            index = self.value.GetIndexOfChildWithName("<" + name + ">k__BackingField")
        return index if index != lldb.LLDB_INVALID_INDEX32 else -1


def __lldb_init_module(debugger, internal_dict):
    debugger.HandleCommand(
        "type synthetic add --recognizer-function zero_lldb.has_properties "
        "-l zero_lldb.Properties -w zero")
    debugger.HandleCommand(
        'type summary add -x "^S_P_CoreLib_System_(ReadOnly)?Span_1<Char>$" '
        "-F zero_lldb.char_span_summary -w zero")
    debugger.HandleCommand('type summary add "String" -F zero_lldb.string_summary -w zero')
    debugger.HandleCommand("type category enable zero")
