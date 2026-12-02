// Compares lib/'s XmlSerializer (ZeroXml.Serialization, with the code
// sdk/ZeroCSharp.Xml generated for ZeroTypes) with .NET's (NetTypes): random
// object graphs of the types in SerializerTypes.template.cs written with
// random overloads, writer settings and namespaces; and random documents,
// written by .NET and then changed (elements renamed, dropped, repeated,
// given other text, attributes, nil, xsi:type, comments, CDATA, broken
// markup), read back with random overloads. The text written, what is read
// (compared member by member) and every exception's type and message,
// inner exceptions too, must match.
//
// XSER_ONLY=n runs only iteration n and prints both sides.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using NetSer = System.Xml.Serialization;
using ZeroSer = ZeroXml.Serialization;

static class SerializerCheck
{
    static Random s_random = new Random(1);
    static int s_checks, s_failures, s_written, s_writeErrors, s_read, s_readErrors;
    static bool s_verbose;
    // Whether this iteration's object may hold what can't be written (bad
    // characters, enum values without a name, cycles, unknown derived types).
    static bool s_bad;
    static readonly Dictionary<string, int> s_errorKinds = new Dictionary<string, int>();
    static readonly NetSer.XmlSerializer[] s_net = new NetSer.XmlSerializer[NetTypes.Roots.Count];
    static readonly ZeroSer.XmlSerializer[] s_zero = new ZeroSer.XmlSerializer[ZeroTypes.Roots.Count];

    public static (int Checks, int Failures) Run(int iterations, int seed)
    {
        for (int i = 0; i < NetTypes.Roots.Count; i++)
        {
            s_net[i] = NetTypes.Roots.Make(i);
            s_zero[i] = ZeroTypes.Roots.Make(i);
        }
        string only = Environment.GetEnvironmentVariable("XSER_ONLY");
        for (int i = 0; i < iterations && s_failures < 30; i++)
        {
            if (only != null && i != int.Parse(only))
                continue;
            s_verbose = only != null;
            s_random = new Random(unchecked(seed * 1000003 + i * 7919));
            s_bad = s_random.Next(4) == 0;
            Iteration(i);
        }
        Console.WriteLine($"serializer: {s_written} written ({s_writeErrors} threw), {s_read} read ({s_readErrors} threw)");
        foreach (KeyValuePair<string, int> kind in s_errorKinds.OrderByDescending(k => k.Value).Take(12))
            Console.WriteLine($"  {kind.Value,6} {kind.Key}");
        return (s_checks, s_failures);
    }

    static void Fail(int iteration, string what)
    {
        s_failures++;
        Console.WriteLine($"FAIL serializer #{iteration}: {what}");
    }

    static void Iteration(int iteration)
    {
        int root = s_random.Next(NetTypes.Roots.Count);
        Type netType = NetTypes.Roots.Type(root);
        object net = Make(netType, 0, new List<object>());
        object zero = ToZero(net, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));

        // Write.
        int overload = s_random.Next(4);
        string settingsText = "";
        (NetSer.XmlSerializerNamespaces netNs, ZeroSer.XmlSerializerNamespaces zeroNs, string nsText, Exception nsNet, Exception nsZero) = Namespaces();
        if (nsNet != null || nsZero != null)
        {
            s_checks++;
            string a = Describe(nsNet), b = Describe(nsZero);
            if (a != b)
                Fail(iteration, $"XmlSerializerNamespaces.Add {nsText}\n  .NET {a}\n  zero {b}");
            return;
        }
        System.Xml.XmlWriterSettings netSettings = null;
        ZeroXml.XmlWriterSettings zeroSettings = null;
        if (overload == 3)
            (netSettings, zeroSettings, settingsText) = WriterSettings();
        (string netText, Exception netError) = Write(() => SerializeNet(s_net[root], net, overload, netNs, netSettings));
        (string zeroText, Exception zeroError) = Write(() => SerializeZero(s_zero[root], zero, overload, zeroNs, zeroSettings));
        s_checks++;
        s_written++;
        if (netError != null)
        {
            s_writeErrors++;
            Count("write: " + Kind(netError));
        }
        string call = $"root {root} ({netType.Name}) overload {overload} ns {nsText} {settingsText}";
        if (s_verbose)
            Console.WriteLine($"{call}\n.NET:\n{netText}{Describe(netError)}\nzero:\n{zeroText}{Describe(zeroError)}");
        if (Describe(netError) != Describe(zeroError))
            Fail(iteration, $"Serialize {call}\n  .NET {Describe(netError)}\n  zero {Describe(zeroError)}\n  .NET text: {Show(netText)}");
        else if (netError == null && netText != zeroText)
            Fail(iteration, $"Serialize {call}\n  .NET {Show(netText)}\n  zero {Show(zeroText)}");

        // Read: what .NET wrote, changed.
        string document = netError == null && overload != 2 ? netText : Plain(s_net[root], net);
        if (document == null)
            return;
        for (int round = 0; round < 2; round++)
        {
            string changed = Mutate(document);
            int readOverload = s_random.Next(4);
            // .NET reads a TextReader with the older XmlTextReader, which leaves
            // entities it doesn't know alone; lib/ reads it as XmlReader.Create
            // does (lib/XmlSerializer.cs, "What differs"): such documents go
            // through a Stream instead.
            if (readOverload < 2 && HasEntityReference(changed))
                readOverload = 2;
            (System.Xml.XmlReaderSettings netReader, ZeroXml.XmlReaderSettings zeroReader, string readerText) = ReaderSettings();
            bool moveToContent = s_random.Next(4) == 0;
            (string netDump, Exception netReadError) = Read(() => DeserializeNet(s_net[root], changed, readOverload, netReader, moveToContent));
            (string zeroDump, Exception zeroReadError) = Read(() => DeserializeZero(s_zero[root], changed, readOverload, zeroReader, moveToContent));
            s_checks++;
            s_read++;
            if (netReadError != null)
            {
                s_readErrors++;
                Count("read: " + Kind(netReadError));
            }
            string readCall = $"root {root} ({netType.Name}) read overload {readOverload} {readerText}{(moveToContent ? " moved to content" : "")}";
            if (s_verbose)
                Console.WriteLine($"{readCall}\n{changed}\n.NET: {netDump}{Describe(netReadError)}\nzero: {zeroDump}{Describe(zeroReadError)}");
            if (Describe(netReadError) != Describe(zeroReadError))
                Fail(iteration, $"Deserialize {readCall}\n  {Show(changed)}\n  .NET {Describe(netReadError)}\n  zero {Describe(zeroReadError)}");
            else if (netReadError == null && Normalize(netDump) != Normalize(zeroDump))
                Fail(iteration, $"Deserialize {readCall}\n  {Show(changed)}\n  .NET {netDump}\n  zero {zeroDump}");
            // CanDeserialize.
            bool netCan = false, zeroCan = false;
            Exception netCanError = Catch(() => netCan = s_net[root].CanDeserialize(System.Xml.XmlReader.Create(new StringReader(changed))));
            Exception zeroCanError = Catch(() => zeroCan = s_zero[root].CanDeserialize(ZeroXml.XmlReader.Create(new StringReader(changed))));
            s_checks++;
            if (Describe(netCanError) != Describe(zeroCanError) || netCan != zeroCan)
                Fail(iteration, $"CanDeserialize {Show(changed)}\n  .NET {netCan} {Describe(netCanError)}\n  zero {zeroCan} {Describe(zeroCanError)}");
        }
    }

    static void Count(string kind) => s_errorKinds[kind] = s_errorKinds.TryGetValue(kind, out int n) ? n + 1 : 1;

    // The innermost exception's type and the start of its message, for the summary.
    static string Kind(Exception e)
    {
        while (e.InnerException != null)
            e = e.InnerException;
        string message = e.Message;
        int cut = message.IndexOfAny(new[] { '\'', '(', '.', ':' }, Math.Min(message.Length, 20));
        return e.GetType().Name + ": " + (cut > 0 ? message.Substring(0, cut) : message);
    }

    static Exception Catch(Action action)
    {
        try { action(); return null; }
        catch (Exception e) { return e; }
    }

    static (string, Exception) Write(Func<string> write)
    {
        string text = null;
        Exception error = Catch(() => text = write());
        return (text, error);
    }

    static (string, Exception) Read(Func<object> read)
    {
        object result = null;
        Exception error = Catch(() => result = read());
        return (error == null ? Dump(result) : null, error);
    }

    // .NET's text for the object, written plainly (for documents to change when the check's own write threw).
    static string Plain(NetSer.XmlSerializer serializer, object o)
    {
        var text = new StringWriter();
        return Catch(() => serializer.Serialize(text, o)) == null ? text.ToString() : null;
    }

    static string Show(string text) => text == null ? "(null)" : text.Replace("\r", "\\r").Replace("\n", "\\n");

    // The type and message of an exception and of each one inside it.
    static string Describe(Exception e)
    {
        if (e == null)
            return "";
        var text = new StringBuilder();
        for (; e != null; e = e.InnerException)
            text.Append(" [").Append(e.GetType().FullName).Append(": ").Append(e.Message).Append(']');
        return Normalize(text.ToString());
    }

    static string Normalize(string text) => text?.Replace("ZeroXml", "System.Xml").Replace("ZeroTypes", "NetTypes");

    // ---- writing ----

    static string SerializeNet(NetSer.XmlSerializer s, object o, int overload, NetSer.XmlSerializerNamespaces ns, System.Xml.XmlWriterSettings settings)
    {
        switch (overload)
        {
            case 0:
            {
                var text = new StringWriter();
                if (ns == null) s.Serialize(text, o); else s.Serialize(text, o, ns);
                return text.ToString();
            }
            case 1:
            {
                var text = new StringWriter();
                s.Serialize(text, o, ns);
                return text.ToString();
            }
            case 2:
            {
                var stream = new MemoryStream();
                if (ns == null) s.Serialize(stream, o); else s.Serialize(stream, o, ns);
                return BitConverter.ToString(stream.ToArray());
            }
            default:
            {
                var text = new StringBuilder();
                using (System.Xml.XmlWriter w = System.Xml.XmlWriter.Create(text, settings))
                {
                    if (ns == null) s.Serialize(w, o); else s.Serialize(w, o, ns);
                }
                return text.ToString();
            }
        }
    }

    static string SerializeZero(ZeroSer.XmlSerializer s, object o, int overload, ZeroSer.XmlSerializerNamespaces ns, ZeroXml.XmlWriterSettings settings)
    {
        switch (overload)
        {
            case 0:
            {
                var text = new StringWriter();
                if (ns == null) s.Serialize(text, o); else s.Serialize(text, o, ns);
                return text.ToString();
            }
            case 1:
            {
                var text = new StringWriter();
                s.Serialize(text, o, ns);
                return text.ToString();
            }
            case 2:
            {
                var stream = new MemoryStream();
                if (ns == null) s.Serialize(stream, o); else s.Serialize(stream, o, ns);
                return BitConverter.ToString(stream.ToArray());
            }
            default:
            {
                var text = new StringBuilder();
                using (ZeroXml.XmlWriter w = ZeroXml.XmlWriter.Create(text, settings))
                {
                    if (ns == null) s.Serialize(w, o); else s.Serialize(w, o, ns);
                }
                return text.ToString();
            }
        }
    }

    static (NetSer.XmlSerializerNamespaces, ZeroSer.XmlSerializerNamespaces, string, Exception, Exception) Namespaces()
    {
        if (s_random.Next(3) == 0)
            return (null, null, "null", null, null);
        var net = new NetSer.XmlSerializerNamespaces();
        var zero = new ZeroSer.XmlSerializerNamespaces();
        var text = new StringBuilder();
        int count = s_random.Next(4);
        Exception netError = null, zeroError = null;
        for (int i = 0; i < count; i++)
        {
            string prefix = s_bad ? Pick("", "p", "q1", "1bad", "x:y", "xmlns", "xml") : Pick("", "", "p", "q", "xsi", "xsd", "a1", "d1p1", "q1", "q2");
            string ns = Pick("", "urn:orders", "urn:items", "urn:wrap", "urn:attrs", "urn:other", "urn:x", "urn:default", "http://www.w3.org/2001/XMLSchema-instance", "urn:unused", null);
            text.Append($"({prefix},{ns ?? "null"})");
            netError ??= Catch(() => net.Add(prefix, ns));
            zeroError ??= Catch(() => zero.Add(prefix, ns));
        }
        return (net, zero, text.ToString(), netError, zeroError);
    }

    static (System.Xml.XmlWriterSettings, ZeroXml.XmlWriterSettings, string) WriterSettings()
    {
        var net = new System.Xml.XmlWriterSettings();
        var zero = new ZeroXml.XmlWriterSettings();
        var text = new StringBuilder("settings:");
        if (s_random.Next(2) == 0) { net.Indent = zero.Indent = true; text.Append(" indent"); }
        if (s_random.Next(3) == 0) { net.IndentChars = zero.IndentChars = "\t"; text.Append(" tab"); }
        if (s_random.Next(3) == 0) { net.OmitXmlDeclaration = zero.OmitXmlDeclaration = true; text.Append(" omit"); }
        if (s_random.Next(4) == 0) { net.NewLineOnAttributes = zero.NewLineOnAttributes = true; text.Append(" newline-attributes"); }
        if (s_random.Next(4) == 0) { net.NewLineChars = "\r\n"; zero.NewLineChars = "\r\n"; text.Append(" crlf"); }
        switch (s_random.Next(s_bad ? 4 : 12))
        {
            case 0: net.ConformanceLevel = System.Xml.ConformanceLevel.Fragment; zero.ConformanceLevel = ZeroXml.ConformanceLevel.Fragment; text.Append(" fragment"); break;
            case 1: net.ConformanceLevel = System.Xml.ConformanceLevel.Auto; zero.ConformanceLevel = ZeroXml.ConformanceLevel.Auto; text.Append(" auto"); break;
        }
        if (s_random.Next(4) == 0) { net.NamespaceHandling = System.Xml.NamespaceHandling.OmitDuplicates; zero.NamespaceHandling = ZeroXml.NamespaceHandling.OmitDuplicates; text.Append(" omit-duplicates"); }
        if (s_random.Next(5) == 0) { net.CheckCharacters = zero.CheckCharacters = false; text.Append(" no-check"); }
        return (net, zero, text.ToString());
    }

    // ---- reading ----

    static (System.Xml.XmlReaderSettings, ZeroXml.XmlReaderSettings, string) ReaderSettings()
    {
        var net = new System.Xml.XmlReaderSettings();
        var zero = new ZeroXml.XmlReaderSettings();
        var text = new StringBuilder("reader:");
        if (s_random.Next(2) == 0) { net.IgnoreWhitespace = zero.IgnoreWhitespace = true; text.Append(" ignore-ws"); }
        if (s_random.Next(3) == 0) { net.IgnoreComments = zero.IgnoreComments = true; text.Append(" ignore-comments"); }
        if (s_random.Next(3) == 0) { net.IgnoreProcessingInstructions = zero.IgnoreProcessingInstructions = true; text.Append(" ignore-pi"); }
        if (s_random.Next(5) == 0) { net.CheckCharacters = zero.CheckCharacters = false; text.Append(" no-check"); }
        return (net, zero, text.ToString());
    }

    static object DeserializeNet(NetSer.XmlSerializer s, string document, int overload, System.Xml.XmlReaderSettings settings, bool move)
    {
        switch (overload)
        {
            case 0:
            case 1:
                return s.Deserialize(new StringReader(document));
            case 2:
                return s.Deserialize(new MemoryStream(Encoding.UTF8.GetBytes(document)));
            default:
                System.Xml.XmlReader r = System.Xml.XmlReader.Create(new StringReader(document), settings);
                if (move)
                    r.MoveToContent();
                return s.Deserialize(r);
        }
    }

    static object DeserializeZero(ZeroSer.XmlSerializer s, string document, int overload, ZeroXml.XmlReaderSettings settings, bool move)
    {
        switch (overload)
        {
            case 0:
            case 1:
                return s.Deserialize(new StringReader(document));
            case 2:
                return s.Deserialize(new MemoryStream(Encoding.UTF8.GetBytes(document)));
            default:
                ZeroXml.XmlReader r = ZeroXml.XmlReader.Create(new StringReader(document), settings);
                if (move)
                    r.MoveToContent();
                return s.Deserialize(r);
        }
    }

    // A document changed in a few random ways: most stay well formed.
    static string Mutate(string document)
    {
        int start = document.IndexOf("?>", StringComparison.Ordinal);
        XDocument doc;
        try { doc = XDocument.Parse(start >= 0 && document.StartsWith("<?xml") ? document.Substring(start + 2) : document, LoadOptions.PreserveWhitespace); }
        catch { return document; }
        int changes = s_random.Next(4);
        try
        {
        for (int i = 0; i < changes; i++)
        {
            var elements = doc.Descendants().ToList();
            if (elements.Count == 0)
                break;
            XElement e = elements[s_random.Next(elements.Count)];
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            switch (s_random.Next(22))
            {
                case 0:
                    if (e.Parent != null) e.Remove();
                    break;
                case 1:
                    if (e.Parent != null) e.AddAfterSelf(new XElement(e));
                    break;
                case 2:
                    e.Value = RandomText();
                    break;
                case 3:
                    e.Name = e.Name.Namespace + Pick("x", "Value", "item", "int", "string", "Name", "Child", "line", "code", "n", e.Name.LocalName.ToUpperInvariant());
                    break;
                case 4:
                    e.Name = XNamespace.Get(Pick("", "urn:orders", "urn:items", "urn:wrap", "urn:other", "urn:x", "urn:w", "urn:default", "urn:pair")) + e.Name.LocalName;
                    break;
                case 5:
                    e.SetAttributeValue(xsi + "nil", Pick("true", "false", "1", "0", "yes", " true "));
                    break;
                case 6:
                    e.SetAttributeValue(xsi + "type", Pick("Order", "Node", "item", "Point", "q:Item", "Inner", "Base", "Derived", "Pair", "int", "xsd:string", "ArrayOfInt", "Circle", "Shape", "square", "Square"));
                    if (s_random.Next(3) == 0)
                        e.SetAttributeValue(XNamespace.Xmlns + "q", Pick("urn:shapes", "urn:orders", "urn:items", ""));
                    break;
                case 7:
                    e.SetAttributeValue(Pick("id", "Id", "Color", "acc", "number", "Flags", "Label", "Qty", "k", "Unit", "unknown"), RandomText());
                    break;
                case 8:
                    e.Add(new XElement(e.Name.Namespace + Pick("Unknown", "Value", "Name", "int", "item", "Child"), RandomText()));
                    break;
                case 9:
                    e.AddFirst(new XComment(Pick("c", "--x", "")));
                    break;
                case 10:
                    e.AddFirst(new XProcessingInstruction("pi", "data"));
                    break;
                case 11:
                    e.AddFirst(new XCData(RandomText()));
                    break;
                case 12:
                    e.AddFirst(new XText(Pick(" ", "\n  ", "text", "1")));
                    break;
                case 13:
                {
                    var siblings = e.Parent?.Elements().ToList();
                    if (siblings != null && siblings.Count > 1)
                    {
                        XElement other = siblings[s_random.Next(siblings.Count)];
                        if (other != e)
                        {
                            var copy = new XElement(e);
                            e.ReplaceWith(new XElement(other));
                            other.ReplaceWith(copy);
                        }
                    }
                    break;
                }
                case 14:
                    e.RemoveAttributes();
                    break;
                case 15:
                    e.RemoveNodes();
                    break;
                case 16:
                    e.Add(new XAttribute(XNamespace.Xmlns + "p", "urn:orders"));
                    break;
                case 17:
                    e.Value = Pick("1", "-1", "0", "true", "false", "NaN", "INF", "-INF", " 12 ", "1e5", "2147483648", "65", "Red", "bleu", "Green", "Read Write", "x", "Read  x", "", "1.5", "-0", "79228162514264337593543950336", "18446744073709551616", "None", "A", "B", "Max", "Min");
                    break;
                case 18:
                    e.SetAttributeValue(Pick("id", "Id", "Color", "acc", "number", "Flags", "Label", "Qty", "k", "Unit"), Pick("1", "-1", "Red", "bleu", "Read x", "x", "", "65", "999999999999", "None"));
                    break;
                case 19:
                    e.SetAttributeValue(XNamespace.Get("urn:attrs") + "Tag", RandomText());
                    break;
                case 20:
                    if (e.Parent != null) e.AddBeforeSelf(new XElement(e.Name.Namespace + "Extra", new XElement("deep", RandomText())));
                    break;
                default:
                    e.Add(new XText(RandomText()));
                    break;
            }
        }
        }
        catch (InvalidOperationException) { }
        catch (System.Xml.XmlException) { }
        catch (ArgumentException) { }
        string text;
        try { text = doc.ToString(s_random.Next(2) == 0 ? SaveOptions.DisableFormatting : SaveOptions.None); }
        catch { return document; }
        if (s_random.Next(3) == 0)
            text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + (s_random.Next(2) == 0 ? "\n" : "") + text;
        // Now and then, broken markup.
        if (text.Length > 2 && s_random.Next(10) == 0)
        {
            int at = s_random.Next(text.Length);
            switch (s_random.Next(4))
            {
                case 0: text = text.Substring(0, at); break;
                case 1: text = text.Remove(at, 1); break;
                case 2: text = text.Insert(at, Pick("<", "&", "&#1;", "]]>", "\"", "<x>", "&foo;")); break;
                default: text += Pick("<extra/>", "text", "<!--c-->", " "); break;
            }
        }
        if (s_random.Next(20) == 0)
            text = Pick("", " ", "<other/>", "<?xml version=\"1.0\"?>", "<!-- only -->", "text");
        return text;
    }

    // An & that doesn't start one of XML's own five entities or a character reference.
    static bool HasEntityReference(string text)
    {
        for (int i = text.IndexOf('&'); i >= 0; i = text.IndexOf('&', i + 1))
        {
            string rest = text.Substring(i + 1);
            if (!(rest.StartsWith("amp;") || rest.StartsWith("lt;") || rest.StartsWith("gt;") || rest.StartsWith("quot;") || rest.StartsWith("apos;") || rest.StartsWith("#")))
                return true;
        }
        return false;
    }

    static string RandomText() => Pick("", " ", "a", "a&b<c>\"d\"", "x y", "  padded  ", "line\nbreak", "tab\there", "ünï", "\uD83D\uDE00", "1", "-2", "true", "Red", "]]>", "\r\n");

    static T Pick<T>(params T[] values) => values[s_random.Next(values.Length)];

    // ---- object graphs ----

    static object Make(Type type, int depth, List<object> ancestors)
    {
        if (type == typeof(string))
            return s_random.Next(6) == 0 ? null : Pick("", " ", "text", "a&b<c>\"'", "line\nbreak", "cr\rlf\r\n", "tab\t", "  ", "ünïcödé", "\uD83D\uDE00", "]]>", "x", "\u00A0nbsp", s_bad && s_random.Next(30) == 0 ? "bad\u0001" : "ok", s_bad && s_random.Next(40) == 0 ? "\uD800" : "s");
        if (type == typeof(bool)) return s_random.Next(2) == 0;
        if (type == typeof(byte)) return (byte)Pick(0, 1, 127, 128, 255);
        if (type == typeof(sbyte)) return (sbyte)Pick(0, 1, -1, 127, -128);
        if (type == typeof(short)) return (short)Pick(0, 1, -1, short.MaxValue, short.MinValue);
        if (type == typeof(ushort)) return (ushort)Pick(0, 1, ushort.MaxValue);
        if (type == typeof(int)) return Pick(0, 1, -1, 42, int.MaxValue, int.MinValue, s_random.Next());
        if (type == typeof(uint)) return Pick(0u, 1u, uint.MaxValue);
        if (type == typeof(long)) return Pick(0L, 1L, -1L, long.MaxValue, long.MinValue, (long)s_random.Next() * 1000003);
        if (type == typeof(ulong)) return Pick(0UL, 1UL, ulong.MaxValue);
        if (type == typeof(float)) return Pick(0f, -0f, 1.5f, -2.25f, float.MaxValue, float.MinValue, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e10f, 0.1f, (float)s_random.NextDouble());
        if (type == typeof(double)) return Pick(0d, -0d, 1.5, -2.25, double.MaxValue, double.MinValue, double.Epsilon, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e100, 0.1, 1.0 / 3, s_random.NextDouble() * 1e6);
        if (type == typeof(decimal)) return Pick(0m, 1m, -1m, 1.10m, 0.001m, decimal.MaxValue, decimal.MinValue, 123456.789m, -0.5m, 1e-28m);
        if (type == typeof(char)) return s_bad ? Pick('a', '\0', ' ', '<', '\uFFFF', 'ü', '\u0001', '\uD800') : Pick('a', '\0', ' ', '<', '\uFFFF', 'ü');
        if (type.IsEnum)
        {
            Array values = Enum.GetValues(type);
            if (!s_bad)
                values = values.Cast<object>().Where(v => type.GetField(v.ToString()).GetCustomAttribute<NetSer.XmlIgnoreAttribute>() == null).ToArray();
            if (s_bad && s_random.Next(12) == 0)
                return Enum.ToObject(type, Pick(3, 77, 8, -1, 12));
            object value = values.GetValue(s_random.Next(values.Length));
            if (type.IsDefined(typeof(FlagsAttribute)) && s_random.Next(2) == 0)
                return Enum.ToObject(type, Convert.ToInt64(value) | Convert.ToInt64(values.GetValue(s_random.Next(values.Length))));
            return value;
        }
        Type nullable = Nullable.GetUnderlyingType(type);
        if (nullable != null)
            return s_random.Next(3) == 0 ? null : Make(nullable, depth, ancestors);
        if (type.IsArray)
        {
            if (s_random.Next(5) == 0)
                return null;
            int count = s_random.Next(depth > 2 ? 2 : 4);
            Array array = Array.CreateInstance(type.GetElementType(), count);
            for (int i = 0; i < count; i++)
                array.SetValue(Make(type.GetElementType(), depth + 1, ancestors), i);
            return array;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (s_random.Next(5) == 0)
                return null;
            var list = (IList)Activator.CreateInstance(type);
            int count = s_random.Next(depth > 2 ? 2 : 4);
            for (int i = 0; i < count; i++)
                list.Add(Make(type.GetGenericArguments()[0], depth + 1, ancestors));
            return list;
        }
        if (!type.IsValueType)
        {
            if (depth > 0 && s_random.Next(depth > 3 ? 1 : 4) == 0)
                return null;
            // Now and then a cycle back to an object above: a circular reference.
            if (s_bad && ancestors.Count > 0 && s_random.Next(40) == 0)
            {
                object above = ancestors[s_random.Next(ancestors.Count)];
                if (type.IsInstanceOfType(above))
                    return above;
            }
            // Now and then a derived object where the member's type is the base.
            if (type == typeof(NetTypes.Base) && s_bad && s_random.Next(6) == 0)
                type = typeof(NetTypes.Derived);
        }
        if (type.IsAbstract)
        {
            Type[] concrete = type.Assembly.GetTypes().Where(t => !t.IsAbstract && type.IsAssignableFrom(t)).OrderBy(t => t.Name).ToArray();
            type = concrete[s_random.Next(concrete.Length)];
        }
        object o = Activator.CreateInstance(type);
        ancestors.Add(o);
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (s_random.Next(8) == 0)
                continue;
            field.SetValue(o, Make(field.FieldType, depth + 1, ancestors));
        }
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (s_random.Next(8) == 0)
                continue;
            if (property.CanWrite)
                property.SetValue(o, Make(property.PropertyType, depth + 1, ancestors));
            else if (property.GetValue(o) is IList list && s_random.Next(2) == 0)
                list.Add(Make(property.PropertyType.GetGenericArguments()[0], depth + 1, ancestors));
        }
        ancestors.RemoveAt(ancestors.Count - 1);
        return o;
    }

    static Type ZeroType(Type net)
    {
        if (net.IsArray)
            return ZeroType(net.GetElementType()).MakeArrayType();
        if (net.IsGenericType && !net.IsGenericTypeDefinition)
            return ZeroType(net.GetGenericTypeDefinition()).MakeGenericType(net.GetGenericArguments().Select(ZeroType).ToArray());
        if (net.Namespace == "NetTypes")
            return typeof(ZeroTypes.Roots).Assembly.GetType("ZeroTypes." + net.FullName.Substring("NetTypes.".Length));
        return net;
    }

    // The same graph in ZeroTypes.
    static object ToZero(object net, Dictionary<object, object> done)
    {
        if (net == null)
            return null;
        Type type = net.GetType();
        if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal))
            return net;
        if (type.IsEnum)
            return Enum.ToObject(ZeroType(type), Convert.ToInt64(net));
        if (!type.IsValueType && done.TryGetValue(net, out object existing))
            return existing;
        Type zeroType = ZeroType(type);
        if (type.IsArray)
        {
            var array = (Array)net;
            Array copy = Array.CreateInstance(zeroType.GetElementType(), array.Length);
            done[net] = copy;
            for (int i = 0; i < array.Length; i++)
                copy.SetValue(ToZero(array.GetValue(i), done), i);
            return copy;
        }
        if (net is IList list)
        {
            var copy = (IList)Activator.CreateInstance(zeroType);
            done[net] = copy;
            foreach (object item in list)
                copy.Add(ToZero(item, done));
            return copy;
        }
        object o = Activator.CreateInstance(zeroType);
        if (!type.IsValueType)
            done[net] = o;
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            zeroType.GetField(field.Name).SetValue(o, ToZero(field.GetValue(net), done));
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            PropertyInfo target = zeroType.GetProperty(property.Name);
            if (property.CanWrite)
                target.SetValue(o, ToZero(property.GetValue(net), done));
            else if (property.GetValue(net) is IList items)
            {
                var into = (IList)target.GetValue(o);
                foreach (object item in items)
                    into.Add(ToZero(item, done));
            }
        }
        return o;
    }

    // Everything in an object graph, member by member.
    static string Dump(object o)
    {
        var text = new StringBuilder();
        Dump(o, text, 0);
        return text.ToString();
    }

    static void Dump(object o, StringBuilder text, int depth)
    {
        if (depth > 30)
        {
            text.Append("...");
            return;
        }
        switch (o)
        {
            case null: text.Append("null"); return;
            case string s: text.Append('"').Append(Show(s)).Append('"'); return;
            case float f: text.Append(f.ToString("R", CultureInfo.InvariantCulture)).Append('f'); if (f == 0 && float.IsNegative(f)) text.Append('-'); return;
            case double d: text.Append(d.ToString("R", CultureInfo.InvariantCulture)); if (d == 0 && double.IsNegative(d)) text.Append('-'); return;
            case decimal m: text.Append(m.ToString(CultureInfo.InvariantCulture)).Append('m'); return;
            case char c: text.Append("'\\u").Append(((int)c).ToString("X4")).Append('\''); return;
            case bool b: text.Append(b ? "true" : "false"); return;
            case IFormattable when o.GetType().IsPrimitive: text.Append(Convert.ToString(o, CultureInfo.InvariantCulture)).Append(':').Append(o.GetType().Name); return;
            case Enum: text.Append(o.GetType().Name).Append('(').Append(Convert.ToInt64(o)).Append(')'); return;
            case IList list:
                text.Append(o.GetType().IsArray ? "[" : "List[");
                foreach (object item in list)
                {
                    Dump(item, text, depth + 1);
                    text.Append(", ");
                }
                text.Append(']');
                return;
        }
        Type type = o.GetType();
        text.Append(type.Name).Append('{');
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name))
        {
            text.Append(field.Name).Append('=');
            Dump(field.GetValue(o), text, depth + 1);
            text.Append(' ');
        }
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name))
        {
            text.Append(property.Name).Append('=');
            Dump(property.GetValue(o), text, depth + 1);
            text.Append(' ');
        }
        text.Append('}');
    }
}
