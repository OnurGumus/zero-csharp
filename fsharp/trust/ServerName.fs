// The trust path's types: values that can only be made valid, so the C# code
// in lib/ that checks a certificate can't skip a check by passing something
// empty, malformed or unbounded. lib/ references this assembly
// (ZeroTrust.dll); it is built before lib/, against zerocore and FSharp.Core
// only, and on .NET against .NET's (scripts/crypto-fuzz).
namespace Zero.Trust

open System
open System.Runtime.InteropServices

/// The name a server's certificate is checked against: a DNS name, or an IP
/// address. Only TryCreate makes one, and only from what .NET's
/// X509Certificate2.MatchesHostname accepts, so there is no empty or
/// malformed one: code that needs a ServerName has to say what happens when
/// the host isn't one.
[<Sealed; AllowNullLiteral>]
type ServerName private (text: string, address: byte[]) =

    /// A DNS name as .NET accepts one: labels of 1 to 63 characters, separated
    /// by dots, of ASCII letters and digits, '-' and '_' (not first), and
    /// non-ASCII characters (internationalized names).
    static let isDnsName (name: string) =
        let mutable ok = name.Length > 0
        let mutable start = 0
        let mutable i = 0
        while ok && i <= name.Length do
            if i = name.Length || name.[i] = '.' then
                let length = i - start
                ok <- length >= 1 && length <= 63
                start <- i + 1
            else
                let c = name.[i]
                ok <-
                    (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || int c > 0x7F
                    || (i > start && (c = '-' || c = '_'))
            i <- i + 1
        ok

    static let find (bytes: ReadOnlySpan<byte>) (c: char) =
        let mutable i = 0
        let mutable found = -1
        while found < 0 && i < bytes.Length do
            if bytes.[i] = byte c then found <- i
            i <- i + 1
        found

    // The ASCII bytes against name.[start..], letters folded to lower case.
    static let sameIgnoringCase (bytes: ReadOnlySpan<byte>) (name: string) (start: int) =
        if bytes.Length <> name.Length - start then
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

    /// Makes a ServerName from a host as a client gives it. addressBytes are
    /// the host's address if it parses as an IP address (IPAddress.TryParse,
    /// which lives above this assembly, in lib/), or null. False for null,
    /// "" and anything else that is neither an address nor a DNS name; a
    /// DNS name's final dot is dropped.
    static member TryCreate(host: string, addressBytes: byte[], [<Out>] name: byref<ServerName>) : bool =
        name <- null
        if isNull host then
            false
        elif not (isNull addressBytes) then
            name <- ServerName(host, addressBytes)
            true
        else
            let text =
                if host.Length > 0 && host.[host.Length - 1] = '.' then host.Substring(0, host.Length - 1)
                else host
            if isDnsName text then
                name <- ServerName(text, null)
                true
            else
                false

    /// The name as the client gave it, without a DNS name's final dot.
    member _.Text = text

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
            while dot < text.Length && text.[dot] <> '.' do
                dot <- dot + 1
            allowWildcards
            && find rest '.' >= 0
            && find rest '*' < 0
            && dot > 0
            && dot < text.Length
            && sameIgnoringCase rest text (dot + 1)
        else
            find pattern '*' < 0 && sameIgnoringCase pattern text 0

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
