using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 374. Guess number higher or lower
namespace LeetCode75Sample.GuessNumber
{
    static class Proof
    {
        /// <summary>Every legal hidden number is found, even when the upper bound is Int32.MaxValue.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FindsHiddenNumber(int n, int pick)
        {
            Prove.Assume(1 <= pick && pick <= n);
            var game = new Solution { Pick = pick };
            return game.GuessNumber(n) == pick && game.Pick == pick;
        }
    }
}

// 2300. Successful pairs of spells and potions
namespace LeetCode75Sample.SuccessfulPairs
{
    static class Proof
    {
        /// <summary>The returned boundary has a failure just before it and a success at it whenever those positions exist.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SuffixBoundary(int[] a, int spell, long success)
        {
            Prove.Assume(Prove.LengthBetween(a, 1, 100000));
            Prove.Assume(1 <= spell && spell <= 100000);
            Prove.Assume(1L <= success && success <= 10000000000L);
            int start = a.Length - Solution.Count(a, spell, success);
            return 0 <= start && start <= a.Length && (start == 0 || (long)a[start - 1] * spell < success) &&
                (start == a.Length || (long)a[start] * spell >= success);
        }

        // Each original occurrence has its own position, even when values tie.
        [Prove, NoThrow, NoOverflow]
        static bool EveryPair(int[] spells, int[] potions, long success, int j, int k)
        {
            Prove.Assume(Prove.LengthBetween(spells, 1, 100000));
            Prove.Assume(Prove.LengthBetween(potions, 1, 100000));
            Prove.Assume(1L <= success && success <= 10000000000L);
            Prove.Assume(0 <= j && j < spells.Length);
            Prove.Assume(0 <= k && k < potions.Length);
            Prove.Assume(1 <= spells[j] && spells[j] <= 100000);
            int position = Prove.SortedIndex(potions, k);
            bool qualifies = (long)potions[k] * spells[j] >= success;
            var result = new Solution().SuccessfulPairs(spells, potions, success);
            if (result.Length != spells.Length) return false;
            int count = result[j];
            return 0 <= count && count <= potions.Length &&
                (position >= potions.Length - count) == qualifies;
        }

        // A small witness for an incorrect tie test or an in-place sort of the shared input.
        [Prove]
        static bool SharedInputs()
        {
            int[] shared = [2, 1];
            var result = new Solution().SuccessfulPairs(shared, shared, 2);
            return result[0] == 2 && result[1] == 1;
        }

        [Prove, NoThrow, NoOverflow]
        static bool IncreasingProducts(int spell, int smaller, int larger)
        {
            Prove.Assume(1 <= spell && spell <= 100000);
            Prove.Assume(1 <= smaller && smaller <= larger && larger <= 100000);
            return (long)smaller * spell <= (long)larger * spell;
        }
    }
}

// 162. Find peak element
namespace LeetCode75Sample.FindPeak
{
    static class Proof
    {
        /// <summary>Compare only real neighbors. A singleton is a peak even at the minimum representable integer.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool StrictPeak(int[] nums)
        {
            Prove.Assume(Prove.LengthBetween(nums, 1, 1000));
            Prove.Assume(Contract.ForAll(1, nums.Length, i => nums[i - 1] != nums[i]));
            Prove.ReadOnly(nums);
            int p = new Solution().FindPeakElement(nums);
            return 0 <= p && p < nums.Length && (p == 0 || nums[p] > nums[p - 1]) &&
                (p == nums.Length - 1 || nums[p] > nums[p + 1]);
        }
    }
}

// 875. Koko eating bananas
namespace LeetCode75Sample.EatingSpeed
{
    static class Proof
    {
        /// <summary>Subtracting one handles exact multiples and charges at least one hour per positive pile.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool WholeHours(int pile, int speed)
        {
            Prove.Assume(1 <= pile && pile <= 1000000000);
            Prove.Assume(1 <= speed && speed <= 1000000000);
            int hours = Solution.Hours(pile, speed);
            return 1 <= hours && hours <= pile &&
                (hours == 1) == (pile <= speed) &&
                (speed != 1 || hours == pile) &&
                hours == (pile - 1) / speed + 1;
        }

        // The final hour is available, even when a slower rate would
        // accumulate more hours than an Int32 can represent.
        [Prove, NoThrow, NoOverflow]
        static bool DeadlineBoundary(long time, int h)
        {
            Prove.Assume(1 <= time && time <= 10000000000000L);
            Prove.Assume(1 <= h && h <= 1000000000);
            return Solution.MeetsDeadline(time, h) == (time < (long)h + 1);
        }

        // For every candidate rate, the answer is at most that rate exactly
        // when it meets the deadline. A rate covering the largest pile takes
        // one hour per pile by WholeHours.
        [Prove, NoThrow, NoOverflow]
        static bool FirstFeasibleRate(int[] piles, int h, int rate, long[] elapsed)
        {
            int n = piles.Length;
            Prove.Assume(1 <= n && n <= 10000 && n <= h && h <= 1000000000);
            Prove.Assume(Contract.ForAll(0, n, i => 1 <= piles[i] && piles[i] <= 1000000000));
            Prove.Assume(1 <= rate && rate <= 1000000000);
            Prove.Assume(elapsed.Length == n + 1 && elapsed[0] == 0);
            Prove.Assume(Contract.ForAll(0, n + 1, i => 0 <= elapsed[i] && elapsed[i] <= 10000000000000L));
            Prove.Assume(Contract.ForAll(0, n, i =>
                elapsed[i + 1] == elapsed[i] + (1 + (piles[i] - 1) / rate)));
            const int maximum = 1000000000;
            // At the maximum rate every prefix takes one hour per pile.
            int j = 0;
            while (j < n)
            {
                Prove.Invariant(0 <= j && j <= n);
                Prove.Invariant(rate < maximum || elapsed[j] == j);
                Prove.Decreases((long)n - j);
                j++;
            }
            int speed = new Solution().MinEatingSpeed(piles, h);
            return 1 <= speed && speed <= maximum &&
                (speed <= rate) == (elapsed[n] <= h);
        }
    }
}
