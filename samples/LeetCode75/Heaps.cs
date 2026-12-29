using System;
using System.Collections.Generic;
using System.Linq;
using Window = System.Collections.Generic.PriorityQueue<int, (int Cost, int Index)>;

// 215. Kth largest element in an array
namespace LeetCode75Sample.KthLargest
{
    /// <summary>Binary search the answer by counting how many entries clear each threshold.</summary>
    public class Solution
    {
        /// <summary>Keep duplicates. Each occurrence occupies its own rank.</summary>
        internal static int Above(int[] nums, int limit)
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
    public partial class SmallestInfiniteSet
    {
        // Only 1,000 operations are allowed. At least one of the first 1,001 numbers remains.
        private readonly bool[] missing = new bool[1001];

        /// <summary>Slot zero represents one. False is the default state of every positive number.</summary>
        internal static int First(bool[] removed)
        {
            for (int i = 0; i < removed.Length; i++)
            {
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
        /// <summary>A full heap supplies a feasible lower bound at this threshold.</summary>
        internal static long Record(long best, long sum, int threshold) =>
            Math.Max(best, sum * threshold);

        /// <summary>Remove one minimum from k plus one candidates. The sum can exceed Int32.</summary>
        internal static long Trim(long sum, int minimum) => sum - minimum;

        /// <summary>Sort copies together so the original pairing survives ties and aliases.</summary>
        public long MaxScore(int[] nums1, int[] nums2, int k)
        {
            int[] values = (int[])nums1.Clone(), thresholds = (int[])nums2.Clone();
            Array.Sort(thresholds, values);
            Array.Reverse(thresholds);
            Array.Reverse(values);
            return Sweep(values, thresholds, k);
        }

        /// <summary>At each threshold all retained indices qualify. Score only full selections.</summary>
        internal static long Sweep(int[] nums1, int[] nums2, int k)
        {
            var top = new PriorityQueue<int, int>();
            long sum = 0, best = 0;
            for (int i = 0; i < nums1.Length; ++i)
            {
                top.Enqueue(nums1[i], nums1[i]);
                sum += nums1[i];
                if (top.Count > k) sum = Trim(sum, top.Dequeue());
                if (top.Count == k) best = Record(best, sum, nums2[i]);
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
        /// <summary>An empty unseen interval cannot supply another candidate.</summary>
        internal static int Refill(int lo, int hi, bool front) =>
            lo > hi ? -1 : front ? lo : hi;

        /// <summary>All remaining left indices precede every right index. A tied cost favors the left.</summary>
        internal static bool PickLeft(int left, int right) => left <= right;

        /// <summary>Queue a half-open range by cost and then by original position.</summary>
        internal static Window Candidates(int[] costs, int start, int end)
        {
            var window = new Window();
            for (int i = start; i < end; i++)
                window.Enqueue(i, (costs[i], i));
            return window;
        }

        /// <summary>Remove the cheapest eligible worker and replenish the winning side.</summary>
        internal static int Hire(int[] costs, Window left, Window right, int lo, int hi)
        {
            bool front = right.Count == 0 || left.Count > 0 &&
                PickLeft(costs[left.Peek()], costs[right.Peek()]);
            var window = front ? left : right;
            int worker = window.Dequeue();
            int next = Refill(lo, hi, front);
            if (next >= 0) window.Enqueue(next, (costs[next], next));
            return worker;
        }

        /// <summary>Only the interval between the two windows is still unseen.</summary>
        public long TotalCost(int[] costs, int k, int candidates)
        {
            int lo = candidates, hi = Math.Max(lo, costs.Length - candidates) - 1;
            var left = Candidates(costs, 0, lo);
            var right = Candidates(costs, hi + 1, costs.Length);
            long total = 0;
            for (int round = 0; round < k; round++)
            {
                int worker = Hire(costs, left, right, lo, hi);
                total += costs[worker];
                if (lo <= hi)
                {
                    if (worker < lo) lo++;
                    else hi--;
                }
            }
            return total;
        }
    }
}
