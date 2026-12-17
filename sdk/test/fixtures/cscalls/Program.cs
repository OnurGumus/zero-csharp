using System;
using Zero.Reflection;

interface ICounter
{
    int Value { get; set; }
    int Add(int delta);
}

class Counter<T>(T start)
{
    public T Current { get; set; } = start;
    public virtual T Swap(T next)
    {
        T before = Current;
        Current = next;
        return before;
    }
}

sealed class Meter(int start) : Counter<int>(start), ICounter
{
    public override int Swap(int next) => base.Swap(next + 1);
    int ICounter.Value { get => Current; set => Current = value; }
    int ICounter.Add(int delta) => Current += delta;
    public int Plus(int x) => Current + x;
    public int Plus(string s) => Current + s.Length;
    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    public static int NativeOnly(int value) => value;
    public static int Scale(int x, int y) => x * y;
    public void Reset() => Current = 0;
    public int Locked { get; private set; }
    public int Initial { get; init; }
    public void Open<T>(T item) { }
    private void Secret() { }
}

static class Program
{
    static int Main()
    {
        var constructors = Reflect.GetConstructors<Counter<int>>();
        if (constructors.Length != 1 || constructors[0].GetParameterType(0) != typeof(int)) return 1;
        var box = (Counter<int>)constructors[0].Invoke(9);
        if (box.Current != 9) return 2;
        var meter = (Meter)Reflect.GetConstructors<Meter>()[0].Invoke(2);
        var property = Reflect.GetProperties<ICounter>()[0];
        if (!property.CanWrite || property.PropertyType != typeof(int)) return 3;
        property.SetValue(meter, 7);
        var add = Reflect.GetMethods<ICounter>()[0];
        if ((int)add.Invoke(meter, 3) != 10) return 4;
        var swap = Reflect.GetMethods<Counter<int>>()[0];
        if ((int)swap.Invoke(meter, 4) != 10 || meter.Current != 5) return 5;
        var fields = Reflect.GetProperties<Meter>();
        if (fields.Length != 3 || fields[0].CanWrite || fields[1].CanWrite ||
            !fields[2].CanWrite) return 6;
        fields[2].SetValue(box, 8);
        if ((int)fields[2].GetValue(box) != 8) return 11;
        fields[2].SetValue(meter, 11);
        var methods = Reflect.GetMethods<Meter>();
        if (methods.Length != 5) return 7;
        int checks = 0;
        foreach (var m in methods)
        {
            if (m.Name == "Scale" && m.IsStatic && m.ParameterCount == 2 &&
                (int)m.Invoke(null, 6, 7) == 42) checks |= 1;
            if (m.Name == "Plus" && m.GetParameterType(0) == typeof(int) &&
                (int)m.Invoke(meter, 2) == 13) checks |= 2;
            if (m.Name == "Plus" && m.GetParameterType(0) == typeof(string) &&
                (int)m.Invoke(meter, "abcd") == 15) checks |= 4;
        }
        if (checks != 7) return 8;
        foreach (var m in methods)
            if (m.Name == "Reset" && m.ReturnType == typeof(void) &&
                m.Invoke(meter) == null && meter.Current == 0) checks |= 8;
        if (checks != 15) return 9;
        property.SetValue(meter, null);
        if (meter.Current != 0) return 10;
        Out.Line("reflection passed");
        return 0;
    }
}
