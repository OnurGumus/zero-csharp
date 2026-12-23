---
title: Run ordinary .NET code in an arena
index: 4
---

# Run ordinary .NET code in an arena

You have code written for .NET: it splits strings, fills a `Dictionary`, builds a list. It runs again and
again, for each line of a file or each request of a server. On .NET, the garbage collector frees the objects
of every round. A native Zero program has none, so the objects of every round stay in memory, and the program
grows.

An **object scope** fixes that without changing the code. While the scope is open, every object that the code
makes goes into an **arena**, a block of memory that you created before. When the scope closes, all those
objects are freed in one step, and the next round uses the same memory again.

Try a [temporary scope](temporary-scopes.html) first. It does the same, and the SDK checks it during the
build. It accepts only code that it can check, though. For example, it refuses LINQ, and a `foreach` over
a `Dictionary`, with error `ZERO036`. Use an object scope for such code. The difference is that here **you** make sure that nothing uses
an object after the scope has closed.

## Free the objects of every round

This program reads lines of words. For each line, it reports the words that occur more than once:

```csharp no-sample
using System;
using System.Collections.Generic;

static class Program
{
    static string Repeated(Arena arena, string line)
    {
        Arena.ObjectScope scope;
        // SAFETY: only the copied string leaves the block.
        unsafe { scope = arena.OpenObjectScope(); }
        using (scope)
        {
            var counts = new Dictionary<string, int>();
            foreach (string word in line.Split(' '))
                counts[word] = counts.GetValueOrDefault(word) + 1;

            string report = "";
            foreach (var pair in counts)
                if (pair.Value > 1)
                    report += $"{pair.Key} x{pair.Value} ";
            return scope.CopyOut(report);
        }   // counts, the words and report are freed here
    }

    static void Main()
    {
        Arena lineArena = Arena.Create(4096);
        string[] lines = { "a b a c", "x y x x", "b b c c" };
        foreach (string line in lines)
            Console.WriteLine($"{line}: {Repeated(lineArena, line)}");
        Console.WriteLine($"Arena bytes in use: {lineArena.Used}");
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Collections.Generic

[<Safety "only the returned string leaves, and it is copied">]
let repeated (workspace: Arena) (line: string) =
    arena workspace {
        let counts = Dictionary<string, int>()
        for word in line.Split(' ') do
            counts[word] <- counts.GetValueOrDefault(word) + 1

        let mutable report = ""
        for pair in counts do
            if pair.Value > 1 then
                report <- report + pair.Key + " x" + string pair.Value + " "
        return report
    }   // counts, the words and report are freed here

let lineArena = Arena.Create(4096un)
for line in [ "a b a c"; "x y x x"; "b b c c" ] do
    printfn "%s: %s" line (repeated lineArena line)
printfn "Arena bytes in use: %d" lineArena.Used
```

```text
a b a c: a x2 
x y x x: x x3 
b b c c: b x2 c x2 
Arena bytes in use: 0
```

The code between the braces is ordinary .NET code. The rest is new:

- **`Arena.Create(4096)`** makes the arena, once, before the loop. It starts with 4096 bytes and takes more if
  a round needs more.

<div class="lang-text" data-lang="csharp">

- **`arena.OpenObjectScope()`** opens the scope. From here on, `new` on this thread takes memory from the
  arena. So does everything that makes objects for you, such as `Split` and `+=` on a string.
- **`using (scope) { ... }`** closes the scope at the closing brace, and that frees the objects.
- **`scope.CopyOut(report)`** makes a copy of the string outside the scope. Without it, you would return a
  string whose memory is freed a moment later.
- **`unsafe` and the `SAFETY` comment** are your promise that nothing else leaves the block. The compiler can't
  check that, so it asks you to write `unsafe`. The comment says why the promise is true
  ([more about both](../../concepts/glossary.html#unsafe-and-safety-comments)).

</div>

<div class="lang-text" data-lang="fsharp">

- **`arena workspace { ... }`** opens the scope and closes it after the last line. In between, every object that
  this thread makes takes its memory from the arena `workspace`. That includes the objects that `Split` and
  `+` make for you.
- **`return report`** copies the string to a place outside the scope before the scope closes. You can return a
  string, a number, or a struct of numbers. For anything else, such as a list, you get a compile error.
- **`[<Safety "...">]`** is your promise that nothing else leaves the scope. The compiler can't see everything,
  for example whether you store an object in a list that lives longer. Without the attribute, the build warns.

</div>

This is what happens in the arena:

```text
 scope opens      | free                                              |
 "a b a c"        | words | counts | report |  free                   |
 scope closes     | free                                              |   "a x2" was copied
 "x y x x"        | words | counts | report |  free                   |
```

The arena may also hold things that you put there earlier. The scope frees only what came after it opened.

The copied string isn't in the arena. It is where objects went before the scope opened, which is the heap
here, and it stays there until the program ends. That is fine for three short reports. If you keep one string
per round for a very long time, put the copies in an arena that you empty now and then, as in the next
section.

## Keep a result with `CopyOut`

<div class="lang-text" data-lang="csharp">

`scope.CopyOut` copies one string. For a list, a dictionary or an object of your own, use the method with the
same name on the arena, `arena.CopyOut(value)`. It copies the value and everything it refers to: for a list
of strings, the list and all its strings.

</div>

<div class="lang-text" data-lang="fsharp">

`arena { }` can return only a string or plain numbers. For a list, a dictionary or an object of your own, open
the scope with `use` and call `CopyOut` on the arena. It copies the value and everything it refers to: for a
list of strings, the list and all its strings.

</div>

Where does the copy go? To wherever new objects go at that moment. So first send new objects to another arena
with `AllocateObjectsHere()`, and then copy. In this example, `requests` is the arena for the work and `keep`
is the arena for the result:

<!-- sample: samples/NetCollections.cs object-scope-dotnet -->
```csharp
Arena.ObjectScope objects;
// SAFETY: nothing made in the block is used after it; the
// result is copied out into `keep` first.
unsafe { objects = requests.OpenObjectScope(); }
using (objects)
{
    // Code written for .NET, as it is.
    var counts = new Dictionary<string, int>();
    foreach (string word in line.Split(' '))
    {
        counts.TryGetValue(word, out int n);
        counts[word] = n + 1;
    }
    var repeated = new List<string>();
    foreach (KeyValuePair<string, int> pair in counts)
        if (pair.Value > 1)
            repeated.Add($"{pair.Key} x{pair.Value}");

    // Keep the list: copy it, and its strings, into `keep`.
    Arena.ObjectScope into;
    // SAFETY: keep isn't reset while `kept` is in use.
    unsafe { into = keep.AllocateObjectsHere(); }
    using (into)
        kept = requests.CopyOut(repeated);
}   // counts, repeated and the strings are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only the list copied into keep leaves the scope">]
let repeatedList (requests: Arena) (keep: Arena) (line: string) =
    use _ = requests.OpenObjectScope()
    let counts = Dictionary<string, int>()
    for word in line.Split(' ') do
        counts[word] <- counts.GetValueOrDefault(word) + 1

    let repeated = ResizeArray<string>()
    for pair in counts do
        if pair.Value > 1 then
            repeated.Add(pair.Key + " x" + string pair.Value)

    // Keep the list: copy it, and its strings, into `keep`.
    use _ = keep.AllocateObjectsHere()
    requests.CopyOut repeated
```

For the line `b b c c`, the result is a list with `b x2` and `c x2`. It stays good when `requests` is reset or
destroyed, because it is entirely in `keep`:

```text
 requests   | words | counts | repeated -> "b x2" "c x2" |     freed when the scope closes
                                  |
                               CopyOut
                                  v
 keep       | list -> "b x2" "c x2" |                          lives until you reset keep
```

When you no longer need the result, empty `keep` with `unsafe { keep.Reset(); }`, or `keep.Reset()` in F#. It is
marked unsafe for the same reason as the scope: you promise that nobody uses the old result any more.

### What `CopyOut` copies

It works for your own classes without any extra code, because the compiler records for each type which fields
are references, and `CopyOut` follows them.

- Objects, arrays, strings, lambdas and boxed values are copied. So are `List<T>`, `Dictionary`, `HashSet<T>`,
  `Queue<T>`, `Stack<T>` and `BitArray`. The copy of a collection later grows in the arena it was copied to.
- An object that two others refer to is copied once, and both copies refer to it. Objects that refer to each
  other in a circle work too.
- **Objects outside the arena are not copied.** The copy refers to the same ones, such as a string literal or
  an object on the heap. They live long enough anyway.
- **The items of an arena collection are not copied.** An `ArenaList` or a `Dict` holds a pointer to its items,
  and `CopyOut` follows only references. The copy would point to memory that is freed soon. Use `List<T>` and
  `Dictionary` in values that you copy out.

Two mistakes stop the program with a message:

| Message | What to do |
|---|---|
| `Arena.CopyOut: objects are being allocated in this arena; open AllocateObjectsHere on another one first` | The copy would go into the arena that you want to empty. Call `AllocateObjectsHere()` on another arena before you copy. |
| `Arena.CopyOut: the value lives outside the arena but holds objects from it; make it in the arena too` | For example, a list on the heap holds strings from the arena. Make the list inside the scope as well. |

<a id="a-value-that-changes-for-the-whole-run"></a>

If you have one value that changes for the whole run, such as the state of a game,
[Keep a value that changes for the whole run](keep-a-value-that-changes.html) shows how to use `CopyOut` with
two arenas.

<a id="wrap-the-code-in-an-object-scope"></a>

## What goes into the scope

| Freed when the scope closes | Not touched by the scope |
|---|---|
| arrays, strings, `StringBuilder` | arena collections such as `ArenaList` and `Dict`: they stay in the arena they were created in |
| `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>` made inside it | collections made before the scope opened |
| objects of your classes, boxed values, lambdas | memory from [`Arena.Scratch`](use-scratch-memory.html) |
| what library methods make for you, such as `Split` and `ToString()` | memory from [`NativeMemory`](free-memory-yourself.html) |

One exception in the right column: if an arena collection takes memory from the same arena while the scope is
open, that memory is freed too.

A scope counts only for the thread that opened it. In a [parallel loop](../concurrency/run-in-parallel.html),
give each thread an arena and a scope of its own.

<a id="net-collections-grow-where-they-were-made"></a>

## .NET collections grow where they were made

What happens when you made a `List<T>` before the scope, and add to it inside the scope? The list may need a
bigger array. It takes that array from the place where the list itself was made, and not from the open scope:

```text
 list made on the heap, grows inside a scope   ->  the new array is on the heap: safe
 list made in arena A, grows later             ->  the new array is in arena A
```

This holds for `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>` and `BitArray`. So one list on the
heap can collect numbers from every round.

Be careful with two cases:

- **The items can still be from the scope.** If you add a string that was made inside the scope, the list keeps
  a reference to freed memory. Copy the string first with `CopyOut`.
- **A list made in the same arena before the scope opened.** Its new array comes from that arena, after the
  point where the scope opened, so closing the scope frees it. Use a second arena for the list. The same
  goes for arena collections
  ([A collection that grew inside a scope](catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope)).

<a id="or-reset-the-arena-yourself"></a>

## Reset the arena yourself

`OpenObjectScope()` frees the objects when the block ends. Sometimes the objects should live a little longer,
for example until the next picture of a game is drawn. Then use `AllocateObjectsHere()`. It sends new objects
to the arena in the same way, but frees nothing at the end of its block. You free them later with `Reset()`,
which empties the whole arena.

This example does it 1,000 times, and counts how much the heap grows:

<!-- sample: samples/Arena.cs object-scope -->
```csharp
// Ordinary C# allocates with calloc and never frees. Inside
// AllocateObjectsHere the same code allocates in the arena, so
// resetting it frees everything the round created.
Arena rounds = Arena.Create(4096);
long heapBefore = System.GC.GetTotalAllocatedBytes();
int total = 0;
for (int round = 0; round < 1000; round++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created in the round is kept past the Reset.
    unsafe { objects = rounds.AllocateObjectsHere(); }
    using (objects)
    {
        int[] cells = new int[16];            // an array
        int offset = round;
        System.Func<int, int> shift = x => x + offset; // closure, delegate
        string text = Echo("ab") + Echo("cd"); // a new string
        total += shift(cells.Length) + text.Length;
    }
    unsafe { rounds.Reset(); } // SAFETY: see above.
}
long heapGrowth = System.GC.GetTotalAllocatedBytes() - heapBefore;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs object-scope -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Ordinary F# allocates with calloc and never frees. Inside an object
// scope the same code allocates in the arena, so resetting it frees
// everything the round created: the array, the closure, the string.
let rounds = Arena.Create(4096un)

[<Safety "nothing created in a round is kept past the Reset">]
let round (n: int) =
    let result =
        use _ = rounds.AllocateObjectsHere()
        let cells: int[] = Array.zeroCreate 16
        let shift = fun x -> x + n
        let text = echo "ab" + echo "cd"
        shift cells.Length + text.Length
    rounds.Reset()
    result

let heapBefore = GC.GetTotalAllocatedBytes()
let mutable rounded = 0
for i in 0 .. 999 do
    rounded <- rounded + round i
let heapGrowth = GC.GetTotalAllocatedBytes() - heapBefore
```

(`Echo` returns the string it gets. The sample uses it so that the compiler can't join the two texts during the
build.)

`heapGrowth` is 0 at the end: a thousand arrays, lambdas and strings left nothing on the heap. The C# sample
prints that, and also that the arena never needed a second block of memory:

```text
Objects in an arena, 1000 rounds: heap growth 0 bytes, arena blocks 1
```

You can check your own loop in the same way. `GC.GetTotalAllocatedBytes()` counts in a native Zero program all
bytes that were ever taken from the heap. Memory from arenas doesn't count. If the number is the same before
and after many rounds, the loop leaves nothing on the heap. The number can also grow for harmless reasons: a
`List<T>` on the heap that grows frees its old array, but the count doesn't go down again.
[Test memory usage](test-memory-usage.html) shows how to make a test of this.

<a id="what-must-not-outlive-the-scope"></a>

## Mistake: using an object after the scope closed

Here `best` is assigned inside the scope and read after it. `Player` is a class with a name and a score:

<!-- sample: samples/Guards.cs pages-object-after-scope -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Standard;
Arena frame = Arena.Create(4096, "frame");
Player best;
Arena.ObjectScope objects;
unsafe { objects = frame.OpenObjectScope(); }
using (objects)
{
    best = new Player { Name = "Ada", Score = Opaque(90) };
}   // best's memory is freed here
Console.WriteLine(ScoreOf(best));   // stops here
```

```text
Arena "frame":
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

The first line of the code turns on a check, called page protection, that takes away access to freed memory. In
a Debug build for Linux, macOS, Windows and the iOS simulator it is on already. Without the check, the program
may print `90` and look right, and fail much later. So run your program in a Debug build while you test it.
([Catch arena mistakes](catch-arena-mistakes.html) explains the checks. `Opaque` only stops the compiler from
working out the number during the build.)

**To fix it**, copy what you need with `CopyOut` before the scope closes.

<a id="caches-filled-on-first-use"></a>

Not every such mistake is so easy to see. A lambda that the compiler keeps, a table that is filled on first
use, or a task that is still running can also hold on to an object from the scope. If the program stops with a
message about a static field or an unfinished task, see
[Fix objects that outlive their scope](fix-objects-that-outlive-a-scope.html).

Two tools look for these mistakes without running the program. `[NoEscape]` on a method lets DotNetProve check
that no object leaves the scope
([Check row lifetimes](../errors/prove-nothing-outlives-a-scope.html#check-row-lifetimes-with-noescape)). If you pass
objects between parts of a program, [Check ownership and borrowing](check-ownership.html) checks who may still
use them.

## Check that a round allocates nothing

`[NoAlloc]` makes the build warn when a method may allocate. A method that opens a scope always gets the
warning (ZERO027), because the arena may need more memory. Mark only the inner part that should work without
new memory, and pass it a span.
[Work on an arena's data](noalloc-library-calls.html#arenas-scopes-and-collections) has the
code. To check that a round gives back all memory of the arena, put `arena.AssertNoGrowth()` around the scope
in a test, as that page shows too.

## The same code on .NET

If you build for .NET (`ZeroTarget=dotnet`), the garbage collector frees the objects as usual, and the scope has
no effect on them. `arena.CopyOut` then returns the value itself. `GC.GetTotalAllocatedBytes()` is .NET's own
count there, so it grows with every object.

## See also

- [Memory without a GC](../../concepts/memory.html): the heap, scopes and arenas, and when to use which.
- [Find memory leaks](find-memory-leaks.html): which lines of a program keep taking memory.
- [Keep a string](keep-a-string.html): more ways to keep a piece of text.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `samples/Arena.cs`, `samples/Memory.fs`, `samples/NetCollections.cs` and
`samples/Guards.cs`. `./run.sh Guards pages-object-after-scope` runs the failing case. The messages are in
`tests/expected/Guards.fail`.
