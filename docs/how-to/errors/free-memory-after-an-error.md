---
title: Free memory after an error
index: 4
---

# Free memory after an error

A program tries to reach a server, fails, waits and tries again, for days. Each failed attempt
makes objects: at least the exception, and often a message for it. In .NET the garbage collector
removes them. [Zero mode](../../concepts/glossary.html#zero-mode) has no garbage collector, so what
`new` makes stays in memory until the program ends, and the program grows with every failure.

This page shows how to free everything a failed attempt made. It builds on
[Recover from errors](recover-from-errors.html), which shows how to catch what was thrown.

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

<!-- sample: sdk/test/fixtures/cserrors/Program.cs retry -->
```csharp
static void Connect(string host)
    => throw new IOException(string.Concat("no answer from ", host));

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the Reset after the attempt
// frees it: nothing else ever would.
static int Retry(Arena attempts, int limit)
{
    int failed = 0;
    while (failed < limit)
    {
        try
        {
            // SAFETY: nothing made in the block is used after the Reset
            unsafe
            {
                using (attempts.AllocateObjectsHere())
                    Connect("example.org");
            }
            break;
        }
        catch (IOException)
        {
            failed++; // the exception is the arena's: use it here
        }
        finally
        {
            unsafe { attempts.Reset(); } // SAFETY: nothing from it is kept
        }
    }
    return failed;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs retry -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let connect (host: string) : unit =
    raise (IOException(String.Concat("no answer from ", host)))

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the Reset after the attempt
// frees it: nothing else ever would.
[<Safety "nothing made in the block is used after the Reset">]
let retry (attempts: Arena) limit =
    let mutable failed = 0
    let mutable connected = false
    while not connected && failed < limit do
        try
            try
                use _ = attempts.AllocateObjectsHere()
                connect "example.org"
                connected <- true
            with :? IOException ->
                failed <- failed + 1 // the exception is the arena's
        finally
            attempts.Reset()
    failed
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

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

The thousand attempts leave nothing behind. A test in the repository checks that.

These are the parts that matter:

- **`AllocateObjectsHere()`** sends every object that is made in its block to the arena. Without
  it, `new` uses the ordinary heap, which is never emptied. A throw ends the block on its way to
  the handler.
- **`Reset()`** empties the arena. It is in a `finally`, so it runs after a failure too.
- **Use the exception inside the handler.** The exception and its message are in the arena as well, and are
  gone after `Reset`.

<div class="lang-text" data-lang="csharp">

Both calls stand in an `unsafe` block, because the compiler can't check that nothing from the arena
is used after `Reset`. The `// SAFETY:` comments say why it is right here.
[The memory safety rules](../../concepts/safety-rules.html) explains this use of `unsafe`.

</div>

<div class="lang-text" data-lang="fsharp">

`[<Safety "...">]` tells the build why it is right to call `Reset`: the compiler can't check that
nothing from the arena is used afterwards.

</div>

The shorter `Temporary.Open()` can't be used here: the build refuses a `catch` inside a temporary scope with
`ZERO036`. A [scope on an arena](recover-from-errors.html#free-the-memory-of-each-try), the other form that these
pages use, does the same as the block and the `Reset` together.

### Keep the exception longer

To store the last error, for example to show it later, copy it out of the arena before you empty
it. Do it in the handler: `CopyOut` copies an object, and everything it refers to, to wherever new objects go at that
moment. Here that is a second arena, `report`, which lives longer:

```csharp no-sample
catch (IOException e)
{
    unsafe
    {
        // SAFETY: report isn't emptied while kept is in use
        using (report.AllocateObjectsHere())
            kept = attempts.CopyOut(e);       // still there after the Reset
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "report isn't emptied while the copy is in use">]
let keep (attempts: Arena) (report: Arena) (error: exn) =
    use _ = report.AllocateObjectsHere()
    attempts.CopyOut error                    // still there after the Reset
```

Each error you keep takes room in `report`. Before you keep the next one, set `kept` to null and call
`report.Reset()`.

## Memory you take from an arena yourself

A throw doesn't empty an arena of yours. If the code takes memory from one directly, as
`AllocSpan` does below, that memory stays taken. The answer is the same: `Reset` in a `finally`.

```csharp no-sample
try
{
    Span<int> numbers;
    // SAFETY: not used after the Reset below
    unsafe { numbers = work.AllocSpan<int>(1000); }
    numbers.Fill(1);
    throw new IOException("the disk is full");
}
catch (IOException)
{
    failures++;
}
finally
{
    unsafe { work.Reset(); } // SAFETY: nothing from the arena is kept
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing from the arena is used after the Reset">]
let attempt () =
    try
        try
            let numbers = work.AllocSpan<int>(1000)
            numbers.Fill(1)
            raise (IOException "the disk is full")
        with :? IOException -> false
    finally
        work.Reset()
```

The exception itself is an ordinary object here, about 300 bytes that stay on the heap. In a loop, free it as in the
first example.

Sometimes the arena also holds data you want to keep, so you can't empty it completely. Then open
a [scope](../../concepts/glossary.html#scope) on it with `OpenScope`. The end of a scope frees only
what was taken since it was opened, and with `using` it ends after a throw too.

If you create an arena or allocate `NativeMemory` for one attempt, destroy or free it in a `finally` as well.

<a id="state-without-a-closure"></a>

## Call Catch.Run without making objects

You need this section only if you use [`Catch.Run`](recover-from-errors.html#return-an-exception-as-a-value) in code
that runs very often. A `try` makes no object by itself. `Catch.Run` is given a function, and that can be one.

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

If you open an `AllocateObjectsHere` block, open it inside the lambda, not around `Catch.Run`. A `static` lambda is
itself an object, which the program makes at its first use and keeps. Inside the block, it would go into the arena,
and `Reset` would free it, although the program uses it again
([more about this](../../concepts/memory.html#ordinary-objects-in-an-arena)).

</div>

## What differs by target

On the [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), ordinary objects go
to .NET's garbage collector, whatever block is open. The same code works there, and `Reset` frees
only what was taken from the arena directly.
