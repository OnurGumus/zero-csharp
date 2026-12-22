---
title: Recover from errors
index: 1
---

# Recover from errors

You want a program to report a failure, such as a missing file or a dropped connection, and
then go on. In ordinary .NET you write `try` and `catch` for that. In
[zero mode](../../concepts/glossary.html#zero-mode), which means a program built without the
.NET runtime, `try` and `catch` still compile, but the `catch` block never runs: a `throw` ends
the program.

`Catch.Run` takes their place. You give it the code that can fail. It runs that code and gives
you the exception back as an ordinary value, or `null` if nothing went wrong.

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** For three files that is fine. In a program that copies all day, the buffers of the files and the exceptions stay in memory. [Free the memory of each try](#free-the-memory-of-each-try) shows the fix.

</div>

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each failure makes an exception and a message, and each call makes an object for the function. Check such text with `int.TryParse`, or [free the memory of each try](#free-the-memory-of-each-try).

</div>

When bad input is normal, as it is for text a person types, `int.TryParse` is simpler. It
returns false and doesn't make an exception at all.

## Change existing try/catch code

Each part of a `try` statement has something that takes its place:

| .NET | Zero mode |
|---|---|
| `try { work } catch (Exception e) { handle }` | `var e = Catch.Run(() => { work });` then `if (e != null) { handle }` |
| `catch (IOException e)` | `if (e is IOException io)` |
| `throw;` in a `catch` | `throw e;` (its stack trace then starts from this line) |
| `finally { cleanup }` | the code after `Catch.Run`, as the next section shows |
| `Exception.StackTrace` | the same property, but it holds numbers instead of names ([how to read them](find-where-a-program-stopped.html#log-where-a-caught-exception-came-from)) |

<a id="nothing-runs-on-the-way-back"></a>

## Put cleanup after Catch.Run

In .NET, a `throw` goes back through the methods that were running, one by one, and runs their
`finally` blocks and `using` disposals on the way. A zero program doesn't do that. The `throw`
jumps straight to `Catch.Run`, and nothing between the two runs:

```text
 Main
  +- Catch.Run   <--------------------------+  returns the exception
      +- your lambda  (finally: skipped)    |
          +- Load     (finally: skipped)    |
              +- throw ---------------------+  one jump
```

When nothing is thrown, `finally` and `using` run as usual. Only a throw skips them.

So put cleanup in the code after `Catch.Run`. `Catch.Run` returns in both cases, which means the
code after it always runs, as a `finally` block would. This `Import` writes a temporary file and
deletes it whether loading it worked or not:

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

A program that copies files all day should free that. So call `Copy` from a function that opens an
**object scope**. While the scope is open, new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that the caller made before. When the
scope closes, they are all freed:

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

The message is printed inside the scope, because the exception is gone when the scope has closed. Only
`true` or `false` leaves the function. <span class="lang-text" data-lang="csharp">You promise that with
`unsafe` and the `SAFETY` comment.</span><span class="lang-text" data-lang="fsharp">You promise that with
`[<Safety "...">]`.</span> A [temporary scope](../memory/temporary-scopes.html) would be simpler, but
the SDK refuses `Catch.Run` in it with error `ZERO036`.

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

- **`try ... with` and `try ... finally`** behave as C#'s do: the `with` part never runs, and the
  `finally` part runs only when nothing was thrown.
- **`use`** works like C#'s `using`: a throw skips it, but `Catch.result` closes the files and
  sockets that were opened inside.
- **Inside `async { }` and `task { }`** it is different: there `try ... with` and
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
C. With no such place it prints the message and ends the program.

While your code runs, `Catch.Run` also keeps a list of the files, sockets and locks it opened or
took. When a throw comes back, it goes through that list and closes what is left.

A program that never calls `Catch.Run` contains none of its code.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Catch.Run` is in `lib/Catch.cs`, and the jump itself in zerocore's `Runtime/Catch.cs`.
`samples/Catches.cs` and `samples/Network.cs` run the examples on this page and the pages it
links to (`./run.sh Catches`), and `tests/expected/Catches.txt` lists every case they check. The
uncaught throw is the `throw` case of `samples/Guards.cs` (`./run.sh Guards throw`).
