---
title: Memory and collections
index: 2
---

# Memory and collections

- [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html): your `List<T>`, `Dictionary` and string code,
  unchanged, inside an object scope that frees what it made; `Arena.CopyOut` to keep a result, and
  caches filled on first use.
- [Choose a collection](choose-a-collection.html): .NET's `List<T>` and `Dictionary`, or the arena
  collections `ArenaList`, `Dict`, `RefList`, `StrDict` and `RefDict`, how they differ, keys for
  objects, and copying a collection into another arena.
- [Use scratch memory](use-scratch-memory.html): `Arena.Scratch` for memory needed only while a call
  runs, where .NET would use `ArrayPool` or a temporary `List<T>`: spans, lists, dictionaries and
  text the compiler keeps from escaping.
- [Keep a string](keep-a-string.html): copy a line, a scratch result or a string from an object
  scope into an arena that lives long enough, and collect such strings in a list or map.
- [Remove items one by one](remove-items-one-by-one.html): `Pool<T>` and `Handle<T>` for items that come and
  go, handles that can't reach the wrong item, and `ArenaLinkedList<T>`.
- [Find a route on a changing map](road-map.html) uses pools and handles to find a detour
  when a town disappears.
- [Query data without allocating](query-data.html): `Where`, `Select`, `Sum` and query syntax with
  `lib/Seq.cs` in place of LINQ, as fast as a loop or on every processor, tuples instead of
  anonymous types, and checking that a loop allocates nothing.
- [Pass structs by reference](pass-structs-by-ref.html): allocate a struct in an arena, pass it with
  `ref` and `in`, return a ref, and keep the ref from outliving a list's buffer or an arena scope.
- [Free memory yourself](free-memory-yourself.html): `NativeMemory.Alloc` and `Free` for a block with
  its own lifetime, a struct that frees it with `using`, what differs from .NET and what nothing
  checks.
- [Catch arena mistakes](catch-arena-mistakes.html) shows how to catch stale references
  and writes before or after a buffer.
- [Check ownership and borrowing](check-ownership.html) with `[Owned]`, `[Borrowed]`
  and DotNetProve to find uses after a handoff or scope disposal.
- [Find memory leaks](find-memory-leaks.html) helps locate missing calls to `Destroy`, growing
  arenas and objects that accumulate on the heap.
- [Test memory usage](test-memory-usage.html) shows how to enforce a budget and check a loop
  for allocations or growth.
- [Check that a method never allocates or waits](check-a-method-never-allocates.html): mark a
  method `[NoAlloc]` or `[NoLock]` and the build warns when anything it calls allocates or
  waits for a lock.
