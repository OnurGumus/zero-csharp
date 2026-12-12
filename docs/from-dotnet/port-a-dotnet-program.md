---
title: Port a .NET program
index: 2
---

# Port a .NET program

A .NET program of any size can't move to zero mode in one step. Zero mode has no reflection, no
garbage collector and no `catch`, and its code is checked by C#'s updated memory safety rules, so a
program switched over all at once meets hundreds of errors in every file together. Until the last
one is fixed nothing builds, and nothing runs to tell you whether what you've changed so far still
works.

The way through is a slope with a working program at every stop. NativeAOT is the first stop: it
asks for much of what zero mode asks for (reflection only over what the build can see, no code
made at run time), while the program keeps .NET's library and garbage collector. After that, the program moves to zero mode one
component at a time, as a library that builds for both. The program stays an ordinary NativeAOT
program and keeps running until only `Main` is left to move.

```text
  .NET program            the program as it is
       |  PublishAot: replace reflection and run-time code
       v
  NativeAOT program       still .NET's library and GC, now AOT-shaped
       |  move one component into a library built for zero03 and net11.0;
       |  the program references it and keeps running on .NET
       v
  NativeAOT program       + zero libraries, each also checked natively
  using zero libraries
       |  move Main: the program itself becomes a zero project
       v
  zero program            native on every target; still builds for .NET
```

Each arrow is a change you can test and commit on its own.

## Before you start

The program has to target .NET 11 or later: the libraries it will reference build their .NET half
for `net11.0`, and ZeroCSharp.Sdk refuses older frameworks (ZERO001). Move it to .NET 11 first if
it is older, as its own change.

Build on macOS or Linux. The SDK builds the .NET half of a zero library only there for now
(ZERO016 on Windows); Windows is one of the targets you can build for from either.

## Publish with NativeAOT first

Turn NativeAOT on in the program's project, as for any .NET program:

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

```bash
dotnet publish -c Release
bin/Release/net11.0/osx-arm64/publish/MyApp
```

`dotnet publish` reports each place NativeAOT can't follow as a warning: IL2xxx for reflection that
trimming breaks, IL3xxx for code made at run time. Zero mode has neither, so every one of these is a
change the port would need anyway, and here you make it while the rest of the program is unchanged:

- **Reflection over your own types** (`GetType().GetProperties()`, `Activator.CreateInstance`)
  becomes code written out, or a source generator. A generator works in zero mode too, and so do
  your own ([Generate code at build time](../how-to/libraries/generate-code-at-build-time.html)).
- **`JsonSerializer` without a context** becomes `JsonSerializer` with a `[JsonSerializable]`
  context: the same source-generated code zero mode runs
  ([Turn objects into JSON and back](../how-to/text/serialize-json.html)).
- **`System.Reflection.Emit`, expression trees compiled at run time, `dynamic`** become ordinary
  code.

With `PublishAot` set, `dotnet run` and the debugger already run the program as NativeAOT would,
without code made at run time, so a test run shows what a warning means before you publish.

No warnings doesn't mean no reflection. NativeAOT keeps reflection it can follow at build time,
such as `typeof(Order).GetProperties()` on a type it can see, and publishes it without a word. Zero
mode has no reflection at all, so look for `System.Reflection` and `Type` members in the code as
well, and replace those the same way.

Fix every warning before going on: the program at this stop is the one each later step is compared
with.

## Move one component into a zero library

Choose a component with few dependencies on the rest of the program: a parser, a calculation, a
data model. Move its files into a new library project that builds for zero mode and for .NET:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

The program keeps its own SDK, its `net11.0` framework and `PublishAot`, and references the library as any
.NET project would:

```xml
<ItemGroup>
  <ProjectReference Include="../Engine/Engine.csproj" />
</ItemGroup>
```

```text
  MyApp.csproj  (Microsoft.NET.Sdk, net11.0, PublishAot)
       |
       +--> Engine.csproj  (ZeroCSharp.Sdk)
              zero03   checked by zero mode's rules, used by zero programs
              net11.0  what MyApp runs, on .NET's runtime
```

`ZeroDotnetTypes=Net` makes the library's .NET half an ordinary .NET library, using .NET's own
`Task`, streams and sockets, so a program that doesn't use the zero SDK can call it
([Build for .NET](../how-to/platforms/build-for-dotnet.html#libraries) explains the two modes). The program can't tell
the difference: it still builds, publishes and runs as before.

The `zero03` half is what finds the work. The program builds only the half it uses, so build the
library on its own to see it:

```bash
dotnet build Engine
```

It builds the moved code as zero mode does, and each error is one thing to change:

| Error | Change |
|---|---|
| A .NET type or member that isn't there | The zero version from [What to use instead](what-to-use-instead.html), or a C function through `[DllImport]` |
| CS9360, CS9362 and the other memory safety errors at a call or a pointer use | `unsafe { }` around the line, with a `// SAFETY:` comment ([Errors from classic unsafe code](../concepts/safety-rules.html#errors-from-classic-unsafe-code)) |
| CS9389, an `extern` (`[DllImport]`) that doesn't say whether it is safe | `safe extern` on the declaration when calling it can't break memory safety, `unsafe extern` when it can; a block at the call doesn't fix the declaration |
| ZERO007, a call that is unsafe in F# | The same, with `[<Safety "why">]` |

Code that compiles isn't done yet. Zero mode never runs a `catch` block, so an error the caller
handles becomes a return value, or the call goes in
[`Catch.Run`](../how-to/errors/recover-from-errors.html). An object made with `new` is never freed, so what a
component makes over and over goes in an arena
([Memory without a GC](../concepts/memory.html)). On .NET neither change is visible, which is why
the next step checks the component natively.

## Check each component natively

The library's .NET half runs on .NET's garbage collector, and a `throw` there unwinds through
`catch` blocks as usual. A component that leaks, or relies on a `catch`, works in the program and
fails only in zero mode. A small zero program that calls the component, built for a native target
and for .NET, shows both:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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

```bash
dotnet build
bin/Debug/zero03/osx-arm64/EngineCheck
dotnet bin/Debug/net11.0/EngineCheck.dll
```

The two should print the same. On Linux, use `linux-x64` or `linux-arm64` in place of
`osx-arm64`. With [`Arena.DebugChecks`](../how-to/memory/catch-arena-mistakes.html) on, which a Debug build turns on
for you, the native run also stops at an arena used after it was freed, or by two threads at once.
If the program has tests, they can call the component in this project the same way.

Then move the next component. A component that calls one already moved references its library,
and the program references both.

## Move the program itself

When what's left in the program is `Main` and the code that ties the components together, the
program itself becomes a zero project. List the native targets you want and keep `dotnet`, so the
program still builds as a .NET program for debugging and profiling:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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

A program and its zero libraries build for .NET in the same mode (ZERO016 otherwise), and a C#
library is `Net` on .NET, so the program keeps `ZeroDotnetTypes=Net`.
[Build for several targets](../how-to/platforms/build-for-several-targets.html) explains the list, and
[Targets](../concepts/targets.html) has the targets past the desktop ones.

## What NativeAOT doesn't check

NativeAOT clears the way for zero mode, but its warnings only cover what NativeAOT itself can't
do. These differences compile without a warning in both, and the native runs of the components
are what show them:

- A `catch` block never runs in zero mode, and a `throw` ends the program unless something
  between it and `Main` is a `Catch.Run`.
- Nothing is freed outside an arena.
- Runtime casts that need generic variance can stop the program. An implicit conversion from
  `List<string>` to `IEnumerable<object>` works with [variant dispatch](../concepts/what-works.html#casts-and-variance).
- A `Type` has no name: `typeof` and `GetType()` work for comparing types, not for printing them.
- In zero mode the fibers of a thread share its `[ThreadStatic]` fields. On .NET each fiber is a
  thread, and with `ZeroDotnetTypes=Net` only `lib/`'s own fields travel between them, not a
  component's: a component that keeps per-thread state and runs on fibers sees it differently in
  the program and in its native check.

[Things that compile but behave differently](what-to-use-instead.html#things-that-compile-but-behave-differently)
has the whole list.

See also: [Your first port](first-port.html), [What to use instead](what-to-use-instead.html),
[Build for .NET](../how-to/platforms/build-for-dotnet.html), and [Create a reusable library](../how-to/libraries/create-a-library.html).
