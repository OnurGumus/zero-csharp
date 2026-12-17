using ZeroBitcode;

static class ReflectionSpecs
{
    [Prove, NoAlloc]
    static bool PublicInstanceGetter(ushort flags, int parameters)
    {
        // Access 6 is public. Every other access level, including 7, must
        // be rejected. No unrelated flags may hide an instance getter.
        bool visible = flags % 8 == 6;
        bool instance = (flags / 16) % 2 == 0;
        return PropertyRules.Readable(flags, parameters) ==
            (visible && instance && parameters == 0);
    }

    [Prove, NoAlloc]
    static bool PublicInstanceSetter(ushort flags, int parameters, bool initOnly)
    {
        bool visible = flags % 8 == 6;
        bool instance = (flags / 16) % 2 == 0;
        return PropertyRules.Writable(flags, parameters, initOnly) ==
            (visible && instance && parameters == 1 && !initOnly);
    }

    [Prove, NoAlloc]
    static bool CallableMethod(ushort flags, bool inherited, bool generic)
    {
        bool visible = flags % 8 == 6;
        bool instance = (flags / 16) % 2 == 0;
        bool abstractMethod = (flags / 1024) % 2 != 0;
        bool special = (flags / 2048) % 2 != 0;
        bool excluded = generic || special || !visible ||
            (!instance && (inherited || abstractMethod));
        return PropertyRules.Callable(flags, inherited, generic) != excluded;
    }
}
