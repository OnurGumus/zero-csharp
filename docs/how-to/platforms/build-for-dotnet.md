---
title: Build for .NET
index: 2
---

# Build for .NET

A word counter gives 19 on a file where you expected 20. You'd like
to stop at a breakpoint and inspect the last word in the .NET debugger.
You can do that without maintaining a second copy of the program.

Build with `ZeroTarget=dotnet` and feed both builds the same file.
If both give 19, check the counting logic first. If only the native
build gives 19, you now have a small input that exposes a difference
between the builds.

Be careful what you conclude from a successful .NET run. Its garbage
collector can keep a list alive after the point where an arena would
have freed it in zero mode. Test memory lifetimes on the native build.

```text
                    one project, one source
                   /                       \
   dotnet build (zero mode)          dotnet build -p:ZeroTarget=dotnet
          |                                   |
   native binary, no runtime          .NET program (net11.0)
   arenas, no garbage collector       .NET's runtime, debugger, profilers
   Linux, macOS, Windows, Android,    Linux, macOS and Windows
   UEFI, WebAssembly, C64, boards     any .NET project can use its libraries
```

It needs the .NET SDK 11 and runs on Linux, macOS and Windows (x64 and arm64). On macOS and
Windows the build puts a small native library next to the program, `libzerocompat.dylib` or
`libzerocompat.dll`: the library's files, sockets and console call Linux's C library functions, and
it answers for them. `dotnet publish` copies it too, so there is nothing to install. A build
without a runtime identifier has `libzerocompat.dll` for each architecture under `runtimes`, on
Linux and macOS too, so its output also runs on Windows.

## Build and run

```bash
dotnet build -p:ZeroTarget=dotnet
dotnet bin/Debug/net11.0/MyApp.dll
```

The target has to be known before the project's own properties are read, so pass it on the command
line, as here, or set it in a `Directory.Build.props` next to the project:

```xml
<Project>
  <PropertyGroup>
    <ZeroTarget>dotnet</ZeroTarget>
  </PropertyGroup>
</Project>
```

`dotnet run -p:ZeroTarget=dotnet` and the debugger in your editor work as for any .NET program.

To build the native program and the .NET one together, list both in the project with `ZeroTargets`
(`linux-x64;dotnet`); [Build for several targets](build-for-several-targets.html) shows how, and how
one package serves zero programs and .NET programs alike.

### Publish with NativeAOT

The library makes no code while the program runs, so the .NET build can also be published as a
NativeAOT program, in both [modes](#two-modes-whose-task), without a trim or AOT warning from the
library. A program that uses [fibers](../../concepts/glossary.html#fiber) (`Fiber.Run`,
channels, `await` on the library's tasks) needs SDK 0.22.0 or later for that: with 0.21.0, a
project that sets `PublishAot` stops at its first fiber with `PlatformNotSupportedException`,
even under `dotnet run`.

```bash
dotnet publish -c Release -p:ZeroTarget=dotnet -p:PublishAot=true
bin/Release/net11.0/osx-arm64/publish/MyApp
```

The folder is named after the machine's runtime identifier: `linux-x64`, `win-x64` and so on
elsewhere.

An ordinary .NET project with `PublishAot` can also use a zero library built for .NET
([Libraries](#libraries)), which is how [Port a .NET program](../../from-dotnet/port-a-dotnet-program.html) moves a
program to zero mode one component at a time.

## Two modes: whose `Task`

The library has its own `Task`, streams, sockets, timers and `Console`, with the same names as
.NET's, because that's what lets zero programs use `async` and `await`, files and sockets. On
.NET you choose which ones a project gets, with the
[`ZeroDotnetTypes`](../../concepts/glossary.html#zerodotnettypes) property:

```text
  ZeroDotnetTypes=Zero (the default)        ZeroDotnetTypes=Net
  ----------------------------------        -------------------
  the library's Task, streams, sockets      .NET's Task, streams, sockets
  Task.Run starts a fiber                   Task.Run uses the thread pool
  behaves as the native program does        works with any .NET library
  libraries: F# only, for zero programs     libraries: C# or F#, for anyone
```

- **`Zero`** is the default, and the one to debug with: the program runs as it does natively, with
  `Task.Run` starting a fiber, one fiber running at a time, and a socket letting the others run.
  Its types aren't .NET's, though, so it can't take a `Task` from another .NET library.
- **`Net`** gives the project .NET's own types and keeps the rest of the library: arenas' API,
  fibers, channels, [`Catch.Run`](../../concepts/glossary.html#catch.run), collections. It's
  further from the native program (`Task.Run` runs in parallel, for one), and it's the mode for
  a library meant for other .NET code.

```bash
dotnet build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

## Libraries

How the library reaches the program decides what can be a library:

| | C# | F# |
|---|---|---|
| `Zero` | the library is compiled into the program; no libraries | the library is one assembly (`ZeroCSharp.Dotnet`); F# libraries for F# zero programs |
| `Net` | the library is one assembly (`ZeroCSharp.Dotnet.Net`) | the same assembly |

C# only lets a project's own types take the place of .NET's types of the same name, so with `Zero`
a C# program compiles the library in. F# takes a referenced assembly's type over .NET's, so F#
projects can share one copy. With `Net` nothing in the library has a .NET type's name, and C# and
F# projects share one copy too.

The SDK adds the package itself. A library packed with `dotnet pack` lists it as a dependency, so a
project that installs the library gets it too:

```bash
dotnet pack -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

A library built with `Net` is an ordinary .NET library: a C# console app that doesn't use the zero
SDK at all can install it and call it.

A program and the zero libraries it uses must be built in the same mode. A library built the
other way would bring a second copy of the library, with its own `Arena` type and fiber
scheduler, so the SDK stops the build (error ZERO016).

In F#:

- With `Zero`, the library supplies `task`, `async`, `MailboxProcessor`,
  `temporary { }` and `arena frame { }`.
- With `Net`, use the standard FSharp.Core builders and `use scope = Temporary.Open()`
  for shared code. The two Zero scope builders are absent.
- `[<Safety "why">]` and `[<RequiresUnsafe>]` work in both, and so does the unsafe-call check
  (ZERO007).

## What's different on .NET

The GC owns objects inside [temporary scopes](../memory/temporary-scopes.html).
`Temporary.Open()` does nothing on this target. Run the native SDK build to
check for escapes and reads after disposal.

The program does the same things, with these exceptions:

| | Zero mode | On .NET |
|---|---|---|
| Objects made with `new` | freed by an [arena](../../concepts/glossary.html#arena), or never | .NET's garbage collector frees them |
| Arena memory (spans, buffers, scratch) | native memory, freed by the arena | the same |
| An arena's `maxCapacity` | caps the arena and the objects made in its scope | caps the arena only |
| A program that slowly runs out of memory | shows it | hides it |
| `Arena.PageProtection` | on in Debug builds on a desktop | always `None` |
| `catch`, `finally`, `using` between a throw and `Catch.Run` | skipped | run |
| A null dereference | comes back to `Catch.Run`, except on UEFI | comes back to `Catch.Run` |
| Fibers | one system thread takes turns | one system thread per fiber, one runs at a time |
| `[ThreadStatic]` fields | shared by the fibers of a thread | copied to the fiber taking its turn |
| Cryptography and TLS | the library's | .NET's |
| Cultures | invariant; about 80 built in, carried when the program names one | invariant mode; .NET's cultures if the project opts in |
| An object's address | stays put | moves (see [Objects move](#objects-move)) |

The rows in more detail:

- **Arenas don't hold objects.** `AllocateObjectsHere` has no effect: objects go to .NET's garbage
  collector. Arena memory itself (spans, buffers, scratch) is still native memory, freed by the
  arena.
- **One place to look up native libraries.** .NET lets each program set one function that finds the
  libraries its `DllImport`s name, and here the library has set it already, to find `libc`. So
  `NativeLibrary.SetDllImportResolver` throws for the program's own assembly. Set
  `NativeResolver.Other` to the same function instead: it's asked for every other name. (Inside
  `#if ZERO_DOTNET`, as the native targets link their libraries when the program is built.)
- **A budget doesn't limit objects.** An arena's `maxCapacity` caps what is allocated in the arena
  itself, and past it an arena made with `throwOnOutOfMemory` throws `OutOfMemoryException` as in zero
  mode. But the objects a request makes go to the garbage collector whatever their scope, so a request
  that builds a huge list never [runs out of its budget](../errors/recover-from-errors.html#out-of-memory).
  .NET has no limit for one piece of code's objects; `GCHeapHardLimit` caps the whole process.
- **`Arena.PageProtection` stays at `None`.** Its fault handler would take page faults away from .NET's
  runtime, so on .NET setting it does nothing, as on a system without page protection.
- **Memory problems don't show.** Zero mode never frees an object outside an arena, so a program can
  slowly run out of memory natively. On .NET the collector frees those objects and hides the
  problem. Check memory on the native targets, not here.
- **A throw unwinds.** `catch` and `finally` blocks and `using` disposals between a throw and
  `Catch.Run` run on .NET; zero mode jumps over them. A null dereference comes back to `Catch.Run`
  in both, except in zero mode on UEFI (see
  [Null references and division by zero](../errors/recover-from-errors.html#null-references-and-division-by-zero)).
- **Fibers are threads.** Each fiber is a system thread, and only one runs at a time, so the
  program behaves the same. A switch costs about a microsecond, and a call that blocks in .NET or the
  system (`Thread.Sleep`) holds up the other fibers.
- **Cryptography and TLS are .NET's.** Hashes, ciphers, certificates and `SslStream` are the
  platform's own, not the library's. `SslStream` runs over the library's sockets.
- **Cultures need opting in.** A program runs in .NET's invariant globalization mode, where strings
  compare by character code as in zero mode. A program that names cultures sets
  `InvariantGlobalization` to `false` in its project, and on Linux then needs ICU installed.

### `[ThreadStatic]` fields

In zero mode the fibers of a thread share its `[ThreadStatic]` fields, being that thread. On
.NET each fiber is a thread of its own, so code written when compiling copies the fields from the
thread giving up the turn to the one taking it. That covers the library's fields and, with the
library's own types (`Zero`), the program's.

A field is copied in one of two ways:

- in a `partial` part of its type;
- through `[UnsafeAccessor]` when its type isn't `partial` (or the field is `readonly`, an
  auto-property's, or in a `file` class).

When neither works, the build warns with ZERO024, and the field stays each fiber's own:

- `[UnsafeAccessor]` can't reach a field whose type is private to its class, nor a field of a
  struct;
- a field whose type is a struct, other than a number, a pointer or an enum, isn't carried;
- nor is a field of a generic class.

The warning says what to change (usually: declare the type `partial`).

## Objects move

In zero mode an object stays where it was made, so code may keep its address. .NET's collector moves
objects, and an address kept across a move points at other memory: the program compiles, and fails
rarely and far from the cause. The library was changed where it did this. Your own code is yours
to check. On .NET, don't:

- keep a pointer from `Unsafe.AsPointer` to a field or an array element past the statement that uses
  it;
- use a pointer from `fixed` after the `fixed` block;
- store a reference as a number (`Unsafe.As<T, nint>`) and turn it back later.

To find such code, run the program with `ZERO_GC_STRESS=1` in the environment. The collector then
moves every object every few milliseconds, so a kept address shows itself quickly:

```bash
ZERO_GC_STRESS=1 dotnet bin/Debug/net11.0/MyApp.dll
```

See also: [Write F#](../fsharp/write-fsharp.html), [Create a reusable library](../libraries/create-a-library.html), and
[Debug a program](../errors/debug-a-program.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The repository's `dotnet/README.md` lists every sample check that comes out differently on
.NET, and why.
