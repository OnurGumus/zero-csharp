using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 2095. Delete the middle node of a linked list
namespace LeetCode75Sample.DeleteMiddle
{
    static class Proof
    {
        /// <summary>Leave every original object before and after the middle in order.</summary>
        [Prove, NoThrow]
        static bool RemovesExactlyMiddle(ListNode? head)
        {
            Prove.Assume(Prove.Acyclic(head, nameof(ListNode.next)));
            var nodes = Prove.Nodes(head);
            int middle = nodes.Count() / 2;
            var expected = nodes.Take(middle).Concat(nodes.Skip(middle).Skip(1));
            return Prove.SameNodes(new Solution().DeleteMiddle(head), expected);
        }
    }
}

// 328. Odd even linked list
namespace LeetCode75Sample.OddEvenList
{
    static class Proof
    {
        /// <summary>The first node has index zero. Keep the order within each group.</summary>
        [Prove, NoThrow]
        static bool StablePositions(ListNode? head)
        {
            Prove.Assume(Prove.Acyclic(head, nameof(ListNode.next)));
            var nodes = Prove.Nodes(head);
            var odd = nodes.Where((_, i) => i % 2 == 0);
            var even = nodes.Where((_, i) => i % 2 == 1);
            return Prove.SameNodes(new Solution().OddEvenList(head), odd.Concat(even));
        }
    }
}

// 206. Reverse linked list
namespace LeetCode75Sample.ReverseList
{
    static class Proof
    {
        /// <summary>Checks node identities and their exact order, even when values repeat.</summary>
        /// <remarks>Take the snapshot before rewiring. Following the old head
        /// afterwards would show only the new tail.</remarks>
        [Prove, NoThrow]
        static bool ReversesNodes(ListNode? head)
        {
            Prove.Assume(Prove.Acyclic(head, nameof(ListNode.next)));
            var before = Prove.Nodes(head);
            var result = new Solution().ReverseList(head);
            return Prove.SameNodes(result, before.Reverse());
        }
    }
}

// 2130. Maximum twin sum of a linked list
namespace LeetCode75Sample.PairSum
{
    static class Proof
    {
        // Every finite input list is represented by its values in order.
        static ListNode? Chain(int[] values)
        {
            ListNode? head = null;
            for (int i = values.Length - 1; i >= 0; i--)
                head = new ListNode(values[i], head);
            return head;
        }

        /// <summary>The maximum bounds every twin sum and is attained by at least one pair.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool TwinMaximum(int[] values)
        {
            Prove.Assume(Prove.LengthBetween(values, 2, 100000));
            Prove.Assume(Prove.AllBetween(values, 1, 100000));
            Prove.ReadOnly(values);
            int best = new Solution().PairSum(Chain(values)!);
            return Contract.ForAll(0, values.Length / 2, i => (long)values[i] + values[values.Length - 1 - i] <= best) &&
                Contract.Exists(0, values.Length / 2, i => (long)values[i] + values[values.Length - 1 - i] == best);
        }
    }
}
