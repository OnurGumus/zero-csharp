using System;
using System.Collections.Generic;
using System.Linq;

// 1768. Merge strings alternately
namespace LeetCode75Sample.MergeAlternately
{
    public class Solution
    {
        /// <summary>Alternates letters starting with word1, then appends the longer word's suffix.</summary>
        /// <remarks>Both inputs contain 1 to 100 lowercase English letters.
        /// The proof checks the buffer and the string conversion separately.</remarks>
        public string MergeAlternately(string word1, string word2) =>
            new string(Interleave(word1, word2));

        /// <summary>Fills one output position per iteration in linear time.</summary>
        /// <remarks>Each complete pair consumes one letter from each word.
        /// After the pairs, subtract the number of letters supplied by the shorter word
        /// to recover the position in the longer one.</remarks>
        internal static char[] Interleave(string a, string b)
        {
            var output = new char[a.Length + b.Length];
            int pairs = Math.Min(a.Length, b.Length);
            for (int i = 0; i < output.Length; i++)
            {
                if (i < 2 * pairs)
                    output[i] = i % 2 == 0 ? a[i / 2] : b[i / 2];
                else
                    output[i] = a.Length > b.Length ? a[i - pairs] : b[i - pairs];
            }
            return output;
        }
    }
}

// 1071. Greatest common divisor of strings
namespace LeetCode75Sample.GcdOfStrings
{
    public class Solution
    {
        /// <summary>Finds the longest block whose repetitions form both words.</summary>
        /// <param name="str1">Supplies the prefix to test at each length.</param>
        /// <param name="str2">Must repeat that same prefix a whole number of times.</param>
        /// <remarks>LeetCode 1071 allows 1 to 1,000 uppercase letters per word.
        /// Every character comparison is ordinal, so the same search works on
        /// arbitrary UTF-16 code units within those length bounds.</remarks>
        /// <returns>The common block, or the empty string if no such block exists.</returns>
        public string GcdOfStrings(string str1, string str2)
        {
            // Every common block is a prefix. Try longer ones first, checking
            // the characters only when both words fit a whole number of blocks.
            for (int size = Math.Min(str1.Length, str2.Length); size > 0; size--)
            {
                if (str1.Length % size == 0 && str2.Length % size == 0 &&
                    Matches(str1, str1, size) && Matches(str2, str1, size))
                    return str1.Substring(0, size);
            }
            return "";
        }

        /// <summary>Checks the first block against the prefix, then each later
        /// character against the one exactly one block earlier.</summary>
        /// <remarks>Once the first block agrees, each successful comparison
        /// carries that agreement forward by one block. The caller checks
        /// divisibility first so the last block cannot be partial.</remarks>
        private static bool Matches(string text, string source, int size)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != (i < size ? source[i] : text[i - size]))
                    return false;
            }
            return true;
        }
    }
}

// 1431. Kids with the greatest number of candies
namespace LeetCode75Sample.KidsWithCandies
{
    public class Solution
    {
        /// <summary>Checks each child's chance of tying or beating the original leader.</summary>
        /// <param name="candies">The starting counts for 2 to 100 children, each from 1 to 100.</param>
        /// <param name="extraCandies">The 1 to 50 candies awarded in each independent scenario.</param>
        /// <returns>One flag per child, in the original order. A tie counts as success.</returns>
        public IList<bool> KidsWithCandies(int[] candies, int extraCandies)
        {
            // Only the chosen child's count can increase. Comparing with the
            // original maximum therefore works even for the leader herself.
            int most = candies.Max();
            var result = new bool[candies.Length];
            for (int i = 0; i < candies.Length; i++)
                result[i] = candies[i] + extraCandies >= most;
            return result;
        }
    }
}

// 605. Can place flowers
namespace LeetCode75Sample.CanPlaceFlowers
{
    /// <summary>Decide whether a row has space for n more flowers.</summary>
    public class Solution
    {
        /// <summary>Plants at the first legal opportunity, leaving the input unchanged.</summary>
        /// <param name="flowerbed">One to 20,000 plots. Ones mark existing flowers, with no adjacent ones.</param>
        /// <param name="n">The requested number of additions, from zero to the row length.</param>
        /// <returns>True when at least n new flowers fit without sharing an edge.</returns>
        /// <remarks>The earliest available plot is safe to take. Moving the first
        /// planned flower to that plot leaves at least as much space on its right.</remarks>
        public bool CanPlaceFlowers(int[] flowerbed, int n)
        {
            int count = 0;
            bool plantedLeft = false;
            for (int i = 0; i < flowerbed.Length; i++)
            {
                // Only a new flower on the immediate left can change the
                // availability we read from the original row.
                bool plant = !plantedLeft && flowerbed[i] == 0 &&
                    (i == 0 || flowerbed[i - 1] == 0) &&
                    (i + 1 == flowerbed.Length || flowerbed[i + 1] == 0);
                if (plant) count++;
                plantedLeft = plant;
            }
            return count >= n;
        }
    }
}

// 345. Reverse vowels of a string
namespace LeetCode75Sample.ReverseVowels
{
    /// <summary>Reverse the vowel sequence while preserving every other position.</summary>
    public class Solution
    {
        /// <summary>Pairs the outermost remaining vowels, moving both their letters and their case.</summary>
        /// <param name="s">One to 300,000 printable ASCII characters.</param>
        /// <returns>The original text with only its vowel occurrences reversed.</returns>
        public string ReverseVowels(string s)
        {
            char[] letters = s.ToCharArray();
            int left = 0, right = s.Length - 1;
            while (left < right)
            {
                if (!IsVowel(s[left])) left++;
                else if (!IsVowel(s[right])) right--;
                else
                {
                    // Read both characters from the original word. Neither write
                    // can overwrite a character needed by the other.
                    letters[left] = s[right];
                    letters[right] = s[left];
                    left++;
                    right--;
                }
            }
            return new string(letters);
        }

        /// <summary>Recognizes both cases of each of the five English vowel letters.</summary>
        private static bool IsVowel(char c) => "aeiouAEIOU".Contains(c);
    }
}

// 151. Reverse words in a string
namespace LeetCode75Sample.ReverseWords
{
    /// <summary>Reverse the order of words and normalize spaces.</summary>
    public class Solution
    {
        /// <summary>Reads the input from the right and copies each whole word in its original direction.</summary>
        /// <param name="s">One to 10,000 characters containing at least one word, with spaces as separators.</param>
        /// <returns>Words in reverse order, with one space between neighbors and none at either end.</returns>
        /// <remarks>Each input character is visited once and copied at most once.
        /// The scan and the output buffer both scale linearly with the input length.</remarks>
        public string ReverseWords(string s)
        {
            // Budget one extra slot so that even the final word can get a space.
            var buffer = new char[s.Length + 1];
            int written = 0, end = s.Length;
            int i = s.Length;
            while (i > 0)
            {
                i--;
                if (s[i] == ' ')
                {
                    end = i;
                }
                else if (i == 0 || s[i - 1] == ' ')
                {
                    // At the first letter, the whole word is now known.
                    int length = end - i;
                    // Copy forward so the letters inside the word keep their order.
                    s.AsSpan(i, length).CopyTo(buffer.AsSpan(written));
                    written += length;
                    buffer[written++] = ' ';
                    end = i;
                }
            }
            // Omit the final separator. At least one word was guaranteed.
            return new string(buffer, 0, written - 1);
        }
    }
}

// 238. Product of array except self
namespace LeetCode75Sample.ProductExceptSelf
{
    /// <summary>Multiply all entries except the one at the output index.</summary>
    public class Solution
    {
        /// <summary>Builds the products to the left, then includes the products to the right.</summary>
        /// <param name="nums">Two to 100,000 values from -30 to 30. Every prefix, suffix
        /// and answer must fit a signed 32-bit integer.</param>
        /// <returns>At each index, the product of the entries strictly before and after it.</returns>
        /// <remarks>The output doubles as scratch space. Two linear passes use constant
        /// extra space, and neither pass divides by a potentially zero factor.</remarks>
        public int[] ProductExceptSelf(int[] nums)
        {
            var answer = new int[nums.Length];
            int prefix = 1;
            for (int i = 0; i < nums.Length; i++)
            {
                // Save before multiplying so the current number stays out.
                answer[i] = prefix;
                prefix = unchecked(prefix * nums[i]);
            }

            int suffix = 1, end = nums.Length;
            while (end > 0)
            {
                end--;
                // Only positions after end contributed to suffix. Zeros need no special case.
                answer[end] = unchecked(answer[end] * suffix);
                suffix = unchecked(suffix * nums[end]);
            }
            return answer;
        }
    }
}

// 334. Increasing triplet subsequence
namespace LeetCode75Sample.IncreasingTriplet
{
    /// <summary>Look for three strictly increasing values in index order.</summary>
    public class Solution
    {
        /// <summary>Track the lowest ending values for a single entry and an increasing pair.</summary>
        /// <param name="nums">One to 500,000 signed integers. Equal values cannot extend a sequence.</param>
        /// <returns>True when a later value can extend an increasing pair.</returns>
        public bool IncreasingTriplet(int[] nums)
        {
            int smallest = int.MaxValue, middle = int.MaxValue;
            for (int i = 0; i < nums.Length; i++)
            {
                int x = nums[i];
                // A new minimum leaves the earlier pair intact. In [2, 4, 1, 5],
                // the 4 still has its original partner 2 when the 5 arrives.
                if (x <= smallest) smallest = x;
                else if (x <= middle) middle = x;
                else return true;
            }
            return false;
        }
    }
}

// 443. String compression
namespace LeetCode75Sample.StringCompression
{
    /// <summary>Replace each consecutive run with its symbol and, for repeats, its decimal length.</summary>
    public class Solution
    {
        /// <summary>Compresses the input in place and returns the length of the meaningful prefix.</summary>
        /// <param name="chars">One to 2,000 characters. Digits are valid input symbols.</param>
        /// <returns>The number of encoded characters. Slots after this prefix are unspecified.</returns>
        /// <remarks>A run never takes more space than its input, so writing a complete
        /// run leaves the next unread character intact. The scan uses constant extra space.</remarks>
        public int Compress(char[] chars)
        {
            int write = 0, start = 0;
            for (int read = 0; read < chars.Length; read++)
            {
                if (read + 1 < chars.Length && chars[read] == chars[read + 1]) continue;

                // The last symbol is still intact. Counts have at most four digits.
                int count = read - start + 1;
                chars[write++] = chars[read];
                if (count >= 1000) chars[write++] = (char)('0' + count / 1000);
                if (count >= 100) chars[write++] = (char)('0' + count / 100 % 10);
                if (count >= 10) chars[write++] = (char)('0' + count / 10 % 10);
                if (count > 1) chars[write++] = (char)('0' + count % 10);
                start = read + 1;
            }
            return write;
        }
    }
}
