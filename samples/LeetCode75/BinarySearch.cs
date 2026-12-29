using System;

// 374. Guess number higher or lower
namespace LeetCode75Sample.GuessNumber
{
    /// <summary>Keep the hidden number inside a closed interval.</summary>
    public class Solution
    {
        // Local stand-in for the judge. Only guess can reveal information to the search.
        public int Pick;
        private int guess(int n) => n < Pick ? 1 : n > Pick ? -1 : 0;

        /// <summary>A reply of zero or minus one rules out everything above the midpoint.</summary>
        public int GuessNumber(int n)
        {
            int lo = 1, hi = n;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (guess(mid) > 0) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }
}

// 2300. Successful pairs of spells and potions
namespace LeetCode75Sample.SuccessfulPairs
{
    /// <summary>Sort the potions once and find each qualifying suffix.</summary>
    public class Solution
    {
        /// <summary>The first successful potion starts a suffix. An empty suffix starts at Length.</summary>
        internal static int Count(int[] potions, int spell, long success)
        {
            int lo = 0, hi = potions.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if ((long)potions[mid] * spell < success) lo = mid + 1;
                else hi = mid;
            }
            return potions.Length - lo;
        }

        /// <summary>Keep the spell order. Products can exceed the signed 32-bit range.</summary>
        public int[] SuccessfulPairs(int[] spells, int[] potions, long success)
        {
            potions = (int[])potions.Clone();
            Array.Sort(potions);
            return CountAll(spells, potions, success);
        }

        internal static int[] CountAll(int[] spells, int[] potions, long success)
        {
            var result = new int[spells.Length];
            for (int i = 0; i < spells.Length; i++)
            {
                result[i] = Count(potions, spells[i], success);
            }
            return result;
        }
    }
}

// 162. Find peak element
namespace LeetCode75Sample.FindPeak
{
    /// <summary>Follow the uphill edge to retain a peak.</summary>
    public class Solution
    {
        /// <summary>Each retained endpoint exceeds its discarded neighbor, if one exists.</summary>
        public int FindPeakElement(int[] nums)
        {
            int lo = 0, hi = nums.Length - 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (nums[mid] < nums[mid + 1]) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }
}

// 875. Koko eating bananas
namespace LeetCode75Sample.EatingSpeed
{
    /// <summary>Search for the smallest speed that meets the deadline.</summary>
    public class Solution
    {
        /// <summary>Charge a whole hour for any unfinished pile. Subtract before dividing.</summary>
        internal static int Hours(int pile, int speed) => 1 + (pile - 1) / speed;

        internal static bool MeetsDeadline(long time, int h) => time <= h;

        /// <summary>Use a long for the total because slow speeds can require ten trillion hours.</summary>
        public int MinEatingSpeed(int[] piles, int h)
        {
            const int maximum = 1000000000;
            int lo = 1, hi = maximum;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                long time = 0;
                for (int i = 0; i < piles.Length; i++)
                {
                    time += Hours(piles[i], mid);
                }
                if (MeetsDeadline(time, h)) hi = mid;
                else lo = mid + 1;
            }
            return lo;
        }
    }
}
