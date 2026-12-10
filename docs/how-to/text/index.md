---
title: Text and data formats
index: 0
---

# Text and data formats

- [Read input from the user](read-input.html): read a line into a buffer with `In.ReadLine`, and handle
  the end of input, lines that don't fit, and numbers; or read raw bytes with `In.Read`.
- [Format text](format-text.html): `$"..."`, `ToString` and `string.Format` with .NET's number
  formats, written to stdout without a string, into an arena string or into a `StrBuilder`.
- [Match text with regular expressions](match-patterns.html): compile a pattern into an arena, find
  matches and groups without allocating, and what the subset can't say.
- [Read and write JSON](read-and-write-json.html): `Utf8JsonWriter` and `Utf8JsonReader`, as in .NET:
  JSON written and read a token at a time, with .NET's escaping, numbers, dates and error messages.
- [Use JSON documents](use-json-documents.html): `JsonDocument` to look at JSON in any order, and
  `JsonNode` to change it or build it in code, as in .NET.
- [Turn objects into JSON and back](serialize-json.html): `JsonSerializer` with a
  `[JsonSerializable]` context, as in .NET's source-generated mode, since there is no reflection;
  Thoth.Json for F#.
- [Read and write XML](read-and-write-xml.html): `XmlReader`, `XmlWriter`, `XmlDocument` and
  `XDocument`, as in .NET.
- [Turn objects into XML and back](serialize-xml.html): `XmlSerializer`'s attributes, with
  the code written by a source generator at build time.
- [Use cultures and sort text](use-cultures-and-sort-text.html): `CultureInfo` with about 80
  built-in cultures, Turkish casing, sorting in a language's order, and number and date formats of
  your own.
