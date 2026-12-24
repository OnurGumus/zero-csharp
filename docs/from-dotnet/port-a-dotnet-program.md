---
title: Port a .NET program
index: 3
---

# Port a .NET program

You have a C# or F# program that runs on .NET, and you want to run it in [zero mode](../concepts/zero-mode.html), as one native
file without the .NET runtime. This page takes you through the work in five steps, in the order in which you meet the problems.
At the end is a table of the usual build errors.

Two pages are worth your time before you start:

- [Your first port](first-port.html) makes the same changes in a program of 30 lines, and explains why each one is needed. This
  page is the short version, for a program of your own.
- [Check compatibility](check-compatibility.html) shows a tool that reads your project and lists the places that need attention. It
  changes nothing.

If your application is large, don't convert everything at once. [Move a large application in parts](port-in-parts.html) keeps
it working on .NET the whole time. You use the steps below for each part.

<a id="step-1-make-the-project-build"></a>

## Step 1: change the project file

You need the .NET SDK 10.0.400 or newer. This is a normal project file for .NET:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
  </ItemGroup>
</Project>
```

And this is the same project for zero mode:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
  </ItemGroup>
</Project>
```

What changed:

- **The first line** names another SDK, `ZeroCSharp.Sdk`. It is a NuGet package, and `dotnet` downloads it by itself.
- **`TargetFramework` is gone**, because the SDK sets it. If you leave it in, the build stops with error ZERO001.
- **`ImplicitUsings` is gone** (C# only). .NET adds lines such as `using System;` to every file for you. A zero project doesn't, so
  write the `using` lines that you need at the top of each file.

Build and run as before:

```bash
dotnet run
```

The native program is in `bin/Debug/zero03/`.

## Step 2: replace what doesn't exist

The library has the common types of .NET, such as `Dictionary`, `File`, `string` and LINQ, but not all of them. If something is
missing, you get an ordinary compile error. For example, `Environment.WorkingSet` gives CS0117, because `Environment` has no such
member here.

What to do depends on what is missing:

| Missing | Do this |
|---|---|
| A type or method of .NET | Look it up in [What to use instead](what-to-use-instead.html). Most have a replacement with the same or a similar name. |
| `Type.GetProperties`, `Activator.CreateInstance` | For types that you choose, use [`Reflect.GetProperties<T>()` or `Reflect.GetConstructors<T>()`](../how-to/libraries/use-reflection.html). |
| `Emit`, `dynamic` | Write the calls yourself, or let a [source generator](../how-to/libraries/generate-code-at-build-time.html) write them during the build. |
| JSON that finds the properties by itself | Use a [generated context](../how-to/text/serialize-json.html). In F# you can also write encoders and decoders. |
| `%A` in F# | Print the fields one by one, with a format for each. |
| A function or module of FSharp.Core | A zero program gets a smaller FSharp.Core. The [F# guide](../how-to/fsharp/write-fsharp.html) lists what it has. |
| A type from a NuGet package or another project | It needs a version for zero mode ([`zero03`](../concepts/glossary.html#zero03)). If there is none, port that part too, or replace it. |

Repeat this until the project builds. [Build errors](#build-errors) below explains the less obvious messages.

<a id="step-3-handle-errors-without-catch"></a>

## Step 3: replace the catch blocks

This problem doesn't show up in the build. `try` and `catch` compile, but **a `catch` block never runs** in zero mode, and neither does
`with` in an ordinary F# `try`. When something throws, the program prints the message and ends.

Search your code for `catch`, or for `with` in F#. For each one, decide which of these it is:

**An error that you expect**, such as text that isn't a number. Don't throw at all. Use a method that returns the answer, such as
`int.TryParse`, or return a value that says what went wrong, such as an F# `Result`. This works the same way on .NET.

**An error that you can't prevent**, such as a missing file. Run the code with [`Catch.Run`](../concepts/glossary.html#catch.run). It
returns the exception, or `null` if there was none. Here `Report` reads a file and may throw:

<!-- sample: samples/FirstPort.cs catch-run -->
```csharp
Exception? error = Catch.Run(static () =>
    Console.Write(Report(Missing, 3)));
if (error is FileNotFoundException)
    Console.WriteLine($"no report: {Missing} isn't there");
else if (error != null)
    throw error;   // not the failure we expected: pass it on
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs catch-run -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
match Catch.Run(fun () -> Console.Write(report missing 3)) with
| null -> ()
| :? FileNotFoundException -> printfn "no report: %s isn't there" missing
| error -> raise error
```

Handle the exceptions that you expect, and throw the others again, as in the last lines. Otherwise you hide mistakes in the program.

Two more things to look for:

- **Cleanup code is skipped.** A throw goes directly to `Catch.Run`. The `finally` blocks and the ends of `using` on the way don't run.
  Put cleanup that must happen after `Catch.Run`. You don't have to do this for files and sockets that were opened inside:
  `Catch.Run` closes them.
- **Some F# code needs no change.** Inside `task { }`, `backgroundTask { }` and `async { }`, `try` and `with` work.

[Recover from errors](../how-to/errors/recover-from-errors.html) has more examples.

<a id="step-4-stop-the-leaks-where-they-matter"></a>
<a id="find-the-repeated-allocation"></a>
<a id="put-the-copy-in-a-temporary-scope"></a>

## Step 4: free memory where it matters

This one doesn't show up in the build either. There is no garbage collector, so an object normally stays in memory until the program
ends. How much work that means depends on the program:

| Your program | What to do |
|---|---|
| does one job and ends, such as a command-line tool | Usually nothing. All memory is freed at the end. |
| repeats work in a loop | Put the work of one round in a temporary scope. |
| is a web server | Each request gets its own memory, which is freed after the answer. Look only at what your code keeps from one request to the next ([Serve an HTTP API](../how-to/network/serve-http.html)). |

A **temporary scope** marks what you create after it as temporary. At the end of the block, the memory can be used again:

```csharp no-sample
for (int i = 0; i < copies; i++)
{
    string heading = headings[i % 2];
    using var scope = Temporary.Open();
    string copy = heading + report;   // temporary
    length += copy.Length;            // a number, so it can stay
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the loop of samples/FirstPort.fs, without its measurements"
for i in 0 .. copies - 1 do
    let heading = headings[i % 2]
    use scope = Temporary.Open()
    let copy = heading + text           // temporary
    length <- length + copy.Length      // a number, so it can stay
```

The build checks the scope. If something temporary could be used after the scope, for example because you store it in a static field,
you get error ZERO035. If you call something that the build can't check, you get ZERO036. [Free memory with a temporary
scope](../how-to/memory/temporary-scopes.html) explains both, and what else you can use.

In the example, the file stays the same. Read it and count the words
once, outside the loop. Only the personalized copy needs a temporary
scope. Putting the file reader and word counter inside it would cause
ZERO036 because the checker can't follow all those calls.

If each iteration reads a different file, the whole report has to be
freed each time. An **object scope** does that. The build doesn't check
it, so it accepts any code. You make one arena, a block of memory, and
pass it to the function that does the work:

```csharp no-sample
static void PrintReport(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: the report is printed here, and nothing keeps it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Console.Write(Report(path, 3));
}   // the text, the words and the report are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "the report is printed here, and nothing keeps it">]
let printReport (work: Arena) (path: string) =
    arena work {
        Console.Write(report path 3)
    }   // the text, the words and the report are freed here
```

Without it, each report leaves a little more than 4 KB. With it, 100
reports left nothing.

<div class="lang-text" data-lang="csharp">

**Make the first report without the scope**, with a plain
`Console.Write(Report(path, 3))`. `Report` has lambdas such as
`p => p.Value`. C# makes each one at its first use and keeps it for the
whole program. If that happens in the scope, the lambda is freed with
it, and a later report crashes. So the first report must also succeed:
if the file is missing, `Report` stops before it makes them.

</div>

[Free a whole report](first-port.html#free-a-whole-report) shows how to
call the function, and what else to watch out for.

<a id="step-5-measure"></a>

## Step 5: test the native program

A program that builds isn't finished yet, because steps 3 and 4 are about things that the build doesn't tell you.

**Compare the results.** Run the old and the new program with the same input. Include input that fails, such as a missing file or
wrong text. [What behaves differently](what-behaves-differently.html) lists the cases where code compiles but gives another result.

**Look for memory that grows.** Measure the native program. On .NET the garbage collector owns the strings,
and the allocation counter still includes them. Build with a report and run the program twice, doubling the work
on the second run:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true -- 1000
dotnet run -c Release -p:ZeroAllocationReport=true -- 2000
```

Here `1000` and `2000` are arguments of the word counter from [Your first port](first-port.html): the number of copies that it makes.
Use whatever makes your program do more work.

When the program ends, the report lists the places that allocated memory which was never freed, with the number of allocations for each.
Compare the two reports:

- A place with the **same number** in both is work that is done once. You can leave it.
- A place whose number **doubles** is inside a loop. Put a temporary scope there.

In the word counter, the line that joins two strings goes from 1,000 to 2,000. [Find what fills the
heap](../how-to/memory/find-heap-allocations.html) shows a whole report and how to read it.

**Test on every system that you build for.** Files, threads and console input aren't the same everywhere.
[Targets](../concepts/targets.html#what-works-where) shows what each one has.

If a method must never allocate, mark it with [`[NoAlloc]`](../how-to/memory/check-a-method-never-allocates.html). The build then warns
you, even about a path that your tests didn't reach.

## Build errors

| You see this | It means | Do this |
|---|---|---|
| ZERO001 about `TargetFramework` | The SDK sets the framework (`zero03`) itself. | Remove `TargetFramework`. To build for .NET as well, see [Build for .NET](../how-to/platforms/build-for-dotnet.html). |
| ZERO001 about `TargetFrameworks` | A zero project's frameworks are `zero03` and .NET 11 or newer. | Remove the older .NET frameworks from the list. |
| ZERO014 | The .NET SDK is older than 10.0.400. | Install a newer .NET SDK; the message says how. |
| CS0246 or CS0234: a type or namespace isn't found | A `using` line is missing (a zero project has no implicit usings), or the type isn't in the library. | Add the `using`. If the type doesn't exist, see [What to use instead](what-to-use-instead.html). |
| CS0117 or CS1061: a member isn't found | The type exists, but not that member. Reflection (`GetProperties`) ends up here. | See [Step 2](#step-2-replace-what-doesnt-exist). |
| F# FS0039 | A name isn't defined: often a module the smaller FSharp.Core doesn't have. | See the [F# guide](../how-to/fsharp/write-fsharp.html). |
| CS9360, CS9362 | Classic `unsafe` code: a pointer operation or an `unsafe` member used outside an `unsafe { }` block. | Check the lifetime or pointer invariant. Put the line in an `unsafe` block with a `// SAFETY:` comment. |
| CS9389 | An `extern` declaration doesn't say whether calling it is safe. | Mark it `safe extern` or `unsafe extern` according to its contract. |
| CS9377 | `unsafe` on a type has no effect under these rules. | Remove it. Put `unsafe { }` around the lines that use pointers. |
| F# ZERO007 | A call to an unsafe member with no stated guarantee. | Explain the guarantee on the calling function with `[<Safety "why">]`, or pass the obligation to its caller with `[<RequiresUnsafe>]`. |
| ZERO016 | The build for .NET can't go on. The message says why: the projects have different `ZeroDotnetTypes`, a C# library doesn't set `ZeroDotnetTypes=Net`, the .NET SDK is older than 11.0.100, or this is 32-bit Windows. SDK 0.27.0 can't build for .NET on Windows at all. | Use `ZeroDotnetTypes=Net` in every project, and the .NET 11 SDK. On Windows, use a Zero SDK newer than 0.27.0. |
| ZERO016 as a warning | The project of an F# program sets `STARTUP_HOOKS`, which the SDK needs for itself. (With SDKs newer than 0.27.0.) | Name your hook in the environment variable `DOTNET_STARTUP_HOOKS`. |
| ZERO030 | `-r` or `RuntimeIdentifier` was given. | Pick the target with `-p:ZeroTarget=linux-x64` and so on. |

The errors that start with CS93 come from C#'s new rules for `unsafe` code, which the SDK turns on. [The memory safety
rules](../concepts/safety-rules.html#errors-from-classic-unsafe-code) explains each one. For any other number that starts with ZERO, see
[ZERO messages](../how-to/errors/zero-messages.html).

<a id="the-program"></a>
<a id="a-larger-application-one-component-at-a-time"></a>
<a id="publish-with-nativeaot-first"></a>
<a id="move-one-component-into-a-zero-library"></a>
<a id="check-each-component-natively"></a>
<a id="move-the-program-itself"></a>
<a id="what-nativeaot-doesnt-check"></a>

## See also

- [Your first port](first-port.html): the same changes in a small word counter, with the reasons.
- [Move a large application in parts](port-in-parts.html): keep the application on .NET while you port it.
- [What to use instead](what-to-use-instead.html): the replacement for each .NET type.
- [Build for .NET](../how-to/platforms/build-for-dotnet.html): build the ported program for .NET too, to debug it there.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The word counter is `samples/FirstPort.cs` and `samples/FirstPort.fs`. Build it with
  `./build.sh FirstPort`. `./run.sh FirstPort try` runs the `try`/`catch` path.
- `ZERO_ALLOCATION_REPORT=1 ./build.sh FirstPort` builds it with the allocation report.
