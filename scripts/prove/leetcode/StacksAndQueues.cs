using System;
using System.Diagnostics.Contracts;

// 2390. Removing stars from a string
namespace LeetCode75Sample.RemoveStars
{
    static class Proof
    {
        /// <summary>A letter survives if the balance never falls back to its old depth.
        /// Its final position equals that depth, even when several letters have the same value.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SurvivingPrefix(string s, int[] depth, int p)
        {
            Prove.Assume(1 <= s.Length && s.Length <= 100000 && 0 <= p && p < s.Length);
            Prove.Assume(depth.Length == s.Length + 1 && depth[0] == 0);
            Prove.Assume(Contract.ForAll(0, depth.Length, j => 0 <= depth[j] && depth[j] <= j));
            Prove.Assume(Contract.ForAll(0, s.Length, j =>
                depth[j + 1] == (long)depth[j] + (s[j] == '*' ? -1 : 1)));

            var result = new Solution().RemoveStars(s, depth, p);
            if (result.Length != depth[s.Length]) return false;
            return s[p] == '*' || Contract.Exists(p + 1, depth.Length, j => depth[j] <= depth[p]) ||
                result[depth[p]] == s[p];
        }
    }
}

// 735. Asteroid collision
namespace LeetCode75Sample.AsteroidCollision
{
    static class Proof
    {
        /// <summary>The sign selects the larger magnitude. Equal magnitudes give neither survivor.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool CollisionOutcome(int left, int right)
        {
            Prove.Assume(1 <= left && left <= 1000);
            Prove.Assume(-1000 <= right && right <= -1);
            return (Solution.Duel(left, right) > 0) == (left > -right) &&
                (Solution.Duel(left, right) < 0) == (left < -right);
        }
    }
}

// 394. Decode string
namespace LeetCode75Sample.DecodeString
{
    static class Proof
    {
        /// <summary>Recover both the prefix and the final digit from the new repeat count.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool DecimalPlace(int prefix, char digit)
        {
            Prove.Assume(0 <= prefix && prefix <= 30);
            Prove.Assume('0' <= digit && digit <= '9');
            int n = Solution.AppendDigit(prefix, digit);
            return n / 10 == prefix && n % 10 == digit - '0';
        }
    }
}

// 933. Number of recent calls
namespace LeetCode75Sample.RecentCounter
{
    static class Proof
    {
        /// <summary>The first ping sees an empty history with room for every legal call.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EmptyHistory()
        {
            var counter = new RecentCounter();
            return counter.First == 0 && counter.Used == 0 && counter.Times.Length == 10000;
        }

        /// <summary>Append the timestamp and locate the first live call. Ordered times
        /// make every later call live as well. Observe any old slot to check preservation.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool InclusiveWindow(RecentCounter counter, int t, int k)
        {
            var times = counter.Times;
            int n = counter.Used;
            Prove.Assume(1 <= t && t <= 1000000000);
            Prove.Assume(times.Length == 10000 && 0 <= n && n < times.Length);
            Prove.Assume(0 <= counter.First && counter.First <= n && 0 <= k && k <= n);
            Prove.Assume(Contract.ForAll(0, counter.First, j => times[j] < t - 3000));
            int old = times[k];
            int count = counter.Ping(t);
            return counter.Used == n + 1 && counter.Times[n] == t &&
                (k == n || counter.Times[k] == old) &&
                0 <= counter.First && counter.First <= n && count == n + 1 - counter.First &&
                counter.Times[counter.First] >= t - 3000 && (k >= counter.First || old < t - 3000);
        }
    }
}

// 649. Dota2 senate
namespace LeetCode75Sample.Dota2Senate
{
    static class Proof
    {
        /// <summary>The earliest senator keeps their seat and returns after every pending turn within the round.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool NextRound(int r, int d, int n, int pending)
        {
            Prove.Assume(1 <= n && n <= 10000);
            Prove.Assume(0 <= r && r <= 100000000 && 0 <= d && d <= 100000000);
            Prove.Assume(r != d && r - d < n && d - r < n);
            Prove.Assume(r <= pending && d <= pending && pending - r < n && pending - d < n);
            return Solution.Next(r, d, n) > pending &&
                (r > d || Solution.Next(r, d, n) - n == r) &&
                (d > r || Solution.Next(r, d, n) - n == d);
        }
    }
}
