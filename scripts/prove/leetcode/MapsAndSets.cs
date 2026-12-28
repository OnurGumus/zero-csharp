using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

// 2215. Find the difference of two arrays
namespace LeetCode75Sample.FindDifference
{
    static class Proof
    {
        /// <summary>Check membership, the value range and uniqueness on the returned row.</summary>
        /// <remarks>Membership alone would accept two copies of a qualifying value.
        /// Strictly increasing neighbors exclude duplicates anywhere in the row.</remarks>
        static bool ExactRow(IList<int> row, int value, bool belongs) =>
            Contract.Exists(0, row.Count, i => row[i] == value) == belongs &&
            Contract.ForAll(0, row.Count, i => -1000 <= row[i] && row[i] <= 1000 &&
                (i == 0 || row[i - 1] < row[i]));

        /// <summary>Compare each row against membership in the original arrays.</summary>
        /// <param name="nums1">Values to consider for the first row.</param>
        /// <param name="nums2">Values to consider for the second row. Aliasing is allowed.</param>
        /// <param name="value">Any allowed integer, including one absent from both arrays.</param>
        [Prove, NoThrow, NoOverflow]
        static bool BothDifferences(int[] nums1, int[] nums2, int value)
        {
            Prove.Assume(1 <= nums1.Length && nums1.Length <= 1000);
            Prove.Assume(1 <= nums2.Length && nums2.Length <= 1000);
            Prove.Assume(-1000 <= value && value <= 1000);
            Prove.Assume(Contract.ForAll(0, nums1.Length, j => -1000 <= nums1[j] && nums1[j] <= 1000));
            Prove.Assume(Contract.ForAll(0, nums2.Length, j => -1000 <= nums2[j] && nums2[j] <= 1000));
            Prove.Modifies(nums1, 0, 0);
            Prove.Modifies(nums2, 0, 0);

            bool a = nums1.AsSpan().Count(value) > 0;
            bool b = nums2.AsSpan().Count(value) > 0;
            var result = new Solution().FindDifference(nums1, nums2);
            return result.Count == 2 &&
                ExactRow(result[0], value, a && !b) &&
                ExactRow(result[1], value, b && !a);
        }
    }
}

// 1207. Unique number of occurrences
namespace LeetCode75Sample.UniqueOccurrences
{
    static class Proof
    {
        /// <summary>Count each possible value independently. Slot zero stands
        /// for −1000 and the final slot stands for 1000.</summary>
        static int[] Frequencies(int[] input)
        {
            var counts = new int[2001];
            for (int i = 0; i < counts.Length; i++)
                counts[i] = input.AsSpan().Count(-1000 + i);
            return counts;
        }

        /// <summary>Every positive count must differ from every earlier count.
        /// Missing values may share zero.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool DistinctFrequencies(int[] arr)
        {
            Prove.Assume(1 <= arr.Length && arr.Length <= 1000);
            Prove.Assume(Contract.ForAll(0, arr.Length, i => -1000 <= arr[i] && arr[i] <= 1000));
            Prove.Modifies(arr, 0, 0);
            var counts = Frequencies(arr);
            bool result = new Solution().UniqueOccurrences(arr);
            bool distinct = Contract.ForAll(0, counts.Length, i =>
                counts[i] == 0 || Contract.ForAll(0, i, j => counts[j] != counts[i]));
            return result == distinct;
        }
    }
}

// 1657. Determine if two strings are close
namespace LeetCode75Sample.CloseStrings
{
    static class Proof
    {
        /// <summary>Ask separately how often each lowercase letter appears.
        /// This gives a reference for the solution's single pass over the word.</summary>
        static int[] LetterCounts(string input)
        {
            var counts = new int[26];
            for (int i = 0; i < counts.Length; i++)
                counts[i] = input.AsSpan().Count((char)('a' + i));
            return counts;
        }

        /// <summary>Compare the set of present letters and the number of letters
        /// in every frequency group. The result must agree in both directions.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SameLettersAndFrequencies(string word1, string word2)
        {
            Prove.Assume(1 <= word1.Length && word1.Length <= 100000);
            Prove.Assume(1 <= word2.Length && word2.Length <= 100000);
            Prove.Assume(Contract.ForAll(0, word1.Length, i => 'a' <= word1[i] && word1[i] <= 'z'));
            Prove.Assume(Contract.ForAll(0, word2.Length, i => 'a' <= word2[i] && word2[i] <= 'z'));

            var a = LetterCounts(word1);
            var b = LetterCounts(word2);
            bool sameLetters = Contract.ForAll(0, 26, i => (a[i] == 0) == (b[i] == 0));
            bool sameGroups = Contract.ForAll(0, word1.Length + 1,
                f => a.AsSpan().Count(f) == b.AsSpan().Count(f));

            bool result = new Solution().CloseStrings(word1, word2);
            return result == (word1.Length == word2.Length && sameLetters && sameGroups);
        }
    }
}

// 2352. Equal row and column pairs
namespace LeetCode75Sample.EqualPairs
{
    static class Proof
    {
        /// <summary>A row and column agree when their entries match at every offset.</summary>
        static bool Equal(int[][] grid, int row, int col) =>
            Contract.ForAll(0, grid.Length, k => grid[row][k] == grid[k][col]);

        /// <summary>Sum one contribution per ordered pair. Equal rows at different
        /// positions each contribute, even when they share the same array.</summary>
        static int Expected(int[][] grid)
        {
            int count = 0;
            for (int row = 0; row < grid.Length; row++)
                for (int col = 0; col < grid.Length; col++)
                    count += Equal(grid, row, col) ? 1 : 0;
            return count;
        }

        /// <summary>Check the early-exit scan against the definition of equality.</summary>
        /// <param name="grid">A square of side 1 through 200. Only equality matters,
        /// so the proof allows every signed integer in each cell.</param>
        [Prove, NoThrow, NoOverflow]
        static bool CountsExactlyEqualPairs(int[][] grid)
        {
            Prove.Assume(1 <= grid.Length && grid.Length <= 200);
            Prove.Assume(Contract.ForAll(0, grid.Length, r => grid[r] != null && grid[r].Length == grid.Length));
            int expected = Expected(grid);
            return new Solution().EqualPairs(grid) == expected;
        }
    }
}
