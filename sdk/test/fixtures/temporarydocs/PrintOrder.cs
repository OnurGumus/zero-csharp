using System;

static void PrintOrder(string input)
{
    using var scope = Temporary.Open();
    string[] fields = input.Trim(' ', '\t').Split(',');
    Console.WriteLine($"{fields[0].ToUpper()}: {fields[1].Trim()}");
}

PrintOrder("  apple, 3 ");
PrintOrder("\tpear, 12 ");
