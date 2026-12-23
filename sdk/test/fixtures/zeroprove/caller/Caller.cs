using System.Diagnostics.Contracts;

public static class Caller
{
    public static int Measure(int value)
    {
        Contract.Ensures(Contract.Result<int>() == value);
        return Temperature.Read(value);
    }
}
