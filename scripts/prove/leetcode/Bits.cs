using System;
using System.Diagnostics.Contracts;

// 338. Counting bits
namespace LeetCode75Sample.CountingBits
{
    static class Proof
    {
        /// <summary>The zero entry and the quotient and remainder rule uniquely determine the population count of every entry.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EveryBitCount(int n)
        {
            Prove.Assume(0 <= n && n <= 100000);
            int[] a = new Solution().CountBits(n);
            return a.Length == n + 1 && a[0] == 0 &&
                Contract.ForAll(1, a.Length, i => a[i] == a[i / 2] + i % 2);
        }
    }
}

// 136. Single number
namespace LeetCode75Sample.SingleNumber
{
    static class Proof
    {
        /// <summary>At every prefix, keep a bit exactly when it has appeared an odd number of times.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OddMultiplicityBit(int[] nums, int[] parity)
        {
            Prove.Assume(Prove.LengthBetween(nums, 1, 30000));
            Prove.Assume(parity.Length == nums.Length + 1 && parity[0] == 0);
            // Bits set in both operands cancel. Keep those in just one operand.
            Prove.Assume(Contract.ForAll(0, nums.Length, i =>
                parity[i + 1] == ((parity[i] & ~nums[i]) | (nums[i] & ~parity[i]))));
            return new Solution().SingleNumber(nums) == parity[nums.Length];
        }
    }
}

// 1318. Minimum flips to make a or b equal to c
namespace LeetCode75Sample.MinimumFlips
{
    static class Proof
    {
        /// <summary>A concrete repair attains the reported cost and no other legal pair of replacement bits is cheaper.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool CheapestRepair(int a, int b, int c, int x, int y)
        {
            Prove.Assume(0 <= a && a <= 1 && 0 <= b && b <= 1 && 0 <= c && c <= 1);
            Prove.Assume(0 <= x && x <= 1 && 0 <= y && y <= 1);
            int cost = Solution.Repair(a, b, c);
            int keepA = a & c, adjustB = (keepA == 0 ? c : b & c);
            return (keepA | adjustB) == c && cost == (a ^ keepA) + (b ^ adjustB) &&
                ((x | y) != c || cost <= (a ^ x) + (b ^ y));
        }

        /// <summary>Every mismatching column needs one flip. Clearing two ones needs one more.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool AllColumns(int a, int b, int c, int[] costs)
        {
            Prove.Assume(1 <= a && a <= 1000000000 && 1 <= b && b <= 1000000000 && 1 <= c && c <= 1000000000);
            int mismatch = (a | b) ^ c;
            int twice = a & b & ~c;
            Prove.Assume(costs.Length == 31 && costs[0] == 0);
            Prove.Assume(Contract.ForAll(0, 31, i => 0 <= costs[i] && costs[i] <= 2 * i));
            Prove.Assume(Contract.ForAll(0, 30, i =>
                costs[i + 1] == (long)costs[i] + ((mismatch >> i) & 1) + ((twice >> i) & 1)));
            return new Solution().MinFlips(a, b, c) == costs[30];
        }
    }
}
