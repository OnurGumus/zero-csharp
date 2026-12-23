---
title: Port a .NET program
index: 3
---

# Port a .NET program

You have a C# or F# program that works on .NET, and you want it to run in
[zero mode](../concepts/zero-mode.html): as one native file, with no .NET runtime. The language
stays the same. Three things change: nothing frees objects for you, `catch` blocks don't run, and
calls to `System.Reflection` need replacing. Most of the work of a port is finding the places where those matter.

This page takes one small program through the port, in the order you meet the problems:

1. make the project build,
2. replace what doesn't exist,
3. handle errors without `catch`,
4. stop the leaks where they matter,
5. measure.

After that come the build errors you are most likely to see, and a way to port a larger
application one part at a time while it keeps running on .NET.

Before you start, [check compatibility](check-compatibility.html) gives you a list of the files
that need attention without touching the project. [Your first port](first-port.html) looks at the
same program from the code's side, with more on why each change works.

## The program

A word counter reads a text file, counts the words in a `Dictionary` and prints the three most
common ones. This is ordinary .NET code. Nothing in it was written for zero mode.

<!-- sample: samples/FirstPort.cs count -->
```csharp
static readonly char[] s_separators = { ' ', '\n', '\r', ',', '.' };

static Dictionary<string, int> CountWords(string path)
{
    string text = File.ReadAllText(path);
    var counts = new Dictionary<string, int>();
    foreach (string word in text.Split(s_separators,
                 StringSplitOptions.RemoveEmptyEntries))
    {
        string key = word.ToLowerInvariant();
        counts.TryGetValue(key, out int n);
        counts[key] = n + 1;
    }
    return counts;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs count -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
let separators = [| ' '; '\n'; '\r'; ','; '.' |]

let countWords (path: string) =
    let text = File.ReadAllText path
    let counts = Dictionary<string, int>()
    for word in text.Split(separators, StringSplitOptions.RemoveEmptyEntries) do
        let key = word.ToLowerInvariant()
        let _, n = counts.TryGetValue key
        counts[key] <- n + 1
    counts
```

<!-- sample: samples/FirstPort.cs report -->
```csharp
static string Report(string path, int top)
{
    Dictionary<string, int> counts = CountWords(path);
    var common = counts.OrderByDescending(p => p.Value)
                       .ThenBy(p => p.Key, StringComparer.Ordinal)
                       .Take(top);

    string report = $"{counts.Count} different words in {path}\n";
    foreach (var (word, n) in common)
        report += $"  {word,-5} {n,2}\n";
    return report;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs report -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
let report path top =
    let counts = countWords path
    let common =
        counts
        |> Seq.sortBy (fun p -> -p.Value, p.Key)
        |> Seq.truncate top

    let mutable text = sprintf "%d different words in %s\n" counts.Count path
    for p in common do
        text <- text + sprintf "  %-5s %2d\n" p.Key p.Value
    text
```

When the file is missing, the .NET version reports it and goes on:

<!-- sample: samples/FirstPort.cs try-catch -->
```csharp
try
{
    Console.Write(Report(Missing, 3));
}
catch (FileNotFoundException)
{
    Console.WriteLine($"no report: {Missing} isn't there");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs try-catch -->
```fsharp no-check reason="the first_port SDK test builds and runs this program"
try
    Console.Write(report missing 3)
with :? FileNotFoundException ->
    printfn "no report: %s isn't there" missing
```

The complete programs are
[FirstPort.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.cs) and
[FirstPort.fs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/FirstPort.fs).

## Step 1: make the project build

The program's project file is an ordinary .NET one:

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

A zero program is built by [the SDK](../concepts/glossary.html#the-sdk), `ZeroCSharp.Sdk`, a
NuGet package that the project file names in its first line. Change `Microsoft.NET.Sdk` to
`ZeroCSharp.Sdk/0.27.0` and run `dotnet build`. The build stops at once:

```text
error ZERO001: A zero project's target framework is the SDK's (zero03); remove
TargetFramework from the project (it is 'net10.0'). To build for .NET as well,
use ZeroTargets (with dotnet) or TargetFrameworks zero03;net11.0.
```

The SDK sets the framework itself, to [`zero03`](../concepts/glossary.html#zero03). Remove
`TargetFramework`. Remove `ImplicitUsings` too: a zero project has none of .NET's global
`using` lines, so each file names its namespaces at the top, as `FirstPort.cs` does.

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

A C# project picks up its `*.cs` files by default. An F# project keeps its `Compile` list, in
dependency order with the entry point last. Now
`dotnet run` builds a native program in `bin/Debug/zero03/` and runs it:

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
```

The output is the same as on .NET, including the order of the tied words. The SDK needs the
.NET SDK 10.0.400 or newer. With an older one the build stops with ZERO014, which says where
to get a newer one ([Your first program](../get-started/install-with-dotnet.html)).

## Step 2: replace what doesn't exist

The word counter compiles unchanged: `Dictionary`, `File.ReadAllText`, `string.Split`, LINQ and
string interpolation are all in the library (LINQ from SDK 0.22.0 on). Many programs are not so
lucky. The library has the common `System` types, but not all of .NET.

A missing API is an ordinary compile error. For example, neither `typeof(int).GetProperties()`
nor `Environment.WorkingSet` exists in zero mode, so a line that uses one doesn't compile:
`Environment.WorkingSet` gives CS0117, "a member isn't found".

What to do depends on what is missing:

| Missing | Do this |
|---|---|
| A .NET API, such as `Thread` or `HttpClient` | Look it up in [What to use instead](what-to-use-instead.html). Most have a replacement under the same or a similar name. |
| `Type.GetProperties`, `Activator.CreateInstance` | For selected types, use [`Reflect.GetProperties<T>()` or `Reflect.GetConstructors<T>()`](../how-to/libraries/use-reflection.html). |
| `Emit`, `dynamic` | Write the calls out, or let a [source generator](../how-to/libraries/generate-code-at-build-time.html) write them at build time. |
| JSON through reflection | Use a [generated context](../how-to/text/serialize-json.html), or explicit F# encoders and decoders. |
| F# `%A` | Print the fields with explicit formats. Match records and unions directly. |
| A type from a NuGet package or another project | Check that the package or project has a `zero03` build. If not, port that component too. |

F# programs compile against a smaller FSharp.Core that comes with the SDK. The
[F# guide](../how-to/fsharp/write-fsharp.html) lists the modules it has.

A larger program can find most reflection before switching SDKs, by publishing with NativeAOT
first: see [Publish with NativeAOT first](#publish-with-nativeaot-first) below.

## Step 3: handle errors without catch

The program builds and prints the right report. Now give it a missing file. Run the `try`
path with `dotnet run -- try`. On .NET the `catch` prints a line. The native program stops
instead. Here is the start of the C# trace:

```text
Unhandled exception: Could not find file '/w/missing.tmp'.
   at BflatLib_File__OpenToRead +0x90
   ...
```

The same `FileNotFoundException` is thrown, but in zero mode a `catch` block never runs, and
neither does a synchronous F# `try`/`with`. A throw ends the program unless a
[`Catch.Run`](../concepts/glossary.html#catch.run) is waiting for it. `Catch.Run` runs a
function and returns what it threw, as a value, or `null` when nothing was thrown. Match the
failure you expect and pass on the others:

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

```text
no report: missing.tmp isn't there
```

`Catch.Run` is for failures you don't control, such as I/O. For an error you expect, return
it instead of throwing it: a `Try…` method or an error value in C#, a `Result` or `option` in
F#. That works the same in zero mode and on .NET.

What else changes on a throw:

- `finally` blocks and `using`/`use` disposals between the throw and `Catch.Run` are skipped.
  Put cleanup that must run after `Catch.Run`. Files and sockets opened inside are closed by
  `Catch.Run`.
- Inside F# `task { }`, `backgroundTask { }` and `async { }`, the builders handle `try`/`with`
  themselves.
- In native F#, `Catch.result` gives a `Result`. It isn't there when the code is also built for
  .NET with `ZeroDotnetTypes=Net` (see [below](#move-one-component-into-a-zero-library)), so
  shared code uses `Catch.Run`.

[Recover from errors](../how-to/errors/recover-from-errors.html) covers the rest.

## Step 4: stop the leaks where they matter

If the program prints a report once and exits, keep the original code.
Now suppose it needs a personalized copy for every reader. The file
hasn't changed. Count and sort the words once, then reuse that report.

### Find the repeated allocation

The sample prepares one 64-character report and alternates between two
greetings in `headings`, `"For Ann\n"` and `"For Ben\n"`. Each adds eight
characters. The first argument sets `copies` for both loops and defaults
to 1,000. In F# the caller passes the report as `text`.

<!-- sample: samples/FirstPort.cs loop-leaks -->
```csharp
long before = GC.GetTotalAllocatedBytes(true);
int length = 0;
for (int i = 0; i < copies; i++)
{
    string copy = headings[i % 2] + report;
    length += copy.Length;
}
long grew = GC.GetTotalAllocatedBytes(true) - before;
string growth = grew > 0 ? "every round" : "0";
Console.WriteLine($"{copies} reports: the heap grew {growth}");
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-leaks -->
```fsharp no-check reason="The first_port SDK test builds and runs both programs"
let headings = [| "For Ann\n"; "For Ben\n" |]

let repeat copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let copy = headings[i % 2] + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    let growth = if grew > 0L then "every round" else "0"
    printfn "%d reports: the heap grew %s" copies growth
    length
```

```text
1000 reports: the heap grew every round
```

The `true` argument asks .NET for a precise count. Its default estimate
can miss the allocation when you run the loop just once.

On native Zero, `GC.GetTotalAllocatedBytes(true)` counts ordinary heap
allocations. Each concatenation makes a new string there. The local
variable disappears at the end of the iteration, but the string's
storage stays allocated.

### Put the copy in a temporary scope

Keep the report, greetings and running total outside. Open
[`Temporary.Open()`](../how-to/memory/temporary-scopes.html) just before
building the copy. The sample runs this second loop after the first one
so you can compare the results. Use Zero SDK 0.27.0 or later.

<!-- sample: samples/FirstPort.cs loop-scope -->
```csharp
long before = GC.GetTotalAllocatedBytes(true);
int length = 0;
for (int i = 0; i < copies; i++)
{
    string heading = headings[i % 2];
    using var scope = Temporary.Open();
    string copy = heading + report;
    length += copy.Length;
}
long grew = GC.GetTotalAllocatedBytes(true) - before;
Console.WriteLine(
    $"{copies} reports in a scope: the heap grew {grew}");
```

<div class="fs-alt"></div>

<!-- sample: samples/FirstPort.fs loop-scope -->
```fsharp no-check reason="The first_port SDK test builds and runs both programs"
let repeatScoped copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let heading = headings[i % 2]
        use scope = Temporary.Open()
        let copy = heading + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    printfn "%d reports in a scope: the heap grew %d" copies grew
    length
```

```text
1000 reports in a scope: the heap grew 0
```

Both loops add up to **72,000 characters**. The second loop still makes
1,000 strings. Each `using` or `use` ends at the bottom of the loop body,
so the next iteration can reuse the previous copy's space.

The native SDK checks that a temporary reference can't outlive the
scope. Saving the copy in a static field would cause `ZERO035`. Trying
to put the entire file reader and word counter inside would cause
`ZERO036`. The checker can't follow all those calls. Here the file is
unchanged, so we can move that work outside. This scope only reclaims
the personalized copy.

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

On the .NET target the GC still owns the strings and the counter
includes their allocations. Compare memory on the native target.

## Step 5: measure

Run the complete C# or F# sample on a native target. Pass the copy count
after `--`. The last command skips the unscoped loop while keeping the
shared report, greetings and length check.

```bash
dotnet run -c Release -p:ZeroAllocationReport=true -- 1000
dotnet run -c Release -p:ZeroAllocationReport=true -- 2000
dotnet run -c Release -p:ZeroAllocationReport=true -- 2000 scoped-only
```

Each loop checks for 72 characters per copy, so doubling the batch
raises the expected total from 72,000 to 144,000. In the
[allocation report](../how-to/memory/find-heap-allocations.html),
find the string concatenation in the first loop. Its allocation count
should double from 1,000 to 2,000, then disappear in the scoped-only
run. The dictionary built once for the shared report should stay the
same size across all three runs.

Test the native program on the targets you plan to ship. Include a missing
file, enough iterations to show growth and calls across library boundaries.

If a method should work on existing storage, mark it
[`[NoAlloc]`](../how-to/memory/check-a-method-never-allocates.html).
The zero-mode build can warn about a possible allocation even on a path your test missed.
Keep scope setup in the caller and measure that caller separately. An object allocated in a
scope still counts for `[NoAlloc]`.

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
| ZERO016 | The .NET build can't go ahead: projects built in different `ZeroDotnetTypes` modes, a C# library without `ZeroDotnetTypes=Net`, a .NET SDK older than 11.0.100, or 32-bit Windows. The message says which. As a warning: a `STARTUP_HOOKS` of the project's own, which an F# program can't have here. | Use `ZeroDotnetTypes=Net` in every project. Build the .NET half with the .NET 11 SDK. Name the hook in the `DOTNET_STARTUP_HOOKS` environment variable. |
| ZERO030 | `-r` or `RuntimeIdentifier` was given. | Pick the target with `-p:ZeroTarget=linux-x64` and so on. |

The CS93xx errors come from C#'s updated memory safety rules, which the SDK turns on.
[The memory safety rules](../concepts/safety-rules.html#errors-from-classic-unsafe-code) explains
each one. [ZERO warnings](../concepts/glossary.html#zero-warnings) are the SDK's own messages;
each says what it found and what to do.

## A larger application, one component at a time

A larger application can't stop working while you port it. Instead, keep it on .NET and move
it over one component at a time. Start with a component you can run on both. A parser, for
example, should accept the same inputs and reject the same malformed ones in both builds.

First publish the application with NativeAOT to find reflection and code generated at run
time. Then move one component at a time into a library that builds both for zero mode and for
.NET. The application keeps running on .NET until you move its entry point.

```text
  .NET program            the program as it is
       |  PublishAot: replace reflection and run-time code
       v
  NativeAOT program       still uses .NET's library and GC
       |  move a component to a library that targets zero03 and net11.0
       |  the program references it and keeps running on .NET
       v
  NativeAOT program       + zero libraries, each also checked natively
  using zero libraries
       |  move the entry point to a zero project
       v
  zero program            native on your targets, also builds for .NET
```

Each step gives you a program you can test and commit. The tabs below show a C# application
with a C# library or an F# application with an F# library. You can mix languages too. A project
reference always names the project file of the **library**.

This recipe needs .NET 11 or later. The application loads the `net11.0` half of each library,
and building that half needs the .NET SDK 11.0.100 or newer.

### Publish with NativeAOT first

Set `PublishAot` in the application's `.csproj` or `.fsproj`. Publish and run the resulting
executable. The paths below assume Apple Silicon. On Linux use `linux-x64` or `linux-arm64`
in place of `osx-arm64`.

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

```bash
dotnet publish -c Release
bin/Release/net11.0/osx-arm64/publish/MyApp
```

Use the trim warnings (IL2xxx) to find reflection that relies on members the build might
remove. AOT warnings (IL3xxx) can point to code generated at run time. Replace dynamic code
generation with explicit functions. For JSON, use a
[generated context](../how-to/text/serialize-json.html) or explicit F# encoders and decoders.

Exercise the published binary with your tests: `dotnet run` normally uses the managed build.
A clean NativeAOT publish can still leave reflection that NativeAOT can resolve, such as
`typeof(Order).GetProperties()` in C# or `typeof<Order>.GetProperties()` in F#. Zero mode
has no runtime member enumeration. The zero build will find those calls.

### Move one component into a zero library

Move the chosen files out of the application into a sibling directory called `Engine`.
Create `Engine.csproj` or `Engine.fsproj` there. In the F# example, `Parser.fs` uses types
from `Model.fs`. Adjust both names to the files you moved and remove their old `Compile`
entries from the application.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Model.fs" />
    <Compile Include="Parser.fs" />
  </ItemGroup>
</Project>
```

`TargetFrameworks` builds the library twice: once for zero mode and once for .NET 11.
[`ZeroDotnetTypes`](../concepts/glossary.html#zerodotnettypes) chooses what the .NET half is built
on. With `Net` it uses .NET's own `Task`, streams and sockets, so any .NET application, C# or
F#, can use it. On .NET, F# uses the standard FSharp.Core builders. In shared F# code, use
`use scope = Temporary.Open()` and `Catch.Run`. The `temporary { }`
builder and `Catch.result` aren't available with `Net`. See
[Build for .NET](../how-to/platforms/build-for-dotnet.html#libraries).

Keep the application's SDK, `net11.0` and `PublishAot`. Add this reference to its project file.

```xml
<ItemGroup>
  <ProjectReference Include="../Engine/Engine.csproj" />
</ItemGroup>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<ItemGroup>
  <ProjectReference Include="../Engine/Engine.fsproj" />
</ItemGroup>
```

Building the application selects only `net11.0`. From the directory containing both projects,
build the library directly to check its `zero03` half too.

```bash
dotnet build Engine
```

The errors you get are the ones in [Build errors](#build-errors). Then test failure cases and
repeated calls: both can compile and still behave differently, as in steps 3 and 4 above.

### Check each component natively

Create a sibling project named `EngineCheck`. In `Program.cs` or `Program.fs`, call the
component with the same inputs as your application tests. Print the result and make the
program exit with a nonzero code when a check fails. Use the following project file.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Engine/Engine.csproj" />
  </ItemGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
    <ProjectReference Include="../Engine/Engine.fsproj" />
  </ItemGroup>
</Project>
```

`ZeroTargets` builds the program for each target in the list in one `dotnet build`. `dotnet`
in the list is the same program built as an ordinary .NET program
([Build for .NET](../how-to/platforms/build-for-dotnet.html)). From the `EngineCheck`
directory, build once and run both outputs.

```bash
dotnet build
bin/Debug/zero03/osx-arm64/EngineCheck
dotnet bin/Debug/net11.0/EngineCheck.dll
```

The two should print the same. On Linux, use `linux-x64` or `linux-arm64` in place of
`osx-arm64`. The native run is the one that shows leaks and skipped `catch` blocks, so [measure it](#step-5-measure). If the program has
tests, they can call the component in this project the same way.

Then move the next component. A component that calls one already moved references its library,
and the program references both.

### Move the program itself

Once only the entry point and the code that ties the components together remain, switch
the application to the zero SDK. Remove `PublishAot` and the old `TargetFramework`.
List the native targets you want and keep `dotnet` for debugging and profiling.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Engine/Engine.csproj" />
  </ItemGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
    <ProjectReference Include="../Engine/Engine.fsproj" />
  </ItemGroup>
</Project>
```

Keep `ZeroDotnetTypes=Net` throughout the project graph. Mixing the two modes gives ZERO016.
[Build for several targets](../how-to/platforms/build-for-several-targets.html) explains the
list, and [Targets](../concepts/targets.html) has the targets past the desktop ones.

## What NativeAOT doesn't check

A clean NativeAOT publish doesn't mean the zero program behaves the same. Test these on the
native targets:

- **Ordinary C# `catch` and synchronous F# `with` handlers are skipped.** An unhandled throw ends
  the program. During a jump to `Catch.Run`, intervening `finally` blocks and disposals are
  skipped too ([Step 3](#step-3-handle-errors-without-catch)).
- **Heap objects outside a scope accumulate.** Check the native
  [allocation report](../how-to/memory/find-heap-allocations.html).
- **Runtime casts that need generic variance can stop the program.** An implicit conversion from
  `List<string>` to `IEnumerable<object>` works with
  [variant dispatch](../concepts/what-works.html#casts-and-variance).
- **A `Type` has no printable name.** Use `typeof` and `GetType()` for identity only.
- **Per-thread state differs.** In zero mode the [fibers](../concepts/glossary.html#fiber) of a
  thread share its `[ThreadStatic]` fields. On .NET each fiber is a thread, and with
  `ZeroDotnetTypes=Net` only the library's own fields travel between them, not a component's.
  Test code that keeps per-thread state in both builds.

[Things that compile but behave differently](what-to-use-instead.html#things-that-compile-but-behave-differently)
has the whole list.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The word counter is `samples/FirstPort.cs` and `samples/FirstPort.fs`. Build it with
  `./build.sh FirstPort`. `./run.sh FirstPort try` runs the `try`/`catch` path.
- `ZERO_ALLOCATION_REPORT=1 ./build.sh FirstPort` builds it with the allocation report.

See also: [Your first port](first-port.html), [What to use instead](what-to-use-instead.html),
[Build for .NET](../how-to/platforms/build-for-dotnet.html), and
[Create a library](../how-to/libraries/create-a-library.html).
