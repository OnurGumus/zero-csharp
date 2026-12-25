---
title: What to use instead
index: 5
---

# What to use instead

You used a type or a method on .NET, and you want to know what to write in
[zero mode](../concepts/zero-mode.html). Find it in the first column. The second column says what to use here, and
the third links to a page with examples. Your browser's search (Ctrl-F, or Cmd-F on a Mac) is the fastest way
through the tables.

**"The same"** means that the .NET code compiles and gives .NET's results. One thing is still different: nothing
collects garbage, so an object that such a call creates stays in memory until the program ends. In a loop that
runs for a long time, put the work in a [temporary scope](../how-to/memory/temporary-scopes.html).

| Looking for | Section |
|---|---|
| Printing, strings, numbers, JSON, XML | [Console and text](#console-and-text) |
| The garbage collector, lists, LINQ | [Memory and collections](#memory-and-collections) |
| `try`/`catch`, `finally`, assertions | [Errors](#errors) |
| Tasks, threads, locks, timers | [Concurrency](#concurrency) |
| Files, processes, dates, random numbers | [Files and the system](#files-and-the-system) |
| Sockets, HTTP, ASP.NET Core, cryptography, user interfaces | [Network and the web](#network-and-the-web) |
| Reflection, NuGet packages, C libraries | [Building and native code](#building-and-native-code) |

## Console and text

| In .NET | Here | More |
|---|---|---|
| `Console.Write`, `Console.WriteLine` | The same | [Format text](../how-to/text/format-text.html) |
| `Console.Out`, `Console.Error` | The same. There are no colors and no cursor positions | [Write to stderr](../how-to/text/write-to-stderr.html) |
| `Console.ReadLine` | The same. In a loop, `In.ReadLine(buffer)`, which creates no string | [Read input](../how-to/text/read-input.html) |
| `Console.ReadKey`, `KeyAvailable` | The same, on every target | [Read keys](../how-to/text/read-keys.html) |
| `int.Parse`, `double.TryParse` | The same | [Parse numbers](../how-to/text/parse-numbers.html) |
| `$"..."`, `string.Format` | The same. In C#, `Console.WriteLine($"...")` prints without creating a string | [Format text](../how-to/text/format-text.html#nets-format-strings-tostring-string.format-and-tryformat) |
| `StringBuilder` | The same. Use one builder again instead of making new ones | [Build a string](../how-to/text/build-strings.html) |
| `char.IsLetter`, `Encoding.UTF8` | The same | [Characters and encodings](../concepts/characters-and-encodings.html) |
| `CultureInfo`, `string.Compare` | The same, with about 80 cultures. The program starts with the invariant culture, not the system's | [Cultures](../concepts/compare-text.html#set-the-culture) |
| `decimal`, `Math.Round` | The same | [Round a value](../how-to/text/round-numbers.html) |
| `BigInteger`, `INumber<T>` | Most of it, in a newer build than SDK 0.27.0 | [What is different](../concepts/what-works.html#same-types) |
| `Color.Green.ToString()`, `Enum.Parse`, `Enum.GetValues` | The generic methods, such as `Enum.Parse<Color>(text)`, in a newer build than SDK 0.27.0. Not on the smallest targets | [What is different](../concepts/what-works.html#same-types) |
| `new Regex(...)` | `Regex.Create(arena, ...)`, with .NET's pattern syntax but no backreferences or lookaround | [Match patterns](../how-to/text/match-patterns.html) |
| `Utf8JsonReader`, `Utf8JsonWriter`, `JsonDocument`, `JsonNode` | The same | [Read and write JSON piece by piece](../how-to/text/read-and-write-json.html) |
| `JsonSerializer` | The same, if you list your types in a `[JsonSerializable]` context, which the build turns into code | [Serialize JSON](../how-to/text/serialize-json.html) |
| `XmlReader`, `XmlWriter`, `XDocument`, `XmlDocument` | The same | [Read and write XML piece by piece](../how-to/text/read-and-write-xml.html) |
| `XmlSerializer` | The same. Its code is generated during the build | [Serialize XML](../how-to/text/serialize-xml.html) |

## Memory and collections

| In .NET | Here | More |
|---|---|---|
| The garbage collector | Nothing, for a program that runs once and ends. A [temporary scope](../how-to/memory/temporary-scopes.html) for work that repeats | [Memory without a GC](../concepts/memory.html) |
| `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>` | The same. In a loop, use one collection again, or make it inside a temporary scope | [Choose a collection](../how-to/memory/choose-a-collection.html) |
| `PriorityQueue<TElement, TPriority>` | Almost the same, in a newer build than SDK 0.27.0: there is no `Remove`. To keep the items in an arena, `ArenaPriorityQueue` | [Queues and priorities](../how-to/memory/use-arena-collections.html#take-items-from-a-queue-a-stack-or-a-priority-queue) |
| `LinkedList<T>` | The same, in a newer build than SDK 0.27.0. To keep the items in an arena, `ArenaLinkedList` | [A linked list](../how-to/memory/use-a-linked-list.html) |
| `SortedDictionary`, `SortedSet<T>`, and the immutable, frozen and concurrent collections | Almost the same, in a newer build than SDK 0.27.0 | [What is different](../concepts/what-works.html#same-types) |
| LINQ (`System.Linq`) | The same, from SDK 0.22.0 on. It creates objects, so in a loop that runs often, start the query with `AsQuery()`, which creates none | [Query data](../how-to/memory/query-data.html) |
| `GC.GetTotalAllocatedBytes` | The same call. It counts the bytes of ordinary objects, not those in a temporary scope | [Check a loop](../how-to/memory/query-data.html#check-that-a-loop-allocates-nothing) |
| A memory profiler | A report at the end of the program, turned on with `-p:ZeroAllocationReport=true` | [Objects that pile up on the heap](../how-to/memory/find-heap-allocations.html) |
| `NativeMemory`, `Marshal.AllocHGlobal` | `NativeMemory` | [Free memory yourself](../how-to/memory/free-memory-yourself.html) |
| `Lazy<T>` | The same | [Recover from errors](../how-to/errors/recover-from-errors.html) |
| A test that a method creates no objects | The attribute `[NoAlloc]` on the method. The build warns with `ZERO027` if it does | [Check that a method never allocates or waits](../how-to/memory/check-a-method-never-allocates.html) |

## Errors

| In .NET | Here | More |
|---|---|---|
| `try`/`catch` | The same, or `Catch.Run` for an exception as a value | [Recover from errors](../how-to/errors/recover-from-errors.html) |
| `catch (...) when (...)` | Test the condition inside the handler | [What the build refuses](../how-to/errors/recover-from-errors.html#what-the-build-refuses) |
| `finally`, `using` | The same | [Clean up after an error](../how-to/errors/clean-up-after-an-error.html) |
| An exception for a failure you expect | A `Try...` method that returns `false`, or a union (F# `Result`) | [Unions](../concepts/what-works.html#unions) |
| `Debug.Assert` | The same | [Debug.Assert](../concepts/what-works.html#caller-information-and-debug.assert) |
| `Contract.Requires`, `Contract.Ensures` | The same. A separate tool, DotNetProve, can check them without running the program | [State and prove contracts](../how-to/errors/prove-with-contracts.html) |

## Concurrency

| In .NET | Here | More |
|---|---|---|
| `Task`, `async`/`await`, `Task.Run`, `Task.Delay` | The same. All tasks share one thread and take turns while they wait | [Use async and await](../how-to/concurrency/use-async-and-await.html) |
| `new Thread(...)` | `Task.RunOnThread(...)`. There is no `Thread` class | [Another thread](../how-to/concurrency/run-a-blocking-call.html) |
| `Thread.Sleep` | `await Task.Delay(...)`, or `Fiber.Sleep(...)` outside an async method | [Sleep](../how-to/concurrency/use-fibers.html#sleep) |
| `Parallel.For`, `ForEach`, `Invoke` | The same. One more form, `Parallel.For(from, to, state, body)`, passes data to the body | [Run in parallel](../how-to/concurrency/run-in-parallel.html) |
| `lock`, `Interlocked`, `Monitor`, `SemaphoreSlim` | The same | [Lock shared data](../how-to/concurrency/protect-shared-data.html#lock-shared-data) |
| `System.Threading.Channels` | The same, with and without a size limit, but only between tasks of one thread | [Channels](../how-to/concurrency/use-channels.html#await-a-channel) |
| `CancellationToken`, `TimeProvider` | The same | [Cancel](../how-to/concurrency/cancel-work-and-set-timeouts.html#cancel) |
| `System.Threading.Timer`, `PeriodicTimer` | The same | [Fire on a timer](../how-to/concurrency/use-timers.html#fire-on-a-timer) |

## Files and the system

| In .NET | Here | More |
|---|---|---|
| `File.ReadAllText`, `WriteAllText`, `ReadAllLines`, `Exists` | The same. There are also `Try...` forms that return `false` instead of throwing | [A whole file](../how-to/system/read-and-write-files.html#a-whole-file-at-once) |
| `File.OpenRead`, `File.Create` | The same with a `string` path. With a span as the path you get the library's own `File` type | [An open file](../how-to/system/read-large-files.html) |
| `FileInfo`, `DirectoryInfo` | The basic information about a file, `Refresh` and `Delete` | [Look at a file](../how-to/system/copy-move-and-delete-files.html) |
| `Directory.CreateDirectory`, `Delete`, `Move` | The same with a `string` path. With a span as the path they return a `FileError` instead of throwing | [Create directories](../how-to/system/work-with-paths-and-directories.html#create-and-delete-directories) |
| `EnumerateFiles`, `EnumerateDirectories`, `GetFiles`, `GetDirectories` | The same, but for one directory only, not its subdirectories | [List a directory](../how-to/system/work-with-paths-and-directories.html#list-a-directory) |
| `Path.GetFileName`, `GetExtension`, `GetDirectoryName`, `GetPathRoot` | The same, for strings and spans | [Parts of a path](../how-to/system/work-with-paths-and-directories.html#the-parts-of-a-path) |
| `Path.Combine`, `Join`, `GetFullPath`, `GetRelativePath`, `GetTempPath` | The same, but `Combine` and `Join` take at most three parts | [Join paths](../how-to/system/work-with-paths-and-directories.html#join-and-tidy-paths) |
| `Stream`, `FileStream`, `MemoryStream`, `StreamReader` | The same | [Use streams](../how-to/system/use-streams.html) |
| `Process.Start` | The same as in .NET 11 | [Start programs](../how-to/system/start-programs.html) |
| `Environment.GetEnvironmentVariable`, `Exit` | The same | [The environment](../how-to/system/use-the-environment.html) |
| `DateTime`, `DateTimeOffset`, `TimeZoneInfo` | The same. The only named time zones are UTC and the computer's own | [Dates and times](../how-to/system/work-with-dates-and-times.html) |
| `Stopwatch` | The same | [Measure time](../how-to/system/measure-time.html) |
| `new Random()`, `Random.Shared` | The same | [Roll dice](../how-to/system/use-random-numbers.html#roll-dice) |
| `Guid.NewGuid` | The same, on targets that have a source of random numbers | [Unique identifiers](../how-to/network/use-cryptography.html#unique-identifiers) |

## Network and the web

| In .NET | Here | More |
|---|---|---|
| `TcpClient`, `TcpListener`, `Socket`, `Dns` | The same. While a call waits, other tasks can run | [Use network sockets](../how-to/network/use-the-network.html) |
| `Uri`, `UriBuilder` | Most of it, in a newer build than SDK 0.27.0 | [What is different](../concepts/what-works.html#same-types) |
| ASP.NET Core Minimal APIs | The package `ZeroCSharp.HttpServer`. You write the routes yourself and list the types you send as JSON | [Serve an HTTP API](../how-to/network/serve-http.html) |
| Cookie and bearer authentication | The package `ZeroCSharp.Authentication`. Sessions kept in memory, a check of tokens that you write, and rules per route | [Protect routes](../how-to/network/protect-routes.html) |
| `Results.ServerSentEvents` | The package `ZeroCSharp.HttpServer`. Sends strings or `SseItem<string>` values | [Server-sent events](../how-to/network/send-server-sent-events.html) |
| `ClientWebSocket` | The package `ZeroCSharp.Http`. `ws://` and `wss://`, with the address as a string | [Connect to a WebSocket](../how-to/network/connect-to-a-websocket.html) |
| `HttpClient` | The package `ZeroCSharp.Http`. HTTP/1.1. On a web page it uses the browser's `fetch` | [Send HTTP requests](../how-to/network/use-httpclient.html) |
| `System.IO.Compression` | The package `ZeroCSharp.Compression`. DEFLATE, gzip, zlib and classic ZIP | [Compress data](../how-to/libraries/compress-data.html) |
| `Microsoft.Extensions.Configuration` | The package `ZeroCSharp.Configuration`. Startup settings from memory, JSON, the environment and arguments | [Configuration](../how-to/libraries/configuration.html) |
| `Microsoft.Extensions.DependencyInjection` | The package `ZeroCSharp.DependencyInjection`. Singleton, scoped and transient services with the same names. No open generics or keyed services | [Dependency injection](../how-to/libraries/dependency-injection.html) |
| `Microsoft.Extensions.Logging` | The package `ZeroCSharp.Logging`. Its own API: one line of JSON per message, with typed fields and log levels | [Structured logging](../how-to/libraries/structured-logging.html) |
| `Microsoft.Extensions.Caching.Memory` | The package `ZeroCSharp.MemoryCache`. Expiration, size limits and eviction | [Cache values](../how-to/libraries/cache-values.html) |
| `SHA256.HashData`, `HMACSHA256.HashData`, `AesGcm`, `RandomNumberGenerator` | The same | [Use cryptography](../how-to/network/use-cryptography.html) |
| Blazor WebAssembly | A WebAssembly module that the page calls, some tens of kilobytes | [Make web components](../how-to/web/make-web-components.html) |
| WinForms, WPF, MAUI | Nothing similar. The SDL 3 library can open a window to draw in | [Make a game window](../how-to/platforms/make-a-game-window.html) |

## Building and native code

| In .NET | Here | More |
|---|---|---|
| `System.Reflection`, `Activator.CreateInstance` | `Zero.Reflection` for types that you choose, or code generated during the build | [Use reflection](../how-to/libraries/use-reflection.html), [Generate code](../how-to/libraries/generate-code-at-build-time.html) |
| NuGet packages | Packages made for zero mode. Their target framework is `zero03` | [Create a library](../how-to/libraries/create-a-library.html) |
| `[DllImport]`, `[LibraryImport]` | The same, but nothing is converted for you. For text, you pass the address of its bytes | [Call C libraries](../how-to/platforms/call-c-libraries.html) |
| `[UnmanagedCallersOnly]`, `NativeLib=Shared` | The same | [Build a native library](../how-to/libraries/build-a-native-library.html) |
| `Avx2.IsSupported` while the program runs | Fixed when you build, with the setting `ZeroInstructionSet` | [Use SIMD](../how-to/speed/use-simd.html) |

## What doesn't compile

<a id="what-no-longer-compiles"></a>

Apart from types that aren't here, two kinds of .NET code don't compile.

**.NET's reflection.** `typeof(Person).GetProperties()` is an error, because the program doesn't keep the
information. For types that you choose when you build, use
[`Zero.Reflection`](../how-to/libraries/use-reflection.html). Code that creates new code while it runs
(`System.Reflection.Emit`), and C#'s `dynamic`, have no replacement of that kind. Write the calls yourself, or let a
[source generator](../how-to/libraries/generate-code-at-build-time.html) write them during the build.

**C# code in an `unsafe` block or method, written with the older rules.** Zero mode uses C#'s new memory safety
rules. With them, `unsafe` marks the one line that uses a pointer, and a method can require its callers to write
`unsafe` too. Older code then gives the errors CS9389, CS9377, CS9360 or CS9362.
[The memory safety rules](../concepts/safety-rules.html#errors-from-classic-unsafe-code) explains each of them and
what to write instead.

<a id="things-that-compile-but-behave-differently"></a>

## What compiles but behaves differently

Some code compiles and then does something else than on .NET. The three cases you are most likely to meet:

- An exception that leaves the body of a `Parallel.For` ends the program, even with a `try` around the loop.
- Objects on the heap, the memory for ordinary objects, stay there until the program ends.
- Strings are sorted by character code, so `"Banana"` comes before `"apple"`, until you choose a culture.

[What behaves differently](what-behaves-differently.html) explains these and all the others.

## Next

- [Check compatibility](check-compatibility.html) finds these places in your own project.
- [Port a .NET program](port-a-dotnet-program.html) shows a port from beginning to end.
- [Limits](../concepts/limits.html) lists everything that zero mode can't do.
