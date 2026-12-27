"""Add proof observations to temporary copies of the actual sample sources."""
import re
from textwrap import dedent, indent


def arguments(line, extra):
    """Append observer parameters to a declaration or its corresponding call."""
    before, end = line.rsplit(")", 1)
    return line, before + ", " + extra + ")" + end


def after(line, statements):
    return line, line + "\n" + dedent(statements).strip()


def loop(header, statements):
    anchor = header + "\n{"
    return anchor, anchor + "\n" + indent(dedent(statements).strip(), "    ")


# Each insertion is scoped to one problem. No algorithm body is maintained here.
OBSERVATIONS = {
    "GuessNumber": [
        loop("while (lo < hi)", """
            Prove.Invariant(1 <= lo && lo <= Pick && Pick <= hi && hi <= n);
            Prove.Decreases(hi - lo);
        """),
    ],
    "SuccessfulPairs": [
        loop("while (lo < hi)", """
            Prove.Invariant(0 <= lo && lo <= hi && hi <= potions.Length);
            Prove.Invariant(lo == 0 || (long)potions[lo - 1] * spell < success);
            Prove.Invariant(hi == potions.Length || (long)potions[hi] * spell >= success);
            Prove.Decreases(hi - lo);
        """),
    ],
    "FindPeak": [
        loop("while (lo < hi)", """
            Prove.Invariant(0 <= lo && lo <= hi && hi < nums.Length);
            Prove.Invariant(lo == 0 || nums[lo - 1] < nums[lo]);
            Prove.Invariant(hi == nums.Length - 1 || nums[hi] > nums[hi + 1]);
            Prove.Decreases(hi - lo);
        """),
    ],
    "CountingBits": [
        loop("for (int i = 1; i < counts.Length; i++)", """
            Prove.Invariant(1 <= i && i <= counts.Length);
            Prove.Invariant(counts[0] == 0);
            Prove.Invariant(Contract.ForAll(1, i, j =>
                0 <= counts[j] && counts[j] <= j && counts[j] == (long)counts[j / 2] + j % 2));
            Prove.Decreases(counts.Length - i);
        """),
    ],
    "SingleNumber": [
        arguments("public int SingleNumber(int[] nums)", "int mask, bool[] parity"),
        loop("for (int i = 0; i < nums.Length; i++)", """
            Prove.Invariant(((unique & mask) != 0) == parity[i]);
        """),
    ],
    "MinimumFlips": [
        arguments("public int MinFlips(int a, int b, int c)", "int[] costs"),
        loop("for (int i = 0; i < 30; i++)", """
            Prove.Invariant(flips == costs[i]);
        """),
    ],
    "Tribonacci": [
        arguments("public int Tribonacci(int n)", "int[] terms"),
        loop("for (int i = 3; i <= n; i++)", """
            Prove.Invariant(3 <= i && i <= n + 1);
            Prove.Invariant(a == terms[i - 3] && b == terms[i - 2] && c == terms[i - 1]);
            Prove.Decreases(n + 1 - i);
        """),
    ],
    "ClimbingCost": [
        arguments("public int MinCostClimbingStairs(int[] cost)", "int[] best"),
        loop("for (int i = 2; i <= cost.Length; i++)", """
            Prove.Invariant(2 <= i && i <= cost.Length + 1);
            Prove.Invariant(a == best[i - 2] && b == best[i - 1]);
            Prove.Decreases(cost.Length + 1 - i);
        """),
    ],
    "Tilings": [
        arguments("public int NumTilings(int n)", "int[] ways"),
        loop("for (int i = 3; i <= n; i++)", """
            Prove.Invariant(3 <= i && i <= n + 1);
            Prove.Invariant(a == ways[i - 3] && b == ways[i - 2] && c == ways[i - 1]);
            Prove.Decreases(n + 1 - i);
        """),
    ],
    "UniquePaths": [
        arguments("internal static void Advance(int[] row)", "int[] expected"),
        arguments("public int UniquePaths(int m, int n)", "int[][] rows"),
        arguments("Advance(paths);", "rows[i]"),
        loop("for (int j = 1; j < row.Length; j++)", """
            Prove.Invariant(1 <= j && j <= row.Length);
            Prove.Invariant(Contract.ForAll(0, j, k => row[k] == expected[k]));
            Prove.Invariant(Contract.ForAll(j, row.Length, k =>
                expected[k] == (long)expected[k - 1] + row[k]));
            Prove.Modifies(row, 1, row.Length);
            Prove.Decreases(row.Length - j);
        """),
    ],
    "StockFee": [
        arguments("public int MaxProfit(int[] prices, int fee)", "int[] flat, int[] owned"),
        loop("for (int i = 1; i < prices.Length; i++)", """
            Prove.Invariant(1 <= i && i <= prices.Length);
            Prove.Invariant(cash == flat[i - 1] && held == owned[i - 1]);
            Prove.Decreases(prices.Length - i);
        """),
    ],
    "KthLargest": [
        loop("while (high - low > 1)", """
            Prove.Invariant(-10000 <= low && low < high && high <= 10001);
            Prove.Invariant(Above(nums, low - 1) >= k);
            Prove.Invariant(Above(nums, high - 1) < k);
            Prove.Decreases(high - low);
        """),
    ],
    "SmallestInfiniteSet": [
        after("private readonly bool[] missing = new bool[1001];", """
            internal bool[] Missing => missing;
        """),
        loop("for (int i = 0; i < removed.Length; i++)", """
            Prove.Invariant(Contract.ForAll(0, i, j => removed[j]));
        """),
    ],
    "PairSum": [
        loop("for (int i = 0; i < sums.Length; i++)", """
            Prove.Invariant(Contract.ForAll(0, i, j => sums[j] == (long)values[j] + values[values.Length - 1 - j]));
        """),
    ],
    "DailyTemperatures": [
        arguments("internal static int Wait(int[] t, int[] waits, int day)", "int k"),
        arguments("public int[] DailyTemperatures(int[] t)", "int k"),
        arguments("waits[i] = Wait(t, waits, i);", "k"),
        loop("while (next < t.Length && t[next] <= t[day])", """
            Prove.Invariant(day < next && next <= t.Length);
            Prove.Invariant(k <= day || k >= next || t[k] <= t[day]);
            Prove.Decreases(t.Length - next);
        """),
        loop("for (int i = t.Length - 1; i >= 0; i--)", """
            Prove.Invariant(-1 <= i && i < t.Length);
            // For every solved day, k cannot be a warmer day we skipped.
            Prove.Invariant(Contract.ForAll(i + 1, t.Length, j =>
                0 <= waits[j] && waits[j] < t.Length - j &&
                (waits[j] == 0 || t[j + waits[j]] > t[j]) &&
                (k <= j || waits[j] != 0 && j + waits[j] <= k || t[k] <= t[j])));
            Prove.Decreases(i + 1);
        """),
    ],
    "StockSpan": [
        arguments("internal static int Span(int[] history, int[] widths, int n, int price)", "int k"),
        arguments("public int Next(int price)", "int k"),
        arguments("int span = Span(prices, spans, count, price);", "k"),
        after("private int count;", """
            internal int[] Prices => prices;
            internal int[] Spans => spans;
            internal int Used => count;
        """),
        loop("while (start > 0 && history[start - 1] <= price)", """
            Prove.Invariant(0 <= start && start <= n);
            Prove.Invariant(k < start || k >= n || history[k] <= price);
            Prove.Decreases(start);
        """),
    ],
    "RemoveStars": [
        arguments("public string RemoveStars(string s)", "int[] depth, int p"),
        after("int size = 0;", """
            bool survives = s[p] != '*' && Contract.ForAll(
                p + 1, depth.Length, j => depth[j] > depth[p]);
        """),
        loop("for (int i = 0; i < s.Length; i++)", """
            Prove.Invariant(size == depth[i] && 0 <= size && size <= i);
            Prove.Invariant(!survives || i <= p || 0 <= depth[p] && depth[p] < size && depth[p] < stack.Length && stack[depth[p]] == s[p]);
            Prove.Modifies(stack, 0, stack.Length);
        """),
    ],
    "RecentCounter": [
        after("private int first, used;", """
            internal int[] Times => times;
            internal int First => first;
            internal int Used => used;
        """),
        loop("while (history[i] < t - 3000)", """
            Prove.Invariant(0 <= i && i <= end && history[end] == t);
            Prove.Invariant(Contract.ForAll(0, i, j => history[j] < t - 3000));
            Prove.Decreases(end - i);
        """),
    ],
}


def prepare(sources, destination):
    """Require exactly one match for each insertion, even after a sample edit."""
    destination.mkdir()
    pending = set(OBSERVATIONS)
    for source in sources.glob("*.cs"):
        parts = source.read_text().split("namespace LeetCode75Sample.")
        for i in range(1, len(parts)):
            problem = parts[i].splitlines()[0]
            if problem not in OBSERVATIONS:
                continue
            pending.remove(problem)
            for anchor, expanded in OBSERVATIONS[problem]:
                # Match the entire line (and opening brace for a loop).
                pattern = r"^([ \t]*)" + r"\n\1".join(map(re.escape, anchor.splitlines())) + "$"
                parts[i], count = re.subn(pattern, lambda m: indent(expanded, m[1]),
                                          parts[i], flags=re.MULTILINE)
                if count != 1:
                    raise ValueError(f"{problem}: expected one occurrence of {anchor!r}, found {count}")
        text = "namespace LeetCode75Sample.".join(parts)
        if "Contract." in text:
            text = "using System.Diagnostics.Contracts;\n" + text
        (destination / source.name).write_text(text)
    if pending:
        raise ValueError(f"Missing solutions for {sorted(pending)}")
