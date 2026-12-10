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
  sequences, maps and sets, libraries and native libraries, the memory to watch, and what's missing.

## [Memory and collections](memory/index.html)

- [Choose a collection](memory/choose-a-collection.html): .NET's `List<T>` and `Dictionary`, or the arena
  collections `ArenaList`, `Dict`, `RefList`, `StrDict` and `RefDict`, keys for objects, and copying a
  collection into another arena.
- [Keep a string](memory/keep-a-string.html): copy a line or a scratch result into an arena that lives long
  enough, and collect such strings in a list or map.
- [Query data without allocating](memory/query-data.html): `Where`, `Select`, `Sum` and query syntax over
  spans with `lib/Seq.cs`, as fast as a loop or on every processor, tuples instead of anonymous
  types, and checking that a loop allocates nothing.
- [Pass structs by reference](memory/pass-structs-by-ref.html): allocate a struct in an arena, pass it with
  `ref` and `in`, return a ref, and keep the ref from outliving a list's buffer or an arena scope.
- [Free memory yourself](memory/free-memory-yourself.html): `NativeMemory.Alloc` and `Free` for a block with
  its own lifetime, a struct that frees it with `using`, and what nothing checks.
- [Catch arena mistakes](memory/catch-arena-mistakes.html): turn on `Arena.DebugChecks`, `GuardPages` and
  `GuardOverruns`, name your arenas, and see what the library stops the program for.

## [Text and data formats](text/index.html)

- [Read input from the user](text/read-input.html): read a line into a buffer with `In.ReadLine`, and handle
  the end of input, lines that don't fit, and numbers; or read raw bytes with `In.Read`.
- [Format text](text/format-text.html): `$"..."` with alignment and number formats, written to stdout, into an
  arena string or into a `StrBuilder`.
- [Match text with regular expressions](text/match-patterns.html): compile a pattern into an arena, find
  matches and groups without allocating, and what the subset can't say.
- [Read and write JSON](text/read-and-write-json.html): `Utf8JsonWriter` and `Utf8JsonReader`, as in .NET:
  JSON written and read a token at a time, with .NET's escaping, numbers and error messages.
- [Turn objects into JSON and back](text/serialize-json.html): `JsonSerializer` with a
  `[JsonSerializable]` context, as in .NET's source-generated mode, since there is no reflection.
- [Read and write XML](text/read-and-write-xml.html): `XmlReader`, `XmlWriter`, `XmlDocument` and
  `XDocument`, as in .NET.
- [Turn objects into XML and back](text/serialize-xml.html): `XmlSerializer`'s attributes, with
  the code written by a source generator at build time.

## [Files, processes and time](system/index.html)

- [Read and write files](system/read-and-write-files.html): whole files in one call, an open file read and
  written piece by piece, and what differs on each target.
- [Work with paths and directories](system/work-with-paths-and-directories.html): the parts of a path,
  `Path.Combine` and `Normalize`; creating, listing and deleting directories.
- [Use streams](system/use-streams.html): `Stream`, `MemoryStream` and `FileStream`, as in .NET, with
  buffers of a size you choose, from an arena.
- [Start programs](system/start-programs.html): `Process.Run`, `RunAndCaptureText` and `Process`, as in
  .NET 11: arguments, standard streams, timeouts, signals and pipes between programs.
- [Read environment variables and exit](system/use-the-environment.html): `Environment.GetEnvironmentVariable`,
  `Environment.Exit` from anywhere, the processor count and `NewLine`.
- [Work with dates and times](system/work-with-dates-and-times.html): `DateTime`, `DateTimeOffset`,
  `DateOnly`, `TimeOnly`, `TimeSpan` and time zones, as in .NET, with local time from the system.
- [Use the clock and random numbers](system/use-the-clock-and-random-numbers.html): measure a duration, tell
  the date and time, and roll dice with numbers that are the same on every target.

## [Network and security](network/index.html)

- [Use the network](network/use-the-network.html): TCP and UDP sockets, `TcpListener`, `TcpClient` and
  `Dns`, as in .NET, with a fiber per connection.
- [Connect with TLS (HTTPS)](network/use-https.html): `SslStream` over a connection, as in .NET: a TLS 1.3
  handshake that checks the server's certificate, then encrypted reads and writes.
- [Use cryptography](network/use-cryptography.html): SHA-2, HMAC, HKDF, ChaCha20-Poly1305, AES-GCM and
  X25519 with .NET's names, random bytes from the system, an encrypted stream over a connection, and
  checking signatures and certificate chains.

## [Concurrency](concurrency/index.html)

- [Run a loop in parallel](concurrency/run-in-parallel.html): `Parallel.For` over every processor, sharing a total
  with `Interlocked`, and one arena per thread.
- [Run green threads](concurrency/use-fibers.html): many fibers on one thread, each on its own stack, taking
  turns; channels between them, sleeping, and what they share.

## [Errors and checks](errors/index.html)

- [Recover from errors](errors/recover-from-errors.html): `Catch.Run` gets back what a `throw` threw, and
  closes the files and sockets left open, instead of the program ending.
- [Debug a program](errors/debug-a-program.html): breakpoints and variables in VS Code with CodeLLDB or on the
  command line, unoptimized Debug builds, and strings and spans shown as text.

## [Speed and math](speed/index.html)

- [Use SIMD](speed/use-simd.html): `Vector128` and `Vector256` without run-time CPU detection, the `-m` flags,
  and the ready-made kernels in `lib/Kernels.cs`.
- [Work with tensors and matrices](speed/use-tensors.html): `Tensor<T>` and `TensorSpan<T>` as in .NET,
  broadcasting, views that share memory, matrix products, and freeing the temporaries.
- [Run code on the GPU](speed/run-code-on-the-gpu.html): C# kernels on an Apple Silicon Mac's GPU through
  Metal (or, newer, an NVIDIA GPU through CUDA), threadgroup memory and barriers, 2D grids, atomics, and when a launch is worth it.
- [Run a language model](speed/run-a-language-model.html): a small Llama-style model, compiled into the
  program, telling stories on every target, DOS and UEFI included.

## [The web](web/index.html)

- [Make web components](web/make-web-components.html): a page module from a `.csproj`, a Kanban board
  with Lit for the view and C# for the state, and custom elements written in C#.
- [Build for WebAssembly](web/build-for-webassembly.html): a WASI program from a `.csproj`, run with
  wasmtime, and what differs from the native build.

## [Platforms](platforms/index.html)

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

- [Create a reusable library](libraries/create-a-library.html): a folder in `libs/` that every program can use,
  how it's built, and how to design its API for zero mode.
- [Build a native library](libraries/build-a-native-library.html): a `.so`, `.dylib` or `.dll` that .NET
  (`[DllImport]`) and C programs call, its exports, and the limits that carry over.
- [Write C and assembly](libraries/write-c-and-assembly.html): a routine in C or assembly for the targets that
  need it, C# for the rest, picked at build time by a feature switch.
- [Generate code at build time](libraries/generate-code-at-build-time.html): a source generator of your own
  that reads a file while the program builds and hands it over as constants, on every target.
