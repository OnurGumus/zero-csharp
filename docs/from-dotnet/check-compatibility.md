---
title: Check compatibility
index: 1
---

# Check compatibility

Before moving a project, find out which files need attention. `dotnet zero check` takes
a regular C# or F# project. It asks MSBuild which files the project includes, then compiles
those files against zero mode in a temporary directory. The original project stays in place.
Run it on projects you trust, as you would any MSBuild command.

## Run the checker

The tool builds from this repository. From its root, use the .NET SDK 10.0.400 or newer
to pack it and install it as a .NET tool. The first check needs access to the matching
`ZeroCSharp.Sdk` package and, for C#, the compiler package. NuGet caches them.

```bash
dotnet pack sdk/ZeroCSharp.Check -o sdk/feed
dotnet tool install --global --source ./sdk/feed ZeroCSharp.Check
```

In your application's directory, give the path to one project. For a project that targets
several frameworks, select the one whose file list and references you want to check.

```bash
dotnet zero check MyApp.csproj
dotnet zero check Engine/Engine.csproj --framework net11.0
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet zero check MyApp.fsproj
dotnet zero check Engine/Engine.fsproj --framework net11.0
```

## Read the report

Start with the dependencies. For example, a missing type may come from another project.
Check that project on its own before rewriting the code that calls it.

| Section | What it tells you |
|---|---|
| Missing names or APIs | The compiler could not resolve a type, name or member. Check dependencies, imports and spelling before replacing an API. |
| Other Zero compile errors and warnings | The C# or F# compiler and the Zero SDK checked the selected sources. The diagnostic includes the location when the compiler supplies it. |
| Dependencies to verify separately | Project, package, assembly and framework references omitted from the temporary build. Look for a `zero03` version or move that component too. |
| Possible reflection | Calls with names such as `GetProperties` deserve a closer look. A user-defined method can have the same name. |
| Exception handling differences | Check each synchronous handler and cleanup path. Zero mode skips them on a throw. The F# builders `task`, `backgroundTask` and `async` handle exceptions themselves. |
| Possible allocations in loops | Review object and array construction inside loops. Measure the repeated work with the native [allocation report](../how-to/memory/catch-arena-mistakes.html#objects-that-pile-up-on-the-heap). |

For example, a synchronous handler can compile cleanly. The checker still points you to it.

```text
Exception handling differences (1)
  Program.cs(4,5) catch is skipped. Return an error or use Catch.Run.
```

<div class="fs-alt" data-format="text"></div>

```text
Exception handling differences (1)
  Review.fs(3,5) Synchronous try/with is skipped. Use Result or Catch.Run.
```

Exit code `0` means the check found nothing to report. `1` means there are findings to
review, including warnings or unverified dependencies. `2` means the check could not run,
for example because the SDK was unavailable or you need to choose a framework.

## What still needs a test

The temporary build uses the evaluated `Compile` items, project constants and the
`ZERO` symbol. For F# it includes `CompileBefore` and `CompileAfter` files and respects
`CompileOrder` metadata. It keeps C# imports such as `System.IO` but drops the console template's
implicit HTTP imports. It uses the Zero SDK's own generators. Custom build steps, files
added by build targets and third-party generators can change the result of a full build.

The last three sections use syntax. They can miss indirect calls, allocations in helper
functions, captured variables and other work done by the compiler. A single expression can
also appear in two sections. Adding the counts would overstate how much code must change.

There is no native link or execution during the check. [Port one component](port-a-dotnet-program.html)
and run the same inputs, failure cases and long loops in both builds. The
[word counter](first-port.html) shows what to compare.
