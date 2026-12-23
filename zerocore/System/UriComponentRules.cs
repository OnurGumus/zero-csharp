namespace System;

internal static class UriComponentRules
{
    // The first segment of a drive path is its volume. Even repeated
    // parent segments cannot pop it off the stack.
    internal static int ParentDepth(int count, bool drive) =>
        count > (drive ? 1 : 0) ? count - 1 : count;

    // StrongPort requests the effective port, even when it is the default.
    // A scheme without a known or supplied port has nothing to emit.
    internal static int SelectPort(UriComponents parts, int port, bool isDefault)
    {
        if (port < 0) return -1;
        if ((parts & UriComponents.StrongPort) != 0) return port;
        return !isDefault && (parts & UriComponents.Port) != 0 ? port : -1;
    }
}
