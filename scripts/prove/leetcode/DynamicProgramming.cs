using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 1137. N th tribonacci number
namespace LeetCode75Sample.Tribonacci
{
    static class Proof
    {
        /// <summary>The three starting values and the recurrence uniquely determine every legal answer.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ThreeTerms(int n)
        {
            Prove.Assume(0 <= n && n <= 37);
            var terms = new long[38];
            terms[1] = terms[2] = 1;
            for (int i = 3; i < terms.Length; i++)
                terms[i] = terms[i - 3] + terms[i - 2] + terms[i - 1];
            return new Solution().Tribonacci(n) == terms[n];
        }
    }
}

// 746. Min cost climbing stairs
namespace LeetCode75Sample.ClimbingCost
{
    static class Proof
    {
        /// <summary>The optimum at each landing is the cheaper of its two possible last jumps.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LastJump(int[] cost, int[] best)
        {
            Prove.Assume(Prove.LengthBetween(cost, 2, 1000));
            Prove.Assume(Prove.AllBetween(cost, 0, 999));
            Prove.Assume(best.Length == cost.Length + 1 && best[0] == 0 && best[1] == 0);
            Prove.Assume(Prove.AllBetween(best, 0, 999000));
            Prove.Assume(Contract.ForAll(2, best.Length, i => best[i] == Math.Min(best[i - 1] + cost[i - 1], best[i - 2] + cost[i - 2])));
            return new Solution().MinCostClimbingStairs(cost) == best[cost.Length];
        }
    }
}

// 198. House robber
namespace LeetCode75Sample.HouseRobber
{
    static class Proof
    {
        /// <summary>Checks both feasibility and optimality for one more house.</summary>
        /// <remarks>A total larger than both choices would satisfy the inequalities
        /// alone. Equality with one choice rules out that impossible payout.</remarks>
        static bool OptimalChoice(int earlier, int skip, int cash, int total)
        {
            long take = (long)earlier + cash;
            return total >= skip && total >= take && (total == skip || total == take);
        }

        /// <summary>Builds a reference table with one entry per prefix.</summary>
        /// <remarks>Slot k + 1 covers the first k houses. Two zeroes let us
        /// skip the neighbor even at the first house. The prover checks the
        /// choice and the payout bound for every completed entry.</remarks>
        static int[] PrefixTotals(int[] nums)
        {
            var totals = new int[nums.Length + 2];
            for (int i = 0; i < nums.Length; i++)
            {
                Prove.Invariant(totals[0] == 0 && totals[1] == 0);
                Prove.Invariant(0 <= totals[i] && totals[i] <= totals[i + 1] && totals[i + 1] <= 400 * i);
                Prove.Invariant(Contract.ForAll(0, i, k =>
                    OptimalChoice(totals[k], totals[k + 1], nums[k], totals[k + 2])));

                int skip = totals[i + 1], take = totals[i] + nums[i];
                totals[i + 2] = skip >= take ? skip : take;
            }
            return totals;
        }

        /// <summary>Proves that no legal selection earns more than Rob returns.</summary>
        /// <remarks>The prover chooses any legal Boolean mask. Rob never sees the mask,
        /// so the same answer must beat or tie every possible competitor.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool UpperBound(int[] nums, bool[] chosen)
        {
            Prove.Assume(Prove.LengthBetween(nums, 1, 100));
            Prove.Assume(Prove.AllBetween(nums, 0, 400));
            Prove.Assume(chosen.Length == nums.Length);
            Prove.Assume(Contract.ForAll(1, chosen.Length, i => !chosen[i - 1] || !chosen[i]));
            Prove.ReadOnly(nums);

            int[] totals = PrefixTotals(nums);
            int result = new Solution().Rob(nums);
            Contract.Assert(result == totals[nums.Length + 1]);

            // Upper bound. If the previous house was skipped, the same plan
            // also fits in the shorter prefix.
            int sum = 0;
            for (int i = 0; i < nums.Length; i++)
            {
                Prove.Invariant(0 <= sum && sum <= 400 * i);
                Prove.Invariant(sum <= totals[i + 1]);
                Prove.Invariant((i > 0 && chosen[i - 1]) || sum <= totals[i]);
                if (chosen[i]) sum += nums[i];
            }

            return sum <= result;
        }

        /// <summary>Constructs a legal selection that earns the reported amount.</summary>
        /// <remarks>After each decision, money already collected plus the optimum
        /// for the remaining prefix must still equal the original answer.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool Attainable(int[] nums)
        {
            Prove.Assume(Prove.LengthBetween(nums, 1, 100));
            Prove.Assume(Prove.AllBetween(nums, 0, 400));
            Prove.ReadOnly(nums);

            int[] totals = PrefixTotals(nums);
            int result = new Solution().Rob(nums);
            Contract.Assert(result == totals[nums.Length + 1]);

            // Attainability. Walk backwards, skipping the neighbor whenever
            // we collect a house. Both empty prefixes have total zero.
            int left = nums.Length, collected = 0;
            int lastPicked = nums.Length + 1;
            while (left > 0)
            {
                // Taking the first house can move one step past the empty prefix.
                Prove.Invariant(-1 <= left);
                Prove.Invariant(left < lastPicked);
                Prove.Invariant(0 <= collected && collected <= 400 * (nums.Length - left));
                Prove.Invariant((long)collected + totals[left + 1] == result);
                // A tie lets us skip. A strict increase forces the final house.
                if (totals[left + 1] == totals[left])
                    left--;
                else
                {
                    int index = left - 1;
                    Contract.Assert(index + 1 < lastPicked);
                    lastPicked = index;
                    collected += nums[index];
                    left -= 2;
                }
            }
            return collected == result;
        }
    }
}

// 790. Domino and tromino tiling
namespace LeetCode75Sample.Tilings
{
    static class Proof
    {
        /// <summary>Compare the rolling registers with the unique modular sequence, including widths one and two.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BoardRecurrence(int n, int[] ways)
        {
            Prove.Assume(1 <= n && n <= 1000);
            Prove.Assume(ways.Length == n + 3 && ways[0] == 1 && ways[1] == 1 && ways[2] == 2);
            Prove.Assume(Contract.ForAll(0, ways.Length, i => 0 <= ways[i] && ways[i] < 1000000007));
            Prove.Assume(Contract.ForAll(3, ways.Length, i => ways[i] == (ways[i - 3] + 2L * ways[i - 1]) % 1000000007L));
            return new Solution().NumTilings(n) == ways[n];
        }

        // The low two bits describe this column and the next two describe
        // the following column. A tile must cover the first vacant cell.
        static int Place(int mask, int target, int tile)
        {
            int first = (mask & 1) == 0 ? 1 : 2;
            if ((mask & tile) != 0 || (tile & first) == 0) return 0;
            int filled = mask | tile;
            // If a cell remains, the top horizontal domino was placed first.
            // Only the bottom horizontal domino fits the remaining two cells.
            if ((filled & 3) != 3)
            {
                if ((filled & 10) != 0) return 0;
                filled |= 10;
            }
            return (filled >> 2) == target ? 1 : 0;
        }

        static int Choices(int mask, int target)
        {
            if (mask == 3) return target == 0 ? 1 : 0;
            // One vertical and two horizontal dominoes, then all four L shapes.
            return Place(mask, target, 3) + Place(mask, target, 5) + Place(mask, target, 10)
                + Place(mask, target, 7) + Place(mask, target, 11)
                + Place(mask, target, 13) + Place(mask, target, 14);
        }

        static long Next(int target, long clear, long top, long bottom, long both) =>
            Choices(0, target) * clear + Choices(1, target) * top +
            Choices(2, target) * bottom + Choices(3, target) * both;

        // Three exact column extensions yield an identity with integer
        // coefficients. It therefore holds for residues modulo 1,000,000,007.
        static bool FromMask(int mask)
        {
            long a = Choices(mask, 0);
            long b = Choices(mask, 1);
            long c = Choices(mask, 2);
            long d = Choices(mask, 3);
            long second = Next(0, a, b, c, d);
            long top = Next(1, a, b, c, d);
            long bottom = Next(2, a, b, c, d);
            long filled = Next(3, a, b, c, d);
            long third = Next(0, second, top, bottom, filled);
            return third == 2 * second + (mask == 0 ? 1 : 0) &&
                (mask != 0 || a == 1 && second == 2);
        }

        // Each incoming tiling has exactly one of the four frontier masks.
        [Prove, NoThrow, NoOverflow]
        static bool TilingFrontier() =>
            FromMask(0) && FromMask(1) && FromMask(2) && FromMask(3);
    }
}

// 62. Unique paths
namespace LeetCode75Sample.UniquePaths
{
    static class Proof
    {
        [Prove, NoThrow, NoOverflow]
        static bool GridPaths(int m, int n, int[] rows)
        {
            Prove.Assume(1 <= m && m <= 100 && 1 <= n && n <= 100 && rows.Length == 128 * (m - 1) + n);
            Prove.Assume(Contract.ForAll(0, n, j => rows[j] == 1));
            Prove.Assume(Contract.ForAll(0, rows.Length, k => (k & 127) != 0 || rows[k] == 1));
            Prove.Assume(Contract.ForAll(0, rows.Length, k =>
                k < 128 || (k & 127) == 0 || (k & 127) >= n || rows[k] == (long)rows[k - 128] + rows[k - 1]));
            return new Solution().UniquePaths(m, n) == rows[128 * (m - 1) + n - 1];
        }
    }
}

// 1143. Longest common subsequence
namespace LeetCode75Sample.LongestSubsequence
{
    static class Proof
    {
        /// <summary>Match equal last characters. Otherwise discard one endpoint and keep the longer subsequence.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BestSubsequence(int diagonal, int left, int above, bool same)
        {
            Prove.Assume(0 <= diagonal && diagonal <= 1000);
            Prove.Assume(0 <= left && left <= 1000);
            Prove.Assume(0 <= above && above <= 1000);
            int value = Solution.Cell(diagonal, left, above, same);
            return same ? value == diagonal + 1 :
                value >= left && value >= above && (value == left || value == above);
        }

        [Prove, NoThrow, NoOverflow]
        static bool LongestSubsequenceTable(string a, string b, int[] table)
        {
            Prove.Assume(a.Length <= 1000 && b.Length <= 1000);
            Prove.Assume(table.Length == 1024 * a.Length + b.Length + 1);
            Prove.Assume(Contract.ForAll(0, b.Length + 1, j => table[j] == 0));
            Prove.Assume(Contract.ForAll(0, table.Length, k => (k & 1023) != 0 || table[k] == 0));
            Prove.Assume(Contract.ForAll(0, table.Length, k =>
                (k & 1023) > b.Length || 0 <= table[k] && table[k] <= 1000));
            Prove.Assume(Contract.ForAll(0, table.Length, k =>
                k < 1024 || (k & 1023) == 0 || (k & 1023) > b.Length ||
                table[k] == (a[(k >> 10) - 1] == b[(k & 1023) - 1]
                        ? 1L + table[k - 1025]
                        : Math.Max(table[k - 1], table[k - 1024]))));
            return new Solution().LongestCommonSubsequence(a, b) == table[table.Length - 1];
        }
    }
}

// 714. Best time to buy and sell stock with transaction fee
namespace LeetCode75Sample.StockFee
{
    static class Proof
    {
        /// <summary>The cash result bounds both legal choices and attains one of them.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool CashChoice(int cash, int held, int price, int fee)
        {
            Prove.Assume(0 <= cash && cash <= 1250000000);
            Prove.Assume(-50000 <= held && held <= 1250000000);
            Prove.Assume(1 <= price && price <= 50000);
            Prove.Assume(0 <= fee && fee <= 50000);
            int next = Solution.Sell(cash, held, price, fee);
            int sale = held + price - fee;
            return cash <= next && sale <= next && (next == cash || next == sale);
        }

        /// <summary>The two states cover all legal final actions. A completed trade ends with no stock.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool TradingHistory(int[] prices, int fee, int[] flat, int[] owned)
        {
            int n = prices.Length;
            Prove.Assume(1 <= n && n <= 50000 && 0 <= fee && fee < 50000);
            Prove.Assume(Contract.ForAll(0, n, i => 1 <= prices[i] && prices[i] < 50000));
            Prove.Assume(flat.Length == n && owned.Length == n && flat[0] == 0 && owned[0] == -prices[0]);
            Prove.Assume(Contract.ForAll(0, n, i => 0 <= flat[i] && flat[i] <= 1250000000 &&
                -50000 <= owned[i] && owned[i] <= 1250000000));
            Prove.Assume(Contract.ForAll(1, n, i =>
                flat[i] == Math.Max(flat[i - 1], owned[i - 1] + prices[i] - fee) &&
                owned[i] == Math.Max(owned[i - 1], flat[i - 1] - prices[i])));
            return new Solution().MaxProfit(prices, fee) == flat[n - 1];
        }
    }
}

// 72. Edit distance
namespace LeetCode75Sample.EditDistance
{
    static class Proof
    {
        /// <summary>Equal characters need no edit. Otherwise pay once for insertion, deletion or replacement.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool CheapestEdit(int diagonal, int left, int above, bool same)
        {
            Prove.Assume(0 <= diagonal && diagonal <= 500);
            Prove.Assume(0 <= left && left <= 500);
            Prove.Assume(0 <= above && above <= 500);
            int value = Solution.Cell(diagonal, left, above, same);
            return same ? value == diagonal :
                value <= left + 1 && value <= above + 1 && value <= diagonal + 1 && (value == left + 1 || value == above + 1 || value == diagonal + 1);
        }

        [Prove, NoThrow, NoOverflow]
        static bool EditDistanceTable(string a, string b, int[] table)
        {
            Prove.Assume(a.Length <= 500 && b.Length <= 500);
            Prove.Assume(table.Length == 1024 * a.Length + b.Length + 1);
            Prove.Assume(Contract.ForAll(0, b.Length + 1, j => table[j] == j));
            Prove.Assume(Contract.ForAll(0, table.Length, k => (k & 1023) != 0 || table[k] == (k >> 10)));
            Prove.Assume(Contract.ForAll(0, table.Length, k =>
                (k & 1023) > b.Length || 0 <= table[k] && table[k] <= 500));
            Prove.Assume(Contract.ForAll(0, table.Length, k =>
                k < 1024 || (k & 1023) == 0 || (k & 1023) > b.Length ||
                table[k] == (a[(k >> 10) - 1] == b[(k & 1023) - 1]
                        ? table[k - 1025]
                        : 1L + Math.Min(table[k - 1025], Math.Min(table[k - 1], table[k - 1024])))));
            return new Solution().MinDistance(a, b) == table[table.Length - 1];
        }
    }
}
