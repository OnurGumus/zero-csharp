using System;
using System.Collections.Generic;

// 2390. Removing stars from a string
namespace LeetCode75Sample.RemoveStars
{
    /// <summary>Use the live prefix of the buffer as a stack.</summary>
    public class Solution
    {
        /// <summary>A star discards the most recent surviving letter. The next push reuses its slot.</summary>
        /// <param name="s">Up to 100,000 letters and stars. Each star has a letter to remove.</param>
        public string RemoveStars(string s)
        {
            var stack = new char[s.Length];
            int size = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '*') size--;
                else stack[size++] = s[i];
            }
            return new string(stack, 0, size);
        }
    }
}

// 735. Asteroid collision
namespace LeetCode75Sample.AsteroidCollision
{
    /// <summary>Only a right mover followed by a left mover can collide.</summary>
    public class Solution
    {
        /// <summary>Only an adjacent pair moving toward each other needs another reduction.</summary>
        internal static bool Collides(int top, int rock) =>
            top > 0 && rock < 0;

        /// <summary>Positive means the older asteroid wins, zero destroys both, negative keeps the newcomer.</summary>
        internal static int Duel(int older, int incoming) => older + incoming;

        /// <summary>A survivor may meet many smaller asteroids. Every popped entry leaves forever.</summary>
        public int[] AsteroidCollision(int[] asteroids)
        {
            var stack = new int[asteroids.Length];
            int n = 0;
            for (int i = 0; i < asteroids.Length; i++)
            {
                int rock = asteroids[i];
                while (n > 0 && stack[n - 1] > 0 && stack[n - 1] < -rock)
                    n--;
                if (n == 0 || !Collides(stack[n - 1], rock))
                    stack[n++] = rock;
                else if (Duel(stack[n - 1], rock) == 0)
                    n--;
            }
            return stack.AsSpan(0, n).ToArray();
        }
    }
}

// 394. Decode string
namespace LeetCode75Sample.DecodeString
{
    /// <summary>Remember the outer text and repeat count at each opening bracket.</summary>
    public class Solution
    {
        /// <summary>Reserve the saved prefix and one slot per character in each copy.</summary>
        internal static int Capacity(int parent, int size, int times) =>
            parent + times * size;

        /// <summary>Accumulate a decimal count one digit at a time, including internal zeroes.</summary>
        internal static int AppendDigit(int prefix, char digit) => prefix * 10 + digit - '0';

        /// <summary>Write one complete block and return the next unused position.</summary>
        internal static int Append(char[] buffer, int start, string block)
        {
            block.AsSpan().CopyTo(buffer.AsSpan(start));
            return start + block.Length;
        }

        internal static string Close(string parent, string child, int times)
        {
            var result = new char[Capacity(parent.Length, child.Length, times)];
            int start = Append(result, 0, parent);
            for (int i = 0; i < times; i++) start = Append(result, start, child);
            return new string(result);
        }

        private static Tuple<string, int> Step(string text, int count, string parent, int times, char c)
        {
            if (char.IsAsciiDigit(c)) return new(text, AppendDigit(count, c));
            if (c == '[') return new("", 0);
            if (c == ']') return new(Close(parent, text, times), 0);
            return new(text + char.ToString(c), count);
        }

        /// <summary>Restore the innermost saved pair when a block ends.</summary>
        public string DecodeString(string s)
        {
            var frames = new Stack<Tuple<string, int>>();
            var empty = new Tuple<string, int>("", 0);
            var state = empty;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '[') frames.Push(state);
                var saved = c == ']' ? frames.Pop() : empty;
                state = Step(state.Item1, state.Item2, saved.Item1, saved.Item2, c);
            }
            return state.Item1;
        }
    }
}

// 933. Number of recent calls
namespace LeetCode75Sample.RecentCounter
{
    /// <summary>Ordered timestamps make expired calls a prefix.</summary>
    public partial class RecentCounter
    {
        // The problem permits at most 10,000 calls. Keep two indices into that history.
        private readonly int[] times = new int[10000];
        private int first, used;

        /// <summary>Count both endpoints. Each position enters and leaves the window at most once.</summary>
        public int Ping(int t)
        {
            var history = times;
            int i = first, end = used;
            history[end] = t;
            // The new call is a sentinel. It cannot be older than itself.
            while (history[i] < t - 3000)
            {
                i++;
            }
            first = i;
            used = end + 1;
            return used - first;
        }
    }
}

// 649. Dota2 senate
namespace LeetCode75Sample.Dota2Senate
{
    /// <summary>Schedule surviving senators one round after their current turn.</summary>
    public class Solution
    {
        /// <summary>The earlier of the two heads gets to ban the other.</summary>
        internal static bool RadiantActs(int r, int d) =>
            r < d;

        /// <summary>Compare the two earliest opponents. Only the first gets another turn.</summary>
        public string PredictPartyVictory(string senate)
        {
            var radiant = new Queue<int>();
            var dire = new Queue<int>();
            for (int i = 0; i < senate.Length; ++i)
                (senate[i] == 'R' ? radiant : dire).Enqueue(i);
            while (radiant.Count > 0 && dire.Count > 0)
            {
                int r = radiant.Dequeue(), d = dire.Dequeue();
                (RadiantActs(r, d) ? radiant : dire).Enqueue(Next(r, d, senate.Length));
            }
            return radiant.Count > 0 ? "Radiant" : "Dire";
        }

        /// <summary>The winner keeps the same seat in the next round.</summary>
        internal static int Next(int r, int d, int seats) => Math.Min(r, d) + seats;
    }
}
