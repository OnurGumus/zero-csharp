[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("csruntime")]

namespace Model;

public class Invoice(int cents)
{
    public int Cents { get; set; } = cents;
    public virtual int Quote(int count) => count * Cents;
}

public class Parent
{
    public virtual Parent Self => this;
    public virtual int Compare(Parent other) => 1;
    internal int Answer => 42;
    public int Read() => Answer;
}
