---
title: What to use instead
index: 6
---

# What to use instead

You used a type or a method on .NET, and you want to know what to write in
[zero mode](../get-started/zero-mode.html). Find it in the first column. The second column says what to use here, and
the third links to a page with examples. Your browser's search (Ctrl-F, or Cmd-F on a Mac) is the fastest way
through the tables.

**"The same"** means that the .NET code compiles and gives .NET's results. One thing is still different: nothing
collects garbage, so an object that such a call creates stays in memory until the program ends. In a loop that
runs for a long time, put the work in a [temporary scope](../memory/temporary/temporary-scopes.html).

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
| `Console.Write`, `Console.WriteLine` | The same | [Format text](../guides/text/format-text.html) |
| `Console.Out`, `Console.Error` | The same. There are no colors and no cursor positions | [Write to stderr](../guides/text/format-text.html#write-errors-to-stderr) |
| `Console.ReadLine` | The same. In a loop, `In.ReadLine(buffer)`, which creates no string | [Read input](../guides/text/read-input.html) |
| `Console.ReadKey`, `KeyAvailable` | The same, on every target | [Read keys](../guides/text/read-input.html#read-keys-one-at-a-time) |
| `int.Parse`, `double.TryParse` | The same | [Parse numbers](../guides/text/parse-numbers.html) |
| `$"..."`, `string.Format` | The same. In C#, `Console.WriteLine($"...")` prints without creating a string | [Format text](../guides/text/format-text.html#nets-format-strings-tostring-string.format-and-tryformat) |
| `StringBuilder` | The same. Use one builder again instead of making new ones | [Build a string](../guides/text/build-strings.html) |
| `char.IsLetter`, `Encoding.UTF8` | The same | [Characters and encodings](../guides/text/compare-text.html#characters-and-encodings) |
| `CultureInfo`, `string.Compare` | The same, with about 80 cultures. The program starts with the invariant culture, not the system's | [Cultures](../guides/text/compare-text.html#set-the-culture) |
| `decimal`, `Math.Round` | The same | [Round a value](../guides/text/parse-numbers.html#round-numbers) |
| `BigInteger`, `INumber<T>` | Most of it, in a newer build than SDK 0.27.0 | [What is different](what-works.html#same-types) |
| `Color.Green.ToString()`, `Enum.Parse`, `Enum.GetValues` | The generic methods, such as `Enum.Parse<Color>(text)`, in a newer build than SDK 0.27.0. Not on the smallest targets | [What is different](what-works.html#same-types) |
| `new Regex(...)` | `Regex.Create(arena, ...)`, with .NET's pattern syntax but no backreferences or lookaround | [Match patterns](../guides/text/match-patterns.html) |
| `Utf8JsonReader`, `Utf8JsonWriter`, `JsonDocument`, `JsonNode` | The same | [Read and write JSON piece by piece](../guides/formats/read-and-write-json.html) |
| `JsonSerializer` | The same, if you list your types in a `[JsonSerializable]` context, which the build turns into code | [Serialize JSON](../guides/formats/serialize-json.html) |
| `XmlReader`, `XmlWriter`, `XDocument`, `XmlDocument` | The same | [Read and write XML piece by piece](../guides/formats/read-and-write-xml.html) |
| `XmlSerializer` | The same. Its code is generated during the build | [Serialize XML](../guides/formats/serialize-xml.html) |

## Memory and collections

| In .NET | Here | More |
|---|---|---|
| The garbage collector | Nothing, for a program that runs once and ends. A [temporary scope](../memory/temporary/temporary-scopes.html) for work that repeats | [Memory without a GC](../memory/index.html) |
| `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>` | The same. In a loop, use one collection again, or make it inside a temporary scope | [Choose a collection](../memory/collections/choose-a-collection.html) |
| `PriorityQueue<TElement, TPriority>` | Almost the same, in a newer build than SDK 0.27.0: there is no `Remove`. To keep the items in an arena, `ArenaPriorityQueue` | [Queues and priorities](../memory/collections/use-arena-collections.html#take-items-from-a-queue-a-stack-or-a-priority-queue) |
| `LinkedList<T>` | The same, in a newer build than SDK 0.27.0. To keep the items in an arena, `ArenaLinkedList` | [A linked list](../memory/collections/link-and-remove-items.html#use-a-linked-list) |
| `SortedDictionary`, `SortedSet<T>`, and the immutable, frozen and concurrent collections | Almost the same, in a newer build than SDK 0.27.0 | [What is different](what-works.html#same-types) |
| LINQ (`System.Linq`) | The same, from SDK 0.22.0 on. It creates objects, so in a loop that runs often, start the query with `AsQuery()`, which creates none | [Query data](../memory/collections/query-data.html) |
| `GC.GetTotalAllocatedBytes` | The same call. It counts the bytes of ordinary objects, not those in a temporary scope | [Check a loop](../memory/collections/query-data.html#check-that-a-loop-allocates-nothing) |
| A memory profiler | A report at the end of the program, turned on with `-p:ZeroAllocationReport=true` | [Objects that pile up on the heap](../memory/checks/find-memory-leaks.html#find-what-fills-the-heap) |
| `NativeMemory`, `Marshal.AllocHGlobal` | `NativeMemory` | [Free memory yourself](../memory/collections/free-memory-yourself.html) |
| `Lazy<T>` | The same | [Recover from errors](../errors/recover-from-errors.html) |
| A test that a method creates no objects | The attribute `[NoAlloc]` on the method. The build warns with `ZERO027` if it does | [Check that a method never allocates or waits](../memory/checks/check-a-method-never-allocates.html) |

## Errors

| In .NET | Here | More |
|---|---|---|
| `try`/`catch` | The same, or `Catch.Run` for an exception as a value | [Recover from errors](../errors/recover-from-errors.html) |
| `catch (...) when (...)` | Test the condition inside the handler | [What the build refuses](../errors/recover-from-errors.html#what-the-build-refuses) |
| `finally`, `using` | The same | [Clean up after an error](../errors/clean-up-after-an-error.html) |
| An exception for a failure you expect | A `Try...` method that returns `false`, or a union (F# `Result`) | [Unions](what-works.html#unions) |
| `Debug.Assert` | The same | [Debug.Assert](what-works.html#caller-information-and-debug.assert) |
| `Contract.Requires`, `Contract.Ensures` | The same. A separate tool, DotNetProve, can check them without running the program | [State and prove contracts](../errors/prove/prove-with-contracts.html) |

## Concurrency

| In .NET | Here | More |
|---|---|---|
| `Task`, `async`/`await`, `Task.Run`, `Task.Delay` | The same. All tasks share one thread and take turns while they wait | [Use async and await](../guides/concurrency/use-async-and-await.html) |
| `new Thread(...)` | `Task.RunOnThread(...)`. There is no `Thread` class | [Another thread](../guides/concurrency/use-threads.html#run-a-blocking-call-on-another-thread) |
| `Thread.Sleep` | `await Task.Delay(...)`, or `Fiber.Sleep(...)` outside an async method | [Sleep](../guides/concurrency/use-fibers.html#sleep) |
| `Parallel.For`, `ForEach`, `Invoke` | The same. One more form, `Parallel.For(from, to, state, body)`, passes data to the body | [Run in parallel](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor) |
| `lock`, `Interlocked`, `Monitor`, `SemaphoreSlim` | The same | [Lock shared data](../guides/concurrency/protect-shared-data.html#lock-shared-data) |
| `System.Threading.Channels` | The same, with and without a size limit, but only between tasks of one thread | [Channels](../guides/concurrency/use-channels.html#await-a-channel) |
| `CancellationToken`, `TimeProvider` | The same | [Cancel](../guides/concurrency/cancel-work-and-set-timeouts.html#cancel) |
| `System.Threading.Timer`, `PeriodicTimer` | The same | [Fire on a timer](../guides/concurrency/use-timers.html#fire-on-a-timer) |

## Files and the system

| In .NET | Here | More |
|---|---|---|
| `File.ReadAllText`, `WriteAllText`, `ReadAllLines`, `Exists` | The same. There are also `Try...` forms that return `false` instead of throwing | [A whole file](../guides/system/read-and-write-files.html#a-whole-file-at-once) |
| `File.OpenRead`, `File.Create` | The same with a `string` path. With a span as the path you get the library's own `File` type | [An open file](../guides/system/read-large-files.html#read-a-large-file-in-pieces) |
| `FileInfo`, `DirectoryInfo` | The basic information about a file, `Refresh` and `Delete` | [Look at a file](../guides/system/read-and-write-files.html#copy-move-and-delete-files) |
| `Directory.CreateDirectory`, `Delete`, `Move` | The same with a `string` path. With a span as the path they return a `FileError` instead of throwing | [Create directories](../guides/system/work-with-paths-and-directories.html#create-and-delete-directories) |
| `EnumerateFiles`, `EnumerateDirectories`, `GetFiles`, `GetDirectories` | The same, but for one directory only, not its subdirectories | [List a directory](../guides/system/work-with-paths-and-directories.html#list-a-directory) |
| `Path.GetFileName`, `GetExtension`, `GetDirectoryName`, `GetPathRoot` | The same, for strings and spans | [Parts of a path](../guides/system/work-with-paths-and-directories.html#the-parts-of-a-path) |
| `Path.Combine`, `Join`, `GetFullPath`, `GetRelativePath`, `GetTempPath` | The same, but `Combine` and `Join` take at most three parts | [Join paths](../guides/system/work-with-paths-and-directories.html#join-and-tidy-paths) |
| `Stream`, `FileStream`, `MemoryStream`, `StreamReader` | The same | [Use streams](../guides/system/use-streams.html) |
| `Process.Start` | The same as in .NET 11 | [Start programs](../guides/system/start-programs.html) |
| `Environment.GetEnvironmentVariable`, `Exit` | The same | [The environment](../guides/system/use-the-environment.html) |
| `DateTime`, `DateTimeOffset`, `TimeZoneInfo` | The same. The only named time zones are UTC and the computer's own | [Dates and times](../guides/system/work-with-dates-and-times.html) |
| `Stopwatch` | The same | [Measure time](../guides/system/work-with-dates-and-times.html#measure-how-long-something-takes) |
| `new Random()`, `Random.Shared` | The same | [Roll dice](../guides/system/use-random-numbers.html#roll-dice) |
| `Guid.NewGuid` | The same, on targets that have a source of random numbers | [Unique identifiers](../guides/network/use-cryptography.html#unique-identifiers) |

## Network and the web

| In .NET | Here | More |
|---|---|---|
| `TcpClient`, `TcpListener`, `Socket`, `Dns` | The same. While a call waits, other tasks can run | [Use network sockets](../guides/network/use-the-network.html) |
| `Uri`, `UriBuilder` | Most of it, in a newer build than SDK 0.27.0 | [What is different](what-works.html#same-types) |
| ASP.NET Core Minimal APIs | The package `ZeroCSharp.HttpServer`. You write the routes yourself and list the types you send as JSON | [Serve an HTTP API](../guides/network/serve-http.html) |
| Cookie and bearer authentication | The package `ZeroCSharp.Authentication`. Sessions kept in memory, a check of tokens that you write, and rules per route | [Protect routes](../guides/network/protect-routes.html#sign-users-in-and-protect-routes) |
| `Results.ServerSentEvents` | The package `ZeroCSharp.HttpServer`. Sends strings or `SseItem<string>` values | [Server-sent events](../guides/network/stream-http-bodies.html#send-server-sent-events) |
| `ClientWebSocket` | The package `ZeroCSharp.Http`. `ws://` and `wss://`, with the address as a string | [Connect to a WebSocket](../guides/network/use-websockets.html#connect-to-a-websocket) |
| `HttpClient` | The package `ZeroCSharp.Http`. HTTP/1.1. On a web page it uses the browser's `fetch` | [Send HTTP requests](../guides/network/use-httpclient.html) |
| `System.IO.Compression` | The package `ZeroCSharp.Compression`. DEFLATE, gzip, zlib and classic ZIP | [Compress data](../guides/packages/compress-data.html) |
| `Microsoft.Extensions.Configuration` | The package `ZeroCSharp.Configuration`. Startup settings from memory, JSON, the environment and arguments. From SDK 0.30.0, `Get<T>` and `Bind` fill a class | [Configuration](../guides/packages/configuration.html) |
| `Microsoft.Extensions.DependencyInjection` | The package `ZeroCSharp.DependencyInjection`. Singleton, scoped and transient services with the same names. Open generic types with SDK 0.29.0 or later. No keyed services | [Dependency injection](../guides/packages/dependency-injection.html) |
| `Microsoft.Extensions.Logging` | The package `ZeroCSharp.Extensions.Logging`, with SDK 0.29.0 or later, with the same names: `ILogger<T>`, `AddLogging`, levels from the settings, text or JSON on the console. A provider of your own needs a small change | [Log messages](../guides/packages/log-messages.html) |
| `Microsoft.Extensions.Options` | The package `ZeroCSharp.Extensions.Options`, from SDK 0.30.0, supports `IOptions<T>`, `IOptionsSnapshot<T>`, `IOptionsMonitor<T>`, `Configure`, `Validate`. A changed file isn't noticed | [Options](../guides/packages/options.html) |
| `Microsoft.Extensions.Caching.Memory` | The package `ZeroCSharp.MemoryCache`. Expiration, size limits and eviction | [Cache values](../guides/packages/cache-values.html) |
| `SHA256.HashData`, `HMACSHA256.HashData`, `AesGcm`, `RandomNumberGenerator` | The same | [Use cryptography](../guides/network/use-cryptography.html) |
| Blazor WebAssembly | A WebAssembly module that the page calls, some tens of kilobytes | [Make web components](../platforms/web/make-web-components.html) |
| WinForms, WPF, MAUI | Nothing similar. The SDL 3 library can open a window to draw in | [Make a game window](../guides/libraries/make-a-game-window.html) |

## Building and native code

| In .NET | Here | More |
|---|---|---|
| `System.Reflection`, `Activator.CreateInstance` | `Zero.Reflection` for types that you choose, or code generated during the build | [Use reflection](../guides/generated-code/use-reflection.html), [Generate code](../guides/generated-code/generate-code-at-build-time.html) |
| NuGet packages | Packages made for zero mode. Their target framework is `zero03` | [Create a library](../guides/libraries/create-a-library.html) |
| `[DllImport]`, `[LibraryImport]` | The same, but nothing is converted for you. For text, you pass the address of its bytes | [Call C libraries](../guides/libraries/call-c-libraries.html#call-c-libraries) |
| `[UnmanagedCallersOnly]`, `NativeLib=Shared` | The same | [Build a native library](../guides/libraries/build-a-native-library.html) |
| `Avx2.IsSupported` while the program runs | Fixed when you build, with the setting `ZeroInstructionSet` | [Use SIMD](../guides/speed/use-simd.html#use-simd) |

## What doesn't compile

<a id="what-no-longer-compiles"></a>

Apart from types that aren't here, two kinds of .NET code don't compile.

**.NET's reflection.** `typeof(Person).GetProperties()` is an error, because the program doesn't keep the
information. For types that you choose when you build, use
[`Zero.Reflection`](../guides/generated-code/use-reflection.html). Code that creates new code while it runs
(`System.Reflection.Emit`), and C#'s `dynamic`, have no replacement of that kind. Write the calls yourself, or let a
[source generator](../guides/generated-code/generate-code-at-build-time.html) write them during the build.

**C# code in an `unsafe` block or method, written with the older rules.** Zero mode uses C#'s new memory safety
rules. With them, `unsafe` marks the one line that uses a pointer, and a method can require its callers to write
`unsafe` too. Older code then gives the errors CS9389, CS9377, CS9360 or CS9362.
[The memory safety rules](../memory/safety-rules.html#errors-from-classic-unsafe-code) explains each of them and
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
- [Limits](limits.html) lists everything that zero mode can't do.
