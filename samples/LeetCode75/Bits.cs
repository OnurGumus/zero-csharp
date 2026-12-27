using System;

// 338. Counting bits
namespace LeetCode75Sample.CountingBits
{
    /// <summary>Delete the lowest binary digit to reuse a smaller answer.</summary>
    public class Solution
    {
        /// <summary>Halving removes one bit. Only an odd number loses a set bit.</summary>
        public int[] CountBits(int n)
        {
            var counts = new int[n + 1];
            for (int i = 1; i < counts.Length; i++)
            {
                counts[i] = counts[i >> 1] + (i & 1);
            }
            return counts;
        }
    }
}

// 136. Single number
namespace LeetCode75Sample.SingleNumber
{
    /// <summary>Fold the array with XOR so duplicate bits cancel.</summary>
    public class Solution
    {
        /// <summary>Each bit toggles once per occurrence. The two copies of any pair restore it.</summary>
        public int SingleNumber(int[] nums)
        {
            int unique = 0;
            for (int i = 0; i < nums.Length; i++)
            {
                unique ^= nums[i];
            }
            return unique;
        }
    }
}

// 1318. Minimum flips to make a or b equal to c
namespace LeetCode75Sample.MinimumFlips
{
    /// <summary>Treat each column of bits as a separate repair.</summary>
    public class Solution
    {
        /// <summary>A zero target forces both bits off. A one target needs at least one bit on.</summary>
        internal static int Repair(int a, int b, int c) => c == 0 ? a + b : 1 - (a | b);

        /// <summary>The input bound fits in thirty bits. Each iteration settles one column.</summary>
        public int MinFlips(int a, int b, int c)
        {
            int flips = 0;
            for (int i = 0; i < 30; i++)
            {
                flips += Repair((a >> i) & 1, (b >> i) & 1, (c >> i) & 1);
            }
            return flips;
        }
    }
}
