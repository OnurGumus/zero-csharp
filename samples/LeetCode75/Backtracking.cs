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

        /// <summary>Reuse a buffer while exploring alternatives. Each completed spelling gets its own string.</summary>
        public IList<string> LetterCombinations(string digits)
        {
            string[] letters = ["", "", "abc", "def", "ghi", "jkl", "mno", "pqrs", "tuv", "wxyz"];
            var words = new List<string>();
            var buffer = new char[digits.Length];
            void Visit(int index)
            {
                if (index == digits.Length)
                {
                    words.Add(new string(buffer));
                    return;
                }
                char digit = digits[index];
                for (int i = 0; i < Branches(digit); i++)
                {
                    buffer[index] = letters[digit - '0'][i];
                    Visit(index + 1);
                }
            }
            if (digits.Length != 0) Visit(0);
            return words;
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

        /// <summary>After choosing d, continue at d + 1 to exclude repeats and permutations.</summary>
        public IList<IList<int>> CombinationSum3(int k, int n)
        {
            var result = new List<IList<int>>();
            var digits = new int[k];
            void Choose(int first, int left, int sum)
            {
                if (left == 0)
                {
                    if (sum == 0) result.Add(digits[..]);
                    return;
                }
                for (int d = first; CanStart(d, left, sum); d++)
                {
                    digits[k - left] = d;
                    Choose(d + 1, left - 1, sum - d);
                }
            }
            Choose(1, k, n);
            return result;
        }
    }
}
