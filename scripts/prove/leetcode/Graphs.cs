using System;
using System.Collections.Generic;
using System.Linq;

// 841. Keys and rooms
namespace LeetCode75Sample.KeysAndRooms
{
    static class Proof
    {
        /// <summary>Only the selected room becomes reachable, and a second key never schedules it again.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FirstKey(bool[] seen, int room, int i)
        {
            Prove.Assume(0 <= room && room < seen.Length && seen.Length <= 1000);
            Prove.Assume(0 <= i && i < seen.Length);
            bool old = seen[i], fresh = !seen[room];
            bool first = Solution.Discover(seen, room);
            return first == fresh && seen[room] && (i == room || seen[i] == old) &&
                !Solution.Discover(seen, room);
        }

        /// <summary>Conserve the partition into processed, pending and locked rooms at each key.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool WorkPartition(bool[] seen, int key, int processed, int pending, int left)
        {
            Prove.Assume(0 <= key && key < seen.Length && seen.Length <= 1000);
            Prove.Assume(0 <= processed && processed <= seen.Length && 0 <= pending && pending <= seen.Length);
            Prove.Assume(processed + pending >= 1 && left == seen.Length - processed - pending && left >= 0);
            Prove.Assume(seen[key] || left > 0);
            bool fresh = !seen[key];
            int remaining = Solution.Unlock(seen, key, left);
            int queued = pending + (remaining != left ? 1 : 0);
            return seen[key] && ((remaining != left) == fresh) && remaining >= 0 &&
                processed + queued + remaining == seen.Length &&
                ((remaining == 0) == (processed + queued == seen.Length));
        }

        [Prove, NoThrow, NoOverflow]
        static bool ReachAll(IList<IList<int>> graph)
        {
            Prove.Assume(Prove.IsAdjacencyList(graph, 1000));
            return new Solution().CanVisitAllRooms(graph) == (Prove.ReachableFrom(graph, 0).Count == graph.Count);
        }
    }
}

// 547. Number of provinces
namespace LeetCode75Sample.Provinces
{
    static class Proof
    {
        /// <summary>After considering one edge, reachability includes its endpoint exactly when old or adjacent.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FrontierEdge(int edge, bool visited)
        {
            Prove.Assume(edge == 0 || edge == 1);
            return (visited || Solution.Expand(edge, visited)) == (visited || edge == 1) &&
                (visited == false || Solution.Expand(edge, visited) == false);
        }

        /// <summary>After complete floods, a seed increments the count exactly at the minimum city of its component.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ComponentMinimum(int start, int least, int groups, bool seen)
        {
            Prove.Assume(0 <= start && start < 200 && 0 <= least && least <= start);
            Prove.Assume(0 <= groups && groups <= start);
            Prove.Assume(seen == (least < start));
            int next = Solution.CountSeed(groups, seen);
            return next <= start + 1 && next - groups == (least == start ? 1 : 0);
        }

        /// <summary>An edge from a reached city discovers every adjacent city without crossing components.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FloodClosure(int edge, bool visited, bool same)
        {
            Prove.Assume(edge == 0 || edge == 1);
            Prove.Assume(edge == 0 || same);
            bool pushed = Solution.Expand(edge, visited);
            return (edge != 1 || visited || pushed) && (!pushed || same && !visited);
        }

        [Prove, NoThrow, NoOverflow]
        static bool CountComponents(int[][] graph)
        {
            Prove.Assume(Prove.IsUndirectedMatrix(graph, 200));
            return new Solution().FindCircleNum(graph) == Prove.ComponentCount(graph);
        }
    }
}

// 1466. Reorder routes to make all paths lead to the city zero
namespace LeetCode75Sample.ReorderRoutes
{
    static class Proof
    {
        /// <summary>Exactly one of keeping and reversing the road leaves its source at the child.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ForcedDirection(int parent, int child, int source, int flips)
        {
            Prove.Assume(parent != child && (source == parent || source == child));
            Prove.Assume(flips == 0 || flips == 1);
            return (Solution.Cost(parent, source) == flips) ==
                ((flips == 0 && source == child) || (flips == 1 && source == parent));
        }

        /// <summary>Scanning both orientations in a rooted tree charges each forced reversal once.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EdgeAccounting(int total, int parent, int child, int source, int grandparent, int later)
        {
            Prove.Assume(0 <= total && total < 49999);
            Prove.Assume(parent != child && grandparent != child);
            Prove.Assume(source == parent || source == child);
            Prove.Assume(0 <= later && later <= 49999);
            int outward = Solution.Charge(total, parent, grandparent, child, source);
            int back = Solution.Charge(later, child, parent, parent, source);
            return back == later && outward <= 49999 &&
                outward - total == (source == child ? 0 : 1);
        }

        static int Outward(int[][] roads, int[] parent) =>
            System.Linq.Enumerable.Count(roads, road => parent[road[1]] == road[0]);

        [Prove, NoThrow, NoOverflow]
        static bool CountOutwardEdges(int n, int[][] roads)
        {
            Prove.Assume(Prove.IsTree(n, roads, 50000));
            return new Solution().MinReorder(n, roads) == Outward(roads, Prove.TreeParents(n, roads, 0));
        }
    }
}

// 399. Evaluate division
namespace LeetCode75Sample.EvaluateDivision
{
    static class Proof
    {
        /// <summary>Every query agrees with the exact product on a consistent weighted graph.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool AllRatios(IList<IList<string>> equations, double[] values, IList<IList<string>> queries)
        {
            Prove.Assume(Prove.ConsistentWeights(equations, values, queries, 20, 20, 20));
            return Enumerable.SequenceEqual(new Solution().CalcEquation(equations, values, queries),
                Prove.RelativeWeights(equations, values, queries));
        }

        /// <summary>Only known, distinct variables require path search. A missing self-query still fails.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool MissingBeforeIdentity(bool known, bool same)
        {
            return (Solution.Initial(known, same) == -1) == (known == false) &&
                (Solution.Initial(known, same) == 1) == (known && same) &&
                (Solution.Initial(known, same) == 0) == (known && same == false);
        }

        /// <summary>Use a fixed subnormal spacing and break halfway ties toward an even significand.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BinaryRounding(int exponent, int comparison, bool even)
        {
            Prove.Assume(-23000 <= exponent && exponent <= 23000);
            int unit = Solution.UnitExponent(exponent);
            bool up = Solution.RoundUp(comparison, even);
            return (exponent < -1022 ? unit == -1074 : unit + 52 == exponent) &&
                (up == (comparison >= 0 && (!even || comparison != 0)));
        }
    }
}

// 1926. Nearest exit from entrance in maze
namespace LeetCode75Sample.NearestExit
{
    static class Proof
    {
        /// <summary>A noninitial cell qualifies exactly when a cardinal neighbor lies outside the grid.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BoundaryAfterMove(int r, int c, int rows, int cols, int d)
        {
            Prove.Assume(0 <= r && r < rows && rows <= 100);
            Prove.Assume(0 <= c && c < cols && cols <= 100);
            Prove.Assume(0 <= d && d <= 9999);
            return Solution.Exit(r, c, rows, cols, d) == (d != 0 &&
                (r - 1 < 0 || r + 1 >= rows || c - 1 < 0 || c + 1 >= cols));
        }

        /// <summary>The new tail preserves FIFO distance order and attains the shortest possible unseen path.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ShortestLayer(int layer, int tail, int predecessor)
        {
            Prove.Assume(0 <= layer && layer < 10000);
            Prove.Assume(layer <= tail && tail - layer <= 1);
            Prove.Assume(layer <= predecessor && predecessor < 10000);
            int time = Solution.Arrival(layer);
            return tail <= time && time - layer == 1 && time <= predecessor + 1 &&
                (predecessor != layer || time == predecessor + 1);
        }

        /// <summary>Reject walls, off-grid moves and repeat discoveries without changing any other mark.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OpenOnce(char[] row, bool[] seen, int column, int index)
        {
            Prove.Assume(0 <= index && index < row.Length && row.Length <= 100);
            Prove.Assume(seen.Length == row.Length);
            bool old = seen[index];
            bool openCell = column >= 0 && column < row.Length && row[column] == '.' && !seen[column];
            bool added = Solution.Mark(row, seen, column);
            return added == openCell && (index != column || !added || seen[index]) &&
                (index == column && added || seen[index] == old) && !Solution.Mark(row, seen, column);
        }

        [Prove, NoThrow, NoOverflow]
        static bool MinimumDistance(char[][] maze, int[] entrance)
        {
            Prove.Assume(Prove.Rectangular(maze, 100, 100));
            Prove.Assume(Prove.IsCell(maze, entrance, '.'));
            var distances = Prove.Distances(Prove.Cell(maze, entrance), Prove.Cells(maze, '.'),
                Prove.Boundary(maze), Adjacency.Orthogonal);
            int expected = distances.Where(d => d > 0).DefaultIfEmpty(-1).Min();
            return new Solution().NearestExit(maze, entrance) == expected;
        }
    }
}

// 994. Rotting oranges
namespace LeetCode75Sample.RottingOranges
{
    static class Proof
    {
        /// <summary>Exactly one fresh cell changes per successful infection and the second attempt fails.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool InfectOnce(int[] row, int c, int i)
        {
            Prove.Assume(0 <= c && c < row.Length && row.Length <= 10);
            Prove.Assume(0 <= i && i < row.Length);
            int old = row[i];
            bool fresh = row[c] == 1;
            bool changed = Solution.Infect(row, c);
            return changed == fresh && row[i] == (i == c && fresh ? 2 : old) && !Solution.Infect(row, c);
        }

        /// <summary>The new tail preserves FIFO distance order and attains the shortest possible unseen path.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EarliestMinute(int layer, int tail, int predecessor)
        {
            Prove.Assume(0 <= layer && layer < 100);
            Prove.Assume(layer <= tail && tail - layer <= 1);
            Prove.Assume(layer <= predecessor && predecessor < 100);
            int time = Solution.Arrival(layer);
            return tail <= time && time - layer == 1 && time <= predecessor + 1 &&
                (predecessor != layer || time == predecessor + 1);
        }

        /// <summary>Maintain the fresh count and maximum time when infection succeeds or has no effect.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool RemainingFruit(int[] row, int column, int fresh, int minutes, int time, int reached, int initial)
        {
            Prove.Assume(0 <= column && column < row.Length && row.Length <= 10);
            Prove.Assume(0 <= reached && reached <= initial && initial <= 100 && fresh == initial - reached);
            Prove.Assume(0 <= minutes && minutes <= time && time <= 100);
            Prove.Assume(row[column] != 1 || fresh > 0);
            bool changed = Solution.Infect(row, column);
            int infected = reached + (changed ? 1 : 0);
            int left = fresh - (changed ? 1 : 0);
            int last = (changed ? time : minutes);
            int answer = Solution.Finish(left, last);
            return left >= 0 && left + infected == initial &&
                last >= minutes && (infected == initial ? answer == last : answer == -1);
        }

        [Prove, NoThrow, NoOverflow]
        static bool MaximumDistance(int[][] grid)
        {
            Prove.Assume(Prove.Rectangular(grid, 10, 10));
            Prove.Assume(Prove.DisjointRows(grid));
            var fresh = Prove.Cells(grid, 1);
            var times = Prove.Distances(Prove.Cells(grid, 2), fresh, fresh, Adjacency.Orthogonal);
            int expected = Enumerable.Contains(times, -1) ? -1 : times.DefaultIfEmpty(0).Max();
            return new Solution().OrangesRotting(grid) == expected;
        }
    }
}
