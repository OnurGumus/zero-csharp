---
name: zero-csharp
description: Write, port, build and debug C# or F# programs using ZeroCSharp.Sdk, zero03, ZeroTarget, dotnet zero or bflat zero mode without a .NET runtime or GC.
---

# Zero C# and F#

Read the project file first. Check its `ZeroCSharp.Sdk` version, language,
`ZeroTarget` or `ZeroTargets` and any `Directory.Build.props`. Keep the
project's pinned version. `dotnet zero --version` identifies the checker,
which can be newer than the project.

## Choose the starting point

- **New app.** Use .NET SDK 10.0.400 or later. If the templates are missing,
  install `ZeroCSharp.Templates` with `dotnet new install`. Run
  `dotnet new zero -o App` or `dotnet new zero -lang 'F#' -o App`.
  Keep the generated SDK version and let Zero choose `zero03`. Setting
  `TargetFramework` yourself causes ZERO001.
- **Port.** Run `dotnet zero check MyApp.csproj` or use the `.fsproj`
  on a trusted project. This evaluates MSBuild. Add `--framework net11.0`
  if that is the framework you want to check. Exit 1 means findings,
  2 means the check couldn't run. Check omitted dependencies separately
  before replacing APIs. Native builds need libraries targeting `zero03`.
- **Existing app.** Reproduce the behavior with `dotnet build` and
  `dotnet run` in the project directory. Use `-p:ZeroTarget=wasm`, for
  example, to build or run a specific target. Use `ZeroTarget` in place
  of a runtime identifier. See [targets and templates](references/targets.md)
  for cross-compilation, .NET 11, publishing and small machines.

## Decide what has to stay alive

Native heap objects normally live until exit. Start with ordinary `Main`
and allocate shared configuration once. For repeated work, first try
a reusable buffer with `In.ReadLine(span)` or `TryFormat`.

With SDK 0.27.0 or later, put `using var scope = Temporary.Open();`
**inside** a synchronous loop or helper. In F# use `temporary { ... }`,
or `use scope = Temporary.Open()` when optimization is off. Return a count
or other independent value. Never retain a temporary object in a cache,
an outer collection or queued work. Close the scope before awaiting.

For work that suspends, explicit arenas, ownership checks or ZERO035–037,
read [lifetimes and async requests](references/lifetimes.md). Starting a
worker inside a temporary scope can leave it using freed data.

## Check differences from .NET

- In an SDK newer than 0.27.0, `try`, `catch`, `finally` and `using` work
  in native executables and the Zero libraries they use. `ZERO039` marks a
  refused form: `catch ... when` in C#, a handler in a C# iterator, or
  `stackalloc` inside `try`. In a loop, catch inside an object scope, so
  the exception is freed too. With SDK 0.28.0, put `Temporary.Open()` in a
  helper and catch in the caller. Newer builds also check a handler in
  the same function. Catch inside to use temporary data, or outside
  to keep the exception after disposal.
- In SDK 0.27.0 and earlier, in native libraries (`NativeLib=Shared`) and
  with `ZeroExceptionHandling=false`, a throw skips `catch`, `finally` and
  `using`. Use `Catch.Run` or `Catch.RunAsync` around one operation and
  keep cleanup after it. In F#, `try ... with` still works inside `async`
  and `task`, and `Catch.result` returns a `Result`.
- Native tasks run on cooperative fibers. Use `Task.RunOnThread` for a
  blocking call and `Parallel.For` for CPU work on supported targets.
  Give each thread its own arenas and mutable collections.
- For member lookup use the experimental `ZeroReflection` support in SDK
  0.27.0 or later. Check the exact types on a native build. For serialization
  prefer generated code. See [API and source guide](references/apis.md)
  for reflection, F#, collections, interop, ZeroScript and worked examples.
- Verify unfamiliar APIs against a matching checkout of
  [zero-csharp](https://github.com/OnurGumus/zero-csharp). Look in `samples/`,
  `sdk/test/fixtures/`, `lib/` and `zerocore/`. For a released version use
  its `sdk-v<version>` tag; its guides may be in other folders of `docs/`, so
  look for a guide by its file name. A newer branch or the
  [published docs](https://onurgumus.github.io/zero-csharp/) can describe
  features absent from the user's package.

## Verify the result

Build every requested target and run representative inputs where possible.
Report which targets ran, which only built and any failures. Use a native
build to check lifetimes. For loops measure memory over repeated batches
after warm-up. For constrained devices report the binary size and room
left for heap and stack. A correct result on .NET can hide native leaks.
