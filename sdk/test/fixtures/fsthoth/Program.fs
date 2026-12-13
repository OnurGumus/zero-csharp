// Thoth.Json in zero mode (fsharp/thoth): decoders, encoders, codecs and
// their error messages, against .NET's output with the Thoth.Json.Core and
// Thoth.Json.System.Text.Json packages. Only what zero mode has: no Uri,
// bigint or enums.
// docs:types
open Thoth.Json.Core
open Thoth.Json.System.Text.Json

type Pos = { X: int; Y: int }

let point: Decoder<Pos> =
    Decode.object (fun get ->
        { X = get.Required.Field "x" Decode.int
          Y = get.Required.Field "y" Decode.int })

let encodePoint (p: Pos) =
    Encode.object [ "x", Encode.int p.X; "y", Encode.int p.Y ]
// docs:end

type Shape =
    | Circle of radius: float
    | Rect of width: float * height: float

type User =
    { Id: int
      Name: string
      Email: string option
      Tags: string list
      Scores: Map<string, int>
      Origin: Pos }


let shape: Decoder<Shape> =
    Decode.field "type" Decode.string
    |> Decode.andThen (function
        | "circle" -> Decode.field "radius" Decode.float |> Decode.map Circle
        | "rect" -> Decode.map2 (fun w h -> Rect(w, h)) (Decode.field "width" Decode.float) (Decode.field "height" Decode.float)
        | other -> Decode.fail ("Unknown shape: " + other))

let user: Decoder<User> =
    Decode.object (fun get ->
        { Id = get.Required.Field "id" Decode.int
          Name = get.Required.Field "name" Decode.string
          Email = get.Optional.Field "email" Decode.string
          Tags = get.Required.Field "tags" (Decode.list Decode.string)
          Scores = get.Optional.Field "scores" (Decode.dict Decode.int) |> Option.defaultValue Map.empty
          Origin = get.Required.Field "origin" point })

let encodeUser (u: User) =
    Encode.object
        [ "id", Encode.int u.Id
          "name", Encode.string u.Name
          "email", Encode.lossyOption Encode.string u.Email
          "tags", Encode.list (List.map Encode.string u.Tags)
          "scores", Encode.dict (Map.map (fun _ v -> Encode.int v) u.Scores)
          "origin", encodePoint u.Origin ]

let show label (result: Result<'T, string>) (format: 'T -> string) =
    match result with
    | Ok v -> printfn "%s" (label + ": Ok " + format v)
    | Error e -> printfn "%s" (label + ": Error " + e)

let showPoint (p: Pos) = "{" + string p.X + "," + string p.Y + "}"
let ints (xs: int list) = xs |> List.map string |> String.concat ","
let opt (x: int option) = match x with Some v -> "Some " + string v | None -> "None"
let showShape s = match s with Circle r -> "circle " + string r | Rect(w, h) -> "rect " + string w + "x" + string h

[<EntryPoint>]
let main _ =
    let idText = "58bd4436-7583-40e2-bd3c-aa3c5d0b4286"
    let encoded = Encode.toString 0 (Codec.encoder Codec.guid (System.Guid.Parse idText))
    show "guid" (Decode.fromString (Codec.decoder Codec.guid) encoded)
        (fun (g: System.Guid) -> g.ToString())
    show "utc" (Decode.fromString Decode.datetimeUtc "\"2024-03-01T01:30:00+02:00\"")
        (fun (d: System.DateTime) -> d.ToString("O"))
    show "local" (Decode.fromString Decode.datetimeLocal "\"2024-02-29T10:45:00\"")
        (fun (d: System.DateTime) -> d.ToString("O"))
    show "offset" (Decode.fromString (Codec.decoder Codec.datetimeOffset) "\"2024-02-29T10:45:00-03:30\"")
        (fun (d: System.DateTimeOffset) -> d.ToString("O"))
    show "duration" (Decode.fromString (Codec.decoder Codec.timespan) "\"1.02:03:04.005\"")
        (fun (t: System.TimeSpan) -> t.ToString())
    let ada =
        { Id = 1; Name = "Ada"; Email = Some "ada@example.org"; Tags = [ "math"; "poetry" ]
          Scores = Map.ofList [ "chess", 3; "go", 5 ]; Origin = { X = 1; Y = -2 } }
    let json = Encode.toString 0 (encodeUser ada)
    printfn "%s" json
    printfn "%s" (Encode.toString 2 (encodeUser { ada with Email = None }))
    show "user" (Decode.fromString user json) (fun u -> u.Name + " " + string u.Tags.Length + " " + showPoint u.Origin + " " + string (Map.find "go" u.Scores) + " " + (defaultArg u.Email "-"))
    show "no email" (Decode.fromString user """{"id":2,"name":"Bo","tags":[],"origin":{"x":0,"y":0}}""") (fun u -> string u.Email.IsNone)

    // Primitives
    show "int" (Decode.fromString Decode.int "42") string
    show "int too big" (Decode.fromString Decode.int "2147483648") string
    show "int from string" (Decode.fromString Decode.int "\"7\"") string
    show "float" (Decode.fromString Decode.float "1.5") string
    show "bool" (Decode.fromString Decode.bool "true") string
    show "string" (Decode.fromString Decode.string "\"a\\nb\"") id
    show "char" (Decode.fromString Decode.char "\"x\"") string
    show "char too long" (Decode.fromString Decode.char "\"xy\"") string
    show "int64" (Decode.fromString Decode.int64 "\"9007199254740993\"") string
    show "uint32" (Decode.fromString Decode.uint32 "-1") string
    show "decimal" (Decode.fromString Decode.decimal "\"1.50\"") string
    show "unit" (Decode.fromString Decode.unit "null") (fun () -> "()")

    // Structure
    show "array" (Decode.fromString (Decode.array Decode.int) "[1,2,3]") (fun a -> string a.Length)
    show "list bad" (Decode.fromString (Decode.list Decode.int) "[1,\"2\",3]") ints
    show "field missing" (Decode.fromString (Decode.field "x" Decode.int) "{\"y\":1}") string
    show "at" (Decode.fromString (Decode.at [ "a"; "b" ] Decode.int) """{"a":{"b":7}}""") string
    show "at missing" (Decode.fromString (Decode.at [ "a"; "c" ] Decode.int) """{"a":{"b":7}}""") string
    show "index" (Decode.fromString (Decode.index 1 Decode.string) """["a","b"]""") id
    show "index too far" (Decode.fromString (Decode.index 5 Decode.string) """["a","b"]""") id
    show "optional" (Decode.fromString (Decode.optional "x" Decode.int) "{}") opt
    show "optional null" (Decode.fromString (Decode.optional "x" Decode.int) "{\"x\":null}") opt
    show "optional bad" (Decode.fromString (Decode.optional "x" Decode.int) "{\"x\":true}") opt
    show "keyValuePairs" (Decode.fromString (Decode.keyValuePairs Decode.int) """{"a":1,"b":2}""") (List.map (fun (k, v) -> k + "=" + string v) >> String.concat ",")
    show "tuple2" (Decode.fromString (Decode.tuple2 Decode.int Decode.string) """[1,"a"]""") (fun (a, b) -> string a + "," + b)
    show "oneOf" (Decode.fromString (Decode.oneOf [ Decode.int |> Decode.map string; Decode.string ]) "\"s\"") id
    show "oneOf none" (Decode.fromString (Decode.oneOf [ Decode.int |> Decode.map string; Decode.bool |> Decode.map string ]) "[]") id
    show "shape" (Decode.fromString shape """{"type":"rect","width":2,"height":3}""") showShape
    show "shape unknown" (Decode.fromString shape """{"type":"hex"}""") showShape
    show "nested error" (Decode.fromString user """{"id":1,"name":"A","tags":["a",3],"origin":{"x":0,"y":0}}""") (fun u -> u.Name)
    // docs:errors
    match Decode.fromString point """{"x":"one"}""" with
    | Ok p -> printfn "%d" p.X
    | Error message -> printfn "%s" message
    // docs:end
    show "invalid json" (Decode.fromString Decode.int "{x}") string
    show "nil" (Decode.fromString (Decode.nil 5) "null") string
    show "value" (Decode.fromString Decode.value """{"a":[1,true]}""") (fun j -> Encode.toString 0 (Encode.value j))

    // Builders
    let pointCe =
        decoder {
            let! x = Decode.field "x" Decode.int
            and! y = Decode.field "y" Decode.int
            return { X = x; Y = y }
        }
    show "decoder { }" (Decode.fromString pointCe """{"x":3,"y":4}""") showPoint

    // Encoding
    printfn "%s" (Encode.toString 0 (Encode.list [ Encode.float 0.1; Encode.float 1e21; Encode.int64 9007199254740993L; Encode.uint32 4294967295u; Encode.decimal 1.50m; Encode.nil; Encode.bool false; Encode.char 'é'; Encode.string "<\"quoted\">" ]))
    printfn "%s" (Encode.toString 4 (Encode.object [ "a", Encode.array [| Encode.int 1 |]; "b", Encode.object [] ]))
    printfn "%s" (Encode.toString 0 (Encode.tuple2 Encode.int Encode.string (1, "a")))
    0
