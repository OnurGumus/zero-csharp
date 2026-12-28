using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

// 1768. Merge strings alternately
namespace LeetCode75Sample.MergeAlternately
{
    static class Proof
    {
        /// <summary>Specifies the letter at output position k by checking which input ran out.</summary>
        /// <remarks>Before either word runs out, the low bit selects the word and
        /// the remaining bits give the index within that word.</remarks>
        public static char Expected(string a, string b, int k)
        {
            if (k >= 2 * a.Length) return b[k - a.Length];
            if (k >= 2 * b.Length) return a[k - b.Length];
            return (k & 1) == 0 ? a[k >> 1] : b[k >> 1];
        }

        /// <summary>Checks the full length and an arbitrary position in the intermediate array.</summary>
        /// <remarks>Every UTF-16 code unit is allowed, which includes all lowercase inputs.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool Buffer(string a, string b, int k)
        {
            Prove.Assume(1 <= a.Length && a.Length <= 100);
            Prove.Assume(1 <= b.Length && b.Length <= 100);
            Prove.Assume(0 <= k && k < a.Length + b.Length);
            var output = Solution.Interleave(a, b);
            return output.Length == a.Length + b.Length && output[k] == Expected(a, b, k);
        }

        /// <summary>Checks the same property on the string the caller actually receives.</summary>
        /// <remarks>Keeping this separate exposes any missing support for the conversion.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool MergedString(string a, string b, int k)
        {
            Prove.Assume(1 <= a.Length && a.Length <= 100);
            Prove.Assume(1 <= b.Length && b.Length <= 100);
            Prove.Assume(0 <= k && k < a.Length + b.Length);
            var output = new Solution().MergeAlternately(a, b);
            return output.Length == a.Length + b.Length && output[k] == Expected(a, b, k);
        }
    }
}

// 1071. Greatest common divisor of strings
namespace LeetCode75Sample.GcdOfStrings
{
    static class Proof
    {
        /// <summary>If the answer is nonempty, its first block matches both
        /// words and each following block repeats the preceding one.</summary>
        /// <remarks>An empty answer passes this check. Longest rules it out
        /// whenever a common block exists.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool DividesBoth(string a, string b)
        {
            Prove.Assume(1 <= a.Length && a.Length <= 1000);
            Prove.Assume(1 <= b.Length && b.Length <= 1000);

            string result = new Solution().GcdOfStrings(a, b);
            int n = result.Length;
            return n == 0 || (n <= a.Length && n <= b.Length &&
                a.Length % n == 0 && b.Length % n == 0 &&
                Contract.ForAll(0, n, i => a[i] == result[i] && b[i] == result[i]) &&
                Contract.ForAll(n, a.Length, i => a[i] == a[i - n]) &&
                Contract.ForAll(n, b.Length, i => b[i] == b[i - n]));
        }

        /// <summary>Every possible common block is a prefix. An arbitrary
        /// valid prefix provides a lower bound on the answer's length.</summary>
        /// <param name="a">The word that supplies the common prefix.</param>
        /// <param name="b">The second word built from that prefix.</param>
        /// <param name="d">Any valid block length. If the search reaches this
        /// length, both scans must succeed before the next decrement.</param>
        [Prove, NoThrow, NoOverflow]
        static bool Longest(string a, string b, int d)
        {
            Prove.Assume(1 <= a.Length && a.Length <= 1000);
            Prove.Assume(1 <= b.Length && b.Length <= 1000);
            Prove.Assume(1 <= d && d <= a.Length && d <= b.Length);
            Prove.Assume(a.Length % d == 0 && b.Length % d == 0);
            Prove.Assume(Contract.ForAll(0, d, i => a[i] == b[i]));
            Prove.Assume(Contract.ForAll(d, a.Length, i => a[i] == a[i - d]));
            Prove.Assume(Contract.ForAll(d, b.Length, i => b[i] == b[i - d]));

            return new Solution().GcdOfStrings(a, b).Length >= d;
        }
    }
}

// 1431. Kids with the greatest number of candies
namespace LeetCode75Sample.KidsWithCandies
{
    static class Proof
    {
        /// <summary>Checks the returned count and the flag for an arbitrary child.</summary>
        /// <remarks>The specification compares the child with every starting count.
        /// This lets the prover check the optimization of computing the maximum once.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool EveryChild(int[] candies, int extra, int child)
        {
            Prove.Assume(2 <= candies.Length && candies.Length <= 100);
            Prove.Assume(Contract.ForAll(0, candies.Length, i => 1 <= candies[i] && candies[i] <= 100));
            Prove.Assume(1 <= extra && extra <= 50);
            Prove.Assume(0 <= child && child < candies.Length);
            Prove.Modifies(candies, 0, 0);

            IList<bool> result = new Solution().KidsWithCandies(candies, extra);
            return result.Count == candies.Length && result[child] ==
                Contract.ForAll(0, candies.Length, i => candies[child] + extra >= candies[i]);
        }
    }
}

// 605. Can place flowers
namespace LeetCode75Sample.CanPlaceFlowers
{
    static class Proof
    {
        /// <summary>Checks the original plot and the neighbors that exist.</summary>
        static bool Free(int[] bed, int i) =>
            bed[i] == 0 && (i == 0 || bed[i - 1] == 0) && (i + 1 == bed.Length || bed[i + 1] == 0);

        /// <summary>Existing flowers occupy nonadjacent plots in a nonempty binary row.</summary>
        static bool Valid(int[] bed) =>
            1 <= bed.Length && bed.Length <= 20000 &&
            Contract.ForAll(0, bed.Length, i => bed[i] == 0 || bed[i] == 1) &&
            Contract.ForAll(1, bed.Length, i => bed[i] == 0 || bed[i - 1] == 0);

        /// <summary>Extending a prefix gains at most one flower. On a free plot
        /// the option of taking it therefore always beats or ties skipping it.</summary>
        static bool Step(int[] bed, int[] best, int i) =>
            best[i] <= best[i + 1] && best[i + 1] <= (long)best[i] + 1 &&
            best[i + 2] == (Free(bed, i) ? (long)best[i] + 1 : best[i + 1]);

        /// <summary>Compute the capacity of every prefix independently of the greedy scan.</summary>
        /// <remarks>Slot i + 1 covers the first i plots. Skipping plot i preserves
        /// that capacity. Taking it adds one to the capacity without its left neighbor.
        /// Two initial zeroes handle the left edge without a negative index.</remarks>
        static int[] Capacities(int[] bed)
        {
            var best = new int[bed.Length + 2];
            for (int i = 0; i < bed.Length; i++)
            {
                Prove.Invariant(best[0] == 0 && best[1] == 0);
                Prove.Invariant(0 <= best[i] && best[i] <= best[i + 1] && best[i + 1] <= i);
                Prove.Invariant(best[i + 1] <= best[i] + 1);
                Prove.Invariant(Contract.ForAll(0, i, k => Step(bed, best, k)));

                int skip = best[i + 1];
                best[i + 2] = Free(bed, i) ? Math.Max(skip, best[i] + 1) : skip;
            }
            return best;
        }

        /// <summary>The answer must match the capacity, including when n is zero.</summary>
        /// <remarks>Every rise places exactly one flower on a free plot after a flat
        /// step. This constructs a legal plan. Any surplus flowers can be omitted.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool FitsExactly(int[] bed, int n)
        {
            Prove.Assume(Valid(bed));
            Prove.Assume(0 <= n && n <= bed.Length);
            Prove.Modifies(bed, 0, 0);

            var best = Capacities(bed);
            bool answer = new Solution().CanPlaceFlowers(bed, n);
            return answer == (best[bed.Length + 1] >= n) &&
                best[1] == 0 && Contract.ForAll(0, bed.Length, i =>
                    best[i + 2] == best[i + 1] ||
                    best[i + 2] == (long)best[i + 1] + 1 && Free(bed, i) && best[i] == best[i + 1]);
        }

        /// <summary>No legal plan can place more flowers than the capacity table allows.</summary>
        /// <param name="bed">The original row, unchanged throughout the proof.</param>
        /// <param name="chosen">Any legal set of additions, independent of the scan.</param>
        /// <remarks>If the competitor skipped the last plot, its count also fits
        /// the shorter prefix. This is the bound it needs to take the next plot.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool Unbeatable(int[] bed, bool[] chosen)
        {
            Prove.Assume(Valid(bed));
            Prove.Assume(chosen.Length == bed.Length);
            Prove.Assume(Contract.ForAll(0, bed.Length, i => !chosen[i] || Free(bed, i)));
            Prove.Assume(Contract.ForAll(1, bed.Length, i => !chosen[i] || !chosen[i - 1]));
            Prove.Modifies(bed, 0, 0);
            Prove.Modifies(chosen, 0, 0);

            var best = Capacities(bed);
            int other = 0;
            for (int i = 0; i < bed.Length; i++)
            {
                Prove.Invariant(0 <= other && other <= i && other <= best[i + 1]);
                Prove.Invariant(other <= best[i] || (i > 0 && chosen[i - 1]));
                if (chosen[i]) other++;
            }
            return other <= best[bed.Length + 1];
        }
    }
}

// 345. Reverse vowels of a string
namespace LeetCode75Sample.ReverseVowels
{
    static class Proof
    {
        const string Vowels = "AEIOUaeiou";

        /// <summary>The first vowel from the left takes the last vowel from the right,
        /// the second takes the second to last, and so on. Non-vowels stay put.</summary>
        /// <param name="s">Any text within the problem's length bounds.</param>
        /// <param name="i">The output position to check.</param>
        /// <param name="j">Any proposed source position in the original text.</param>
        /// <remarks>Count strictly before i and strictly after j. Equal counts
        /// identify matching vowel occurrences even when their letters repeat.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool ReversesOnlyVowels(string s, int i, int j)
        {
            Prove.Assume(1 <= s.Length && s.Length <= 300000);
            Prove.Assume(0 <= i && i < s.Length && 0 <= j && j < s.Length);

            int before = s.AsSpan(0, i).CountAny(Vowels.AsSpan());
            int after = s.AsSpan(j + 1).CountAny(Vowels.AsSpan());
            string result = new Solution().ReverseVowels(s);

            if (result.Length != s.Length) return false;
            if (!Vowels.Contains(s[i])) return result[i] == s[i];
            return !Vowels.Contains(s[j]) || before != after || result[i] == s[j];
        }
    }
}

// 151. Reverse words in a string
namespace LeetCode75Sample.ReverseWords
{
    static class Proof
    {
        /// <summary>Count the letters and one separator per word in a suffix.</summary>
        /// <remarks>Start at a word boundary. A word begins at the first non-space
        /// character after a space or at the beginning of the string.</remarks>
        static int Size(string s, int from)
        {
            int size = 0;
            for (int i = from; i < s.Length; i++)
            {
                if (s[i] == ' ') continue;
                size++;
                if (i == 0 || s[i - 1] == ' ') size++;
            }
            return size;
        }

        /// <summary>Follow any non-space character. Its word moves past the words
        /// to its right, but the character keeps its place within that word.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool WordPositions(string s, int position)
        {
            Prove.Assume(1 <= s.Length && s.Length <= 10000);
            Prove.Assume(0 <= position && position < s.Length && s[position] != ' ');

            int start = s.LastIndexOf(' ', position) + 1;
            int next = s.IndexOf(' ', position);
            int end = next < 0 ? s.Length : next;
            string result = new Solution().ReverseWords(s);

            int offset = Size(s, end);
            return result.Length == Size(s, 0) - 1 &&
                result[offset + (position - start)] == s[position] &&
                (offset == 0 || result[offset - 1] == ' ');
        }
    }
}

// 238. Product of array except self
namespace LeetCode75Sample.ProductExceptSelf
{
    static class Proof
    {
        /// <summary>Multiply all factors before <paramref name="end"/>. An empty prefix contributes one.</summary>
        static int Prefix(int[] nums, int end)
        {
            int product = 1;
            for (int i = 0; i < end; i++)
                product = unchecked(product * nums[i]);
            return product;
        }

        /// <summary>Multiply from the last factor down to and including <paramref name="start"/>.</summary>
        static int Suffix(int[] nums, int start)
        {
            int product = 1, i = nums.Length;
            while (i > start)
            {
                i--;
                product = unchecked(product * nums[i]);
            }
            return product;
        }

        /// <summary>Omit exactly one factor by leaving a gap between two independent scans.</summary>
        /// <param name="nums">Any signed integers, including zeroes. Products wrap at 32 bits.</param>
        /// <param name="k">Any valid position. The solution never sees which one we check.</param>
        [Prove, NoThrow]
        static bool EveryProduct(int[] nums, int k)
        {
            Prove.Assume(2 <= nums.Length && nums.Length <= 100000);
            Prove.Assume(0 <= k && k < nums.Length);
            Prove.Modifies(nums, 0, 0);

            int left = Prefix(nums, k);
            int right = Suffix(nums, k + 1);
            int[] answer = new Solution().ProductExceptSelf(nums);
            return answer.Length == nums.Length && answer[k] == unchecked(left * right);
        }

        /// <summary>Connects each 32-bit step to the exact mathematical product.
        /// The problem guarantees this bound for every prefix, suffix and result.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ExactWhenRepresentable(int x, int y)
        {
            long exact = (long)x * y;
            Prove.Assume(int.MinValue <= exact && exact <= int.MaxValue);
            return unchecked(x * y) == exact;
        }
    }
}

// 334. Increasing triplet subsequence
namespace LeetCode75Sample.IncreasingTriplet
{
    static class Proof
    {
        /// <summary>A middle position needs a smaller value on its left and
        /// a larger value on its right. Neither neighbor has to be adjacent.</summary>
        /// <param name="nums">Any legal input, including duplicates and both integer extremes.</param>
        /// <remarks>The ranges enforce index order. Direct comparisons enforce
        /// strict value order without risking overflow from subtraction.</remarks>
        [Prove, NoThrow, NoOverflow]
        static bool ExactlyWhenPresent(int[] nums)
        {
            Prove.Assume(1 <= nums.Length && nums.Length <= 500000);
            Prove.Modifies(nums, 0, 0);

            bool expected = Contract.Exists(0, nums.Length, j =>
                Contract.Exists(0, j, i => nums[i] < nums[j]) &&
                Contract.Exists(j + 1, nums.Length, k => nums[j] < nums[k]));
            return new Solution().IncreasingTriplet(nums) == expected;
        }
    }
}

// 443. String compression
namespace LeetCode75Sample.StringCompression
{
    static class Proof
    {
        /// <summary>Counts the symbol and the decimal digits. A singleton has no count.</summary>
        static int Width(int n) => n == 1 ? 1 : n < 10 ? 2 : n < 100 ? 3 : n < 1000 ? 4 : 5;

        /// <summary>Identifies a digit by its distance from the right edge of the encoding.</summary>
        static char Expected(char[] chars, int a, int b, int position)
        {
            int n = b - a;
            int fromEnd = Width(n) - position;
            int place = fromEnd == 1 ? 1 : fromEnd == 2 ? 10 : fromEnd == 3 ? 100 : 1000;
            return position == 0 ? chars[a] : (char)('0' + n / place % 10);
        }

        /// <summary>Count the slots occupied by complete runs before a boundary.
        /// This scan only reads the input, so no digit writes can affect the count.</summary>
        static int Size(char[] chars, int end)
        {
            int used = 0, start = 0;
            for (int i = 0; i < end; i++)
            {
                if (i + 1 < chars.Length && chars[i] == chars[i + 1]) continue;
                used += Width(i - start + 1);
                start = i + 1;
            }
            return used;
        }

        /// <summary>Checks the output interval for every maximal run and every character within it.
        /// Consecutive runs share a boundary, so the intervals cover exactly the returned prefix.</summary>
        /// <param name="chars">Any input of one to 2,000 characters, including digits.</param>
        /// <param name="a">First index of the selected run.</param>
        /// <param name="b">First index after the run, possibly the end of the array.</param>
        /// <param name="position">Zero selects the symbol. Later positions select the count digits.</param>
        [Prove, NoThrow, NoOverflow]
        static bool EveryRun(char[] chars, int a, int b, int position)
        {
            Prove.Assume(1 <= chars.Length && chars.Length <= 2000);
            Prove.Assume(0 <= a && a < b && b <= chars.Length);
            Prove.Assume(a == 0 || chars[a - 1] != chars[a]);
            Prove.Assume(b == chars.Length || chars[b] != chars[a]);
            Prove.Assume(Contract.ForAll(a, b, t => chars[t] == chars[a]));
            Prove.Assume(0 <= position && position < Width(b - a));

            char expected = Expected(chars, a, b, position);
            int offset = Size(chars, a);
            int next = Size(chars, b);
            int length = Size(chars, chars.Length);

            int used = new Solution().Compress(chars);
            return used == length && used <= chars.Length && 0 <= offset &&
                next == offset + Width(b - a) && next <= used &&
                chars[offset + position] == expected;
        }
    }
}
