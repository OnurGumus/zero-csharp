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

        /// <summary>Every loop index selects the corresponding letter on the printed keypad.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool KeyMapping(char digit, int choice)
        {
            Prove.Assume('2' <= digit && digit <= '9');
            Prove.Assume(0 <= choice && choice < Solution.Branches(digit));
            int first = (int)Solution.Letter(digit, choice) - choice;
            return (digit != '2' || first == 'a') &&
                (digit != '3' || first == 'd') &&
                (digit != '4' || first == 'g') &&
                (digit != '5' || first == 'j') &&
                (digit != '6' || first == 'm') &&
                (digit != '7' || first == 'p') &&
                (digit != '8' || first == 't') &&
                (digit != '9' || first == 'w');
        }

        // Read each row's ordinal as a mixed-radix number, last digit first.
        [Prove, NoThrow, NoOverflow]
        static bool EverySpelling()
        {
            string digits = Prove.EachString("23456789", 0, 4);
            var words = new Solution().LetterCombinations(digits);
            const string keys = "abc def ghi jkl mno pqrstuv wxyz";
            int size = digits.Length == 0 ? 0 : 1;
            for (int j = 0; j < digits.Length; j++)
                size *= keys[4 * (digits[j] - '2') + 3] == ' ' ? 3 : 4;
            if (words.Count != size) return false;
            for (int i = 0; i < size; i++)
            {
                string word = words[i];
                if (word.Length != digits.Length) return false;
                int rank = i;
                for (int j = digits.Length - 1; j >= 0; j--)
                {
                    int start = 4 * (digits[j] - '2');
                    int radix = keys[start + 3] == ' ' ? 3 : 4;
                    if (word[j] != keys[start + rank % radix]) return false;
                    rank /= radix;
                }
            }
            return true;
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

        /// <summary>Any feasible next choice is reached before the guard can stop the ascending scan.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FeasibleChoice(int first, int digit, int choice, int left, int sum)
        {
            Prove.Assume(1 <= first && first <= digit && digit <= choice && choice <= 9);
            Prove.Assume(1 <= left && left <= 9 && left - 1 <= 9 - choice);
            Prove.Assume(choice <= sum && sum <= 60);
            return Solution.CanStart(digit, left, sum) && sum - choice >= 0 && 10 - (choice + 1) >= left - 1;
        }

        /// <summary>Backtracking can overwrite any slot without changing any position in an emitted row.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool IndependentRow(int[] digits, int slot, int index, int replacement)
        {
            Prove.Assume(Prove.LengthBetween(digits, 2, 9));
            Prove.Assume(0 <= slot && slot < digits.Length && 0 <= index && index < digits.Length);
            int before = digits[index];
            int[] copy = Solution.Snapshot(digits);
            digits[slot] = replacement;
            return copy.Length == digits.Length && copy[index] == before;
        }

        // Mark each returned subset once. Independently classify all nine-bit masks.
        [Prove, NoThrow, NoOverflow]
        static bool EverySubset()
        {
            int k = Prove.EachInt(2, 9);
            int n = Prove.EachInt(1, 60);
            var rows = new Solution().CombinationSum3(k, n);
            var seen = new bool[512];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Count != k) return false;
                int mask = 0, previous = 0;
                for (int j = 0; j < k; j++)
                {
                    int digit = row[j];
                    if (digit <= previous || digit > 9) return false;
                    mask |= 1 << (digit - 1);
                    previous = digit;
                }
                if (seen[mask]) return false;
                seen[mask] = true;
            }
            for (int mask = 0; mask < 512; mask++)
            {
                int count = 0, total = 0;
                for (int d = 1; d <= 9; d++)
                    if ((mask & (1 << (d - 1))) != 0) { count++; total += d; }
                if (seen[mask] != (count == k && total == n)) return false;
            }
            return true;
        }
    }
}
