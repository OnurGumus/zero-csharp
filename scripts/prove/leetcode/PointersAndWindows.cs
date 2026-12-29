using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 283. Move zeroes
namespace LeetCode75Sample.MoveZeroes
{
    static class Proof
    {
        /// <summary>Every nonzero occurrence reaches its own destination, and the rest are zeroes.</summary>
        /// <param name="nums">Any valid input, including duplicates and signed integer extremes.</param>
        /// <param name="k">An arbitrary input position, also used to check the output suffix.</param>
        /// <remarks>Subtracting earlier zeroes from k counts exactly the values ahead of
        /// this occurrence. Save both counts before the in-place writes change the input.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool StableOrder(int[] nums, int k)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 10000);
            Prove.Assume(0 <= k && k < nums.Length);
            int original = nums[k];
            int rank = k - nums.AsSpan(0, k).Count(0);
            int count = nums.Length - nums.AsSpan().Count(0);

            new Solution().MoveZeroes(nums);

            return 0 <= count && count <= nums.Length &&
                (original == 0 || 0 <= rank && rank < count && nums[rank] == original) &&
                (k < count || nums[k] == 0);
        }
    }
}

// 392. Is subsequence
namespace LeetCode75Sample.IsSubsequence
{
    static class Proof
    {
        /// <summary>Track every prefix of s that can be formed by deleting characters from t.</summary>
        /// <remarks>Skipping the current character keeps every true entry. Using it
        /// can extend a prefix by one. Work backwards so the shorter prefix still
        /// describes the previous row. Otherwise one 'a' could satisfy both letters of "aa".</remarks>
        static bool CanMatch(string s, string t)
        {
            var possible = new bool[s.Length + 1];
            possible[0] = true; // Deleting everything always produces the empty prefix.
            for (int j = 0; j < t.Length; j++)
                for (int i = s.Length; i > 0; i--)
                    if (s[i - 1] == t[j] && possible[i - 1])
                        possible[i] = true;
            return possible[s.Length];
        }

        /// <summary>Check that taking the earliest match agrees with considering every choice.</summary>
        /// <param name="s">The required characters, in order. An empty string always fits.</param>
        /// <param name="t">The available characters. A position can be used only once.</param>
        [Prove, NoThrow, NoOverflow]
        static bool ExactlyWhenEmbedded(string s, string t)
        {
            Prove.Assume(s.Length <= 100 && t.Length <= 10000);
            bool expected = CanMatch(s, t);
            return new Solution().IsSubsequence(s, t) == expected;
        }
    }
}

// 11. Container with most water
namespace LeetCode75Sample.MaxArea
{
    static class Proof
    {
        /// <summary>Two distinct walls hold water only up to the lower of their tops.</summary>
        static int Area(int[] height, int a, int b) =>
            (b - a) * Math.Min(height[a], height[b]);

        /// <summary>Try every pair once. Starting b at a + 1 excludes a wall
        /// paired with itself and avoids counting the same pair in both orders.</summary>
        static int AllPairs(int[] height)
        {
            int best = 0;
            for (int a = 0; a < height.Length; a++)
                for (int b = a + 1; b < height.Length; b++)
                    best = Math.Max(best, Area(height, a, b));
            return best;
        }

        /// <summary>Checks the exact maximum over all pairs, including those the scan skips.</summary>
        /// <param name="height">Any legal array of wall heights, including all zeroes.</param>
        /// <remarks>Taking the maximum over real pairs rules out both an unattainable
        /// overestimate and a missed improvement. The empty write range protects the input.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool BestContainer(int[] height)
        {
            Prove.Assume(2 <= height.Length && height.Length <= 100000);
            Prove.Assume(Contract.ForAll(0, height.Length, i => 0 <= height[i] && height[i] <= 10000));
            Prove.Modifies(height, 0, 0);
            int expected = AllPairs(height);
            return new Solution().MaxArea(height) == expected;
        }
    }
}

// 1679. Max number of k sum pairs
namespace LeetCode75Sample.KSumPairs
{
    static class Proof
    {
        /// <summary>How much does one more occurrence increase its group's optimum?</summary>
        /// <remarks>Distinct partners can use every copy of the scarcer value.
        /// Equal partners consume two copies from a single supply.</remarks>
        static int Gain(int[] nums, int k, int i)
        {
            int value = nums[i], partner = k - value;
            var prefix = nums.AsSpan(0, i);
            int copies = prefix.Count(value);
            if (value == partner) return (copies + 1) / 2 - copies / 2;
            int others = prefix.Count(partner);
            return Math.Min(copies + 1, others) - Math.Min(copies, others);
        }

        /// <summary>Each arrival changes exactly one group. Adding its gain to
        /// the preceding optimum gives the optimum for the longer prefix.</summary>
        static int[] Optima(int[] nums, int k)
        {
            var best = new int[nums.Length + 1];
            for (int i = 0; i < nums.Length; i++)
            {
                Prove.Invariant(best[0] == 0 && 0 <= best[i] && best[i] <= i);
                Prove.Invariant(Contract.ForAll(0, i, j =>
                    best[j + 1] == (long)best[j] + Gain(nums, k, j)));
                best[i + 1] = best[i] + Gain(nums, k, i);
            }
            return best;
        }

        /// <summary>Check the dictionary scan against the sum of the independent
        /// group optima. No two groups can compete for the same index.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool MaximumPairs(int[] nums, int k)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 100000 && 1 <= k && k <= 1000000000);
            Prove.Assume(Contract.ForAll(0, nums.Length, i => 1 <= nums[i] && nums[i] <= 1000000000));
            Prove.Modifies(nums, 0, 0);
            var best = Optima(nums, k);
            return new Solution().MaxOperations(nums, k) == best[nums.Length];
        }
    }
}

// 643. Maximum average subarray i
namespace LeetCode75Sample.MaxAverage
{
    static class Proof
    {
        /// <summary>Compare the result with the mean of the highest-scoring full window.</summary>
        /// <remarks>The spec considers all contiguous blocks of exactly k entries.
        /// Casting before division preserves the fractional part of the winning mean.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool BestMean(int[] nums, int k)
        {
            Prove.Assume(1 <= k && k <= nums.Length && nums.Length <= 100000);
            Prove.Assume(Contract.ForAll(0, nums.Length, i => -10000 <= nums[i] && nums[i] <= 10000));
            Prove.Modifies(nums, 0, 0);

            var windows = Prove.Windows(nums, k);
            var sums = Prove.Sum(windows);
            int best = Prove.Max(sums);
            return new Solution().FindMaxAverage(nums, k) == (double)best / k;
        }
    }
}

// 1456. Maximum number of vowels in a substring of given length
namespace LeetCode75Sample.MaxVowels
{
    static class Proof
    {
        /// <summary>Compare the result with the largest number of matching positions
        /// in any length-k substring. The literal defines membership independently
        /// of the solution's character test and includes repeated vowels in the count.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool MostVowels(string s, int k)
        {
            Prove.Assume(1 <= k && k <= s.Length && s.Length <= 100000);
            var windows = Prove.Windows(s, k);
            var counts = Prove.Count(windows, "aeiou");
            int expected = Prove.Max(counts);
            return new Solution().MaxVowels(s, k) == expected;
        }
    }
}

// 1004. Max consecutive ones iii
namespace LeetCode75Sample.LongestOnes
{
    static class Proof
    {
        /// <summary>Some interval of the reported length must fit the budget.
        /// Every longer interval must contain more than k zeroes.</summary>
        /// <param name="nums">A nonempty binary array.</param>
        /// <param name="k">The number of zeroes we may flip.</param>
        /// <param name="a">Start of any competing interval, including an empty one.</param>
        /// <param name="b">Exclusive end of that interval.</param>
        [Prove, NoThrow, NoOverflow]
        static bool LongestAffordable(int[] nums, int k, int a, int b)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 100000 && 0 <= k && k <= nums.Length);
            Prove.Assume(0 <= a && a <= b && b <= nums.Length);
            Prove.Assume(Contract.ForAll(0, nums.Length, i => nums[i] == 0 || nums[i] == 1));
            Prove.Modifies(nums, 0, 0);

            int cost = nums.AsSpan(a, b - a).Count(0);
            int length = new Solution().LongestOnes(nums, k);
            return 0 <= length && length <= nums.Length &&
                (cost > k || length >= b - a) &&
                Contract.Exists(0, nums.Length - length + 1, start =>
                    nums.AsSpan(start, length).Count(0) <= k);
        }
    }
}

// 1493. Longest subarray of 1s after deleting one element
namespace LeetCode75Sample.DeleteOne
{
    static class Proof
    {
        /// <summary>Delete the only zero, or one of the ones if there is no zero.
        /// A run of length r needs an original interval of length r + 1.</summary>
        /// <param name="nums">A nonempty binary array.</param>
        /// <param name="a">Start of any nonempty competing interval.</param>
        /// <param name="b">Exclusive end of that interval.</param>
        /// <remarks>If a deletion falls outside a run, extend the run by one
        /// neighbor and delete that neighbor instead. This covers every run.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool ExactlyOneDeletion(int[] nums, int a, int b)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 100000);
            Prove.Assume(0 <= a && a < b && b <= nums.Length);
            Prove.Assume(Contract.ForAll(0, nums.Length, i => nums[i] == 0 || nums[i] == 1));
            Prove.Modifies(nums, 0, 0);

            int cost = nums.AsSpan(a, b - a).Count(0);
            int width = new Solution().LongestSubarray(nums) + 1;
            return 1 <= width && width <= nums.Length &&
                (cost > 1 || width >= b - a) &&
                Contract.Exists(0, nums.Length - width + 1, start =>
                    nums.AsSpan(start, width).Count(0) <= 1);
        }
    }
}

// 1732. Find the highest altitude
namespace LeetCode75Sample.LargestAltitude
{
    static class Proof
    {
        /// <summary>Point zero is the start. Each leg adds its gain to the previous point.</summary>
        static int[] Heights(int[] gain)
        {
            var height = new int[gain.Length + 1];
            for (int i = 0; i < gain.Length; i++)
                height[i + 1] = height[i] + gain[i];
            return height;
        }

        /// <summary>The maximum must be reached on the ride, even if the start
        /// is the only point that reaches it.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool HighestPoint(int[] gain)
        {
            Prove.Assume(1 <= gain.Length && gain.Length <= 100);
            Prove.Assume(Contract.ForAll(0, gain.Length, i => -100 <= gain[i] && gain[i] <= 100));
            Prove.Modifies(gain, 0, 0);

            int expected = Heights(gain).Max();
            return new Solution().LargestAltitude(gain) == expected;
        }
    }
}

// 724. Find pivot index
namespace LeetCode75Sample.PivotIndex
{
    static class Proof
    {
        /// <summary>Slot i sums the entries strictly before index i. The last
        /// slot therefore contains the sum of the whole array.</summary>
        static int[] PrefixSums(int[] nums)
        {
            var sums = new int[nums.Length + 1];
            for (int i = 0; i < nums.Length; i++)
                sums[i + 1] = sums[i] + nums[i];
            return sums;
        }

        /// <summary>Exclude the pivot itself by subtracting the prefix ending
        /// just after it. An empty side has sum zero.</summary>
        static bool Balanced(int[] sums, int i) =>
            sums[i] == (long)sums[sums.Length - 1] - sums[i + 1];

        /// <summary>Every earlier index must fail. When the answer is −1,
        /// this check covers the entire array.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FirstPivot(int[] nums)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 10000);
            Prove.Assume(Contract.ForAll(0, nums.Length, j => -1000 <= nums[j] && nums[j] <= 1000));
            Prove.Modifies(nums, 0, 0);

            var sums = PrefixSums(nums);
            int result = new Solution().PivotIndex(nums);
            return (result == -1 || 0 <= result && result < nums.Length && Balanced(sums, result)) &&
                Contract.ForAll(0, result == -1 ? nums.Length : result, i => !Balanced(sums, i));
        }
    }
}
