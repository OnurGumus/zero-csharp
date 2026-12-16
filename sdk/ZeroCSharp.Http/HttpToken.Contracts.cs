using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class HttpToken
{
    // HTTP field names and WebSocket subprotocols use the same alphabet.
    [Pure, NoAlloc, NoLock]
    internal static bool Allowed(int c)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' ||
             c == '!' || c == '#' || c == '$' || c == '%' || c == '&' || c == '\'' ||
             c == '*' || c == '+' || c == '-' || c == '.' || c == '^' || c == '_' ||
             c == '`' || c == '|' || c == '~'));

        return (uint)(c - '0') < 10 || (uint)((c | 32) - 'a') < 26 ||
            c is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
    }
}
