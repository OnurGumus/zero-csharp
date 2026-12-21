---
title: Write types for scratch memory
index: 104
---

# Write types for scratch memory

Inside `Arena.Scratch`, your function gets [scratch memory](use-scratch-memory.html), which is free again when
the function returns. `scratch` gives you spans, lists, dictionaries and text. This page shows how to use
your own types there: a struct of yours, and a small collection that you write yourself.

<div class="lang-text" data-lang="csharp">

Which kind of type do you need?

| Your type holds | Make it | Where it can go |
|---|---|---|
| only numbers, enums, and structs of those | an ordinary struct | into scratch memory, and also into arrays, lists and fields |
| a span, or a list or text from `scratch` | a `ref struct` | only into local variables and parameters |

Take the first kind when you can. A `ref struct` is a type that C# keeps out of arrays, lists, class fields
and lambdas. That limit is what lets the compiler check that scratch memory doesn't leave the function.

</div>

## A struct with plain values

This struct holds three numbers and nothing else:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Scratch.cs own-struct -->
```csharp
// Only unmanaged fields, so the scope can allocate one.
public struct Particle
{
    public float X;
    public float Y;
    public float Speed;
}
```

`scratch.Alloc<Particle>()` gives you one of them, and `scratch.AllocSpan<Particle>(100)` a hundred. All
fields start at zero. `Alloc` returns a `ref`, a name for the item in scratch memory. When you change a field
through it, you change that item and not a copy:

```csharp no-sample
ref Particle particle = ref scratch.Alloc<Particle>();
particle.Speed = 2;
```

You can also get the memory in a method of your own. Pass it `scratch`, and it may return the span:

<!-- sample: samples/Scratch.cs spawn -->
```csharp
// Scratch memory isn't on the stack: a helper can allocate it and hand it
// back, and it lives until the callback that called the helper returns.
static Span<Particle> Spawn(ScratchScope scratch, int count)
    => scratch.AllocSpan<Particle>(count);
```

This works because the memory lives until the function that you gave to `Arena.Scratch` returns, and not only
until `Spawn` does. With `stackalloc`, C#'s keyword for memory on the stack, it wouldn't: that memory is gone
when `Spawn` returns. Scratch memory can also be much larger.

</div>

<div class="lang-text" data-lang="fsharp">

`scratch.Alloc<Particle>()` gives you one of them, and `scratch.AllocSpan<Particle>(100)` a hundred. All
fields start at zero. Write `&` in front of the call, so that `particle` is a name for the item in scratch
memory and not a copy. The example also uses a list from `scratch` as a stack, on which the last item added is
the first one taken:

<!-- sample: samples/Memory.fs own-types -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Only unmanaged fields, so the scope can allocate one.
[<Struct>]
type Particle =
    val mutable X: float32
    val mutable Y: float32
    val mutable Speed: float32

let speeds =
    ScratchFunc<int>(fun scratch ->
        // An unmanaged struct comes from the scope, used through a byref.
        let particle = &scratch.Alloc<Particle>()
        particle.Speed <- 2.0f
        let stack = scratch.List<int>()
        for i in 1 .. 3 do
            stack.Add(i * int particle.Speed) |> ignore
        let top = stack[stack.Count - 1]
        stack.RemoveAt(stack.Count - 1) |> ignore
        top * 10 + stack.Count)

let popped = Arena.Scratch(speeds)
```

The list holds 2, 4 and 6. The function takes the 6 and leaves two items, so `popped` is `6 * 10 + 2 = 62`.

</div>

## A collection of your own

<div class="lang-text" data-lang="fsharp">

In F#, use one of the lists or dictionaries from `scratch` directly, as the example above does with its
stack. The C# version of this page shows how to put such a list into a type of its own.

</div>

<div class="lang-text" data-lang="csharp">

`scratch` has no stack, a collection that gives back the last item first. You can build one on top of a
`ScratchList`:

<!-- sample: samples/Scratch.cs own-collection -->
```csharp
// A collection of your own for scratch memory: a ref struct built on a
// ScratchList, so the compiler keeps it inside the callback too, and the
// list's own checks cover it in nested calls.
public ref struct ScratchStack<T> where T : unmanaged
{
    ScratchList<T> _items;

    public ScratchStack(ScratchScope scratch) => _items = scratch.List<T>();

    public int Count => _items.Count;

    public void Push(T item) => _items.Add(item);

    public T Pop()
    {
        int last = _items.Count - 1;
        T top = _items[last]; // an empty stack stops the program here
        _items.RemoveAt(last);
        return top;
    }
}
```

It has to be a `ref struct`, because it has a `ScratchList` as a field, and that is a `ref struct` itself. In
return, the compiler checks your type like the ready ones. You can't return it from the function or store it
outside. The rule for [a call inside a call](use-scratch-memory.html#nested-calls) is checked too, by the list
inside.

Here both types are used together:

<!-- sample: samples/Scratch.cs own-types -->
```csharp
int popped = Arena.Scratch(static (scoped ScratchScope scratch) =>
{
    // An unmanaged struct comes from the scope, used through a ref.
    ref Particle particle = ref scratch.Alloc<Particle>();
    particle.Speed = 2;

    // A ref struct of scratch pieces is an ordinary local.
    var stack = new ScratchStack<int>(scratch);
    for (int i = 1; i <= 3; i++)
        stack.Push(i * (int)particle.Speed);
    return stack.Pop() * 10 + stack.Count;
});
```

The stack holds 2, 4 and 6. `Pop` takes the 6 and leaves two items, so `popped` is `6 * 10 + 2 = 62`.

</div>

## What doesn't work

**Classes, and structs with a string, an array or another object in them.** `Alloc` and `AllocSpan` don't take
them. A reference can be copied to anywhere, so the compiler couldn't know that nobody uses the object after
the function returned. If you need objects that are freed after a piece of work, use a
[temporary scope](temporary-scopes.html) or an [object scope](run-dotnet-code-in-an-arena.html).

**An `ArenaList<T>` from an arena that you create in your own type.** It compiles, but nothing frees that arena
when the function returns. Use `scratch.List<T>()` as the field instead, as above.

## See also

- [Use scratch memory](use-scratch-memory.html): passing data in, and getting a result out.
- [Pass structs by reference](pass-structs-by-ref.html): more about `ref`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `samples/Scratch.cs` and `samples/Memory.fs`.
