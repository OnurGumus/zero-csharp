using Zero.Reflection;

// docs:order
sealed record Order(int Total, string Tier);
// docs:end

#if CHECK_UEFI && (!UEFI || WINDOWS)
#error A UEFI build must define UEFI and leave WINDOWS undefined.
#endif

interface IValue { int Value { get; } }
sealed class Explicit : IValue { int IValue.Value => 9; }
class Base : IValue
{
    public virtual int Value => 1;
    public string Name => "base";
    public int Hidden => 42;
    public int SetterOnly => 7;
}
sealed class Derived : Base
{
    public override int Value => 42;
    public bool Active => true;
    public int this[int i] => i;
    public static int Static => 2;
    public new int Hidden { private get; set; }
    public new int SetterOnly { set { } }
    private int Secret => 3;
#if SPAN
    public System.Span<int> Buffer => default;
#endif
}
sealed class Box<T>(T value) { public T Value => value; }
sealed class Optional<T>(T initial)
{
    public T Value { get; set; } = initial;
    public int? Echo(int? value) => value;
}

class Program
{
#if OPEN
    static Property[] Open<T>() where T : class => Reflect.GetProperties<T>();
#endif
    static int Main()
    {
        // docs:read-total
        var order = new Order(42, "gold");
        int total = 0;
        foreach (var property in Reflect.GetProperties<Order>())
            if (property.Name == "Total" && property.PropertyType == typeof(int))
                total = (int)property.GetValue(order);
        // docs:end
        if (total != 42) return 13;

        var d = new Derived();
        var info = Reflect.GetTypeInfo<Derived>();
        if (info.Type != typeof(Derived) || info.BaseType != typeof(Base) ||
            info.Interfaces.Length != 1 || info.Interfaces[0] != typeof(IValue)) return 7;
        var properties = Reflect.GetProperties<Derived>();
        if (properties.Length != 3 || properties[0].Name != "Value" ||
            (int)properties[0].GetValue(d) != 42 || properties[1].Name != "Active" ||
            !(bool)properties[1].GetValue(d) || properties[2].Name != "Name" ||
            (string)properties[2].GetValue(d) != "base") return 1;
        if ((int)Reflect.GetProperties<IValue>()[0].GetValue(d) != 42) return 2;
        if ((int)Reflect.GetProperties<Base>()[0].GetValue(d) != 42) return 3;
        var box = new Box<int>(17);
        if ((int)Reflect.GetProperties<Box<int>>()[0].GetValue(box) != 17) return 4;
        properties[0] = null;
        if (Reflect.GetProperties<Derived>()[0] == null) return 5;
        if (Reflect.GetProperties<Explicit>().Length != 0 ||
            (int)Reflect.GetProperties<IValue>()[0].GetValue(new Explicit()) != 9) return 6;
        var root = Reflect.GetConstructors<object>();
        if (root.Length != 1 || root[0].ParameterCount != 0 ||
            root[0].Invoke().GetType() != typeof(object)) return 8;

        // Both a generic parameter closed over int? and a literal int?
        // signature must pass only null or a boxed int through the API.
        var ctor = Reflect.GetConstructors<Optional<int?>>()[0];
        var item = (Optional<int?>)ctor.Invoke(42);
        var value = Reflect.GetProperties<Optional<int?>>()[0];
        if (value.PropertyType != typeof(int?) || (int)value.GetValue(item) != 42) return 9;
        value.SetValue(item, null);
        if (item.Value.HasValue || value.GetValue(item) != null) return 10;
        value.SetValue(item, 0);
        if (!item.Value.HasValue || (int)value.GetValue(item) != 0) return 11;
        var echo = Reflect.GetMethods<Optional<int?>>()[0];
        if (echo.GetParameterType(0) != typeof(int?) || echo.ReturnType != typeof(int?) ||
            echo.Invoke(item, new object[] { null }) != null ||
            (int)echo.Invoke(item, 17) != 17) return 12;
        Out.Line("reflection passed");
        return 0;
    }
}
