// Example: reading input with In (lib/In.cs). Asks arithmetic questions in a
// loop and reads the answers; asks again when an answer isn't a number.
// This version keeps one line per wrong answer for the final report.
// Build: ./build.sh Quiz
// Run:   ./run.sh Quiz                (type the answers; Ctrl-D ends early)
//        ./run.sh Quiz < answers.txt

using System;
using System.Collections.Generic;

namespace QuizSample;

public static class Program
{
    const int Questions = 6;

    static uint s_seed = 2026;

    // The same questions every run, so a file of answers fits them.
    static int Next(int limit)
    {
        s_seed = s_seed * 1103515245 + 12345;
        return (int)((s_seed >> 16) % (uint)limit);
    }

    public static int Main()
    {
        // docs:keep
        // At most one mistake per question, kept for the final report.
        var mistakes = new List<string>(Questions);
        // docs:end

        // Reuse this buffer for every answer.
        Span<char> buffer = stackalloc char[32];
        int right = 0, asked = 0;

        Console.WriteLine($"{Questions} questions. An empty answer skips one.");
        for (int i = 1; i <= Questions; i++)
        {
            int a = Next(50), b = Next(50);
            asked++;
            while (true)
            {
                // The prompt is formatted straight into the output buffer;
                // In.ReadLine writes it out, so it shows before the program waits.
                Console.Write($"Q{i}: {a} + {b} = ");
                int length = In.ReadLine(buffer);
                if (length < 0)
                {
                    Console.WriteLine();
                    Console.WriteLine("(end of input)");
                    asked--;
                    goto Done;
                }
                if (length > buffer.Length)
                {
                    Console.WriteLine($"that's {length} characters; answers are at most {buffer.Length}");
                    continue;
                }

                ReadOnlySpan<char> answer = buffer.Slice(0, length).Trim();
                if (answer.Length == 0)
                {
                    Console.WriteLine("skipped");
                    break;
                }
                if (!long.TryParse(answer, out long value))
                {
                    Console.WriteLine($"\"{answer}\" isn't a number");
                    continue;
                }

                if (value == a + b)
                {
                    right++;
                    Console.WriteLine("right");
                }
                // docs:record
                else
                {
                    Console.WriteLine($"no, it's {a + b}");
                    mistakes.Add($"  {a} + {b} = {a + b}, not {value}");
                }
                // docs:end
                break;
            }
        }

    Done:
        // docs:report
        Console.WriteLine($"{right} of {asked} right");
        if (mistakes.Count > 0)
        {
            Console.WriteLine("Mistakes:");
            foreach (string mistake in mistakes)
                Console.WriteLine(mistake);
        }
        // docs:end
        return 0;
    }
}
