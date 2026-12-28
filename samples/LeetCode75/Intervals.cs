using System;
using System.Collections.Generic;

namespace LeetCode75Sample
{
    readonly struct ByEnd : IComparer<int[]>
    {
        public int Compare(int[]? a, int[]? b) => a![1].CompareTo(b![1]);
    }
}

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
            ranges.AsSpan().Sort(new ByEnd());
            int end = ranges[0][1], answer = ranges.Length - 1;
            for (int i = 1; i < ranges.Length; i++)
            {
                if (!Compatible(ranges[i][0], end)) continue;
                end = ranges[i][1];
                answer--;
            }
            return answer;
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
            ranges.AsSpan().Sort(new ByEnd());
            int end = ranges[0][1], answer = 1;
            for (int i = 1; i < ranges.Length; i++)
            {
                if (!Misses(ranges[i][0], end)) continue;
                end = ranges[i][1];
                answer++;
            }
            return answer;
        }
    }
}
