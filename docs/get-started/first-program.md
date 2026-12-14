---
title: Your first program
index: 3
---

# Your first program

Print a line, change it and run the program again. The .NET SDK builds the program.
The executable runs on its own, even on a machine without .NET.

## Make a project

If you already made `Hello` in [Install with dotnet](install-with-dotnet.html), stay in
that folder. Otherwise, [check your SDK version](install-with-dotnet.html#what-you-need)
and run `dotnet new install ZeroCSharp.Templates`. Choose one command below and
then run `cd Hello`.

- C# — `dotnet new zero -o Hello`
- F# — `dotnet new zero -lang F# -o Hello`

The template program asks for a name when it runs. For this first run we'll give it a fixed message instead.
Replace the contents of `Program.cs` or `Program.fs` with the whole example below.
The `./build.sh` comments are for people working in the repository.

<!-- sample: samples/Hello.cs file -->
```csharp
// Example: zero-mode "Hello World" through Console (~12 KB, no .NET runtime).
// Build: ./build.sh Hello
//
// lib/ puts Console in zero mode: Console.WriteLine buffers its text and
// writes it out as UTF-8, without the .NET runtime behind it.

using System;

namespace HelloSample;

public static class Program
{
    public static void Main()
    {
        Console.WriteLine("Hello from zero-mode!");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Hello.fs file -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Example: zero-mode "Hello World" in F#, through printfn (no .NET runtime).
// Hello.cs is the same program in C#. The SDK's tests (fsharp_doc_samples)
// build it as an F# zero project's Program.fs.

printfn "Hello from zero-mode!"
```

## Run it

From the folder containing your project, run the following command.

```bash
dotnet run
```

After any build messages, look for this line.

```text
Hello from zero-mode!
```

**Make it yours.** Change just the words between the quotes to `Hello, Ada!` and run
`dotnet run` again. If you still see a question asking for your name, check that you saved
the file in the same folder as the project you ran.

## Run the executable directly

`dotnet run` built a native executable. Run it a second time without the SDK.

- Linux or Apple Silicon Mac — `./bin/Debug/zero03/Hello`
- Windows PowerShell — `.\bin\Debug\zero03\Hello.exe`

You should see your new greeting again. The program uses the system's C library.
The small zero-mode library linked into the executable supplies the rest.

<div class="lang-text" data-lang="csharp">

`Console.WriteLine` is the call you know from .NET, but no .NET runtime runs behind it. Zero mode
has none: the program is compiled to machine code, and `lib/`, which every zero-mode program is built
with, supplies `Console`. It holds the text in a buffer, encodes it as UTF-8 and writes each line to
standard output in one call. [Coming from .NET](../from-dotnet/what-to-use-instead.html) lists what else `Console`
has, and what it doesn't.

</div>

<div class="lang-text" data-lang="fsharp">

`printfn` is the call you know from F#, but no .NET runtime runs behind it. Zero mode has none: the
program is compiled to machine code, and the SDK's own small FSharp.Core and `lib/` supply what it
calls. `printfn` formats the line in a small buffer it reuses and writes it to standard output in
one call. [Write a program in F#](../how-to/fsharp/write-fsharp.html) lists what else F# has, and what it
doesn't.

</div>

## What next?

[Build the quiz](../tutorial/index.html). You'll change the text on every line, then read
an answer from the keyboard and decide how long to keep it.

<details class="lesson">
<summary>Using the repository or comparing program sizes?</summary>

From the [repository](install.html), run `./build.sh Hello` and `./run.sh Hello` for the
original C# sample. This build optimizes for size and produces about 12 KB on Linux x64.
For an SDK project, `dotnet build -c Release` optimizes the program and omits debug
information. Compare files from the same target and build configuration.

<div class="lang-text" data-lang="fsharp">

The F# program is bigger: built with `-c Release` for `linux-arm64`, 38 KB where the C# one is
16 KB. Most of the difference is `printfn`'s formatter, which reads the format when the program
runs; [`Minimal`](../how-to/libraries/call-c-directly.html), which has no `printfn`, is 18 KB in F# and 15 KB in C#.

</div>

You can also [call C directly](../how-to/libraries/call-c-directly.html),
[build for WebAssembly](webassembly.html) or build the repository sample for [DOS](dos.html).

</details>
