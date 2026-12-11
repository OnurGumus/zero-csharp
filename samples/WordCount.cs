// Example: count the lines, words and characters of standard input, as wc
// does. The same program is a native one and a WebAssembly (WASI) module:
//   ./build.sh WordCount && ./run.sh WordCount < some.txt
//   ./build.sh --wasm WordCount && ./run.sh --wasm WordCount < some.txt
// Read a character at a time with Console.Read, as for .NET: nothing is
// allocated, so any size of input fits. As wc counts: a line is a '\n' (a
// last line without one isn't counted), and every character read counts,
// '\r' and '\n' included.

using System;

namespace WordCountSample;

public static class Program
{
    // docs:count
    public static int Main(string[] args)
    {
        int lines = 0, words = 0, chars = 0;
        bool inWord = false;
        int c;
        while ((c = Console.Read()) >= 0)
        {
            chars++;
            if (c == '\n')
                lines++;
            if (char.IsWhiteSpace((char)c))
                inWord = false;
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }
        Console.WriteLine($"{lines} lines, {words} words, {chars} chars");
        return chars == 0 ? 1 : 0;
    }
    // docs:end
}
