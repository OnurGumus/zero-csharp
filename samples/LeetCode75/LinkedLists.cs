using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

namespace LeetCode75Sample
{
    public class ListNode
    {
        public int val;
        public ListNode? next;

        public ListNode(int val = 0, ListNode? next = null)
        {
            this.val = val;
            this.next = next;
        }
    }
}

// 2095. Delete the middle node of a linked list
namespace LeetCode75Sample.DeleteMiddle
{
    /// <summary>Find the predecessor so deletion takes a single link change.</summary>
    public class Solution
    {
        /// <summary>Starting fast two links ahead stops the slow cursor just before
        /// index floor(n/2). For even lengths this removes the later middle.</summary>
        public ListNode? DeleteMiddle(ListNode? head)
        {
            if (head?.next == null) return null;
            var slow = head;
            var fast = head.next.next;
            while (fast?.next != null)
            {
                slow = slow.next!;
                fast = fast.next.next;
            }
            slow.next = slow.next!.next;
            return head;
        }
    }
}

// 328. Odd even linked list
namespace LeetCode75Sample.OddEvenList
{
    /// <summary>Separate positions by alternating links, then join the two chains.</summary>
    public class Solution
    {
        /// <summary>Save the even head. Each pair of rewrites grows both lists in original order.</summary>
        public ListNode? OddEvenList(ListNode? head)
        {
            if (head == null) return null;
            var odd = head;
            var even = head.next;
            var firstEven = even;
            while (even?.next != null)
            {
                odd.next = even.next;
                odd = odd.next!;
                even.next = odd.next;
                even = even.next;
            }
            odd.next = firstEven;
            return head;
        }
    }
}

// 206. Reverse linked list
namespace LeetCode75Sample.ReverseList
{
    public class Solution
    {
        /// <summary>Reverses an acyclic chain in place, using constant extra space.</summary>
        /// <returns>The original tail, or null for an empty chain.</returns>
        /// <remarks>At each step, prev heads the reversed prefix and head starts
        /// the untouched suffix. Moving one node preserves every object.</remarks>
        public ListNode? ReverseList(ListNode? head)
        {
            ListNode? prev = null;
            while (head != null)
            {
                // Save the only path to the suffix before reversing this link.
                var next = head.next;
                head.next = prev;
                prev = head;
                head = next;
            }
            return prev;
        }
    }
}

// 2130. Maximum twin sum of a linked list
namespace LeetCode75Sample.PairSum
{
    public class ListNode
    {
        public int val;
        public ListNode? next;

        public ListNode(int val = 0, ListNode? next = null)
        {
            this.val = val;
            this.next = next;
        }
    }

    /// <summary>Read opposite positions from a snapshot of the values.</summary>
    public class Solution
    {
        /// <summary>The two indices of a twin pair add up to the final index.</summary>
        public int PairSum(ListNode head)
        {
            var values = new List<int>();
            for (ListNode? p = head; p != null; p = p.next) values.Add(p.val);
            return Maximum(values.ToArray());
        }

        /// <summary>Scanning only the first half visits each pair exactly once.</summary>
        internal static int Maximum(int[] values)
        {
            var sums = new int[values.Length / 2];
            for (int i = 0; i < sums.Length; i++)
            {
#if PROOF
                Prove.Invariant(Contract.ForAll(0, i, j => sums[j] == (long)values[j] + values[values.Length - 1 - j]));
#endif
                sums[i] = values[i] + values[values.Length - 1 - i];
            }
            return sums.Max();
        }
    }
}
