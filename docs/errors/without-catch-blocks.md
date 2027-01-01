---
title: When catch blocks don't run
index: 5
---

# When catch blocks don't run

In most Zero programs, [`try`, `catch` and `finally` work as in .NET](recover-from-errors.html). In a few
builds they don't run. A `throw` there skips every `catch` and `finally` block and the end of each `using`, and
ends the program, unless a `Catch.Run` is waiting for it. This page shows how to handle errors in such code.

## Is this page for you?

Handlers don't run in these cases:

| Case | Why |
|---|---|
| SDK 0.27.0 and earlier | the SDK couldn't do it yet |
| a [native library](../guides/libraries/build-a-native-library.html) that another program loads | the SDK rewrites handlers only in executables |
| a program with [GPU kernels](../guides/speed/run-code-on-the-gpu.html) (`ZeroGpu`), its ordinary code included | the SDK doesn't combine the two yet |
| a program compiled by invoking bflat directly | bflat alone skips the exception rewriter |
| a project with `ZeroExceptionHandling` set to `false` | you turned them off |

The repository's `build.sh` runs the SDK's rewriter for C# samples with an explicit `try`.
For example, `./build.sh FirstPort` followed by `./run.sh FirstPort try` catches the missing file.
GPU samples and the low-level tests `Arena`, `Guards` and `Catches` keep the behavior described here.

You can turn handlers off to make a program smaller, or because it needs something that they can't be combined
with. Set the property in the project of the executable. It then counts for the Zero libraries it uses, too:

```xml
<PropertyGroup>
  <ZeroExceptionHandling>false</ZeroExceptionHandling>
</PropertyGroup>
```

In F#, `try ... with` and `try ... finally` **directly inside `task { }` or `async { }`** work in every build,
because those builders handle them.

## What a throw does

Without a `Catch.Run`, a `throw` ends the program, even inside a `try`:

<!-- sample: samples/Guards.cs throw-panic -->
```csharp
try
{
    throw new System.InvalidOperationException("the queue is empty");
}
catch (System.InvalidOperationException)
{
    // Never runs: the throw has already ended the program.
    Console.WriteLine("caught");
}
```

The program prints this on standard error and stops with an exit code other than 0. The second line, in
Debug builds, [says where it was](debug-a-program.html#find-where-a-program-stopped):

```text
Unhandled exception: the queue is empty
at +0x1487c +0x14b60 +0x2a0c +0x2002c
```

[`Catch.Run`](recover-from-errors.html#return-an-exception-as-a-value) runs a function. If something in it
throws, the `throw` jumps straight back to `Catch.Run`, which returns the exception:

```text
 Main
  +- Catch.Run   <--------------------------+  returns the exception
      +- your lambda  (finally: skipped)    |
          +- Load     (finally: skipped)    |
              +- throw ---------------------+  one jump
```

When nothing is thrown, `finally` and `using` run as usual. Only a throw skips them.

<a id="change-existing-try-catch-code"></a>

## Change existing try/catch code

| Ordinary handlers | With `Catch.Run` |
|---|---|
| `try { work } catch (Exception e) { handle }` | `var e = Catch.Run(() => { work });` then `if (e != null) { handle }` |
| `catch (IOException e)` | `if (e is IOException io)`, and `throw e;` for the types you don't expect |
| `throw;` in a `catch` | `throw e;` (its stack trace then starts from this line) |
| `finally { cleanup }` | the code after `Catch.Run`, as the next section shows |
| `await` in a `try` | `await Catch.RunAsync(async () => { ... })` |

In F#, `Catch.result` returns a `Result`: match on `Ok` and `Error`.

## Put cleanup after Catch.Run

`Catch.Run` returns in both cases, so the code after it always runs, as a `finally` block would. This `Import`
writes a temporary file and deletes it whether loading it worked or not:

```csharp no-sample
static void Import(string text)
{
    File.WriteAllText("import.tmp", text);
    Exception error = Catch.Run(() => Load("import.tmp"));
    File.Delete("import.tmp"); // runs either way
    if (error != null)
        throw error;           // let the caller know
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let import (text: string) =
    File.WriteAllText("import.tmp", text)
    let result = Catch.result (fun () -> load "import.tmp")
    File.Delete "import.tmp" // runs either way
    match result with
    | Ok () -> ()
    | Error e -> raise e     // let the caller know
```

This code also works in a build that runs ordinary handlers, and on .NET. So does everything else on this page.
Use it in a library that has to work in all of them.

`Catch.Run` closes files and sockets that were opened inside it, and releases locks taken inside, although their
`using` and `lock` blocks were skipped. For other things, use
[`Catch.Defer`](clean-up-after-an-error.html#register-cleanup-with-catch.defer), or take them before `Catch.Run`.

## Call it from a native library

If a method that a native library exports lets a throw out, the program that loaded the library ends. So put a
`Catch.Run` in each exported method, and return a value that says whether it worked:

```csharp no-sample
[UnmanagedCallersOnly(EntryPoint = "average")]
public static int Average(int total, int people)
{
    Exception error = Catch.Run(() => total / people, out int share);
    return error == null ? share : -1;
}
```

With 0 people, the caller gets -1.

## Avoid objects for the callback

A lambda that uses a variable from outside makes a new object each time, which is never freed. That matters only
in code that runs very often. [Call Catch.Run without making
objects](clean-up-after-an-error.html#call-catch.run-without-making-objects) shows a form that makes none.
