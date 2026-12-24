namespace System.Net.Sockets;

/// <summary>Why a socket operation failed, with .NET's (Winsock's) numbers.</summary>
public enum SocketError
{
    /// <summary>It worked.</summary>
    Success = 0,
    /// <summary>Something not listed here.</summary>
    SocketError = -1,
    /// <summary>The socket was closed while the operation waited.</summary>
    OperationAborted = 995,
    /// <summary>Interrupted.</summary>
    Interrupted = 10004,
    /// <summary>Not allowed (a port below 1024 without privileges, say).</summary>
    AccessDenied = 10013,
    /// <summary>A bad argument.</summary>
    InvalidArgument = 10022,
    /// <summary>The program has too many sockets open.</summary>
    TooManyOpenSockets = 10024,
    /// <summary>It would have to wait (only seen inside lib/).</summary>
    WouldBlock = 10035,
    /// <summary>Under way.</summary>
    InProgress = 10036,
    /// <summary>Already under way.</summary>
    AlreadyInProgress = 10037,
    /// <summary>Not a socket.</summary>
    NotSocket = 10038,
    /// <summary>No address to send to.</summary>
    DestinationAddressRequired = 10039,
    /// <summary>The message is too big.</summary>
    MessageSize = 10040,
    /// <summary>The protocol isn't supported.</summary>
    ProtocolNotSupported = 10043,
    /// <summary>The operation isn't supported.</summary>
    OperationNotSupported = 10045,
    /// <summary>The address family isn't supported.</summary>
    AddressFamilyNotSupported = 10047,
    /// <summary>Another socket has this address and port.</summary>
    AddressAlreadyInUse = 10048,
    /// <summary>This machine has no such address.</summary>
    AddressNotAvailable = 10049,
    /// <summary>The network is down.</summary>
    NetworkDown = 10050,
    /// <summary>The network can't be reached.</summary>
    NetworkUnreachable = 10051,
    /// <summary>The network dropped the connection.</summary>
    NetworkReset = 10052,
    /// <summary>The connection was aborted on this side.</summary>
    ConnectionAborted = 10053,
    /// <summary>The other end reset the connection.</summary>
    ConnectionReset = 10054,
    /// <summary>Out of buffer space.</summary>
    NoBufferSpaceAvailable = 10055,
    /// <summary>Already connected.</summary>
    IsConnected = 10056,
    /// <summary>Not connected.</summary>
    NotConnected = 10057,
    /// <summary>The socket was shut down for this direction.</summary>
    Shutdown = 10058,
    /// <summary>The other end didn't answer in time.</summary>
    TimedOut = 10060,
    /// <summary>Nothing listens at that address and port.</summary>
    ConnectionRefused = 10061,
    /// <summary>The host is down.</summary>
    HostDown = 10064,
    /// <summary>The host can't be reached.</summary>
    HostUnreachable = 10065,
    /// <summary>No such host name.</summary>
    HostNotFound = 11001,
    /// <summary>The name servers didn't answer; try again.</summary>
    TryAgain = 11002,
    /// <summary>The name servers failed.</summary>
    NoRecovery = 11003,
    /// <summary>The name has no address of the kind asked for.</summary>
    NoData = 11004,
}

// Also compiled into scripts/prove/specs. A syscall either fails or
// returns at most the number of bytes offered. A nonempty send must
// make progress before it can retry. Empty datagrams may return zero.
internal static class SocketProgress
{
    [NoAlloc, NoThrow]
    internal static int Sent(int sent, int count) => count < 0 ? sent : sent + count;

    [NoAlloc, NoThrow]
    internal static bool Stalled(int length, int count) => length != 0 && count == 0;

    [NoAlloc, NoThrow]
    internal static int Received(int count) => count < 0 ? 0 : count;

    [NoAlloc, NoThrow]
    internal static bool CanContinue(SocketError error, bool open) =>
        error == SocketError.Success || error == SocketError.TimedOut ||
        (error == SocketError.OperationAborted && open);

    [NoAlloc, NoThrow]
    internal static bool CanWrite(SocketError failure) => failure == SocketError.Success;

    [NoAlloc, NoThrow]
    internal static SocketError Result(SocketError error, int sent, int length) =>
        error == SocketError.Success && sent != length ? SocketError.SocketError : error;

    [NoAlloc, NoThrow]
    internal static SocketError AfterWrite(SocketError failure, SocketError result, int sent, int length) =>
        CanWrite(failure) && sent > 0 && sent < length ? result : failure;
}
