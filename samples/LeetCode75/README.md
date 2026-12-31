# LeetCode 75 on Zero

The [runner](../LeetCode75.cs) exercises the C# solutions from
[DotNetProve at 9bdbabe](https://github.com/OnurGumus/DotNetProve/tree/9bdbabe1fbb014414df19b750a2179f8c9649142/examples/algorithms)
(MIT). Each numbered section keeps the original project name as its namespace
under `LeetCode75Sample`. The linked list and tree problems share node types.

Run from the repository root.

```sh
./build.sh LeetCode75 && ./run.sh LeetCode75
./build.sh --mac LeetCode75 && ./run.sh --mac LeetCode75
dotnet/test.sh LeetCode75
dotnet/test.sh --bcl-types LeetCode75
```

| Solutions | LeetCode problem numbers |
| --- | --- |
| [Arrays and Strings](ArraysAndStrings.cs) | 1768, 1071, 1431, 605, 345, 151, 238, 334, 443 |
| [Pointers and Windows](PointersAndWindows.cs) | 283, 392, 11, 1679, 643, 1456, 1004, 1493, 1732, 724 |
| [Maps and Sets](MapsAndSets.cs) | 2215, 1207, 1657, 2352 |
| [Stacks and Queues](StacksAndQueues.cs) | 2390, 735, 394, 933, 649 |
| [Linked Lists](LinkedLists.cs) | 2095, 328, 206, 2130 |
| [Trees](Trees.cs) | 104, 872, 1448, 437, 1372, 236, 199, 1161, 700, 450 |
| [Graphs](Graphs.cs) | 841, 547, 1466, 399, 1926, 994 |
| [Heaps](Heaps.cs) | 215, 2336, 2542, 2462 |
| [Binary Search](BinarySearch.cs) | 374, 2300, 162, 875 |
| [Backtracking](Backtracking.cs) | 17, 216 |
| [Dynamic Programming](DynamicProgramming.cs) | 1137, 746, 198, 790, 62, 1143, 714, 72 |
| [Bits](Bits.cs) | 338, 136, 1318 |
| [Prefixes](Prefixes.cs) | 208, 1268 |
| [Intervals](Intervals.cs) | 435, 452 |
| [Monotonic Stacks](MonotonicStacks.cs) | 739, 901 |

## Object lifetimes

The runner opens a fresh temporary scope for each case, including its inputs,
solution, result and assertions. Only the pass flag leaves the scope. If you
reuse a solution, keep its returned objects and any mutated nodes within their
owner's lifetime. In particular, keep a stateful instance such as a trie and
all its operations in the same scope.

The normal build uses `Temporary.Open(arena)`. The standalone native SDK
build uses `arena.OpenObjectScope()` because the 0.28.0 temporary checker
cannot follow all of the library calls. Both paths check for zero arena use
after each case and destroy the arena before checking for leaks. A second
pass on Zero forbids heap allocations after shared runtime state warms up.

For native allocation diagnostics, build and run with

```sh
ZERO_GUARD_PAGES=1 ZERO_LEAK_REPORT=1 ZERO_ALLOCATION_REPORT=1 ./build.sh LeetCode75
./run.sh LeetCode75
```

The report includes process-lifetime runtime statics. These are separate
from the objects allocated by each case.

## Proofs

The [proofs](../../scripts/prove/leetcode/) follow the same topic layout as the
solutions. The checker builds these C# files directly against Zero's host
CoreLib and BflatLib. Invariants and reference calculations live in the proof
files. Three stateful types use partial classes so the proof build alone can
inspect their private state.

Use the .NET 11 SDK, Z3 and a build of DotNetProve with
[Zero sequence and cached weight support](https://github.com/OnurGumus/DotNetProve/tree/fa23e7131e15bee76596419fdb84faa8f6fd1ba5).
Version 0.1.27 predates some of the required annotations. For a source build,
set `DOTNET_PROVE_DLL` to the absolute path to `DotNetProve.dll` and
`Z3` to the solver executable. Otherwise the checker uses the installed
`dotnet-prove` tool.

```sh
dotnet fsi scripts/prove/leetcode/check.fsx
dotnet fsi scripts/prove/leetcode/check.fsx --mistake
```

The [manifest](../../scripts/prove/leetcode/claims.txt) lists all 161 study
plan claims and four additional methods with contracts. The checker also
requires four constructor proofs. It expects all 338 verdicts at 32 and 64
bits combined. A missing, duplicate, conditional or inconclusive check fails
the run. `PROVE_TIMEOUT` controls the seconds per solver query.

The second command changes three comparisons or moves in temporary copies.
It requires counterexamples at both widths for a tree tie, a missing maze
direction and an inverted binary search. The normal sample is untouched.
CI runs both commands with the pinned verifier in separate jobs for each
integer width. To reproduce one job's 169 proofs and three counterexamples,
add `--width 32` or `--width 64` after `check.fsx` in both commands.

The [study plan](https://github.com/OnurGumus/DotNetProve/blob/9bdbabe1fbb014414df19b750a2179f8c9649142/docs/leetcode/study-plan.md)
documents each input domain and model. The two backtracking proofs enumerate
their finite domains. The other proofs use symbolic checks, including
induction and library contracts. Zero keeps 64-bit tree level sums and uses
a span copy for the populated prefix in Find Difference. Runtime tests
separately check arena lifetimes and edge cases beyond the study plan.
Evaluate Division converts the input weights to exact fractions once per
call and reuses them across queries. The paired array sort used by Maximum
Subsequence Score reorders keys and values in place.

To explore the bundled upstream C# and F# lesson, run
`dotnet prove example MergeAlternately` or
`dotnet prove example MergeAlternately --mistake`. Those commands use
the tool's embedded sources. Use the F# script above to verify this checkout.
