using System;
using System.Collections.Generic;

// 2215. Find the difference of two arrays
namespace LeetCode75Sample.FindDifference
{
    /// <summary>Report each value that occurs on exactly one side.</summary>
    public class Solution
    {
        const int Offset = 1000;
        const int Range = 2 * Offset + 1;

        /// <summary>Map each possible integer to one slot. Repeated visits set the same flag.</summary>
        /// <remarks>Adding 1,000 sends the smallest value to slot zero and the
        /// largest to slot 2,000. Setting a flag twice still records one value.</remarks>
        static bool[] Mark(int[] nums)
        {
            var seen = new bool[Range];
            for (int i = 0; i < nums.Length; i++)
            {
                seen[nums[i] + Offset] = true;
            }
            return seen;
        }

        /// <summary>Scan the possible values once, emitting just those unique to the first table.</summary>
        /// <remarks>Subtracting the offset recovers the original value. Visiting
        /// each slot once in increasing order prevents duplicate output.</remarks>
        static int[] Only(bool[] include, bool[] exclude)
        {
            var buffer = new int[Range];
            int count = 0;
            for (int i = 0; i < Range; i++)
            {
                if (include[i] && !exclude[i])
                {
                    buffer[count++] = i - Offset;
                }
            }
            // Copy only the populated prefix. Zero is a valid output value.
            var row = new int[count];
            buffer.AsSpan(0, count).CopyTo(row);
            return row;
        }

        /// <summary>Return the distinct values in each array that are missing from the other.</summary>
        /// <param name="nums1">First array of 1 to 1,000 values from −1,000 through 1,000.</param>
        /// <param name="nums2">Second array with the same bounds. The two arrays may coincide.</param>
        /// <returns>First-only values in row zero and second-only values in row one.</returns>
        public IList<IList<int>> FindDifference(int[] nums1, int[] nums2)
        {
            var a = Mark(nums1);
            var b = Mark(nums2);
            var left = Only(a, b);
            var right = Only(b, a);
            return new IList<int>[] { left, right };
        }
    }
}

// 1207. Unique number of occurrences
namespace LeetCode75Sample.UniqueOccurrences
{
    /// <summary>Decide whether all present values have different frequencies.</summary>
    public class Solution
    {
        /// <summary>Translate the range −1,000 through 1,000 to consecutive slots starting at zero.</summary>
        static void Profile(int[] arr, int[] counts)
        {
            for (int i = 0; i < arr.Length; i++)
                counts[arr[i] + 1000]++;
        }

        /// <summary>Let each positive frequency name its first owner. A second claim
        /// proves that two distinct values occur equally often.</summary>
        /// <param name="arr">One to 1,000 integers from −1,000 through 1,000.</param>
        public bool UniqueOccurrences(int[] arr)
        {
            var counts = new int[2001];
            Profile(arr, counts);

            var owner = new int[arr.Length + 1];
            for (int i = 0; i < counts.Length; i++)
            {
                int frequency = counts[i];
                if (frequency == 0) continue;
                if (owner[frequency] != 0) return false;
                // Store i + 1 so zero is available for an unclaimed frequency.
                owner[frequency] = i + 1;
            }
            return true;
        }
    }
}

// 1657. Determine if two strings are close
namespace LeetCode75Sample.CloseStrings
{
    /// <summary>Decide whether position swaps and global letter swaps can connect two words.</summary>
    public class Solution
    {
        /// <summary>Slot zero counts 'a', slot one counts 'b', and so on.</summary>
        static void Profile(string text, int[] counts)
        {
            for (int i = 0; i < text.Length; i++)
                counts[text[i] - 'a']++;
        }

        /// <summary>How many different letters occur exactly f times?</summary>
        static int Multiplicity(int[] counts, int f)
        {
            int total = 0;
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] == f) total++;
            return total;
        }

        /// <summary>Swapping positions preserves counts. Swapping two present letters
        /// exchanges their counts while keeping the set of letters unchanged.</summary>
        /// <param name="word1">One to 100,000 lowercase English letters.</param>
        /// <param name="word2">A second word in the same domain, possibly of a different length.</param>
        public bool CloseStrings(string word1, string word2)
        {
            if (word1.Length != word2.Length) return false;
            var a = new int[26];
            var b = new int[26];
            Profile(word1, a);
            Profile(word2, b);

            // A missing letter can never be introduced by either operation.
            for (int i = 0; i < a.Length; i++)
                if ((a[i] == 0) != (b[i] == 0)) return false;

            // Equal group sizes let us pair the letters by frequency.
            int limit = word1.Length + 1;
            for (int f = 0; f < limit; f++)
                if (Multiplicity(a, f) != Multiplicity(b, f)) return false;
            return true;
        }
    }
}

// 2352. Equal row and column pairs
namespace LeetCode75Sample.EqualPairs
{
    /// <summary>Count ordered pairs of a row and an equal column.</summary>
    public class Solution
    {
        /// <summary>Compare the sequences in order. The first difference rules out this pair.</summary>
        static bool Matches(int[][] grid, int row, int col)
        {
            for (int k = 0; k < grid.Length; k++)
                if (grid[row][k] != grid[k][col]) return false;

            return true;
        }

        /// <summary>Compare every row with every column. Two equal rows and three
        /// matching columns contribute six pairs because their positions differ.</summary>
        /// <param name="grid">A square of side 1 through 200.</param>
        public int EqualPairs(int[][] grid)
        {
            int n = grid.Length;
            int pairs = 0;
            for (int row = 0; row < n; row++)
                for (int col = 0; col < n; col++)
                    if (Matches(grid, row, col)) pairs++;

            return pairs;
        }
    }
}
