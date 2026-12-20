---
title: From .NET
index: 0
---

# From .NET

How much of a C# or F# application can you keep? Start with one part that you can test.
The same C# and F# compilers can compile ordinary code against zero's libraries. The
available APIs and the behavior of the native program determine what needs to change.

1. [Check compatibility](check-compatibility.html) on an existing `.csproj` or `.fsproj`.
   Find missing APIs, dependencies to check and places where a successful compile can hide a problem.
2. [Your first port](first-port.html) follows a small word counter. Run it once, run it in
   a loop, then give it a missing file. Choose C# or F# in any example.
3. [Port a .NET program](port-a-dotnet-program.html) keeps a larger application running on
   .NET while you move one component at a time.
4. [What to use instead](what-to-use-instead.html) lists familiar APIs, replacements and
   behavior that changes.

## Three differences to try first

| What to try | What to look for |
|---|---|
| Run the same work many times | Without a garbage collector, temporary strings, collections and closures accumulate. Try a [checked temporary scope](../how-to/memory/temporary-scopes.html) per iteration. |
| Give the program a missing file | Ordinary `catch` and synchronous `try/with` handlers are skipped. Use `Catch.Run` or return errors as values. |
| Print or serialize a record | Select fields explicitly or use generated serializers. For run-time member selection, see [Zero.Reflection](../how-to/libraries/use-reflection.html). |

See [Memory without a GC](../concepts/memory.html), [Recover from errors](../how-to/errors/recover-from-errors.html)
and [Build for .NET](../how-to/platforms/build-for-dotnet.html) for the details.
