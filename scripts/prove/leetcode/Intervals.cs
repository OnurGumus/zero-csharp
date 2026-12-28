using System;

// 435. Non overlapping intervals
namespace LeetCode75Sample.EraseOverlap
{
    static class Proof
    {
        /// <summary>Replacing a retained interval by an earlier finish preserves every possible next choice.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EarlierFinish(int start, int early, int late)
        {
            Prove.Assume(early <= late);
            return Solution.Compatible(start, early) == (early <= start) && (!Solution.Compatible(start, late) || Solution.Compatible(start, early));
        }
    }
}

// 452. Minimum number of arrows to burst balloons
namespace LeetCode75Sample.MinimumArrows
{
    static class Proof
    {
        /// <summary>Moving a shot right to the earliest end preserves each later balloon that the original shot hit.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool RightmostShot(int start, int early, int late, int point)
        {
            Prove.Assume(early <= late && point <= early);
            return Solution.Misses(start, early) == (early < start) &&
                (start > point || !Solution.Misses(start, early) && early <= late);
        }
    }
}
