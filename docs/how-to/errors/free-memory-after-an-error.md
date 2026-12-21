---
title: Free memory after an error
index: 101
---

# Free memory after an error

A program tries to reach a server, fails, waits and tries again, for days. Each failed attempt
makes objects: at least the exception, and often a message for it. In .NET the garbage collector
removes them. [Zero mode](../../concepts/glossary.html#zero-mode) has no garbage collector, so what
`new` makes stays in memory until the program ends, and the program grows with every failure.

This page shows how to free everything a failed attempt made. It builds on
[`Catch.Run`](recover-from-errors.html), which runs code and returns what it threw.

## Give each attempt memory you can empty

An [arena](../../concepts/glossary.html#arena) is a block of memory that you can empty in one
step. The idea is to let every object of one attempt go into an arena, and to empty the arena
before the next attempt:

```text
 attempt 1    arena: | exception | message |          the attempt failed
 Reset        arena: |                     |          empty again
 attempt 2    arena: | exception | message |          the same memory, used again
```

`Connect` always fails here, to show the worst case:

<!-- sample: samples/Catches.cs retry -->
```csharp
static void Connect(string host)
    => throw new IOException(string.Concat("no answer from ", host));

// Tries up to limit times. What a failed attempt news, the exception
// and its message included, goes to the arena, and the Reset after the
// attempt frees it: nothing else ever would.
static int Retry(Arena attempts, int limit)
{
    int failed = 0;
    while (failed < limit)
    {
        Exception? error = Catch.Run(ref attempts, static (ref Arena a) =>
        {
            // SAFETY: nothing made in the scope is used after the Reset
            unsafe
            {
                using (a.AllocateObjectsHere())
                    Connect("example.org");
            }
        });
        if (error == null)
            break;
        failed++; // error and its Message are the arena's: use them here
        unsafe { attempts.Reset(); } // SAFETY: nothing from it is kept
    }
    return failed;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs retry -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let connect (host: string) : unit =
    raise (IOException(String.Concat("no answer from ", host)))

// Tries up to limit times. What a failed attempt makes, the exception and
// its message included, goes to the arena, and the Reset after the attempt
// frees it: nothing else ever would.
[<Safety "nothing made in the scope is used after the Reset">]
let retry (attempts: Arena) limit =
    let mutable failed = 0
    let mutable connected = false
    while not connected && failed < limit do
        let result =
            Catch.result (fun () ->
                use _ = attempts.AllocateObjectsHere()
                connect "example.org")
        match result with
        | Ok () -> connected <- true
        | Error _ ->
            failed <- failed + 1 // the error is the arena's: use it here
            attempts.Reset()
    failed
```

Create the arena once and pass it in:

```csharp no-sample
Arena attempts = Arena.Create();
int failed = Retry(attempts, 1000);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the call of the function above"
let attempts = Arena.Create()
let failed = retry attempts 1000
```

<div class="lang-text" data-lang="csharp">

After a first attempt, which makes a few things the program keeps, a thousand more attempts leave
nothing behind. A test in the repository checks that.

</div>

<div class="lang-text" data-lang="fsharp">

What `connect` makes and the exception are freed this way. The function passed to `Catch.result` is
itself a small object that stays. The section
[below](#call-catch.run-without-making-objects) shows how to free that one too.

</div>

These are the parts that matter:

- **`AllocateObjectsHere()`** sends every object that is made in its block to the arena. Without
  it, `new` uses the ordinary heap, which is never emptied. When a throw skips the end of the
  block, `Catch.Run` ends it for you.
- **`Reset()`** empties the arena. It comes after `Catch.Run`, so it runs after a failure too.
- **Use the exception before `Reset`.** The exception and its message are in the arena as well.
  Print them, or decide what to do, first.

<div class="lang-text" data-lang="csharp">

Both calls stand in an `unsafe` block, because the compiler can't check that nothing from the arena
is used after `Reset`. The `// SAFETY:` comments say why it is right here.
[The memory safety rules](../../concepts/safety-rules.html) explains this use of `unsafe`.

The lambda is `static` and gets the arena as a `ref` parameter, so that the call itself makes no
object. The section [below](#call-catch.run-without-making-objects) explains this form.

</div>

<div class="lang-text" data-lang="fsharp">

`[<Safety "...">]` tells the build why it is right to call `Reset`: the compiler can't check that
nothing from the arena is used afterwards.

</div>

### Open the block inside the callback

Put `AllocateObjectsHere()` inside the callback, as above, not around `Catch.Run`. A lambda that
uses no variable from outside, such as a `static` one, is itself an object. The program makes it
once, at its first use, and keeps it. If that first use is inside the block, the lambda's object
goes into the arena and `Reset` frees it, although the program will use it again.
[Ordinary objects in an arena](../../concepts/memory.html#ordinary-objects-in-an-arena)
has more about this.

### Keep the exception longer

To store the last error, for example to show it later, copy it out of the arena before you empty
it. `CopyOut` copies an object, and everything it refers to, to wherever new objects go at that
moment. Here that is a second arena, `report`, which lives longer:

```csharp no-sample
Exception kept;
unsafe
{
    // SAFETY: kept is in report, and error isn't used after the Reset
    using (report.AllocateObjectsHere())
        kept = attempts.CopyOut(error);
    attempts.Reset();
}
Console.WriteLine(kept.Message); // still there
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "the copy is in report, and error isn't used after the Reset">]
let keep (attempts: Arena) (report: Arena) (error: exn) =
    let kept =
        use _ = report.AllocateObjectsHere()
        attempts.CopyOut error
    attempts.Reset()
    kept
```

## Memory you take from an arena yourself

`Catch.Run` never empties an arena of yours. If the callback takes memory from one directly, as
`AllocSpan` does below, that memory stays taken after a throw. The answer is the same: `Reset`
after `Catch.Run`, where it runs in both cases.

<!-- sample: samples/Catches.cs arena -->
```csharp
// The Reset comes after Catch.Run, so it runs whether the work
// returned or threw, and frees what either left in the arena.
Arena work = Arena.Create();
int failures = 0;
for (int attempt = 0; attempt < 3; attempt++)
{
    Exception? failure = Catch.Run(ref work, static (ref Arena a) =>
    {
        Span<int> numbers;
        // SAFETY: not used after the Reset below
        unsafe { numbers = a.AllocSpan<int>(1000); }
        numbers.Fill(1);
        throw new IOException("the disk is full");
    });
    if (failure != null)
        failures++; // look at the exception here, before the Reset
    unsafe { work.Reset(); } // SAFETY: nothing from the arena is kept
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The Reset comes after Catch.result, so it runs whether the work returned
// or threw, and frees what either left in the arena.
let work = Arena.Create()

[<Safety "nothing from the arena is used after the Reset">]
let attempt () =
    let failure: Result<unit, exn> =
        Catch.result (fun () ->
            let numbers = work.AllocSpan<int>(1000)
            numbers.Fill(1)
            raise (IOException("the disk is full")))
    let failed = Result.isError failure // look at it here, before the Reset
    work.Reset()
    failed

let mutable attemptsFailed = 0
for _ in 1 .. 3 do
    if attempt () then attemptsFailed <- attemptsFailed + 1
```

Sometimes the arena also holds data you want to keep, so you can't empty it completely. Then open
a [scope](../../concepts/glossary.html#scope) on it with `OpenScope`. The end of a scope frees only
what was taken since it was opened. Open the scope before `Catch.Run`, so that its end isn't
skipped.

An arena that is created inside the callback, and `NativeMemory` allocated there, can't be freed
after a throw, because nothing refers to them anymore. Create and free them outside `Catch.Run`.

<a id="state-without-a-closure"></a>

## Call Catch.Run without making objects

<div class="lang-text" data-lang="csharp">

A lambda that uses a variable of the method around it needs an object that holds the variable.
The compiler makes a new one each time the method runs. That is fine for a few calls. In a loop
that never ends, it is one more thing that is never freed.

So `Catch.Run` has a form that passes the variable in. You give it the variable by `ref`, and the
lambda receives it as a parameter. The word `static` makes the compiler refuse any other variable
from outside:

</div>

<div class="lang-text" data-lang="fsharp">

A function that uses a value from the code around it needs an object that holds the value, called
a closure. F# makes a new one each time the code runs. A `ref` cell, as in the example below, is
one more object. That is fine for a few calls, but in a loop that never ends these objects add up.

F# has no form of `Catch.result` that avoids them. Instead, put the whole round of the loop in an
`AllocateObjectsHere` block, and empty its arena after the round:

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing made in a round is used after its Reset">]
let tryOnce (round: Arena) host =
    let failed =
        use _ = round.AllocateObjectsHere()
        let calls = ref 0
        let result =
            Catch.result (fun () ->
                calls.Value <- calls.Value + 1
                connect host)
        Result.isError result && calls.Value = 1
    round.Reset()
    failed
```

Here the block may be around `Catch.result`, because the function uses `calls` and `host` from
outside, so the program makes a new object for it in every round and keeps none.

This is the example with a `ref` cell:

</div>

<!-- sample: samples/Catches.cs state -->
```csharp
var counter = new Counter();
e = Catch.Run(ref counter, static (ref Counter c) =>
{
    c.Calls++;
    c.Result = 7;
    throw new InvalidOperationException("after the changes");
});
// counter.Calls is 1 and counter.Result 7: they stay as they were
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs state -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// What the code changed before it threw stays changed: here, a ref cell's
// value, as C#'s state passed by ref.
let calls = ref 0
let changed: Result<unit, exn> =
    Catch.result (fun () ->
        calls.Value <- calls.Value + 1
        raise (InvalidOperationException("after the changes")))
// calls.Value is 1: it stays as it was
```

The example also shows that a throw undoes nothing. What the code changed before it threw stays
changed.

<div class="lang-text" data-lang="csharp">

To pass several things in, put them in a struct, as `Counter` is one here.
[Survive running out of memory](handle-out-of-memory.html) has a complete program that does this.

</div>

## What differs by target

On the [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), ordinary objects go
to .NET's garbage collector, whatever block is open. The same code works there, and `Reset` frees
only what was taken from the arena directly.
