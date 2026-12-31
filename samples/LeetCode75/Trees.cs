using System;
using System.Collections.Generic;

namespace LeetCode75Sample
{
    public class TreeNode
    {
        public int val;
        public TreeNode? left;
        public TreeNode? right;

        public TreeNode(int val = 0, TreeNode? left = null, TreeNode? right = null)
        {
            this.val = val;
            this.left = left;
            this.right = right;
        }
    }
}

// 104. Maximum depth of binary tree
namespace LeetCode75Sample.MaxDepth
{
    /// <summary>A root extends the longer child path by one node.</summary>
    public class Solution
    {
        /// <summary>An empty subtree contributes zero nodes. A leaf therefore has depth one.</summary>
        public int MaxDepth(TreeNode? root) =>
            root == null ? 0 : Height(MaxDepth(root.left), MaxDepth(root.right));

        /// <summary>Every nonempty path chooses one child after visiting the root.</summary>
        internal static int Height(int left, int right) => 1 + Math.Max(left, right);
    }
}

// 872. Leaf similar trees
namespace LeetCode75Sample.LeafSimilar
{
    /// <summary>Ignore internal nodes and compare the leaves in traversal order.</summary>
    public class Solution
    {
        /// <summary>Different shapes can expose exactly the same sequence of leaves.</summary>
        public bool LeafSimilar(TreeNode root1, TreeNode root2) => Same(Leaves(root1), Leaves(root2));

        private static int[] Leaves(TreeNode root)
        {
            var leaves = new List<int>();
            var work = new Stack<TreeNode>();
            work.Push(root);
            while (work.TryPop(out var node))
            {
                if (node.left == null && node.right == null) leaves.Add(node.val);
                // Push right first so the left child is visited first.
                if (node.right != null) work.Push(node.right);
                if (node.left != null) work.Push(node.left);
            }
            return leaves.ToArray();
        }

        /// <summary>A mismatch is final. Equal prefixes alone do not settle unequal lengths.</summary>
        internal static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}

// 1448. Count good nodes in binary tree
namespace LeetCode75Sample.GoodNodes
{
    /// <summary>Carry the largest ancestor value along each path.</summary>
    public class Solution
    {
        /// <summary>A tie with the previous maximum still qualifies the current node.</summary>
        internal static int Peak(int previous, int value) => Math.Max(previous, value);

        /// <summary>Each pending subtree owns its own path maximum. Siblings never affect it.</summary>
        public int GoodNodes(TreeNode root)
        {
            var work = new Stack<(TreeNode, int)>();
            work.Push((root, int.MinValue));
            int count = 0;
            while (work.TryPop(out var item))
            {
                var (node, previous) = item;
                int peak = Peak(previous, node.val);
                if (peak == node.val) count++;
                if (node.left != null) work.Push((node.left, peak));
                if (node.right != null) work.Push((node.right, peak));
            }
            return count;
        }
    }
}

// 437. Path sum iii
namespace LeetCode75Sample.PathSum
{
    /// <summary>Subtract a prefix to isolate a downward path ending here.</summary>
    public class Solution
    {
        internal static int Occurrences(Dictionary<long, int> counts, long key) =>
            counts.TryGetValue(key, out int value) ? value : 0;

        internal static void Enter(Dictionary<long, int> counts, long prefix) =>
            counts[prefix] = Occurrences(counts, prefix) + 1;

        internal static void Leave(Dictionary<long, int> counts, long prefix) =>
            counts[prefix]--;

        /// <summary>Equal prefix sums can occur at several ancestors. Count every matching start.</summary>
        public int PathSum(TreeNode? root, int targetSum)
        {
            var frequency = new Dictionary<long, int> { [0] = 1 };
            int Visit(TreeNode? node, long prefix)
            {
                if (node == null) return 0;
                prefix += node.val;
                int count = Occurrences(frequency, Required(prefix, targetSum));
                Enter(frequency, prefix);
                count += Visit(node.left, prefix) + Visit(node.right, prefix);
                // A prefix on this branch cannot start a path in a sibling.
                Leave(frequency, prefix);
                return count;
            }
            return Visit(root, 0);
        }

        /// <summary>One thousand large node values can overflow an Int32 prefix.</summary>
        internal static long Required(long prefix, int target) => prefix - target;
    }
}

// 1372. Longest zigzag path in a binary tree
namespace LeetCode75Sample.LongestZigZag
{
    /// <summary>Carry the lengths of alternating paths ending at the current node.</summary>
    public class Solution
    {
        /// <summary>Only a path ending with the opposite direction can be extended.</summary>
        internal static int Extend(int opposite) => opposite + 1;

        /// <summary>A fresh path may start at any node. Zero means no edge has been used.</summary>
        public int LongestZigZag(TreeNode root)
        {
            var work = new Stack<(TreeNode, int, int)>();
            work.Push((root, 0, 0));
            int best = 0;
            while (work.TryPop(out var item))
            {
                var (node, left, right) = item;
                best = Math.Max(best, Math.Max(left, right));
                if (node.left != null) work.Push((node.left, Extend(right), 0));
                if (node.right != null) work.Push((node.right, 0, Extend(left)));
            }
            return best;
        }
    }
}

// 236. Lowest common ancestor of a binary tree
namespace LeetCode75Sample.LowestCommonAncestor
{
    /// <summary>The first completed subtree containing both targets has the lowest common ancestor at its root.</summary>
    public class Solution
    {
        /// <summary>Encode the two distinct target identities at this node.</summary>
        internal static int LocalMask(bool isP, bool isQ) =>
            (isP ? 1 : 0) + (isQ ? 2 : 0);

        /// <summary>Bit zero marks p and bit one marks q. A target can be the root itself.</summary>
        internal static int Merge(int left, int right, int here) => left | right | here;

        /// <summary>Delay a parent until both children finish. Compare identities even if values coincide.</summary>
        public TreeNode LowestCommonAncestor(TreeNode root, TreeNode p, TreeNode q)
        {
            var found = new Dictionary<TreeNode, int>();
            var stack = new Stack<(TreeNode, bool)>();
            stack.Push((root, false));
            while (stack.TryPop(out var entry))
            {
                var (node, ready) = entry;
                if (!ready)
                {
                    stack.Push((node, true));
                    if (node.right != null) stack.Push((node.right, false));
                    if (node.left != null) stack.Push((node.left, false));
                    continue;
                }
                int mask = Merge(node.left == null ? 0 : found[node.left],
                    node.right == null ? 0 : found[node.right], LocalMask(node == p, node == q));
                if (mask == 3) return node;
                found[node] = mask;
            }
            throw new ArgumentException("Both targets must be present.");
        }
    }
}

// 199. Binary tree right side view
namespace LeetCode75Sample.RightSideView
{
    /// <summary>Read the last node of each left-to-right level.</summary>
    public class Solution
    {
        /// <summary>Freeze the width before enqueuing children for the next level.</summary>
        public IList<int> RightSideView(TreeNode? root)
        {
            var view = new List<int>();
            var queue = new Queue<TreeNode>();
            if (root != null) queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int width = queue.Count;
                for (int i = 0; i < width; i++)
                {
                    var node = queue.Dequeue();
                    if (Visible(i, width)) view.Add(node.val);
                    if (node.left != null) queue.Enqueue(node.left);
                    if (node.right != null) queue.Enqueue(node.right);
                }
            }
            return view;
        }

        /// <summary>Visibility depends on the position within this level alone.</summary>
        internal static bool Visible(int i, int width) => i + 1 == width;
    }
}

// 1161. Maximum level sum of a binary tree
namespace LeetCode75Sample.MaxLevelSum
{
    /// <summary>Compare complete levels in ascending order so earlier ties survive.</summary>
    public class Solution
    {
        /// <summary>Accumulate only nodes from the frozen queue segment.</summary>
        internal static long Accumulate(long sum, long value) =>
            sum + value;

        /// <summary>Replace a winner only for a strict improvement.</summary>
        internal static bool Better(long sum, long best) => sum > best;

        /// <summary>Do not let an imaginary empty level beat a negative root.</summary>
        public int MaxLevelSum(TreeNode root)
        {
            var queue = new Queue<TreeNode>();
            queue.Enqueue(root);
            long best = long.MinValue;
            int answer = 0, level = 0;
            while (queue.Count > 0)
            {
                level++;
                long sum = 0;
                for (int remaining = queue.Count; remaining > 0; remaining--)
                {
                    var node = queue.Dequeue();
                    sum = Accumulate(sum, node.val);
                    if (node.left != null) queue.Enqueue(node.left);
                    if (node.right != null) queue.Enqueue(node.right);
                }
                if (Better(sum, best))
                {
                    best = sum;
                    answer = level;
                }
            }
            return answer;
        }
    }
}

// 700. Search in a binary search tree
namespace LeetCode75Sample.SearchBST
{
    /// <summary>Use strict key order to discard an entire subtree at each comparison.</summary>
    public class Solution
    {
        /// <summary>Return the original node so the caller also gets its entire subtree.</summary>
        public TreeNode? SearchBST(TreeNode? root, int val)
        {
            while (root != null)
            {
                if (val == root.val) return root;
                root = val < root.val ? root.left : root.right;
            }
            return null;
        }
    }
}

// 450. Delete node in a bst
namespace LeetCode75Sample.TreeRemove
{
    public class Solution
    {
        /// <summary>Removes a key from a binary search tree with distinct keys.</summary>
        /// <returns>The new subtree root. A parent must keep this return value
        /// because deleting a node can promote one of its children.</returns>
        public TreeNode? DeleteNode(TreeNode? root, int key)
        {
            if (root == null) return null;

            if (key < root.val)
                root.left = DeleteNode(root.left, key);
            else if (key > root.val)
                root.right = DeleteNode(root.right, key);
            else
            {
                if (root.left == null) return root.right;
                if (root.right == null) return root.left;

                // The smallest key on the right exceeds every key on the left.
                // Remove its old occurrence after copying it to preserve strict order.
                var successor = root.right;
                while (successor.left != null)
                    successor = successor.left;

                root.val = successor.val;
                root.right = DeleteNode(root.right, successor.val);
            }

            return root;
        }
    }
}
