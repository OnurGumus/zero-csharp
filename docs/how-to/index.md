---
title: Task guides
index: 0
---

# Task guides

Each guide reaches one goal: the steps, the code, and what to watch out for. If you haven't built a
program yet, start with [Get started](../get-started/index.html); for a longer walk through one program,
the [tutorial](../tutorial/index.html) builds a quiz step by step. Coming from .NET? Start with
[From .NET](../from-dotnet/index.html), which maps what you know to what is here.

## [F#](fsharp/index.html)

- [Write a program in F#](fsharp/write-fsharp.html): an `.fsproj` with the same SDK, `printf`, lists,
  sequences, maps and sets, Thoth.Json, libraries and native libraries, the memory to watch, and
  what's missing.
- [F# async, tasks and agents](fsharp/fsharp-async-and-agents.html): `task { }`, `async { }` and
  `MailboxProcessor` on fibers, what differs from .NET, and a scope per message for agents that run
  for long.

## [Memory and collections](memory/index.html)

- [Run ordinary .NET code in an arena](memory/run-dotnet-code-in-an-arena.html): your `List<T>`, `Dictionary` and string code,
  unchanged, inside an object scope that frees what it made; `Arena.CopyOut` to keep a result, and
  caches filled on first use.
- [Choose a collection](memory/choose-a-collection.html): .NET's `List<T>` and `Dictionary`, or the arena
  collections `ArenaList`, `Dict`, `RefList`, `StrDict` and `RefDict`, how they differ, keys for
  objects, and copying a collection into another arena.
- [Use scratch memory](memory/use-scratch-memory.html): `Arena.Scratch` for memory needed only while a call
  runs, where .NET would use `ArrayPool` or a temporary `List<T>`: spans, lists, dictionaries and
  text the compiler keeps from escaping.
- [Keep a string](memory/keep-a-string.html): copy a line, a scratch result or a string from an object
  scope into an arena that lives long enough, and collect such strings in a list or map.
- [Remove items one by one](memory/remove-items-one-by-one.html): `Pool<T>` and `Handle<T>` for items that come and
  go, handles that can't reach the wrong item, and `ArenaLinkedList<T>`.
- [Find a route on a changing map](memory/road-map.html) uses pools and handles to find a detour
  when a town disappears.
- [Query data without allocating](memory/query-data.html): `Where`, `Select`, `Sum` and query syntax with
  `lib/Seq.cs` in place of LINQ, as fast as a loop or on every processor, tuples instead of
  anonymous types, and checking that a loop allocates nothing.
- [Pass structs by reference](memory/pass-structs-by-ref.html): allocate a struct in an arena, pass it with
  `ref` and `in`, return a ref, and keep the ref from outliving a list's buffer or an arena scope.
- [Free memory yourself](memory/free-memory-yourself.html): `NativeMemory.Alloc` and `Free` for a block with
  its own lifetime, a struct that frees it with `using`, what differs from .NET and what nothing
  checks.
- [Catch arena mistakes](memory/catch-arena-mistakes.html) shows how to catch stale references
  and writes before or after a buffer.
- [Check ownership and borrowing](memory/check-ownership.html) with `[Owned]`, `[Borrowed]`
  and DotNetProve to find uses after a handoff or scope disposal.
- [Find memory leaks](memory/find-memory-leaks.html) helps locate missing calls to `Destroy`, growing
  arenas and objects that accumulate on the heap.
- [Test memory usage](memory/test-memory-usage.html) shows how to enforce a budget and check a loop
  for allocations or growth.
- [Check that a method never allocates or waits](memory/check-a-method-never-allocates.html):
  mark a method `[NoAlloc]` or `[NoLock]` and the build warns when anything it calls
  allocates or waits for a lock.

## [Text and data formats](text/index.html)

- [Read input from the user](text/read-input.html): read a line into a buffer with `In.ReadLine`, and handle
  the end of input, lines that don't fit, and numbers; or read raw bytes with `In.Read`.
- [Format text](text/format-text.html): `$"..."`, `ToString` and `string.Format` with .NET's number
  formats, written to stdout without a string, into an arena string or into a `StrBuilder`.
- [Match text with regular expressions](text/match-patterns.html): compile a pattern into an arena, find
  matches and groups without allocating, and what the subset can't say.
- [Read and write JSON](text/read-and-write-json.html): `Utf8JsonWriter` and `Utf8JsonReader`, as in .NET:
  JSON written and read a token at a time, with .NET's escaping, numbers, dates and error messages.
- [Use JSON documents](text/use-json-documents.html): `JsonDocument` to look at JSON in any order, and
  `JsonNode` to change it or build it in code, as in .NET.
- [Turn objects into JSON and back](text/serialize-json.html): `JsonSerializer` with a
  generated `[JsonSerializable]` context in C# and Thoth.Json in F#.
- [Read and write XML](text/read-and-write-xml.html): `XmlReader`, `XmlWriter`, `XmlDocument` and
  `XDocument`, as in .NET.
- [Turn objects into XML and back](text/serialize-xml.html): `XmlSerializer`'s attributes, with
  the code written by a source generator at build time.
- [Use cultures and sort text](text/use-cultures-and-sort-text.html): `CultureInfo` with about 80
  built-in cultures, Turkish casing, sorting in a language's order, and number and date formats of
  your own.

## [Files, processes and time](system/index.html)

- [Read and write files](system/read-and-write-files.html): .NET's whole-file calls, an open file read and
  written piece by piece, copying and moving, and what differs on each target.
- [Work with paths and directories](system/work-with-paths-and-directories.html): the parts of a path,
  `Path.Combine` and `Normalize`; creating, listing and deleting directories, and the names that
  differ from .NET's.
- [Use streams](system/use-streams.html): `Stream`, `MemoryStream` and `FileStream`, as in .NET, with
  buffers of a size you choose, from an arena.
- [Start programs](system/start-programs.html): `Process.Run`, `RunAndCaptureText` and `Process`, as in
  .NET 11: arguments, standard streams, timeouts, signals and pipes between programs.
- [Read arguments, environment variables and exit](system/use-the-environment.html): `args`,
  `Environment.GetEnvironmentVariable`, `Environment.Exit` from anywhere, and what to use for the
  members that aren't here.
- [Work with dates and times](system/work-with-dates-and-times.html): `DateTime`, `DateTimeOffset`,
  `DateOnly`, `TimeOnly`, `TimeSpan` and time zones, as in .NET; reading ISO 8601 dates, `Stopwatch`,
  and `Clock` for small targets.
- [Use random numbers](system/use-random-numbers.html): `Random.Shared`, signed seeds and
  reproducible xoshiro sequences with `SeededRandom`.

## [Network and security](network/index.html)

- [Use the network](network/use-the-network.html): TCP and UDP sockets, `TcpListener`, `TcpClient` and
  `Dns`, as in .NET, with a fiber or an async method per connection.
- [SQLite and PostgreSQL](libraries/databases.html) with parameters and transactions.
- [Optional libraries](libraries/optional-libraries.html): every NuGet package, with compression, caching and HTTP.
- [Serve an HTTP API](network/serve-http.html) with a native C# or F# application.
- [Connect with TLS (HTTPS)](network/use-https.html): `SslStream` over a connection, as in .NET: a TLS 1.3
  handshake that checks the server's certificate, then an HTTP request written by hand.
- [Use cryptography](network/use-cryptography.html): SHA-2, HMAC, HKDF, ChaCha20-Poly1305, AES-GCM and
  X25519 with .NET's names, random bytes from the system, an encrypted stream over a connection,
  checking signatures and certificate chains, and what .NET has that isn't here.

## [Concurrency](concurrency/index.html)

- [Choose threads, fibers or tasks](concurrency/run-in-parallel.html): which tool for which job, what .NET's
  `Task.Run`, `Thread` and `Parallel` become here, `Parallel.For` with `Interlocked` and `lock`, a
  blocking call on another thread, and a task completed from another thread.
- [Run green threads](concurrency/use-fibers.html): many fibers on one thread, each on its own stack, taking
  turns; channels and pipes between them, sleeping, stack sizes, and finding a fiber that never yields.
- [Use async and await](concurrency/use-async-and-await.html): `Task`, `ValueTask` and `async` methods on fibers,
  awaiting a channel, `SemaphoreSlim`, cancellation, timers and `TimeProvider`, and what differs from
  .NET's thread pool.

## [Errors and checks](errors/index.html)

- [Recover from errors](errors/recover-from-errors.html): `Catch.Run` where .NET has `try`/`catch`: it
  gets back what a `throw` threw, and closes the files and sockets left open, instead of the
  program ending.
- [Catch null references and faults](errors/catch-null-references.html): a null dereference or a division
  by zero comes back to `Catch.Run` as .NET's exception, and where it can't.
- [Debug a program](errors/debug-a-program.html): breakpoints and variables in VS Code with CodeLLDB or on
  the command line, the checks Debug builds turn on, crash traces, and profiling.
- [Let the build check your code](errors/check-at-build-time.html): the SDK's warnings for a static filled
  on first use (ZERO025), a handler that allocates or waits (ZERO027) and an arena shared between
  threads (ZERO028).
- [State and prove contracts](errors/prove-with-contracts.html): `System.Diagnostics.Contracts` as in .NET,
  and the repository's Z3 prover, which looks for an input that breaks them.

## [Speed and math](speed/index.html)

- [Use SIMD](speed/use-simd.html): `Vector128` and `Vector256` (no `Vector<T>`) on every target, hardware
  intrinsics without run-time CPU detection, the `-m` flags, and the ready-made kernels in
  `lib/Kernels.cs`.
- [Work with tensors and matrices](speed/use-tensors.html): `Tensor<T>` and `TensorSpan<T>` as in .NET,
  broadcasting, views that share memory, matrix products, and freeing the temporaries.
- [Run code on the GPU](speed/run-code-on-the-gpu.html): C# kernels compiled at build time, where .NET has
  ILGPU or ComputeSharp: an Apple Silicon Mac's GPU through Metal (or an NVIDIA GPU through CUDA),
  threadgroup memory and barriers, 2D grids, atomics, and when a launch is worth it.
- [Run a language model](speed/run-a-language-model.html): a small Llama-style model, compiled into the
  program, telling stories on every target, DOS and UEFI included.

## [The web](web/index.html)

- [Make web components](web/make-web-components.html): a page module from a `.csproj`, a Kanban board
  with Lit for the view and C# for the state, and custom elements written in C#.
- [Build for WebAssembly](web/build-for-webassembly.html): a WASI program from a `.csproj`, run with
  wasmtime, and what differs from the native build.

## [Platforms](platforms/index.html)

- [Build for another target](platforms/build-for-another-target.html): `ZeroTarget` builds the same
  project for Windows, WebAssembly, the C64 and the rest, and the tools some targets download.
- [Build for several targets](platforms/build-for-several-targets.html): `ZeroTargets` builds Linux, Windows,
  the C64 and .NET from one `dotnet build`, compiling once for the native ones; one package for zero
  and .NET programs.
- [Build for .NET](platforms/build-for-dotnet.html): the same project as an ordinary .NET program, for .NET's
  debugger and profilers, two modes for whose `Task` it gets, libraries any .NET project can use,
  and what differs.
- [Make a game window](platforms/make-a-game-window.html): a window, drawing and the keyboard with SDL 3 from
  NuGet, shipping it, and bindings for another C library with `ZeroLinkLibrary`.
- [Build for UEFI](platforms/build-for-uefi.html): programs the firmware starts with no operating system, running
  them in QEMU, and booting a real PC from a USB stick.
- [Build for microcontrollers](platforms/build-for-microcontrollers.html): the Raspberry Pi Pico 2 and the
  Arduino Uno R4, in QEMU or on a real Pico 2, and RISC-V; what fits in their RAM and flash, and why
  `float` beats `double` there.
- [Use the Pico 2's hardware](platforms/use-pico2-hardware.html): pins, buses, timers, PIO, both
  cores and USB, with the names `System.Device.Gpio` uses.
- [Build for Android and the iOS simulator](platforms/build-for-android-and-ios.html): command-line
  programs (not MAUI apps) run through adb or `xcrun simctl`, built on any machine.
- [Call C libraries](platforms/call-c-libraries.html): `[DllImport]` and `[LibraryImport]` bound when
  linking, with no marshalling; linking a library, and macOS's C functions.
- [Build from the repository](platforms/build-from-the-repository.html): a clone of the repository and
  its scripts, for DOS and RISC-V or for working on zero-csharp itself.

## [Retro machines](retro/index.html)

- [Build for DOS](retro/build-for-dos.html): the toolchain, the emulators, memory, input from a file, and
  running a program on a real machine.
- [Draw on the VGA screen](retro/draw-on-vga.html): graphics mode, colors, drawing a frame without flicker,
  and reading the keyboard under DOS.
- [Build for the Commodore 64](retro/build-for-c64.html): building with `dotnet build`, running in VICE
  and on a real machine, a game, the screen, sprites and the keyboard.
- [Fit in 50 KB](retro/fit-in-50-kb.html): the C64's memory, what each feature costs, and the stacks.
- [Build for the Commander X16](retro/build-for-cx16.html): the same pipeline for a 65C02 with 38 KB of directly
  addressable RAM, banked RAM for data and code, files on the SD card, and running a program in x16emu
  (community-maintained).

## [Libraries and interop](libraries/index.html)

- [Run rules with ZeroScript](libraries/run-zeroscript.html) with a fuel budget,
  explicit permissions and asynchronous host functions.
- [Create a reusable library](libraries/create-a-library.html): a folder in `libs/` that every program can use,
  how it's built, and how to design its API for zero mode.
- [Call C directly](libraries/call-c-directly.html) to print a message with the C library's `puts`.
- [Build a native library](libraries/build-a-native-library.html): a `.so`, `.dylib` or `.dll` that .NET
  (`[DllImport]`) and C programs call, its exports, and the limits that carry over.
- [Write C and assembly](libraries/write-c-and-assembly.html): a routine in C or assembly for the targets that
  need it, C# for the rest, picked at build time by a feature switch.
- [Generate code at build time](libraries/generate-code-at-build-time.html): a source generator of your own
  that reads a file while the program builds and hands it over as constants, on every target.
- [Use reflection in zero mode](libraries/use-reflection.html) to inspect properties, invoke methods
  and constructors, or create F# union cases for selected types.
- [Walk a type without reflection](libraries/walk-a-type-without-reflection.html): shapes written at build
  time that print, hash or hand any value to a visitor of your own, in C# and F#.
- [Build tables at compile time](libraries/build-tables-at-compile-time.html): lookup tables in the
  program's data instead of built at startup, `[Comptime]` and ZERO017, and tables in F#.

## Tools

- [Write programs with Claude Code](write-with-claude-code.html): a plugin that teaches an AI
  assistant the rules of zero mode, the targets' commands and which page to read first.
