---
title: The memory safety rules
index: 4
---

# The memory safety rules

You read an order from an [arena](glossary.html#arena), reset the arena,
then print the order. The printout might be perfect on your machine.
The next customer might see someone else's order.

Resetting the arena makes its memory available for reuse. It doesn't
erase every variable that refers to that memory. Until another allocation
overwrites the bytes, the program can appear to work.
[Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows
how to make the error visible.

The compiler can't see when the last customer finished reading. It can
ask you to mark the decision to reset the arena with `unsafe`. When you
review that line, ask **which variables might still point into this
arena, and where were they last used?** The safety comment should answer
that question.

If all the work fits one synchronous scope, try a
[checked temporary scope](../how-to/memory/temporary-scopes.html) first.
The native SDK checks this form without `unsafe` or `[<Safety>]`.
The manual reset and pointer operations below still need review.

C# 15 has an [updated memory safety model](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/unsafe-code#the-updated-memory-safety-model-preview),
in preview. A C# project built with the SDK has it on, and so does the library. Under it,
`unsafe` marks the lines that use a pointer and the calls that can free memory something else
still uses. This page says what each rule protects against, how the library uses the rules, and
how to read and write the `// SAFETY:` comments that go with them.

```text
 needs no unsafe                     needs unsafe { }
 ---------------                     ----------------
 int* p = arena.Alloc<int>();        *p = 7;                    (uses a pointer)
 &x, stackalloc, fixed               arena.Reset();             (frees memory)
 malloc(n)  (a safe extern)          free(p)  (an unsafe extern)
```

## Turning the rules on

A C# project that uses the SDK needs nothing: the SDK sets `LangVersion` to `preview` and adds the
`updated-memory-safety-rules` compiler feature, for zero-mode targets and for `ZeroTarget=dotnet`.
So `dotnet build` and the editor report the errors under
[Errors from classic unsafe code](#errors-from-classic-unsafe-code).

F# has no `unsafe` block. It has its own mark, described under [SAFETY comments](#safety-comments).

## The three rules

### Pointers are safe to create, unsafe to use

Pointer types, `&`, `stackalloc` and `fixed` work in safe code. Dereferencing (`*p`, `p->x`,
`p[i]`) and calling function pointers need an `unsafe { }` block. So the `unsafe` block sits on
the line that uses a pointer, not on everything that touches one.

It protects against a pointer used without anyone looking at it. Taking an `Entity*` from an arena
is harmless; writing through it is where a stale pointer does damage:

<!-- sample: samples/Arena.cs alloc-and-use -->
```csharp
Entity* e = arena.Alloc<Entity>();
int* squares = arena.AllocArray<int>(10);
unsafe
{
    e->Id = 1;
    e->Position.X = 100;
    for (int i = 0; i < 10; i++)
        squares[i] = i * i;
    Console.WriteLine($"squares[5] = {squares[5]}");
}
```

```text
squares[5] = 25
```

### `unsafe` on a member is a contract

A member marked `unsafe` can only be called from an unsafe context, so every caller has to opt
in. Marking a member doesn't make its body unsafe: the body still needs inner `unsafe { }` blocks
where it dereferences.

It protects against a dangerous call made without thinking. `arena.Reset()` is marked `unsafe`,
so a plain `arena.Reset();` doesn't compile (error CS9362); `unsafe { arena.Reset(); }` does.

### Every `extern` says `safe` or `unsafe`

A P/Invoke declaration states whether calling it can break memory safety. The library's arena
declares the C allocator this way:

```csharp no-sample
static safe extern void* malloc(nuint size);
static unsafe extern void free(void* ptr);
```

It protects against a C function that frees or writes memory being called like any other.
`malloc` only returns a pointer, which is harmless until it is used. `free` can leave every
pointer into that memory dangling, so its callers must opt in.

## Allocating is safe, freeing is not

The library's `Arena` follows the same reasoning as `malloc` and `free`. Allocating from an arena
is safe: you get a pointer, and using that pointer needs `unsafe` anyway. The `unsafe` members
are the ones that can make other pointers, spans and collections dangling:

| `unsafe` member | Why |
|---|---|
| `Reset()`, `Destroy()`, `Restore()`, `OpenScope()` | They free memory. Calling one is what turns other pointers, spans and collections into dangling ones. |
| `OpenObjectScope()`, `AllocateObjectsHere()` | They send ordinary objects into an arena, where the end of the scope or a later `Reset` frees them under any reference still held. |
| `Arena.AllocSpan`, `File.TryReadAllBytes` into an arena, `ArenaList.AsSpan`, `TryGetSpan` on a query over a list | They hand out a span. A span, unlike a pointer, can be used without an `unsafe` block, so the promise has to be made when it is taken. `AsSpan` and `TryGetSpan` are views of the list's buffer, which moves when the list grows. |
| `Arena.FromBuffer` | It puts an arena in memory you own. That memory must stay valid, and be used for nothing else, for as long as the arena and anything allocated from it is in use. |
| the `Arena.Scratch` overloads that take a buffer | They keep their bookkeeping in your buffer, so nothing may touch it while they run. |

Nothing else can check those promises. An arena doesn't know who still holds a pointer into it,
and by default a stale pointer still reads memory that looks valid
(see [Memory without a GC](memory.html)).

So the `unsafe` keyword points at two kinds of line: those that dereference a pointer, and those
that free memory something else may still point at. A search for `unsafe` finds every place that
needs a second look.

## SAFETY comments

An `unsafe` block says that something here can go wrong. It doesn't say why it doesn't. The
convention in these pages and the library is to write that down: an `unsafe` block that relies on
a promise carries a `// SAFETY:` comment with the reason it is correct.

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

The comment states what the caller promises, here that nothing made inside the block outlives
the restore. The compiler checks part of that promise: `temporary` is declared in a plain block
that ends before `Restore`, so naming it afterwards is a compile error. What it can't check is a
copy kept elsewhere, such as `temporary` stored in a field from inside the block, and the comment
covers that. A reviewer checks the comment against the code below it instead of reasoning about
the whole function. Where one argument covers many blocks, a single comment says so once.

The same idea applies to members. Each `unsafe` member of the library documents its contract in
a `<safety>` section of its doc comment. `Arena.Restore` says that every pointer, span and
collection allocated since the mark becomes dangling, including the buffer of an older collection
that grew after the mark. The [Arena reference](../reference/arena.html) shows those sections.

In F#, a function that calls an `unsafe` member is marked with `[<Safety "...">]` and the reason
instead, as above, and the build warns (ZERO007) where the mark is missing.
[Say why an unsafe call is safe](../how-to/fsharp/write-fsharp.html#say-why-an-unsafe-call-is-safe)
shows the warning and `[<RequiresUnsafe>]`, which passes the duty on to the callers.

## Errors from classic unsafe code

`unsafe` code written for classic C# meets four errors under these rules:

| Error | Why | Instead |
|---|---|---|
| CS9389: 'extern' member must be marked 'unsafe' or 'safe' | A `[DllImport]` or other `extern` that doesn't say which it is | `safe extern` when calling it can't break memory safety (`getpid`, `malloc`), `unsafe extern` when it can (`free`, or a function that writes through a pointer it is given) |
| CS9377: The 'unsafe' modifier does not have any effect here under the current memory safety rules | `unsafe` on a type: a class, struct, interface or delegate | Remove it, and put `unsafe { }` around the lines that use pointers |
| CS9360: This operation may only be used in an unsafe context | `*p`, `p->x`, `p[i]`, a function pointer call or an element of a `fixed` buffer, outside an `unsafe { }` block, even in an `unsafe` method | Wrap that line in `unsafe { }`, with a `// SAFETY:` comment saying why it's fine |
| CS9362: '...' must be used in an unsafe context because it is marked as 'unsafe' | A call to a member marked `unsafe`, such as an arena's `AllocSpan` or `Restore` | Call it inside `unsafe { }`. Marking the caller `unsafe` as well passes the promise on to its callers, but its body still needs the block |

Taking an address (`&x`), `stackalloc`, `fixed` and pointer types are safe and need none of this.

## What the rules don't do

The rules mark where memory can go wrong; they don't check it. A `SAFETY` comment is a claim, and
a wrong claim compiles. Other tools catch some wrong claims:

| Tool | What it catches | When |
|---|---|---|
| The arena itself | `Restore` with a mark from another arena or from before a `Reset()`, and most marks restored out of order (`OpenScope()` rules out the ordering mistake altogether) | Every run |
| `Arena.DebugChecks` | Freed memory reads as `0xDD` bytes; collections used after their memory was freed stop the program | Runs with debug checks on |
| `PageProtection.UseAfterFree` | The next use of any stale pointer, span or object stops the program; `ArenaDiagnostics.Overruns` does the same for a write past the end of an allocation | Test runs on a system that protects pages (Linux, macOS, Windows, Android, iOS); they are slower |
| The SDK build | A static cache filled where an object scope could free it (ZERO025), a handler or `[NoAlloc]` method that allocates or waits (ZERO027), an arena or list two threads change at once (ZERO028) | Every build but one for .NET ([Let the build check your code](../how-to/errors/check-at-build-time.html)) |
| [`NoEscape`](../how-to/errors/prove-with-contracts.html#check-row-lifetimes-with-noescape) with [DotNetProve](glossary.html#dotnetprove) | A reference that escapes an object scope | When you run DotNetProve, without running the program |

[Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows the checks that run with
the program. They only catch the mistakes a run reaches, so the comment remains the main defense.

For a property that must hold for every input, such as an index that stays in range, the
prover asks Z3 for a counterexample:
[State and prove contracts](../how-to/errors/prove-with-contracts.html).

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

The `malloc` and `free` declarations above are in `lib/Arena.cs`. `lib/` writes `SAFETY` comments
inside its own implementation too ("a live header", "CheckIndex validated header and index").
