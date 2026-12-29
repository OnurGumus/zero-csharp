using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

// 104. Maximum depth of binary tree
namespace LeetCode75Sample.MaxDepth
{
    static class Proof
    {
        /// <summary>An extended path attains the reported height and neither child can extend farther.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LongestExtension(int left, int right)
        {
            Prove.Assume(0 <= left && left <= 9999 && 0 <= right && right <= 9999);
            return Solution.Height(left, right) > left && Solution.Height(left, right) > right &&
                (Solution.Height(left, right) == left + 1 || Solution.Height(left, right) == right + 1);
        }

        // Count the root on each candidate path before choosing the longer one.
        static long LongestPath(TreeNode? node)
        {
            if (node == null) return 0;
            long left = 1 + LongestPath(node.left);
            long right = 1 + LongestPath(node.right);
            return left >= right ? left : right;
        }

        [Prove, NoThrow, NoOverflow]
        static bool DepthMatchesLongestPath(TreeNode? root)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            long expected = LongestPath(root);
            Prove.Assume(expected <= 10000);
            return new Solution().MaxDepth(root) == expected;
        }
    }
}

// 872. Leaf similar trees
namespace LeetCode75Sample.LeafSimilar
{
    static class Proof
    {
        /// <summary>The comparison accepts exactly sequences with equal lengths and corresponding entries.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LeafOrder(int[] a, int[] b)
        {
            Prove.Assume(a.Length <= 200 && b.Length <= 200);
            return Solution.Same(a, b) == (a.Length == b.Length &&
                Contract.ForAll(0, a.Length, i => a[i] == b[i]));
        }

        static long Size(TreeNode? node) =>
            node == null ? 0L : 1L + Size(node.left) + Size(node.right);

        [Prove, NoThrow, NoOverflow]
        static bool CompareTraversals(TreeNode? a, TreeNode? b)
        {
            Prove.Assume(Prove.IsTree(a, nameof(TreeNode.left), nameof(TreeNode.right)));
            Prove.Assume(Prove.IsTree(b, nameof(TreeNode.left), nameof(TreeNode.right)));
            long n = Size(a);
            Prove.Assume(n > 0);
            Prove.Assume(n <= 200);
            long m = Size(b);
            Prove.Assume(m > 0);
            Prove.Assume(m <= 200);
            return new Solution().LeafSimilar(a!, b!) ==
                Enumerable.SequenceEqual(
                    Prove.TreeValues(a, nameof(TreeNode.val), TreeOrder.Leaves),
                    Prove.TreeValues(b, nameof(TreeNode.val), TreeOrder.Leaves));
        }
    }
}

// 1448. Count good nodes in binary tree
namespace LeetCode75Sample.GoodNodes
{
    static class Proof
    {
        /// <summary>The threshold dominates every ancestor and equals the current value exactly for good nodes.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool AncestorThreshold(int previous, int value, int ancestor)
        {
            Prove.Assume(ancestor <= previous);
            return Solution.Peak(previous, value) >= ancestor &&
                (Solution.Peak(previous, value) == value) == (previous <= value) &&
                (previous <= value || Solution.Peak(previous, value) == previous);
        }

        static long Size(TreeNode? node) =>
            node == null ? 0L : 1L + Size(node.left) + Size(node.right);

        // Count the root exactly when no ancestor is greater.
        static int Count(TreeNode? node, int greatest)
        {
            if (node == null) return 0;
            int here = node.val >= greatest ? 1 : 0;
            int next = node.val > greatest ? node.val : greatest;
            return here + Count(node.left, next) + Count(node.right, next);
        }

        [Prove, NoThrow, NoOverflow]
        static bool CountMatchesPaths(TreeNode? root)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            long size = Size(root);
            Prove.Assume(size > 0);
            Prove.Assume(size <= 100000);
            return new Solution().GoodNodes(root!) == Count(root, int.MinValue);
        }
    }
}

// 437. Path sum iii
namespace LeetCode75Sample.PathSum
{
    static class Proof
    {
        /// <summary>Subtracting a matching ancestor prefix leaves exactly the target, even for negative totals.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool PathDifference(long before, long prefix, int target)
        {
            Prove.Assume(-1000000000000L <= before && before <= 1000000000000L);
            Prove.Assume(-1000000000000L <= prefix && prefix <= 1000000000000L);
            return (before == Solution.Required(prefix, target)) == (prefix - before == target);
        }

        /// <summary>Compare an arbitrary lookup before, during and after a subtree.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BranchScope([DefaultComparer] Dictionary<long, int> counts, long prefix, long key)
        {
            Prove.Assume(counts.Count <= 1000);
            int here = Solution.Occurrences(counts, prefix);
            Prove.Assume(0 <= here && here <= 1000);
            int before = Solution.Occurrences(counts, key);
            Solution.Enter(counts, prefix);
            int during = Solution.Occurrences(counts, key);
            Solution.Leave(counts, prefix);
            return during == (key == prefix ? here + 1 : before) &&
                Solution.Occurrences(counts, key) == before;
        }

        static long Size(TreeNode? node) =>
            node == null ? 0L : 1L + Size(node.left) + Size(node.right);

        static int Matches(IEnumerable<long> starts, long end, int target) =>
            starts.Count(start => end - start == target);

        // Each earlier prefix gives one possible start for a nonempty path ending here.
        static int CountFrom(TreeNode? node, int target, long before, IEnumerable<long> starts)
        {
            if (node == null) return 0;
            long end = before + node.val;
            var next = starts.Append(end);
            return Matches(starts, end, target) +
                CountFrom(node.left, target, end, next) +
                CountFrom(node.right, target, end, next);
        }

        [Prove, NoThrow, NoOverflow]
        static bool CountPaths(TreeNode? root, int target)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            Prove.Assume(Size(root) <= 1000);
            return new Solution().PathSum(root, target) ==
                CountFrom(root, target, 0L, new long[] { 0L });
        }
    }
}

// 1372. Longest zigzag path in a binary tree
namespace LeetCode75Sample.LongestZigZag
{
    static class Proof
    {
        /// <summary>Extending an attainable maximum dominates every legal extension by one edge.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool AlternatingExtension(int longest, int candidate)
        {
            Prove.Assume(0 <= candidate && candidate <= longest && longest < 49999);
            return Solution.Extend(longest) >= candidate + 1 &&
                Solution.Extend(longest) <= 49999 && Solution.Extend(longest) - 1 == longest;
        }

        static long Size(TreeNode? node) =>
            node == null ? 0L : 1L + Size(node.left) + Size(node.right);

        // A path ending here can continue only in the opposite direction.
        // Each child can also be the starting point of a new path.
        static int Longest(TreeNode? node, int fromLeftEdge, int fromRightEdge)
        {
            if (node == null) return 0;
            int here = Math.Max(fromLeftEdge, fromRightEdge);
            int left = Longest(node.left, fromRightEdge + 1, 0);
            int right = Longest(node.right, 0, fromLeftEdge + 1);
            return Math.Max(here, Math.Max(left, right));
        }

        [Prove, NoThrow, NoOverflow]
        static bool LongestAlternatingPath(TreeNode? root)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            long size = Size(root);
            Prove.Assume(size > 0);
            Prove.Assume(size <= 50000);
            return new Solution().LongestZigZag(root!) == Longest(root, 0, 0);
        }
    }
}

// 236. Lowest common ancestor of a binary tree
namespace LeetCode75Sample.LowestCommonAncestor
{
    static class Proof
    {
        /// <summary>The combined mask is complete exactly when both target identities occur somewhere below or here.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BothTargets(int left, int right, int here)
        {
            Prove.Assume(0 <= left && left <= 3 && 0 <= right && right <= 3 && 0 <= here && here <= 2);
            return (Solution.Merge(left, right, here) == 3) ==
                ((left == 1 || left == 3 || right == 1 || right == 3 || here == 1) &&
                 (left >= 2 || right >= 2 || here == 2));
        }

        /// <summary>When both children returned without a winner, preserve each target and identify the lowest split.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool PostorderSplit(int left, int right, bool isP, bool isQ)
        {
            Prove.Assume(0 <= left && left < 3 && 0 <= right && right < 3);
            Prove.Assume(!isP || !isQ);
            int here = Solution.LocalMask(isP, isQ);
            int mask = Solution.Merge(left, right, here);
            bool containsP = isP || left == 1 || right == 1;
            bool containsQ = isQ || left == 2 || right == 2;
            return mask == (containsP ? 1 : 0) + (containsQ ? 2 : 0) &&
                ((mask == 3) == ((isP && containsQ) || (isQ && containsP) ||
                    (left == 1 && right == 2) || (left == 2 && right == 1)));
        }

        // Descendants precede their ancestors, so the first match is the lowest.
        static TreeNode FirstMatch(TreeNode? root, TreeNode? p, TreeNode? q) =>
            Prove.PostOrder(root).First(node =>
                Prove.PostOrder(node).Contains(p) && Prove.PostOrder(node).Contains(q));

        [Prove, NoThrow, NoOverflow]
        static bool FirstContainingSubtree(TreeNode? root, TreeNode? p, TreeNode? q)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            Prove.Assume(Prove.PostOrder(root).LongCount() <= 100000);
            Prove.Assume(Prove.PostOrder(root).All(node => node.GetType() == typeof(TreeNode)));
            Prove.Assume(Prove.PostOrder(root).Contains(p));
            Prove.Assume(Prove.PostOrder(root).Contains(q));
            Prove.Assume(!ReferenceEquals(p, q));
            return ReferenceEquals(new Solution().LowestCommonAncestor(root!, p!, q!), FirstMatch(root, p, q));
        }
    }
}

// 199. Binary tree right side view
namespace LeetCode75Sample.RightSideView
{
    static class Proof
    {
        /// <summary>The last position qualifies and no qualifying position has a neighbor farther right.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool RightmostPosition(int index, int width, int other)
        {
            Prove.Assume(0 <= index && index < width && width <= 100);
            Prove.Assume(0 <= other && other < width);
            return Solution.Visible(width - 1, width) &&
                (Solution.Visible(index, width) == false || index >= other);
        }

        /// <summary>Popping a parent and appending its children keeps the two queue segments disjoint.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LevelBoundary(int width, int index, int children, int added, int position)
        {
            Prove.Assume(0 <= index && index < width && width <= 100);
            Prove.Assume(0 <= children && children <= 2 * index && 0 <= added && added <= 2);
            Prove.Assume(0 <= position && position < width - index + children);
            int current = width - index;
            int length = current - 1 + children + added;
            bool last = Solution.Visible(index, width);
            return last == (length == children + added) &&
                (position == 0 || ((position - 1 < current - 1) == (position < current))) &&
                length >= children + added && (last || length > children + added);
        }

        [Prove, NoThrow, NoOverflow]
        static bool LastAtEachDepth(TreeNode? root)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            var levels = Prove.TreeLevels(root, nameof(TreeNode.val));
            Prove.Assume(levels.Sum(row => (long)row.Length) <= 100);
            return new Solution().RightSideView(root).SequenceEqual(levels.Select(row => row.Last()));
        }
    }
}

// 1161. Maximum level sum of a binary tree
namespace LeetCode75Sample.MaxLevelSum
{
    static class Proof
    {
        /// <summary>A replacement beats every earlier contender, and a tie preserves the first winner.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EarliestPeak(long sum, long best, long earlier)
        {
            Prove.Assume(earlier <= best);
            return (Solution.Better(sum, best) == false || sum > earlier) &&
                (Solution.Better(sum, best) || best >= sum) &&
                (best != sum || Solution.Better(sum, best) == false);
        }

        /// <summary>The running total is exact even at the largest level with all values of the same sign.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LevelTotal(int taken, int sum, int value)
        {
            Prove.Assume(0 <= taken && taken < 10000);
            Prove.Assume(-100000 * taken <= sum && sum <= 100000 * taken);
            Prove.Assume(-100000 <= value && value <= 100000);
            long next = Solution.Accumulate(sum, value);
            return next == (long)sum + (long)value && next > -2147483648 &&
                -100000 * (taken + 1) <= next && next <= 100000 * (taken + 1);
        }

        /// <summary>Initialize from the first real level and retain the earliest one-based index at each tie.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool WinnerIndex(int level, int answer, int best, int sum)
        {
            Prove.Assume(1 <= level && level <= 10000 && 0 <= answer && answer < level);
            Prove.Assume(-1000000000 <= sum && sum <= 1000000000);
            Prove.Assume((level == 1 && best == -2147483648) || (level > 1 && answer >= 1));
            bool replace = Solution.Better(sum, best);
            int winner = (replace ? level : answer);
            return 1 <= winner && winner <= level &&
                (winner == level) == (level == 1 || sum > best) &&
                (sum != best || winner == answer);
        }

        [Prove, NoThrow, NoOverflow]
        static bool FirstHighestTotal(TreeNode? root)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            var levels = Prove.TreeLevels(root, nameof(TreeNode.val));
            Prove.Assume(levels.Length > 0);
            Prove.Assume(levels.Sum(row => (long)row.Length) <= 10000);
            Prove.Assume(levels.Min(row => row.Min()) >= -100000);
            Prove.Assume(levels.Max(row => row.Max()) <= 100000);
            var sums = levels.Select(row => row.Sum()).ToArray();
            return new Solution().MaxLevelSum(root!) == Array.IndexOf(sums, sums.Max()) + 1;
        }
    }
}

// 700. Search in a binary search tree
namespace LeetCode75Sample.SearchBST
{
    static class Proof
    {
        /// <summary>Strict order makes a key unique. Return its node, or null exactly when absent.</summary>
        [Prove, NoThrow]
        static bool FindsOriginalNode(TreeNode? root, int key)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            Prove.Assume(Prove.StrictlyIncreasingInOrder(root, nameof(TreeNode.val)));
            bool present = Prove.TreeKeys(root, nameof(TreeNode.val)).Contains(key);
            var result = new Solution().SearchBST(root, key);
            return result == null ? !present : present && result.val == key;
        }
    }
}

// 450. Delete node in a bst
namespace LeetCode75Sample.TreeRemove
{
    static class Proof
    {
        /// <summary>Checks both search order and the exact set of surviving keys.</summary>
        /// <remarks>Order alone would allow losing a whole subtree. Set equality
        /// alone would allow a duplicate successor. Together they permit any valid shape.</remarks>
        [Prove, NoThrow]
        static bool PreservesOtherKeys(TreeNode? root, int key)
        {
            Prove.Assume(Prove.IsTree(root, nameof(TreeNode.left), nameof(TreeNode.right)));
            Prove.Assume(Prove.StrictlyIncreasingInOrder(root, nameof(TreeNode.val)));
            var expected = Prove.TreeKeys(root, nameof(TreeNode.val));
            expected.Remove(key);
            var result = new Solution().DeleteNode(root, key);
            return Prove.StrictlyIncreasingInOrder(result, nameof(TreeNode.val))
                && expected.SetEquals(Prove.TreeKeys(result, nameof(TreeNode.val)));
        }
    }
}
