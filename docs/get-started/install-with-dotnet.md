---
title: Your first program
index: 1
---

# Your first program

On this page you make a small program that asks for your name and greets you. You run it, change it, and
then run the finished file on its own, without .NET. The only thing you install yourself is the .NET SDK.

<a id="what-you-need"></a>

## 1. Check the .NET SDK

You need the **.NET SDK, version 10.0.400 or newer**. A .NET 11 SDK works too. Your computer must be a Linux
machine (x64 or arm64), a Windows x64 machine, or a Mac with Apple Silicon. Check the version:

```bash
dotnet --version
```

If it prints `10.0.400` or a higher number, go on to step 2.

If your terminal can't find `dotnet`, install the SDK from
[Microsoft's download page](https://dotnet.microsoft.com/download). If the number is lower, see
[The .NET SDK is too old](#the-net-sdk-is-too-old) at the end of this page.

## 2. Make a project

A project starts from a **template**, a set of ready-made files. Install the templates first. You do this
only once per computer:

```bash
dotnet new install ZeroCSharp.Templates
```

Then make a project in a new folder called `Hello`, and go into that folder:

```bash
dotnet new zero -o Hello
cd Hello
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new zero -lang F# -o Hello
cd Hello
```

## 3. Run it

```bash
dotnet run
```

The first run takes longer than the later ones, because it downloads the Zero C# SDK and its compiler from
NuGet, .NET's package site. Together they are about 100 MB. Then the program asks for your name. Type one and
press Enter:

```text
What's your name? Ann
Hello, Ann!
```

## 4. Read it and change it

Open `Program.cs` or `Program.fs`. This is the whole program:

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

<div class="fs-alt"></div>

<!-- sample: sdk/ZeroCSharp.Templates/content/zero-fs/Program.fs file -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
open System

Out.Write "What's your name? "
let buffer = Array.zeroCreate<char> 64
let length = In.ReadLine(Span<char>(buffer))
Out.Write "Hello, "
if length <= 0 then Out.Write "world"
else Out.Write(ReadOnlySpan<char>(buffer, 0, min length buffer.Length))
Out.Line "!"
```

<div class="lang-text" data-lang="csharp">

On .NET you would probably write `string? name = Console.ReadLine();`. That works here too. But it makes a
new string, and a zero program has no garbage collector to remove the string when you are done with it. The
string [stays in memory until the program ends](index.html#the-biggest-difference). For one name that is no
problem. In a program that reads a million lines it is. The template therefore shows the way that makes no
string at all:

- `stackalloc char[64]` makes room for 64 characters. The room is on the **stack**, the memory where a method
  keeps its local variables. It is given back automatically when the method ends.
- `Span<char>` is the type of `buffer`. A **span** points at characters that are stored somewhere else, here in
  that room, and knows how many there are.
- `In.ReadLine(buffer)` reads one line and puts its characters into the buffer. `In` is a class in zero mode's
  own library for reading input. The method returns the length of the line, or `-1` when there is no more
  input.
- The `switch` decides what to print after `Hello, `. If the line was empty or there was no input, it is
  `world`. If the line was longer than 64 characters, it is the first 64, because the rest didn't fit. In all
  other cases it is `buffer.Slice(0, length)`, the part of the buffer that was filled.

</div>

<div class="lang-text" data-lang="fsharp">

On .NET you would probably write `let name = Console.ReadLine()`. That works here too. But it makes a new
string, and a zero program has no garbage collector to remove the string when you are done with it. The string
[stays in memory until the program ends](index.html#the-biggest-difference). For one name that is no problem.
In a program that reads a million lines it is. The template therefore shows a way that makes no new string for
a line:

- `Array.zeroCreate<char> 64` makes an array with room for 64 characters. The array also stays until the
  program ends, but it is made only once. A program that reads many lines can use the same array for all of
  them.
- `Span<char>(buffer)` makes a **span**. A span points at characters that are stored somewhere else, here in the
  array, and knows how many there are. It doesn't copy them.
- `In.ReadLine` reads one line and puts its characters into the array. `In` is a class in zero mode's own library
  for reading input. The method returns the length of the line, or `-1` when there is no more input.
- `Out.Write` and `Out.Line` print text. `Out` is the library's class for output. `Out.Line` also ends the line.
- The `if` decides what to print after `Hello, `. If the line was empty or there was no input, it is `world`.
  Otherwise it is the part of the array that was filled. `min length buffer.Length` is there for a line longer
  than 64 characters: only the first 64 fit.

</div>

Now change the program. Replace the greeting `Hello` with `Welcome`:

```csharp no-sample
Console.Write("Welcome, ");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="one line of the template, changed for the exercise"
Out.Write "Welcome, "
```

Save the file and run it again with `dotnet run`:

```text
What's your name? Ann
Welcome, Ann!
```

## 5. Run the program by itself

`dotnet run` did two things: it built the program, and then it started it. The program is an ordinary file on
your disk, and you can start it yourself, without `dotnet`:

```bash
./bin/Debug/zero03/Hello              # Linux or macOS
```

```powershell
.\bin\Debug\zero03\Hello.exe          # Windows PowerShell
```

This one file is the whole program. The folder also holds some other files that the build made, such as
`Hello.dll` and `Hello.map`. The program doesn't need them to run.

`zero03` in the path is the name that a zero project uses where a .NET project has `net10.0`.

You have now built a program that runs without .NET.

**Next, [build the quiz](../tutorial/index.html).** It starts from a project like this one and explains, step by
step, how a longer program uses its memory.

## Give the program to somebody else

The program you just ran is a **Debug** build. It contains extra checks and information that help you find
mistakes, so it is larger and slower than it has to be. For other people, make a **Release** build:

```bash
dotnet publish
```

The file is `bin/Release/zero03/publish/Hello` (`Hello.exe` on Windows). Copy it to another computer with the
same operating system and the same kind of processor, and start it there. That computer doesn't need .NET.

A few things to know about the other computer:

- **Mac.** It needs macOS 12 or newer. A program that arrives by download, AirDrop or mail is blocked at first.
  This command allows it: `xattr -d com.apple.quarantine Hello`.
- **Linux.** A downloaded copy may need `chmod +x Hello` before it can start. The program uses glibc, the C
  library of most Linux systems. Alpine Linux has another one, so for Alpine
  [build a static program](../how-to/platforms/build-a-static-linux-program.html).
- **Linux on arm64.** The system must use memory pages of 4 KB. `getconf PAGESIZE` prints `4096` if it does.

To make a program for a different system, for example a Windows program on a Mac, see
[Build for another target](../how-to/platforms/build-for-another-target.html).

## If something goes wrong

<a id="the-net-sdk-is-too-old"></a>

### The .NET SDK is too old

If the SDK is older than 10.0.400, the build stops with this error:

```text
error ZERO014: ZeroCSharp.Sdk needs the .NET SDK 10.0.400 or newer
```

On Windows or macOS, install the current SDK from
[Microsoft's download page](https://dotnet.microsoft.com/download).

On Linux the old version usually comes from the system's own package, for example `apt install dotnet-sdk-10.0`
on Ubuntu, or the packages of Fedora and RHEL. Those are the older 10.0.1xx versions. Install Microsoft's SDK
beside it, and let your terminal find the new one first:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
export PATH="$HOME/.dotnet:$PATH"
```

The `export` line works only in the terminal where you type it. To keep it, add it to your shell's settings
file, for example `~/.bashrc`.

### The computer can't build programs

- **A Mac with an Intel processor** can't build zero programs.
- **Windows on arm64** can't build them yet. It can run a program that was built on another computer for
  [`win-arm64`](../how-to/platforms/build-for-another-target.html).

On both you can still [run the samples in your browser](browser.html).

### The program doesn't start on Linux arm64

Some arm64 Linux systems use memory pages of 16 KB or 64 KB, and the program doesn't start there. To check,
run `getconf PAGESIZE`; it should print `4096`. For the other sizes the program has to be
[built from the repository](../concepts/how-each-target-is-built.html#in-the-zero-csharp-repository).

## What is in the project file

You don't have to change this file for the tutorial. This is `Hello.csproj` without its comment. An F#
project's file also lists `Program.fs`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
```

The first line is what makes this a zero project. It names `ZeroCSharp.Sdk`, the NuGet package that changes what
`dotnet build` does, and its version. [How a project builds](../concepts/how-a-project-builds.html) explains the
build, its folders, and Debug and Release in detail.

## More pages for later

- [SDK properties](../concepts/sdk-properties.html): every setting a project file can have.
- [Debug a program](../how-to/errors/debug-a-program.html) in VS Code. The project already contains the settings
  for it, in its `.vscode` folder.
- [Write a program in F#](../how-to/fsharp/write-fsharp.html): what works in F# and what differs.
- [Create a library](../how-to/libraries/create-a-library.html) that several programs can use.
- [Build a todo list web application](../how-to/web/todomvc.html), or
  [run a small language model](../how-to/speed/run-a-language-model.html).
- [Write programs with Codex or Claude Code](../how-to/write-with-claude-code.html), with instructions for the
  AI tool that know about zero mode.

<script>
// Sections that moved off this page: an old link to one of them goes on to its new place.
(function () {
  var moved = {
    'what-you-got': '../concepts/how-a-project-builds.html#what-the-project-holds',
    'build-for-another-target': '../how-to/platforms/build-for-another-target.html',
    'targets-that-download-tools': '../how-to/platforms/build-for-another-target.html#targets-that-download-tools',
    'debug-and-release': '../concepts/how-a-project-builds.html#debug-and-release',
    'editors': '../concepts/how-a-project-builds.html#editors',
    'details': '../concepts/how-a-project-builds.html',
    'what-dotnet-build-does': '../concepts/how-a-project-builds.html#what-dotnet-build-does',
    'editors-and-the-compiler-version': '../concepts/how-a-project-builds.html#editors',
    'where-it-is-tested': '../concepts/how-a-project-builds.html#where-it-is-tested',
    'changes-between-sdk-versions': '../concepts/how-a-project-builds.html#changes-between-sdk-versions',
    'write-programs-with-claude-code': '../how-to/write-with-claude-code.html'
  };
  var target = moved[location.hash.slice(1)];
  if (target) location.replace(target);
})();
</script>
