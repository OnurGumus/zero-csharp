namespace ZeroBitcode;

internal static class PropertyRules
{
    // ECMA-335 MethodAttributes. This file also builds against zerocore
    // in scripts/prove, without a dependency on the host's metadata reader.
    const int Access = 0x0007, Public = 0x0006, Static = 0x0010;
    const int Abstract = 0x0400, SpecialName = 0x0800;

    internal static bool Readable(ushort attributes, int parameters) =>
        (attributes & (Access | Static)) == Public && parameters == 0;

    internal static bool Writable(ushort attributes, int parameters, bool initOnly) =>
        (attributes & (Access | Static)) == Public && parameters == 1 && !initOnly;

    internal static bool Callable(ushort attributes, bool inherited, bool generic) =>
        (attributes & (Access | SpecialName)) == Public && !generic &&
        ((attributes & Static) == 0 || (!inherited && (attributes & Abstract) == 0));
}
