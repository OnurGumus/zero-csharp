---
title: The memory safety rules
index: 4
---

# The memory safety rules

When you empty an [arena](glossary.html#arena) (a piece of memory that you fill and free
yourself), its memory can be used again. But a variable may still point at the old data. If you
read through that variable, you may see the old value, or something completely different that was
stored there later. The program can look right in your tests and go wrong for a user.

The compiler can't always find this mistake. What it can do is make sure that you never write such
a line without noticing. C# 15 has
[new rules for this](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/unsafe-code#the-updated-memory-safety-model-preview),
still in preview: the lines where memory can go wrong must be inside `unsafe { }`. The SDK turns
the rules on for every C# project, so you don't have to set anything.

This page shows which lines need `unsafe`, how to write the comment that goes with them, and how
to fix the errors you may get. If you would rather not write `unsafe` at all, start with a
[temporary scope](memory.html#a-temporary-scope) or
[scratch memory](memory.html#scratch-memory). There the compiler and the SDK check your code
themselves.

F# has no `unsafe` block. It marks functions instead, which is explained under
[SAFETY comments](#safety-comments). The rest of the page is about C#.

## Which lines need unsafe

A **pointer** is the address of something in memory. Its type is written with a star: an `int*`
points at an `int`. This code takes room for ten numbers from an arena, fills it, and then
empties the arena:

```csharp no-sample
Arena arena = Arena.Create(4096);
int* squares = arena.AllocArray<int>(10);   // safe: nothing is read yet
unsafe
{
    // SAFETY: squares has room for 10 numbers, and the arena still has them.
    for (int i = 0; i < 10; i++)
        squares[i] = i * i;
}
unsafe { arena.Reset(); } // SAFETY: squares isn't used after this.
```

Two kinds of lines need `unsafe`:

1. **Lines that read or write through a pointer**, such as `squares[i] = ...`. The compiler
   doesn't know whether the pointer still points at something, or how much room there is.
2. **Calls that can free memory while something still points at it**, such as `arena.Reset()`.

Everything else is ordinary code. In particular, getting a pointer is safe, because an address
does no harm until somebody uses it:

```text
 needs no unsafe                     needs unsafe { }
 ---------------                     ----------------
 int* p = arena.Alloc<int>();        *p = 7;            (writes through it)
 &x, stackalloc, fixed               arena.Reset();     (frees memory)
```

So when a program reads wrong data, you can search for `unsafe`, and you find every line that can
be the cause.

## The three rules

### Pointers are safe to have and unsafe to use

You can declare pointer types, take an address with `&x`, and use `stackalloc` and `fixed` in
ordinary code. To use what a pointer points at (`*p`, `p->X`, `p[i]`), or to call a function
through a pointer, you need an `unsafe { }` block. Put the block around those lines only.

### A method marked unsafe asks its caller for care

When a method is declared `unsafe`, you can call it only from an `unsafe` block. The word is a
message to the caller: "read my documentation, there is something you must make sure of". For
`arena.Reset()` it is that nothing uses the arena's old data afterwards.

The mark on the method doesn't cover the code inside it. If that code uses a pointer, it needs
its own `unsafe { }` block.

### An extern method says safe or unsafe

`extern` declares a function that is written in another language, usually C. The compiler can't
look inside it, so you must say whether a call can damage memory. The library declares C's own
functions for memory like this:

```csharp no-sample
static safe extern void* malloc(nuint size);
static unsafe extern void free(void* ptr);
```

`malloc` only returns a new piece of memory, so it is `safe`. `free` gives a piece back while
pointers to it may still exist, so it is `unsafe`.

## What is unsafe in the library

The library follows the same idea. Taking memory from an arena is safe, and freeing it isn't:

| `unsafe` member | What you must make sure of |
|---|---|
| `Reset()`, `Destroy()`, `Restore()`, `OpenScope()` | They free memory. Nothing may use the freed data afterwards. |
| `OpenObjectScope()`, `AllocateObjectsHere()` | They put ordinary objects in an arena. Those objects are freed at the end of the scope, or by a later `Reset`, even if you still have a reference to one. |
| `Arena.AllocSpan`, `File.TryReadAllBytes` into an arena | They return a [span](glossary.html#span), a view of memory. You can use a span without `unsafe`, so you make the promise here: don't use it after the arena is emptied. |
| `ArenaList.AsSpan`, `TryGetSpan` on a query over a list | They return a view of the list's own memory. When the list grows, it may move, and the view then shows the old place. |
| `Arena.FromBuffer` | The arena uses memory that you give it. That memory must exist as long as the arena is used, and nothing else may use it. |
| the `Arena.Scratch` calls that take a buffer | They use your buffer while they run, so nothing else may touch it then. |

Each of these has a `<safety>` section in its documentation that says the same in detail. The
[Arena reference](../reference/arena.html) shows them.

## SAFETY comments

`unsafe` says that something could go wrong here. It doesn't say why it won't. So these pages,
and the library itself, write the reason down in a comment that starts with `// SAFETY:`.

In F#, you put the reason in an attribute on the function, `[<Safety "...">]`. If it is missing,
the build gives warning ZERO007. This example makes a temporary string in an arena and then frees
only that string. `Save()` remembers how full the arena is, and `Restore(mark)` goes back to that
point:

<!-- sample: samples/Strings.cs restore -->
```csharp
// Temporary strings: free them with Restore and keep the rest.
nuint usedBefore = s_arena.Used;
Arena.Mark mark = s_arena.Save();
bool temporaryOk;
{   // temporary can't be named after this block, so not after the Restore
    var temporary = Str.Format(s_arena, $"{name} has {name.Length} letters");
    temporaryOk = temporary?.EndsWith("3 letters") == true;
}
unsafe { s_arena.Restore(mark); } // SAFETY: nothing from the block was kept.
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs restore -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Temporary strings: free them with Restore and keep the rest.
[<Safety "nothing made after the mark is kept: only a bool leaves">]
let endsRight (arena: Arena) =
    let mark = arena.Save()
    let temporary = arena.Sprintf "%s has %d letters" name name.Length
    let ok = temporary.EndsWith("3 letters")
    arena.Restore(mark)
    ok
```

A good comment answers one question: **who could still use this memory, and why does nobody do
so?** Here the answer is that only a `bool` leaves the block.

<div class="lang-text" data-lang="csharp">

The braces around `temporary` help too. The variable doesn't exist after them, so using it after
`Restore` is a compile error. What the compiler can't see is a copy stored somewhere else, for
example in a field. The comment says that there is none.

</div>

Whoever reviews the code can then check the comment against the few lines above it, and doesn't
have to think through the whole program.

If one reason covers several `unsafe` blocks, one comment is enough. In F#, a function that can't
give a reason itself can pass the question on to its callers with `[<RequiresUnsafe>]`
([Say why an unsafe call is safe](../how-to/fsharp/fsharp-safety.html#say-why-an-unsafe-call-is-safe)).

## Errors from classic unsafe code

If you bring `unsafe` code from an ordinary .NET project, you may see these errors:

| Error | What it is about | What to do |
|---|---|---|
| CS9360: This operation may only be used in an unsafe context | A line uses a pointer (`*p`, `p->x`, `p[i]`, a call through a function pointer, or an element of a `fixed` buffer) outside an `unsafe { }` block. You get it even if the whole method is marked `unsafe`. | Put `unsafe { }` around that line, with a `// SAFETY:` comment. |
| CS9362: '...' must be used in an unsafe context because it is marked as 'unsafe' | A call to a method that is marked `unsafe`, such as `Restore` | Put the call inside `unsafe { }`. You may also mark your own method `unsafe`, so that its callers have to take care, but the block is still needed. |
| CS9389: 'extern' member must be marked 'unsafe' or 'safe' | A `[DllImport]` or another `extern` method that doesn't say which it is | Write `safe extern` if a call can't damage memory (`getpid`, `malloc`), and `unsafe extern` if it can (`free`, or a function that writes through a pointer you give it). |
| CS9377: The 'unsafe' modifier does not have any effect here under the current memory safety rules | `unsafe` on a class, struct, interface or delegate | Remove it, and put `unsafe { }` around the lines that use pointers. |

## What the rules don't check

The rules only show where a mistake is possible. They don't find it. If a `SAFETY` comment is
wrong, the program still compiles. These tools find some of the wrong ones:

| Tool | What it finds | When |
|---|---|---|
| The arena itself | A `Restore` with a mark from another arena or from before a `Reset()`, and most marks restored in the wrong order. With `OpenScope()` the order is always right. | In every run |
| `Arena.DebugChecks` | A collection that is used after its memory was freed. It also fills freed memory with the byte `0xDD`, so that old data doesn't look valid. | In runs where it is on, such as Debug builds on a desktop |
| `Arena.PageProtection`, set to `PageProtection.UseAfterFree` | Any use of freed memory, through a pointer, a span or an object. The setting `ArenaDiagnostics.Overruns` also finds writing past the end. | In test runs on Linux, macOS, Windows, Android and iOS. It is slow. |
| The SDK build | A static field that keeps an object from a scope (ZERO025), an interrupt handler or a method marked `[NoAlloc]` that allocates or waits (ZERO027), an arena or a list that two threads change at once (ZERO028) | In every build, except one for .NET ([Let the build check your code](../how-to/errors/check-at-build-time.html)) |
| [`NoEscape`](../how-to/errors/prove-nothing-outlives-a-scope.html#check-row-lifetimes-with-noescape) with [DotNetProve](glossary.html#dotnetprove) | A reference that leaves an object scope | When you run DotNetProve. It doesn't run your program. |

The checks that work while the program runs find a mistake only if the run gets to it. So the
comment, and a second person who reads it, are still the most important check.
[Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows how to use the first
three.

To show that something is true for every possible input, for example that an index is always in
range, see [State and prove contracts](../how-to/errors/prove-with-contracts.html).

<a id="turning-the-rules-on"></a>

## Which settings turn the rules on

You need this only if you want to use the rules in another project. The SDK sets `LangVersion` to
`preview` and adds the compiler feature `updated-memory-safety-rules`. It does so for every
target, including `ZeroTarget=dotnet`, and your editor shows the same errors as the build.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The rules are a compiler feature. The bflat fork adds a `--compiler-feature` option, the same as
`csc -features:`, and `build.sh` passes it, with the preview language version, to every build of
`lib/` and the samples:

```bash
CSHARP_FLAGS=(--langversion preview --compiler-feature updated-memory-safety-rules)
```

zerocore is built with `--langversion preview` only. The editor projects turn the rules on for
every project (`Directory.Build.props`), so VS Code flags the same memory-safety errors in `lib/`
and the samples that bflat does.

The `malloc` and `free` declarations shown above are in `lib/Arena.cs`. `lib/` writes `SAFETY` comments
inside its own implementation too ("a live header", "CheckIndex validated header and index").
