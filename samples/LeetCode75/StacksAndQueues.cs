using System;
using System.Collections.Generic;
using System.Text;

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
        /// <summary>Positive means the older asteroid wins, zero destroys both, negative keeps the newcomer.</summary>
        internal static int Duel(int older, int incoming) => older + incoming;

        /// <summary>A survivor may meet many smaller asteroids. Every popped entry leaves forever.</summary>
        public int[] AsteroidCollision(int[] asteroids)
        {
            var stack = new int[asteroids.Length];
            int n = 0;
            foreach (int rock in asteroids)
            {
                bool alive = true;
                while (alive && rock < 0 && n > 0 && stack[n - 1] > 0)
                {
                    int result = Duel(stack[n - 1], rock);
                    if (result <= 0) n--;
                    alive = result < 0;
                }
                if (alive) stack[n++] = rock;
            }
            return stack[..n];
        }
    }
}

// 394. Decode string
namespace LeetCode75Sample.DecodeString
{
    /// <summary>Remember the outer text and repeat count at each opening bracket.</summary>
    public class Solution
    {
        /// <summary>Accumulate a decimal count one digit at a time, including internal zeroes.</summary>
        internal static int AppendDigit(int prefix, char digit) => prefix * 10 + digit - '0';

        /// <summary>Close the innermost block first so its parent repeats already decoded text.</summary>
        public string DecodeString(string s)
        {
            var frames = new Stack<(StringBuilder, int)>();
            var text = new StringBuilder();
            int count = 0;
            foreach (char c in s)
            {
                if (char.IsAsciiDigit(c)) count = AppendDigit(count, c);
                else if (c == '[')
                {
                    frames.Push((text, count));
                    text = new StringBuilder();
                    count = 0;
                }
                else if (c == ']')
                {
                    string inner = text.ToString();
                    (text, int times) = frames.Pop();
                    for (int i = 0; i < times; i++) text.Append(inner);
                }
                else text.Append(c);
            }
            return text.ToString();
        }
    }
}

// 933. Number of recent calls
namespace LeetCode75Sample.RecentCounter
{
    /// <summary>Ordered timestamps make expired calls a prefix.</summary>
    public class RecentCounter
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
                (r < d ? radiant : dire).Enqueue(Next(r, d, senate.Length));
            }
            return radiant.Count > 0 ? "Radiant" : "Dire";
        }

        /// <summary>The winner keeps the same seat in the next round.</summary>
        internal static int Next(int r, int d, int seats) => Math.Min(r, d) + seats;
    }
}
