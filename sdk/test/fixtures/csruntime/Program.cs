using System;
using Model;
using Zero.Reflection;
using ZeroScript;

#if !UNRESOLVED
[assembly: ReflectAttribute(typeof(Invoice))]
#endif

sealed class Discount : Invoice
{
    public Discount() : base(20) { }
    public override int Quote(int count) => count * 10;
}

sealed class Packet<T>(T item)
{
    public T Item => item;
}

sealed class Child : Parent
{
    public override Parent Self => this;
    public override int Compare(Parent other) => 2;
}

class Overloads<T>
{
    public virtual int Pick(int n) => 1;
    public virtual int Pick(T n) => 2;
}

sealed class Override<T> : Overloads<T>
{
    public override int Pick(T n) => 4;
}

sealed class Holder<T> where T : allows ref struct
{
    public Holder(T input) { }
    public T Echo(T value) => value;
    public int Consume(T value) => 1;
    public T Produce() => default;
}

sealed class VarArgs
{
    public VarArgs(__arglist) { }
    public static int Run(__arglist) => 1;
}

class Program
{
    static Type Target() => typeof(Invoice);

    static int Main()
    {
#if !UNRESOLVED
        // The assembly name used by build-il must match InternalsVisibleTo.
        var child = new Child();
        if (child.Answer != 42) return 19;
        var overloads = Reflect.GetMethods<Override<int>>();
        var receiver = new Override<int>();
        int seen = 0;
        foreach (var method in overloads) seen |= (int)method.Invoke(receiver, 0);
        if (overloads.Length != 2 || seen != (1 | 4)) return 20;
        if (Reflect.GetMethods<Holder<Span<int>>>().Length != 0 ||
            Reflect.GetConstructors<Holder<Span<int>>>().Length != 0) return 21;
        if (Reflect.GetMethods<VarArgs>().Length != 0 ||
            Reflect.GetConstructors<VarArgs>().Length != 0) return 22;
        var properties = Reflect.GetProperties<Child>();
        if (properties.Length != 1 || properties[0].GetValue(child) != child) return 15;
        var methods = Reflect.GetMethods<Child>();
        if (methods.Length != 2) return 16;
        var parent = new Parent();
        foreach (var method in methods)
        {
            if (method.Name == "Read" && (method.DeclaringType != typeof(Parent) ||
                (int)method.Invoke(parent) != 42)) return 17;
            if (method.Name == "Compare" && (method.DeclaringType != typeof(Child) ||
                (int)method.Invoke(child, parent) != 2)) return 18;
        }
        var info = Reflect.GetTypeInfo(typeof(Program));
        if (info.Name != "Program" || info.BaseType != typeof(object)) return 8;
#endif
        Type type = Target();

        var invoice = (Invoice)Reflect.GetConstructors(type)[0].Invoke(14);
        var cents = Reflect.GetProperties(invoice.GetType())[0];
        var quote = Reflect.GetMethods(type)[0];
        if ((int)quote.Invoke(new Discount(), 4) != 40) return 1;
#if FULL
        object message = new Packet<string>("ok");
        if ((string)Reflect.GetProperties(message.GetType())[0].GetValue(message) != "ok") return 14;
        object special = new Discount();
        if (Reflect.GetTypeInfo(special.GetType()).BaseType != typeof(Invoice)) return 9;
        if ((int)Reflect.GetMethods(special.GetType())[0].Invoke(special, 5) != 50) return 2;
#endif
        if (cents.Name != "Cents" || cents.PropertyType != typeof(int) ||
            quote.Name != "Quote" || quote.IsStatic || quote.ParameterCount != 1 ||
            quote.GetParameterType(0) != typeof(int) || quote.ReturnType != typeof(int)) return 10;
#if ERRORS
        if (Catch.Run(() => quote.Invoke(invoice)) is not ArgumentException) return 11;
        if (Catch.Run(() => quote.Invoke(null, 2)) is not ArgumentNullException) return 12;
        object other = new Discount();
        if (Catch.Run(() => Reflect.GetTypeInfo(other.GetType())) is not NotSupportedException) return 13;
#endif
        var fields = new ScriptInput<Invoice>("invoice");
        var host = new ScriptHost();
        if (!fields.TryAddInt(cents.Name, 1, x => (int)cents.GetValue(x))) return 3;
        if (!host.Bind("api", invoice).TryAdd(quote.Name, 2, 4,
                (x, count) => (int)quote.Invoke(x, count))) return 4;
        var vm = new ScriptEngine(fields, host);
        if (vm.Compile("return invoice.Cents + api.Quote(2);") != ScriptStatus.Ready) return 5;
        if (vm.StartWith(invoice, permissions: 1) != ScriptStatus.PermissionDenied) return 6;
        if (vm.StartWith(invoice, permissions: 3) != ScriptStatus.Running ||
            vm.Run() != ScriptStatus.Completed || vm.Value != 42) return 7;
        Out.Line("reflection passed");
        return 0;
    }
}
