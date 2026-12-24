#nullable enable
using System;
using Zero.Reflection;

sealed record Order(int Total, string Tier);

static class Program
{
    // docs:column
    static void PrintColumn(Order order, string column)
    {
        using var scope = Temporary.Open();
        foreach (var property in Reflect.GetProperties<Order>())
        {
            if (property.Name != column) continue;
            Console.Write(column + " = ");
            Console.WriteLine(property.GetValue(order));
        }
    }
    // docs:end

    // docs:total
    static int ReadTotal(Order order)
    {
        using var scope = Temporary.Open();
        int total = 0;
        foreach (var property in Reflect.GetProperties<Order>())
            if (property.Name == "Total" && property.GetValue(order) is int n)
                total = n;
        return total;
    }
    // docs:end

    // docs:make
    static int MakeOrder(int total, string tier)
    {
        using var scope = Temporary.Open();
        var constructor = Reflect.GetConstructors<Order>()[0];
        var made = (Order)constructor.Invoke(total, tier);
        return made.Total;
    }
    // docs:end

    // docs:all
    static void PrintAll(object item)
    {
        using var scope = Temporary.Open();
        foreach (var property in Reflect.GetProperties(item.GetType()))
        {
            Console.Write(property.Name + " = ");
            Console.WriteLine(property.GetValue(item));
        }
    }
    // docs:end

#if REJECT || FULL_ONLY
    static object? saved;

    sealed class LeakingGetter
    {
        public int Total { get { saved = this; return 1; } }
    }

#endif
#if REJECT
    sealed class LeakingConstructor
    {
        public LeakingConstructor(string text) { saved = text; }
    }

    static void BadGetter()
    {
        using var scope = Temporary.Open();
        var p = Reflect.GetProperties<LeakingGetter>()[0];
        p.GetValue(new LeakingGetter());
    }

    static void BadConstructor(string input)
    {
        using var scope = Temporary.Open();
        var ctor = Reflect.GetConstructors<LeakingConstructor>()[0];
        ctor.Invoke(input + "!");
    }

    static void BadOutside(Property p, Order order)
    {
        using var scope = Temporary.Open();
        p.GetValue(order);
    }

    static void BadInvoke(Constructor ctor, string input)
    {
        using var scope = Temporary.Open();
        ctor.Invoke(input + "!");
    }

    static void BadArray(Property other, Order order)
    {
        using var scope = Temporary.Open();
        var fields = Reflect.GetProperties<Order>();
        object[] alias = fields;
        alias[0] = other;
        fields[0].GetValue(order);
    }

    static void BadSetter(Order order)
    {
        using var scope = Temporary.Open();
        Reflect.GetProperties<Order>()[0].SetValue(order, 15);
    }

    static void BadBox(Order order)
    {
        using var scope = Temporary.Open();
        saved = Reflect.GetProperties<Order>()[0].GetValue(order);
    }

    static void BadDescriptor()
    {
        using var scope = Temporary.Open();
        saved = Reflect.GetProperties<Order>()[0];
    }

    static void BadInstance()
    {
        using var scope = Temporary.Open();
        saved = Reflect.GetConstructors<Order>()[0].Invoke(1, "silver");
    }

    static void BadLate(Order order)
    {
        object? value;
        using (var scope = Temporary.Open())
            value = Reflect.GetProperties<Order>()[0].GetValue(order);
        Console.WriteLine(value);
    }
#endif

    static int Main()
    {
        var order = new Order(42, "gold");
        PrintColumn(order, "Tier");
        PrintColumn(order, "Color");
        PrintAll(order);
        if (ReadTotal(order) != 42 || MakeOrder(7, "silver") != 7) return 1;
#if CHECK_HEAP
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
        {
            if (ReadTotal(order) != 42 || MakeOrder(i, "silver") != i) return 2;
            PrintColumn(order, "Total");
            PrintAll(order);
        }
        if (GC.GetTotalAllocatedBytes() != before) return 3;
#endif
        Console.WriteLine("reflection passed");
        return 0;
    }
}
