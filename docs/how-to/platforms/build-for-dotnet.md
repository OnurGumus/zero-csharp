---
title: Build for .NET
index: 4
---

# Build for .NET

The same project that gives you a small native program can also be built as an ordinary .NET program. You don't need a
second copy of the code. This is useful for three things:

- **Find a bug.** You get .NET's debugger and profilers.
- **Compare.** If the native program and the .NET program give different results, you know where to look.
- **Share code.** A library can serve [zero programs](../../concepts/zero-mode.html) and ordinary .NET projects.

You need the .NET SDK 11, on Linux or macOS. **On Windows** you also need a Zero SDK newer than 0.27.0. With 0.27.0 the build
stops there with error ZERO016.

## Build and run

This program counts the words in a file:

```csharp no-sample
using System;
using System.IO;

string text = File.ReadAllText(args[0]);
int words = text.Split(' ').Length;
Console.WriteLine($"{words} words");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System.IO

[<EntryPoint>]
let main args =
    let text = File.ReadAllText args[0]
    let words = text.Split(' ').Length
    printfn "%d words" words
    0
```

The file `notes.txt` has five words on two lines:

```text
one two three
four five
```

The project is called `MyApp`, and its project file has nothing special in it. Build the native program and run it:

```bash
dotnet build
bin/Debug/zero03/MyApp notes.txt
```

```text
4 words
```

Four is wrong. Is that a mistake in the program, or does the native build behave differently from .NET? Add
`-p:ZeroTarget=dotnet` to build the same code for .NET:

```bash
dotnet build -p:ZeroTarget=dotnet
dotnet bin/Debug/net11.0/MyApp.dll notes.txt
```

```text
4 words
```

Both give 4, so the mistake is in the program: it splits the text only at spaces, and not at the end of a line. If only the
native program had been wrong, you would have a small example of a difference between the two builds.

Your editor can now debug the program like any other .NET program. [Use .NET's
debugger](../errors/debug-a-program.html#use.nets-debugger-instead) shows how.

**A good result on .NET doesn't prove that the native program is right.** .NET has a garbage collector, so it hides mistakes with
memory. [What is different on .NET](differences-on-dotnet.html) lists what you can't test there.

### Choose .NET for every build

If you don't want to write `-p:ZeroTarget=dotnet` each time, put a file named `Directory.Build.props` next to the project:

```xml
<Project>
  <PropertyGroup>
    <ZeroTarget>dotnet</ZeroTarget>
  </PropertyGroup>
</Project>
```

The project file itself is the wrong place for it, because the SDK has to know the target before it reads your project.

To build the native program and the .NET program with one command, use `ZeroTargets` instead. [Build for several
targets](build-for-several-targets.html) shows how.

<a id="two-modes-whose-task"></a>

## Choose whose types you use

Zero has its own `Task`, `Stream`, `Socket`, timers and `Console`. They have the same names as the types of .NET, which is why
ordinary code compiles in zero mode. In a build for .NET, both kinds exist. The property
[`ZeroDotnetTypes`](../../concepts/glossary.html#zerodotnettypes) says which ones your code gets:

| | `Zero` (the default) | `Net` |
|---|---|---|
| `Task`, streams, sockets, `Console` | Zero's | .NET's |
| `Task.Run` | starts a [fiber](../../concepts/glossary.html#fiber), and one fiber runs at a time | uses the thread pool, so work runs in parallel |
| Good for | debugging, because the program behaves like the native one | libraries that other .NET code calls |
| Works together with other .NET libraries | not if they take or return a `Task` or a stream | yes |

Arenas, fibers, channels and [`Catch.Run`](../../concepts/glossary.html#catch.run) are there in both.

So keep the default when you look for a bug in a program, and choose `Net` when you write a library for everyone:

```bash
dotnet build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

You can also set `ZeroDotnetTypes` in the project file.

<a id="libraries"></a>

## Make a library

Whether a project can be a library depends on the language and on the types you chose:

| | C# | F# |
|---|---|---|
| `Zero` | no libraries, only programs | libraries for F# programs that are also built with `Zero` |
| `Net` | libraries for every .NET project | libraries for every .NET project |

With `Net`, the result is an ordinary .NET library. A C# console program that has never heard of Zero can use it. `dotnet pack`
makes the package:

```bash
dotnet pack -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

The package names the Zero library it needs as a dependency, so a project that installs yours gets both.

**Use the same `ZeroDotnetTypes` in a program and in all its Zero libraries.** Otherwise the program would contain Zero's library
twice, each with its own `Arena` type. The SDK stops such a build with error ZERO016.

One package can serve zero programs and .NET programs together. [Make a library for zero programs and .NET
programs](build-for-several-targets.html#make-a-library-for-zero-programs-and.net-programs) shows the project file.

### In F#

- With `Zero`, you have Zero's `task`, `async`, `MailboxProcessor`, `temporary { }` and `arena frame { }`.
- With `Net`, `task` and `async` are the ones of FSharp.Core. `temporary { }` and `arena frame { }` don't exist. Write
  `use scope = Temporary.Open()` in code that is built for both.
- `[<Safety "why">]` and `[<RequiresUnsafe>]` work in both, and so does the check of unsafe calls (ZERO007).

<a id="publish-with-nativeaot"></a>

## Publish without the .NET runtime

The program above needs an installed .NET to run. .NET can also make a single native program itself. This is called
NativeAOT:

```bash
dotnet publish -c Release -p:ZeroTarget=dotnet -p:PublishAot=true
bin/Release/net11.0/osx-arm64/publish/MyApp notes.txt
```

`osx-arm64` is a Mac with Apple Silicon. On other machines the folder is called `linux-x64`, `win-x64` and so on.

This is still a .NET program, with .NET's garbage collector inside. It works with both kinds of types, and Zero's library
causes no trim or AOT warnings.

If the program uses fibers, channels or `await` on Zero's tasks, it needs SDK 0.22.0 or newer. With 0.21.0 it stops at the first
fiber with a `PlatformNotSupportedException`.

## Files next to the program

- **`libzerocompat.dylib`** (macOS) or **`libzerocompat.dll`** (Windows, with an SDK newer than 0.27.0) is a small native library.
  Zero's files, sockets and console call functions of the C library of Linux, and this file provides them on the other systems.
  Keep it with the program. `dotnet publish` copies it for you.
- With an SDK newer than 0.27.0, a build without a runtime identifier also has a `runtimes` folder with the Windows files. The
  same output then runs on Windows, even if you built it on Linux or macOS.

<a id="whats-different-on.net"></a>
<a id="threadstatic-fields"></a>
<a id="objects-move"></a>

## See also

- [What is different on .NET](differences-on-dotnet.html): memory, errors, `[ThreadStatic]` fields and objects that move.
- [Create a library](../libraries/create-a-library.html): make a library and share it as a package.
- [Write F#](../fsharp/write-fsharp.html): what F# has in zero mode.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- In C#, a project's own types take the place of .NET types with the same name, but the types of a referenced library don't. So with
  `Zero`, a C# program compiles the library's source into itself. F# prefers the referenced types, so F# projects use one
  assembly, `ZeroCSharp.Dotnet`. With `Net` no name is taken twice, and both languages use `ZeroCSharp.Dotnet.Net`.
- `dotnet/README.md` lists every sample check that comes out differently on .NET, and why.
