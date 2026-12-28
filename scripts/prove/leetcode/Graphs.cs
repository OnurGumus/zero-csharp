using System;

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
    }
}

// 399. Evaluate division
namespace LeetCode75Sample.EvaluateDivision
{
    static class Proof
    {
        /// <summary>Only known, distinct variables require path search. A missing self-query still fails.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool MissingBeforeIdentity(bool known, bool same)
        {

            return (Solution.Initial(known, same) == -1) == (known == false) &&
                (Solution.Initial(known, same) == 1) == (known && same) &&
                (Solution.Initial(known, same) == 0) == (known && same == false);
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
    }
}
