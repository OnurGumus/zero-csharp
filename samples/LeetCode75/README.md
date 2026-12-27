# LeetCode 75 on Zero

The [runner](../LeetCode75.cs) exercises the C# solutions from
[DotNetProve at 18c5fcd](https://github.com/OnurGumus/DotNetProve/tree/18c5fcdef60da21879314730cfcb03a053728a37/examples/algorithms)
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

The [proof sources](../../scripts/prove/leetcode/) follow the same file layout.
The checker copies the current solutions to a temporary directory.
[Proof annotations](../../scripts/prove/leetcode/instrument.py) add loop
invariants and observer arguments to those copies. Each insertion must match
exactly once in its problem. A renamed method or changed loop header may
require updating its matching annotation. The sample builds directly from
the plain C# files in this directory.

Run `python3 scripts/prove/leetcode/check.py` with the .NET 11 SDK and DotNetProve.
For a source build, set `DOTNET_PROVE_DLL` to the built `DotNetProve.dll` and
`Z3` to the solver executable. Use a prover with Zero support for character
arrays, span queries and LINQ. Version 0.1.24 skips some of those checks.

The script checks 86 named properties and four constructors against the host
Zero libraries with 32-bit and 64-bit native integers. It fails on missing or
unresolved checks. The [original study plan](https://github.com/OnurGumus/DotNetProve/blob/18c5fcdef60da21879314730cfcb03a053728a37/docs/leetcode/study-plan.md)
classifies 44 problems as fully proved and 31 as partial. A passing property
can cover just one step, such as the outcome of a single asteroid collision.
The runtime examples exercise all 75 problems independently of the solver.
