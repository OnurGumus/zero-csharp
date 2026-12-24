---
title: Recover from errors
index: 1
---

# Recover from errors

A native program can handle an error where it happens or return it to its
caller as a value. Native SDK executables use ordinary exception handlers
by default, including those in referenced Zero projects and packages.

## Use ordinary handlers

For example, this function returns 42 for `"42"` and −1 for `"bad"`.
A number too large for an `int` still throws `OverflowException`.

<!-- sample: sdk/test/fixtures/csexceptions/Program.cs parse -->
```csharp
static int Parse(string text)
{
    try { return int.Parse(text); }
    catch (FormatException) { return -1; }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsexceptions/Program.fs parse -->
```fsharp
let parse (text: string) =
    try System.Int32.Parse(text)
    with :? System.FormatException -> -1
```

A throw reaches the nearest enclosing handler that matches its type,
including a base type. On the way out, `finally` blocks run from the inside
out and `using` calls `Dispose`. If cleanup throws, the new exception goes
to the next handler. In C#, `throw;` preserves the original stack trace.

**Native exception handling is experimental.** The SDK rewrites private
copies for the native build. A lock taken in a referenced Zero library is
released before the caller's handler runs. The original project output
and NuGet cache stay unchanged. A C# async method still hands an uncaught
error to its task. A checked temporary scope copies an escaping exception
out before it frees its storage. The SDK does the same for a standard
`using` or F# `use` of `Arena.OpenObjectScope()` or `Arena.OpenScope()`.
The `Arena.CopyOut` rules apply to the exception and
its fields. If you rewind an arena yourself, keep the exception alive too.

Each active `try` takes stack space. The first one links recovery code.
A `using`, `lock` or `foreach` can introduce a `finally` even if you never
write `try`. Check the size on small targets.

The SDK reports [ZERO039](zero-messages.html) for unsupported cases such
as conditional filters, iterators with handlers, and methods that combine
handlers with `ScratchScope` locals. Allocate a stack
buffer before entering a `try` or `using` block. A `stackalloc` inside
the protected body could outlive its stack frame. Inside a protected
block, have a helper return an `Arena.ObjectScope` by value. Writing
the scope through `out` or `ref` can leave it untracked if the helper
throws. Keep the scope in a local variable. The SDK reports ZERO039 for
by-reference calls and stores to an object scope field. When assigning
a scope in a protected block, use the local directly. A `ref` alias can
hide its use in a handler and also gets ZERO039. If a ref struct
contains a scope, calling its instance methods inside a protected block
or carrying a value assigned there into a handler also gets ZERO039.
This includes generic fields and `ref` arguments that can hold a scope.
If a handler needs an `ObjectAllocator.Lasting()` scope or a heap guard,
open it before the `try`. The SDK reports ZERO039 when a scope of either
kind is assigned inside the protected block and used after it.
For dependency injection, assign the result of `CreateScope()` directly
to a `ServiceScope` local if a handler needs it. The SDK keeps that scope
alive through the handler. It also checks locals typed as `IServiceScope`,
`IDisposable` or `object` for a boxed scope, even when a factory returned
it. A generic local also keeps the scope alive when its type parameter
is `ServiceScope`. Prefer `ServiceScope` to avoid the allocation described
by ZERO040. Storing a scope in an array or field or writing it through
`ref` or `out` inside the protected block can hide its lifetime. The SDK
reports ZERO039 for these writes, including destinations such as an
`object` field or an `out object` argument that could hold a boxed scope.
Use the local directly instead of a `ref` alias. A struct wrapping the
scope or a delegate capturing it can also hide the scope from the
handler. Keep those values inside the protected block. A helper that
saves or returns a callback capturing the scope gets ZERO039. Invoke
the callback directly or use a synchronous call such as `Catch.Run`
when the SDK cannot verify how a helper uses it.
The check covers methods in referenced Zero libraries, even unused ones.
F# supports the simple type test above. A desktop C# program that needs a
handler rewrite must have a standard entry point and no named native exports.

The SDK leaves the prebuilt runtime and framework libraries unchanged.
Exceptions from those libraries can reach your handlers. Cleanup in the
libraries still depends on their own implementation. Direct bflat builds,
native shared libraries and GPU projects do not enable the rewrite.

## Disable native handlers

To keep the direct bflat behavior for the whole native application, set
this property on the executable or build with
`dotnet build -p:ZeroExceptionHandling=false`.

```xml
<PropertyGroup>
  <ZeroExceptionHandling>false</ZeroExceptionHandling>
</PropertyGroup>
```

With this setting a throw jumps to the nearest `Catch.Run` or ends the
program. Intervening handlers and ordinary disposals are skipped.
Direct bflat builds, the prebuilt framework, GPU kernels and native shared
libraries do not go through this SDK rewrite. The .NET target always uses
.NET's own exception handling.

## Return an exception as a value

`Catch.Run` works with either setting. It returns the exception that
escapes the callback, or `null` if the callback handles the error or
finishes normally. An inner `catch` can therefore handle an error before
`Catch.Run` sees it. An inner `Catch.Run` returns an error to its caller
without throwing into the surrounding `catch`.

Use `finally` for cleanup on every exit. Use `Catch.Defer` for cleanup only
if the owning `Catch.Run` or async method fails or is canceled. A plain
`try` does not own deferred callbacks. If its `catch` handles the error and
the owner finishes successfully, those callbacks never run.

The rest of this page describes recovery with native handlers disabled.

## Catch an exception

This program makes a backup copy of three files. The second file doesn't exist. The program
should say so, and still copy the third one.

```csharp no-sample
using System;
using System.IO;

string[] names = { "a.txt", "b.txt", "c.txt" };
foreach (string name in names)
{
    Exception error = Copy(name, name + ".bak");
    if (error == null)
        Console.WriteLine($"copied {name}");
    else if (error is IOException)
        Console.WriteLine($"skipped {name}: {error.Message}");
    else
        throw error; // not a file problem: don't hide it
}

// Copies a file. Returns what went wrong, or null.
static Exception Copy(string from, string to) => Catch.Run(() =>
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.IO

// Copies a file. Returns what went wrong as an Error.
let copy (from: string) (``to``: string) =
    Catch.result (fun () ->
        use source = new FileStream(from, FileMode.Open, FileAccess.Read)
        use target = new FileStream(``to``, FileMode.Create)
        source.CopyTo(target))

for name in [ "a.txt"; "b.txt"; "c.txt" ] do
    match copy name (name + ".bak") with
    | Ok () -> printfn "copied %s" name
    | Error (:? IOException as e) -> printfn "skipped %s: %s" name e.Message
    | Error e -> raise e // not a file problem: don't hide it
```

To try it, put two small files named `a.txt` and `c.txt` in the project folder, and start the
program there with `dotnet run`:

```text
copied a.txt
skipped b.txt: Could not find file '/home/ann/Backup/b.txt'.
copied c.txt
```

For three files you can let the program end and give the memory back.
If you copy files all day, [open a temporary scope for each file](#free-the-memory-of-each-try)
to free the buffers and any exception before the next copy.

<div class="lang-text" data-lang="csharp">

`Catch.Run` runs the lambda. If the lambda finishes, `Catch.Run` returns `null`. If something
inside it throws, in the lambda itself or in any method it calls, `Catch.Run` returns that
exception.

The caller then decides what the exception means. `error is IOException` does the job of
`catch (IOException)`. It is true here because the missing file gives a `FileNotFoundException`,
which is a kind of `IOException`.

</div>

<div class="lang-text" data-lang="fsharp">

`Catch.result` is the F# form of `Catch.Run`. It runs the function and returns a `Result`: `Ok`
with what the function returned, or `Error` with the exception, if something inside it threw.

The caller then decides what the exception means. The pattern `Error (:? IOException as e)` does
the job of `with :? IOException as e`. It matches here because the missing file gives a
`FileNotFoundException`, which is a kind of `IOException`.

</div>

Three things in this program are easy to get wrong:

- **Look at every result.** `Catch.Run` prints nothing. If you ignore what it returns, the
  failure is hidden.
- **Throw what you don't expect again.** The last branch does that. The exception then goes to
  the next `Catch.Run` further out, if this one runs inside another. With none, the program ends
  and prints the message. So a mistake in the program itself still shows up.
- **Wrap one file, not the whole loop.** A throw leaves the lambda at once. With the loop inside
  the lambda, the failure of `b.txt` would skip `c.txt` too.

<div class="lang-text" data-lang="csharp">

Other examples on these pages write the type as `Exception?`, because it can be null. The
compiler accepts the `?` without a warning when the project file has
`<Nullable>enable</Nullable>`. Without that setting, leave the `?` out.

</div>

## What happens without Catch.Run

This is what a `throw` does when no `Catch.Run` is waiting for it, even inside a `try`:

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

The program prints this on standard error and stops with an exit code other than 0:

```text
Unhandled exception: the queue is empty
at +0x1487c +0x14b60 +0x2a0c +0x2002c
```

The second line says where the program was. Debug builds print it on Linux, macOS, Windows, iOS
and Android, and `dotnet run` turns the numbers into method names.
[Find where a program stopped](find-where-a-program-stopped.html) explains how to read it.

## Get a value back

Often the code that can fail also computes something.

<div class="lang-text" data-lang="csharp">

For that, `Catch.Run` has a second form with an `out` parameter. It receives what the lambda
returned:

```csharp no-sample
foreach (string text in new[] { "42", "forty" })
{
    Exception error = Catch.Run(() => int.Parse(text), out int number);
    if (error == null)
        Console.WriteLine($"{text} is {number}");
    else
        Console.WriteLine($"{text}: {error.Message}");
}
```

If the lambda throws, `number` is 0, or in general the `default` of its type.

</div>

<div class="lang-text" data-lang="fsharp">

`Catch.result` already does this: the value is in `Ok`.

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
for text in [ "42"; "forty" ] do
    match Catch.result (fun () -> Int32.Parse text) with
    | Ok number -> printfn "%s is %d" text number
    | Error e -> printfn "%s: %s" text e.Message
```

</div>

```text
42 is 42
forty: The input string 'forty' was not in a correct format.
```

### When bad input is common

Each failure above makes an exception and a message. If all you need is a
number or a fallback, `TryParse` avoids the exception and the callback.
Here is a version you can call in a loop.

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.cs parse -->
```csharp
static int ReadCount(string text, int fallback)
{
    return int.TryParse(text, out int count) ? count : fallback;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.fs parse -->
```fsharp no-check reason="the temporary_recovery SDK test builds and runs it"
let readCount (text: string) fallback =
    let mutable count = 0
    if Int32.TryParse(text, &count) then count else fallback
```

With a fallback of `-1`, the result is 42 for `"42"` and -1 for both `"forty"`
and `"2147483648"`, which is too large for an `int`. Use the Boolean from
`TryParse` directly if you need to distinguish invalid input from a valid -1.

<div class="lang-text" data-lang="fsharp">

Passing `&count` avoids allocating a tuple for the result when optimization is off.

</div>

## Change existing try/catch code

Native SDK projects can keep ordinary handlers for the supported cases
[above](#use-ordinary-handlers). For direct bflat builds or projects that
disable native handlers, use these equivalents.

| Ordinary handlers | With native handlers disabled |
|---|---|
| `try { work } catch (Exception e) { handle }` | `var e = Catch.Run(() => { work });` then `if (e != null) { handle }` |
| `catch (IOException e)` | `if (e is IOException io)` |
| `throw;` in a `catch` | `throw e;` (its stack trace then starts from this line) |
| `finally { cleanup }` | the code after `Catch.Run`, as the next section shows |
| `Exception.StackTrace` | the same property, but it holds numbers instead of names ([how to read them](find-where-a-program-stopped.html#log-where-a-caught-exception-came-from)) |

<a id="nothing-runs-on-the-way-back"></a>

## Put cleanup after Catch.Run

With native handlers disabled, a throw jumps straight to the nearest
`Catch.Run` and skips the cleanup in between.

```text
 Main
  +- Catch.Run   <--------------------------+  returns the exception
      +- your lambda  (finally: skipped)    |
          +- Load     (finally: skipped)    |
              +- throw ---------------------+  one jump
```

In this mode, `finally` and `using` still run on normal exit. To cover
both paths, put cleanup after `Catch.Run`. This works with either setting.
Here `Import` deletes its temporary file even if loading it fails.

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

Here `Load` is any method that reads the file and may throw. The last lines throw the exception
again, because a `finally` block also cleans up without hiding the error.

**Files and sockets need no code from you.** After a throw, `Catch.Run` closes those that were
opened inside it and are still open. That is why the `using` lines in `Copy` above are safe
although a throw skips them. It also releases locks taken inside. Memory and some other things
stay yours to release:

- [Clean up after an error](clean-up-after-an-error.html) lists what is released for you and what
  isn't, and shows how to release something you can't reach from outside the callback.
- [Free memory after an error](free-memory-after-an-error.html) shows how to stop a program that
  keeps trying from using more memory with each failure.

## Free the memory of each try

Zero has no garbage collector. Everything that a try makes stays in memory until the program ends:
the exception, its message, the objects for the open files. `using` closes a file, but doesn't free
the memory of its object. On a Mac, `Copy` from the start of this page leaves about 8,500 bytes for each
file that it copies, and about 1,000 when the file is missing.

If the caller only needs to know what happened, open a
[temporary scope](../memory/temporary-scopes-newer.html) **before** calling
`Catch.Run`. Decide what to report while the exception is still alive. Only the
status leaves the scope.

This version needs a newer build than SDK 0.27.0. Use `System` and `System.IO`.
In C#, put these members in a class.

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.cs backup -->
```csharp
enum BackupStatus { Copied, IoError, OtherError }

static Exception? Copy(string name) => Catch.Run(() =>
{
    using var source = File.OpenRead(name);
    using var target = File.Create(name + ".bak");
    source.CopyTo(target);
});

static BackupStatus BackUp(string name)
{
    using var scope = Temporary.Open();
    var error = Copy(name);
    if (error == null) return BackupStatus.Copied;
    if (error is IOException) return BackupStatus.IoError;
    return BackupStatus.OtherError;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.fs backup -->
```fsharp no-check reason="the temporary_recovery SDK test builds and runs it"
type BackupStatus = Copied = 0 | IoError = 1 | OtherError = 2

let backUp (name: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use source = File.OpenRead(name)
        use target = File.Create(name + ".bak")
        source.CopyTo(target)))
    match error with
    | null -> BackupStatus.Copied
    | :? IOException -> BackupStatus.IoError
    | _ -> BackupStatus.OtherError
```

Call `BackUp(name)` in C# or `backUp name` in F# for each file. With the same
three files as above, the results are `Copied`, `IoError`, `Copied`. Report
`OtherError` separately or stop the loop so a programming mistake doesn't look
like a missing file.

- Make the new name inside the scope. Otherwise even the `.bak` strings add up.
- On success, `using` or `use` closes both streams. If opening the destination
  fails, [`Catch.Run` closes the source](clean-up-after-an-error.html#what-exactly-is-closed).
  A failure during a write can leave a partial file.
- In C#, the helper takes `name` so the compiler creates the callback and
  the object holding `name` after the scope opens. In F#, pass an `Action`
  directly to `Catch.Run` so the SDK can check its body.

After warm-up, 100 rounds left the heap the same size in both languages.
The test also tries a destination that cannot be opened and a null file name.

<a id="print-the-original-message"></a>

### When you need the original message

`Exception.Message` can run code in a subclass, so the temporary checker
refuses it. To print the message, use the original two-argument `Copy`
and a manual [object scope](../../concepts/glossary.html#object-scope).
Here the caller supplies the arena.

```csharp no-sample
static bool TryBackUp(Arena work, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        Exception error = Copy(name, name + ".bak");
        if (error != null)
            Console.WriteLine($"skipped {name}: {error.Message}");
        return error == null;
    }   // the new name, the streams and the exception are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only true or false leaves the scope">]
let tryBackUp (work: Arena) (name: string) =
    arena work {
        match copy name (name + ".bak") with
        | Ok () -> return true
        | Error e ->
            printfn "skipped %s: %s" name e.Message
            return false
    }   // the new name, the streams and the exception are freed here
```

Make the arena once, before the loop. Here `names` is the array or list with the three file names:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);   // made once, before the loop
foreach (string name in names)
    if (TryBackUp(work, name))
        Console.WriteLine($"copied {name}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)   // made once, before the loop
for name in names do
    if tryBackUp work name then
        Console.Write("copied ")   // printfn would leave an object behind
        Console.WriteLine(name)
```

The output is the same as before, and a call now leaves nothing behind, whether the copy works or not. The
new file name is made inside the scope too. If the loop passed `name + ".bak"`, each round would leave that
string behind.

Print the message before the scope closes. Only `true` or `false` may leave
this function. The safety annotation is your promise that nothing keeps the
exception or any other object made in the scope.

**Calls that use the same arena must run one after another.** If two overlap, the first one to end frees
memory that the other still needs, and the program crashes. Give each thread, and each task or fiber that
can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

<a id="null-references-and-division-by-zero"></a>

## Null references, bad indexes and other mistakes

The mistakes that .NET reports as exceptions come back from `Catch.Run` too: a null reference, a
division by zero, an index out of range, a failed cast.

<!-- sample: samples/Faults.cs catch-null -->
```csharp
Exception? e = Catch.Run(static () => { s_sink = NoText()!.Length; });
// e is a NullReferenceException: the fault came back as one
```

<div class="fs-alt"></div>

<!-- sample: samples/Faults.fs catch-null -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let length: Result<int, exn> = Catch.result (fun () -> noText().Length)
// Error (NullReferenceException)
```

`NoText()` returns `null` here, so reading its length fails.

On Linux, macOS, Android and Windows there is one condition for null references: the program must
have called `Catch.Run` at least once, anywhere. Before the first call, a null reference ends the
program without a message. UEFI can't catch one at all.
[Catch null references and faults](catch-null-references.html) lists every mistake with its
exception, and what each target does.

## In F#

`raise`, `failwith` and `invalidArg` throw as in .NET, and `Catch.result` gives you a `Result`:

<!-- sample: sdk/test/fixtures/fscatch/Program.fs result -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match Catch.result (fun () -> download url path) with
| Ok size -> printfn "%d bytes" size
| Error (:? IOException as e) -> printfn "couldn't: %s" e.Message
| Error e -> raise e
```

`Catch.Run` works from F# too, and returns the exception or `null`.

- **`try ... with`, `try ... finally` and `use`** work in supported
  native SDK code. See the [type test example](#use-ordinary-handlers).
  With handlers disabled, a throw skips these blocks and disposals.
  `Catch.result` still closes files and sockets left open inside.
- **Inside `async { }` and `task { }`** the constructs `try ... with` and
  `try ... finally` work as in .NET, because each piece of such a block runs in a `Catch.Run`
  of its own ([F# async, tasks and agents](../fsharp/fsharp-async-and-agents.html)).

## What it doesn't catch

These end the program even inside `Catch.Run`:

- **A pointer to a wrong address**, in `unsafe` code or into freed memory. If
  [page protection](../memory/catch-arena-mistakes.html) is on, a message says which arena the
  memory came from.
- **Running out of stack space**, for example when a method calls itself without end. An
  endless loop is similar: the program doesn't stop, but it never comes back to `Catch.Run`.
- **A throw out of a static constructor.** Jumping out would leave the type half made. A
  `Lazy<T>` is a way around it: it remembers the exception of its factory and throws it again at
  every read.
- **A throw in a `Parallel.For` body**, when `Catch.Run` is around the loop. A `Catch.Run` inside
  the body works.

In these cases it matters where you put the `Catch.Run`:

- **[Fibers](../../concepts/glossary.html#fiber), threads, timers and async methods.** A throw
  only reaches a `Catch.Run` in the same fiber or thread.
  [Catch errors in async code, fibers and threads](catch-errors-in-async-code.html) shows where
  to put it.
- **Interrupt handlers on a microcontroller** need a `Catch.Run` inside the handler
  ([Interrupt handlers](catch-errors-in-async-code.html#interrupt-handlers)).
- **C code that calls back into your C#.** If your method, marked `[UnmanagedCallersOnly]`,
  throws to a `Catch.Run` outside the C function, the jump skips the rest of that C function too.
  It never finishes what it was doing. Put the `Catch.Run` inside your method instead.

## What differs by target

| Target | What is different |
|---|---|
| [.NET](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) | `Catch.Run` is a real `try`/`catch`. `catch` and `finally` blocks and `using` disposals between the throw and `Catch.Run` do run. Code that puts its cleanup after `Catch.Run` works in both. |
| WebAssembly | `Catch.Run` needs SDK 0.26.0 or later, and a browser or other host with standard WebAssembly exception handling (`try_table`). An error raised by the WebAssembly engine itself, called a trap, isn't caught: for example an access outside the module's memory. |
| UEFI | A null reference can't be caught. |

Null references and divisions by zero also differ by target and processor
([the table](catch-null-references.html#what-differs-by-target)).

<a id="out-of-memory"></a>
<a id="async-code"></a>

## Where to go next

| You want to | Read |
|---|---|
| release a lock, a semaphore or a connection after a failure | [Clean up after an error](clean-up-after-an-error.html) |
| retry for days without using more and more memory | [Free memory after an error](free-memory-after-an-error.html) |
| refuse a request that needs too much memory, and keep serving | [Survive running out of memory](handle-out-of-memory.html) |
| catch what an async method, a fiber or a thread throws | [Catch errors in async code, fibers and threads](catch-errors-in-async-code.html) |

## How it works

`Catch.Run` remembers its place on the stack, the memory that holds the running methods. A
`throw` jumps back to the innermost place remembered on the same stack, much as `longjmp` does in
C. The native SDK also marks each protected region, so a handler or cleanup
inside the callback gets control first. With no such place it prints the message and ends the program.

While your code runs, `Catch.Run` also keeps a list of the files, sockets and locks it opened or
took. When a throw comes back, it goes through that list and closes what is left.

Ordinary handlers and `Catch.Run` share the code that saves and restores
a stack position. A program that uses neither can leave that code out.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Catch.Run` is in `lib/Catch.cs`, and the jump itself in zerocore's `Runtime/Catch.cs`.
`samples/Catches.cs` and `samples/Network.cs` run the examples on this page and the pages it
links to (`./run.sh Catches`), and `tests/expected/Catches.txt` lists every case they check. The
uncaught throw is the `throw` case of `samples/Guards.cs` (`./run.sh Guards throw`).

`sdk/test/run.sh temporary_recovery` checks the backup, semaphore and parsing
examples in C# and F#, with optimization on and off.
