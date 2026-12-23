---
title: Concepts
index: 0
---

# Concepts

These pages explain how zero mode works and how it differs from .NET. The
[how-to guides](../how-to/index.html) solve one task each. These pages give you the background,
so that you know why the guides do what they do.

## The three things to know first

If you know .NET, most of your knowledge is still right. Three things are different:

1. **Your program runs without .NET.** While you build, the compiler turns your code into a
   program for the processor of the machine. The user doesn't have to install anything. This is
   called [zero mode](zero-mode.html).
2. **Nobody frees memory for you.** There is no garbage collector. An object stays in memory until
   the program ends, unless you create it in a place that you free yourself. For a short program
   that doesn't matter. For a long one, [Memory without a GC](memory.html) helps you choose the
   right place.
3. **`catch` blocks don't run.** An exception ends the program with a message. When you want to go
   on after a failure, run the code inside
   [`Catch.Run`](../how-to/errors/recover-from-errors.html), which returns the exception to you.

**If you read only one page, read [Memory without a GC](memory.html).** If you prefer to learn by
writing a program, the [quiz tutorial](../tutorial/index.html) uses all three in a small game.

## Start here

- [Zero mode](zero-mode.html) explains what a program loses without .NET, what still works, and how
  such a program is built.
- [Memory without a GC](memory.html) shows the five places your data can live, and how to choose
  one.
- [Strings without a GC](strings.html) shows which string operations use new memory, and how to
  avoid keeping strings you don't need.
- [The memory safety rules](safety-rules.html) explains which lines need `unsafe`, and what to
  write in the comment next to them.

## Find out what works

- [Targets](targets.html) lists every machine you can build for, and what works on each.
- [Limits](limits.html) lists what doesn't work as in .NET, and what to do instead.
- [What works as in .NET](what-works.html) goes through records, unions, casts and other parts
  that work as you know them.
- [Bits and binary formats](bits-and-bytes.html) covers .NET's types for single bits and for the
  bytes of a file or a message.
- [Vectors, matrices and tensor math](vectors-and-tensors.html) covers `System.Numerics` and
  `TensorPrimitives`.

## Know the build

- [How a project builds](how-a-project-builds.html) explains what `dotnet build` does, the
  difference between Debug and Release, and which editors work.
- [SDK properties](sdk-properties.html) lists every property you can set in a project file.
- [How each target is built](how-each-target-is-built.html) explains the compilers behind each target. You don't need it to use
  one.

## More about arenas

An arena is a piece of memory that you fill and then empty with one call.

- [Work with an arena](../how-to/memory/work-with-an-arena.html) shows how to fill one, how to free
  all of it or only a part, and the mistake to avoid.
- [Limit how much memory an arena uses](../how-to/memory/limit-an-arena.html) shows how to set a limit,
  and what to do when memory runs out.

## More about text

- [Read text without making strings](read-text-with-spans.html) shows how to cut up a line and read
  numbers from it with spans.
- [Change case and compare text](compare-text.html) covers upper and lower case, and comparing
  without looking at case.
- [Characters and encodings](characters-and-encodings.html) covers letters, digits, emoji and
  turning text into bytes.

## Look up a word

- [Glossary](glossary.html) explains the words these pages use that .NET doesn't.
