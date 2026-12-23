using System.Diagnostics.Contracts;

public static class Temperature
{
#if UEFI
    public static int FirmwareOnly() => 1;
#endif
    public static int AboveFreezing(int value)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        return value < 0 ? 0 : value;
    }
}
