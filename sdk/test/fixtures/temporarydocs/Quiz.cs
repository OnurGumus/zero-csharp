// Tutorial step 4. For step 5 change Questions to 2 and Players to 2.
using System;

namespace QuizSample;

public static class Program
{
    const int Questions = 6;
    static readonly int Players = 1;

    static uint s_seed = 2026;

    // The same questions every run, so a file of answers fits them.
    static int Next(int limit)
    {
        s_seed = s_seed * 1103515245 + 12345;
        return (int)((s_seed >> 16) % (uint)limit);
    }

    // docs:keep
    struct Mistake
    {
        public int A, B;
        public long Answer;
    }

    static readonly Mistake[] mistakes = new Mistake[Questions];
    // docs:end

    // docs:start
    static int Play()
    {
        s_seed = 2026;
        int wrong = 0;
        // Each answer is read into this; nothing is allocated per question.
        Span<char> buffer = stackalloc char[32];
        int right = 0, asked = 0;
        // docs:end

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
                    mistakes[wrong] = new Mistake
                    {
                        A = a, B = b, Answer = value
                    };
                    wrong++;
                }
                // docs:end
                break;
            }
        }

    Done:
        // docs:report
        Console.WriteLine($"{right} of {asked} right");
        if (wrong > 0)
            Console.WriteLine("Mistakes:");
        for (int i = 0; i < wrong; i++)
        {
            Mistake m = mistakes[i];
            Console.Write($"  {m.A} + {m.B} = {m.A + m.B}");
            Console.WriteLine($", not {m.Answer}");
        }
        return right;
        // docs:end
    }

    // docs:score
    static int PerfectScores(int first, int second)
    {
        using var scope = Temporary.Open();
        var counts = new int[Questions + 1];
        counts[first] = counts[first] + 1;
        counts[second] = counts[second] + 1;
        return counts[Questions];
    }
    // docs:end

    // docs:play
    public static void Main()
    {
        int first = Play();
        if (Players == 2)
        {
            int second = Play();
            int perfect = PerfectScores(first, second);
            Console.WriteLine($"Perfect scores: {perfect}");
        }
    }
    // docs:end
}
