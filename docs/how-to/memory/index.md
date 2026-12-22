---
title: Memory and collections
index: 2
---

# Memory and collections

In .NET, the garbage collector finds the objects your program no longer uses and frees their
memory. A native Zero program has no garbage collector. An object you make with `new` stays in
memory until the program ends, unless you say when it can go.

For a program that does its work and exits, that is often fine, and you need nothing from this
section. A program that repeats something, such as a server, a game or a long loop, is different: if
every round leaves a few objects behind, its memory keeps growing. The guides below show how to give
that memory back, and how to find mistakes when you do.

If you want the ideas before the steps, read [Memory without a GC](../../concepts/memory.html).

## Free the objects a loop makes

Start with the first guide. It covers the most common case, and the SDK checks your code during the
build. Go on to the others when it doesn't fit.

| What you want to do | Guide |
|---|---|
| Make lists and strings in a loop, and keep only a number or a string from each round | [Reclaim temporary objects in a loop](temporary-scopes.html) |
| Use a loop, a dictionary or a lambda in such work, with a build newer than SDK 0.27.0 | [Use loops, dictionaries and lambdas in a temporary scope](temporary-scopes-newer.html) |
| Do the same when the work has an `await` in it | [Keep temporary objects across an await](temporary-async.html) |
| Wait for a file, a time or a web server in such work | [Wait for files, timers and web requests in a handler](temporary-async-waits.html) |
| The build stops with `ZERO035` or `ZERO036` | [Fix errors ZERO035 and ZERO036](fix-temporary-scope-errors.html) |
| Free the objects of code that the first guide's check refuses, such as code that fills a `Dictionary` | [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html) |
| Keep one object that changes all the time, such as the state of a game, without keeping its old versions | [Keep a value that changes for the whole run](keep-a-value-that-changes.html) |
| Find what still points at an object after its memory was freed | [Fix objects that outlive their scope](fix-objects-that-outlive-a-scope.html) |

## Use an arena yourself

An arena is a piece of memory that you create, fill for as long as you like, and then empty with one call.

| What you want to do | Guide |
|---|---|
| Fill an arena, free all of it or only the newest part, and avoid the usual mistake | [Work with an arena](work-with-an-arena.html) |
| Stop an arena from using more than a fixed amount of memory | [Limit how much memory an arena uses](limit-an-arena.html) |
| Put an arena in memory that you already have, for example on a very small machine | [Put an arena in your own buffer](put-an-arena-in-a-buffer.html) |

## Get memory for one calculation

| What you want to do | Guide |
|---|---|
| Sort a copy, count things or build a text, and keep only the result | [Use scratch memory](use-scratch-memory.html) |
| Limit how much memory such a calculation takes, or give it a buffer of your own | [Set the size of scratch memory](set-scratch-memory-size.html) |
| Use your own structs and collections in such a calculation | [Write types for scratch memory](write-types-for-scratch-memory.html) |

## Store data

| What you want to do | Guide |
|---|---|
| Decide between a list, a dictionary, a queue and the rest | [Choose a collection](choose-a-collection.html) |
| Sort, compare keys, or copy a collection that lives in an arena | [Use the arena collections](use-arena-collections.html) |
| Build a linked list or a tree out of structs | [Link items to each other](link-items-to-each-other.html) |
| Keep a line of text after the next one is read | [Keep a string](keep-a-string.html) |
| Take items out of the middle of a list and keep the others in order | [Use a linked list](use-a-linked-list.html) |
| Remove single items and use their places again | [Remove items one by one](remove-items-one-by-one.html) |
| Build a map of towns and roads, and find the shortest way | [Find a route on a changing map](road-map.html) |
| Filter and add up data without making lists on the way | [Query data without allocating](query-data.html) |
| Sort, group or join data in such a query | [Sort and group a query](sort-and-group-a-query.html) |
| Make a query over a lot of data faster | [Speed up a query](speed-up-a-query.html) |
| Let a method change your struct instead of a copy of it | [Pass structs by reference](pass-structs-by-ref.html) |
| Give a C library a block of memory, and free it later | [Free memory yourself](free-memory-yourself.html) |

## Find and prevent mistakes

| What you see, or want to be sure of | Guide |
|---|---|
| A value changes by itself, or the program reads memory that was already freed | [Catch arena mistakes](catch-arena-mistakes.html) |
| The program may read or write past the end of its memory | [Find writes outside an allocation](find-writes-outside-an-allocation.html) |
| One part of the program changes a list that another part still needs | [Check ownership and borrowing](check-ownership.html) |
| The answers are right, but memory keeps growing | [Find memory leaks](find-memory-leaks.html) |
| You want a list of the places in the program that make objects | [Find what fills the heap](find-heap-allocations.html) |
| A round of your loop must give back everything it takes | [Test memory usage](test-memory-usage.html) |
| A method must never allocate at all | [Check that a method never allocates or waits](check-a-method-never-allocates.html) |
| The build warns about a library call in such a method | [Use library calls in a method that never allocates](noalloc-library-calls.html) |
| The checks for arena mistakes are off in your build, or cost too much | [Choose which arena checks run](arena-check-settings.html) |
