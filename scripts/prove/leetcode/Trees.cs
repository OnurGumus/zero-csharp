using System;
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
