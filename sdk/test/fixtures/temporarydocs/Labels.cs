using System;

static int LabelLength(string fruit, string quantity)
{
    using var scope = Temporary.Open();
    string label = fruit + ", " + quantity;
    return label.Length;
}

static void CheckLabel(string fruit, string quantity)
{
    int width = LabelLength(fruit, quantity);
    if (width > 10)
        Console.WriteLine($"{fruit} needs {width} columns");
}

CheckLabel("apple", "3");
CheckLabel("pineapple", "12");
