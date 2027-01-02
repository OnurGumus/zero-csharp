---
title: Recover from errors
index: 1
---

# Recover from errors

A file isn't there, or a server doesn't answer. The program should say so and go on. In a Zero
program you write this as in .NET, with `try`, `catch` and `finally`.

**This needs an SDK newer than 0.27.0.** In 0.27.0 and earlier, `try` and `catch` compile, but the
`catch` block never runs. There, and in a few kinds of builds today, use `Catch.Run`:
[When catch blocks don't run](without-catch-blocks.html).

<a id="use-ordinary-handlers"></a>
<a id="catch-an-exception"></a>

## Catch an exception

This program makes a backup copy of three files. The second file doesn't exist:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs copy -->
```csharp
string[] names = ["a.txt", "b.txt", "c.txt"];
foreach (string name in names)
{
    try
    {
        Copy(name, name + ".bak");
        Console.WriteLine($"copied {name}");
    }
    catch (IOException e)
    {
        Console.WriteLine($"skipped {name}: {e.Message}");
    }
}

static void Copy(string from, string to)
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs copy -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let copy (from: string) (``to``: string) =
    use source = new FileStream(from, FileMode.Open, FileAccess.Read)
    use target = new FileStream(``to``, FileMode.Create)
    source.CopyTo(target)

for name in [ "a.txt"; "b.txt"; "c.txt" ] do
    try
        copy name (name + ".bak")
        printfn "copied %s" name
    with :? IOException as e ->
        printfn "skipped %s: %s" name e.Message
```

To try it, add `using System;` and `using System.IO;` (`open` in F#) at the top, put two small files named
`a.txt` and `c.txt` in the project folder, and start the program there with `dotnet run`:

```text
copied a.txt
skipped b.txt: Could not find file '/home/ann/Backup/b.txt'.
copied c.txt
```

The missing file gives a `FileNotFoundException`, which is a kind of `IOException`, so the handler accepts
it. Three things are easy to get wrong:

- **Catch only what you expect.** Any other exception goes on to the next handler further out. If there is
  none, the program ends and prints the message, so a mistake in the program itself still shows up.
- **Wrap one file, not the whole loop.** With the loop inside the `try`, the failure of `b.txt` would skip
  `c.txt` too.
- **When bad input is normal, don't throw.** For text that a person types, `int.TryParse` returns false and
  makes no exception at all.

The buffers and exceptions stay in memory after the copy. If you copy files in a loop,
[open a temporary scope per file](#free-the-memory-of-each-try) and return a status.

### When bad input is common

If all you need is a number or a fallback, `TryParse` avoids creating an exception.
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

<div class="lang-text" data-lang="fsharp">

### Several cases in F#

A `with` can have several cases, conditions with `when`, and `Failure` for what `failwith` raises:

<!-- sample: sdk/test/fixtures/fserrors/Program.fs cases -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let explain (work: unit -> unit) =
    try
        work ()
        "it worked"
    with
    | :? FileNotFoundException -> "the file is missing"
    | :? IOException as e when e.Message.Length < 40 -> e.Message
    | :? IOException -> "the disk or the network failed"
    | Failure message -> "failwith said: " + message
```

An exception that no case accepts goes on to the next handler, as in .NET.

</div>

<a id="nothing-runs-on-the-way-back"></a>
<a id="put-cleanup-after-catch.run"></a>

## Clean up with finally and using

On its way to the handler, a throw runs the `finally` blocks and disposes what a `using` holds, from the
inside out:

```text
 Main
  +- try
      +- Import
          +- Load
              +- throw     1. something fails
          +- finally       2. import.tmp is deleted
  +- catch                 3. the handler runs
```

This is why the `using` lines in `Copy` are enough: both files are closed, whether the copy works or not.
For cleanup that isn't a `Dispose`, use `finally`. `Import` writes a temporary file and always deletes it:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs finally -->
```csharp
static void Import(string text)
{
    File.WriteAllText("import.tmp", text);
    try { Load("import.tmp"); }
    finally { File.Delete("import.tmp"); } // runs either way
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs finally -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let import (text: string) =
    File.WriteAllText("import.tmp", text)
    try
        load "import.tmp"
    finally
        File.Delete "import.tmp" // runs either way
```

`Load` is any method that reads the file and may throw. If cleanup itself throws, the new exception takes
the place of the first one, as in .NET. In C#, `throw;` in a handler passes the exception on and keeps its
stack trace.

[Clean up after an error](clean-up-after-an-error.html) has more: locks, semaphores, and cleanup that should
run only after a failure.

## Free the memory of each try

Zero has no garbage collector. Everything that a try makes stays in memory until the program ends:
the exception, its message, the objects for the open files. `using` closes a file, but doesn't free
the memory of its object. On a Mac, `Copy` from the start of this page leaves about 8,500 bytes for each
file that it copies, and about 800 when the file is missing.

If the caller only needs to know what happened, open a
[temporary scope](../memory/temporary/temporary-scopes-newer.html) **before** calling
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
and a manual [object scope](../reference/glossary.html#object-scope).
Here the caller supplies the arena.

<!-- sample: sdk/test/fixtures/cserrors/Program.cs scope -->
```csharp
static bool TryBackUp(Arena work, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        try
        {
            Copy(name, name + ".bak");
            return true;
        }
        catch (IOException e)
        {
            Console.WriteLine($"skipped {name}: {e.Message}");
            return false;
        }
    }   // the new name, the streams and the exception are freed here
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs scope -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let backUp (name: string) =
    try
        copy name (name + ".bak")
        true
    with :? IOException as e ->
        printfn "skipped %s: %s" name e.Message
        false

[<Safety "only true or false leaves the scope">]
let tryBackUp (work: Arena) (name: string) =
    arena work {
        return backUp name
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

The message is printed inside the scope, because the exception is gone when the scope has closed. Only
`true` or `false` leaves the function. <span class="lang-text" data-lang="csharp">You promise that with
`unsafe` and the `SAFETY` comment.</span><span class="lang-text" data-lang="fsharp">You promise that with
`[<Safety "...">]`. The `try` is in a function of its own, because an `arena` block can't contain
`try ... with`.</span> If you only need a status, use the checked `Catch.Run` pattern above.
SDK 0.29.0 and later also let you
[catch inside a temporary scope](../memory/temporary/temporary-scopes-newer.html#catch-an-error-inside-or-outside-the-scope).
The checker still refuses the virtual `Message` property inside that scope.

**Calls that use the same arena must run one after another.** If two overlap, the first one to end frees
memory that the other still needs, and the program crashes. Give each thread, and each task or fiber that
can wait in the middle, [an arena of its own](../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

<a id="null-references-and-division-by-zero"></a>

## Null references, bad indexes and other mistakes

A handler also catches the mistakes that .NET reports as exceptions: a null reference, a division by zero,
an index out of range, a failed cast.

<!-- sample: sdk/test/fixtures/cserrors/Program.cs null -->
```csharp
try
{
    Console.WriteLine(NoText()!.Length);
}
catch (NullReferenceException)
{
    Console.WriteLine("there was no text");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs null -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
try
    printfn "%d" (noText().Length)
with :? NullReferenceException ->
    printfn "there was no text"
```

`NoText()` returns `null` here, so reading its length fails.

On Linux, macOS, Android and Windows, the first `try` or `Catch.Run` that the program enters sets up the
protection for null references. Before that, a null reference ends the program without a message. UEFI
can't catch one at all.
[Catch null references and faults](catch-null-references.html#catch-null-references-and-faults) lists every mistake with its
exception, and what each target does.

<a id="get-a-value-back"></a>

## Return an exception as a value

Sometimes the caller should decide what a failure means, or you want to keep the exception for later.
`Catch.Run` runs a function and returns the exception that came out of it, or `null` if there was none. In F#,
`Catch.result` returns a `Result`:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs as-value -->
```csharp
Exception? error = Catch.Run(() => Copy("b.txt", "b.txt.bak"));
if (error != null)
    Console.WriteLine($"failed: {error.Message}");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs as-value -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match Catch.result (fun () -> copy "b.txt" "b.txt.bak") with
| Ok () -> ()
| Error e -> printfn "failed: %s" e.Message
```

- **Look at every result.** `Catch.Run` catches every type of exception and prints nothing. If you ignore
  what it returns, the failure is hidden.
- **An inner handler comes first.** `Catch.Run` returns only what no `catch` inside it has handled. `finally`
  blocks and `using` inside it run as usual.
- **It closes what was left open.** After a throw, `Catch.Run` closes files and sockets that were opened
  inside without a `using`. A plain `catch` doesn't.

<div class="lang-text" data-lang="csharp">

`Catch.Run` has a second form that gives you the function's result in an `out` parameter:
`Catch.Run(() => int.Parse(text), out int number)`. After a throw, `number` is 0, or in general the
`default` of its type. The type `Exception?` says that the value can be null. Without
`<Nullable>enable</Nullable>` in the project file, leave the `?` out.

</div>

## What can't be caught

These end the program, whatever is around them:

- **A pointer to a wrong address**, in `unsafe` code or into freed memory. If
  [page protection](../memory/checks/catch-arena-mistakes.html) is on, a message says which arena the
  memory came from.
- **Running out of stack space**, for example when a method calls itself without end.
- **A throw out of a static constructor.** Jumping out would leave the type half made. A
  `Lazy<T>` is a way around it: it remembers the exception of its factory and throws it again at
  every read.
- **A throw out of a `Parallel.For` body**, when the handler is around the loop. A `try` inside the body
  works.

In these cases it matters where you put the handler:

- **[Fibers](../reference/glossary.html#fiber), threads and timers.** A throw only reaches a handler in the
  same fiber or thread.
  [Catch errors in async code, fibers and threads](catch-errors-in-async-code.html) shows where to put it.
- **Interrupt handlers on a microcontroller** need the `try` inside the interrupt handler
  ([Interrupt handlers](catch-errors-in-async-code.html#interrupt-handlers)).
- **C code that calls back into your program.** If your method, marked `[UnmanagedCallersOnly]`, throws to a
  handler outside the C function, the jump skips the rest of that C function. It never finishes what it was
  doing. Put the `try` inside your method instead.

- <a id="sequence-cleanup"></a>**Sequence cleanup.** In SDK builds, synchronous loops over generic enumerators in the
  core libraries dispose them when the sequence or a callback throws. This includes `Seq.iter`, `Seq.toList`,
  `String.Join`, `new List<T>(...)` and LINQ's `Count` and `ToArray`. An F# sequence's `finally` runs on disposal.
  A direct bflat build skips this SDK step.

<a id="what-the-build-refuses"></a>

## What the build refuses

The SDK rewrites each `try` while it builds your program and the Zero libraries it uses. A few forms can't be
rewritten. The build then stops with [ZERO039](../reference/zero-messages.html), which names the method and the reason. It
checks library methods too, even those that you don't call.

| Refused | Write instead |
|---|---|
| a condition on a C# `catch`, as in `catch (IOException e) when (...)`. An F# `when` works | test the condition in the handler, and use `throw;` if it is false |
| `try`, `using` or `lock` in a C# iterator, a method with `yield return`. So is a `foreach` there over a list or an `IEnumerable`, because it contains a hidden `try`. An F# `seq { }` with `finally` or `use` builds, but [read when it runs](#sequence-cleanup) | loop over an array or with `for`, or return a list |
| in F#, `try ... with` inside `seq { }`, `[ ... ]` or `[| ... |]` | a function with the `try ... with`, which the expression calls |
| `stackalloc` inside a `try` or `using` block | allocate the buffer before the block |
| a method with a `ScratchScope` local and a handler | move one of them to another method |
| a native C# program with handlers that also exports C functions by name, on desktop systems | use `Catch.Run` in the exported methods, and [turn handlers off](without-catch-blocks.html) |

### Scopes that a handler uses

A handler can use an [object scope](../reference/glossary.html#object-scope), or a `ServiceScope` from
[dependency injection](../guides/packages/dependency-injection.html), that was opened inside its `try`. The SDK keeps
such a scope open for the handler.

From SDK 0.30.0, if the `try` opens a service scope and reads its `ServiceProvider`, the SDK also keeps
the scope open when a local holding a reference can still be read in the handler or after the `try`.
That local might be a service. This can keep a scope open longer than necessary. A `using` or F# `use`
still closes it at the end of its block. For predictable cleanup, open the scope **before** the
`try` and dispose it after the last use of the service.

The build cannot protect every service saved in a field or obtained inside a helper that hides
the scope. Follow these rules when a handler needs the scope:

- **Keep the scope in a local variable.** When the build sees a scope opened in the `try` go into
  a field, property, array or struct, it reports ZERO039. This includes assigning to an F# module's
  mutable value and storing an object that wraps the scope. A property assignment can fail the
  build even if the handler never reads the property.
- **Return a new scope by value.** Passing a scope by `ref` or `out` can leave the caller with a
  closed scope if the helper throws. If you pass a scope as an `object` alongside a `ref object`,
  the build checks whether the helper can save it or pass it on. If the build cannot inspect
  the helper, it rejects the call.
- **Don't hide a `ServiceScope` in an `object`.** A helper that returns a scope as an `object` can
  hide it from the check. A `catch` can then close the scope before you use it. Accessing its
  `ServiceProvider` throws `ObjectDisposedException` and its services are gone.
- **Don't let a lambda carry a `ServiceScope` out of the `try`.** The build refuses a helper that saves or returns
  such a lambda.
- **Open `ObjectAllocator.Lasting()` and heap guards before the `try`** if the handler needs them.
- **Declare a `ServiceScope` with `var`.** As an `IServiceScope` it works too, but leaves an object in memory
  (ZERO040).

An exception that leaves a scope is copied out before the scope frees its memory. This is so for
`Temporary.Open()`, and for `OpenObjectScope()` or `OpenScope()` in a `using`. The copy follows the rules of
`Arena.CopyOut`. If you empty an arena yourself, with `Reset` or `Restore`, keep the exception elsewhere first.

## What it costs

Each `try` that is running takes some stack space, and the first one in a program adds the code that saves and
restores a position on the stack. A program without any contains none of that code. In C#, `using`, `lock` and a
`foreach` over a list also make a `finally`, even if you never write `try`. On a small target such as the
Commodore 64, compare the size of the program.

## What differs by target

| Target | What is different |
|---|---|
| [.NET](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) | .NET's own exception handling. All forms work, also the refused ones above |
| WebAssembly | Needs a browser or other host with standard WebAssembly exception handling (`try_table`). An error raised by the WebAssembly engine itself, called a trap, isn't caught: for example an access outside the module's memory |
| UEFI | A null reference can't be caught |
| Native shared libraries, and programs with GPU kernels (`ZeroGpu`) | [Handlers don't run](without-catch-blocks.html) |

Null references and divisions by zero also differ by target and processor
([the table](catch-null-references.html#what-differs-by-target)).

<a id="out-of-memory"></a>
<a id="async-code"></a>

## Where to go next

| You want to | Read |
|---|---|
| release a lock, a semaphore or a connection after a failure | [Clean up after an error](clean-up-after-an-error.html) |
| retry for days without using more and more memory | [Free memory after an error](clean-up-after-an-error.html#free-memory-after-an-error) |
| refuse a request that needs too much memory, and keep serving | [Survive running out of memory](catch-null-references.html#survive-running-out-of-memory) |
| catch what an async method, a fiber or a thread throws | [Catch errors in async code, fibers and threads](catch-errors-in-async-code.html) |
| handle errors in a native library, or without the SDK | [When catch blocks don't run](without-catch-blocks.html) |

## How it works

.NET finds a handler by reading tables that describe every method on the stack. A Zero program has no such
tables. The SDK moves the body of each `try` into a method of its own and calls it through a function that
first saves its place on the stack. A `throw` jumps back to the innermost saved place, much as `longjmp` does
in C. The code there tests the type of the exception and runs the handler, or runs the `finally` block and
throws again. With no saved place, the program prints the message and ends. `Catch.Run` uses the same mechanism.

The SDK rewrites copies that it makes for the native build. Your project's own `.dll` and the NuGet cache stay
as they are. The runtime and the library that come with the SDK aren't rewritten, but what they throw reaches your
handlers.

**Exception handling in native programs is experimental.** If something behaves differently than on .NET, please
[report it](https://github.com/OnurGumus/zero-csharp/issues).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The rewriter is `sdk/ZeroCSharp.Bitcode/ExceptionRegions.cs`, its runtime part `lib/ExceptionRegion.cs`, and the
jump itself zerocore's `Runtime/Catch.cs`. The examples on this page are `sdk/test/fixtures/cserrors` and
`fserrors` (`sdk/test/run.sh exception_examples`). For C# samples with an explicit `try`, `build.sh` runs the
same rewriter. `./build.sh SmallHandlers` and `./run.sh SmallHandlers` test a typed `catch` and `finally`.
[GPU samples and three low-level tests](without-catch-blocks.html) keep the direct bflat behavior.
