using System;

// 739. Daily temperatures
namespace LeetCode75Sample.DailyTemperatures
{
    /// <summary>Jump across days already known to be no warmer.</summary>
    public class Solution
    {
        /// <summary>Search a solved suffix. A zero wait means even the rest of the suffix is too cold.</summary>
        internal static int Wait(int[] t, int[] waits, int day)
        {
            int next = day + 1;
            while (next < t.Length && t[next] <= t[day])
            {
                if (waits[next] == 0) return 0;
                next += waits[next];
            }
            return next == t.Length ? 0 : next - day;
        }

        /// <summary>Walking backwards makes every jump available by the time it is needed.</summary>
        public int[] DailyTemperatures(int[] t)
        {
            var waits = new int[t.Length];
            for (int i = t.Length - 1; i >= 0; i--)
            {
                waits[i] = Wait(t, waits, i);
            }
            return waits;
        }
    }
}

// 901. Online stock span
namespace LeetCode75Sample.StockSpan
{
    /// <summary>Summarize a run of cheaper prices by its length.</summary>
    public partial class StockSpanner
    {
        private readonly int[] prices = new int[10000];
        private readonly int[] spans = new int[10000];
        private int count;

        /// <summary>Every jump bypasses a block whose prices are at most its last price.</summary>
        internal static int Span(int[] history, int[] widths, int n, int price)
        {
            int start = n;
            while (start > 0 && history[start - 1] <= price)
            {
                start -= widths[start - 1];
            }
            return n - start + 1;
        }

        /// <summary>Include today and save its span as a shortcut for subsequent calls.</summary>
        public int Next(int price)
        {
            int span = Span(prices, spans, count, price);
            prices[count] = price;
            spans[count] = span;
            count++;
            return span;
        }
    }
}
