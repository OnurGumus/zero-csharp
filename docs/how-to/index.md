---
title: Task guides
index: 0
---

# Task guides

Each guide here shows how to do one thing, with a small program that you can run. They are in
groups, and each group's page lists all its guides. Under each group below are the ones that
people need most often.

If you are new here, do these two first:

1. [Your first program](../get-started/install-with-dotnet.html): make a project, build it and
   run it.
2. [The quiz tutorial](../tutorial/index.html): learn how a program uses memory when there is no
   garbage collector. Most of the guides build on that idea.

If you have a .NET program that you want to move, start with [From
.NET](../from-dotnet/index.html).

## [Memory and collections](memory/index.html)

In a native program nothing collects garbage, so you decide when memory is freed.

- [Free temporary objects together](memory/temporary-scopes.html), at the end of a block. This is
  the first tool to try in a loop or a server.
- [Choose a collection](memory/choose-a-collection.html): a list, a dictionary, a queue and
  others.
- [Work with an arena](memory/work-with-an-arena.html), when the end of a block isn't the right moment.
- [Find leaks](memory/find-memory-leaks.html): see which line of the program keeps taking memory.

## [Text and data formats](text/index.html)

- [Read input](text/read-input.html) that a person types.
- [Format text](text/format-text.html): numbers, columns and dates.
- [Turn objects into JSON and back](text/serialize-json.html).

## [Files, processes and time](system/index.html)

- [Read and write files](system/read-and-write-files.html).
- [Read the command line and set an exit code](system/use-the-environment.html).
- [Start another program](system/start-programs.html) and read what it prints.
- [Work with dates and times](system/work-with-dates-and-times.html).

## [Network and security](network/index.html)

- [Serve an HTTP API](network/serve-http.html).
- [Send requests with HttpClient](libraries/optional-libraries.html#http-and-https).
- [Let users sign in](network/protect-routes.html), and protect the routes that need it.
- [Use network sockets](network/use-the-network.html) for other protocols.

## [Concurrency](concurrency/index.html)

- [Use async and await](concurrency/use-async-and-await.html) when the program waits for several
  things.
- [Run a loop on every processor](concurrency/run-in-parallel.html) when a long calculation should use all
  processor cores.

## [Errors and checks](errors/index.html)

- [Recover from errors](errors/recover-from-errors.html). A `catch` block doesn't run in a native
  program, so read this before you write error handling.
- [Debug a program](errors/debug-a-program.html): stop on a line, or find where a program
  crashed.
- [Let the build check your code](errors/check-at-build-time.html): what the `ZERO` warnings
  mean.

## [F#](fsharp/index.html)

- [Write F#](fsharp/write-fsharp.html): what works, and what is different from F# on .NET.

Most other guides show their examples in both languages. Choose C# or F# above the code.

## [Platforms](platforms/index.html)

- [Build for another target](platforms/build-for-another-target.html): make a Windows program on
  a Mac, for example.
- [Build for several targets](platforms/build-for-several-targets.html) with one command.
- [Call C libraries](platforms/call-c-libraries.html).
- [Make a game window](platforms/make-a-game-window.html).
- [Build for microcontrollers](platforms/build-for-microcontrollers.html), such as the Raspberry
  Pi Pico 2.

## [The web](web/index.html)

- [Build for WebAssembly](web/build-for-webassembly.html).
- [Make web components](web/make-web-components.html): run C# or F# in a page, without a
  JavaScript framework.

## [Libraries and interop](libraries/index.html)

- [Create a library](libraries/create-a-library.html) and share it as a package.
- [Optional libraries](libraries/optional-libraries.html): packages for HTTP, compression,
  caching and more.
- [Use a database](libraries/databases.html).

## [Speed and math](speed/index.html)

- [Use SIMD](speed/use-simd.html): calculate several numbers with one instruction.
- [Run code on the GPU](speed/run-code-on-the-gpu.html).

## [Retro machines](retro/index.html)

- [Build for the Commodore 64](retro/build-for-c64.html).
- [Build for the Commander X16](retro/build-for-cx16.html).
- [Build for DOS](retro/build-for-dos.html).

## Use an AI assistant

- [Write programs with Codex or Claude Code](write-with-claude-code.html): give the assistant a
  skill that knows this library.
