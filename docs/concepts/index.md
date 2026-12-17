---
title: Concepts
index: 0
---

# Concepts

These pages explain how zero-mode C# works and why it works that way: what is left when the .NET
runtime is gone, what replaces the garbage collector, and what each build target does with the same
source. They build a mental model rather than walk through code. For code you can run, start with the
[tutorial](../tutorial/index.html); for a specific task, see the [task guides](../how-to/index.html).

## Start with three facts

Most of what follows comes from three facts about zero mode:

1. **There is no runtime.** The program is C# compiled ahead of time to native code. What runtime code
   it has comes from the core library, `zerocore/`, which is ordinary C# in this repository.
2. **Nothing is ever freed for you.** `new` works, but there is no garbage collector to give the
   memory back, so a program that keeps allocating grows. When that matters, short-lived data goes in
   arenas, which free everything at once.
3. **`catch` blocks don't run.** When something goes wrong, including a `throw`, the program prints
   a message and ends, unless the code runs inside
   [`Catch.Run`](../how-to/errors/recover-from-errors.html), which gets the exception back as a
   value.

## The vocabulary

These are the words that come up first. The [glossary](glossary.html) has all of them, each
with a link to the page that explains it.

- **zerocore** is the core library: `object`, `string`, `Span<T>`, allocation, casts and static
  fields. It is what the compiler requires.
- **lib** is the library programs use: arenas, collections, string support, input and output.
- An **arena** hands out memory by moving a pointer forward and frees everything at once. Each arena
  stands for one lifetime.
- A **handle** is a struct holding one pointer, such as `Arena`, `ArenaList<T>` or `StrBuilder`. Copying it
  shares what it points at.
- A **mark** remembers an arena's position, and a **scope** frees back to it when a `using` block ends.
- A **span** is a view of characters or elements that someone else owns. Reading through one allocates
  nothing.
- A **target** is where the program runs: Linux, macOS or Windows, Android, the iOS simulator,
  WebAssembly, UEFI with no operating system, DOS, the Commodore 64 or the Commander X16, a
  microcontroller (Arm or RISC-V), a GPU, or .NET's own runtime.

## The pages

- [Zero mode](zero-mode.html): what a program gives up without the .NET runtime, shown in code,
  what it keeps, and how it is built.
- [Memory without a GC](memory.html): why `new` never frees, how arenas give memory a lifetime, and the
  tools that catch arena mistakes.
- [Strings without a GC](strings.html): what the core library's `string` can do, how spans and `Console`
  avoid allocating, and where strings that must be kept come from.
- [The memory safety rules](safety-rules.html): C# 15's updated memory safety rules, and how `lib/`
  uses `unsafe` to mark the operations that can leave pointers dangling.
- [Targets](targets.html): every target in one table, with what it needs and how it is tested, and
  how one source becomes a program for each.
- [Limits](limits.html): what doesn't port from .NET, what to use instead, and the known issues.
- [What works as in .NET](what-works.html): records, unions, casts, comparers, binary formats and the
  other parts that work as in .NET, with what they cost here.
- [How a project builds](how-a-project-builds.html): what `dotnet build` runs, Debug and Release,
  editors, and what changed between SDK versions.
- [SDK properties](sdk-properties.html): every property a project can set, with its defaults.

- [Glossary](glossary.html): every word these pages use that .NET doesn't, in a sentence or two.

Read them in order, or, if you read only one, read [Memory without a GC](memory.html).
