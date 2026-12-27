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
            Prove.Assume(1 <= a.Length && a.Length <= 100000);
            Prove.Assume(1 <= spell && spell <= 100000);
            Prove.Assume(1L <= success && success <= 10000000000L);
            int start = a.Length - Solution.Count(a, spell, success);
            return 0 <= start && start <= a.Length && (start == 0 || (long)a[start - 1] * spell < success) &&
                (start == a.Length || (long)a[start] * spell >= success);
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
            Prove.Assume(1 <= nums.Length && nums.Length <= 1000);
            Prove.Assume(Contract.ForAll(1, nums.Length, i => nums[i - 1] != nums[i]));
            Prove.Modifies(nums, 0, 0);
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
    }
}
