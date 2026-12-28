using System;
using System.Collections.Generic;

// 283. Move zeroes
namespace LeetCode75Sample.MoveZeroes
{
    /// <summary>Keep nonzero values in order and move zeroes to the end.</summary>
    public class Solution
    {
        /// <summary>Maintains a gap of zeroes between the packed prefix and the unread suffix.</summary>
        /// <param name="nums">One to 10,000 signed integers, updated in place.</param>
        /// <remarks>Each nonzero value takes the next free slot, so even repeated values
        /// keep their original order. The two cursors need constant space and make one pass.</remarks>
        public void MoveZeroes(int[] nums)
        {
            int write = 0;
            for (int read = 0; read < nums.Length; read++)
            {
                if (nums[read] == 0) continue;
                // Without a gap, clearing the source would erase the value we just kept.
                if (write != read)
                {
                    nums[write] = nums[read];
                    nums[read] = 0;
                }
                write++;
            }
        }
    }
}

// 392. Is subsequence
namespace LeetCode75Sample.IsSubsequence
{
    /// <summary>Find the letters of one string in another, in order.</summary>
    public class Solution
    {
        /// <summary>Uses the earliest available occurrence of each required character.</summary>
        /// <param name="s">The string to match, with at most 100 characters.</param>
        /// <param name="t">The text to scan, with at most 10,000 characters.</param>
        /// <returns>True when deleting zero or more characters from t can produce s.</returns>
        /// <remarks>Taking an earlier match leaves at least as much text for the remaining
        /// characters. Each text position is visited at most once, so repeated letters
        /// need distinct positions. The scan uses constant extra space.</remarks>
        public bool IsSubsequence(string s, string t)
        {
            int matched = 0;
            for (int j = 0; j < t.Length; j++)
            {
                // Check before indexing so an empty or completed pattern always succeeds.
                if (matched == s.Length) break;
                if (s[matched] == t[j]) matched++;
            }
            return matched == s.Length;
        }
    }
}

// 11. Container with most water
namespace LeetCode75Sample.MaxArea
{
    /// <summary>Find two lines that hold the most water.</summary>
    public class Solution
    {
        /// <summary>Discards the shorter wall after checking its widest remaining container.</summary>
        /// <param name="height">Two to 100,000 heights, each between zero and 10,000.</param>
        /// <returns>The largest width times the shorter of the two heights.</returns>
        /// <remarks>Moving the taller wall inward would reduce the width while the shorter
        /// wall still limits depth. On a tie either wall can go. Each step removes one
        /// wall, giving linear time and constant extra space.</remarks>
        public int MaxArea(int[] height)
        {
            int left = 0, right = height.Length - 1;
            int best = 0;
            while (left < right)
            {
                int area = (right - left) * Math.Min(height[left], height[right]);
                if (area > best) best = area;

                if (height[left] <= height[right]) left++;
                else right--;
            }
            return best;
        }
    }
}

// 1679. Max number of k sum pairs
namespace LeetCode75Sample.KSumPairs
{
    /// <summary>Count disjoint pairs whose sum is k.</summary>
    public class Solution
    {
        /// <summary>Match each number with a waiting occurrence of its only possible partner.</summary>
        /// <param name="nums">One to 100,000 values between one and one billion.</param>
        /// <param name="k">A target between one and one billion.</param>
        /// <returns>The maximum number of pairs that use each index at most once.</returns>
        /// <remarks>A waiting partner can always be used now. Saving it for later
        /// could only match it with another copy of the same value.</remarks>
        public int MaxOperations(int[] nums, int k)
        {
            var waiting = new Dictionary<int, int>();
            int pairs = 0;
            for (int i = 0; i < nums.Length; i++)
            {
                int value = nums[i], partner = k - value;
                // Look up the partner before saving this occurrence. Even when
                // value equals partner, the two indices must be different.
                if (waiting.TryGetValue(partner, out int available) && available > 0)
                {
                    waiting[partner] = available - 1;
                    pairs++;
                }
                else
                {
                    waiting.TryGetValue(value, out int copies);
                    waiting[value] = copies + 1;
                }
            }
            return pairs;
        }
    }
}

// 643. Maximum average subarray i
namespace LeetCode75Sample.MaxAverage
{
    /// <summary>Maximize the average of exactly k consecutive entries.</summary>
    public class Solution
    {
        /// <summary>Compares integer sums and rounds only the winning quotient.</summary>
        /// <param name="nums">One to 100,000 entries from −10,000 to 10,000.</param>
        /// <param name="k">A positive window width no greater than the array length.</param>
        /// <returns>The largest sum of k consecutive entries divided by k as a double.</returns>
        /// <remarks>All windows have the same positive denominator. Comparing sums
        /// avoids rounding during the scan. Start below every possible sum so a
        /// negative window can win even when every entry is negative.</remarks>
        public double FindMaxAverage(int[] nums, int k)
        {
            int sum = 0, best = int.MinValue;
            for (int i = 0; i < nums.Length; i++)
            {
                // Once the window is full, the arriving entry displaces the one k places back.
                int outgoing = i >= k ? nums[i - k] : 0;
                sum += nums[i] - outgoing;
                // A short prefix is not a candidate, even if it beats every full window.
                if (i + 1 >= k && sum > best)
                    best = sum;
            }
            return (double)best / k;
        }
    }
}

// 1456. Maximum number of vowels in a substring of given length
namespace LeetCode75Sample.MaxVowels
{
    /// <summary>Find the largest vowel count among all length-k substrings.</summary>
    public class Solution
    {
        /// <summary>Slide a window one character at a time, counting each occurrence separately.</summary>
        /// <param name="s">One to 100,000 lowercase English letters.</param>
        /// <param name="k">A positive substring length no greater than the text length.</param>
        /// <returns>The highest count in a complete window, or zero if there are no vowels.</returns>
        /// <remarks>After processing position i, the count covers the last k characters
        /// or the whole prefix if it is shorter. Each character enters once and leaves
        /// at most once, so the scan takes linear time and constant extra space.</remarks>
        public int MaxVowels(string s, int k)
        {
            int count = 0, best = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (IsVowel(s[i])) count++;
                if (i >= k && IsVowel(s[i - k])) count--;
                if (i + 1 >= k && count >= best) best = count;
            }
            return best;
        }

        /// <summary>Only the five lowercase English vowels contribute to the count.</summary>
        private static bool IsVowel(char c) =>
            c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';
    }
}

// 1004. Max consecutive ones iii
namespace LeetCode75Sample.LongestOnes
{
    /// <summary>Find the longest interval containing at most k zeroes.</summary>
    public class Solution
    {
        /// <summary>Grows the record length by one when possible. Otherwise slides it right by one.</summary>
        /// <param name="nums">One to 100,000 binary digits.</param>
        /// <param name="k">The number of zeroes we may flip, from zero through the input length.</param>
        /// <returns>The longest run obtainable with at most k flips.</returns>
        public int LongestOnes(int[] nums, int k)
        {
            int left = 0, zeroes = 0;
            for (int right = 0; right < nums.Length; right++)
            {
                if (nums[right] == 0) zeroes++;
                if (zeroes > k)
                {
                    // Sliding keeps the record width, even if this window costs too much.
                    if (nums[left] == 0) zeroes--;
                    left++;
                }
            }
            return nums.Length - left;
        }
    }
}

// 1493. Longest subarray of 1s after deleting one element
namespace LeetCode75Sample.DeleteOne
{
    /// <summary>Delete exactly one element to obtain the longest run of ones.</summary>
    public class Solution
    {
        /// <summary>Remembers the last zero. A new zero pushes the left edge past the old one.</summary>
        /// <param name="nums">One to 100,000 binary digits.</param>
        /// <returns>The longest run left after deleting exactly one entry, even on all ones.</returns>
        public int LongestSubarray(int[] nums)
        {
            int left = 0, previous = -1, best = 0;
            for (int right = 0; right < nums.Length; right++)
            {
                if (nums[right] == 0)
                {
                    left = previous + 1;
                    previous = right;
                }
                // The interval contains right - left + 1 items. Exactly one must go.
                if (right - left >= best) best = right - left;
            }
            return best;
        }
    }
}

// 1732. Find the highest altitude
namespace LeetCode75Sample.LargestAltitude
{
    /// <summary>Find the highest point of a ride that starts at altitude zero.</summary>
    public class Solution
    {
        /// <summary>After each leg, compare the new altitude with the best point visited so far.</summary>
        /// <param name="gain">One to 100 changes in elevation, each from −100 through 100.</param>
        public int LargestAltitude(int[] gain)
        {
            int altitude = 0, highest = 0;
            for (int i = 0; i < gain.Length; i++)
            {
                altitude += gain[i];
                if (altitude > highest) highest = altitude;
            }
            return highest;
        }
    }
}

// 724. Find pivot index
namespace LeetCode75Sample.PivotIndex
{
    /// <summary>Find the first index whose two sides have equal sums.</summary>
    public class Solution
    {
        /// <summary>Move one value at a time from right to left. Test for balance
        /// while the current value belongs to neither side.</summary>
        /// <param name="nums">One to 10,000 integers, each from −1,000 through 1,000.</param>
        /// <returns>The leftmost pivot, or −1 if every index fails the balance test.</returns>
        public int PivotIndex(int[] nums)
        {
            int right = 0;
            for (int i = 0; i < nums.Length; i++)
                right += nums[i];

            int left = 0;
            for (int i = 0; i < nums.Length; i++)
            {
                right -= nums[i];
                if (left == right) return i;
                left += nums[i];
            }
            return -1;
        }
    }
}
