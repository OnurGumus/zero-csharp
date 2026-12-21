---
title: Set the size of scratch memory
index: 103
---

# Set the size of scratch memory

[Scratch memory](use-scratch-memory.html) is the memory that `Arena.Scratch` lends to a function while it
runs. On a desktop you don't have to think about how much there is, because a function that needs more gets
more. This page is for the cases where you do want to decide:

- a function that runs very often needs a lot of memory, and you don't want it to ask the system each time,
- many threads or fibers each keep scratch memory, and together that is too much,
- the program must never use more than a fixed amount, for example on a small machine.

## What happens without any setting

Each thread gets its own scratch memory when it first calls `Arena.Scratch`. So does each
[fiber](../../concepts/glossary.html#fiber), the light kind of thread on which `Task.Run` and `await` run
here. The first block of that memory stays reserved until the thread or fiber ends:

| Where | Size of the first block |
|---|---|
| a microcontroller or a C64 | 2 KB |
| everywhere else | 16 KB |

When a function needs more than the first block, Zero takes the rest from the system with `malloc`, and
gives it back when the function returns. The next call that needs so much does the same again.

## Change the size, or set a limit

Two settings change this:

| Setting | What it does | Default |
|---|---|---|
| `Arena.ScratchSize` | The size of the first block, in bytes. | 0, which means the sizes above |
| `Arena.ScratchMaxCapacity` | The most bytes that the scratch memory of one thread or fiber may have, with the first block included. | 0, which means no limit |

Make `ScratchSize` larger so that your largest function fits into the first block. Then nothing is taken from
the system after the first call. Make it smaller when you have many fibers that each need only a little.

If both settings have the same value, there is one block that never grows. In this example it has 1024
bytes, and the function asks for 600 bytes twice:

<!-- sample: samples/Guards.cs scratch-limit -->
```csharp
// First thing in Main, before anything calls Arena.Scratch:
Arena.ScratchSize = 1024;         // a scratch arena's first block,
Arena.ScratchMaxCapacity = 1024;  // and the most it may grow to

Arena.Scratch(static (scoped ScratchScope scratch) =>
{
    scratch.AllocSpan<byte>(600);  // fits
    scratch.AllocSpan<byte>(600);  // past the limit
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
// First thing in the program, before anything calls Arena.Scratch:
Arena.ScratchSize <- 1024un         // a scratch arena's first block,
Arena.ScratchMaxCapacity <- 1024un  // and the most it may grow to

let twice =
    ScratchAction(fun scratch ->
        let first = scratch.AllocSpan<byte>(600)   // fits
        let second = scratch.AllocSpan<byte>(600)  // past the limit
        ())
Arena.Scratch(twice)
```

The second request goes over the limit and throws an `OutOfMemoryException`. If you called the function
through [`Catch.Run`](../errors/recover-from-errors.html#out-of-memory), you get the exception back from it.
Otherwise the program ends with this message:

```text
Arena "scratch":
Arena: out of memory (it reached its maxCapacity)
```

Change the settings as the first thing in `Main`. They count only for scratch memory that is created later,
and a thread creates its own on its first call.

## Use memory from the stack for one call

`Arena.ScratchOnStack` works like `Arena.Scratch`, but you say how many bytes the function may use, and they
come from the stack. The **stack** is the memory in which a thread keeps the local variables of the methods
that are running. Taking memory from it costs almost nothing, and it is free again when the method returns.

<!-- sample: samples/Scratch.cs on-stack -->
```csharp
// The same in memory on ScratchOnStack's own stack frame: safe,
// since nothing but the scope sees it.
int sumOfSquares = Arena.ScratchOnStack(1024,
    static (scoped ScratchScope scratch) =>
    {
        ScratchList<int> items = scratch.List<int>(8);
        for (int i = 1; i <= 10; i++)
            items.Add(i * i);
        int sum = 0;
        foreach (int item in items)
            sum += item;
        return sum;
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs on-stack -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The same in memory on ScratchOnStack's own stack frame: safe, since
// nothing but the scope sees it.
let squaresSum =
    ScratchFunc<int>(fun scratch ->
        let items = scratch.List<int>(8)
        for i in 1 .. 10 do
            items.Add(i * i)
        let mutable sum = 0
        for item in items do
            sum <- sum + item
        sum)

let sumOfSquares = Arena.ScratchOnStack(1024, squaresSum)
```

`sumOfSquares` is 385, the sum of the squares of 1 to 10.

The stack is small, so ask for much less than it has. On a fiber it has this size, unless you chose another
when you started the fiber:

| Where | Stack of a fiber |
|---|---|
| a C64 | 2 KB |
| a microcontroller | 4 KB |
| DOS | 32 KB |
| everywhere else | 256 KB |

<a id="a-buffer-of-yours"></a>

## Use a buffer of your own for one call

You can also pass the memory in yourself, as a `Span<byte>`, before the function:

<!-- sample: samples/Scratch.cs buffer -->
```csharp
// Memory of yours instead of the thread's scratch arena, for one
// call and the Scratch calls nested in it: no malloc, and a fixed
// size (needing more than the buffer holds stops the program).
Span<byte> memory = stackalloc byte[2048];
int total;
// SAFETY: nothing else uses memory until the call returns.
unsafe
{
    total = Arena.Scratch(memory,
        static (scoped ScratchScope scratch) =>
        {
            Span<int> numbers = scratch.AllocSpan<int>(100);
            for (int i = 0; i < numbers.Length; i++)
                numbers[i] = i;
            int sum = 0;
            foreach (int n in numbers)
                sum += n;
            return sum;
        });
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Memory of yours instead of the thread's scratch arena, for one call and
// the Scratch calls nested in it: no malloc, and a fixed size (needing more
// than the buffer holds stops the program).
let sumOfHundred =
    ScratchFunc<int>(fun scratch ->
        let numbers = scratch.AllocSpan<int>(100)
        for i in 0 .. numbers.Length - 1 do
            numbers[i] <- i
        let mutable sum = 0
        for n in numbers do
            sum <- sum + n
        sum)

[<Safety "nothing else uses memory until the call returns">]
let sumInBuffer (memory: byte[]) =
    Arena.Scratch(Span<byte>(memory), sumOfHundred)

let total = sumInBuffer (Array.zeroCreate 2048)
```

`total` is 4950, the sum of 0 to 99.

This call is marked [unsafe](../../concepts/glossary.html#unsafe-and-safety-comments), because the compiler
can't check one thing: until the call returns, nothing else may read or write the buffer. Your function
mustn't either, so don't pass it the buffer as its input. The compiler still checks that nothing from
`scratch` leaves the function.

If you don't need the buffer to be in a certain place, prefer `ScratchOnStack`. It does the same without
`unsafe`, because nobody else can reach its buffer.

## When the buffer is too small

With `ScratchOnStack` and with your own buffer, the size is fixed. This includes every `Arena.Scratch` call
that your function makes, because those calls use the same buffer. A function that needs more throws an
`OutOfMemoryException`. If no `Catch.Run` is waiting for it, the program ends with:

```text
Arena "scratch buffer":
Arena: out of memory (its buffer is full)
```

Zero keeps a few bytes of the memory for itself, so make the buffer a little larger than what you add up.

One detail matters if you use such a call inside another `Arena.Scratch`. The `scratch` parameter of the
outer function still works in the inner one, because its memory is somewhere else and the inner call doesn't
free it. In [ordinary nested calls](use-scratch-memory.html#nested-calls) that would stop the program.

## See also

- [Test memory usage](test-memory-usage.html): check in a test that a part of the program stays within its
  limit.
- [Build for microcontrollers](../platforms/build-for-microcontrollers.html) and
  [Build for the Commodore 64](../retro/build-for-c64.html): how much memory there is in total.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The settings are in `lib/Scratch.cs`. The examples come from `samples/Scratch.cs`, `samples/Memory.fs` and
`samples/Guards.cs`. `tests/expected/Guards.fail` has the messages.
