#!/usr/bin/env python3
# Makes map.fs and set.fs here from dotnet/fsharp's src/FSharp.Core/map.fs and
# set.fs (MIT): drops what zero mode lacks (serialization, debugger views,
# the span-based Set.Create, tracing) and SR's resource strings.
# The AVL trees and the Map and Set modules are unchanged.
#
# Usage: adapt-mapset.py <dotnet/fsharp checkout>/src/FSharp.Core <out dir>
import re, sys, os

src, out = sys.argv[1], sys.argv[2]

STRINGS = {
    'mapCannotBeMutated': 'Map values cannot be mutated.',
    'notComparable': 'The object is not comparable.',
    'setContainsNoElements': 'The set contains no elements.',
    'enumerationNotStarted': 'Enumeration has not started. Call MoveNext.',
    'enumerationAlreadyFinished': 'Enumeration already finished.',
    'keyNotFound': 'The given key was not present in the dictionary.',
    'keyNotFoundAlt': 'The item, key, or index was not found.',
}

def drop_ifdefs(s, symbol):
    # #if <symbol> ... #endif, with any #else part kept.
    pattern = re.compile(r'^#if %s\n(.*?)^#endif\n' % re.escape(symbol), re.S | re.M)
    def repl(m):
        body = m.group(1)
        if '\n#else\n' in '\n' + body:
            return body.split('#else\n', 1)[1]
        return ''
    return pattern.sub(repl, s)

def drop_block(s, start, stop_before):
    # From the line starting with `start` up to (not including) `stop_before`.
    i = s.index(start)
    j = s.index(stop_before, i)
    return s[:i] + s[j:]

def common(s):
    s = drop_ifdefs(s, 'TRACE_SETS_AND_MAPS')
    s = drop_ifdefs(s, 'NETSTANDARD2_1_OR_GREATER || NET')
    s = drop_ifdefs(s, 'NETSTANDARD2_1_OR_GREATER')
    s = re.sub(r'SR\.GetString\(SR\.(\w+)\)', lambda m: '"%s"' % STRINGS[m.group(1)], s)
    s = re.sub(r'^\s*\[<NonSerialized>\]\n', '', s, flags=re.M)
    s = re.sub(r'^\s*\[<DebuggerTypeProxy\([^\n]*\n', '', s, flags=re.M)
    s = re.sub(r'^\s*\[<DebuggerBrowsable\([^\n]*\n', '', s, flags=re.M)
    s = re.sub(r'^\s*let mutable serializedData = null\n', '', s, flags=re.M)
    s = s.replace('LanguagePrimitives.anyToStringShowingNull',
                  'Microsoft.FSharp.Primitives.Basics.Text.anyToStringShowingNull')
    s = s.replace('// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.',
                  '// Adapted by fsharp/core/adapt-mapset.py from dotnet/fsharp (MIT; Copyright (c) Microsoft\n// Corporation). Edit that script, not this file.')
    s = s.replace('open Microsoft.FSharp.Core\n', 'open Microsoft.FSharp.Core\nopen Microsoft.FSharp.Core.Operators\n', 1)
    # The serialization hooks, each up to its `serializedData <- null`, and the
    # comment on the field they used.
    for hook in ('OnSerializingAttribute', 'OnDeserializedAttribute'):
        s = re.sub(r'    \[<System\.Runtime\.Serialization\.%s>\].*?serializedData <- null\n\n?' % hook,
                   '', s, count=1, flags=re.S)
    s = re.sub(r'    // (NOTE: )?This type is logically immutable\. This field is only mutated during serialization and deserialization\.\n(    //.*\n)*\n',
               '', s)
    # Mutable only for deserialization.
    s = re.sub(r'    // (NOTE: )?This type is logically immutable\. This field is only mutated during deserialization\.\n    let mutable ',
               '    let ', s)
    # Inside FSharp.Core, an inline function's :?> and a seq { } refer to
    # UnboxGeneric and Seq.delay in a way fsc can't then find (FS0971,
    # "Undefined value"): castclass and Seq.map instead.
    s = re.sub(r"value :\?> (\w+TreeNode<[^>]*>)", r'(# "castclass !0" type (\1) value : \1 #)', s)
    s = re.sub(r"\(seq \{\n\s*for item in parent do\n\s*item\.(\w+)\n\s*\}\)",
               r"(Seq.map (fun (item: KeyValuePair<'Key, 'Value>) -> item.\1) parent)", s)
    return s


# The Map and Set modules' functions declare their type parameters, in the
# standard FSharp.Core's order: its signature files declare them, and
# without them a call with type arguments (Map.ofList<string, int> []) warns
# FS0686 (see fsharp/check/TypeArgs.fs).
MAP_HEADERS = [
    ('let isEmpty (table: Map<_, _>) =',
     "let isEmpty<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let add key value (table: Map<_, _>) =',
     "let add<'Key, 'T when 'Key: comparison> (key: 'Key) (value: 'T) (table: Map<'Key, 'T>) ="),
    ('let change key f (table: Map<_, _>) =',
     "let change<'Key, 'T when 'Key: comparison> (key: 'Key) (f: 'T option -> 'T option) (table: Map<'Key, 'T>) ="),
    ('let find key (table: Map<_, _>) =',
     "let find<'Key, 'T when 'Key: comparison> (key: 'Key) (table: Map<'Key, 'T>) ="),
    ('let tryFind key (table: Map<_, _>) =',
     "let tryFind<'Key, 'T when 'Key: comparison> (key: 'Key) (table: Map<'Key, 'T>) ="),
    ('let remove key (table: Map<_, _>) =',
     "let remove<'Key, 'T when 'Key: comparison> (key: 'Key) (table: Map<'Key, 'T>) ="),
    ('let containsKey key (table: Map<_, _>) =',
     "let containsKey<'Key, 'T when 'Key: comparison> (key: 'Key) (table: Map<'Key, 'T>) ="),
    ('let iter action (table: Map<_, _>) =',
     "let iter<'Key, 'T when 'Key: comparison> (action: 'Key -> 'T -> unit) (table: Map<'Key, 'T>) ="),
    ('let tryPick chooser (table: Map<_, _>) =',
     "let tryPick<'Key, 'T, 'Result when 'Key: comparison> (chooser: 'Key -> 'T -> 'Result option) (table: Map<'Key, 'T>) ="),
    ('let pick chooser (table: Map<_, _>) =',
     "let pick<'Key, 'T, 'Result when 'Key: comparison> (chooser: 'Key -> 'T -> 'Result option) (table: Map<'Key, 'T>) ="),
    ('let exists predicate (table: Map<_, _>) =',
     "let exists<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ('let filter predicate (table: Map<_, _>) =',
     "let filter<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ('let partition predicate (table: Map<_, _>) =',
     "let partition<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ('let forall predicate (table: Map<_, _>) =',
     "let forall<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ('let map mapping (table: Map<_, _>) =',
     "let map<'Key, 'T, 'Result when 'Key: comparison> (mapping: 'Key -> 'T -> 'Result) (table: Map<'Key, 'T>) ="),
    ('let toSeq (table: Map<_, _>) =',
     "let toSeq<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let findKey predicate (table: Map<_, _>) =',
     "let findKey<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ('let tryFindKey predicate (table: Map<_, _>) =',
     "let tryFindKey<'Key, 'T when 'Key: comparison> (predicate: 'Key -> 'T -> bool) (table: Map<'Key, 'T>) ="),
    ("let ofList (elements: ('Key * 'Value) list) =",
     "let ofList<'Key, 'T when 'Key: comparison> (elements: ('Key * 'T) list) ="),
    ('let ofSeq elements =',
     "let ofSeq<'Key, 'T when 'Key: comparison> (elements: seq<'Key * 'T>) ="),
    ("let ofArray (elements: ('Key * 'Value) array) =",
     "let ofArray<'Key, 'T when 'Key: comparison> (elements: ('Key * 'T) array) ="),
    ('let toList (table: Map<_, _>) =',
     "let toList<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let toArray (table: Map<_, _>) =',
     "let toArray<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let count (table: Map<_, _>) =',
     "let count<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let keys (table: Map<_, _>) =',
     "let keys<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let values (table: Map<_, _>) =',
     "let values<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let minKeyValue (table: Map<_, _>) =',
     "let minKeyValue<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
    ('let maxKeyValue (table: Map<_, _>) =',
     "let maxKeyValue<'Key, 'T when 'Key: comparison> (table: Map<'Key, 'T>) ="),
]

SET_HEADERS = [
    ("let isEmpty (set: Set<'T>) =",
     "let isEmpty<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let count (set: Set<'T>) =",
     "let count<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let toList (set: Set<'T>) =",
     "let toList<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let toArray (set: Set<'T>) =",
     "let toArray<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let toSeq (set: Set<'T>) =",
     "let toSeq<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let minElement (set: Set<'T>) =",
     "let minElement<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let maxElement (set: Set<'T>) =",
     "let maxElement<'T when 'T: comparison> (set: Set<'T>) ="),
    ("let contains element (set: Set<'T>) =",
     "let contains<'T when 'T: comparison> (element: 'T) (set: Set<'T>) ="),
    ("let add value (set: Set<'T>) =",
     "let add<'T when 'T: comparison> (value: 'T) (set: Set<'T>) ="),
    ("let remove value (set: Set<'T>) =",
     "let remove<'T when 'T: comparison> (value: 'T) (set: Set<'T>) ="),
    ("let iter action (set: Set<'T>) =",
     "let iter<'T when 'T: comparison> (action: 'T -> unit) (set: Set<'T>) ="),
    ("let forall predicate (set: Set<'T>) =",
     "let forall<'T when 'T: comparison> (predicate: 'T -> bool) (set: Set<'T>) ="),
    ("let exists predicate (set: Set<'T>) =",
     "let exists<'T when 'T: comparison> (predicate: 'T -> bool) (set: Set<'T>) ="),
    ("let filter predicate (set: Set<'T>) =",
     "let filter<'T when 'T: comparison> (predicate: 'T -> bool) (set: Set<'T>) ="),
    ("let partition predicate (set: Set<'T>) =",
     "let partition<'T when 'T: comparison> (predicate: 'T -> bool) (set: Set<'T>) ="),
    ("let union (set1: Set<'T>) (set2: Set<'T>) =",
     "let union<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let intersect (set1: Set<'T>) (set2: Set<'T>) =",
     "let intersect<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let difference (set1: Set<'T>) (set2: Set<'T>) =",
     "let difference<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let isSubset (set1: Set<'T>) (set2: Set<'T>) =",
     "let isSubset<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let isSuperset (set1: Set<'T>) (set2: Set<'T>) =",
     "let isSuperset<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let isProperSubset (set1: Set<'T>) (set2: Set<'T>) =",
     "let isProperSubset<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ("let isProperSuperset (set1: Set<'T>) (set2: Set<'T>) =",
     "let isProperSuperset<'T when 'T: comparison> (set1: Set<'T>) (set2: Set<'T>) ="),
    ('let singleton value =',
     "let singleton<'T when 'T: comparison> (value: 'T) ="),
    ('let unionMany sets =',
     "let unionMany<'T when 'T: comparison> (sets: seq<Set<'T>>) ="),
    ('let intersectMany sets =',
     "let intersectMany<'T when 'T: comparison> (sets: seq<Set<'T>>) ="),
    ("let partitionWith (partitioner: 'T -> Choice<'T1, 'T2>) (set: Set<'T>) =",
     "let partitionWith<'T, 'T1, 'T2 when 'T: comparison and 'T1: comparison and 'T2: comparison> (partitioner: 'T -> Choice<'T1, 'T2>) (set: Set<'T>) ="),
    ("let map mapping (set: Set<'T>) =",
     "let map<'T, 'Result when 'T: comparison and 'Result: comparison> (mapping: 'T -> 'Result) (set: Set<'T>) ="),
    ('let ofList elements =',
     "let ofList<'T when 'T: comparison> (elements: 'T list) ="),
    ("let ofArray (array: 'T array) =",
     "let ofArray<'T when 'T: comparison> (array: 'T array) ="),
    ('let ofSeq (elements: seq<_>) =',
     "let ofSeq<'T when 'T: comparison> (elements: seq<'T>) ="),
]

def declare_typars(s, module, headers):
    i = s.index(module)
    head, body = s[:i], s[i:]
    for old, new in headers:
        assert body.count('    ' + old + '\n') == 1, old
        body = body.replace('    ' + old + '\n', '    ' + new + '\n')
    return head + body

m = common(open(os.path.join(src, 'map.fs')).read())
m = m.replace('\nmodule MapTree =', '\nmodule internal MapTree =')
m = m.replace("\n    (comparer: IComparer<'Key>, tree: MapTree<'Key, 'Value>) =", "\n    internal (comparer: IComparer<'Key>, tree: MapTree<'Key, 'Value>) =")
m = drop_block(m, 'and [<Sealed>] MapDebugView', 'and KeyCollection')
m = declare_typars(m, '\nmodule Map =', MAP_HEADERS)
open(os.path.join(out, 'map.fs'), 'w').write('#nowarn "35" "42" "44" "3370"\n' + m)

t = common(open(os.path.join(src, 'set.fs')).read())
t = t.replace("'T: comparison>(comparer: IComparer<'T>, tree: SetTree<'T>) =", "'T: comparison> internal (comparer: IComparer<'T>, tree: SetTree<'T>) =")
t = drop_block(t, 'and [<Sealed>] SetDebugView', '[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]\n[<RequireQualifiedAccess>]\nmodule Set =')
t = declare_typars(t, '\nmodule Set =', SET_HEADERS)
open(os.path.join(out, 'set.fs'), 'w').write('#nowarn "35" "42" "44" "3370"\n' + t)
