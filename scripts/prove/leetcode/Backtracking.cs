using System;

// 17. Letter combinations of a phone number
namespace LeetCode75Sample.LetterCombinations
{
    static class Proof
    {
        /// <summary>The loop visits exactly three or four choices for each legal digit.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool KeyWidth(char digit)
        {
            Prove.Assume('2' <= digit && digit <= '9');
            return Solution.Branches(digit) == 3 + (digit == '7' ? 1 : 0) + (digit == '9' ? 1 : 0);
        }
    }
}

// 216. Combination sum iii
namespace LeetCode75Sample.CombinationSum
{
    static class Proof
    {
        /// <summary>The guard rejects only when too few distinct digits remain or the next digit exceeds the budget.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SafePruning(int first, int left, int sum)
        {
            Prove.Assume(1 <= first && first <= 10);
            Prove.Assume(1 <= left && left <= 9);
            Prove.Assume(0 <= sum && sum <= 60);
            return Solution.CanStart(first, left, sum) == (9 - first + 1 >= left && sum - first >= 0);
        }
    }
}
