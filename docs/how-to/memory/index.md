---
title: Memory and collections
index: 2
---

# Memory and collections

Your program works for one customer. After a lunch rush, the till is
using more and more memory. One ticket even arrived in the kitchen
with all its dishes missing. Those are two different bugs.

**Start with [one temporary scope per order](temporary-scopes.html)** if
you only need a count after each iteration. The SDK checks the lifetime
of the list while you keep using ordinary C# or F#.

[Keep a receipt](temporary-scopes.html#keep-a-receipt) when you need a string
afterward. If an order has to survive a wait, [use a temporary async handler](temporary-async.html).

## Follow an order from the till to the kitchen

1. [Choose a collection](choose-a-collection.html). Keep dishes in a list,
   waiting tickets in a queue and sales totals in a dictionary. Each one
   answers a different question.
2. [Check ownership and borrowing](check-ownership.html). See why clearing
   the till can empty the cook's ticket, then fix it without copying every
   order. Keep the count for the evening report.
3. [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html).
   Supply the arena yourself when you need control over its capacity,
   reset point or the objects you copy out.

## Decide what to keep

| I need to… | Try this |
|---|---|
| Sort scores without rearranging players | [Borrow scratch space for the sorted copy](use-scratch-memory.html) |
| Remember a quiz answer after reading the next one | [Keep a string](keep-a-string.html) |
| Remove one job while others are running | [Reuse a slot without confusing old and new jobs](remove-items-one-by-one.html) |
| Reroute traffic when a town closes | [Find a route on a changing map](road-map.html) |
| Compute a total without building intermediate lists | [Query data without allocating](query-data.html) |
| Move the original point when a method only changes its copy | [Pass structs by reference](pass-structs-by-ref.html) |
| Give a C library a block of memory it can keep for a while | [Free memory yourself](free-memory-yourself.html) |

## Find out what went wrong

- **The answer changes after the next request.** [Catch arena mistakes](catch-arena-mistakes.html)
  can stop the program at a read from freed memory.
- **The answer is right, but memory keeps growing.** [Find memory leaks](find-memory-leaks.html)
  distinguishes forgotten arenas from ordinary heap allocations.
- **A fix must hold on every frame.** [Test memory usage](test-memory-usage.html)
  compares a frame's memory before and after cleanup. If even temporary
  allocations would be a problem, [check the method during the build](check-a-method-never-allocates.html).
