using System.Diagnostics.Contracts;

public static class Temperature
{
    public static int Read(int value)
    {
        Contract.Requires(value >= 0);
        Contract.Ensures(Contract.Result<int>() == value);
        return value;
    }
}
