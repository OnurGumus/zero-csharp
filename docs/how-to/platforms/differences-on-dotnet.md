---
title: What is different on .NET
index: 5
---

# What is different on .NET

You can [build a zero program for .NET](build-for-dotnet.html) to debug it there. It gives the same results, but some things
work differently inside. This page says what you can't test on .NET, what can surprise you, and how to find code that is only safe in
[zero mode](../../concepts/zero-mode.html).

The most important rule: **check memory and error handling on the native program.** Those are the two parts where .NET is more
forgiving.

<a id="whats-different-on-net"></a>

## Memory

.NET has a garbage collector, which removes objects that nobody uses. Zero mode has none.

- **A program that slowly runs out of memory looks healthy on .NET.** In zero mode, objects outside a scope or an arena stay
  until the program ends.
- **Temporary scopes do nothing.** `Temporary.Open()` compiles, but the garbage collector owns the objects. Only the native build
  checks that nothing leaves a [temporary scope](../memory/temporary-scopes.html).
- **An [arena](../../concepts/glossary.html#arena) holds no objects.** The memory that you take from it directly, such as spans
  and buffers, works as in zero mode, and is freed with the arena. But an object made with `new` goes to the garbage collector,
  even after `AllocateObjectsHere`.
- **The size limit of an arena doesn't count objects.** `maxCapacity` limits only the memory that you take from the arena
  itself. A request that builds a huge list therefore never [runs out of its budget](../errors/handle-out-of-memory.html).
  .NET can only limit the whole program, with `GCHeapHardLimit`.
- **Fewer mistakes with arenas are found.** A Debug build for .NET still stops when you use an `ArenaList` or another arena
  collection after its memory was freed. But it doesn't notice a span or a pointer to freed memory. A native Debug build for
  Linux, macOS, Windows or the iOS simulator does, with [page protection](../memory/catch-arena-mistakes.html#sdk-defaults). On .NET,
  `Arena.PageProtection` is always `None`, and setting it does nothing.

## Errors

`try`, `catch`, `finally` and `using` [work as on .NET](../errors/recover-from-errors.html) in a native program that the SDK
builds. These things still differ:

| | Native | .NET |
|---|---|---|
| An exception leaves the body of a `Parallel.For` | It ends the program, even with a `try` around the loop | A `catch` around the loop gets it |
| An exception leaves a static constructor | It ends the program | You can catch a `TypeInitializationException` |
| `Wait()` or `Result` on a task that failed | It throws the exception itself | With `ZeroDotnetTypes=Net`, it throws an `AggregateException` that contains it |
| `catch ... when (...)` in C# | [The build refuses it](../errors/recover-from-errors.html#what-the-build-refuses) with `ZERO039` | It works |

So put the `try` inside the body of a parallel loop, and wait with `GetAwaiter().GetResult()` where you catch a certain type
of exception. Then both builds do the same. In F#, `when` works in both. Don't let the condition
depend on something that a `finally` inside the `try` changes, and don't let it throw: .NET may test it before that `finally`,
and ignores an exception in it. The native build tests it after the `finally`, and such an exception replaces the first one.

Some native programs [don't run `catch` and `finally` blocks](../errors/without-catch-blocks.html) at all, for example a native
library. On .NET the same code runs them.

A null reference gives you a `NullReferenceException` in both builds. [UEFI is
different](../errors/catch-null-references.html#what-differs-by-target): there, nothing notices the null reference, and the
program goes on with wrong data or crashes. A test on .NET doesn't show you this, so check for null yourself in such a program.

## Fibers and threads

A [fiber](../../concepts/glossary.html#fiber) is a function that takes turns with others on one thread. Zero's `Task`, `await` and
channels use them. On .NET, each fiber is a system thread of its own, but still only one of them runs at a time. The order of the
work stays the same. Two things are different:

- Changing from one fiber to another costs about a microsecond.
- A call that waits inside .NET or the system, such as `Thread.Sleep`, stops all the other fibers too.

This is true for the default types, `ZeroDotnetTypes=Zero`. With `Net`, `Task` is .NET's own, and `Task.Run` runs work [in
parallel](build-for-dotnet.html#two-modes-whose-task).

### Fields with `[ThreadStatic]`

A `[ThreadStatic]` field has a separate value for each thread. In zero mode, the fibers of one thread share it. On .NET each fiber is a
thread, so without help each fiber would see a value of its own.

**In a C# program** with the default types, the build adds code that copies the value from one fiber to the next when they take
turns. You notice this only when the build can't add that code. Then it gives the warning **ZERO024**, and each fiber keeps a
value of its own. The usual fix is to make the class `partial`:

```csharp no-sample
static partial class Counter
{
    [ThreadStatic] static int s_requests;
}
```

A `partial` class always works for simple fields. If the class isn't `partial`, the build reaches the field from outside, and that
isn't possible for a field whose type is private to its class, or for a field of a struct.

These fields are never copied:

- a field whose type is a struct, except numbers, pointers and enums;
- a field of a generic class.

**In F#, and with `ZeroDotnetTypes=Net`,** only the fields of Zero's own library are copied. The fields of your program aren't, and
there is no warning. Don't use such a field there to share a value between fibers.

## Text, dates and cultures

A culture is a set of rules for a language and a country, for example how to write a date. Like the native program, a program
on .NET starts without any culture: it runs in *invariant* mode, where strings are compared by the codes of their characters.

If your program names a culture, such as `de-DE`, set this in the project file. The build for .NET then uses .NET's own
cultures:

```xml
<PropertyGroup>
  <InvariantGlobalization>false</InvariantGlobalization>
</PropertyGroup>
```

On Linux, this needs the ICU library to be installed. The native program doesn't need the setting. It has about 80 cultures
built in, and carries them when the program names one.

## Encryption and TLS

Hashes, ciphers, certificates and `SslStream` are .NET's own in this build, and Zero's in the native program. `SslStream` uses
Zero's sockets in both.

## Native libraries

.NET lets a program set one function that finds the libraries of its `DllImport` methods. Zero's library already uses that place,
so `NativeLibrary.SetDllImportResolver` throws for your program. With an SDK newer than 0.27.0, give your function to
`NativeResolver.Other` instead. It is asked for every name that Zero doesn't know. Put this in `#if ZERO_DOTNET`, because the
native targets link their libraries during the build.

<a id="objects-move"></a>

## Code that keeps an address

In zero mode an object stays at the same place in memory. .NET's garbage collector moves objects around. Ordinary code doesn't notice.
Code that works with pointers does: an old address then points at something else, and the program fails rarely, and far from the cause.

So in code that you also build for .NET, don't:

- use a pointer from `Unsafe.AsPointer` to a field or an array element after the statement that made it;
- use a pointer from `fixed` after the end of the `fixed` block;
- store a reference as a number, with `Unsafe.As<T, nint>`, and turn it back later.

To search for such mistakes, start the program with `ZERO_GC_STRESS=1`. The garbage collector then moves every object every few
milliseconds, and a kept address goes wrong quickly:

```bash
ZERO_GC_STRESS=1 dotnet bin/Debug/net11.0/MyApp.dll
```

See also: [Build for .NET](build-for-dotnet.html), [Debug a program](../errors/debug-a-program.html), and [What behaves
differently](../../from-dotnet/what-behaves-differently.html), for code that comes from .NET.
