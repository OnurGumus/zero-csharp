---
title: Your first program
index: 1
---

# Your first program

By the end of this page you'll have a native program that you built, changed and ran on its
own, with no .NET behind it. All you install yourself is the .NET SDK; everything else comes
from NuGet, .NET's package site.

```text
 1. check the .NET SDK         dotnet --version
 2. make a project             dotnet new install ZeroCSharp.Templates
                               dotnet new zero -o Hello   (F#: -lang F#)
                               cd Hello
 3. run it                     dotnet run
 4. read it and change it      one line of Program.cs (or Program.fs)
 5. run the program by itself  bin/Debug/zero03/Hello (Hello.exe on Windows)
```

<a id="what-you-need"></a>

## 1. Check the .NET SDK

You need the **.NET SDK, version 10.0.400 or newer** (a .NET 11 SDK works too), on Linux (x64
or arm64), Windows (x64) or a Mac with Apple Silicon. Check the version:

```bash
dotnet --version
```

If it prints 10.0.4xx or higher, go on to step 2.

If `dotnet` isn't found, install the SDK from [Microsoft's download
page](https://dotnet.microsoft.com/download) first.

**If it prints anything older than 10.0.400**, the build stops with error `ZERO014`. On
Windows or macOS, install the current .NET 10 SDK from the download page above. On Linux it is
usually the distribution's own package (Ubuntu's `apt install dotnet-sdk-10.0`, or Fedora's or
RHEL's), which is the older 10.0.1xx line; install Microsoft's SDK beside it and put it first
on `PATH`:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
export PATH="$HOME/.dotnet:$PATH"
```

The `export` line lasts only for this terminal; add it to your shell profile (`~/.bashrc`, for
example) to keep it.

**On an Intel Mac** programs can't be built. **On Windows arm64** they can't be built yet, but
a program built on another machine for `win-arm64` runs there
([Build for another target](../how-to/platforms/build-for-another-target.html)). Either way,
you can still [try the samples in your browser](browser.html).

## 2. Make a project

Install the project templates (once per machine), then make a project in a new folder,
`Hello`. Pick one language:

```bash
dotnet new install ZeroCSharp.Templates

dotnet new zero -o Hello              # C#
dotnet new zero -lang F# -o Hello     # or F#

cd Hello
```

## 3. Run it

```bash
dotnet run
```

The first run downloads [the Zero C# SDK](../concepts/glossary.html#the-sdk) (the
`ZeroCSharp.Sdk` package) and its compiler, bflat, from NuGet, about 100 MB, so it takes
longer than the next ones. The program asks for your name and greets you:

```text
What's your name? Ann
Hello, Ann!
```

On Linux arm64, the program needs a kernel with 4 KB memory pages (`getconf PAGESIZE` prints
4096); on a kernel with 16 KB or 64 KB pages it doesn't start, and the program has to be
[built from the repository](../concepts/targets.html#in-the-zero-csharp-repository) instead.

## 4. Read it and change it

Open `Program.cs` (or `Program.fs`). This is the whole program:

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

In .NET you'd write `string? name = Console.ReadLine();`. That makes a new string, and in zero
mode [nothing frees it](index.html#the-biggest-difference). Once is fine; in a
loop it adds up. So the template shows the zero-mode habit instead:

- `stackalloc char[64]` makes room for 64 characters on the stack, the memory a method gets
  for its local variables. It goes back by itself when the method ends, here when the
  program does.
- `Span<char>` is a view of that room: a [span](../concepts/glossary.html#span) points at
  characters that live somewhere else, so reading into it makes no new string.
- `In.ReadLine(buffer)` reads a line into the room (`In` is the library's input class,
  [Out and In](../concepts/glossary.html#out-and-in)) and returns the line's length, or `-1`
  when there is no more input. A line longer than 64 characters still returns its full
  length; the buffer keeps its first 64, and the rest is skipped.
- The `switch` picks what to greet: `world` for an empty line or no input (`<= 0`), all 64
  characters when the line was too long, and otherwise just the part that was filled.

</div>

<div class="lang-text" data-lang="fsharp">

In .NET you'd write `let name = Console.ReadLine()`. That makes a new string, and in zero mode
[nothing frees it](index.html#the-biggest-difference). Once is fine; in a loop it
adds up. So the template shows the zero-mode habit instead:

- `Array.zeroCreate<char> 64` makes room for 64 characters. Like any array or object, it stays
  until the program ends, but it's made once and could be reused for every line read.
- `Span<char>(buffer)` is a view of that room: a [span](../concepts/glossary.html#span)
  points at characters that live somewhere else, so reading into it makes no new string.
- `In.ReadLine` reads a line into the room and returns the line's length, or `-1` when there
  is no more input. A line longer than 64 characters still returns its full length; the
  array keeps its first 64, and the rest is skipped.
- `Out.Write` and `Out.Line` are the library's output functions
  ([Out and In](../concepts/glossary.html#out-and-in)); `Out.Write` prints the span's
  characters directly. The program prints `world` for an empty line or no input, and
  otherwise the name, cut at 64 characters.

</div>

Now make it yours. Change `"Hello, "` to `"Welcome, "`, save, and run it again:

```bash
dotnet run
```

```text
What's your name? Ann
Welcome, Ann!
```

## 5. Run the program by itself

`dotnet run` built a native program and put it in `bin/Debug/zero03/`. Run that file directly:

```bash
./bin/Debug/zero03/Hello              # Linux or macOS
```

```powershell
.\bin\Debug\zero03\Hello.exe          # Windows PowerShell
```

That one file is the whole program. The other files in the folder are by-products of the
build: `Hello.dll`, the compiler's IL (in F#, what bflat compiled the program from), `Hello.map` for naming functions in crash traces,
and on Windows `Hello.pdb` for the debugger. The program doesn't need them.

This is a Debug build, made for finding mistakes, so it's bigger and slower than it needs to
be. To share a program, make the Release build:

```bash
dotnet publish                        # bin/Release/zero03/publish/Hello
```

Copy that file to another computer with the same operating system and processor, and it runs
there with no .NET installed, using only the system's own libraries. A few limits apply:
macOS 12 or newer, Linux with glibc (for Alpine, [build with musl](../how-to/platforms/build-for-another-target.html#build-a-static-linux-program)), and on Linux arm64 a kernel
with 4 KB memory pages ([Targets](../concepts/targets.html) has the details for each
system). On a Mac, a copy that arrives by download, AirDrop or mail is quarantined and
blocked; `xattr -d com.apple.quarantine Hello` lets it run. On Linux, a downloaded copy may
need `chmod +x Hello` first.
[How a project builds](../concepts/how-a-project-builds.html#debug-and-release) explains
Debug and Release.

`zero03` in the path is the project's target framework, the zero-mode counterpart of
`net10.0`; the SDK sets it for you ([zero03](../concepts/glossary.html#zero03)). The project
file names that SDK in its `<Project>` line, after a comment (an F# project's file also lists
`Program.fs`):

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
```

## Next

- [Run your first temporary scope](../how-to/memory/temporary-scopes.html).
  Replace the greeting with a loop that counts 1,000 orders and keeps just the total.

- **[Build the quiz](../tutorial/index.html).** Make one project and keep going: read
  answers into a buffer you reuse and decide which ones to keep.
- **[Build for another target](../how-to/platforms/build-for-another-target.html)**, such as
  Windows or WebAssembly, from this same project.
- **[How a project builds](../concepts/how-a-project-builds.html):** Debug and Release, the
  folders the build makes, editors and what `dotnet build` does underneath.

When you need them later:

- [SDK properties](../concepts/sdk-properties.html): every property a project can set, with
  its defaults in Debug and Release.
- [Write a program in F#](../how-to/fsharp/write-fsharp.html), built the same way.
- [Create a reusable library](../how-to/libraries/create-a-library.html) with `dotnet new zerolib`.
- [Debug a program](../how-to/errors/debug-a-program.html) in VS Code; the project's `.vscode`
  folder is already set up for it.
- [Run a language model](../how-to/speed/run-a-language-model.html) with
  `dotnet new zerollama`, or [build a full-stack todo list](../how-to/web/todomvc.html).
- [Write programs with Codex or Claude Code](../how-to/write-with-claude-code.html)
  using the Zero skill bundled with the compatibility checker.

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
