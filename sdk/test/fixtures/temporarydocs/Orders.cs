using System;
using System.Collections.Generic;

// docs:count
static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}
// docs:end

int total = 0;
for (int i = 0; i < 1000; i++)
    total += CountDishes();

Console.WriteLine(total);
