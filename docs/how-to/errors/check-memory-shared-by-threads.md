---
title: Check memory shared by threads
index: 12
---

# Check memory shared by threads

Two threads that change the same list at the same time can damage it. That is true in .NET as well,
but there only that one list is damaged. In a zero program it can be worse. An
[arena](../../concepts/glossary.html#arena) is a block of memory that many objects share. If two
threads take memory from it at the same moment, both can get the same bytes, and then two unrelated
objects overwrite each other.

The build finds two common forms of this mistake and warns with the number ZERO028. The warning is
about arenas and the collections that live in them, such as `ArenaList` and `Dict`. This page shows
both forms and how to fix them.

<a id="an-arena-or-list-shared-between-threads-zero028"></a>

## Form 1: using a list before the thread has finished

`Task.RunOnThread` runs code on another thread. Here the method goes on using the list that it has
just given to the thread:

```csharp no-sample
ArenaList<int> list = ArenaList<int>.Create(arena);
Task t = Task.RunOnThread(() => { list.Add(1); });
list.Add(2); // warns: the thread may be adding at the same moment
t.Wait();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let list = ArenaList<int>.Create arena
let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
list.Add 2 |> ignore // warns: the thread may be adding at the same moment
t.Wait()
```

```text
Program.cs(7,1): warning ZERO028: Program.<Main>$ uses list after giving it
  to a thread (Task.RunOnThread), before waiting for that thread. An arena,
  ArenaList or Dict must not be used by two threads at once: give each
  thread its own, wait for the thread first, or take a lock around it.
```

Wait for the thread first, with `Wait()` or `await`. Then only one thread uses the list at a time, and
the warning goes away:

```csharp no-sample
Task t = Task.RunOnThread(() => { list.Add(1); });
t.Wait();
list.Add(2);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the fssharedthreads SDK test has the same lines"
let t = Task.RunOnThread(fun () -> list.Add 1 |> ignore)
t.Wait()
list.Add 2 |> ignore
```

## Form 2: changing a collection in a parallel loop

`Parallel.For` runs its body on several threads. Here all of them change the same dictionary:

```csharp no-sample
StrDict<int> names = StrDict<int>.Create(arena);
Parallel.For(0, 100, names, static (d, i) => d.Set("n", i)); // warns
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let names = StrDict<int>.Create arena
Parallel.For(0, 100, names, fun d i -> d.Set("n", i) |> ignore) // warns
```

```text
Program.cs(10,1): warning ZERO028: Program.<Main>$ the body given to
  Parallel.For changes state (StrDict`1::Set -> StrDict`1::Grow ->
  Arena::AllocArray), on every thread at once. An arena, ArenaList or Dict
  must not be used by two threads at once: give each thread its own, wait
  for the thread first, or take a lock around it.
```

The names in parentheses show how the change happens: `Set` makes the dictionary grow, and growing
takes memory from the arena. The same warning appears for the `Where` and `Select` of a parallel query.

There are two ways to fix it:

- Give each part of the loop an arena of its own, and put the results together after the loop.
  [Give each thread its own arena](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena)
  shows how. This is the faster way.
- Put a `lock` around the change. The threads then wait for each other at that place.

## What is allowed

These give no warning, because they are safe:

- **All threads only read** the collection.
- **Each thread writes its own item** in place, as in `array[i] = x`. Most parallel loops look like
  this.
- **[Fibers](../../concepts/glossary.html#fiber), `Task.Run` and `async` methods.** They all run on the
  thread that started them, one at a time.

Writing each item of an `ArenaList` needs a little care. The build doesn't warn about `list.Set(i, x)`,
but a Debug build stops the program there with `an ArenaList was used by two threads at once`. That
check looks only at the list, not at which item each thread writes. Write through the list's span
instead:

```csharp no-sample
Parallel.For(0, 1000, list, static (l, i) =>
{
    // SAFETY: nothing adds to the list during the loop.
    unsafe { l.AsSpan()[i] = (long)i * i; }
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing adds to the list during the loop">]
let fill (list: ArenaList<int64>) =
    Parallel.For(0, 1000, list, fun l i ->
        l.AsSpan().[i] <- int64 i * int64 i) |> ignore
```

<a id="what-the-check-doesnt-follow"></a>

## What it doesn't find

The build reads the code. It doesn't run it, so it misses some cases:

- a change made through a delegate or an interface
- a collection in a static field, unless the body of the loop itself changes it
- a use in another method that is called after `Task.RunOnThread`
- two pieces of code that use different locks for the same collection: any `lock` counts as the right
  one

In the other direction, it doesn't recognize `Monitor.TryEnter` or a `SemaphoreSlim` as a lock, so it
may warn about code that is protected by one.

There is a second check that works while the program runs. A Debug build stops a program when two
threads use one arena at the same time, if that really happens during the run
([Two threads using one arena or collection](../memory/catch-arena-mistakes.html#two-threads-using-one-arena-or-collection)).

[Hide a warning, or make it an error](check-at-build-time.html#hide-a-warning-or-make-it-an-error)
shows the project settings for ZERO028. The check came with SDK 0.22.0, and it doesn't run for the
[.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`).
