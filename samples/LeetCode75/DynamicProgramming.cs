using System;
using System.Linq;

// 1137. N th tribonacci number
namespace LeetCode75Sample.Tribonacci
{
    /// <summary>Remember the last three values of the recurrence.</summary>
    public class Solution
    {
        /// <summary>Start with T0, T1 and T2. Each update discards the oldest term after using it.</summary>
        public int Tribonacci(int n)
        {
            if (n < 2) return n;
            int a = 0, b = 1, c = 1;
            for (int i = 3; i <= n; i++)
            {
                int next = a + b + c;
                a = b;
                b = c;
                c = next;
            }
            return c;
        }
    }
}

// 746. Min cost climbing stairs
namespace LeetCode75Sample.ClimbingCost
{
    /// <summary>Pay for the stair you leave, including the final jump.</summary>
    public class Solution
    {
        /// <summary>Positions zero and one are free starting points. Reach i from i-1 or i-2.</summary>
        public int MinCostClimbingStairs(int[] cost)
        {
            int a = 0, b = 0;
            for (int i = 2; i <= cost.Length; i++)
            {
                int next = Math.Min(a + cost[i - 2], b + cost[i - 1]);
                a = b;
                b = next;
            }
            return b;
        }
    }
}

// 198. House robber
namespace LeetCode75Sample.HouseRobber
{
    /// <summary>Find the largest total from nonadjacent houses.</summary>
    public class Solution
    {
        /// <summary>Computes the best payout in one pass, leaving the amounts unchanged.</summary>
        /// <param name="nums">One to 100 houses in street order, each worth 0 to 400.</param>
        /// <returns>The maximum sum achievable without taking neighboring houses.</returns>
        /// <remarks>Before each house, <c>best</c> covers the houses already
        /// visited. <c>previous</c> covers that prefix without its last house.
        /// Keeping just these two totals makes the extra space constant.</remarks>
        public int Rob(int[] nums)
        {
            int previous = 0, best = 0;
            for (int i = 0; i < nums.Length; i++)
            {
                // Skipping i keeps best. Taking i rules out i - 1, so add
                // its value to the best total from before that neighbor.
                int next = Math.Max(best, previous + nums[i]);
                previous = best;
                best = next;
            }
            return best;
        }
    }
}

// 790. Domino and tromino tiling
namespace LeetCode75Sample.Tilings
{
    /// <summary>Eliminate the two symmetric gaps from the tiling recurrence.</summary>
    public class Solution
    {
        /// <summary>A complete board has twice the previous count plus the count three columns back.</summary>
        public int NumTilings(int n)
        {
            if (n < 3) return n;
            int a = 1, b = 1, c = 2;
            for (int i = 3; i <= n; i++)
            {
                int next = (int)((2L * c + a) % 1000000007L);
                a = b;
                b = c;
                c = next;
            }
            return c;
        }
    }
}

// 62. Unique paths
namespace LeetCode75Sample.UniquePaths
{
    /// <summary>Paths enter a cell from above or from the left.</summary>
    public class Solution
    {
        /// <summary>At j the old entry is the number arriving from above.
        /// Its left neighbor already belongs to this row. The first column stays one.</summary>
        internal static void Advance(int[] row)
        {
            for (int j = 1; j < row.Length; j++)
            {
                row[j] += row[j - 1];
            }
        }

        /// <summary>Only right moves reach the first row. Each sweep adds one down move.</summary>
        public int UniquePaths(int m, int n)
        {
            int[] paths = Enumerable.Repeat(1, n).ToArray();
            for (int i = 1; i < m; i++)
                Advance(paths);
            return paths[n - 1];
        }
    }
}

// 1143. Longest common subsequence
namespace LeetCode75Sample.LongestSubsequence
{
    /// <summary>Save the diagonal before overwriting a row.</summary>
    public class Solution
    {
        /// <summary>Match equal last characters. Otherwise discard one endpoint and keep the longer subsequence.</summary>
        internal static int Cell(int diagonal, int left, int above, bool same) =>
            same ? diagonal + 1 : Math.Max(left, above);

        /// <summary>Row j starts above the current cell. Row j-1 is already on this row.</summary>
        public int LongestCommonSubsequence(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0];
                // The empty prefix has no shared letters.
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Cell(diagonal, row[j - 1], above, a[i - 1] == b[j - 1]);
                    diagonal = above;
                }
            }
            return row[b.Length];
        }
    }
}

// 714. Best time to buy and sell stock with transaction fee
namespace LeetCode75Sample.StockFee
{
    /// <summary>Keep the best profit with and without a share.</summary>
    public class Solution
    {
        /// <summary>Either keep the cash or sell a share. The fee is paid only when selling.</summary>
        internal static int Sell(int cash, int held, int price, int fee) => Math.Max(cash, held + price - fee);

        /// <summary>Use yesterday's cash to buy, so one transaction cannot fund itself.</summary>
        public int MaxProfit(int[] prices, int fee)
        {
            int cash = 0, held = -prices[0];
            for (int i = 1; i < prices.Length; i++)
            {
                int next = Sell(cash, held, prices[i], fee);
                held = Math.Max(held, cash - prices[i]);
                cash = next;
            }
            return cash;
        }
    }
}

// 72. Edit distance
namespace LeetCode75Sample.EditDistance
{
    /// <summary>Save the diagonal before overwriting a row.</summary>
    public class Solution
    {
        /// <summary>Equal characters need no edit. Otherwise pay once for insertion, deletion or replacement.</summary>
        internal static int Cell(int diagonal, int left, int above, bool same) =>
            same ? diagonal : 1 + Math.Min(diagonal, Math.Min(left, above));

        /// <summary>Row j starts above the current cell. Row j-1 is already on this row.</summary>
        public int MinDistance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Cell(diagonal, row[j - 1], above, a[i - 1] == b[j - 1]);
                    diagonal = above;
                }
            }
            return row[b.Length];
        }
    }
}
