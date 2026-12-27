# Working on zero-csharp with Claude

C# and F# programs that run without .NET's runtime: `zerocore/` is the core library, `lib/` the
library on top, `samples/` are the programs and the tests. They are built with the bflat fork
(`../bflat`) for Linux, macOS, Windows, WebAssembly, DOS, the C64, UEFI, microcontrollers, iOS,
Android, GPUs and .NET itself.

Read first, and don't repeat them here:
[`CONTRIBUTING.md`](CONTRIBUTING.md) (setup, how `build.sh` builds, tests, the .NET job),
[`zerocore/README.md`](zerocore/README.md), [`dotnet/README.md`](dotnet/README.md),
[`fsharp/README.md`](fsharp/README.md). The header comments of `build.sh` and `test.sh` list every
target and environment variable.

## What the project wants

- **Write once, use everywhere.** Prefer the design that lets the same source build on more targets,
  in C# and F#, in zero mode and on .NET. A combination that doesn't work is a gap to close or name.
- **Answer as .NET does.** Before deciding what a zerocore/`lib/` API returns, check what .NET 11
  returns. A difference is usually a bug here.
- **Pay for use.** A feature a program doesn't touch must not grow it. The C64 (50 KB for program,
  heap and stack) is the measuring stick: check C64 sizes when changing anything shared.
- **No compatibility constraints yet.** No users or dependents: change APIs freely, no shims or
  overloads for old signatures, keep the `zero03` framework name.
- **Fix the cause.** A bug found while writing a sample or a docs example gets fixed in
  `lib/`/`zerocore/`/`fsharp/` (own commit, with a test), not worked around on the page.

## Languages

| Where | Language | Notes |
|---|---|---|
| `zerocore/`, `lib/`, `libs/`, `samples/*.cs` | C# 15, preview, updated memory safety rules | No reflection, no GC: arenas and scopes. `dotnet build BflatTest.slnx` type-checks without bflat. |
| `fsharp/`, `samples/*.fs`, `dotnet/ZeroLib.*FSharp` | F# | Built on zerocore; see `fsharp/README.md`. |
| `win/ mac/ dos/ c64/ efi/ arm/ wasm/ android/ ios/ gpu/`, `zerocore/native/` | C and assembly | Per-target runtimes and shims. Prefer C# (`UnmanagedCallersOnly` exports) over new C where it works. |
| `build.sh`, `test.sh`, `run.sh`, `setup.sh`, `sdk/*.sh` | bash | Keep sample lists one per line (merges stay conflict-free). |
| `scripts/*.py` | Python 3 | Docs build and checks. |
| `scripts/*-check`, `*-fuzz` | .NET 11 C# harnesses | Compare zerocore with .NET; they share `scripts/zerocore-shims.cs`. |
| `sdk/` | MSBuild + C# | The NuGet packages (`ZeroCSharp.*`). Needs .NET SDK 10.0.400+. |

Statics computed at build time (ILC preinitialization) only fold `+ - * / % & | <<`; `^`, `>>` and
`~` make it silently run at startup instead. Generate a `ReadOnlySpan` literal for such tables.

## Environments on this Mac

- bflat is a Linux program: `build.sh`/`test.sh` run it in Docker (`./setup.sh` builds the image).
  If `docker info` answers but `docker run` never starts, Docker Desktop needs a restart.
- Native to the Mac (no Docker for running): `--mac`, `--ios` (simulator), `--gpu` (Metal).
- In emulators: `--win` (Wine, in the container), `--wasm` (wasmtime), `--dos` (Bochs, not QEMU:
  only Bochs refuses non-386 instructions), `--c64` (VICE), `--uefi` (QEMU + OVMF),
  `--pico2`/`--r4`/`--riscv` (QEMU), `--android` (adb, or `ANDROID_RUN=container`).
- Cross-architecture Linux: `BFLAT_ARCH=x64` / `arm64`.
- Real Windows, CUDA on a real NVIDIA GPU, and real boards run only on CI or not at all: say so
  instead of claiming they were tested.
- Worktrees live in `.claude/worktrees/`; set `BFLAT_FORK` there (see `env.sh`).

## Which checks for which change

Run the narrowest set that covers the change while working; run the wider set before pushing.

| Change | Run |
|---|---|
| Any sample, `lib/` or `zerocore/` | `./test.sh` (native) and `./test.sh --mac` |
| Code shared by every target | add `--wasm --win --c64 --dos`, or `./test.sh --all` |
| Pointer sizes, alignment, 16/32-bit math | `--c64`, `--dos`, `--wasm`, `--r4` |
| Fibers, threads, timers, I/O waits | native, `--mac`, `--win`; WebAssembly doesn't run fibers |
| A target's runtime C/asm | that target's `test.sh` flag |
| Anything `lib/` that .NET can also run | `dotnet/test.sh`, `--bcl-types`, and `--gc-stress <Sample>` for code that keeps addresses or waits |
| Formats, parsing, cultures, dates, casing, collation, crypto | the matching harness in `scripts/` against .NET |
| `sdk/` | `sdk/test/run.sh <test>` (Mac), `sdk/test/linux.sh <test>` (Linux in Docker) |
| A sample's output changed on purpose | `./test.sh --update`, then read the diff of `tests/expected/` |
| Docs or a sample with a `// docs:` region | `python3 scripts/check-doc-snippets.py`, then `python3 scripts/build-docs.py` |

A new sample goes in the lists of both `build.sh` and `test.sh` (and the per-target `NOT_*` lists
when a target can't run it), with `tests/expected/<Sample>.txt` and, if it reads input,
`tests/input/<Sample>.txt`. A sample's own C or assembly goes in `samples/native/<Sample>/`, with its
feature switch in `build.sh`'s `native_feature`. Small samples must fit the C64: read inputs through a static field
(`s_never`) and check with `llvm-nm bin/c64/<Sample>.prg.elf` that the tested routines are really
in the program, not folded away at build time.

Report test results as they were: what ran, on which targets, what failed, what was skipped.

## Guards

`lib/` stops a program when it catches a mistake. These keep that true:

- **`samples/Guards.cs` + `tests/expected/Guards.fail`.** One mistake per run; each line needs a
  non-zero exit and the given message. A new guard needs a case and a line.
- **`tests/must-not-compile/`.** Programs the compiler must refuse, each with a `// expect:` line
  (`./build.sh --must-not-compile`). Add one when a rule is enforced at compile time.
- **Guard pages.** `ZERO_GUARD_PAGES=1 ./test.sh` maps freed arena pages no-access, so
  use-after-free crashes instead of passing by luck. CI runs it.
- **Object scope checks**: statics pointing into a freed scope, double `Dispose`, wrong arena.
  A lambda or object made lazily and stored in a static must be made in a static constructor or
  under `ObjectAllocator.Lasting()`.
- **Lazy instance fields** (`scripts/static-stores/check.sh`, `allowed-fields.txt`, CI): a field
  filled with a new object after construction must use the owner's home allocator
  (`CollectionHome`) or `Lasting()`. A store that is fine anyway gets
  `[ScopeSafe("why", nameof(Method))]` on the field, naming each method that may store to it;
  `allowed-fields.txt` keeps only known bugs, each naming the pending fix.
- **Catch blocks** (`scripts/dead-catches/check.sh`, `allowed.txt`, CI): a `catch` in zerocore (any target's build),
  `lib/` or `libs/` never runs in zero mode; test before failing instead, or use `#if ZERO_DOTNET`.
- **Views of collection storage** (`scripts/exclusivity/check.sh`, `allowed.txt`, CI): a span or
  ref from a `[StorageView]` member (`CollectionsMarshal.AsSpan`, `ArenaList.AsSpan`, `TryGetSpan`,
  `ScratchList[i]`) must not be read or written after, or handed to, code that may run the caller's
  (a lambda, a comparer, a type parameter's member). Covers zerocore, `lib/`, `libs/` and the F#
  libraries. Mark a new member that hands out storage; `--self-test` checks the check.
- **Handlers that allocate or wait** (`scripts/no-alloc/check.sh`, `allowed.txt`, CI): interrupt
  handlers (`Interrupts.Attach`, `Board.StartTicks`) and methods marked `[NoAlloc]`/`[NoLock]` (signal
  handlers) must not allocate or take a lock through anything they call. Mark a new signal handler.
  `check.sh --summary` writes what programs' handlers are checked against (SDK warning ZERO027),
  into the payload; a change to what a public method allocates changes what users are warned about.
- **Arenas and collections shared between threads** (`scripts/thread-capture/check.sh`, CI): a
  captured arena/`ArenaList`/`Dict` used after `Task.RunOnThread` before the wait, or changed by a
  `Parallel.For`/parallel query body on every thread, outside a lock. The same files are compiled
  into zero-bitcode for SDK warning ZERO028; `--self-test` checks the check.
- **GC stress on .NET** (`dotnet/test.sh --gc-stress`) finds `lib/` code that keeps an object's
  address; a flaky failure there is still a real bug.
- **`dotnet/known-differences*.txt`.** Only where .NET is the one that differs or can't do it,
  with the reason and what .NET returned.
- **Windows page heap** in CI checks every heap access; scratch-arena bugs have shown up only there.

## Docs

The site is `docs/`, built by `scripts/build-docs.py` into `output/`, deployed from `master`.

- Every ```` ```csharp ```` fence has `<!-- sample: samples/X.cs region -->` on the line before,
  matching a `// docs:region` … `// docs:end` block; `check-doc-snippets.py --update` refills them.
  Don't put new code inside an existing region by accident: it changes the page and fails CI.
- C# lines at most 80 columns. F# twins go in the `fs-alt` tabs next to the C#.
- Start with the problem the feature solves, then how it fixes it, then the API. Use ASCII
  diagrams (```` ```text ````, ≤ 80 columns) for memory layouts and before/after states.
- Pages are sorted by topic, never by type (no "concepts" or "how-to" sections). The sections and their
  groups are in `scripts/doc_sections.py`. A section's `index.md` explains the topic and lists all of its
  pages: a new page needs a row there and an `index: <n>` of its own. Extend a page before adding one; a
  page that moves needs a line in `docs/redirects.txt`.
- `docs/reference/library/` is generated from `lib/` `///` comments and is not committed.
- `docs/llama-plan.md` and `docs/uefi-plan.md` are private notes: never commit or publish them.

## Git and pull requests

- Commit subjects start with the area: `[lib]`, `[zerocore]`, `[docs]`, `[dotnet]`, `[sdk]`,
  `[fsharp]`, `[ci]`, `[c64]`, `[test]`, `[samples]`, then a sentence in plain words.
- Branch off `master`; one topic per pull request.
- `master` needs a pull request whose "all tests" check passed; it need not be up to date with
  `master`. `gh pr merge N --merge` merges at once (there is no merge queue: GitHub has them only
  for repositories an organization owns). A macOS job "cancelled" with no steps (no runner) fails
  "all tests", so rerun it (`gh run rerun <id> --failed`) before merging. The SDK's tests have a
  check of their own, "all SDK tests" (`sdk.yml`): wait for it too.
- Two pull requests that pass alone can fail together. When merging several that touch shared
  budgets (Guards, C64/R4 sizes), `gh pr update-branch` the next one and wait for CI, or check
  `master`'s run after each merge.
- **Review every finished part.** When a part of the work is done (a fix, a feature, a step of a
  plan), run `/code-review high` on it before going on, and fix the "important" findings; nits go
  to a follow-up list. Then push.
- **Ask Copilot after pushing a PR, and follow it up.** Request the review with GraphQL
  `requestReviewsByLogin` (`botLogins: ["copilot-pull-request-reviewer"]`, `union: true`);
  `gh pr edit --add-reviewer @copilot` can print success and do nothing. Wait for the review, check
  its body has no "didn't start before the timeout" warning (re-request when CI is idle if so),
  then answer every comment: fix it or say why not, reply, and resolve the thread. Request it again
  after pushing fixes. A PR is ready when CI is green, `/code-review high` has no "important"
  finding and every Copilot thread is answered.
- Stacked pull requests: merge bottom-up one at a time, or retarget each to `master` first.
  Before pushing more to a PR branch, check it isn't already merged (`gh pr view N --json state`).
- CI (`test.yml`) covers Linux x64/arm64, Wine, real Windows, UEFI, macOS/iOS, WebAssembly, the
  C64, the microcontrollers and .NET. A macOS job "cancelled" with no steps is a runner shortage:
  `gh run rerun <id> --failed`.
- SDK releases: bump `sdk/version.props` and the `ZeroCSharp.Sdk/<version>` mentions in the docs,
  tag `sdk-v<version>`, wait until every package (all `zerocsharp.bflat.<rid>` too) is on nuget.org,
  then dispatch `sdk-smoke.yml`.
