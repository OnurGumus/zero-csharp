using System;
using System.Collections.Generic;

// 17. Letter combinations of a phone number
namespace LeetCode75Sample.LetterCombinations
{
    /// <summary>Choose one letter per digit and backtrack at the next position.</summary>
    public class Solution
    {
        /// <summary>Digits seven and nine each have four branches. All other keys have three.</summary>
        internal static int Branches(char digit) => digit == '7' || digit == '9' ? 4 : 3;

        /// <summary>Index the alphabet, allowing one extra letter after seven.</summary>
        internal static char Letter(char digit, int choice) =>
            (char)('a' + 3 * (digit - '2') + (digit > '7' ? 1 : 0) + choice);

        /// <summary>Reuse a buffer while exploring alternatives. Each completed spelling gets its own string.</summary>
        public IList<string> LetterCombinations(string digits)
        {
            var words = new List<string>();
            var buffer = new char[digits.Length];
            if (digits.Length != 0) Visit(digits, buffer, words, 0);
            return words;
        }

        private static void Visit(string digits, char[] buffer, List<string> words, int index)
        {
            if (index == digits.Length)
            {
                words.Add(new string(buffer));
                return;
            }
            char digit = digits[index];
            for (int i = 0; i < Branches(digit); i++)
            {
                buffer[index] = Letter(digit, i);
                Visit(digits, buffer, words, index + 1);
            }
        }
    }
}

// 216. Combination sum iii
namespace LeetCode75Sample.CombinationSum
{
    /// <summary>Build increasing digit sequences so each subset has one representation.</summary>
    public class Solution
    {
        /// <summary>Even the smallest remaining digit must fit. Enough larger digits must remain.</summary>
        internal static bool CanStart(int first, int left, int sum) => first + left <= 10 && first <= sum;

        internal static int[] Snapshot(int[] digits) => digits.AsSpan().ToArray();

        /// <summary>After choosing d, continue at d + 1 to exclude repeats and permutations.</summary>
        public IList<IList<int>> CombinationSum3(int k, int n)
        {
            var result = new List<IList<int>>();
            var digits = new int[k];
            Choose(digits, result, 1, k, n);
            return result;
        }

        private static void Choose(int[] digits, List<IList<int>> result, int first, int left, int sum)
        {
            if (left == 0)
            {
                if (sum == 0) result.Add(Snapshot(digits));
                return;
            }
            for (int d = first; CanStart(d, left, sum); d++)
            {
                digits[digits.Length - left] = d;
                Choose(digits, result, d + 1, left - 1, sum - d);
            }
        }
    }
}
