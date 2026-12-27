using System;
using System.Collections.Generic;
using System.Linq;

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
                    if (Discover(seen, key))
                    {
                        work.Push(key);
                        left--;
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
                if (seen[start]) continue;
                groups++;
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
                    if (next == parent) continue;
                    total += Cost(city, source);
                    work.Push((next, city));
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

        /// <summary>Multiply along a path. Consistency lets the search stop at the first path found.</summary>
        public double[] CalcEquation(IList<IList<string>> equations, double[] values, IList<IList<string>> queries)
        {
            var graph = new Dictionary<string, List<(string, double)>>();
            void Add(string a, string b, double ratio)
            {
                if (!graph.TryGetValue(a, out var edges)) graph[a] = edges = new();
                edges.Add((b, ratio));
            }
            for (int i = 0; i < values.Length; i++)
            {
                var e = equations[i];
                Add(e[0], e[1], values[i]);
                Add(e[1], e[0], 1.0 / values[i]);
            }
            double Query(IList<string> q)
            {
                int answer = Initial(graph.ContainsKey(q[0]) && graph.ContainsKey(q[1]), q[0] == q[1]);
                if (answer != 0) return answer;
                var seen = new HashSet<string> { q[0] };
                var queue = new Queue<(string, double)>();
                queue.Enqueue((q[0], 1.0));
                while (queue.TryDequeue(out var item))
                {
                    var (name, product) = item;
                    foreach (var (next, ratio) in graph[name])
                    {
                        if (!seen.Add(next)) continue;
                        if (next == q[1]) return product * ratio;
                        queue.Enqueue((next, product * ratio));
                    }
                }
                return -1;
            }
            return queries.Select(Query).ToArray();
        }
    }
}

// 1926. Nearest exit from entrance in maze
namespace LeetCode75Sample.NearestExit
{
    /// <summary>Breadth-first search reaches each open cell at its shortest distance.</summary>
    public class Solution
    {
        /// <summary>A boundary cell qualifies only after at least one move.</summary>
        internal static bool Exit(int r, int c, int rows, int cols, int distance) =>
            distance > 0 && (r == 0 || r == rows - 1 || c == 0 || c == cols - 1);

        /// <summary>Mark cells when enqueuing them. One cell can be reached from several parents.</summary>
        public int NearestExit(char[][] maze, int[] entrance)
        {
            int rows = maze.Length, cols = maze[0].Length;
            var work = new Queue<(int, int, int)>();
            var seen = new bool[rows * cols];
            void Visit(int r, int c, int distance)
            {
                if (r < 0 || r >= rows || c < 0 || c >= cols || maze[r][c] != '.' || seen[r * cols + c]) return;
                seen[r * cols + c] = true;
                work.Enqueue((r, c, distance));
            }
            Visit(entrance[0], entrance[1], 0);
            while (work.TryDequeue(out var item))
            {
                var (r, c, d) = item;
                if (Exit(r, c, rows, cols, d)) return d;
                Visit(r - 1, c, d + 1);
                Visit(r + 1, c, d + 1);
                Visit(r, c - 1, d + 1);
                Visit(r, c + 1, d + 1);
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
                Spread(r - 1, c, time + 1);
                Spread(r + 1, c, time + 1);
                Spread(r, c - 1, time + 1);
                Spread(r, c + 1, time + 1);
            }
            return fresh == 0 ? minutes : -1;
        }
    }
}
