---
title: Check compatibility
index: 2
---

# Check compatibility

Before you move a project to [zero mode](../get-started/zero-mode.html), you want to know how much work it will be.
The command `dotnet zero check` reads your .NET project and prints a list: what won't compile, and what will compile
but needs a closer look, with the file and line of each place. It doesn't change your project.

## Check a project

The checker is a .NET tool, a small program that you install once with `dotnet`. It needs the .NET SDK 10.0.400 or
newer:

```bash
dotnet tool install --global ZeroCSharp.Check
```

Then go to the folder of your project and give the command the project file:

```bash
dotnet zero check MyApp.csproj
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet zero check MyApp.fsproj
```

The first check takes longer, because it downloads the Zero C# SDK, and for C# also its compiler.

The check runs your project's own build settings, and those can start other programs. So check only projects that you
trust, as with `dotnet build`.

### A project with several target frameworks

If the project has `<TargetFrameworks>` with more than one name in it, the checker stops and asks you to choose one:

```bash
dotnet zero check Engine/Engine.csproj --framework net11.0
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet zero check Engine/Engine.fsproj --framework net11.0
```

### Compare several projects

If you maintain several apps, use `--aggregate` to find the missing names they
have in common. For example, from the root of the Zero C# repository, run

```bash
dotnet zero check --aggregate \
    scripts/gen-cultures/GenCultures.csproj \
    scripts/gen-unicode/GenUnicode.csproj \
    web/TodoMvc/Reference/Reference.csproj \
    web/TodoMvc/FSharp/Reference/Reference.fsproj
```

Each project gets its own report. The final table ranks names by the number
of projects that use them, then by the number of diagnostic locations.
Repeated paths count once. If you supply `--framework`, it applies to every
project. A check that cannot run exits with 2 and prints no combined table.

For example, both generators read `Environment.Version`. The culture generator
alone calls `string.Normalize` eleven times. Check the dependency lists before
deciding which gaps to tackle. Both web apps use `SqliteCommand` and
`WebApplication`, which come from SQLite and ASP.NET Core references that
the source check omits. Compiler diagnostics can also name local symbols or
refer to an earlier error.

## Read the report

Here is a small program that has a problem of almost every kind. It is the `Program` file of an ordinary console
project for `net10.0`:

<!-- sample: sdk/test/fixtures/portcheck/cs/Review.txt file -->
```csharp
for (int i = 0; i < 10; i++)
{
    try { Console.WriteLine(new int[i].Length); }
    catch (Exception) when (i > 5) { Console.WriteLine("failed"); }
}
Console.WriteLine(typeof(int).GetProperties());
Console.WriteLine(Environment.WorkingSet);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="checked by hand with ZeroCSharp.Check 0.27.0"
open System

for i in 0 .. 9 do
    printfn "%d" [| i |].Length
printfn "%d" (typeof<int>.GetProperties().Length)
printfn "%d" Environment.WorkingSet
```

The checker prints this report. The long lines are wrapped here:

<div class="lang-text" data-lang="csharp">

```text
Zero compatibility report for App.csproj (net10.0)
1 source file checked with ZeroCSharp.Sdk/0.30.0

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
  Program.cs(4,23) The native build refuses a condition on catch (ZERO039).
  Test it in the handler.

Possible allocations in loops (1)
  Program.cs(3,29) Possible allocation in a loop. Check the native allocation
  report.

Source check only. Build and run on the native target to check behavior and
memory.
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
Zero compatibility report for App.fsproj (net10.0)
1 source file checked with ZeroCSharp.Sdk/0.30.0

Missing names or APIs (2)
  Program.fs(5,27): error FS0039: The type 'Type' does not define a field,
  constructor, or member named 'GetProperties'.
  Program.fs(6,26): error FS0039: The type 'Environment' does not define a
  field, constructor, or member named 'WorkingSet'.

Other Zero compile errors (0)

Dependencies to verify separately (0)

Possible reflection (1)
  Program.fs(5,27) Check GetProperties for runtime reflection. Consider
  generated code or explicit cases.

Exception handling differences (0)

Possible allocations in loops (1)
  Program.fs(4,18) Possible allocation in a loop. Check the native allocation
  report.

Source check only. Build and run on the native target to check behavior and
memory.
```

</div>

Each entry starts with the file, the line and the column. For example, `(6,31)` is line 6, column 31. The report says
this about the program:

- **Two lines don't compile.** In zero mode, `Type` has no `GetProperties` and `Environment` has no `WorkingSet`.
- **The line with `GetProperties` uses reflection.** This is the same call again. It is listed twice because the
  checker also looks for names that belong to reflection.
- **In C#, line 4 has a condition on a `catch`.** The native build runs ordinary handlers, but refuses a `when` in C#.
- **A line in the loop creates an array in every pass.** That compiles too, but in zero mode nothing removes those
  arrays, so they stay in memory until the program ends.

## What to do with each finding

Begin with **Dependencies to verify separately**, if there are any. Your project may use another project or a package.
The checker leaves those out, so every name that comes from them is reported as missing. Look for a version of the
package that was made for zero mode, and check your other projects on their own. Do this before you change any code.

Then go through the other sections:

| Section | What it means | What to do |
|---|---|---|
| Missing names or APIs | The compiler doesn't know a type, a name or a member (errors CS0117, CS0234, CS0246, CS1061, or FS0039 in F#). | If it isn't from a dependency, check the `using` lines. Then look the name up in [What to use instead](what-to-use-instead.html). |
| Other Zero compile errors | All other errors of the compiler and the Zero C# SDK. | Look the code up in [Build errors](port-a-dotnet-program.html#build-errors). |
| Compiler warnings | The warnings of the same build. This section appears only if there are some. | Read them as in any build. |
| Dependencies to verify separately | The projects, packages, assemblies and frameworks that your project refers to. | See above. |
| Possible reflection | A call whose name belongs to reflection, such as `GetProperties` or `Activator.CreateInstance`. | Look at the line. The checker compares only names, so it can be a method of your own, or a call of [`Zero.Reflection`](../guides/generated-code/use-reflection.html), which is fine. Otherwise write the code out, or [generate it during the build](../guides/generated-code/generate-code-at-build-time.html). |
| Exception handling differences | Code that the native build refuses with [ZERO039](../errors/recover-from-errors.html#what-the-build-refuses). In C#: a `when` condition, or a `try` or `using` in an iterator. In F#: `try ... with` inside `seq { }`, a list or an array. In both: `stackalloc` inside a `try` or after a `using` or `use`. | Test the condition inside the handler, build a list in place of the iterator, move the F# handler to a function, or allocate before the `try`. |
| Possible allocations in loops | An object, array or collection (in F# also a list or record) that is created inside a loop. | Nothing yet. When the program runs in zero mode, [measure it](../memory/checks/find-memory-leaks.html#find-what-fills-the-heap). If the memory grows, use a [temporary scope](port-a-dotnet-program.html#step-4-stop-the-leaks-where-they-matter) inside the loop. |

All other handlers work in zero mode, in F# also with a `when`, so the checker doesn't report them. A native library and a
program with GPU kernels are different: [handlers never run there](../errors/without-catch-blocks.html), so the checker
reports every one.

<details class="lesson">
<summary>All the names that count as reflection</summary>

`GetProperties`, `GetProperty`, `GetFields`, `GetField`, `GetMethod`, `GetMethods`, `GetCustomAttribute`,
`GetCustomAttributes`, `GetConstructor`, `GetConstructors`, `GetTypes`, `MakeGenericType`, `MakeGenericMethod`,
`GetUnionCases`, `GetRecordFields` and `Activator.CreateInstance`.

</details>

<a id="what-still-needs-a-test"></a>

## What the check can't tell you

The checker compiles your code and reads it. It doesn't run it. An empty report means that the code compiles in zero
mode. It doesn't mean that the program does the same as before.

The checker can also miss things. It doesn't follow calls, so it doesn't see an object that is created in a function
that your loop calls. And it counts some places twice, like line 6 above, so the number of findings isn't the number of
changes you have to make.

To be sure, [port one part of the program](port-in-parts.html) and run both versions with the same input. Include
input that causes an error, and a loop that runs for a long time. [Your first port](first-port.html) shows what to
compare in a small program.

## Use the check in a script

The exit code of the command tells a script what happened:

| Exit code | Meaning |
|---|---|
| `0` | Nothing to report. |
| `1` | There is something to look at. Warnings and dependencies count too. |
| `2` | The check couldn't run. For example, the project doesn't exist, the SDK can't be downloaded, or you have to choose a framework. |

The tool has the same version numbers as the Zero C# SDK, and each version checks against the SDK with its own number. To
check against a newer SDK, update the tool.

If you port with Codex or Claude Code, the tool also brings instructions for them.
[Follow tool updates](../get-started/write-with-claude-code.html#follow-tool-updates) shows how to use them.

## How it works

The checker asks MSBuild, the program behind `dotnet build`, which files your project compiles. It makes a temporary zero
project with the same files and compiles that one. Then it reads your source files and looks for the three things that
compile but behave differently: reflection, exception handlers, and objects that are created in loops.

The temporary project uses these parts of yours:

- the list of source files. For F# this includes `CompileBefore` and `CompileAfter`, in the order that `CompileOrder`
  gives;
- the symbols that your project defines for `#if`, plus `ZERO`;
- for C#, the `using` lines that your project adds to every file, such as `System.IO`, but not the ones for HTTP that
  .NET's console template adds.

It uses the source generators of the Zero C# SDK, but not those of other packages. It also leaves out build steps of your
own and files that such steps create. A real build of your project can therefore give a different result.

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
