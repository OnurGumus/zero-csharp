using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;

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

            var result = new Solution().RemoveStars(s);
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

        /// <summary>The only new boundary after a pop is the exposed predecessor and the surviving arrival.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ExposedPair(int previous, int top, int rock)
        {
            Prove.Assume(-1000 <= previous && previous <= 1000 && previous != 0);
            Prove.Assume(-1000 <= top && top <= 1000 && top != 0);
            Prove.Assume(-1000 <= rock && rock <= 1000 && rock != 0);
            Prove.Assume(previous < 0 || top > 0);
            bool fight = Solution.Collides(top, rock);
            int outcome = Solution.Duel(top, rock);
            bool pop = fight && outcome <= 0;
            bool alive = !fight || outcome < 0;
            bool repeat = pop && alive && Solution.Collides(previous, rock);
            return (pop == (top > 0 && top <= -rock)) &&
                (alive == (rock > 0 || top < -rock)) &&
                (repeat == (previous > 0 && top < -rock)) &&
                (pop || !alive || top < 0 || rock > 0);
        }

        // For each incoming asteroid, cut off the maximal suffix of smaller
        // right movers. At its left boundary at most one tie or loss remains.
        [Prove, SeparateInputs, NoThrow, NoOverflow]
        static bool Survivors(int[] asteroids, int[] rows, int[] sizes, int[] stop, int k)
        {
            Prove.ReadOnly(asteroids);
            Prove.Assume(
                asteroids.Length <= 10000 && 0 <= k && k <= asteroids.Length &&
                sizes.Length == asteroids.Length + 1 && sizes[0] == 0 &&
                stop.Length == asteroids.Length && rows.Length == 16384 * asteroids.Length + asteroids.Length &&
                Contract.ForAll(0, asteroids.Length, i =>
                    -1000 <= asteroids[i] && asteroids[i] <= 1000 && asteroids[i] != 0 &&
                    0 <= stop[i] && stop[i] <= sizes[i] && sizes[i] <= i) &&
                Contract.ForAll(0, asteroids.Length, i =>
                    stop[i] == 0 || rows[16384 * i + stop[i] - 1] < 0 ||
                    rows[16384 * i + stop[i] - 1] >= -asteroids[i]) &&
                Contract.ForAll(0, asteroids.Length, i =>
                    sizes[i + 1] == (stop[i] == 0 || asteroids[i] > 0 || rows[16384 * i + stop[i] - 1] < 0
                        ? stop[i] + 1 : rows[16384 * i + stop[i] - 1] == -asteroids[i] ? stop[i] - 1 : stop[i])) &&
                Contract.ForAll(0, 16384 * asteroids.Length, x =>
                    (x & 16383) < stop[x >> 14] || (x & 16383) >= sizes[x >> 14] ||
                    (rows[x] > 0 && rows[x] < -(long)asteroids[x >> 14])) &&
                Contract.ForAll(0, rows.Length, x => x < 16384 ||
                    (x & 16383) >= sizes[x >> 14] ||
                    (rows[x] != 0 && rows[x] ==
                        ((x & 16383) == stop[(x >> 14) - 1] ? asteroids[(x >> 14) - 1] : rows[x - 16384]))));
            var answer = new Solution().AsteroidCollision(asteroids);
            return answer.Length == sizes[asteroids.Length] && (k >= answer.Length || answer[k] == rows[16384 * asteroids.Length + k]);
        }
    }
}

// 394. Decode string
namespace LeetCode75Sample.DecodeString
{
    static class Proof
    {
        /// <summary>Every transition of the public balanced scan preserves the decoded prefix and pending count.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool EveryEncoding(string text, int count, string parent, int times, char c)
        {
            Prove.Assume(text.Length <= 100000 && 0 <= count && count <= 300);
            Prove.Assume('0' <= c && c <= '9' || 'a' <= c && c <= 'z' || c == '[' || c == ']');
            Prove.Assume(c < '0' || c > '9' || 10 * count + (c - '0') <= 300);
            Prove.Assume(c != ']' || 1 <= times && times <= 300);
            Prove.Assume(c != ']' || parent.Length + (long)times * text.Length <= 100000);
            var next = Prove.FrameStep<Solution>(text, count, parent, times, c,
                nameof(Solution.DecodeString), 30, '[', ']');
            if (c == '[') return next.Item1 == "" && next.Item2 == 0;
            if (c == ']') return next.Item1 == parent + string.Concat(Enumerable.Repeat(text, times)) && next.Item2 == 0;
            if (c >= 'a') return next.Item1 == text + char.ToString(c) && next.Item2 == count;
            return next.Item1 == text && next.Item2 == 10 * count + (c - '0');
        }

        /// <summary>Recover both the prefix and the final digit from the new repeat count.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool DecimalPlace(int prefix, char digit)
        {
            Prove.Assume(0 <= prefix && prefix <= 30);
            Prove.Assume('0' <= digit && digit <= '9');
            int n = Solution.AppendDigit(prefix, digit);
            return n / 10 == prefix && n % 10 == digit - '0';
        }

        /// <summary>Each block advances by its full length and preserves every character outside the write.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool AppendBlock(char[] buffer, int start, string block, int k)
        {
            Prove.Assume(0 <= start && start <= buffer.Length && buffer.Length <= 100000);
            Prove.Assume(block.Length <= buffer.Length - start);
            Prove.Assume(0 <= k && k < buffer.Length);
            char old = buffer[k];
            int next = Solution.Append(buffer, start, block);
            return next == start + block.Length &&
                buffer[k] == (start <= k && k < next ? block[k - start] : old);
        }

        /// <summary>Closing a frame preserves the parent and appends every copy in order.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ExpandFrame(string parent, string child, int times)
        {
            Prove.Assume(1 <= times && times <= 300);
            Prove.Assume(parent.Length + (long)times * child.Length <= 100000);
            string result = Solution.Close(parent, child, times);
            return result == parent + string.Concat(Enumerable.Repeat(child, times));
        }

        /// <summary>Exercise nested and adjacent frames with arbitrary lowercase payloads.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool NestedBlocks(char x, char y)
        {
            Prove.Assume('a' <= x && x <= 'z' && 'a' <= y && y <= 'z');
            var a = char.ToString(x);
            var b = char.ToString(y);
            var opening = string.Concat("2[", a, "3[", b);
            var input = opening + "]]2[z]";
            var part = string.Concat(a, b, b, b);
            return new Solution().DecodeString(input) == part + part + "zz";
        }

        /// <summary>Every legal count expands a two-character block, including counts with zero digits.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool DecimalBlock(int n)
        {
            Prove.Assume(1 <= n && n <= 300);
            string expected = string.Concat(Enumerable.Repeat("ab", n));
            string ones = char.ToString((char)('0' + n % 10));
            if (n < 10) return new Solution().DecodeString(ones + "[ab]") == expected;
            string tens = char.ToString((char)('0' + n / 10 % 10));
            if (n < 100) return new Solution().DecodeString(tens + ones + "[ab]") == expected;
            string hundreds = char.ToString((char)('0' + n / 100));
            return new Solution().DecodeString(hundreds + tens + ones + "[ab]") == expected;
        }

        /// <summary>Compute the complete frame size without truncating the repeat count or overflowing.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FrameCapacity(int parent, int size, int times)
        {
            Prove.Assume(0 <= parent && parent <= 100000 && 0 <= size && size <= 100000);
            Prove.Assume(1 <= times && times <= 300);
            int capacity = Solution.Capacity(parent, size, times);
            return capacity == (long)times * size + parent;
        }
    }
}

// 933. Number of recent calls
namespace LeetCode75Sample.RecentCounter
{
    public partial class RecentCounter
    {
        internal int[] Times => times;
        internal int First => first;
        internal int Used => used;
    }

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
        // Swap the front with its neighbor, then work on the shorter
        // suffix. Observe position k after moving that front by distance.
        [NoThrow, NoOverflow]
        static char Slide(string word, int distance, int k)
        {
            Contract.Requires(0 <= distance && distance < word.Length);
            Contract.Requires(0 <= k && k < word.Length);
            Contract.Ensures(Contract.Result<char>() == word[k < distance ? k + 1 : k == distance ? 0 : k]);
            if (distance == 0) return word[k];
            if (k == 0) return word[1];
            return Slide(word.Remove(1, 1), distance - 1, k - 1);
        }

        static string AfterBan(string seats, int target) =>
            seats.Remove(target, 1).Substring(1) + seats.Substring(0, 1);

        /// <summary>Banning the earlier opponent only moves an opposing turn later.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool BanExchange(string seats, int early, int late, int k)
        {
            Prove.Assume(2 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(1 <= early && early <= late && late < seats.Length);
            Prove.Assume(seats[early] != seats[0] && seats[early] == seats[late]);
            Prove.Assume(0 <= k && k < seats.Length - 1);
            string earlier = AfterBan(seats, early);
            string later = AfterBan(seats, late);
            // Only the seats strictly between the two targets are crossed.
            int start = early - 1;
            return earlier.Length == seats.Length - 1 && later.Length == earlier.Length &&
                (early == late ? earlier[k] == later[k] :
                    later[start] == seats[early] &&
                    earlier[k] == (k < start ? later[k] : Slide(later.Substring(start), late - early - 1, k - start)));
        }

        [Deterministic, NoThrow, NoOverflow]
        static bool QueueWinner(string seats)
        {
            Contract.Requires(1 <= seats.Length && seats.Length <= 10000);
            Contract.Requires(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            string name = new Solution().PredictPartyVictory(seats);
            Contract.Assert(name == "Radiant" || name == "Dire");
            return name == "Radiant";
        }

        [Prove, NoThrow, NoOverflow]
        static bool WinningStrategy(string seats, int[] choices)
        {
            Prove.Assume(1 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(choices.Length >= seats.Length - 1);
            Prove.Assume(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            Agreement(seats);
            bool winner = QueueWinner(seats);
            return Play(seats, winner, choices) == winner;
        }

        [Prove, NoThrow, NoOverflow]
        static void Agreement(string seats)
        {
            Contract.Requires(1 <= seats.Length && seats.Length <= 10000);
            Contract.Requires(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            Contract.Ensures(QueueWinner(seats) == RadiantWins(seats));

            int first = FirstOpponent(seats);
            if (first >= 0)
            {
                string next = AfterBan(seats, first);
                // Expose the two queue executions for the induction step.
                _ = QueueWinner(next);
                Agreement(next);
            }
        }

        // The chosen party always bans the first opponent. The other side can
        // specify any legal target at each remaining length.
        [NoThrow, NoOverflow]
        static bool Play(string seats, bool party, int[] choices)
        {
            Contract.Requires(1 <= seats.Length && seats.Length <= 10000);
            Contract.Requires(choices.Length >= seats.Length - 1);
            Contract.Requires(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            Contract.Ensures(RadiantWins(seats) != party || Contract.Result<bool>() == party);

            int first = FirstOpponent(seats);
            bool actor = seats[0] == 'R';
            if (first < 0) return actor;

            int pick = choices[seats.Length - 2];
            int target = actor != party && pick > 0 && pick < seats.Length && seats[pick] != seats[0] ? pick : first;
            string next = AfterBan(seats, target);
            if (target != first)
                Delay(next, AfterBan(seats, first), first - 1, target - 2);
            return Play(next, party, choices);
        }

        // Both parties can replace a winning ban by any earlier legal ban.
        [Prove, NoThrow, NoOverflow]
        static bool EarlierBan(string seats, int early, int late)
        {
            Prove.Assume(3 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(1 <= early && early < late && late < seats.Length);
            Prove.Assume(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            Prove.Assume(seats[early] != seats[0] && seats[late] != seats[0]);
            string old = AfterBan(seats, late), improved = AfterBan(seats, early);
            Delay(old, improved, early - 1, late - 2);
            bool actor = seats[0] == 'R';
            return RadiantWins(old) != actor || RadiantWins(improved) == actor;
        }

        static int FirstOpponent(string seats) => seats.IndexOf(seats[0] == 'R' ? 'D' : 'R');

        [Deterministic, NoThrow, NoOverflow]
        static bool RadiantWins(string seats)
        {
            Contract.Requires(1 <= seats.Length && seats.Length <= 10000);
            int target = FirstOpponent(seats);
            return target < 0 ? seats[0] == 'R' : RadiantWins(AfterBan(seats, target));
        }

        // Change any subset of D turns to R. Stop once D wins the original
        // game or R wins the improved one. Either rules out a lost R win.
        [Prove, NoThrow, NoOverflow]
        static void MoreAllies(string old, string improved)
        {
            Prove.Decreases(old.Length);
            Contract.Requires(1 <= old.Length && old.Length <= 10000 && improved.Length == old.Length);
            Contract.Requires(Contract.ForAll(0, old.Length, i =>
                old[i] == 'D' && improved[i] == 'D' ||
                old[i] == 'R' && improved[i] == 'R' ||
                old[i] == 'D' && improved[i] == 'R'));
            Contract.Ensures(!RadiantWins(old) || RadiantWins(improved));
            int a = FirstOpponent(old), b = FirstOpponent(improved);
            if (a >= 0 && b >= 0) MoreAllies(AfterBan(old, a), AfterBan(improved, b));
        }

        // Move one R forward by a single turn. The same two senators
        // stay adjacent until one of them acts or is banned.
        [Prove, NoThrow, NoOverflow]
        static void EarlierAlly(string old, string improved, int pair)
        {
            Prove.Decreases(old.Length);
            Contract.Requires(2 <= old.Length && old.Length <= 10000 && improved.Length == old.Length);
            Contract.Requires(0 <= pair && pair < old.Length - 1);
            Contract.Requires(old[pair] == 'D' && old[pair + 1] == 'R');
            Contract.Requires(improved[pair] == 'R' && improved[pair + 1] == 'D');
            Contract.Requires(Contract.ForAll(0, old.Length, i =>
                i == pair || i == pair + 1 || (old[i] == 'R' || old[i] == 'D') && improved[i] == old[i]));
            Contract.Ensures(!RadiantWins(old) || RadiantWins(improved));
            int a = FirstOpponent(old), b = FirstOpponent(improved);
            string x = AfterBan(old, a), y = AfterBan(improved, b);
            if (pair == 0 || a >= pair) MoreAllies(x, y);
            else EarlierAlly(x, y, pair - 2);
        }

        // In both words the other seats keep their order. Follow the
        // delayed turn one position at a time, for either party.
        [Prove, NoThrow, NoOverflow]
        static void Delay(string old, string improved, int first, int last)
        {
            Prove.Decreases((long)last - first);
            Contract.Requires(1 <= old.Length && old.Length <= 10000 && improved.Length == old.Length);
            Contract.Requires(0 <= first && first <= last && last < old.Length);
            Contract.Requires(Contract.ForAll(0, old.Length, i => old[i] == 'R' || old[i] == 'D'));
            Contract.Requires(improved[last] == old[first]);
            Contract.Requires(Contract.ForAll(0, old.Length, i => i == last ||
                improved[i] == old[i < first || i > last ? i : i + 1]));
            Contract.Ensures(RadiantWins(old) == (old[first] == 'R') ||
                             RadiantWins(improved) != (old[first] == 'R'));

            if (first == last)
            {
                if (old[first] == 'D') MoreAllies(old, improved);
                else MoreAllies(improved, old);
            }
            else
            {
                if (old[first] == old[first + 1]) Delay(old, improved, first + 1, last);
                else
                {
                    string next = old.Substring(0, first) + (old[first] == 'D' ? "RD" : "DR") + old.Substring(first + 2);
                    if (old[first] == 'D') EarlierAlly(old, next, first);
                    else EarlierAlly(next, old, first);
                    Delay(next, improved, first + 1, last);
                }
            }
        }

        // Model the live order with consecutive tickets. A turn removes
        // the first member of each party. Only the actor joins the back.
        static bool FirstPartyWins(string seats)
        {
            var first = new Queue<int>();
            var second = new Queue<int>();
            for (int i = 0; i < seats.Length; i++)
                (seats[i] == 'R' ? first : second).Enqueue(i);
            while (first.Count > 0 && second.Count > 0)
            {
                int ticket = seats.Length + (seats.Length - first.Count - second.Count);
                int x = first.Dequeue(), y = second.Dequeue();
                if (y < x) second.Enqueue(ticket);
                else first.Enqueue(ticket);
            }
            return second.Count == 0;
        }

        /// <summary>Every seating agrees with removing the first opponent and rotating the actor.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool TurnOrder(string seats)
        {
            Prove.Assume(1 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            bool radiant = FirstPartyWins(seats);
            return new Solution().PredictPartyVictory(seats) == (radiant ? "Radiant" : "Dire");
        }

        /// <summary>The simulation terminates safely and names a party that held a seat.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SurvivingParty(string seats)
        {
            Prove.Assume(1 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(Contract.ForAll(0, seats.Length, i => seats[i] == 'R' || seats[i] == 'D'));
            string result = new Solution().PredictPartyVictory(seats);
            return result == "Radiant" && Contract.Exists(0, seats.Length, i => seats[i] == 'R') ||
                result == "Dire" && Contract.Exists(0, seats.Length, i => seats[i] == 'D');
        }

        /// <summary>A party with the first half of the turns can ban every opponent before they act.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool OpeningBloc(string seats)
        {
            Prove.Assume(1 <= seats.Length && seats.Length <= 10000);
            Prove.Assume(Contract.ForAll(0, seats.Length, i =>
                (seats[i] == 'R' || seats[i] == 'D') && (i >= seats.Length - i || seats[i] == seats[0])));
            return new Solution().PredictPartyVictory(seats) == (seats[0] == 'R' ? "Radiant" : "Dire");
        }

        /// <summary>Through four seats, a majority wins and the first seat breaks ties.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool SmallSenate(string seats)
        {
            Prove.Assume(1 <= seats.Length && seats.Length <= 4);
            int votes = 0;
            for (int i = 0; i < seats.Length; i++)
            {
                Prove.Assume(seats[i] == 'R' || seats[i] == 'D');
                votes += seats[i] == 'R' ? 1 : -1;
            }
            bool radiant = votes > 0 || votes == 0 && seats[0] == 'R';
            return new Solution().PredictPartyVictory(seats) == (radiant ? "Radiant" : "Dire");
        }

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

        /// <summary>Every surviving turn, even one before the banned senator, precedes the winner by less than a round.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool LiveWindow(int r, int d, int n, int pending)
        {
            Prove.Assume(1 <= n && n <= 10000);
            Prove.Assume(0 <= r && r <= 100000000 && 0 <= d && d <= 100000000);
            Prove.Assume(r != d && r - d < n && d - r < n);
            Prove.Assume(0 <= pending && pending <= 100000000 && pending != d && pending != r);
            Prove.Assume(pending > r || pending > d);
            Prove.Assume(pending - r < n && pending - d < n);
            bool radiant = Solution.RadiantActs(r, d);
            int winner = (radiant ? r : d);
            int next = Solution.Next(r, d, n);
            return winner < pending && next == winner + n &&
                pending < next && next - pending < n;
        }
    }
}
