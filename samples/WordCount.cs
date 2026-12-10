// Example: count the lines, words and characters of standard input, as wc
// does. The same program is a native one and a WebAssembly (WASI) module:
//   ./build.sh WordCount && ./run.sh WordCount < some.txt
//   ./build.sh --wasm WordCount && ./run.sh --wasm WordCount < some.txt
// Written as for .NET: each line Console.ReadLine returns is a new string
// that is never freed. Fine for a file of a few MB; for more, read into a
// buffer with In.ReadLine (docs: Read input from the user).

using System;

namespace WordCountSample;

public static class Program
{
    // docs:count
    public static int Main(string[] args)
    {
        int lines = 0, words = 0, chars = 0;
        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            lines++;
            chars += line.Length + 1;   // and its newline
            bool inWord = false;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c))
                    inWord = false;
                else if (!inWord)
                {
                    inWord = true;
                    words++;
                }
            }
        }
        Console.WriteLine($"{lines} lines, {words} words, {chars} chars");
        return lines == 0 ? 1 : 0;
    }
    // docs:end
}
