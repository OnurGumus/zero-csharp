---
title: Find where a program stopped
index: 8
---

# Find where a program stopped

A program that stops on a mistake prints why: an exception nothing caught, an index out of range, or
memory used after it was freed. Usually you also want to know where. A Debug build prints that as a
line of numbers, and this page shows how to turn the numbers into the names of your methods. You don't
need a debugger for it.

<a id="when-a-program-stops"></a>

## With dotnet run, the names come by themselves

This program takes two items from a queue that has only one:

```csharp no-sample
using System;

static class Program
{
    static int[] waiting = { 7 };
    static int count = 1;

    static void Main()
    {
        int first = Take();
        Console.WriteLine($"took {first}");
        int second = Take();
        Console.WriteLine($"took {second}");
    }

    static int Take()
    {
        if (count == 0)
            throw new InvalidOperationException("the queue is empty");
        count--;
        return waiting[count];
    }
}
```

`dotnet run` prints this (here on a Mac):

```text
took 7
Unhandled exception: the queue is empty
at +0x54f8 +0x2e34 +0x37a4 +0x5ef0 +0x7aa4 +0x79c4 +0x80e8
   at zero_native_osx_arm64_Program__Take +0x84
   at zero_native_osx_arm64_Program__Main +0x74
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

Read the list from the top. The program stopped in `Take`, which was called by `Main`. The last line is
code that starts every program.

The names are the ones the compiler uses. They begin with the name of the library, and `Program__Take`
is the method `Take` of the class `Program`. The number after a name is a position inside the compiled
method. It isn't a line number.

The line that begins with `at +0x` comes from the program itself. It contains one number for each method
that was running, the innermost first. Each number is a position in the program file. `dotnet run` looks
the numbers up and prints the names. It leaves out the first few, which belong to the code that prints
the message.

Why doesn't the program print the names itself? It would have to contain them all, and that would make
it about twice as large.

<a id="give-names-to-a-trace-you-saved"></a>

## Give names to a trace you saved

If you start the program without `dotnet run`, or someone else runs it on another computer, you get only
the numbers:

```text
Unhandled exception: the queue is empty
at +0x54f8 +0x2e34 +0x37a4 +0x5ef0 +0x7aa4 +0x79c4 +0x80e8
```

Save these lines in a file, for example `crash.txt`, in your project's folder. Then run:

```sh
dotnet build -t:ZeroNameTrace -p:ZeroTrace=crash.txt
```

It prints the text again with the names in place of the numbers:

```text
Unhandled exception: the queue is empty
   at zero_native_osx_arm64_Program__Take +0x84
   at zero_native_osx_arm64_Program__Main +0x74
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

The names come from the *map*, a file that the build writes next to the program:
`bin/Debug/zero03/<project>.map`. It must be the map of exactly the build that printed the numbers: the
same code, the same configuration and the same target. After any change to the code the positions are
different, and the names would be wrong. So when you give a program to someone, keep its map. If the
program was built for another target, add the target, for example `-p:ZeroTarget=linux-x64`.

## Get a trace from a Release build

A Release build prints only the message. To get the numbers and the map as well, set .NET's property
`StackTraceSupport` in the project file:

```xml
<StackTraceSupport>true</StackTraceSupport>
```

This adds about 1.4 KB to a Linux program and 600 bytes to a macOS one. With `false`, a Debug build
prints no numbers either.

## Log where a caught exception came from

When a program [catches an exception](recover-from-errors.html) and goes on, nothing is printed. You can
log the place yourself. `Exception.StackTrace` holds the same line of numbers:

```csharp no-sample
try
{
    Load("orders.txt");
}
catch (IOException e)
{
    Console.WriteLine(e.Message);
    Console.WriteLine(e.StackTrace);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the lines of the C# example"
try
    load "orders.txt"
with :? IOException as e ->
    printfn "%s" e.Message
    printfn "%s" e.StackTrace
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

```text
orders.txt is empty
at +0x8c98 +0x57b4 +0x5080 +0x9554 +0xbc90 +0xbd5c +0x17c0 +0xc90 ...
```

(The line is cut here.) Give the saved log to `ZeroNameTrace`, as above. The first names in the result
belong to the throw itself, and then come your own methods.

Some differences from .NET:

- **`StackTrace` is null** before the exception is thrown, when `StackTraceSupport` is off, and on
  targets that don't print a trace.
- **Throwing the same exception again replaces the trace** with the new place, as `throw error;` does
  in .NET. C#'s `throw;` keeps the old one.
- **It holds at most 32 numbers.**
- **All `OutOfMemoryException`s are one object**, which keeps the trace of its first throw.

## When there are no names

- **Another program or library printed the line.** `dotnet run` knows only the map of the program it
  started. The numbers of a program that this one starts, or of a native library it loads, stay
  numbers.
- **On iOS and Android**, `dotnet run` prints only the numbers. Save them and use `ZeroNameTrace`.
- **The path of the output folder contains a space**, on Linux, Android and Windows. The build can't
  write a map then. Only the part of the path below the project's folder counts.
- **A method is missing from the list.** The compiler sometimes copies a small method into its caller.
  The list then shows only the caller.
- **The name is that of a similar method**, on Windows. If a generic method gives the same code for two
  types, the program contains it once, under one of the two names.

To start the program directly, without this naming, set `ZeroTraceNames` to `false`.

## What differs by target

| Target | What a Debug build prints when it stops |
|---|---|
| Linux, macOS, Windows, iOS, Android | the message and the line of numbers |
| WebAssembly, DOS, UEFI, the microcontrollers | only the message |
| the Commodore 64 | the message and its own form of the line, such as `at $0DE4 $1DD9` |

A null reference is a special case. Until the program has entered a `try` or called `Catch.Run` once, it ends the program
with no message at all. [Call `Catch.Run` once, early](catch-null-references.html#call-catch.run-once-early)
shows the fix.

## What tracing costs

This matters only for a program that throws very often or counts every byte. Where tracing is on:

- Every exception is 264 bytes larger on a 64-bit system, because it has room for the numbers. They are
  stored with the exception, in the same arena or on the heap.
- Making an object that is at least as large as an exception takes a little longer, because the program
  tests whether it is one.
- Each throw goes through the methods that are running. On Linux this takes some microseconds.
- Each time you read `StackTrace`, a new string is made.

Recording the numbers takes no other memory, and it leaves the last error code of the system (`errno`)
as it was.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`run.sh` names the traces of the samples with the maps that `build.sh` keeps, and `c64/run.sh` names
those of the Commodore 64.
