---
title: LeetCode 75
index: 11
---

# LeetCode 75

Open a problem below to read its C# solution. **Test case** takes you to the inputs and expected
results in the runner. **Proof** takes you to the properties that DotNetProve checks and the
assumptions it makes about the inputs.

Start with **1768. Merge strings alternately**. For `"ab"` and `"pqrs"`, the first four letters
alternate, giving `"apbq"`. Only the second word has letters left, so the result is `"apbqrs"`.
The test also tries a longer first word. The proof checks the length and the letter at any
position for words of 1 to 100 characters each.

## Run all 75

[Try the samples in your browser](../get-started/browser.html#pick-a-sample-and-run-it) and
choose **LeetCode 75**. A successful run prints `LeetCode 75 passed`. If a check fails, look
up the problem number it prints on this page.

To run the same tests from the [repository](../platforms/build-from-the-repository.html),
use one of these commands from its root.

```sh
# Zero on Linux
./build.sh LeetCode75 && ./run.sh LeetCode75

# Zero on macOS
./build.sh --mac LeetCode75 && ./run.sh --mac LeetCode75

# .NET 11
dotnet/test.sh LeetCode75
```

The [runner](https://github.com/OnurGumus/zero-csharp/blob/master/samples/LeetCode75.cs)
gives each problem a fresh [temporary scope](../memory/temporary/temporary-scopes.html).
For example, problem 208 builds a trie, inserts `"apple"` and checks that `"app"` is a prefix
before inserting it as a word. The trie stays alive for all those calls. Only the pass flag
leaves the scope. The runner checks that the arena is empty after each problem, then runs
all 75 again with heap allocations forbidden on Zero.

The proofs run separately. See [State and prove contracts](../errors/prove/prove-with-contracts.html)
for an introduction and the [sample README](https://github.com/OnurGumus/zero-csharp/tree/master/samples/LeetCode75#proofs)
for the proof commands and the original DotNetProve study plan.

## Arrays and strings

<!-- leetcode: ArraysAndStrings -->

## Two pointers, sliding windows and prefix sums

<!-- leetcode: PointersAndWindows -->

## Maps and sets

<!-- leetcode: MapsAndSets -->

## Stacks and queues

<!-- leetcode: StacksAndQueues -->

## Linked lists

These solutions share the `ListNode` type at the top of the source file.

<!-- leetcode: LinkedLists -->

## Trees

These solutions share the `TreeNode` type at the top of the source file.

<!-- leetcode: Trees -->

## Graphs

<!-- leetcode: Graphs -->

## Heaps

<!-- leetcode: Heaps -->

## Binary search

<!-- leetcode: BinarySearch -->

## Backtracking

<!-- leetcode: Backtracking -->

## Dynamic programming

<!-- leetcode: DynamicProgramming -->

## Bit manipulation

<!-- leetcode: Bits -->

## Tries

<!-- leetcode: Prefixes -->

## Intervals

<!-- leetcode: Intervals -->

## Monotonic stacks

<!-- leetcode: MonotonicStacks -->
