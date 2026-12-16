---
title: Install with dotnet
index: 1
---

# Install with dotnet

This page takes you from nothing to a running program. The program is written in C#, built
with `dotnet build`, and runs on its own: the machine that runs it needs no .NET installed.
A program built this way is called a [zero-mode](../concepts/glossary.html#zero-mode)
program. All you install yourself is the .NET SDK. Everything else comes from NuGet.

## What you need

- **The .NET 10 SDK, version 10.0.400 or newer.** Check with `dotnet --version`.
- **A computer to build on:** Linux (x64 or arm64), Windows (x64) or a Mac with Apple
  Silicon. No Xcode is needed on a Mac.

Two cases need a step more:

- **Linux distributions' own `dotnet` packages** (`apt install dotnet-sdk-10.0` on Ubuntu,
  and Fedora's and RHEL's) are the older 10.0.1xx line. With them the build stops with error
  `ZERO014`. Install Microsoft's SDK beside it and put it first on `PATH`:

  ```bash
  curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
  export PATH="$HOME/.dotnet:$PATH"
  ```
- **On an Intel Mac,** everything except the last step works: the editor, compiling,
  libraries and `dotnet pack`. Building a program stops with an error that says so.

## Make a program

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zero -o Hello
cd Hello
dotnet build
```

The first command installs the project templates. `dotnet new zero` makes a project with
this program in it. It asks for a name, reads it into a buffer on the stack and greets it:

<!-- sample: sdk/ZeroCSharp.Templates/content/zero/Program.cs file -->
```csharp
// A zero-mode program: no .NET runtime and no garbage collector. Console.Write
// and In.ReadLine write and read without allocating; the name is read into a
// stack buffer.
using System;

Console.Write("What's your name? ");
Span<char> buffer = stackalloc char[64];
int length = In.ReadLine(buffer);
// length is -1 at the end of input, and more than the buffer holds when
// the line didn't fit: then keep what did.
ReadOnlySpan<char> name = length switch
{
    <= 0 => "world",
    _ when length > buffer.Length => buffer,
    _ => buffer.Slice(0, length),
};
Console.Write("Hello, ");
Console.Write(name);
Console.WriteLine("!");
```

## Run it

`dotnet build` puts the program in `bin/Debug/zero03/`. Run it from there, or let
`dotnet run` build and run it:

```bash
echo Ann | bin/Debug/zero03/Hello
echo Ann | dotnet run
```

On Windows, in PowerShell:

```powershell
echo Ann | .\bin\Debug\zero03\Hello.exe
```

It prints:

```text
What's your name? Hello, Ann!
```

**Ready to write code?** Keep this folder open and [change the greeting](first-program.html).
The rest of this page is for when you need it.

## What you got

```text
Hello/
  Hello.csproj        names the SDK in its first line
  Program.cs          the program above
  .vscode/            settings for debugging it in VS Code
  bin/Debug/zero03/
    Hello             the native program: copy it anywhere and run it
```

The project file is short. Its first line names [the SDK](../concepts/glossary.html#the-sdk),
the NuGet package that makes `dotnet build` produce a native program:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.25.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
```

On the first build, the SDK downloads the compiler for your machine,
[bflat](../concepts/glossary.html#bflat), in a second package
(`ZeroCSharp.Bflat.linux-x64`, `linux-arm64`, `win-x64` or `osx-arm64`). It brings its own
linker too, which is why nothing else needs installing.

`zero03` in the path is the project's target framework, where an ordinary .NET project has
`net10.0`. It keeps ordinary .NET packages out of the project: they need .NET's libraries,
which a zero-mode program doesn't have ([zero03](../concepts/glossary.html#zero03)).

The `.vscode` folder is set up for stepping through the program in VS Code:
[Debug a program](../how-to/errors/debug-a-program.html).

## Build for another target

The `ZeroTarget` property picks what to build for. By default it's the machine you build on.
Each target's program goes in a folder named after it, so programs for several targets sit
side by side:

```bash
dotnet build -p:ZeroTarget=win-x64        # bin/Debug/zero03/win-x64/Hello.exe
dotnet build -p:ZeroTarget=linux-arm64    # bin/Debug/zero03/linux-arm64/Hello
dotnet build -p:ZeroTarget=osx-arm64      # bin/Debug/zero03/osx-arm64/Hello
dotnet build -p:ZeroTarget=uefi-x64       # bin/Debug/zero03/uefi-x64/Hello.efi
dotnet build -p:ZeroTarget=c64            # bin/Debug/zero03/c64/Hello.prg
```

Every machine you can build on builds for Linux, Windows (x64 and arm64) and macOS on Apple
Silicon, and for the other targets in the table below.

| `ZeroTarget` | Makes | More |
|---|---|---|
| `linux-x64`, `linux-arm64` | a Linux program, needing only the C library | [Your first program](first-program.html) |
| `osx-arm64` | a macOS program for Apple Silicon, macOS 12 or newer; no Mac or Xcode needed to build it | [Call C libraries](../how-to/platforms/call-c-libraries.html#macoss-c-library) |
| `win-x64`, `win-arm64` | a Windows program | [Targets](../concepts/targets.html#windows-x64-and-arm64) |
| `iossimulator-arm64`, `android-arm64` | a command-line program for the iOS simulator or Android | [Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) |
| `uefi-x64`, `uefi-arm64` | a program the PC's firmware starts, with no operating system | [Build for UEFI](../how-to/platforms/build-for-uefi.html) |
| `wasm` | a WebAssembly module, for WASI or a web page | [Build for WebAssembly](../how-to/web/build-for-webassembly.html) |
| `c64`, `cx16` | a program for the Commodore 64 or the Commander X16 | [Build for the Commodore 64](../how-to/retro/build-for-c64.html) |
| `pico2`, `r4` | a program for the Raspberry Pi Pico 2 or the Arduino Uno R4; `dotnet run` runs it in QEMU | [Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html) |
| `dotnet` | an ordinary .NET program, run by .NET's runtime | [Build for .NET](../how-to/platforms/build-for-dotnet.html) |

- Pick the target with `ZeroTarget`, also for your own machine
  (`-p:ZeroTarget=linux-x64`). The SDK refuses `-r` and `RuntimeIdentifier` with error
  `ZERO030`.
- `dotnet clean` removes the programs of every target.
- DOS and RISC-V can't be built with the SDK:
  [install from the repository](install.html) for those.
  [Targets](../concepts/targets.html) says which targets are tested and how.

### Targets that download tools

`wasm`, `c64`, `cx16`, `pico2` and `r4` need more than bflat. A second compiler,
[NativeAOT-LLVM](../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets), does
the first half, and a C compiler for that machine finishes: the WASI SDK,
[llvm-mos](https://llvm-mos.org/) or
[Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain).

The first build for such a target downloads them, from 150 MB to a few hundred, from the
tools' own releases. Each download is checked against the hash the SDK names. It is kept for
every project after that, in a cache in your user folder:

| System | Cache folder |
|---|---|
| Linux, macOS | `~/.cache/zerocsharp/tools` (or `$XDG_CACHE_HOME/zerocsharp/tools`) |
| Windows | `%LOCALAPPDATA%\ZeroCSharp\tools` |
| any | the folder in `ZERO_TOOLS_CACHE`, when it is set |

- **On a Mac, Docker has to be running.** Microsoft publishes no NativeAOT-LLVM for Apple
  Silicon, so the build runs its Linux version in a container. Docker Desktop works, and so
  do free alternatives such as [Colima](https://github.com/abiosoft/colima)
  (`brew install colima docker`, then `colima start`) or Podman with a `docker` link. The
  project and the NuGet package cache must be in folders the container can mount.
- **Linux arm64 can't build for the C64 or the X16:** llvm-mos has no build for it.

## Debug and Release

`dotnet build` and `dotnet run` make a Debug build. `-c Release` makes a Release build.

| | Debug | Release |
|---|---|---|
| Optimized | no: a debugger stops on every line and shows every variable | yes |
| Memory checks | on the desktops (see below) | off |
| Use it to | write and debug | time and ship |

Zero-mode programs can group allocations in an [arena](../concepts/glossary.html#arena) and
free them all at once. On the desktops, Debug builds check arenas for misuse. One check makes
freed arena memory unreadable, so a use after free stops the program instead of reading
stale data. On
arm64, a Debug build also lists what the program leaked when `Main` returns.
[Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows both, and
[Debug a program](../how-to/errors/debug-a-program.html) sets up the debugger.

`dotnet publish` builds Release and copies the program to the publish folder. The program
needs nothing next to it, unless a C library it links with has a file for run time, like
SDL's `SDL3.dll` on Windows: that's copied too.

[SDK properties](sdk-properties.html) lists every property a project can set, with its
default in Debug and Release.

## Editors

VS Code with the C# extension has been checked on a Mac and works with these projects,
including the [debugging setup](../how-to/errors/debug-a-program.html) the templates bring.
Other editors, and VS Code on Linux and Windows, haven't been checked yet.

If your editor and `dotnet build` disagree about an error, `dotnet build` is right.
[Editors and the compiler version](#editors-and-the-compiler-version) says why they can.

## Next

- [Your first program](first-program.html) uses the `Hello` folder you just made.
- [Build the quiz](../tutorial/index.html) to read answers into a reusable buffer.
- [Create a reusable library](../how-to/libraries/create-a-library.html): `dotnet new zerolib`, references and
  packages.
- [Write a program in F#](../how-to/fsharp/write-fsharp.html): `dotnet new zero -lang F#` makes an F#
  project, built the same way.
- [Run a language model](../how-to/speed/run-a-language-model.html): `dotnet new zerollama` makes a
  program that tells stories with a small language model compiled into it.
- [Build a full-stack todo list](../how-to/web/todomvc.html) with the C# and F# `zerotodo`
  templates in the repository build.
- [Write programs with Claude Code](#write-programs-with-claude-code), with a plugin that
  knows the rules of zero mode.

## Details

### What dotnet build does

It compiles your code twice:

```text
 your .cs files ──▶ C# compiler ──▶ Hello.dll    errors and editor checks
        │                                         (not a program you run)
        └─────────▶ bflat ────────▶ Hello         the native program
```

1. The C# compiler compiles it against the library, the way your editor sees it, into an IL
   `.dll`. C# errors come from here. `System.Reflection`, or any other .NET API that zero
   mode doesn't have, is an error here.
2. bflat compiles the same sources into the native program, with the library and any
   [zero libraries](../how-to/libraries/create-a-library.html) the project references.

Both compile with the project's `LangVersion`, `Features` and `DefineConstants`. bflat runs
again only when a source, a referenced library or a property changed.

- **The target framework is always the SDK's.** A project that sets `TargetFramework` gets
  error `ZERO001`. For zero mode and .NET together, use `ZeroTargets` with `dotnet`, or
  `TargetFrameworks` with `zero03` and `net11.0`
  ([Build for several targets](../how-to/platforms/build-for-several-targets.html)).
- **The C# compiler is pinned** to the one bflat uses (Roslyn 5.12). So C# 15's unions and
  the [memory safety rules](../concepts/safety-rules.html) work in `dotnet build` whatever
  your SDK's own compiler is.
- **The SDK runs source generators of its own** where .NET would use reflection or a
  marshaller. A generator of your own runs the same way, from a project or a NuGet package
  ([Generate code at build time](../how-to/libraries/generate-code-at-build-time.html)).

| You write | The SDK's generator | Page |
|---|---|---|
| `[LibraryImport]` | makes the call into C | [Call C libraries](../how-to/platforms/call-c-libraries.html) |
| a `[JsonSerializable]` context for `JsonSerializer` | writes the serializer; a member it can't serialize yet is error `ZERO019` | [Turn objects into JSON and back](../how-to/text/serialize-json.html) |
| `new XmlSerializer(typeof(T))` | writes the serializer; a type or member it can't serialize is error `ZERO020` | [Turn objects into XML and back](../how-to/text/serialize-xml.html) |

### Editors and the compiler version

Editors check code with the C# compiler they bundle, not the pinned one. An editor whose
compiler is older than Roslyn 5.12 can mark C# 15 features as errors that `dotnet build`
accepts, and a newer one may treat preview features a little differently. For example, the
C# extension for VS Code, version 11.9.41, bundles Roslyn 5.14.

### Where it is tested

The packages are tested on GitHub's Windows and macOS runners, and on Ubuntu 22.04 and
24.04, Debian 12 and Fedora 41 with nothing but the .NET SDK installed.

### Changes between SDK versions

- **`zero03`** means zero mode with the library format of SDK 0.3. Libraries packed with SDK
  0.1 or 0.2 (target framework `zero01` or `zero02`) need re-packing for 0.3. That was the
  last forced one: from 0.3 on, the framework changes only when the library format breaks,
  not with every release.
- **`ZeroTarget=wasm`** exists from SDK 0.22.0 on.
- **`-r` and `RuntimeIdentifier`** were silently ignored when choosing the target by SDK
  0.22.0 and earlier. Later versions stop with `ZERO030`.

## Write programs with Claude Code

An AI assistant that knows .NET writes zero-mode code the way it writes .NET code, and much of
that compiles and gives the right output while doing something else here. In a test, an
assistant without guidance read input with `Console.ReadLine()` in a loop. The program built and
printed the right totals, but it needed 274 MB for a million lines, because nothing frees those
strings. The same task written with `In.ReadLine` into a buffer needed 1.7 MB. Those numbers come
from a single measurement with SDK 0.17.0, not a sample that CI checks, but the cause is the one
[Memory](../concepts/memory.html) describes: what `new` makes is never freed.

This repository is a [Claude Code](https://claude.com/claude-code) plugin marketplace with one
plugin, `zero-csharp`. Its skill holds the rules the compiler doesn't catch and the commands for
each target, and maps each topic to the page of these docs and the sample to read before writing
code. It reads them from a shallow copy of the repository, which it keeps in
`~/.cache/zero-csharp` and refreshes once a day. Install it in Claude Code:

```text
/plugin install zero-csharp --marketplace OnurGumus/zero-csharp
```

On a Claude Code older than 2.1.275, add the marketplace first:

```text
/plugin marketplace add OnurGumus/zero-csharp
/plugin install zero-csharp@zero-csharp
```

From a shell, the same is `claude plugin marketplace add OnurGumus/zero-csharp`, then
`claude plugin install zero-csharp@zero-csharp`. In the Claude desktop app,
**Customize > Plugins > Add marketplace** takes the same `OnurGumus/zero-csharp`.

To offer the plugin to everyone who clones your project, put both the marketplace and the plugin
in the project's `.claude/settings.json`. Claude Code asks each of them to install it once they
trust the folder:

```json
{
  "extraKnownMarketplaces": {
    "zero-csharp": {
      "source": { "source": "github", "repo": "OnurGumus/zero-csharp" }
    }
  },
  "enabledPlugins": { "zero-csharp@zero-csharp": true }
}
```

Claude Code uses the skill by itself when a project uses `ZeroCSharp.Sdk` or you ask for a
zero-mode program, and `/zero-csharp:zero-csharp` starts it by name. It needs `git` to fetch the
docs. On Windows its fetch script needs Git Bash or WSL; without them Claude runs `git clone`
itself, or reads this site.

New versions of the plugin come with the marketplace: `/plugin marketplace update zero-csharp`
fetches them, or turn on auto-update for the marketplace under **/plugin > Marketplaces**. The
docs it reads are refreshed by the skill itself, without updating anything.
