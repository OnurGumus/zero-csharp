---
name: zero-csharp
description: 'Write, build and publish C# or F# programs with ZeroCSharp.Sdk ("zero mode": no .NET runtime, no GC, temporary scopes, async request handlers, arenas) for Linux, Windows, macOS, iOS simulator, Android, UEFI, WebAssembly, DOS, Commodore 64, Commander X16, Pico 2 / Uno R4 microcontrollers, Metal/CUDA GPUs or .NET itself. Use when a project uses `Sdk="ZeroCSharp.Sdk/..."`, targets `zero03`, sets `ZeroTarget`, `ZeroTargets` or `ZeroReflection`, or the user asks for a zero-mode / bflat / no-runtime C# or F# program, `dotnet new zero`, or a build for one of those platforms.'
---

# Zero-mode C# and F#

The language is ordinary C# 15 (preview) or F#. What's different is underneath: no runtime, no GC,
almost no BCL except what zerocore and `lib/` reimplement with .NET's names and results. This file
holds only the rules you can't get wrong and the commands. For everything else, **read the docs and
samples in the repository** (below) before writing code: don't guess an API from .NET memory.

## 1. Get the docs

The docs and samples are in the public repo `https://github.com/OnurGumus/zero-csharp`.

1. If the working directory (or a parent) is that repo (it has `zerocore/`, `lib/`, `docs/`), use it.
2. Otherwise use a shallow clone, made once and refreshed if older than a day. The snippet needs
   bash (on Windows, Git Bash or WSL):
   ```bash
   Z="$HOME/.cache/zero-csharp"; U=https://github.com/OnurGumus/zero-csharp
   if [ ! -d "$Z/.git" ]; then   # none yet, or a broken one: clone beside it, then rename
     mkdir -p "$(dirname "$Z")" && T=$(mktemp -d "$Z.XXXXXX") &&
     git clone -q --depth 1 "$U" "$T" &&
     if [ -d "$Z/.git" ]; then :           # another session got there first
     else rm -rf "$Z"; mv "$T" "$Z"; fi
     [ -n "$T" ] && rm -rf "$T" "$Z/$(basename "$T")"   # ours, wherever a race put it
   elif [ -z "$(find "$Z/.git/HEAD" "$Z/.git/FETCH_HEAD" -mmin -1440 2>/dev/null)" ]; then
     # A read-only copy: follow master even if it was rewritten.
     git -C "$Z" fetch -q --depth 1 origin master && git -C "$Z" reset -q --hard FETCH_HEAD ||
       echo "zero-csharp docs: refresh failed, $Z may be stale"
   fi
   [ -d "$Z/docs" ] || echo "zero-csharp docs: no copy in $Z, use the published pages"
   ```
   Without bash (PowerShell, cmd): `git clone --depth 1 <url> <dir>` the first time, and
   `git -C <dir> fetch --depth 1 origin master` then `git -C <dir> reset --hard FETCH_HEAD`
   after that. Check that `<dir>/docs` exists before going on.
3. Can't clone? Read the published pages: `https://onurgumus.github.io/zero-csharp/<dir>/<page>.html`
   (same paths as `docs/*.md`).

`master` can be ahead of the released package. Version numbers in the docs' project snippets and in
`sdk/version.props` may not be on nuget.org yet. Use the version `dotnet new` writes, or the newest
on nuget.org (`dotnet package search ZeroCSharp.Sdk --exact-match`). If a property, target or API
from the docs isn't in that version, tell the user it needs a newer SDK. Don't work around it.

## 2. Where to look

Find answers with `grep -rn` in `docs/`, `samples/` and `sdk/test/fixtures/`. Follow the
`<!-- sample: path region -->` marker above a C# or F# example to its complete source file.
`lib/` and `zerocore/` sources with their `///` comments are the API reference.

| Need | Read |
|---|---|
| Install, templates, choosing a target | `docs/get-started/install-with-dotnet.md`, `docs/how-to/platforms/build-for-another-target.md`, `docs/concepts/how-a-project-builds.md`; every MSBuild property: `docs/concepts/sdk-properties.md` |
| .NET habit → what to use here, a worked port, porting a big program | `docs/from-dotnet/` (`what-to-use-instead.md`, `first-port.md`, `port-a-dotnet-program.md`) |
| Repeated work in SDK projects, `Temporary.Open()`, F# `temporary { }`, ZERO035 or ZERO036 | Start with `docs/how-to/memory/temporary-scopes.md` and `sdk/test/fixtures/{cstemporary,fstemporary}/`. See `docs/how-to/errors/check-at-build-time.md` for refusals. |
| Requests across waits, registered children, F# `let!` in a loop, ZERO037 | Read the async sections in `docs/how-to/memory/temporary-scopes.md`, `lib/TemporaryAsync.cs` and `sdk/test/fixtures/{cstemporaryasync,fstemporaryasync}/`. |
| Explicit arenas, scratch space, custom lifetimes | `docs/concepts/memory.md`; `docs/how-to/memory/run-dotnet-code-in-an-arena.md`, `use-scratch-memory.md`, `free-memory-yourself.md`, `keep-a-string.md` |
| Ownership, moves, borrowed references and spans | `docs/how-to/memory/check-ownership.md`, `lib/Ownership.cs`, `scripts/prove/ownership/` |
| `unsafe`, `SAFETY:` comments, C# memory safety rules | `docs/concepts/safety-rules.md` |
| What's missing, known issues; what works | `docs/concepts/limits.md`, `docs/concepts/what-works.md` |
| Reflection, `ZeroReflection`, ZERO034, F# union cases | `docs/how-to/libraries/use-reflection.md`, `sdk/ZeroCSharp.Reflection/README.md`. For a fixed walk over a value, see `docs/how-to/libraries/walk-a-type-without-reflection.md`. |
| Strings, cultures, formatting, input | `docs/concepts/strings.md`, `docs/how-to/text/format-text.md`, `read-input.md`, `use-cultures-and-sort-text.md` |
| Collections, LINQ (`AsQuery()`), regex | `docs/how-to/memory/choose-a-collection.md`, `remove-items-one-by-one.md`, `query-data.md`, `docs/how-to/text/match-patterns.md` |
| Errors (`Catch.Run`, unions), null references | `docs/how-to/errors/recover-from-errors.md`, `catch-null-references.md` |
| Build warnings ZERO025/027/028, `[NoAlloc]`/`[NoLock]`, contracts and the Z3 prover | `docs/how-to/errors/check-at-build-time.md`, `prove-with-contracts.md` |
| Guard messages, debug checks, leak and allocation reports | `docs/how-to/memory/catch-arena-mistakes.md`, `docs/how-to/errors/debug-a-program.md` |
| Files, paths, streams, processes, env, args | `docs/how-to/system/read-and-write-files.md`, `work-with-paths-and-directories.md`, `use-streams.md`, `start-programs.md`, `use-the-environment.md` |
| JSON, XML (readers, documents, source-generated serializers) | `docs/how-to/text/read-and-write-json.md`, `use-json-documents.md`, `serialize-json.md`, `read-and-write-xml.md`, `serialize-xml.md` |
| Network, TLS, crypto | `docs/how-to/network/use-the-network.md`, `use-https.md`, `use-cryptography.md` |
| Which of threads, fibers or tasks; async/await, channels | `docs/how-to/concurrency/run-in-parallel.md`, `use-async-and-await.md`, `use-fibers.md` |
| Dates, clock, random | `docs/how-to/system/work-with-dates-and-times.md`, `use-random-numbers.md` |
| SIMD, tensors, GPU kernels | `docs/how-to/speed/use-simd.md`, `use-tensors.md`, `run-code-on-the-gpu.md` |
| Windows/games (SDL 3), C libraries | `docs/how-to/platforms/make-a-game-window.md`, `call-c-libraries.md` |
| Libraries, packages, native `.so/.dll/.dylib`, compile-time tables | `docs/how-to/libraries/create-a-library.md`, `build-a-native-library.md`, `build-tables-at-compile-time.md` |
| F# (printf, collections, CE builders, scopes, what's missing); task/async/MailboxProcessor | `docs/how-to/fsharp/write-fsharp.md`, `fsharp-async-and-agents.md` |
| One target in depth | `docs/concepts/targets.md` (the target table, Linux, Windows, macOS), then the target's page: `docs/how-to/platforms/build-for-{dotnet,uefi,microcontrollers,android-and-ios}.md` (+ `use-pico2-hardware.md`), `docs/how-to/retro/build-for-{c64,cx16,dos}.md` (+ `fit-in-50-kb.md`), `docs/how-to/web/build-for-webassembly.md`, `make-web-components.md` |
| A walk through one program | `docs/tutorial/` |
| `ZERO0nn` build error | `grep -rn ZERO0nn docs/ sdk/ZeroCSharp.Sdk/Sdk/` |

## 3. Rules to follow without looking them up

- **Start with ordinary `Main`.** In native Zero mode ordinary heap objects live until
  exit. Keep one-time configuration outside loops. There is no implicit reset.
- **Use one checked temporary scope per synchronous round** when the project's
  Zero SDK supports it. Put `using var scope = Temporary.Open();` inside a C#
  loop or helper. In F# use `temporary { ... }` or `use scope = Temporary.Open()`.
  Use the lexical `use` form when optimization is off. The native SDK refuses
  a retained builder closure with ZERO036 because it can allocate before Open.
  No `unsafe` or `[<Safety>]` is needed for those forms in a checked SDK build.
  Take a count before disposal. The F# builder copies out a returned string.
  A lexical `using` or `use` never copies a result automatically. Keep references
  out of caches, outer objects, queued work and other threads. Start tasks and
  fibers outside. Open a fresh scope inside a synchronous worker helper and
  close it before awaiting. Disposal never joins workers.
- **For a request that suspends**, check the SDK has the experimental
  `Temporary.AsyncHandler` and the native target supports fibers. Prepare one
  handler per concurrent request slot outside the loop. Use a static C# async
  method or a noncapturing F# task function with integer input and result.
  Consume `handler.RunAsync(id)` exactly once with `await` or `let!` on the
  owning thread before reuse. Keep `temporary { ... }` synchronous.
  The checked subset includes `Task.Yield()`, `Temporary.Delay(ms)` and
  static read-only integer completion gates. Use `await Temporary.Delay(10);`
  or `do! Temporary.Delay(10)` for a finite timer. Request cancellation
  waits for it to finish. The checker excludes `Task.Delay`, explicit
  callback registration, detached tasks, threads and fibers.
- **Register children with `group.Run(id)`** in a handler prepared with
  parent and child functions. Each child gets its own arena on the same
  scheduler thread. Keep child tasks inside the group. The parent waits for
  all children even on fault or cancellation. A stuck child holds the group open.
- **Check the F# caller as well.** A verified integer `for` or `while` loop in a
  native entry assembly with reflection off can reclaim its `let!` continuations
  each iteration. ZERO037 warns when a recognized request loop falls back to
  ordinary caller storage. Use `dotnet build -warnaserror:ZERO037` to reject it.
  Indirect calls can hide a request. Measure two batches after warm-up with
  normal pooling. Check heap bytes, `Temporary.AsyncHandler.ArenasCreated`,
  idle `RetainedCapacity` and each handler's `Outstanding` count. Run guard
  checks separately. Use `sdk/test/run.sh temporary_async temporary_vector`
  in the repository. Never infer bounded memory from task completion alone.
- **Read the native build diagnostic.** ZERO035 means a possible escape or late use.
  ZERO036 means unverified behavior. Move opaque calls such as logging outside
  the scope. Neither a .NET build nor direct bflat runs this SDK check.
  For a custom lifetime, explicit capacity or unsupported work, review all
  stores and use an explicit arena when justified. Direct native bflat scopes
  and manual `OpenObjectScope()` still need safety review. Give every C#
  `unsafe` block a `// SAFETY:` comment and F# unsafe calls a `[<Safety>]` reason.
- **Measure a long loop.** Reuse a buffer with `In.ReadLine(span)` or `TryFormat`
  when possible. Check peak memory on large inputs with `/usr/bin/time -l` on
  macOS or `/usr/bin/time -v` on Linux. Correct output alone can hide a leak.
- **Ownership checks** use the library's `[Owned]`, `[Borrowed]` and `[BorrowedMut]` attributes
  in builds after SDK 0.26.0. Use `[CheckOwnership]` on callers with unmarked signatures.
  A move leaves the storage in its original scope. Add `[NoEscape]` for scope lifetimes.
  The pinned DotNetProve 0.1.8 checks the explicit examples via
  `python3 scripts/prove/ownership/check.py`. For temporary scopes, use a prover
  build that supports them and matching Zero libraries. Check both widths and
  both F# optimization modes. Report skips as unresolved. The SDK lifetime
  pass does not establish ownership transfers.
- **`throw` ends the program.** `catch` and the `finally` blocks on the way out never run. Return
  outcomes as a C# 15 `union` or a status. Wrap code that throws by design (I/O) in `Catch.Run`,
  or `Catch.RunAsync` in async code, where C# `catch` doesn't run either.
- **Reflection is opt-in.** Zero mode lacks `System.Reflection` and `Type.Name`. For member
  lookup, check the project's SDK supports `ZeroReflection` (experimental, added after 0.26.0).
  Set `<ZeroReflection>Automatic</ZeroReflection>` in the executable and import `Zero.Reflection`.
  The SDK supplies the assembly. No `ZeroCSharp.Reflection` package is needed.
  Call `Reflect.GetProperties<Order>()` or another direct query on a closed reference type.
  For `value.GetType()` queries, include each exact run-time type via a direct query or
  `ReflectAttribute`. Test on a zero target because .NET can see types the native build missed.
  JSON and XML still use source generators (`[JsonSerializable]`, `new XmlSerializer(typeof(T))`).
- **No ordinary NuGet packages.** Only zero libraries packed for `zero03`, plus `[DllImport]`/
  `[LibraryImport]` to C, which is unmarshalled (numbers, pointers, enums, structs of them). Never
  set `TargetFramework` (ZERO001).
- **No `Thread`.** Use `Task`/`async` on fibers (one thread), `Task.RunOnThread` for a blocking call,
  and `Parallel.For` for CPU work. Arenas and `lib/` collections are single-thread: give each thread
  its own.
- **For explicit storage, consider arena collections** (`ArenaList<T>`, `Dict<K,V>`, `RefList`, `StrDict`, `RefDict`, made
  with `Create(arena)`) for anything rebuilt often, except on the C64 (below). `new ArenaList<int>()` is an uncreated list whose
  `Add` returns `false`. .NET's `List<T>`/`Dictionary` also work.
- **LINQ** is `lib/Seq.cs`: start from `.AsQuery()`.
- Structs used as keys implement `IEquatable<T>`. Runtime casts needing generic variance can abort.
  Implicit variant interface calls work by default except on C64, X16 and R4 (`ZeroVariantDispatch`).
  `IsSupported` is decided at build time (`ZeroInstructionSet`).
- **Pay for use**: on small targets (C64 has 50 KB for program, heap and stack) every feature costs.
  Read the target's page before using strings, formatting, cultures, `double` or collections there.
  On the C64, `build-for-c64.md`'s cost table is the most useful thing to read. `$"..."` passed to
  an API without an interpolated-string handler (e.g. `Console.Error.WriteLine($"...")`) goes
  through `String.Format`, about 30 KB. `Console.Write`/`WriteLine`, `Str.Format` and
  `StrBuilder.Append` have handlers and don't.
  - Arena collections aren't the default on the C64. Each time a `StrDict`/`Dict` grows it leaves
    its old table in the arena, and the arena's blocks have overhead. In a test, a `StrDict` word
    counter ran out of memory at about 120 distinct words, and plain arrays with a hand-written
    hash table held more. Measure capacity: feed growing inputs in VICE until it stops, and report
    the limit. Prefer fixed arrays sized from the heap you have.
- **One source, per-target code:** native targets have no `#if` of their own. Branch on build-time
  constants such as `Mos6502.IsSupported` (`System.Runtime.Intrinsics.Mos`, true on the C64 and X16),
  and the untaken branch isn't linked. `OperatingSystem.Is*` are run-time calls, and all return
  false on the C64 (`docs/concepts/limits.md`, `build-for-several-targets.md`).
- **Source shared with plain .NET:** every ZeroCSharp.Sdk build defines `ZERO`, and the .NET
  target adds `ZERO_DOTNET`; a `Microsoft.NET.Sdk` project defines neither, even when a package
  brings it lib (`ZeroCSharp.Dotnet`). `#if ZERO` = built with this SDK; `#if ZERO && !ZERO_DOTNET`
  = zero mode alone.
- **F#** follows the same rules with its own names: `Arena.Sprintf` for arena text and
  `arena frame { }` for an explicit object scope. `try ... with` catches inside `async`/`task` (they run on `Catch.Run`), but
  outside them it never catches, so use `Catch.result` there. `[<Safety>]` for unsafe calls,
  and each `printf` call site leaves heap memory each time it runs: 40 B with no values, about 100 B
  with up to three, 200 B with four, 600 B with eight (`write-fsharp.md`, "What printf leaves
  behind"). Use `Console.Write` in long loops, which leaves nothing. Arena sizes are `unativeint` (`4096un`).
  Read `write-fsharp.md` before writing F#.
- `dotnet build` is the judge. An editor can flag C# 15 features that the pinned compiler accepts.

## 4. Make, build, run, publish

Needs the .NET SDK **10.0.400+** (older → ZERO014). It builds on Linux x64/arm64, Windows x64 and
Apple Silicon Macs. On an Intel Mac everything works except linking a program.

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zero -o App            # C#;  -lang F# for F#
#   others: zerolib (library), zeropico (microcontroller), zerosdl (window/game),
#           zerogpu (Metal kernels), zerollama (language model)
cd App
dotnet build                      # bin/Debug/zero03/App, unoptimized, debuggable
dotnet run -- args
dotnet publish                    # Release, optimized and stripped, into the publish folder
dotnet build -p:ZeroTarget=<target>   # bin/<cfg>/zero03/<target>/...
```

| `ZeroTarget` | Output | Run with / notes |
|---|---|---|
| `linux-x64`, `linux-arm64`, `win-x64`, `osx-arm64` | native exe | cross-builds from any of the host OSes |
| `iossimulator-arm64` | console exe | `dotnet run` uses `xcrun simctl` (Mac + Xcode) |
| `android-arm64` | console exe | `dotnet run` copies via adb to `/data/local/tmp/zero` |
| `uefi-x64`, `uefi-arm64` | `.efi` | QEMU + OVMF, or a USB stick |
| `c64` | `.prg` (+ `.prg.elf`) | VICE (below); first build downloads compilers; on a Mac it needs `docker`; not from Linux arm64 (no llvm-mos build there) |
| `cx16` | `.prg` (+ `.BNK`) | `x16emu`; needs SDK 0.18.0+; not from Linux arm64 |
| `pico2`, `r4` | Pico 2: `.uf2` (copy to the board), `.elf`, `qemu/*.elf`; R4: QEMU only so far | `dotnet run` runs it in QEMU; first build downloads ~400 MB of tools; on a Mac Docker must run; start with `dotnet new zeropico` |
| `dotnet` | `bin/<cfg>/net11.0/App.dll`, framework-dependent | `dotnet bin/Debug/net11.0/App.dll`; .NET debugger, profilers; `docs/how-to/platforms/build-for-dotnet.md` |

- Several at once: `<ZeroTargets>linux-x64;win-x64;c64;dotnet</ZeroTargets>`
  (`docs/how-to/platforms/build-for-several-targets.md`). `dotnet build` builds them all, but `dotnet run`
  and `dotnet publish` take one target. Publish each with its own folder, because native targets
  share `bin/Release/zero03/publish/` and the second publish replaces the first:
  `dotnet publish -p:ZeroTarget=win-x64 -o publish/win-x64`.
- GPU: `-p:ZeroGpu=Metal` on `osx-arm64` (needs Xcode). `Cuda` is experimental and untested on real
  hardware.
- A native library: `<OutputType>Library</OutputType><NativeLib>Shared</NativeLib>`.
- **C64 specifics outside the repo** (`dotnet run` doesn't start VICE):
  - Run with input and see the result:
    `x64sc -autostartprgmode 1 -warp -limitcycles 200000000 -keybuf-delay 50 -keybuf 'line one\nline two\n_\n' -exitscreenshot out.png App.prg`.
    The `_` types `←`, and a line holding only `←` (with its RETURN, the final `\n`) is end of input. Then read the screenshot.
  - If the build says "doesn't fit in a C64's memory", the byte count is in
    `obj/**/bitcode/mos/link.log` ("overflowed by N bytes").
  - Heap left: `llvm-nm` from `~/.cache/zerocsharp/tools/llvm-mos-*/bin/` on the `.prg.elf`; look at
    `__heap_start`.
  - On a Mac, `exec .../ilc: no such file or directory` means Docker ran an amd64 `ubuntu:24.04`.
    Build with `DOCKER_DEFAULT_PLATFORM=linux/arm64` and tell the user (SDK bug).
- **WebAssembly and DOS aren't SDK targets.** They build only from a repo checkout (`./setup.sh
  --wasm|--dos`, then `./build.sh --wasm|--dos <Sample>`). See `build-for-webassembly.md` and
  `build-for-dos.md`.
- Other useful properties: `ZeroOptimizeFor` (`Speed`/`Size`), `ZeroStripSymbols`,
  `ZeroInstructionSet`, `ZeroLinkLibrary` items, `ZeroDllImports`. The full table is in
  docs/concepts/sdk-properties.md.

## 5. Before you call it done

- Build every target the user asked for, and run what can run here (native, Mac, iOS simulator,
  QEMU, VICE...). Tell the user plainly which targets were built but not run (real Windows, real
  boards, real NVIDIA GPU, a real C64).
- For a small target, report the output size against its limit.
- For a program that loops or serves requests, check that memory stays bounded across iterations. `Arena.DebugChecks` and guard pages find mistakes
  (`catch-arena-mistakes.md`).
- If you hit a library bug, as opposed to a usage mistake, say so and point to the repo's issues.
  Don't paper over it in the user's code without telling them.
