---
title: Concepts
index: 0
---

# Concepts

Picture a word counter. It reads a file, prints a report and exits.
Tomorrow you want to know how many characters you'd send if you
personalized that report for a million readers. What changes?

## Start with three facts

1. **You can ship a native program.** In [zero mode](zero-mode.html) the
   compiler builds the code you use into a program for the target machine.
   The person running the counter doesn't need to install .NET.
2. **You choose when to reclaim memory.** Keep the report. Give each
   [personalized copy](../from-dotnet/first-port.html#step-2-free-each-round)
   its own [temporary scope](../how-to/memory/temporary-scopes.html).
   Once you know its length, you can add that number to a running total
   and reclaim the copy.
3. **You choose which failures the program can survive.** If opening one
   input file fails, you may still want to process the next file. An
   ordinary `catch` block won't run in zero mode.
   [Catch.Run](../how-to/errors/recover-from-errors.html) gives you the
   error so you can report the failed file and continue.

To see the same choices in a working program, [build a quiz](../tutorial/index.html)
that remembers the mistakes and discards everything else. For a specific
problem, see the [task guides](../how-to/index.html).

## The vocabulary

These are the words that come up first. The [glossary](glossary.html) has all of them, each
with a link to the page that explains it.

- **zerocore** is the core library: `object`, `string`, `Span<T>`, allocation, casts and static
  fields. It is what the compiler requires.
- **lib** supplies temporary scopes, collections, string support, input and output.
- A **[temporary scope](glossary.html#temporary-scope)** gives ordinary objects a common
  end point. Open one per calculation and return only what the caller needs.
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
- [Memory without a GC](memory.html) shows how temporary scopes work and when you need
  to control the storage yourself.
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
