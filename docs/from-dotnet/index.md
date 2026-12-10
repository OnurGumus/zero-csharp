---
title: From .NET
index: 0
---

# From .NET

You already know the language. Zero mode compiles the C# you write for .NET (classes, generics,
records, lambdas, pattern matching, spans) into a native program with no runtime under it. Most of
the base class library you reach for is here under its .NET name, with .NET's results: `List<T>`,
`Dictionary`, `string.Format`, `File`, `DateTime`, `Utf8JsonWriter`, `Task` and `async`.

So the first thing to know is that **ordinary .NET code works**. Write it the way you would for
.NET, and it builds and runs. What changes is underneath, and four differences matter from the
first day:

1. **Nothing is freed for you.** There is no garbage collector: `new`, a string built with `+`, a
   lambda that captures, all allocate memory that nothing gives back. A program that runs once and
   ends doesn't care. A loop that runs for hours does, and that is where arenas come in: a block of
   memory you free all at once. You add them where the program grows, not everywhere, and the
   allocation report (`ZeroAllocationReport`) tells you where that is.
2. **A `catch` block doesn't run.** `throw` works, and so do .NET's exceptions, but the code that
   gets them back is `Catch.Run`, which returns the exception as a value. Without one, a `throw`
   prints its message and ends the program.
3. **There is no reflection.** Code that looks at types while running (`JsonSerializer` without a
   context, `Activator.CreateInstance`, `GetProperties`) is written by a source generator at build
   time instead, as NativeAOT already asks.
4. **There is no `System.Linq` yet.** A file with `using System.Linq;` doesn't compile, and this
   is the one most .NET code meets first. `lib/`'s queries take its place for most uses: start a
   query with `AsQuery()`, and `Where`, `Select`, `Sum` and query syntax follow, allocating
   nothing; `OrderBy`, `GroupBy` and `ToList` take an arena to build their results in
   ([Query data](../how-to/memory/query-data.html)). `OrderBy` sorts only items with no
   references in them, so to sort strings, or pairs that hold one, copy them into a `List<T>` and
   call `Sort`, as [Your first port](first-port.html) does.

```text
  .NET                              zero mode
  ----                              ---------
  new List<string>()        ->      the same; nothing frees it
  GC collects it later      ->      an arena frees it, when you add one
  try { } catch (E e) { }   ->      var e = Catch.Run(() => { });
  reflection, Emit          ->      source generators
  using System.Linq; .Where ->      items.AsQuery().Where(...)
  Task.Run, async/await     ->      the same names, on fibers in one thread
```

## Where to go

Read these in order:

1. [Your first port](first-port.html): a small .NET program built as it is, then given an object
   scope for its loop and `Catch.Run` for its errors, each step a working program.
2. [Port a .NET program](port-a-dotnet-program.html): move a bigger program in steps, with a
   working program at each one: NativeAOT first, then one library at a time.
3. [What to use instead](what-to-use-instead.html): the .NET types and habits you know, each with
   what to use here and the page that explains it, and what compiles as in .NET but behaves
   differently.

And when you need them:

- [Memory without a GC](../concepts/memory.html): why arenas, and how to give memory a lifetime.
- [Recover from errors](../how-to/errors/recover-from-errors.html): `Catch.Run` where you would
  write `try`/`catch`.
- [Build for .NET](../how-to/platforms/build-for-dotnet.html): the same project as an ordinary .NET
  program, for .NET's debugger and profilers.
