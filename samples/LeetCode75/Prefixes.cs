using System;
using System.Collections.Generic;
using System.Linq;

// 208. Implement trie prefix tree
namespace LeetCode75Sample.Trie
{
    /// <summary>Stores lowercase words by sharing a path for each common prefix.</summary>
    /// <remarks>A path records a prefix. Only its final node can tell us whether
    /// that prefix was also inserted as a complete word.</remarks>
    public class Trie
    {
        private sealed class Node
        {
            public readonly Node?[] Children = new Node?[26];
            public bool IsWord;
        }

        private readonly Node root = new();

        /// <summary>Creates missing edges and marks the end of the word.</summary>
        /// <remarks>Reusing existing nodes keeps longer words intact when a
        /// shorter prefix is inserted later. Repeated insertion has no extra effect.</remarks>
        public void Insert(string word)
        {
            var node = root;
            foreach (char c in word)
                node = node.Children[c - 'a'] ??= new Node();
            node.IsWord = true;
        }

        /// <summary>Checks whether this exact word has been inserted.</summary>
        public bool Search(string word) => Find(word)?.IsWord == true;

        /// <summary>Checks whether any inserted word starts with this nonempty prefix.</summary>
        public bool StartsWith(string prefix) => Find(prefix) != null;

        /// <summary>Follows one edge per letter, stopping at the first missing edge.</summary>
        private Node? Find(string text)
        {
            var node = root;
            foreach (char c in text)
            {
                node = node.Children[c - 'a'];
                if (node == null)
                    return null;
            }
            return node;
        }
    }
}

// 1268. Search suggestions system
namespace LeetCode75Sample.SearchSuggestions
{
    /// <summary>Keep a sorted range of products that still match the typed prefix.</summary>
    public class Solution
    {
        /// <summary>Use an exclusive end even when the matching interval is empty.</summary>
        internal static int Limit(int left, int right) =>
            Math.Min(left + 3, right);

        /// <summary>In a shared prefix range, only the new character can rule out a product.</summary>
        internal static bool Matches(string product, string word, int i) =>
            i < product.Length && product[i] == word[i];

        static int SkipLeft(string[] sorted, string word, int i, int left, int right)
        {
            int start = left;
            while (start < right && !Matches(sorted[start], word, i)) start++;
            return start;
        }

        static int TrimRight(string[] sorted, string word, int i, int left, int right)
        {
            int end = right;
            while (left < end && !Matches(sorted[end - 1], word, i)) end--;
            return end;
        }

        /// <summary>Each discarded product stays outside every later range. Emit at most three in ordinal order.</summary>
        public IList<IList<string>> SuggestedProducts(string[] products, string searchWord)
        {
            var sorted = products.Order(StringComparer.Ordinal).ToArray();
            var result = new List<IList<string>>();
            int left = 0, right = sorted.Length;
            for (int i = 0; i < searchWord.Length; i++)
            {
                left = SkipLeft(sorted, searchWord, i, left, right);
                right = TrimRight(sorted, searchWord, i, left, right);
                result.Add(sorted[left..Limit(left, right)]);
            }
            return result;
        }
    }
}
