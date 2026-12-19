// Regression for #480. Shared code calls a generic static abstract method,
// which calls back through a struct visitor. Keep both paths in Main.
// Build: ./build.sh SvmRepro
using System.Runtime.CompilerServices;

namespace SvmReproSample;

public interface IVisitor
{
    void Member<T, W>(T value) where W : IWitness<T>;
}

public interface IWitness<T>
{
    static abstract void Accept<V>(ref V visitor, T value)
        where V : struct, IVisitor;
}

public struct StringWitness : IWitness<string>
{
    public static void Accept<V>(ref V visitor, string value)
        where V : struct, IVisitor => Out.Line("size ", value.Length);
}

public struct Printer : IVisitor
{
    public void Member<T, W>(T value) where W : IWitness<T>
        => W.Accept(ref this, value);
}

public class Person { public string Name = "Ann"; }

public struct PersonWitness : IWitness<Person>
{
    public static void Accept<V>(ref V visitor, Person value)
        where V : struct, IVisitor
        => visitor.Member<string, StringWitness>(value.Name);
}

public static class Program
{
    static bool s_never;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run<T, W>(T value) where W : IWitness<T>
    {
        var p = new Printer();
        W.Accept(ref p, value);
    }

    public static int Main()
    {
        s_never = false;
        var p = new Printer();
        p.Member<string, StringWitness>(s_never ? "" : "abc");
        Run<Person, PersonWitness>(s_never ? null! : new Person());
        return 0;
    }
}
