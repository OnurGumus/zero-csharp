---
title: Check compatibility
index: 1
---

# Check compatibility

Before you move a project to [zero mode](../concepts/zero-mode.html), you want to know how
much will break and where. `dotnet zero check` tells you without changing the project. Give it
a regular C# or F# project. It asks MSBuild which files the project compiles, copies that list
into a temporary zero project and compiles it there. Then it reads the sources for the three
things zero mode does differently: reflection, `catch` blocks and loops that allocate. The
original project stays as it is.

The result is a report: what doesn't compile, and what compiles but needs a closer look.
[Port a .NET program](port-a-dotnet-program.html) shows what to do with it, step by step.

## Install the checker

The checker is a .NET tool on NuGet, `ZeroCSharp.Check`. It needs the .NET SDK 10.0.400 or
newer, as the zero SDK does.

```bash
dotnet tool install --global ZeroCSharp.Check
```

To use the bundled skill with Codex or Claude Code, see
[Follow tool updates](../how-to/write-with-claude-code.html#follow-tool-updates).

The tool's version is the version of `ZeroCSharp.Sdk` it checks against. The first check
downloads that SDK package and, for C#, the compiler package it uses. NuGet caches them.

## Run it

In your application's directory, give the path to one project:

```bash
dotnet zero check MyApp.csproj
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet zero check MyApp.fsproj
```

A project that targets several frameworks has a different file list and references for each.
The checker then stops and asks you to choose one with `--framework`:

```bash
dotnet zero check Engine/Engine.csproj --framework net11.0
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet zero check Engine/Engine.fsproj --framework net11.0
```

The check runs MSBuild on the project, so run it on projects you trust, as you would any
MSBuild command.

## An example run

Here is the C# program the checker's own tests use. It sits in `Program.cs` of a console
project with `<TargetFramework>net10.0</TargetFramework>`:

<!-- sample: sdk/test/fixtures/portcheck/cs/Review.txt file -->
```csharp
for (int i = 0; i < 10; i++)
{
    try { Console.WriteLine(new int[i].Length); }
    catch (Exception) { Console.WriteLine("failed"); }
}
Console.WriteLine(typeof(int).GetProperties());
Console.WriteLine(Environment.WorkingSet);
```

It has something for most sections of the report: a `catch` (line 4), an array made in a loop
(line 3), a reflection call (line 6) and a property zero mode doesn't have (line 7). The
checker of SDK 0.27.0 reports this for it, and exits with code 1:

```text
Zero compatibility report for App.csproj (net10.0)
1 source file checked with ZeroCSharp.Sdk/0.27.0

Missing names or APIs (2)
  Program.cs(6,31): error CS1061: 'Type' does not contain a definition for
  'GetProperties' and no accessible extension method 'GetProperties'
  accepting a first argument of type 'Type' could be found (are you missing
  a using directive or an assembly reference?)
  Program.cs(7,31): error CS0117: 'Environment' does not contain a
  definition for 'WorkingSet'

Other Zero compile errors (0)

Dependencies to verify separately (0)

Possible reflection (1)
  Program.cs(6,19) Check GetProperties for runtime reflection. Consider
  generated code or explicit cases.

Exception handling differences (1)
  Program.cs(4,5) catch is skipped. Return an error or use Catch.Run.

Possible allocations in loops (1)
  Program.cs(3,29) Possible allocation in a loop. Check the native allocation
  report.

Source check only. Build and run on the native target to check behavior and
memory.
```

Each finding is one line, with the file, line and column first. The long lines are wrapped
here. The two compile errors appear as the compiler prints them, with the project's directory
taken off the path: zero mode's `Type` has no `GetProperties`, and its `Environment` no
`WorkingSet`. A "Compiler warnings" section appears after "Other Zero compile errors" when
there are warnings.

In F#, the same kinds of findings have their own messages:

```text
Exception handling differences (1)
  Review.fs(3,5) Synchronous try/with is skipped. Use Result or Catch.Run.
```

The command exits with one of three codes:

| Exit code | Meaning |
|---|---|
| `0` | Nothing to report. |
| `1` | There are findings to review, including warnings or dependencies to verify. |
| `2` | The check couldn't run: for example, the SDK wasn't available, the project doesn't exist, or you need to choose a framework. |

## What to do with each finding

Start with the dependencies. A missing type may come from another project or a package that
the temporary build left out. Check that project on its own before rewriting the code that
calls it.

| Section | What it means | Do this |
|---|---|---|
| Missing names or APIs | The compiler couldn't resolve a type, name or member: CS0117, CS0234, CS0246, CS1061 or F# FS0039. | Check dependencies, `using` lines and spelling first. Then look the API up in [What to use instead](what-to-use-instead.html). |
| Other Zero compile errors | Every other error from the C# or F# compiler and the zero SDK, with its location when the compiler gives one. | Look the code up in [Build errors](port-a-dotnet-program.html#build-errors). |
| Compiler warnings | The warnings of the same build. Only shown when there are some. | Read them as you would in any build. |
| Dependencies to verify separately | Project, package, assembly and framework references, which the temporary build leaves out. When there are any, the report adds that missing names above may come from them. | Look for a `zero03` version of each package. For a project of your own, check it separately, or move that component too. |
| Possible reflection | A call named `GetProperties`, `GetProperty`, `GetFields`, `GetField`, `GetMethod`, `GetMethods`, `GetCustomAttribute`, `GetCustomAttributes`, `GetConstructor`, `GetConstructors`, `GetTypes`, `MakeGenericType`, `MakeGenericMethod`, `GetUnionCases`, `GetRecordFields` or `Activator.CreateInstance`. | Check the receiver first. The checker matches names alone, so even [`Zero.Reflection`](../how-to/libraries/use-reflection.html) calls can appear. For .NET APIs, use explicit code, generated code or a supported `Reflect` query. |
| Exception handling differences | A C# `catch` or `finally`, or an F# `try`/`with` or `try`/`finally` that isn't inside a `task`, `backgroundTask` or `async` builder. In zero mode a throw skips them. | Return an error (a `Try…` method, a `Result`) for failures you expect, or use [`Catch.Run`](../how-to/errors/recover-from-errors.html). Move cleanup outside `Catch.Run`. |
| Possible allocations in loops | `new`, an array or a collection expression (in F#, also a list or a record) inside a `for`, `foreach`, `while` or `do` loop. | Nothing yet. Build the program, then measure with the native [allocation report](../how-to/memory/find-memory-leaks.html#objects-that-pile-up-on-the-heap). Try `Temporary.Open()` inside a loop that grows ([Step 4 of the port](port-a-dotnet-program.html#step-4-stop-the-leaks-where-they-matter)). |

The F# builders `task`, `backgroundTask` and `async` handle exceptions themselves, which is
why a handler in the body of one isn't reported. A handler in a local function or a condition
inside the builder is still reported: the builder doesn't translate those.

## What still needs a test

The check is a compile and a read of the source. It doesn't link or run anything. A clean
report means the code compiles in zero mode, not that it behaves the same.

What the temporary build uses:

- The project's evaluated `Compile` items, its constants and the `ZERO` symbol. For F#, also
  `CompileBefore` and `CompileAfter` files, in the order `CompileOrder` gives.
- The project's C# `using` imports, such as `System.IO`, but not the console template's
  implicit HTTP imports.
- The zero SDK's own source generators.

Custom build steps, files added by build targets and third-party generators can change the
result of a full build.

The last three sections come from reading the syntax. They can miss indirect calls,
allocations in helper functions, captured variables and other work the compiler does. One
expression can also show up in two sections, so adding the counts overstates how much code
must change.

To check behavior, [port one component](port-a-dotnet-program.html) and run the same inputs,
failure cases and long loops in both builds. The [word counter](first-port.html) shows what to
compare.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

To use a checker built from your clone, pack it into the local feed and install it from there,
with the .NET SDK 10.0.400 or newer:

```bash
dotnet pack sdk/ZeroCSharp.Check -o sdk/feed
dotnet tool install --global --source ./sdk/feed ZeroCSharp.Check
```

The example run above is the `port check` test of `sdk/test/run.sh`, with its projects in
`sdk/test/fixtures/portcheck/`.
