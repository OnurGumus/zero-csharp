#!/usr/bin/env python3
# Makes fsharp/thoth/*.fs (but SystemTextJson.fs) from Thoth.Json.Core's own
# F# sources, for zero mode: the fable/ folder of its NuGet package, 0.10.1
# (MIT; fsharp/THIRD-PARTY-NOTICES.txt). Edit this, not them.
#
# Usage: fsharp/thoth/adapt-thoth.py <the package's fable/ folder> fsharp/thoth
#        (curl -L https://www.nuget.org/api/v2/package/Thoth.Json.Core/0.10.1, unzip)
#
# What changes, and why:
# - Decoder<'T>.Decode and IEncodable.Encode are generic methods over the
#   runtime's JSON type in Thoth. A call to a generic virtual method needs
#   run-time support zerocore doesn't have (ILC asks for TypeLoaderExports),
#   so the JSON type is fixed: lib/'s JsonElement for decoding, Thoth's own
#   Json union for encoding (which Encode.fs in this folder's backend writes).
#   Every 'JsonValue becomes that type, and the decoders' object expressions
#   compile as they are.
# - Decoders, encoders and codecs of types zerocore doesn't have (Uri,
#   bigint), and the Enum
#   module (Enum.IsDefined is reflection), are left out in zero mode:
#   #if !ZERO || ZERO_DOTNET (the SDK defines ZERO on .NET too, where they work).
# - Three speed fixes (speed_fixes below), with the same results and errors:
#   Decode.list adds each item at the front and reverses once (Thoth appends,
#   copying the list for every item); Decode.field makes its error path only
#   on an error; Encode.object maps a list as a list, not as a lazy seq,
#   and is no longer inline, so that code isn't copied into each caller.
# Nothing else: the decoders' logic and error messages are Thoth's.
import re
import sys
from pathlib import Path

ELEMENT = "System.Text.Json.JsonElement"
FILES = ["Types.fs", "Decode.fs", "Encode.fs", "DecoderCE.fs", "Codec.fs", "Object.fs", "Variant.fs"]
LEFT_OUT = {
    "Decode.fs": ["uri", "bigint"],
    "Encode.fs": ["uri", "bigint"],
    "Codec.fs": ["uri", "bigint"],
}


def fix_types(s):
    # The Json union goes before Decoder and IEncodable, which name it.
    start = s.index("/// <summary>\n/// A JSON value\n")
    end = s.index("/// <summary>\n/// A value which knows how to write itself as JSON.")
    json = s[start:end]
    s = s[:start] + s[end:]
    s = replace_once(s, """type Decoder<'T> =
    abstract member Decode<'JsonValue> :
        helpers: IDecoderHelpers<'JsonValue> * value: 'JsonValue ->
            Result<'T, DecoderError<'JsonValue>>""", f"""// Zero mode: the JSON type is lib/'s JsonElement, not a type parameter of
// the method (fsharp/thoth/adapt-thoth.py says why).
type Decoder<'T> =
    abstract member Decode:
        helpers: IDecoderHelpers<{ELEMENT}> * value: {ELEMENT} ->
            Result<'T, DecoderError<{ELEMENT}>>""")
    s = replace_once(s, """type IEncodable =
    abstract member Encode<'JsonValue> :
        helpers: IEncoderHelpers<'JsonValue> -> 'JsonValue""", """// Zero mode: encoders build Json values, which Thoth.Json.System.Text.Json
// writes (fsharp/thoth/adapt-thoth.py says why).
type IEncodable =
    abstract member Encode: helpers: IEncoderHelpers<Json> -> Json""")
    at = s.index("/// <summary>\n/// Turns a JSON value into")
    return s[:at] + json + s[at:]


def concretize(s, json_type):
    # Generic methods over the JSON type lose their type parameter...
    s = re.sub(r"(member \w+)\.(Decode|Encode)<'\w+>", r"\1.\2", s)
    s = re.sub(r"\.(Decode|Encode)<'\w+>\s*\(", r".\1(", s)
    s = re.sub(r"\(helpers: IDecoderHelpers<'json>, json: 'json\)", "(helpers, json)", s)
    # ... and type parameter lists lose 'JsonValue.
    s = s.replace("type Getters<'JsonValue, 'T>", "type Getters<'T>")
    s = re.sub(r"Getters<_, *_>", "Getters<_>", s)

    def drop_list(params):
        rest = [p.strip() for p in params.split(",") if p.strip() != "'JsonValue"]
        return "<" + ", ".join(rest) + ">" if rest else ""

    s = re.sub(r"((?:let|member) (?:inline |private |rec )*[\w.]+)<((?:\s*'\w+\s*,)*\s*'JsonValue(?:\s*,\s*'\w+)*\s*)>",
               lambda m: m.group(1) + drop_list(m.group(2)), s)
    return s.replace("'JsonValue", json_type)


def fence(s, names):
    lines = s.split("\n")
    for name in names:
        at = next((i for i, l in enumerate(lines)
                   if re.match(r"    let (inline |rec |private )*" + re.escape(name) + r"\b", l)), None)
        if at is None:
            continue
        start = at
        while lines[start - 1].startswith("    ///"):
            start -= 1
        end = at + 1
        # To the next definition at the module's level (#if lines are inside).
        while end < len(lines):
            line = lines[end]
            if re.match(r"    (///|let |// |\[<|module |type )", line):
                break
            if line and not line.startswith(" ") and not line.startswith("#"):
                break
            end += 1
        while lines[end - 1].strip() == "":
            end -= 1
        lines[start:end] = [f"#if !ZERO || ZERO_DOTNET // zerocore can't: {name}"] + lines[start:end] + ["#endif"]
    return "\n".join(lines)


def fence_module(s, name, why):
    lines = s.split("\n")
    at = next(i for i, l in enumerate(lines) if l == f"    module {name} =")
    start = at - 1 if lines[at - 1].strip().startswith("[<") else at
    end = at + 1
    while end < len(lines) and (not lines[end].strip() or lines[end].startswith("        ")):
        end += 1
    while lines[end - 1].strip() == "":
        end -= 1
    lines[start:end] = [f"#if !ZERO || ZERO_DOTNET // {why}"] + lines[start:end] + ["#endif"]
    return "\n".join(lines)


def getters_as_classes(s):
    # IRequiredGetter, IOptionalGetter and IGetters are interfaces with generic
    # methods (Field<'a>...): generic virtual methods again. They become sealed
    # classes of the same names, whose generic methods aren't virtual, with
    # Thoth's bodies; get.Required.Field "x" Decode.int reads the same.
    start = s.index("    type IRequiredGetter =")
    end = s.index("            member __.Optional = optional\n") + len("            member __.Optional = optional\n")
    old = s[start:end]
    unwrap = old[old.index("    let private unwrapWith"):old.index("    type Getters<'T>")]
    optional_raw = old[old.index("                member __.Raw(decoder: Decoder<_>) =\n                    match decoder.Decode"):old.index("            }\n\n        member __.Errors")]
    optional_raw = "\n".join(l[8:] if l.startswith("        ") else l for l in optional_raw.split("\n"))
    optional_raw = optional_raw.replace("member __.Raw(decoder: Decoder<_>) =", "member _.Raw(decoder: Decoder<'a>) : 'a option =", 1)
    element = "System.Text.Json.JsonElement"
    new = unwrap + f"""    // Zero mode: sealed classes, not interfaces (fsharp/thoth/adapt-thoth.py says why).
    [<Sealed>]
    type IRequiredGetter internal (errors: ResizeArray<DecoderError<{element}>>, helpers: IDecoderHelpers<{element}>, value: {element}) =
        member _.Field (fieldName: string) (decoder: Decoder<'a>) : 'a =
            unwrapWith errors helpers (field fieldName decoder) value

        member _.At (fieldNames: string list) (decoder: Decoder<'a>) : 'a =
            unwrapWith errors helpers (at fieldNames decoder) value

        member _.Raw(decoder: Decoder<'a>) : 'a =
            unwrapWith errors helpers decoder value

    [<Sealed>]
    type IOptionalGetter internal (errors: ResizeArray<DecoderError<{element}>>, helpers: IDecoderHelpers<{element}>, value: {element}) =
        member _.Field (fieldName: string) (decoder: Decoder<'a>) : 'a option =
            unwrapWith errors helpers (optional fieldName decoder) value

        member _.At (fieldNames: string list) (decoder: Decoder<'a>) : 'a option =
            unwrapWith errors helpers (optionalAt fieldNames decoder) value

{optional_raw.rstrip()}

    [<Sealed>]
    type IGetters internal (required: IRequiredGetter, optional: IOptionalGetter) =
        member _.Required = required
        member _.Optional = optional

    type Getters<'T>(helpers: IDecoderHelpers<{element}>, value: {element}) =
        let errors = ResizeArray<DecoderError<{element}>>()
        let getters = IGetters(IRequiredGetter(errors, helpers, value), IOptionalGetter(errors, helpers, value))

        member __.Errors: _ list = Seq.toList errors

        member __.Getters = getters
"""
    s = s[:start] + new + s[end:]
    return replace_once(s, "                let result = builder getters\n", "                let result = builder getters.Getters\n")


def speed_fixes(name, s):
    if name == "Decode.fs":
        s = replace_once(s, """                        match decoder.Decode(helpers, value) with
                        | Ok value -> result <- result @ [ value ]""", """                        match decoder.Decode(helpers, value) with
                        | Ok value -> result <- value :: result""")
        s = replace_once(s, """                    if error.IsNone then
                        Ok result
                    else
                        Error error.Value
                else
                    ("", BadPrimitive("a list", value)) |> Error""", """                    if error.IsNone then
                        Ok(List.rev result)
                    else
                        Error error.Value
                else
                    ("", BadPrimitive("a list", value)) |> Error""")
        s = replace_once(s, """                        decoder.Decode(helpers, fieldValue)
                        |> Helpers.prependPathToResult ("." + fieldName)
""", """                        match decoder.Decode(helpers, fieldValue) with
                        | Ok _ as ok -> ok
                        | Error er -> Error(Helpers.prependPath ("." + fieldName) er)
""")
    if name == "Encode.fs":
        # Not inline: the type test and both maps once, not in every caller.
        s = replace_once(s, """    let inline object (values: seq<string * IEncodable>) =""",
                         """    let object (values: seq<string * IEncodable>) =""")
        s = replace_once(s, """                values
                |> Seq.map (fun (k, v) -> (k, v.Encode(helpers)))
                |> helpers.encodeObject""", """                match values with
                | :? ((string * IEncodable) list) as properties ->
                    properties
                    |> List.map (fun (k, v) -> (k, v.Encode(helpers)))
                    |> helpers.encodeObject
                | _ ->
                    values
                    |> Seq.map (fun (k, v) -> (k, v.Encode(helpers)))
                    |> helpers.encodeObject""")
    return s


def replace_once(s, old, new):
    if s.count(old) != 1:
        sys.exit(f"adapt-thoth.py: expected once in the source, found {s.count(old)} times:\n{old}")
    return s.replace(old, new)


def main():
    source, out = Path(sys.argv[1]), Path(sys.argv[2])
    out.mkdir(parents=True, exist_ok=True)
    for name in FILES:
        s = (source / name).read_text(encoding="utf-8-sig")
        if name == "Types.fs":
            s = fix_types(s)
        else:
            s = concretize(s, "Json" if name == "Encode.fs" else ELEMENT)
        s = fence(s, LEFT_OUT.get(name, []))
        s = speed_fixes(name, s)
        if name == "Decode.fs":
            s = replace_once(s, "#if !FABLE_REPL_LIB\n", "#if !FABLE_REPL_LIB && (!ZERO || ZERO_DOTNET) // Enum.IsDefined is reflection\n")
            s = getters_as_classes(s)
        if name == "Codec.fs":
            s = fence_module(s, "Enum", "Decode.Enum is left out")
        header = "// Made by fsharp/thoth/adapt-thoth.py from Thoth.Json.Core 0.10.1's " + name + "\n// (MIT, fsharp/THIRD-PARTY-NOTICES.txt). Edit the script, not this.\n"
        (out / name).write_text(header + s)


main()
