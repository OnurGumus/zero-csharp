using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

// 215. Kth largest element in an array
namespace LeetCode75Sample.KthLargest
{
    /// <summary>Binary search the answer by counting how many entries clear each threshold.</summary>
    public class Solution
    {
        /// <summary>Keep duplicates. Each occurrence occupies its own rank.</summary>
        private static int Above(int[] nums, int limit)
        {
            int count = 0;
            for (int i = 0; i < nums.Length; i++)
                if (nums[i] > limit) count++;
            return count;
        }

        /// <summary>At least k values reach low, but fewer than k reach high.</summary>
        public int FindKthLargest(int[] nums, int k)
        {
            checked
            {
                int low = -10000, high = 10001;
                while (high - low > 1)
                {
#if PROOF
                    Prove.Invariant(-10000 <= low && low < high && high <= 10001);
                    Prove.Invariant(Above(nums, low - 1) >= k);
                    Prove.Invariant(Above(nums, high - 1) < k);
                    Prove.Decreases(high - low);
#endif
                    int mid = low + (high - low) / 2;
                    if (Above(nums, mid - 1) >= k) low = mid;
                    else high = mid;
                }
                return low;
            }
        }
    }
}

// 2336. Smallest number in infinite set
namespace LeetCode75Sample.SmallestInfiniteSet
{
    /// <summary>Represent the set by the numbers that have been removed.</summary>
    public class SmallestInfiniteSet
    {
        // Only 1,000 operations are allowed. At least one of the first 1,001 numbers remains.
        private readonly bool[] missing = new bool[1001];
#if PROOF
        internal bool[] Missing => missing;
#endif

        /// <summary>Slot zero represents one. False is the default state of every positive number.</summary>
        internal static int First(bool[] removed)
        {
            for (int i = 0; i < removed.Length; i++)
            {
#if PROOF
                Prove.Invariant(System.Diagnostics.Contracts.Contract.ForAll(0, i, j => removed[j]));
#endif
                if (!removed[i]) return i;
            }
            return removed.Length;
        }

        /// <summary>Mark the first available number absent before returning it.</summary>
        public int PopSmallest()
        {
            int i = First(missing);
            missing[i] = true;
            return i + 1;
        }

        /// <summary>Restoring a present number has no effect.</summary>
        public void AddBack(int num) => missing[num - 1] = false;
    }
}

// 2542. Maximum subsequence score
namespace LeetCode75Sample.MaxScore
{
    /// <summary>Sweep possible minimum values downward and retain the largest k contributions.</summary>
    public class Solution
    {
        /// <summary>Remove one minimum from k plus one candidates. The sum can exceed Int32.</summary>
        internal static long Trim(long sum, int minimum) => sum - minimum;

        /// <summary>At each threshold all retained indices qualify. Score only full selections.</summary>
        public long MaxScore(int[] nums1, int[] nums2, int k)
        {
            var top = new PriorityQueue<int, int>();
            long sum = 0, best = 0;
            foreach (int i in Enumerable.Range(0, nums1.Length).OrderByDescending(i => nums2[i]))
            {
                top.Enqueue(nums1[i], nums1[i]);
                sum += nums1[i];
                if (top.Count > k) sum = Trim(sum, top.Dequeue());
                if (top.Count == k) best = Math.Max(best, sum * nums2[i]);
            }
            return best;
        }
    }
}

// 2462. Total cost to hire k workers
namespace LeetCode75Sample.TotalCost
{
    /// <summary>Split eligible workers into two disjoint queues and replenish only the winning side.</summary>
    public class Solution
    {
        /// <summary>All remaining left indices precede every right index. A tied cost favors the left.</summary>
        internal static bool PickLeft(int left, int right) => left <= right;

        /// <summary>Order each side by cost and original index. The unseen interval prevents duplicates.</summary>
        public long TotalCost(int[] costs, int k, int candidates)
        {
            var left = new PriorityQueue<int, (int, int)>();
            var right = new PriorityQueue<int, (int, int)>();
            int lo = 0, hi = costs.Length - 1;
            void Fill(bool front)
            {
                if (lo > hi) return;
                int i = front ? lo++ : hi--;
                (front ? left : right).Enqueue(i, (costs[i], i));
            }
            for (int i = 0; i < candidates; i++) Fill(true);
            for (int i = 0; i < candidates; i++) Fill(false);
            long total = 0;
            for (int round = 0; round < k; round++)
            {
                bool front = right.Count == 0 || left.Count > 0 &&
                    PickLeft(costs[left.Peek()], costs[right.Peek()]);
                total += costs[(front ? left : right).Dequeue()];
                Fill(front);
            }
            return total;
        }
    }
}
