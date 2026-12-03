// The trust path's types: values that can only be made valid, so the C# code
// in lib/ that checks a certificate can't skip a check by passing something
// empty, malformed or unbounded. lib/ references this assembly
// (ZeroTrust.dll); it is built before lib/, against zerocore and FSharp.Core
// only, and on .NET against .NET's (scripts/crypto-fuzz).
namespace Zero.Trust

open System
open System.Runtime.CompilerServices
open System.Runtime.InteropServices

// Only lib/ makes ServerNames (it parses addresses, which this assembly can't:
// IPAddress lives in lib/), and the crypto harness that compiles lib/'s
// files on .NET (scripts/crypto-fuzz, assembly "fuzz").
module internal Friends =
    [<assembly: InternalsVisibleTo("BflatLib")>]
    [<assembly: InternalsVisibleTo("fuzz")>]
    do ()

/// The name a server's certificate is checked against: a DNS name, or an IP
/// address. Only TryCreate makes one, and only from what .NET's
/// X509Certificate2.MatchesHostname accepts, so there is no empty or
/// malformed one: code that needs a ServerName has to say what happens when
/// the host isn't one.
[<Sealed; AllowNullLiteral>]
// host as the client gave it; length leaves out a DNS name's final dot (no
// copy: that would pull String.Substring into every program that checks a
// name).
type ServerName private (host: string, length: int, address: byte[]) =

    // What separates labels, as in .NET (DomainNameHelper.IriDotCharacters).
    static let isDot (c: char) = c = '.' || c = '\u3002' || c = '\uFF0E' || c = '\uFF61'

    // Characters no label may hold, as in .NET (DomainNameHelper's IRI rules):
    // controls (C0 and C1), space, and ASCII punctuation other than '-' and '_'.
    static let isInvalid (c: char) =
        c <= ' ' || (c >= '\u007F' && c <= '\u009F')
        || (c < '\u007F' && not ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c = '-' || c = '_'))

    /// A DNS name as .NET's MatchesHostname accepts one (Uri.CheckHostName,
    /// DomainNameHelper.IsValid with IRI): labels separated by '.' or the
    /// three ideographic and full-width dots; no controls, spaces or ASCII
    /// punctuation but '-' and '_'; a label starts with an ASCII letter or
    /// digit, or a character from U+00A0 up; and is 1 to 63 long, where a
    /// label with non-ASCII characters counts 4 more ("xn--") and 1 more for
    /// each character above U+00FF.
    static let isDnsName (name: string) (length: int) =
        let mutable ok = length > 0
        let mutable start = 0
        let mutable nonAscii = 0
        let mutable wide = 0
        let mutable i = 0
        while ok && i <= length do
            if i = length || isDot name.[i] then
                let size = i - start + (if nonAscii > 0 then 4 + wide else 0)
                ok <- i > start && size <= 63
                start <- i + 1
                nonAscii <- 0
                wide <- 0
            else
                let c = name.[i]
                if c > '\u007F' then nonAscii <- nonAscii + 1
                if c > '\u00FF' then wide <- wide + 1
                ok <- not (isInvalid c) && (i > start || (c >= '\u00A0' || (c <> '-' && c <> '_')))
            i <- i + 1
        ok

    static let find (bytes: ReadOnlySpan<byte>) (c: char) =
        let mutable i = 0
        let mutable found = -1
        while found < 0 && i < bytes.Length do
            if bytes.[i] = byte c then found <- i
            i <- i + 1
        found

    // The ASCII bytes against name.[start .. length - 1], letters folded to lower case.
    static let sameIgnoringCase (bytes: ReadOnlySpan<byte>) (name: string) (start: int) (length: int) =
        if bytes.Length <> length - start then
            false
        else
            let mutable same = true
            let mutable i = 0
            while same && i < bytes.Length do
                let mutable x = int bytes.[i]
                let mutable y = int name.[start + i]
                if x >= int 'A' && x <= int 'Z' then x <- x + 32
                if y >= int 'A' && y <= int 'Z' then y <- y + 32
                same <- x = y
                i <- i + 1
            same

    /// Makes a ServerName from a host as a client gives it, for lib/ only.
    /// addressBytes are the host's address (4 or 16 bytes) if it parses as an
    /// IP address (IPAddress.TryParse, in lib/), or null; they are copied.
    /// False for null, "" and anything else that is neither an address nor a
    /// DNS name. A DNS name's final '.' is left out.
    static member internal TryCreate(host: string, addressBytes: byte[], [<Out>] name: byref<ServerName>) : bool =
        name <- null
        if isNull host || host.Length = 0 then
            false
        elif not (isNull addressBytes) then
            if addressBytes.Length <> 4 && addressBytes.Length <> 16 then
                false
            else
                // (Span's ToArray, not Array.zeroCreate: nothing here calls
                // into FSharp.Core at run time.)
                name <- ServerName(host, host.Length, ReadOnlySpan<byte>(addressBytes).ToArray())
                true
        else
            // A final dot of any of the four kinds is valid, but only '.' is
            // left out when matching, as in .NET: "www.example.com\u3002"
            // doesn't match www.example.com.
            let last = host.[host.Length - 1]
            if isDnsName host (if isDot last then host.Length - 1 else host.Length) then
                name <- ServerName(host, (if last = '.' then host.Length - 1 else host.Length), null)
                true
            else
                false

    /// True for an IP address, false for a DNS name.
    member _.IsAddress = not (isNull address)

    /// True if a dNSName from a certificate (its ASCII bytes) names this
    /// server; always false for an address. A final dot is ignored.
    /// "*.example.com" stands for one whole label, and only with
    /// allowWildcards: it matches "www.example.com", not "example.com" or
    /// "a.b.example.com", and "*.com" matches nothing. Partial wildcards
    /// ("w*.example.com") never match. ASCII letters compare without regard
    /// to case.
    member _.MatchesDnsName(pattern: ReadOnlySpan<byte>, allowWildcards: bool) : bool =
        let pattern =
            if pattern.Length > 0 && pattern.[pattern.Length - 1] = byte '.' then pattern.Slice(0, pattern.Length - 1)
            else pattern
        if not (isNull address) || pattern.IsEmpty then
            false
        elif pattern.Length >= 2 && pattern.[0] = byte '*' && pattern.[1] = byte '.' then
            let rest = pattern.Slice 2
            let mutable dot = 0
            while dot < length && host.[dot] <> '.' do
                dot <- dot + 1
            allowWildcards
            && find rest '.' >= 0
            && find rest '*' < 0
            && dot > 0
            && dot < length
            && sameIgnoringCase rest host (dot + 1) length
        else
            find pattern '*' < 0 && sameIgnoringCase pattern host 0 length

    /// True if an iPAddress from a certificate is this server's address, byte
    /// for byte; always false for a DNS name.
    member _.MatchesAddress(bytes: ReadOnlySpan<byte>) : bool =
        not (isNull address)
        && bytes.Length = address.Length
        && (let mutable same = true
            let mutable i = 0
            while same && i < bytes.Length do
                same <- bytes.[i] = address.[i]
                i <- i + 1
            same)
