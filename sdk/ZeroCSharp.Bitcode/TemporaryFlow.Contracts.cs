namespace ZeroBitcode;

// An alias may point into the round, but it could also be an older
// object supplied to a constructor. Only a known allocation can own
// another temporary reference.
internal enum TemporaryOrigin { Outside, Allocation, Alias }

// Track the exact allocation even when the IL calls Object.ToString.
// Http: a request, a reply, their headers and body, all types of the SDK's
// HTTP package. Constant: null or Encoding.UTF8, which run none of the
// program's code. FormatValues: an object[] of values printf may format;
// FormatArray: one that is that only on some paths. Address: of a field
// or an entry, also as a number and in what is calculated from it.
internal enum TemporaryReceiver
{
    Unknown, Dictionary, StringBuilder, UriBuilder, AlternateLookup, DictionarySlot, Http, Constant,
    Stream, StreamReader, JsonDocument, ByteBuffer, JsonWriter, JsonState, JsonReader, JsonComparer, Null,
    StringReader, XmlSettings, XmlReader, XmlWriter, XmlOutput, XmlRawWriter, XmlNameTable,
    XDocument, XElement, XAttribute, XElements, XIterator,
    DomDocument, DomNode, DomList, DomIterator, StringWriter, JsonNode, JsonSettings, XmlSerializer, XmlNamespaces,
    WorkArena, StrBuilder, FormatHandler, AppendHandler, BoxedScalar, InvariantCulture, StreamWriter, Process, StringArray, Database, Zip, PeriodicTimer,
    Properties, Constructors, Property, Constructor, ReflectedValue, AsyncHandler, FileInfo,
    HttpValues, HttpIterator, HttpLookup, StreamingReply, StreamingContent, ResponseStream,
    TcpClient, Socket, Endpoint, NetworkStream, Tls, TlsOptions, ConnectResult, Addresses, IPAddress, MemoryCache, CheckedStringCache, StringKey,
    Certificate, Chain, ChainPolicy, ExtraStore, ApplicationPolicy, Oid, MessageCipher, Rsa,
    PrintfFormat, FormatCaptures, PrintfSink, Printer, FormatValues, FormatArray, Address
}

internal static class TemporaryFlow
{
    // A reference is safe to publish only if every path is outside the
    // round. It can own temporaries only if every path allocated it here.
    internal static TemporaryOrigin Join(TemporaryOrigin a, TemporaryOrigin b) =>
        a == b ? a : TemporaryOrigin.Alias;

    internal static TemporaryReceiver JoinReceiver(TemporaryReceiver a, TemporaryReceiver b) =>
        a == b ? a : IsAddress(a) || IsAddress(b) ? TemporaryReceiver.Address : TemporaryReceiver.Unknown;

    internal static bool IsAddress(TemporaryReceiver receiver) =>
        receiver is TemporaryReceiver.Address or TemporaryReceiver.DictionarySlot;

    internal static bool CanUse(TemporaryOrigin origin, TemporaryReceiver actual, TemporaryReceiver required) =>
        origin == TemporaryOrigin.Allocation && actual == required &&
        required is TemporaryReceiver.Dictionary or TemporaryReceiver.MemoryCache or TemporaryReceiver.StringBuilder or TemporaryReceiver.UriBuilder or
            TemporaryReceiver.AlternateLookup or TemporaryReceiver.Http or
            TemporaryReceiver.Tls or TemporaryReceiver.TlsOptions or
            TemporaryReceiver.MessageCipher or TemporaryReceiver.Rsa or
            TemporaryReceiver.Certificate or TemporaryReceiver.Chain or TemporaryReceiver.ChainPolicy or
            TemporaryReceiver.ExtraStore or TemporaryReceiver.ApplicationPolicy or TemporaryReceiver.Oid or
            TemporaryReceiver.Stream or TemporaryReceiver.StreamReader or TemporaryReceiver.StreamWriter or
            TemporaryReceiver.Process or TemporaryReceiver.Database or TemporaryReceiver.Zip or TemporaryReceiver.PeriodicTimer or
            TemporaryReceiver.AsyncHandler or TemporaryReceiver.FileInfo or
            TemporaryReceiver.ByteBuffer or TemporaryReceiver.JsonWriter or TemporaryReceiver.JsonReader or
            TemporaryReceiver.StringReader or TemporaryReceiver.XmlSettings or
            TemporaryReceiver.XmlReader or TemporaryReceiver.XmlWriter or
            TemporaryReceiver.XDocument or TemporaryReceiver.XElement or TemporaryReceiver.XAttribute or
            TemporaryReceiver.DomDocument or TemporaryReceiver.DomNode or TemporaryReceiver.StringWriter or
            TemporaryReceiver.XmlSerializer or TemporaryReceiver.XmlNamespaces or
            TemporaryReceiver.StrBuilder or TemporaryReceiver.FormatHandler or TemporaryReceiver.AppendHandler or
            TemporaryReceiver.BoxedScalar or TemporaryReceiver.JsonNode or TemporaryReceiver.JsonSettings;

    // Only an array from a checked factory, used exclusively for
    // indexing, yields a descriptor with a known callback.
    internal static TemporaryReceiver Descriptor(TemporaryOrigin origin, TemporaryReceiver array) =>
        origin != TemporaryOrigin.Allocation ? TemporaryReceiver.Unknown : array switch
        {
            TemporaryReceiver.Addresses => TemporaryReceiver.IPAddress,
            TemporaryReceiver.Properties => TemporaryReceiver.Property,
            TemporaryReceiver.Constructors => TemporaryReceiver.Constructor,
            _ => TemporaryReceiver.Unknown
        };

    // Constant in a JsonNode slot is null. The only other constant we
    // track, Encoding.UTF8, cannot be assigned to this reference type.
    internal static bool CanAttachJson(TemporaryOrigin origin, TemporaryReceiver child) =>
        CanUse(origin, child, TemporaryReceiver.JsonNode) ||
        origin == TemporaryOrigin.Outside && child == TemporaryReceiver.Constant;

    // An address belongs to the current entries array, not to a future
    // replacement. A call that could edit the dictionary ends this loan.
    internal static TemporaryReceiver AfterCall(TemporaryReceiver receiver) =>
        receiver == TemporaryReceiver.DictionarySlot ? TemporaryReceiver.Address : receiver;

    internal static TemporaryOrigin Read(TemporaryOrigin owner, bool scalar) =>
        scalar || owner == TemporaryOrigin.Outside ? TemporaryOrigin.Outside : TemporaryOrigin.Alias;

    internal static bool CanStore(TemporaryOrigin receiver, TemporaryOrigin value) =>
        value == TemporaryOrigin.Outside || receiver == TemporaryOrigin.Allocation;
}
