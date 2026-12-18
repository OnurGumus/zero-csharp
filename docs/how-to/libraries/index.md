---
title: Libraries and interop
index: 12
---

# Libraries and interop

- [Layer application settings](configuration.html) from JSON, environment variables and arguments.
- [SQLite and PostgreSQL](databases.html) with parameters and transactions.
- [Optional libraries](optional-libraries.html): every NuGet package, with compression, caching and HTTP in C# and F#.
- [Write structured logs](structured-logging.html) as JSON Lines from C# and F#.
- [Use reflection in zero mode](use-reflection.html) to inspect properties, invoke methods
  and constructors, or create F# union cases for selected types.
- [Walk a type without reflection](walk-a-type-without-reflection.html) to print or hash a value
  with a generated visitor.
- [Run rules with ZeroScript](run-zeroscript.html) with a fuel budget,
  explicit permissions and asynchronous host functions.
- [Create a reusable library](create-a-library.html): a folder in `libs/` that every program can use,
  how it's built, and how to design its API for zero mode.
- [Call C directly](call-c-directly.html) to print a message with the C library's `puts`.
- [Build a native library](build-a-native-library.html): a `.so`, `.dylib` or `.dll` that .NET
  (`[DllImport]`) and C programs call, its exports, and the limits that carry over.
- [Write C and assembly](write-c-and-assembly.html): a routine in C or assembly for the targets that
  need it, C# for the rest, picked at build time by a feature switch.
- [Generate code at build time](generate-code-at-build-time.html): a source generator of your own
  that reads a file while the program builds and hands it over as constants, on every target.
- [Build tables at compile time](build-tables-at-compile-time.html): lookup tables in the program's
  data instead of built at startup, `[Comptime]` and ZERO017, and tables in F#.
