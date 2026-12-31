using System;
using System.Diagnostics.Contracts;

// 739. Daily temperatures
namespace LeetCode75Sample.DailyTemperatures
{
    static class Proof
    {
        /// <summary>Check every starting day against any possible earlier challenger k.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FirstWarmer(int[] t, int day, int k)
        {
            Prove.Assume(Prove.LengthBetween(t, 1, 100000));
            Prove.Assume(0 <= day && day < t.Length && 0 <= k && k < t.Length);
            Prove.ReadOnly(t);
            int[] waits = new Solution().DailyTemperatures(t);
            int d = waits[day];
            return waits.Length == t.Length && 0 <= d && d < t.Length - day &&
                (d == 0 || t[day + d] > t[day]) &&
                (k <= day || d != 0 && day + d <= k || t[k] <= t[day]);
        }
    }
}

// 901. Online stock span
namespace LeetCode75Sample.StockSpan
{
    public partial class StockSpanner
    {
        internal int[] Prices => prices;
        internal int[] Spans => spans;
        internal int Used => count;
    }

    static class Proof
    {
        /// <summary>The two histories start empty and have room for all legal calls.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EmptySpans()
        {
            var stock = new StockSpanner();
            return stock.Used == 0 && stock.Prices.Length == 10000 && stock.Spans.Length == 10000 &&
                stock.Prices != stock.Spans;
        }

        /// <summary>Given valid historical blocks, the computed suffix includes all ties and stops at the previous strictly larger price.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LongestSuffix(StockSpanner stock, int price, int k)
        {
            int[] a = stock.Prices, spans = stock.Spans;
            int n = stock.Used;
            Prove.Assume(a != spans);
            Prove.Assume(0 <= k && k <= n);
            Prove.Assume(0 <= n && n < 10000 && a.Length == 10000 && spans.Length == 10000);
            Prove.Assume(Contract.ForAll(0, n, i => 1 <= spans[i] && spans[i] <= i + 1 &&
                (k < i + 1 - spans[i] || k >= i || a[k] <= a[i])));
            int oldPrice = a[k], oldSpan = spans[k];
            int width = stock.Next(price);
            int first = n + 1 - width;
            return stock.Used == n + 1 && stock.Prices[n] == price && stock.Spans[n] == width &&
                (k == n || stock.Prices[k] == oldPrice && stock.Spans[k] == oldSpan) &&
                0 <= first && first <= n && (first == 0 || a[first - 1] > price) &&
                (k < first || k >= n || oldPrice <= price);
        }
    }
}
