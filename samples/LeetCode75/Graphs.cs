using System;
using System.Collections.Generic;
using System.Numerics;

// 841. Keys and rooms
namespace LeetCode75Sample.KeysAndRooms
{
    /// <summary>Mark a room as soon as a key makes it reachable.</summary>
    public class Solution
    {
        /// <summary>Return true once per room, even if many keys lead there.</summary>
        internal static bool Discover(bool[] seen, int room)
        {
            if (seen[room]) return false;
            seen[room] = true;
            return true;
        }

        /// <summary>Return the remaining count. A change signals that the key must be scheduled.</summary>
        internal static int Unlock(bool[] seen, int key, int left) =>
            Discover(seen, key) ? left - 1 : left;

        /// <summary>Start with room zero unlocked and inspect each reachable key ring once.</summary>
        public bool CanVisitAllRooms(IList<IList<int>> rooms)
        {
            var seen = new bool[rooms.Count];
            var work = new Stack<int>();
            work.Push(0);
            seen[0] = true;
            int left = rooms.Count - 1;
            while (work.TryPop(out int room))
                foreach (int key in rooms[room])
                {
                    int remaining = Unlock(seen, key, left);
                    if (remaining != left) work.Push(key);
                    left = remaining;
                }
            return left == 0;
        }
    }
}

// 547. Number of provinces
namespace LeetCode75Sample.Provinces
{
    /// <summary>Start one traversal for each city still outside all earlier components.</summary>
    public class Solution
    {
        /// <summary>An unmarked seed represents one new component.</summary>
        internal static int CountSeed(int groups, bool marked) =>
            groups + (marked ? 0 : 1);

        /// <summary>Only an edge to an unseen city extends the current province.</summary>
        internal static bool Expand(int edge, bool visited) => edge == 1 && !visited;

        /// <summary>Each completed flood fills one whole connected component.</summary>
        public int FindCircleNum(int[][] isConnected)
        {
            int n = isConnected.Length, groups = 0;
            var seen = new bool[n];
            var work = new Stack<int>();
            for (int start = 0; start < n; start++)
            {
                groups = CountSeed(groups, seen[start]);
                if (seen[start]) continue;
                seen[start] = true;
                work.Push(start);
                while (work.TryPop(out int city))
                    for (int j = 0; j < n; j++)
                        if (Expand(isConnected[city][j], seen[j]))
                        {
                            seen[j] = true;
                            work.Push(j);
                        }
            }
            return groups;
        }
    }
}

// 1466. Reorder routes to make all paths lead to the city zero
namespace LeetCode75Sample.ReorderRoutes
{
    /// <summary>Root the underlying undirected tree at zero and charge outward edges.</summary>
    public class Solution
    {
        /// <summary>The edge back to the parent was already accounted for.</summary>
        internal static int Charge(int total, int city, int parent, int next, int source) =>
            total + (next == parent ? 0 : Cost(city, source));

        /// <summary>Crossing a road from its original source points away from the capital.</summary>
        internal static int Cost(int parent, int source) => parent == source ? 1 : 0;

        /// <summary>Every subtree has a unique road to its parent. Its orientation is forced.</summary>
        public int MinReorder(int n, int[][] connections)
        {
            var graph = new List<(int, int)>[n];
            for (int i = 0; i < n; i++) graph[i] = new();
            foreach (var road in connections)
            {
                graph[road[0]].Add((road[1], road[0]));
                graph[road[1]].Add((road[0], road[0]));
            }
            var work = new Stack<(int, int)>();
            work.Push((0, -1));
            int total = 0;
            while (work.TryPop(out var item))
            {
                var (city, parent) = item;
                foreach (var (next, source) in graph[city])
                {
                    total = Charge(total, city, parent, next, source);
                    if (next != parent) work.Push((next, city));
                }
            }
            return total;
        }
    }
}

// 399. Evaluate division
namespace LeetCode75Sample.EvaluateDivision
{
    /// <summary>Represent each known ratio as a directed edge and add its reciprocal.</summary>
    public class Solution
    {
        /// <summary>An unknown name has no ratio, even to itself. A known name divided by itself is one.</summary>
        internal static int Initial(bool known, bool same) => !known ? -1 : same ? 1 : 0;

        // Store each positive binary64 value as an exact fraction. Even an
        // unrepresentable intermediate reciprocal can later cancel out.
        private static Tuple<BigInteger, BigInteger> Fraction(double value)
        {
            int shift = 52 - Math.ILogB(value);
            return new(new BigInteger(Math.ScaleB(value, shift)), BigInteger.One << shift);
        }

        internal static int UnitExponent(int exponent) => Math.Max(-1074, exponent - 52);

        internal static bool RoundUp(int comparison, bool even) =>
            comparison > 0 || (comparison == 0 && !even);

        private static double Rounded(BigInteger numerator, BigInteger denominator)
        {
            int exponent = (int)(numerator.GetBitLength() - denominator.GetBitLength());
            if ((numerator << Math.Max(0, -exponent)) < (denominator << Math.Max(0, exponent)))
                exponent--;
            int unit = UnitExponent(exponent);
            numerator <<= Math.Max(0, -unit);
            denominator <<= Math.Max(0, unit);
            var significand = BigInteger.DivRem(numerator, denominator, out var remainder);
            if (RoundUp(Math.Sign((remainder + remainder).CompareTo(denominator)), significand.IsEven)) significand += BigInteger.One;
            return Math.ScaleB((double)significand, unit);
        }

        // Each label is the exact ratio from the source. A first discovery
        // always extends a simple path, so at most one factor per edge is needed.
        private static void Extend(Dictionary<string, Tuple<BigInteger, BigInteger>> labels,
            string source, string from, string to, BigInteger num, BigInteger den)
        {
            if (from == source) labels[from] = new(BigInteger.One, BigInteger.One);
            if (labels.ContainsKey(from) && !labels.ContainsKey(to))
            {
                var prefix = labels[from];
                labels[to] = new(prefix.Item1 * num, prefix.Item2 * den);
            }
        }

        private static double Query(IList<IList<string>> equations,
            Tuple<BigInteger, BigInteger>[] weights, string source, string target)
        {
            var labels = new Dictionary<string, Tuple<BigInteger, BigInteger>>();
            for (int pass = 0; pass < weights.Length; pass++)
            {
                for (int i = 0; i < weights.Length; i++)
                {
                    var edge = equations[i];
                    var weight = weights[i];
                    Extend(labels, source, edge[0], edge[1], weight.Item1, weight.Item2);
                    Extend(labels, source, edge[1], edge[0], weight.Item2, weight.Item1);
                }
            }
            int answer = Initial(labels.ContainsKey(target), source == target);
            if (answer != 0) return answer;
            var ratio = labels[target];
            return Rounded(ratio.Item1, ratio.Item2);
        }

        /// <summary>After k passes every path of at most k edges has reached its endpoint.</summary>
        public double[] CalcEquation(IList<IList<string>> equations, double[] values, IList<IList<string>> queries)
        {
            // Every traversal uses the same exact fraction for an edge.
            var weights = new Tuple<BigInteger, BigInteger>[values.Length];
            for (int i = 0; i < values.Length; i++)
                weights[i] = Fraction(values[i]);
            var answers = new double[queries.Count];
            for (int i = 0; i < queries.Count; i++)
            {
                var q = queries[i];
                answers[i] = Query(equations, weights, q[0], q[1]);
            }
            return answers;
        }
    }
}

// 1926. Nearest exit from entrance in maze
namespace LeetCode75Sample.NearestExit
{
    /// <summary>Breadth-first search reaches each open cell at its shortest distance.</summary>
    public class Solution
    {
        /// <summary>A first discovery crosses one edge from the current FIFO layer.</summary>
        internal static int Arrival(int layer) =>
            layer + 1;

        /// <summary>A boundary cell qualifies only after at least one move.</summary>
        internal static bool Exit(int r, int c, int rows, int cols, int distance) =>
            distance > 0 && (r == 0 || r == rows - 1 || c == 0 || c == cols - 1);

        /// <summary>Only the first approach to an open cell can schedule it.</summary>
        internal static bool Mark(char[] row, bool[] seen, int column)
        {
            if (column < 0 || column >= row.Length || row[column] != '.' || seen[column]) return false;
            seen[column] = true;
            return true;
        }

        /// <summary>Mark cells when enqueuing them. One cell can be reached from several parents.</summary>
        public int NearestExit(char[][] maze, int[] entrance)
        {
            int rows = maze.Length, cols = maze[0].Length;
            var work = new Queue<(int, int, int)>();
            var seen = new bool[rows][];
            for (int i = 0; i < rows; ++i) seen[i] = new bool[cols];
            void Visit(int r, int c, int distance)
            {
                if (r < 0 || r >= rows || !Mark(maze[r], seen[r], c)) return;
                work.Enqueue((r, c, distance));
            }
            Visit(entrance[0], entrance[1], 0);
            while (work.TryDequeue(out var item))
            {
                var (r, c, d) = item;
                if (Exit(r, c, rows, cols, d)) return d;
                int next = Arrival(d);
                Visit(r - 1, c, next);
                Visit(r + 1, c, next);
                Visit(r, c - 1, next);
                Visit(r, c + 1, next);
            }
            return -1;
        }
    }
}

// 994. Rotting oranges
namespace LeetCode75Sample.RottingOranges
{
    /// <summary>Start all rotten cells at minute zero so their waves spread together.</summary>
    public class Solution
    {
        /// <summary>Any remaining fresh cell precludes a finite completion time.</summary>
        internal static int Finish(int fresh, int minutes) =>
            fresh == 0 ? minutes : -1;

        /// <summary>A first discovery crosses one edge from the current FIFO layer.</summary>
        internal static int Arrival(int layer) =>
            layer + 1;

        /// <summary>Only fresh cells change. Mark them immediately so simultaneous sources cannot count twice.</summary>
        internal static bool Infect(int[] row, int column)
        {
            if (row[column] != 1) return false;
            row[column] = 2;
            return true;
        }

        /// <summary>Use the time of the last infection, or report an unreachable fresh orange.</summary>
        public int OrangesRotting(int[][] grid)
        {
            int rows = grid.Length, cols = grid[0].Length;
            int fresh = 0, minutes = 0;
            var work = new Queue<(int, int, int)>();
            for (int r = 0; r < rows; ++r)
                for (int c = 0; c < cols; ++c)
                    if (grid[r][c] == 1) fresh++;
                    else if (grid[r][c] == 2) work.Enqueue((r, c, 0));

            void Spread(int r, int c, int time)
            {
                if (r < 0 || r >= rows || c < 0 || c >= cols || !Infect(grid[r], c)) return;
                fresh--;
                minutes = time;
                work.Enqueue((r, c, time));
            }
            while (work.TryDequeue(out var item))
            {
                var (r, c, time) = item;
                int next = Arrival(time);
                Spread(r - 1, c, next);
                Spread(r + 1, c, next);
                Spread(r, c - 1, next);
                Spread(r, c + 1, next);
            }
            return Finish(fresh, minutes);
        }
    }
}
