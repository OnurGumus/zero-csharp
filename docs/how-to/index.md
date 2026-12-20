---
title: Task guides
index: 0
---

# Task guides

What would you like to build? If you're just getting started,
[run your first program](../get-started/index.html) or
[try the quiz in your browser](../tutorial/index.html). If you have an
existing .NET project, [check what will port](../from-dotnet/index.html).

For a short lesson, pick a problem you can see.

| What went wrong? | Work through the example |
|---|---|
| The till sent soup and bread, but the kitchen got an empty ticket. | [Trace the two references to one order](memory/check-ownership.html). |
| The second message in a file ran into the first. | [Find out who writes the line ending](system/read-and-write-files.html). |
| A slow client held up every other client. | [Follow three functions as they take turns](concurrency/use-fibers.html). |
| A deposit passed the tests but exceeded the account limit. | [Find a failing balance and fix the rule](errors/prove-with-contracts.html). |

The section headings below open guides to choosing between the approaches.

## [F#](fsharp/index.html)

[Build your first native F# program](fsharp/write-fsharp.html), then
[run five timers together](fsharp/fsharp-async-and-agents.html) to see
what happens to other work when a function waits.

## [Memory and collections](memory/index.html)

**When can the program discard the data?** [Check one temporary scope per round](memory/temporary-scopes.html),
[supply an arena](memory/run-dotnet-code-in-an-arena.html),
[borrow space for one calculation](memory/use-scratch-memory.html),
[keep just the strings you need](memory/keep-a-string.html) or
[remove jobs independently](memory/remove-items-one-by-one.html).

**Who should be able to change it?** [Choose a collection](memory/choose-a-collection.html),
[check who owns an order](memory/check-ownership.html) and
[edit an original point instead of its copy](memory/pass-structs-by-ref.html).
Try [finding a detour on a changing map](memory/road-map.html) or
[calculating a total without temporary lists](memory/query-data.html).

**How do you know it's working?** [Catch a read from freed memory](memory/catch-arena-mistakes.html),
[find a leak](memory/find-memory-leaks.html), [test memory usage](memory/test-memory-usage.html)
or [flag hidden allocations at build time](memory/check-a-method-never-allocates.html).
For a block with its own lifetime, [free it yourself](memory/free-memory-yourself.html).

## [Text and data formats](text/index.html)

[Read a line](text/read-input.html), [find a date in it](text/match-patterns.html)
and [line up the output](text/format-text.html). If your readers expect
different date or number formats, [choose a culture](text/use-cultures-and-sort-text.html).

- For JSON, [read one field at a time](text/read-and-write-json.html),
  [look up or change a field](text/use-json-documents.html) or
  [save and reload a whole object](text/serialize-json.html).
- For XML, [read and write nodes](text/read-and-write-xml.html) or
  [describe the file format on a class](text/serialize-xml.html).

## [Files, processes and time](system/index.html)

[Save a file](system/read-and-write-files.html), [choose its folder](system/work-with-paths-and-directories.html)
or [edit two bytes in the middle](system/use-streams.html). Use
[dates and times](system/work-with-dates-and-times.html) to group records
by day and [repeatable random numbers](system/use-random-numbers.html)
to reproduce a test run.

For a command-line tool, [accept arguments and return an exit code](system/use-the-environment.html).
To call another tool, [start a process and collect its output](system/start-programs.html).

## [Network and security](network/index.html)

[Send bytes to an echo server](network/use-the-network.html) to follow a
message there and back. For a web application, [serve an HTTP API](network/serve-http.html)
or [send requests with HttpClient](libraries/optional-libraries.html#http-and-https).

[Follow an HTTPS connection](network/use-https.html) or
[look up the cryptography APIs](network/use-cryptography.html).

## [Concurrency](concurrency/index.html)

[Overlap two waits](concurrency/use-async-and-await.html) to get both replies
sooner. [Give each conversation a turn](concurrency/use-fibers.html) when
one client is slow. If the program is busy calculating, [split the work
across processors](concurrency/run-in-parallel.html).

## [Errors and checks](errors/index.html)

[Report one missing file and continue](errors/recover-from-errors.html),
[check which faults a host can recover from](errors/catch-null-references.html)
or [find where the program stopped](errors/debug-a-program.html). To catch
mistakes earlier, [read the build warnings](errors/check-at-build-time.html)
and [check an arithmetic rule for every allowed input](errors/prove-with-contracts.html).

## [Speed and math](speed/index.html)

[Mix four audio samples at once](speed/use-simd.html),
[add one row to every row of a table](speed/use-tensors.html) or
[check a GPU calculation against the CPU](speed/run-code-on-the-gpu.html).
For a complete application, [let a small language model continue a story](speed/run-a-language-model.html).

## [The web](web/index.html)

[Run a word counter in WebAssembly](web/build-for-webassembly.html),
[connect a button to C# or F#](web/make-web-components.html), or
[save a task list to SQLite](web/todomvc.html) so it survives a page reload.

## [Platforms](platforms/index.html)

[Build on one machine for another](platforms/build-for-another-target.html),
[produce several executables at once](platforms/build-for-several-targets.html)
or [debug the same source on .NET](platforms/build-for-dotnet.html).

- [Open a game window](platforms/make-a-game-window.html) or [link an existing C library](platforms/call-c-libraries.html).
- [Boot a program without an operating system](platforms/build-for-uefi.html).
- [Build for a microcontroller](platforms/build-for-microcontrollers.html) and [read a button on a Pico 2](platforms/use-pico2-hardware.html).
- [Run a command-line program on Android or the iOS simulator](platforms/build-for-android-and-ios.html).
- [Build the samples from this repository](platforms/build-from-the-repository.html).

## [Retro machines](retro/index.html)

[Run a DOS program](retro/build-for-dos.html) and [draw a picture without flicker](retro/draw-on-vga.html).
On a [Commodore 64](retro/build-for-c64.html), learn to [fit code and data in 50 KB](retro/fit-in-50-kb.html).
For banked memory, try the [Commander X16](retro/build-for-cx16.html).

## [Libraries and interop](libraries/index.html)

- **Run a service.** [Override a default port](libraries/configuration.html),
  [store the data in a database](libraries/databases.html) and
  [find every log entry for one order](libraries/structured-logging.html).
- **Share code.** [Create a library](libraries/create-a-library.html),
  [export functions to other languages](libraries/build-a-native-library.html)
  or [change a rule without rebuilding the program](libraries/run-zeroscript.html).
- **Use native code.** [Call a C function](libraries/call-c-directly.html)
  or [add a routine in C or assembly](libraries/write-c-and-assembly.html).
- **Prepare data before startup.** [Generate code from a file](libraries/generate-code-at-build-time.html)
  or [build a lookup table](libraries/build-tables-at-compile-time.html).
- **Inspect objects.** [Look up properties by name](libraries/use-reflection.html)
  or [print the fields you already know](libraries/walk-a-type-without-reflection.html).

[Browse optional packages](libraries/optional-libraries.html) for compression, caching, HTTP and more.

## Tools

- [Write programs with Claude Code](write-with-claude-code.html): a plugin that teaches an AI
  assistant the rules of zero mode, the targets' commands and which page to read first.
