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
        /// <summary>Any selected output bit is set exactly when the number of input occurrences of that bit is odd.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OddMultiplicityBit(int[] nums, int bit, bool[] parity)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 30000);
            Prove.Assume(0 <= bit && bit < 32);
            Prove.Assume(parity.Length == nums.Length + 1 && !parity[0]);
            int mask = 1 << bit;
            Prove.Assume(Contract.ForAll(0, nums.Length, i => parity[i + 1] == (parity[i] != ((nums[i] & mask) != 0))));
            int answer = new Solution().SingleNumber(nums, mask, parity);
            return ((answer & mask) != 0) == parity[nums.Length];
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
            return new Solution().MinFlips(a, b, c, costs) == costs[30];
        }
    }
}
