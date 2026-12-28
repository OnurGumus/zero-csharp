using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 215. Kth largest element in an array
namespace LeetCode75Sample.KthLargest
{
    static class Proof
    {
        /// <summary>Count positions, so equal values occupy consecutive ranks.</summary>
        static int Rank(int[] nums, int limit) => nums.Count(x => x > limit);

        /// <summary>The kth entry has fewer than k strictly larger entries,
        /// but counting ties brings it to at least k.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ThresholdRank(int[] nums, int k)
        {
            Prove.Assume(1 <= k && k <= nums.Length && nums.Length <= 100000);
            Prove.Assume(Contract.ForAll(0, nums.Length, i => -10000 <= nums[i] && nums[i] <= 10000));
            Prove.Modifies(nums, 0, 0);
            int value = new Solution().FindKthLargest(nums, k);
            return -10000 <= value && value <= 10000 &&
                Rank(nums, value) < k && Rank(nums, value - 1) >= k;
        }
    }
}

// 2336. Smallest number in infinite set
namespace LeetCode75Sample.SmallestInfiniteSet
{
    static class Proof
    {
        /// <summary>Every slot starts available, including the spare slot beyond the call budget.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool InitiallyPresent(int i)
        {
            Prove.Assume(0 <= i && i <= 1000);
            var set = new SmallestInfiniteSet();
            return set.Missing.Length == 1001 && !set.Missing[i];
        }

        /// <summary>Pop the first available number. Check the effect on an arbitrary slot.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FirstPresent(SmallestInfiniteSet set, int free, int i)
        {
            var slots = set.Missing;
            Prove.Assume(slots.Length == 1001);
            Prove.Assume(0 <= free && free < slots.Length && !slots[free]);
            Prove.Assume(0 <= i && i < slots.Length);

            bool absent = slots[i];
            int first = set.PopSmallest() - 1;
            return 0 <= first && first <= free &&
                (i >= first || absent) && (i != first || !absent) &&
                set.Missing[i] == (i == first || absent);
        }

        /// <summary>Restore an arbitrary number without affecting any other position.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool RestoreOne(SmallestInfiniteSet set, int num, int i)
        {
            Prove.Assume(set.Missing.Length == 1001 && 1 <= num && num <= 1000);
            Prove.Assume(0 <= i && i <= 1000);
            bool absent = set.Missing[i];
            set.AddBack(num);
            return i + 1 == num ? !set.Missing[i] : set.Missing[i] == absent;
        }
    }
}

// 2542. Maximum subsequence score
namespace LeetCode75Sample.MaxScore
{
    static class Proof
    {
        /// <summary>Removing a minimum preserves at least as much sum as removing any other entry.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OptimalEviction(long sum, int minimum, int other)
        {
            Prove.Assume(0 <= minimum && minimum <= other && other <= 100000);
            Prove.Assume(0L <= sum && sum <= 10000000000L);
            return Solution.Trim(sum, minimum) >= sum - other &&
                Solution.Trim(sum, minimum) + minimum == sum;
        }
    }
}

// 2462. Total cost to hire k workers
namespace LeetCode75Sample.TotalCost
{
    static class Proof
    {
        /// <summary>For disjoint ordered sides the cheaper head wins and the earlier index resolves equal costs.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EarlierWorker(int left, int right, int i, int j)
        {
            Prove.Assume(0 <= i && i < j && j < 100000);
            Prove.Assume(1 <= left && left <= 100000 && 1 <= right && right <= 100000);
            return Solution.PickLeft(left, right) == (left < right || left == right && i < j);
        }
    }
}
