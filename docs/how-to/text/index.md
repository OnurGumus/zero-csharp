---
title: Text and data formats
index: 0
---

# Text and data formats

These pages show how to read text, take values out of it, print results, and store data as JSON or XML.
Almost all of it works as in .NET. Each page says what is different.

## Read text and take it apart

- [Read input from the user](read-input.html): get a line, and read many lines without using more memory.
- [Turn text into numbers](parse-numbers.html): get a number from `"1,234.50"`, and notice when the text
  isn't one.
- [Read keys one at a time](read-keys.html): react to a key without waiting for Enter.
- [Match text with regular expressions](match-patterns.html): find a date or another pattern in a longer
  text, and replace it.

## Print and build text

- [Format text](format-text.html): show two decimals, line up columns, and choose a number format.
- [Round numbers](round-numbers.html): change the number itself, and choose what happens in the middle.
- [Build a string](build-strings.html): put a text together from parts, and decide when its memory is
  freed.
- [Write errors to stderr](write-to-stderr.html): keep warnings out of the results.

## Text for readers in other countries

- [Format numbers and dates for a culture](use-cultures-and-sort-text.html): write `1.234,50` for a German
  reader.
- [Sort text in a language's order](sort-text.html): put `ö` where the reader expects it.

## Store data as JSON or XML

First decide what your program does with the data. The answer leads to the same kind of page for both
formats:

| What you want to do | JSON | XML |
|---|---|---|
| Save an object of your own class and load it again. Start here if you aren't sure | [Turn objects into JSON and back](serialize-json.html) | [Turn objects into XML and back](serialize-xml.html) |
| Look up or change some values in a document that has no matching class | [Use JSON documents](use-json-documents.html) | [Use XML documents](use-xml-documents.html) |
| Write or read each piece yourself, with the least memory | [Read and write JSON piece by piece](read-and-write-json.html) | [Read and write XML piece by piece](read-and-write-xml.html) |

In F#, use [Thoth.Json](../fsharp/fsharp-json.html) to turn your types
into JSON and back.
