---
title: What to use instead
index: 4
---

# What to use instead

The language is the one you know, and most of the library you reach for is here under its .NET name.
This page is a map: for each thing you'd use in .NET, what to use here, and the page that explains
it. "The same" means the .NET code compiles and gives .NET's results. It still allocates as it does
on .NET, and ordinary heap objects stay until exit. For a loop, start with
[checked temporary scopes](../how-to/memory/temporary-scopes.html).
[Your first port](first-port.html) shows a more complex case.

After the map come the things that compile as in .NET but behave differently, and what no longer
compiles.

## Console and text

| In .NET | Here | More |
|---|---|---|
| `Console.Write`, `Console.WriteLine` | The same | [Format text](../how-to/text/format-text.html) |
| `Console.Out`, `Console.Error` | The same; no colors or cursor | [Write to stderr](../how-to/text/format-text.html#write-to-stderr-console.error) |
| `Console.ReadLine` | The same; `In.ReadLine(buffer)` in a loop | [Read input](../how-to/text/read-input.html) |
| `Console.ReadKey`, `KeyAvailable` | The same, on every target | [Read keys](../how-to/text/read-input.html#read-keys-one-at-a-time) |
| `int.Parse`, `double.TryParse` | The same | [Parse numbers](../how-to/text/read-input.html#parse-numbers) |
| `$"..."`, `string.Format` | The same; `Str.Format(arena, $"...")` in a loop | [Format text](../how-to/text/format-text.html#nets-format-strings-tostring-string.format-and-tryformat) |
| `StringBuilder` | The same; `StrBuilder` in an arena | [Append to a builder](../how-to/text/format-text.html#append-to-a-builder-strbuilder.append) |
| `char.IsLetter`, `Encoding.UTF8` | The same | [Characters and encodings](../concepts/strings.html#characters-and-encodings) |
| `CultureInfo`, `string.Compare` | The same, with built-in cultures | [Cultures](../concepts/strings.html#cultures) |
| `decimal`, `Math.Round` | The same | [Round a value](../how-to/text/format-text.html#round-a-value-math.round-and-decimal.round) |
| `Regex` | `Regex.Create(arena, pattern)`; no backreferences or lookaround | [Match patterns](../how-to/text/match-patterns.html) |
| `Utf8JsonReader`, `Utf8JsonWriter`, `JsonDocument`, `JsonNode` | The same | [Read and write JSON](../how-to/text/read-and-write-json.html) |
| `JsonSerializer` | The same, with a `[JsonSerializable]` context | [Serialize JSON](../how-to/text/serialize-json.html) |
| `XmlReader`, `XmlWriter`, `XDocument`, `XmlDocument` | The same | [Read and write XML](../how-to/text/read-and-write-xml.html) |
| `XmlSerializer` | The same, written at build time | [Serialize XML](../how-to/text/serialize-xml.html) |

## Memory and collections

| In .NET | Here | More |
|---|---|---|
| The garbage collector | Ordinary `Main` for a single run, [temporary scopes](../how-to/memory/temporary-scopes.html) for repeated work, explicit arenas for custom lifetimes | [Memory without a GC](../concepts/memory.html) |
| `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>` | The same; or `ArenaList<T>`, `Dict`, `RefList<T>` in an arena | [Choose a collection](../how-to/memory/choose-a-collection.html) |
| `PriorityQueue<TElement, TPriority>` | `ArenaPriorityQueue` | [Queues and priorities](../how-to/memory/choose-a-collection.html#queues-stacks-and-priorities) |
| `LinkedList<T>` | `ArenaLinkedList<T>` | [A linked list](../how-to/memory/remove-items-one-by-one.html#a-linked-list-you-can-remove-from) |
| LINQ (`System.Linq`) | The same (from SDK 0.22.0 on); it allocates, so in a hot loop `AsQuery()` (`lib/Seq.cs`) | [Query data](../how-to/memory/query-data.html) |
| `GC.GetTotalAllocatedBytes` | The same: bytes allocated outside arenas | [Check a loop](../how-to/memory/query-data.html#check-that-a-loop-allocates-nothing) |
| A memory profiler | `ZeroAllocationReport` | [Objects that pile up on the heap](../how-to/memory/find-memory-leaks.html#objects-that-pile-up-on-the-heap) |
| `NativeMemory`, `Marshal.AllocHGlobal` | `NativeMemory` | [Free memory yourself](../how-to/memory/free-memory-yourself.html) |
| `Lazy<T>` | The same | [Recover from errors](../how-to/errors/recover-from-errors.html) |
| A test that a method doesn't allocate | `[NoAlloc]`: the build warns (ZERO027) | [Check that a method never allocates or waits](../how-to/memory/check-a-method-never-allocates.html) |

## Errors

| In .NET | Here | More |
|---|---|---|
| `try`/`catch` | `Catch.Run`, which returns the exception | [Recover from errors](../how-to/errors/recover-from-errors.html) |
| `finally`, `using` | The same, but a `throw` skips them | [Nothing runs on the way back](../how-to/errors/recover-from-errors.html#nothing-runs-on-the-way-back) |
| An exception for an expected failure | A `Try` method or a union | [Limits](../concepts/limits.html) |
| `Debug.Assert` | The same | [Limits](../concepts/limits.html) |
| `Contract.Requires`, `Contract.Ensures` | The same, checked by DotNetProve through [`scripts/prove/check.sh`](../how-to/errors/prove-with-contracts.html#run-it) | [`Contracts.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/zerocore/System/Contracts.cs) |

## Concurrency

| In .NET | Here | More |
|---|---|---|
| `Task`, `async`/`await`, `Task.Run`, `Task.Delay` | The same, on fibers in one thread | [Use async and await](../how-to/concurrency/use-async-and-await.html) |
| `new Thread(...)` | No `Thread`; `Task.RunOnThread` | [Another thread](../how-to/concurrency/run-in-parallel.html#run-a-blocking-call-on-another-thread) |
| `Thread.Sleep` | `Fiber.Sleep`, or `await Task.Delay` | [Sleep](../how-to/concurrency/use-fibers.html#sleep) |
| `Parallel.For`, `ForEach`, `Invoke` | The same, plus `Parallel.For(from, to, state, body)` | [Run in parallel](../how-to/concurrency/run-in-parallel.html) |
| `lock`, `Interlocked`, `Monitor`, `SemaphoreSlim` | The same | [Lock shared data](../how-to/concurrency/run-in-parallel.html#lock-shared-data) |
| `System.Threading.Channels` | Bounded and unbounded channels on one thread | [Channels](../how-to/concurrency/use-async-and-await.html#await-a-channel) |
| `CancellationToken`, `TimeProvider` | The same | [Cancel](../how-to/concurrency/use-async-and-await.html#cancel) |
| `System.Threading.Timer`, `PeriodicTimer` | The same | [Fire on a timer](../how-to/concurrency/use-async-and-await.html#fire-on-a-timer) |

## Files and the system

| In .NET | Here | More |
|---|---|---|
| `File.ReadAllText`, `WriteAllText`, `ReadAllLines`, `Exists` | The same; also `Try` forms that return `false` | [A whole file](../how-to/system/read-and-write-files.html#a-whole-file-at-once) |
| `File.OpenRead`, `File.Create` | Return a `FileStream` for string paths, a `File` handle for spans | [An open file](../how-to/system/read-and-write-files.html#an-open-file) |
| `FileInfo`, `DirectoryInfo` | Basic metadata, `Refresh` and `Delete` | [Look at a file](../how-to/system/read-and-write-files.html#copy-move-and-look-at-a-file) |
| `Directory.CreateDirectory`, `Delete`, `Move` | String overloads throw, span overloads return a `FileError` | [Create directories](../how-to/system/work-with-paths-and-directories.html#create-and-delete-directories) |
| `EnumerateFiles`, `EnumerateDirectories`, `GetFiles`, `GetDirectories` | One directory at a time | [List a directory](../how-to/system/work-with-paths-and-directories.html#list-a-directory) |
| `Path.GetFileName`, `GetExtension`, `GetDirectoryName`, `GetPathRoot` | Strings or spans, as in .NET | [Parts of a path](../how-to/system/work-with-paths-and-directories.html#the-parts-of-a-path) |
| `Path.Combine`, `Join`, `GetFullPath`, `GetRelativePath`, `GetTempPath` | `Combine` and `Join` take two or three parts | [Join paths](../how-to/system/work-with-paths-and-directories.html#join-and-tidy-paths) |
| `Stream`, `FileStream`, `MemoryStream`, `StreamReader` | The same | [Use streams](../how-to/system/use-streams.html) |
| `Process.Start` | The same, .NET 11's API | [Start programs](../how-to/system/start-programs.html) |
| `Environment.GetEnvironmentVariable`, `Exit` | The same | [The environment](../how-to/system/use-the-environment.html) |
| `DateTime`, `DateTimeOffset`, `TimeZoneInfo` | The same; no time zone database | [Dates and times](../how-to/system/work-with-dates-and-times.html) |
| `Stopwatch` | The same | [Measure time](../how-to/system/work-with-dates-and-times.html#measure-how-long-something-takes) |
| `new Random()`, `Random.Shared` | The same | [Roll dice](../how-to/system/use-random-numbers.html#roll-dice) |
| `Guid.NewGuid` | The same, where there is a random source | [Unique identifiers](../how-to/network/use-cryptography.html#unique-identifiers) |

## Network and the web

| In .NET | Here | More |
|---|---|---|
| `TcpClient`, `TcpListener`, `Socket`, `Dns` | The same, on fibers | [Use the network](../how-to/network/use-the-network.html) |
| ASP.NET Core Minimal APIs | [ZeroCSharp.HttpServer](../how-to/network/serve-http.html) | Native HTTP listener with explicit routes and JSON metadata |
| Cookie and bearer authentication | [ZeroCSharp.Authentication](../how-to/network/serve-http.html#protect-a-route) | In-memory sessions, application token validation and route policies |
| `Results.ServerSentEvents` | [ZeroCSharp.HttpServer](../how-to/network/serve-http.html#stream-server-sent-events) | Stream strings or `SseItem<string>` values over HTTP |
| `ClientWebSocket` | [ZeroCSharp.Http](../how-to/libraries/optional-libraries.html#connect-to-a-websocket) | Native WebSockets with a string URL for `ws://` or `wss://` |
| `HttpClient` | [ZeroCSharp.Http](../how-to/libraries/optional-libraries.html#http-and-https) | HTTP/1.1 over sockets or Fetch on a web page |
| `System.IO.Compression` | [ZeroCSharp.Compression](../how-to/libraries/optional-libraries.html#compression-and-zip-files) | DEFLATE, gzip, zlib and classic ZIP |
| `Microsoft.Extensions.Configuration` | [ZeroCSharp.Configuration](../how-to/libraries/configuration.html) | Startup settings from memory, JSON, the environment and arguments |
| `Microsoft.Extensions.Logging` | [ZeroCSharp.Logging](../how-to/libraries/structured-logging.html) | A separate API for JSON Lines with typed fields and level filtering |
| `Microsoft.Extensions.Caching.Memory` | [ZeroCSharp.MemoryCache](../how-to/libraries/optional-libraries.html#cache-values) | Expiration, size limits and eviction |
| `SHA256.HashData`, `HMACSHA256.HashData`, `AesGcm`, `RandomNumberGenerator` | The same | [Use cryptography](../how-to/network/use-cryptography.html) |
| Blazor WebAssembly | A module the page calls, tens of KB | [Make web components](../how-to/web/make-web-components.html) |
| WinForms, WPF, MAUI | None; SDL 3 for a window | [Make a game window](../how-to/platforms/make-a-game-window.html) |

## Building and native code

| In .NET | Here | More |
|---|---|---|
| `System.Reflection`, `Activator.CreateInstance` | `Zero.Reflection` for selected types, or source generators | [Use reflection](../how-to/libraries/use-reflection.html), [Generate code](../how-to/libraries/generate-code-at-build-time.html) |
| NuGet packages | Zero libraries for `zero03` | [Create a library](../how-to/libraries/create-a-library.html) |
| `[DllImport]`, `[LibraryImport]` | The same, without marshalling | [Call C libraries](../how-to/platforms/call-c-libraries.html) |
| `[UnmanagedCallersOnly]`, `NativeLib=Shared` | The same | [Build a native library](../how-to/libraries/build-a-native-library.html) |
| `Avx2.IsSupported` at run time | Decided when building (`ZeroInstructionSet`) | [Use SIMD](../how-to/speed/use-simd.html) |

## Things that compile but behave differently

- **A `catch` block never runs.** A `throw` ends the program unless a `Catch.Run` is waiting, and
  skips the `finally` blocks and `using` disposals on its way
  ([Recover from errors](../how-to/errors/recover-from-errors.html)).
- **Nothing made with `new` is freed**: objects, boxed values, strings built with `+`, closures.
  Only an object scope frees them ([Your first port](first-port.html#step-2-free-each-round)).
- **A Debug build may print `leak:` and `growth:` lines** on standard error, for arenas and scopes
  lost again and again ([Find leaks](../how-to/memory/find-memory-leaks.html#read-the-exit-report)).
- **Strings sort by character code until you pick a culture**: `"Banana"` before `"apple"`, as
  .NET with `InvariantGlobalization` ([Cultures](../concepts/strings.html#cultures)).
- **`HashCode` is the same on every run**: zero mode has nothing random at startup to seed it.
- **A struct that overrides only `Equals(object)` allocates on every comparison.** Implement
  `IEquatable<T>` ([Limits](../concepts/limits.html)).
- **A `Type` has no name.** `typeof` and `GetType()` compare types; a class without its own
  `ToString` prints `object`.
- **Generic variance in casts** can stop the program. Pass a `List<string>` directly where
  `IEnumerable<object>` is expected. On the C64, Commander X16 and Uno R4, first
  [enable variant dispatch](../concepts/what-works.html#casts-and-variance) or use `names.Cast<object>()`.
- **`Avx2.IsSupported` is a constant**, `true` only when the build names the instruction set.
- **`[ModuleInitializer]` doesn't run** on the C64, the Commander X16, the microcontrollers or in a
  native library.
- **`Environment.NewLine` is `"\n"`** on every target, Windows included.
- **A `throw` inside `Parallel.For`'s body ends the program**, even inside a `Catch.Run`, unless the
  body has a `Catch.Run` of its own ([Run in parallel](../how-to/concurrency/run-in-parallel.html)).

[Limits](../concepts/limits.html) has the full list and the known issues.

## What no longer compiles

- **Classic `unsafe` code.** Code here is built with C#'s updated memory safety rules: `unsafe`
  marks the line that uses a pointer, and a member's callers opt in. Classic C# meets CS9389,
  CS9377, CS9360 and CS9362; [the memory safety
  rules](../concepts/safety-rules.html#errors-from-classic-unsafe-code) say what each means and what
  to write instead.
- **.NET reflection.** For properties, methods and constructors on known types, see
  [Zero.Reflection](../how-to/libraries/use-reflection.html). Replace `Emit` and `dynamic` with
  explicit calls or a [source generator](../how-to/libraries/generate-code-at-build-time.html).

## Next

- [Your first port](first-port.html): a small program moved in three steps.
- [Port a .NET program](port-a-dotnet-program.html) you already have, one component at a time.
- [Your first program](../get-started/install-with-dotnet.html), if you haven't: `dotnet new zero`
  and `dotnet build`.
- [Zero mode](../concepts/zero-mode.html) explains what replaced the runtime.
