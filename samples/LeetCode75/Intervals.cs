using System;

// 435. Non overlapping intervals
namespace LeetCode75Sample.EraseOverlap
{
    /// <summary>Keep the earliest finishing interval that fits after the previous choice.</summary>
    public class Solution
    {
        /// <summary>Touching endpoints are allowed. Keeping one more interval saves one removal.</summary>
        internal static bool Compatible(int start, int end) => start >= end;

        /// <summary>Compare endpoints directly so extreme coordinates cannot overflow a subtraction.</summary>
        public int EraseOverlapIntervals(int[][] ranges)
        {
            Array.Sort(ranges, (a, b) => a[1].CompareTo(b[1]));
            var starts = Array.ConvertAll(ranges, r => r[0]);
            var ends = Array.ConvertAll(ranges, r => r[1]);
            return Scan(starts, ends);
        }

        internal static int Scan(int[] starts, int[] ends)
        {
            int end = ends[0], count = 1;
            for (int i = 1; i < starts.Length; i++)
            {
                if (Compatible(starts[i], end))
                {
                    end = ends[i];
                    count++;
                }
            }
            return starts.Length - count;
        }
    }
}

// 452. Minimum number of arrows to burst balloons
namespace LeetCode75Sample.MinimumArrows
{
    /// <summary>Shoot the right endpoint of the earliest ending balloon still intact.</summary>
    public class Solution
    {
        /// <summary>An endpoint hit counts. Shoot again only beyond the previous arrow.</summary>
        internal static bool Misses(int start, int end) => start > end;

        /// <summary>Compare endpoints directly so extreme coordinates cannot overflow a subtraction.</summary>
        public int FindMinArrowShots(int[][] ranges)
        {
            Array.Sort(ranges, (a, b) => a[1].CompareTo(b[1]));
            var starts = Array.ConvertAll(ranges, r => r[0]);
            var ends = Array.ConvertAll(ranges, r => r[1]);
            return Scan(starts, ends);
        }

        internal static int Scan(int[] starts, int[] ends)
        {
            int end = ends[0], count = 1;
            for (int i = 1; i < starts.Length; i++)
            {
                if (Misses(starts[i], end))
                {
                    end = ends[i];
                    count++;
                }
            }
            return count;
        }
    }
}
