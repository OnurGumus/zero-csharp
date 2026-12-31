using System;
using System.Diagnostics.Contracts;
using System.Linq;

// 208. Implement trie prefix tree
namespace LeetCode75Sample.Trie
{
    static class Proof
    {
        /// <summary>Compares the trie with a set of words over every finite sequence of calls.</summary>
        /// <remarks>The last argument limits each word or prefix to 2,000 letters.
        /// The number of operations is unrestricted. Only the prover runs this marker.</remarks>
        [Prove, NoThrow, NoOverflow]
        static void PrefixTree() => Prove.PrefixSet<Trie>(
            nameof(Trie.Insert), nameof(Trie.Search), nameof(Trie.StartsWith), 'a', 'z', 2000);
    }
}

// 1268. Search suggestions system
namespace LeetCode75Sample.SearchSuggestions
{
    static class Proof
    {
        /// <summary>Compare an arbitrary row with an independent ordinal prefix query.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool PrefixResults(string[] products, string word, int depth)
        {
            Prove.Assume(1 <= products.Length && products.Length <= 1000 && !Enumerable.Contains(products, null!));
            Prove.Assume(1 <= word.Length && word.Length <= 1000 && 1 <= depth && depth <= word.Length);
            var prefix = word.Substring(0, depth);
            var expected = products.Order(StringComparer.Ordinal)
                .Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Take(3).ToArray();
            var rows = new Solution().SuggestedProducts(products, word);
            return rows.Count == word.Length && rows[depth - 1].SequenceEqual(expected);
        }

        /// <summary>When the earlier prefix agrees, testing one more character decides the entire extended prefix.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ExtendPrefix(string product, string word, int next)
        {
            Prove.Assume(0 <= next && next < word.Length && next <= product.Length);
            Prove.Assume(Contract.ForAll(0, next, i => product[i] == word[i]));
            return Solution.Matches(product, word, next) == (next < product.Length &&
                Contract.ForAll(0, next + 1, i => product[i] == word[i]));
        }

        /// <summary>Trimming a mismatching endpoint preserves every match and decreases the remaining width.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool TrimRange(int left, int right, int index, bool trimLeft, bool matches)
        {
            Prove.Assume(0 <= left && left < right && right <= 1000);
            Prove.Assume(left <= index && index < right);
            Prove.Assume(!matches || index != (trimLeft ? left : right - 1));
            int start = left + (trimLeft ? 1 : 0);
            int end = right - (trimLeft ? 0 : 1);
            return end - start == right - left - 1 &&
                (!matches || (start <= index && index < end));
        }

        /// <summary>An ordinal interval with matching endpoints contains only matches. Emit precisely ranks zero through two.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool FirstThree(int left, int right, int index, int lower, int middle, int upper, int target)
        {
            Prove.Assume(0 <= left && left <= right && right <= 1000 && 0 <= index && index < 1000);
            Prove.Assume(lower <= middle && middle <= upper);
            int end = Solution.Limit(left, right);
            return (lower != target || upper != target || middle == target) &&
                left <= end && end <= right &&
                ((left <= index && index < end) == (left <= index && index < right && index - left < 3));
        }
    }
}
