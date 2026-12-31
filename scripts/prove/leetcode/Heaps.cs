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
            Prove.Assume(Prove.AllBetween(nums, -10000, 10000));
            Prove.ReadOnly(nums);
            int value = new Solution().FindKthLargest(nums, k);
            return -10000 <= value && value <= 10000 &&
                Rank(nums, value) < k && Rank(nums, value - 1) >= k;
        }
    }
}

// 2336. Smallest number in infinite set
namespace LeetCode75Sample.SmallestInfiniteSet
{
    public partial class SmallestInfiniteSet
    {
        internal bool[] Missing => missing;
    }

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
        [Prove, NoThrow, NoOverflow]
        static bool BestSelection(int[] values, int[] weights, int k)
        {
            Prove.Assume(1 <= k && k <= values.Length && values.Length <= 100000);
            Prove.Assume(values.Length == weights.Length);
            Prove.Assume(Contract.ForAll(0, values.Length, i =>
                0 <= values[i] && values[i] <= 100000 && 0 <= weights[i] && weights[i] <= 100000));
            long best = new Solution().MaxScore(values, weights, k);
            return best == Prove.MaxOverSubsets(values.Length, k, chosen =>
                Prove.Sum(values, chosen) * Prove.Min(weights, chosen));
        }

        // For every order of the paired inputs, check every full prefix.
        [Prove, NoThrow, NoOverflow]
        static bool PrefixScores(int[] values, int[] weights, int k)
        {
            Prove.Assume(1 <= k && k <= values.Length && values.Length <= 100000);
            Prove.Assume(values.Length == weights.Length);
            Prove.Assume(Contract.ForAll(0, values.Length, i =>
                0 <= values[i] && values[i] <= 100000 && 0 <= weights[i] && weights[i] <= 100000));
            long best = Solution.Sweep(values, weights, k);
            return Contract.ForAll(k - 1, values.Length, i => best >= Prove.SumLargest(values, i + 1, k) * weights[i]) &&
                Contract.Exists(k - 1, values.Length, i => best == Prove.SumLargest(values, i + 1, k) * weights[i]);
        }

        /// <summary>Removing a minimum preserves at least as much sum as removing any other entry.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OptimalEviction(long sum, int minimum, int other)
        {
            Prove.Assume(0 <= minimum && minimum <= other && other <= 100000);
            Prove.Assume(0L <= sum && sum <= 10000000000L);
            return Solution.Trim(sum, minimum) >= sum - other &&
                Solution.Trim(sum, minimum) + minimum == sum;
        }

        /// <summary>Every discarded value stays below every retained one, including when the newcomer is evicted.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool TopPartition(int oldMin, int discarded, int incoming, int retained, long sum)
        {
            Prove.Assume(0 <= discarded && discarded <= oldMin && oldMin <= 100000);
            Prove.Assume(0 <= incoming && incoming <= 100000 && 0 <= retained && retained <= 100000);
            Prove.Assume(retained >= oldMin);
            Prove.Assume(oldMin <= sum && sum <= 9999900000L);
            int removed = Math.Min(oldMin, incoming);
            long next = Solution.Trim(sum + incoming, removed);
            return discarded <= retained && (incoming < oldMin || discarded <= incoming) &&
                removed <= retained && sum <= next && next <= 10000000000L &&
                (incoming > oldMin ? next - sum == incoming - oldMin : next == sum);
        }

        /// <summary>Keep the best full prefix score with a wide product even at the maximum threshold.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ThresholdRecord(long best, long sum, int threshold)
        {
            Prove.Assume(0L <= best && best <= 1000000000000000L);
            Prove.Assume(0L <= sum && sum <= 10000000000L);
            Prove.Assume(0 <= threshold && threshold <= 100000);
            long next = Solution.Record(best, sum, threshold);
            return next >= best && next >= sum * threshold &&
                (next == best || next == sum * threshold);
        }
    }
}

// 2462. Total cost to hire k workers
namespace LeetCode75Sample.TotalCost
{
    static class Proof
    {
        [Prove, NoThrow, NoOverflow]
        static bool HiringCost(int[] costs, int k, int candidates)
        {
            Prove.Assume(1 <= candidates && candidates <= costs.Length && costs.Length <= 100000);
            Prove.Assume(1 <= k && k <= costs.Length);
            Prove.Assume(Prove.AllBetween(costs, 1, 100000));
            long total = new Solution().TotalCost(costs, k, candidates);
            return total == Prove.SumOfRemovedMinima(costs, k, (before, after) =>
                before < candidates || after < candidates);
        }

        [Prove, NoThrow, NoOverflow]
        static bool WindowWinner(int[] costs, int lo, int hi, int j)
        {
            Prove.Assume(0 <= lo && lo <= hi + 1L && hi < costs.Length);
            Prove.Assume(0 <= j && j < costs.Length && (j < lo || j > hi));
            var left = Solution.Candidates(costs, 0, lo);
            var right = Solution.Candidates(costs, hi + 1, costs.Length);
            int w = Solution.Hire(costs, left, right, lo, hi);
            return 0 <= w && w < costs.Length && (w < lo || w > hi) &&
                (costs[w] < costs[j] || costs[w] == costs[j] && w <= j) &&
                left.Count == lo - (w < lo && lo > hi ? 1 : 0) &&
                right.Count == costs.Length - (hi + 1) - (w > hi && lo > hi ? 1 : 0);
        }

        [Prove, NoThrow, NoOverflow]
        static bool FirstHire(int[] costs, int candidates)
        {
            Prove.Assume(1 <= candidates && candidates <= costs.Length && costs.Length <= 100000);
            Prove.Assume(Prove.AllBetween(costs, 1, 100000));
            long price = new Solution().TotalCost(costs, 1, candidates);
            return Contract.ForAll(0, costs.Length, j =>
                    (candidates <= j && j < costs.Length - candidates) || price <= costs[j]) &&
                Contract.Exists(0, costs.Length, j =>
                    (j < candidates || j >= costs.Length - candidates) && price == costs[j]);
        }

        /// <summary>For disjoint ordered sides the cheaper head wins and the earlier index resolves equal costs.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EarlierWorker(int left, int right, int i, int j)
        {
            Prove.Assume(0 <= i && i < j && j < 100000);
            Prove.Assume(1 <= left && left <= 100000 && 1 <= right && right <= 100000);
            return Solution.PickLeft(left, right) == (left < right || left == right && i < j);
        }

        /// <summary>For an arbitrary index, refill transfers exactly the new boundary worker and never crosses sides.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool DisjointWindows(int lo, int hi, bool front, int index)
        {
            Prove.Assume(0 <= lo && lo <= 100000 && lo - 1 <= hi && hi < 100000);
            Prove.Assume(0 <= index && index < 100000);
            int worker = Solution.Refill(lo, hi, front);
            int start = lo + (worker >= 0 && front ? 1 : 0);
            int end = hi - (worker >= 0 && !front ? 1 : 0);
            return ((worker < 0) == (lo > hi)) && start <= end + 1 &&
                ((index < start) == (index < lo || front && index == worker)) &&
                ((index > end) == (index > hi || !front && index == worker)) &&
                ((start <= index && index <= end) == (lo <= index && index <= hi && index != worker));
        }

        /// <summary>The cheaper head beats any live candidate from either side under cost then index order.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool GlobalMinimum(int left, int right, int i, int j, int cost, int index, bool fromLeft)
        {
            Prove.Assume(0 <= i && i < j && j < 100000 && 0 <= index && index < 100000);
            Prove.Assume(1 <= cost && cost <= 100000 && 1 <= left && left <= 100000 && 1 <= right && right <= 100000);
            Prove.Assume(!fromLeft || left < cost || (left == cost && i <= index));
            Prove.Assume(fromLeft || right < cost || (right == cost && j <= index));
            bool first = Solution.PickLeft(left, right);
            int price = (first ? left : right);
            int winner = (first ? i : j);
            return price < cost || (price == cost && winner <= index);
        }
    }
}
