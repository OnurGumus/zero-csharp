using System;
using System.Diagnostics.Contracts;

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
#if PROOF
                Prove.Invariant(1 <= i && i <= counts.Length);
                Prove.Invariant(counts[0] == 0);
                Prove.Invariant(System.Diagnostics.Contracts.Contract.ForAll(1, i, j =>
                    0 <= counts[j] && counts[j] <= j && counts[j] == (long)counts[j / 2] + j % 2));
                Prove.Decreases(counts.Length - i);
#endif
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
#if PROOF
        // Observe one arbitrary bit through the scan without using it in the computation.
        public int SingleNumber(int[] nums, int mask, bool[] parity)
#else
        public int SingleNumber(int[] nums)
#endif
        {
            int unique = 0;
            for (int i = 0; i < nums.Length; i++)
            {
#if PROOF
                Prove.Invariant(((unique & mask) != 0) == parity[i]);
#endif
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
#if PROOF
        public int MinFlips(int a, int b, int c, int[] costs)
#else
        public int MinFlips(int a, int b, int c)
#endif
        {
            int flips = 0;
            for (int i = 0; i < 30; i++)
            {
#if PROOF
                Prove.Invariant(flips == costs[i]);
#endif
                flips += Repair((a >> i) & 1, (b >> i) & 1, (c >> i) & 1);
            }
            return flips;
        }
    }
}
