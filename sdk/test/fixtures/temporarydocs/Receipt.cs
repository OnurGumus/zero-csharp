using System;

static class Program
{
    static readonly string Dish = "Soup";

    static void Main()
    {
        string receipt = Temporary.Run(static () =>
        {
            string line = "Dish: " + Dish;
            return line + " x 2";
        });

        Console.WriteLine(receipt);
    }
}
