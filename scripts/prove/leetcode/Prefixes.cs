using System;
using System.Diagnostics.Contracts;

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
        /// <summary>When the earlier prefix agrees, testing one more character decides the entire extended prefix.</summary>
        [Prove, NoThrow, NoOverflow]
        static bool ExtendPrefix(string product, string word, int next)
        {
            Prove.Assume(0 <= next && next < word.Length && next <= product.Length);
            Prove.Assume(Contract.ForAll(0, next, i => product[i] == word[i]));
            return Solution.Matches(product, word, next) == (next < product.Length &&
                Contract.ForAll(0, next + 1, i => product[i] == word[i]));
        }
    }
}
