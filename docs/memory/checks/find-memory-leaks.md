---
title: Find memory leaks
index: 1
---

# Find memory leaks

If your program uses more and more memory while it runs, something is allocated again and again and
never freed. This page shows how to make a zero program tell you what that is, and which method
allocated it.

A zero program has no garbage collector, so memory grows for one of three reasons. Pick the one that
fits, or start with the first:

| What grows | How to find it |
|---|---|
| Arenas that are created and never destroyed | [Read the exit report](#read-the-exit-report) |
| One arena that gets a little fuller with every pass of a loop | [Find an arena that keeps growing](#an-arena-that-keeps-growing) |
| Ordinary objects made with `new`, or strings | [Find what fills the heap](#find-what-fills-the-heap) |

These tools only print what they find. To make a test fail when memory grows, use
[Test memory usage](test-memory-usage.html).

## Read the exit report

An [arena](../../reference/glossary.html#arena) frees everything in it at once, so you can't forget a
single object. But you can forget the arena itself. This program handles three requests. Each one
gets an arena of its own, and nobody destroys it:

```csharp no-sample
using System;

static class Program
{
    static void Main()
    {
        for (int i = 1; i <= 3; i++)
            Console.WriteLine($"request {i}: {HandleRequest(i)}");
    }

    static int HandleRequest(int id)
    {
        Arena request = Arena.Create(4096, "request");
        ArenaList<int> numbers = ArenaList<int>.Create(request);
        for (int i = 0; i < 10; i++)
            numbers.Add(i * id);
        int sum = 0;
        for (int i = 0; i < numbers.Count; i++)
            sum += numbers.Get(i);
        return sum;     // a mistake: `request` is never destroyed
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let handleRequest id =
    let request = Arena.Create(4096un, "request")
    let numbers = ArenaList<int>.Create(request)
    for i in 0 .. 9 do
        numbers.Add(i * id) |> ignore
    let mutable sum = 0
    for i in 0 .. numbers.Count - 1 do
        sum <- sum + numbers.Get(i)
    sum                 // a mistake: `request` is never destroyed

for i in 1 .. 3 do
    printfn "request %d: %d" i (handleRequest i)
```

The answers are right, so nothing looks wrong. But every request leaves an arena behind:

```text
 request 1:  [arena "request": 4 KB]                      never destroyed
 request 2:  [arena "request": 4 KB] [4 KB]               never destroyed
 request 3:  [arena "request": 4 KB] [4 KB] [4 KB]        ... and so on
```

Run the program with the **leak report** turned on:

```bash
dotnet run -p:ZeroLeakReport=true
```

When `Main` returns, the program prints what it made and never freed:

```text
request 1: 45
request 2: 90
request 3: 135
leak: 3 arenas never destroyed ("request"), made at:
at +0x8be8 +0x15cc +0xc830 +0xc788 +0xd618
   at zero_native_osx_arm64_Program__HandleRequest +0x50
   at zero_native_osx_arm64_Program__Main +0x88
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

Read it from the top. The `leak:` line says what leaked, how many of them, and the arena's name. The
lines after it are the calls that led there, innermost first. So `HandleRequest`, called by `Main`,
created three arenas named `"request"` that nobody destroyed. (`zero_native_osx_arm64_` is only what
the compiler puts in front of your program's names on a Mac.)

The fix is one line at the end of `HandleRequest`:

```csharp no-sample
        unsafe { request.Destroy(); }   // SAFETY: only `sum` is used after
        return sum;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only sum is used after the arena is destroyed">]
let handleRequest id =
    // ... as before
    request.Destroy()
    sum
```

Run it again, and the report is gone. If the method has several `return`s, the arena must be
destroyed before each of them.

The report also covers two other things that you have to free yourself. The lines look like these:

| Line | What was forgotten |
|---|---|
| `leak: 3 arenas never destroyed ("request"), made at:` | `Destroy` on an arena |
| `leak: 2 object scopes never disposed, opened at:` | the `using` on an [object scope](../../reference/glossary.html#object-scope) |
| `leak: 4 NativeMemory blocks never freed (160 bytes), allocated at:` | `NativeMemory.Free` |

### What the report leaves out

The report lists a place in the code only if it made more than one thing that is still alive. When a
program ends, the system takes back all of its memory, so a single leftover does no harm. This means:

- **Something you keep on purpose isn't listed,** such as one arena made in `Main`.
- **An arena that was lost only once isn't listed either.** To find that one, use
  [`Arena.AssertNoLeaks()`](#find-a-missing-destroy).
- **Arenas that the library makes for itself aren't listed.** An example is each thread's
  [scratch memory](../../reference/glossary.html#scratch-memory). The scopes that F#'s `arena { }`
  opens and closes aren't listed either.
- **There is no report after `Environment.Exit`,** because a program that calls it means to stop
  without cleaning up.

"A place in the code" is where the library was called from. Two loops that call the same helper
count as one place.

The report never changes the program's exit code.

### Where it is on

In some Debug builds the report is on already, so a plain `dotnet run` prints it:

| Build | Leak report |
|---|---|
| Debug, for arm64 Linux, macOS, the iOS simulator or Android | on |
| Debug, for x64 Linux or Windows (x64 and arm64) | off, but you can turn it on |
| Release, for any of these | off, but you can turn it on |
| A native library, `ZeroTarget=dotnet`, UEFI, WebAssembly, DOS, the C64, the X16, microcontrollers | not available |

To choose for a project, and not only for one run, put the property in the project file:

```xml
<PropertyGroup>
  <!-- true on x64 Linux or Windows; false to turn it off in Debug -->
  <ZeroLeakReport>true</ZeroLeakReport>
</PropertyGroup>
```

It is off on x64 because it costs more there. For each arena, scope or block, the program has to find
out which calls led to it. That takes about 20 ns on arm64, and a microsecond or more on x64. You
notice it only in a program that makes very many of them. When the report is off, it costs nothing.
UEFI and the small machines have no way to find out the calls, so they have no report.

### Name the calls in a saved report

The program itself knows only the offsets, the line `at +0x8be8 +0x15cc ...`. The method names come from
`dotnet run`, which adds them after the program has ended. If you have a report from a program that
was started in another way, save it to a file and ask the same build for the names:

```bash
dotnet build -t:ZeroNameTrace -p:ZeroTrace=report.txt
```

## Find a missing `Destroy`

The exit report says nothing about an arena that was lost once. A test can be stricter. Turn on
`Arena.LeakChecks` before the test creates any arena, and call `Arena.AssertNoLeaks()` when the work
is done. If any arena made in between is still alive, the program stops.

This test leaves one arena alive on purpose:

<!-- sample: samples/Guards.cs forgotten -->
```csharp
Arena.LeakChecks = true;
Arena forgotten = Arena.Create(256, "forgotten");
forgotten.Alloc<int>();
Arena.AssertNoLeaks();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let forgotten () =
    Arena.LeakChecks <- true
    let forgotten = Arena.Create(256un, "forgotten")
    forgotten.Alloc<int>() |> ignore
    Arena.AssertNoLeaks()
```

```text
Arena "forgotten" created in forgotten:117, used 4 of 256
Arena.LeakChecks: an arena was left without Destroy
```

There is one line for each arena that is left. It gives the arena's name, the method and the line
number that created it, and how many bytes of it are in use. (This output is from the F# version, in
which line 117 is the call to `Arena.Create`.)

When you use it, keep these rules in mind:

- **Call `AssertNoLeaks` when no other thread is working.** Turn `LeakChecks` on before you start
  threads, and check after they have finished.
- **`Reset` isn't enough.** It empties an arena, but the arena is still alive. Only `Destroy` ends it.
- **Not every arena is counted.** Each thread's scratch memory isn't, and neither is an arena over
  memory you lend it with a pointer or a span.
- **After you turn `LeakChecks` off,** new arenas aren't counted. The ones counted before still are,
  until they are destroyed.

This check doesn't need `ZeroLeakReport`, and it also works on .NET (`ZeroTarget=dotnet`). There it also counts arenas
made with `FromBuffer(byte[])`, because such an arena keeps the array from being moved. Destroy those
too, before the buffer goes away.

<a id="an-arena-that-keeps-growing"></a>

## Find an arena that keeps growing

A server or a game runs until somebody stops it, so its `Main` never returns and it never prints an
exit report. It usually leaks in a different way too: not a whole arena each time, but a few bytes.

Here each pass of the game loop opens a [scope](../../reference/glossary.html#scope), which frees
what was allocated inside it. But one allocation is after the scope, so nothing frees it:

```csharp no-sample
static void Update(Arena frame)
{
    unsafe
    {
        using (frame.OpenScope())
            frame.AllocArray<int>(100);   // freed by the scope
    }
    frame.Alloc<long>();   // a mistake: outside the scope, kept
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "the array isn't used after the scope">]
let work (frame: Arena) =
    use _ = frame.OpenScope()
    frame.AllocArray<int>(100) |> ignore   // freed by the scope

let update (frame: Arena) =
    work frame
    frame.Alloc<int64>() |> ignore   // a mistake: outside the scope, kept
```

Each pass leaves the arena 8 bytes fuller:

```text
pass 1:  [scope.......|kept]             the scope began at 0 bytes
pass 2:  [kept|scope.......|kept]        it began at 8 bytes
pass 3:  [kept|kept|scope.......|kept]   at 16 bytes, and so on
```

A build with `ZeroLeakReport` on watches for this while the program runs. When the arena is fuller
and fuller at the end of its scopes, the program prints a warning. Here is one from `dotnet run`,
with `Update` called 3,000 times:

```text
growth: arena "frame" rose from 0 to 8192 bytes over 1024 Restores, restored at:
at +0xd628 +0xcd0c +0xb8fc +0x2240 +0x22c4 +0x1ee0 +0x58e0 +0xffbc +0xfe5c +0x10508
   at fram1_zero_native_osx_arm64_Program__Update +0x10
   at zero_native_osx_arm64_Program__Main +0x6c
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

A "Restore" is the end of a scope. So the arena `frame` was empty when the first scope ended, and
held 8,192 bytes when the 1,024th did. The calls below show which scope it was: the one in `Update`.
(`fram1_` appears because the compiler makes a separate function of the end of a `using` block.)

**Fix:** look in that method for something that is allocated in the same arena, but outside the
scope. Move it inside. If you need to keep it, put it in another arena.

The program warns after 1,024 scopes, then after 2,048, 4,096 and so on, so it doesn't fill the
screen. The warning changes nothing else.

### When the warning is wrong

The program can't know whether you keep something on purpose. Suppose you read a big file, work on
each line in a scope, and add each result to a list in the same arena. The arena grows with every
line, as it should, and you still get a warning after 1,024 lines.

To avoid it, keep the results in an arena of their own and do the work for each line in
[scratch memory](../arenas/use-scratch-memory.html). That is also safer: a list that grows while a scope is open
in its arena [loses its items](catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope) when
the scope ends.

There is no warning for an arena that always goes back to the same size, however big it is, or for one
that you `Reset` at least once every 64 scopes.

<a id="objects-that-pile-up-on-the-heap"></a>
<a id="what-the-reports-cost"></a>

## Find objects on the heap

Neither report counts ordinary objects made with `new` outside a scope, because in a zero program
those live until the end anyway. If the reports show nothing and memory still grows, such objects are
the likely reason. Run the program once with another report, which lists them:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

[Find what fills the heap](#find-what-fills-the-heap) shows how to read it.

## How it works

- **Finding the calls.** On arm64 (macOS, Linux, Android, the iOS simulator, Windows) the compiled
  code keeps a chain of frame pointers, so finding the callers takes a few memory reads. On x64, C#
  code keeps no such chain, and the program looks the callers up in tables.
- **What counts as one place.** The report compares return addresses. If the linker merges two
  functions whose code is the same, they count as one place. If the compiler repeats the body of a loop
  that calls `Arena.Create` itself, that loop counts as several. A method that was inlined doesn't
  show in the list.
- **The growth warning** looks at 64 scope ends at a time, and compares the lowest size in each group
  with the group before. With one scope inside another, the size goes up and down in every pass, but
  the lowest size still rises if there is a leak. A `Reset` counts as a return to 0.

## Find what fills the heap

In a zero program, an object made with `new`, or a string you put together, stays in memory until the
program ends. There is no garbage collector to remove it. That is fine for a few objects, but a loop
that makes one each time uses more and more memory.

The **allocation report** lists the places in your program that make such objects, with the biggest
first. This part shows how to get the report, how to read it, and how to fix what it finds.

### A program that fills the heap

This game draws the score 1,000 times, and makes a label for it each time:

```csharp no-sample
using System;

static class Program
{
    static void Main()
    {
        int total = 0;
        for (int frame = 0; frame < 1000; frame++)
            total += DrawScore(frame);
        Console.WriteLine($"drew {total} characters");
    }

    static int DrawScore(int score)
    {
        string label = "Score: " + score;
        return label.Length;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let drawScore (score: int) =
    let label = "Score: " + string score
    label.Length

let mutable total = 0
for frame in 0 .. 999 do
    total <- total + drawScore frame
printfn "drew %d characters" total
```

### Get the report

Run the program once with the report turned on. Use a Release build, because a Debug build can
allocate a little more:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

When the program ends, it prints this:

```text
drew 9890 characters
never freed: 69560 bytes in 2000 allocations
  41780 bytes in 1000 allocations
at +0x1e08 +0x2ca0 +0x2c1c +0x2b18 +0x1c20 +0x3790 +0x371c +0x37e8
  27780 bytes in 1000 allocations
at +0x1e08 +0x2ca0 +0x2c1c +0x2b18 +0x1b8c +0x1b2c +0x3780 +0x371c +0x37e8
   at String__Concat_10 +0x50
   at zero_native_osx_arm64_Program__DrawScore +0x20
   at zero_native_osx_arm64_Program__Main +0x1c
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
   at S_P_CoreLib_System_Number__FromChars +0x2c
   at S_P_CoreLib_System_Number__FormatUInt64 +0x8c
   at zero_native_osx_arm64_Program__DrawScore +0x10
   at zero_native_osx_arm64_Program__Main +0x1c
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

### Read the report

The first line is the total: 69,560 bytes that were never freed.

After it come the places, the biggest first. Each place has its size, its number of allocations, and
a line of numbers that says where it is. There are two places here.

The method names are at the end, because `dotnet run` adds them when the program is over. They are in
the same order as the places, and each group ends with `StartupCodeMain`. Read a group from the top
until you find your own method:

| Group | What it says |
|---|---|
| the first | `DrawScore` calls `String.Concat`, which makes the label. That is the `+` in the code. |
| the second | `DrawScore` calls `Number.FormatUInt64`, which makes a string from the number. |

So one line of code, `"Score: " + score`, makes two strings each time. That is 2,000 strings for
1,000 frames.

If you saved a report from a program that wasn't started by `dotnet run`, the names are missing. Ask
the same build for them:

```bash
dotnet build -c Release -t:ZeroNameTrace -p:ZeroTrace=report.txt
```

### Fix what it finds

The usual fix is an [object scope](../../reference/glossary.html#object-scope). Inside it, `new` takes
memory from an [arena](../../reference/glossary.html#arena), and the end of the scope frees it all.
Here the scope is around one frame:

```csharp no-sample
static void Main()
{
    Arena arena = Arena.Create(4096, "frame");
    int total = 0;
    for (int frame = 0; frame < 1000; frame++)
    {
        unsafe  // SAFETY: DrawScore returns a number and keeps nothing.
        {
            using (arena.OpenObjectScope())
                total += DrawScore(frame);
        }
    }
    Console.WriteLine($"drew {total} characters");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "drawScore returns a number and keeps nothing">]
let drawFrame (arena: Arena) score =
    use _ = arena.OpenObjectScope()
    drawScore score

let arena = Arena.Create(4096un, "frame")
let mutable total = 0
for frame in 0 .. 999 do
    total <- total + drawFrame arena frame
printfn "drew %d characters" total
```

<div class="lang-text" data-lang="csharp">

The report of the changed program says that nothing is left:

```text
never freed: 0 bytes in 0 allocations
```

</div>

<div class="lang-text" data-lang="fsharp">

The report of the changed program shows that the 2,000 strings are gone. Two small objects are left,
which F# makes once and keeps:

```text
never freed: 88 bytes in 2 allocations
```

</div>

Before you put a scope around some code, check that nothing made in it is used afterwards, because the
end of the scope frees it. `DrawScore` returns only a number, so it is safe here. The report can't tell
you this. [Run ordinary .NET code in an arena](../arenas/run-dotnet-code-in-an-arena.html) explains what to look
for, and how to copy out a result that you want to keep.

### Keep it fixed

A later change can bring the allocations back, and nothing would tell you. There are two ways to
notice:

- If the method should allocate nothing at all, mark it `[NoAlloc]`. The build then warns when it
  allocates again ([Check that a method never allocates](check-a-method-never-allocates.html)).
- If it may allocate inside a scope, put a check around one pass of the loop in a test
  ([Test memory usage](test-memory-usage.html)).

### What the numbers count

The report counts every object that is still on the heap when the program ends, whether you still use
it or not. So it also lists objects you keep on purpose, and those made under
`ObjectAllocator.Lasting()`.

It doesn't count:

- memory in an arena;
- the old array of a `List<T>` or another collection, which the library frees when the collection
  grows;
- memory from `NativeMemory`;
- objects that the compiler made ahead of time, as part of the program file.

The sizes are the bytes the program asked for. The allocator uses a little more for each object.

The report shows at most 20 places. If there are more, a line says so, and the total still includes
them. Three other lines can appear:

| Line | Meaning |
|---|---|
| `(other sites)` | the report remembers 1,024 places; this line has everything from the places after that |
| `(unknown call site)` | the program couldn't find out which calls led there |
| `(site table unavailable)` | there was no memory left to remember the place |

A place is the last 16 calls before the allocation. This is why two loops that use the same helper are
listed separately.

### Where it works

The allocation report works on Linux, macOS, Windows, the iOS simulator and Android. It is off unless
you ask for it, and then it costs nothing. When it is on, the program is slower, because it looks up the
calls at every allocation, and each object takes a little more memory.

It isn't available on WebAssembly, DOS, the C64, the X16 or microcontrollers, or on .NET. It prints
nothing if the program crashes, or when a native library is unloaded. Unlike the
[leak report](#read-the-exit-report), it does print after `Environment.Exit`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The `AssertNoLeaks` example is the `arena-leak` case of `samples/Guards.cs`: build the Guards
  sample, then `./run.sh Guards arena-leak`.
- `./run.sh` names the offsets of the reports in place, with the maps `build.sh` keeps.
  `zero-bitcode name-trace` with the program's `.map` names a report saved elsewhere.
- `ZERO_LEAK_REPORT=1 ./build.sh` turns the leak report on for every sample.

- `ZERO_ALLOCATION_REPORT=1 ./build.sh <Sample>`, then `./run.sh <Sample>`, gives a sample's
  allocation report, with the names in place.
- With bflat directly, pass `--feature Zero.Diagnostics.AllocationReport=true` and keep unwind
  tables.
