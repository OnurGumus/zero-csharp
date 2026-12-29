// ./build.sh LeetCode75 && ./run.sh LeetCode75
// The solutions and matching proofs are grouped by topic under LeetCode75/
// and scripts/prove/leetcode/. See LeetCode75/README.md for the source.
using System;
using System.Collections.Generic;

namespace LeetCode75Sample;

public static class Program
{
    public static int Main()
    {
        Arena.LeakChecks = true;
        var arena = Arena.Create();
        int failed = Run(arena);
        if (failed == 0)
        {
            // The first pass initializes the runtime's shared comparers.
#if !ZERO_DOTNET
            using var guard = Arena.GuardHeapAllocations();
#endif
            failed = Run(arena);
        }
        // SAFETY: each problem's temporary objects have already gone away.
        unsafe { arena.Destroy(); }
        Arena.AssertNoLeaks();
        if (failed != 0)
        {
            Console.WriteLine($"Failed LeetCode {failed}");
            return 1;
        }
        Console.WriteLine("LeetCode 75 passed");
        return 0;
    }

    static int Run(Arena arena)
    {
        // Study plan order. The numbers are LeetCode problem IDs.
        ReadOnlySpan<int> problems =
        [
            1768, 1071, 1431, 605, 345, 151, 238, 334, 443,
            283, 392, 11, 1679, 643, 1456, 1004, 1493, 1732, 724,
            2215, 1207, 1657, 2352, 2390, 735, 394, 933, 649,
            2095, 328, 206, 2130, 104, 872, 1448, 437, 1372, 236,
            199, 1161, 700, 450, 841, 547, 1466, 399, 1926, 994,
            215, 2336, 2542, 2462, 374, 2300, 162, 875, 17, 216,
            1137, 746, 198, 790, 62, 1143, 714, 72, 338, 136, 1318,
            208, 1268, 435, 452, 739, 901
        ];
        foreach (int problem in problems)
        {
            if (!Round(arena, problem) || arena.Used != 0)
                return problem;
        }
        return 0;
    }

    static bool Round(Arena arena, int problem)
    {
        // SAFETY: only a Boolean leaves the scope. No solution retains state
        // between problems, including those that build a tree or a trie.
        unsafe
        {
#if ZERO && !ZERO_DOTNET
            // The SDK cannot yet follow all the calls (e.g. LINQ, node
            // rewrites and queues). Use its explicit object scope here.
            using var scope = arena.OpenObjectScope();
#else
            using var scope = Temporary.Open(arena);
#endif
            return Check(problem);
        }
    }

    static bool Same<T>(IList<T> actual, params T[] expected) where T : IEquatable<T>
    {
        if (actual.Count != expected.Length) return false;
        for (int i = 0; i < expected.Length; i++)
            if (!expected[i].Equals(actual[i])) return false;
        return true;
    }

    static bool Check(int problem)
    {
        switch (problem)
        {
            case 1768:
                var merge = new MergeAlternately.Solution();
                return merge.MergeAlternately("ab", "pqrs") == "apbqrs"
                    && merge.MergeAlternately("abcd", "pq") == "apbqcd";
            case 1071:
                var gcd = new GcdOfStrings.Solution();
                return gcd.GcdOfStrings("ABABAB", "ABAB") == "AB"
                    && gcd.GcdOfStrings("ABC", "ABD") == "";
            case 1431:
                return Same(new KidsWithCandies.Solution().KidsWithCandies([2, 3, 5, 1, 3], 3),
                    true, true, true, false, true);
            case 605:
                var flowers = new CanPlaceFlowers.Solution();
                int[] bed = [1, 0, 0, 0, 1];
                return flowers.CanPlaceFlowers(bed, 1) && !flowers.CanPlaceFlowers(bed, 2)
                    && flowers.CanPlaceFlowers([0], 1) && bed[2] == 0;
            case 345:
                return new ReverseVowels.Solution().ReverseVowels("IceCreAm") == "AceCreIm";
            case 151:
                return new ReverseWords.Solution().ReverseWords("  the sky  is blue ") == "blue is sky the";
            case 238:
                var products = new ProductExceptSelf.Solution();
                return Same(products.ProductExceptSelf([1, 2, 3, 4]), 24, 12, 8, 6)
                    && Same(products.ProductExceptSelf([-1, 1, 0, -3, 3]), 0, 0, 9, 0, 0);
            case 334:
                var triplet = new IncreasingTriplet.Solution();
                return triplet.IncreasingTriplet([2, 4, 1, 5]) && !triplet.IncreasingTriplet([1, 1, 2, 2]);
            case 443:
                char[] chars = "abbbbbbbbbbbb".ToCharArray();
                int length = new StringCompression.Solution().Compress(chars);
                return length == 4 && new string(chars, 0, length) == "ab12";
            case 283:
                int[] values = [0, 1, 0, 3, 12];
                new MoveZeroes.Solution().MoveZeroes(values);
                return Same(values, 1, 3, 12, 0, 0);
            case 392:
                var subsequence = new IsSubsequence.Solution();
                return subsequence.IsSubsequence("abc", "ahbgdc")
                    && !subsequence.IsSubsequence("aa", "abc")
                    && subsequence.IsSubsequence("", "");
            case 11:
                return new MaxArea.Solution().MaxArea([1, 8, 6, 2, 5, 4, 8, 3, 7]) == 49;
            case 1679:
                return new KSumPairs.Solution().MaxOperations([3, 1, 3, 4, 3], 6) == 1;
            case 643:
                var average = new MaxAverage.Solution();
                return average.FindMaxAverage([1, 12, -5, -6, 50, 3], 4) == 12.75
                    && average.FindMaxAverage([-5, -2], 1) == -2;
            case 1456:
                return new MaxVowels.Solution().MaxVowels("abciiidef", 3) == 3;
            case 1004:
                return new LongestOnes.Solution().LongestOnes([1, 1, 1, 0, 0, 0, 1, 1, 1, 1, 0], 2) == 6;
            case 1493:
                var delete = new DeleteOne.Solution();
                return delete.LongestSubarray([1, 1, 0, 1]) == 3 && delete.LongestSubarray([1, 1, 1]) == 2;
            case 1732:
                var altitude = new LargestAltitude.Solution();
                return altitude.LargestAltitude([-5, 1, 5, 0, -7]) == 1 && altitude.LargestAltitude([-5]) == 0;
            case 724:
                return new PivotIndex.Solution().PivotIndex([1, 7, 3, 6, 5, 6]) == 3;
            case 2215:
                var rows = new FindDifference.Solution().FindDifference([-1000, 2, 3, 3], [2, 4, 1000]);
                return rows.Count == 2 && Same(rows[0], -1000, 3) && Same(rows[1], 4, 1000);
            case 1207:
                var unique = new UniqueOccurrences.Solution();
                return unique.UniqueOccurrences([1, 2, 2, 1, 1, 3]) && !unique.UniqueOccurrences([1, 2]);
            case 1657:
                var close = new CloseStrings.Solution();
                return close.CloseStrings("cabbba", "abbccc") && !close.CloseStrings("aa", "bb");
            case 2352:
                return new EqualPairs.Solution().EqualPairs([[1, 1], [1, 1]]) == 4;
            case 2390:
                return new RemoveStars.Solution().RemoveStars("leet**cod*e") == "lecoe";
            case 735:
                var collision = new AsteroidCollision.Solution();
                return Same(collision.AsteroidCollision([10, 2, -5]), 10)
                    && collision.AsteroidCollision([8, -8]).Length == 0;
            case 394:
                return new DecodeString.Solution().DecodeString("3[a2[c]]x") == "accaccaccx";
            case 933:
                var calls = new RecentCounter.RecentCounter();
                return calls.Ping(1) == 1 && calls.Ping(100) == 2
                    && calls.Ping(3001) == 3 && calls.Ping(3002) == 3;
            case 649:
                var senate = new Dota2Senate.Solution();
                return senate.PredictPartyVictory("RDD") == "Dire" && senate.PredictPartyVictory("RD") == "Radiant";
            case 2095:
                var tail = new ListNode(4);
                var first = new ListNode(1, new(2, new(3, tail)));
                var middle = new DeleteMiddle.Solution();
                return middle.DeleteMiddle(first) == first && first.next!.next == tail
                    && middle.DeleteMiddle(tail) == null;
            case 328:
                var four = new ListNode(4);
                var three = new ListNode(3, four);
                var two = new ListNode(2, three);
                var one = new ListNode(1, two);
                return new OddEvenList.Solution().OddEvenList(one) == one
                    && one.next == three && three.next == two && two.next == four && four.next == null;
            case 206:
                var last = new ListNode(1);
                var head = new ListNode(1, last);
                return new ReverseList.Solution().ReverseList(head) == last
                    && last.next == head && head.next == null;
            case 2130:
                return new PairSum.Solution().PairSum(new(5, new(4, new(2, new(1))))) == 6;
            case 104:
                var depth = new MaxDepth.Solution();
                return depth.MaxDepth(null) == 0 && depth.MaxDepth(new(1, new(2, new(3)))) == 3;
            case 872:
                var leaves = new LeafSimilar.Solution();
                var tree = new TreeNode(3, new(1), new(2));
                return leaves.LeafSimilar(tree, new(7, new(1), new(4, new(2))))
                    && !leaves.LeafSimilar(tree, new(7, new(2), new(1)));
            case 1448:
                return new GoodNodes.Solution().GoodNodes(new(3, new(1, new(3)), new(4, new(1), new(5)))) == 4;
            case 437:
                var paths = new PathSum.Solution();
                return paths.PathSum(new(1, new(-1), new(-1)), 0) == 2
                    && paths.PathSum(new(0, new(0), new(0)), 0) == 5;
            case 1372:
                return new LongestZigZag.Solution().LongestZigZag(new(1, new(2, null, new(3, new(4))))) == 3;
            case 236:
                var p = new TreeNode(5);
                var q = new TreeNode(6);
                var parent = new TreeNode(2, p, q);
                var root = new TreeNode(3, parent, new(4));
                var ancestor = new LowestCommonAncestor.Solution();
                return ancestor.LowestCommonAncestor(root, p, q) == parent
                    && ancestor.LowestCommonAncestor(root, parent, p) == parent;
            case 199:
                return Same(new RightSideView.Solution().RightSideView(new(1, new(2, new(5)), new(3))), 1, 3, 5);
            case 1161:
                var levels = new MaxLevelSum.Solution();
                return levels.MaxLevelSum(new(-4, new(-1, new(-2)), new(-1))) == 2
                    && levels.MaxLevelSum(new(0, new(int.MaxValue), new(1))) == 2
                    && levels.MaxLevelSum(new(0, new(int.MinValue), new(-1))) == 1
                    && levels.MaxLevelSum(new(int.MinValue)) == 1;
            case 700:
                var child = new TreeNode(2, new(1), new(3));
                var bst = new TreeNode(4, child, new(7));
                var search = new SearchBST.Solution();
                return search.SearchBST(bst, 2) == child && search.SearchBST(bst, 6) == null;
            case 450:
                var after = new TreeRemove.Solution().DeleteNode(new(5, new(3), new(8, new(6, null, new(7)))), 5);
                return after?.val == 6 && after.left?.val == 3 && after.right?.val == 8
                    && after.right.left?.val == 7;
            case 841:
                var rooms = new KeysAndRooms.Solution();
                return rooms.CanVisitAllRooms(new IList<int>[] { [1], [2], [] })
                    && !rooms.CanVisitAllRooms(new IList<int>[] { [0], [1] });
            case 547:
                return new Provinces.Solution().FindCircleNum([[1, 1, 0], [1, 1, 0], [0, 0, 1]]) == 2;
            case 1466:
                return new ReorderRoutes.Solution().MinReorder(6, [[0, 1], [1, 3], [2, 3], [4, 0], [4, 5]]) == 3;
            case 399:
                var ratios = new EvaluateDivision.Solution().CalcEquation(
                    new IList<string>[] { ["a", "b"], ["b", "c"] }, [2, 3],
                    new IList<string>[] { ["a", "c"], ["b", "a"], ["a", "a"], ["x", "x"] });
                // A reciprocal overflows binary64 here. The entire path still has ratio one.
                var cancelled = new EvaluateDivision.Solution().CalcEquation(
                    new IList<string>[] { ["b", "a"], ["b", "c"] }, [double.Epsilon, double.Epsilon],
                    new IList<string>[] { ["a", "c"] });
                return Same(ratios, 6.0, 0.5, 1.0, -1.0) && Same(cancelled, 1.0);
            case 1926:
                var exit = new NearestExit.Solution();
                return exit.NearestExit([['+', '+', '.'], ['.', '.', '.'], ['+', '+', '+']], [1, 0]) == 2
                    && exit.NearestExit([['.']], [0, 0]) == -1;
            case 994:
                var oranges = new RottingOranges.Solution();
                return oranges.OrangesRotting([[2, 1, 1], [1, 1, 0], [0, 1, 1]]) == 4
                    && oranges.OrangesRotting([[2, 0, 1]]) == -1 && oranges.OrangesRotting([[0, 2]]) == 0;
            case 215:
                return new KthLargest.Solution().FindKthLargest([3, 2, 3, 1, 2, 4, 5, 5, 6], 4) == 4;
            case 2336:
                var set = new SmallestInfiniteSet.SmallestInfiniteSet();
                if (set.PopSmallest() != 1 || set.PopSmallest() != 2) return false;
                set.AddBack(1);
                set.AddBack(1);
                return set.PopSmallest() == 1 && set.PopSmallest() == 3;
            case 2542:
                var score = new MaxScore.Solution();
                return score.MaxScore([1, 3, 3, 2], [2, 1, 3, 4], 3) == 12
                    && score.MaxScore([100000], [100000], 1) == 10000000000L;
            case 2462:
                var hire = new TotalCost.Solution();
                return hire.TotalCost([17, 12, 10, 2, 7, 2, 11, 20, 8], 3, 4) == 11
                    && hire.TotalCost([2, 1, 9, 2], 2, 1) == 3;
            case 374:
                return new GuessNumber.Solution { Pick = int.MaxValue }.GuessNumber(int.MaxValue) == int.MaxValue;
            case 2300:
                var spells = new SuccessfulPairs.Solution();
                int[] shared = [2, 1];
                return Same(spells.SuccessfulPairs(shared, shared, 2), 2, 1)
                    && Same(shared, 2, 1)
                    && Same(spells.SuccessfulPairs([5, 1, 3], [5, 4, 3, 2, 1], 7), 4, 0, 3)
                    && Same(spells.SuccessfulPairs([100000], [100000], 10000000000L), 1);
            case 162:
                var peak = new FindPeak.Solution();
                return peak.FindPeakElement([1, 2, 3, 1]) == 2 && peak.FindPeakElement([3, 2, 1]) == 0;
            case 875:
                return new EatingSpeed.Solution().MinEatingSpeed([3, 6, 7, 11], 8) == 4;
            case 17:
                var phone = new LetterCombinations.Solution();
                return Same(phone.LetterCombinations("23"), "ad", "ae", "af", "bd", "be", "bf", "cd", "ce", "cf")
                    && phone.LetterCombinations("79").Count == 16;
            case 216:
                var sums = new CombinationSum.Solution().CombinationSum3(3, 9);
                return sums.Count == 3 && Same(sums[0], 1, 2, 6)
                    && Same(sums[1], 1, 3, 5) && Same(sums[2], 2, 3, 4);
            case 1137:
                var trib = new Tribonacci.Solution();
                return trib.Tribonacci(0) == 0 && trib.Tribonacci(37) == 2082876103;
            case 746:
                return new ClimbingCost.Solution().MinCostClimbingStairs([10, 15, 20]) == 15;
            case 198:
                return new HouseRobber.Solution().Rob([2, 7, 9, 3, 1]) == 12;
            case 790:
                var tile = new Tilings.Solution();
                return tile.NumTilings(3) == 5 && tile.NumTilings(30) == 312342182;
            case 62:
                var grid = new UniquePaths.Solution();
                return grid.UniquePaths(3, 7) == 28 && grid.UniquePaths(1, 1) == 1;
            case 1143:
                return new LongestSubsequence.Solution().LongestCommonSubsequence("abcde", "ace") == 3;
            case 714:
                return new StockFee.Solution().MaxProfit([1, 3, 2, 8, 4, 9], 2) == 8;
            case 72:
                var edit = new EditDistance.Solution();
                return edit.MinDistance("horse", "ros") == 3 && edit.MinDistance("", "abc") == 3;
            case 338:
                return Same(new CountingBits.Solution().CountBits(5), 0, 1, 1, 2, 1, 2);
            case 136:
                return new SingleNumber.Solution().SingleNumber([4, 1, -2, 1, 4]) == -2;
            case 1318:
                return new MinimumFlips.Solution().MinFlips(2, 6, 5) == 3;
            case 208:
                var trie = new Trie.Trie();
                trie.Insert("apple");
                if (trie.Search("app") || !trie.StartsWith("app")) return false;
                trie.Insert("app");
                return trie.Search("app") && trie.Search("apple") && !trie.StartsWith("apt");
            case 1268:
                var matches = new SearchSuggestions.Solution().SuggestedProducts(
                    ["mousepad", "mobile", "mouse", "monitor", "moneypot"], "mouz");
                return matches.Count == 4 && Same(matches[0], "mobile", "moneypot", "monitor")
                    && Same(matches[1], "mobile", "moneypot", "monitor")
                    && Same(matches[2], "mouse", "mousepad") && matches[3].Count == 0;
            case 435:
                return new EraseOverlap.Solution().EraseOverlapIntervals([[1, 3], [2, 3], [1, 2], [3, 4]]) == 1;
            case 452:
                var arrows = new MinimumArrows.Solution();
                return arrows.FindMinArrowShots([[10, 16], [2, 8], [1, 6], [7, 12]]) == 2
                    && arrows.FindMinArrowShots([[int.MinValue, 0], [0,int.MaxValue]]) == 1;
            case 739:
                return Same(new DailyTemperatures.Solution().DailyTemperatures([73, 74, 75, 71, 69, 72, 76, 73]),
                    1, 1, 4, 2, 1, 1, 0, 0);
            case 901:
                var prices = new StockSpan.StockSpanner();
                return prices.Next(100) == 1 && prices.Next(80) == 1 && prices.Next(60) == 1
                    && prices.Next(70) == 2 && prices.Next(60) == 1 && prices.Next(75) == 4
                    && prices.Next(85) == 6 && prices.Next(85) == 7;
            default:
                return false;
        }
    }
}
