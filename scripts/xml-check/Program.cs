// Compares lib/'s XmlWriter and XmlReader (built here in namespace ZeroXml)
// with .NET's System.Xml. The writer: random sequences of writer calls,
// right and wrong, with random settings; the text written and each
// exception's type and message must match. The reader: random documents,
// well-formed and broken, in UTF-8, UTF-16 and others, with and without a
// BOM, read with random settings and random calls between the reads; every
// property after each call, each result and each exception must match.
//
// Usage: dotnet run -- [iterations] [seed]

using System;
using System.Collections.Generic;
using System.Text;
using Net = System.Xml;
using Zero = ZeroXml;

static class Program
{
    static Random s_random = new Random(1);
    static int s_failures;
    static int s_checks;
    static int s_seed;
    static bool s_verbose;
    static int s_readerSteps, s_readerEof, s_readerErrors, s_readerDocs;

    static int Main(string[] args)
    {
        int iterations = args.Length > 0 ? int.Parse(args[0]) : 20000;
        int seed = args.Length > 1 ? int.Parse(args[1]) : 12345;
        s_random = new Random(seed);
        s_seed = seed;
        // XML_ONLY=n checks only the reader's document n, printing each step
        string only = Environment.GetEnvironmentVariable("XML_ONLY");
        if (only != null)
        {
            s_verbose = true;
            CheckReader(int.Parse(only));
            Console.WriteLine($"{s_checks} checks, {s_failures} failures");
            return s_failures == 0 ? 0 : 1;
        }
        // XML_PARTS=writer,reader,linq,dom,serializer runs only those checks (default: all).
        string parts = Environment.GetEnvironmentVariable("XML_PARTS") ?? "writer,reader,linq,dom,serializer";
        if (parts.Contains("writer"))
            for (int i = 0; i < iterations && s_failures < 30; i++)
                CheckWriter(i);
        if (parts.Contains("reader"))
            for (int i = 0; i < iterations && s_failures < 30; i++)
                CheckReader(i);
        // XLINQ_ONLY=n prints the two traces of the LINQ to XML check's run n.
        string linqOnly = Environment.GetEnvironmentVariable("XLINQ_ONLY");
        if (parts.Contains("linq"))
            for (int i = 0; i < iterations && s_failures < 30; i++)
            {
                if (linqOnly != null && i != int.Parse(linqOnly))
                    continue;
                CheckLinq(i, linqOnly != null);
            }
        // XDOM_ONLY=n prints the two traces of the DOM check's run n.
        string domOnly = Environment.GetEnvironmentVariable("XDOM_ONLY");
        if (parts.Contains("dom"))
            for (int i = 0; i < iterations && s_failures < 30; i++)
            {
                if (domOnly != null && i != int.Parse(domOnly))
                    continue;
                CheckDom(i, domOnly != null);
            }
        if (parts.Contains("reader"))
            Console.WriteLine($"reader: {s_readerDocs} documents, {s_readerSteps} calls, {s_readerEof} read to the end, {s_readerErrors} ended in an exception");
        if (parts.Contains("serializer") && s_failures < 30)
        {
            (int checks, int failures) = SerializerCheck.Run(iterations, seed);
            s_checks += checks;
            s_failures += failures;
        }
        Console.WriteLine($"{s_checks} checks, {s_failures} failures");
        return s_failures == 0 ? 0 : 1;
    }

    // ---- LINQ to XML ----

    static void CheckLinq(int iteration, bool print)
    {
        int seed = s_seed * 7919 + iteration;
        string a = LinqCheckNet.Run(seed);
        string b = LinqCheckZero.Run(seed);
        if (print)
            Console.WriteLine(".NET:\n" + a + "\nzero:\n" + b);
        string[] la = a.Split('\n'), lb = b.Split('\n');
        s_checks += la.Length;
        for (int i = 0; i < Math.Max(la.Length, lb.Length); i++)
        {
            string x = i < la.Length ? la[i] : "(end)", y = i < lb.Length ? lb[i] : "(end)";
            if (x != y)
            {
                Fail($"linq #{iteration} step {i}:\n  .NET {x}\n  zero {y}" + (i > 0 ? $"\n  before: {la[0]}" : ""));
                return;
            }
        }
    }

    // ---- DOM ----

    static void CheckDom(int iteration, bool print)
    {
        int seed = s_seed * 7907 + iteration;
        string a = DomCheckNet.Run(seed);
        string b = DomCheckZero.Run(seed);
        // XDOM_DUMP=file appends the traces to that file (to see what the check covers)
        string dump = Environment.GetEnvironmentVariable("XDOM_DUMP");
        if (dump != null)
            System.IO.File.AppendAllText(dump, a);
        if (print)
            Console.WriteLine(".NET:\n" + a + "\nzero:\n" + b);
        string[] la = a.Split('\n'), lb = b.Split('\n');
        s_checks += la.Length;
        for (int i = 0; i < Math.Max(la.Length, lb.Length); i++)
        {
            string x = i < la.Length ? la[i] : "(end)", y = i < lb.Length ? lb[i] : "(end)";
            if (x != y)
            {
                Fail($"dom #{iteration} step {i}:\n  .NET {x}\n  zero {y}" + (i > 0 ? $"\n  before: {la[0]}" : ""));
                return;
            }
        }
    }

    static string Show(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s)
            b.Append(c >= 0x20 && c < 0x7F ? c.ToString() : $"\\u{(int)c:X4}");
        return b.ToString();
    }

    static string Outcome(Action action)
    {
        try
        {
            action();
            return "ok";
        }
        catch (Exception e)
        {
            return e.GetType().Name + ": " + e.Message;
        }
    }

    // ---- random input ----

    static T Pick<T>(params T[] items) => items[s_random.Next(items.Length)];

    static string RandomName()
    {
        switch (s_random.Next(14))
        {
            case 0: return Pick("", null, "1a", "a b", "a:b", ":a", "a:", "-x", "\u00E9", "x.y-z_1", "xmlns", "xml", "XML");
            default: return Pick("a", "b", "c", "item", "root", "x");
        }
    }

    static string RandomPrefix() => s_random.Next(3) switch
    {
        0 => null,
        1 => Pick("", "p", "q", "xml", "xmlns", "1p"),
        _ => Pick("p", "q"),
    };

    static string RandomNs() => s_random.Next(3) switch
    {
        0 => null,
        1 => Pick("", "urn:a", "urn:b", "http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/"),
        _ => Pick("urn:a", "urn:b"),
    };

    static string RandomText()
    {
        int length = s_random.Next(4) == 0 ? 0 : s_random.Next(8);
        var b = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            switch (s_random.Next(12))
            {
                case 0: b.Append(Pick('&', '<', '>', '"', '\'')); break;
                case 1: b.Append(Pick('\n', '\r', '\t')); break;
                case 2: b.Append(Pick("\r\n", "]]>", "--", "?>", "-")); break;
                case 3: b.Append((char)s_random.Next(0x20)); break;
                case 4: b.Append(Pick('\uD800', '\uDC00', '\uFFFE', '\uFFFF', '\u0085', '\u2028', '\u00E9', '\u00A0')); break;
                case 5: b.Append("😀"); break;
                default: b.Append((char)s_random.Next('a', 'z' + 1)); break;
            }
        }
        if (s_random.Next(20) == 0) return null;
        return b.ToString();
    }

    // ---- the writer ----

    static void CheckWriter(int iteration)
    {
        var net = new Net.XmlWriterSettings();
        var zero = new Zero.XmlWriterSettings();
        string settings = "";
        void Set(string name, Action a, Action b) { a(); b(); settings += name + " "; }
        if (s_random.Next(2) == 0) Set("indent", () => net.Indent = true, () => zero.Indent = true);
        if (s_random.Next(4) == 0) Set("attrlines", () => net.NewLineOnAttributes = true, () => zero.NewLineOnAttributes = true);
        if (s_random.Next(3) == 0) Set("nodecl", () => net.OmitXmlDeclaration = true, () => zero.OmitXmlDeclaration = true);
        int level = s_random.Next(3);
        Set("level" + level, () => net.ConformanceLevel = (Net.ConformanceLevel)level, () => zero.ConformanceLevel = (Zero.ConformanceLevel)level);
        int newLines = s_random.Next(3);
        Set("newlines" + newLines, () => net.NewLineHandling = (Net.NewLineHandling)newLines, () => zero.NewLineHandling = (Zero.NewLineHandling)newLines);
        string nl = Pick("\n", "\r\n", "\n");
        Set("nl" + (nl.Length), () => net.NewLineChars = nl, () => zero.NewLineChars = nl);
        string ind = Pick("  ", "\t", " ");
        Set("ind" + Show(ind), () => net.IndentChars = ind, () => zero.IndentChars = ind);
        if (s_random.Next(6) == 0) Set("nocheck", () => net.CheckCharacters = false, () => zero.CheckCharacters = false);
        if (s_random.Next(6) == 0) Set("noend", () => net.WriteEndDocumentOnClose = false, () => zero.WriteEndDocumentOnClose = false);

        var netText = new StringBuilder();
        var zeroText = new StringBuilder();
        // Where the text goes: a StringBuilder mostly; a StringWriter; a
        // MemoryStream in UTF-8 with and without a BOM, or UTF-16.
        int output = s_random.Next(10);
        var netStream = new System.IO.MemoryStream();
        var zeroStream = new System.IO.MemoryStream();
        var netWriter = new System.IO.StringWriter(netText);
        var zeroWriter = new System.IO.StringWriter(zeroText);
        Net.XmlWriter a = null;
        Zero.XmlWriter b = null;
        string ea = Outcome(() =>
        {
            switch (output)
            {
                case 0: case 1: { Encoding e = output == 0 ? Encoding.UTF8 : new UTF8Encoding(false); net.Encoding = e; a = Net.XmlWriter.Create(netStream, net); break; }
                case 2: net.Encoding = Encoding.Unicode; a = Net.XmlWriter.Create(netStream, net); break;
                case 3: a = Net.XmlWriter.Create(netWriter, net); break;
                default: a = Net.XmlWriter.Create(netText, net); break;
            }
        });
        string eb = Outcome(() =>
        {
            switch (output)
            {
                case 0: case 1: { Encoding e = output == 0 ? Encoding.UTF8 : new UTF8Encoding(false); zero.Encoding = e; b = Zero.XmlWriter.Create(zeroStream, zero); break; }
                case 2: zero.Encoding = Encoding.Unicode; b = Zero.XmlWriter.Create(zeroStream, zero); break;
                case 3: b = Zero.XmlWriter.Create(zeroWriter, zero); break;
                default: b = Zero.XmlWriter.Create(zeroText, zero); break;
            }
        });
        settings += "output" + output + " ";
        s_checks++;
        if (ea != eb)
        {
            Fail($"writer #{iteration}: {settings} create\n  .NET {ea}\n  zero {eb}");
            return;
        }
        if (ea != "ok")
            return;
        var calls = new StringBuilder();
        int steps = s_random.Next(1, 20);
        for (int step = 0; step < steps; step++)
        {
            (string call, Action<Net.XmlWriter> onNet, Action<Zero.XmlWriter> onZero) = RandomCall();
            calls.Append(call).Append("; ");
            string ra = Outcome(() => onNet(a));
            string rb = Outcome(() => onZero(b));
            s_checks++;
            if (ra != rb)
            {
                Fail($"writer #{iteration}: {settings}\n  {calls}\n  .NET {ra}\n  zero {rb}");
                return;
            }
            if (ra != "ok")
                return;
            string sa = a.WriteState.ToString(), sb = ((int)b.WriteState).ToString();
            string la = $"{(int)a.XmlSpace} {a.XmlLang ?? "null"}", lb = $"{(int)b.XmlSpace} {b.XmlLang ?? "null"}";
            if (la != lb)
            {
                Fail($"writer #{iteration}: {settings}\n  {calls}\n  space/lang .NET {la} / zero {lb}");
                return;
            }
            if ((int)a.WriteState != (int)b.WriteState)
            {
                Fail($"writer #{iteration}: {settings}\n  {calls}\n  state .NET {sa} / zero {(Net.WriteState)(int)b.WriteState}");
                return;
            }
        }
        string ca = Outcome(() => a.Dispose());
        string cb = Outcome(() => b.Dispose());
        s_checks++;
        string ta = output <= 2 ? Convert.ToHexString(netStream.ToArray()) : netText.ToString();
        string tb = output <= 2 ? Convert.ToHexString(zeroStream.ToArray()) : zeroText.ToString();
        if (ca != cb || ta != tb)
            Fail($"writer #{iteration}: {settings}\n  {calls}\n  .NET {ca} {Show(ta)}\n  zero {cb} {Show(tb)}");
    }

    static (string, Action<Net.XmlWriter>, Action<Zero.XmlWriter>) RandomCall()
    {
        string name = RandomName(), prefix = RandomPrefix(), ns = RandomNs(), text = RandomText();
        switch (s_random.Next(38))
        {
            case 22: { string e = Pick("amp", "lt", "foo", "", "1x", null); return ($"EntityRef({e ?? "null"})", w => w.WriteEntityRef(e), w => w.WriteEntityRef(e)); }
            case 23: { char c = Pick('A', '\u00E9', '\u0001', '\uD800', '\uFFFE', '<', '\n'); return ($"CharEntity({Show(c.ToString())})", w => w.WriteCharEntity(c), w => w.WriteCharEntity(c)); }
            case 24: { int v = s_random.Next(-5, 5); return ($"Value({v})", w => w.WriteValue(v), w => w.WriteValue(v)); }
            case 25: { double d = Pick(0.1, -0.0, double.PositiveInfinity, double.NaN, 1e21, 3.0); return ($"Value({d})", w => w.WriteValue(d), w => w.WriteValue(d)); }
            case 26: { bool v = s_random.Next(2) == 0; return ($"Value({v})", w => w.WriteValue(v), w => w.WriteValue(v)); }
            case 27: return ($"ValueString({Show(text ?? "null")})", w => w.WriteValue(text), w => w.WriteValue(text));
            case 28: return ($"QualifiedName({name ?? "null"},{ns ?? "null"})", w => w.WriteQualifiedName(name, ns), w => w.WriteQualifiedName(name, ns));
            case 29: return ($"LookupPrefix({ns ?? "null"})", w => { string p = w.LookupPrefix(ns); if (p != null) w.WriteComment("prefix " + p); }, w => { string p = w.LookupPrefix(ns); if (p != null) w.WriteComment("prefix " + p); });
            case 30: { string p = Pick("p", "q", "xml", "xmlns", ""); string v = Pick("urn:a", "urn:b", "", "http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/"); return ($"Xmlns({p},{v})", w => w.WriteAttributeString("xmlns", p, null, v), w => w.WriteAttributeString("xmlns", p, null, v)); }
            case 31: { string v = Pick("urn:a", "urn:b", "", "urn:c"); return ($"DefaultXmlns({v})", w => w.WriteAttributeString("xmlns", v), w => w.WriteAttributeString("xmlns", v)); }
            case 32: { string v = Pick("en", " preserve ", "default", "bogus", ""); string n = Pick("lang", "space"); return ($"Xml{n}({Show(v)})", w => w.WriteAttributeString("xml", n, null, v), w => w.WriteAttributeString("xml", n, null, v)); }
            case 33: { string n = Pick("html", "a:b", "1x", "", null); string pub = Pick(null, "-//W3C//DTD", "bad\u00E9"); string sys = Pick(null, "x.dtd", "a\u0001"); string sub = Pick(null, "<!ENTITY e 'x'>", ""); return ($"DocType({n ?? "null"},{pub ?? "null"},{sys ?? "null"},{sub ?? "null"})", w => w.WriteDocType(n, pub, sys, sub), w => w.WriteDocType(n, pub, sys, sub)); }
            case 34: { byte[] bytes = new byte[s_random.Next(5)]; s_random.NextBytes(bytes); return ($"Base64({Convert.ToHexString(bytes)})", w => w.WriteBase64(bytes, 0, bytes.Length), w => w.WriteBase64(bytes, 0, bytes.Length)); }
            case 35: { string n = Pick("a:b", "x", "a b", ":", "-a"); return ($"Name({n})", w => w.WriteName(n), w => w.WriteName(n)); }
            case 36: { char lo = Pick('\uDE00', 'a'); char hi = Pick('\uD83D', 'b'); return ($"SurrogateCharEntity", w => w.WriteSurrogateCharEntity(lo, hi), w => w.WriteSurrogateCharEntity(lo, hi)); }
            case 37: { string t = text ?? ""; return ($"Chars({Show(t)})", w => w.WriteChars(t.ToCharArray(), 0, t.Length), w => w.WriteChars(t.ToCharArray(), 0, t.Length)); }
            case 0: return ("StartDocument", w => w.WriteStartDocument(), w => w.WriteStartDocument());
            case 1: { bool sa = s_random.Next(2) == 0; return ($"StartDocument({sa})", w => w.WriteStartDocument(sa), w => w.WriteStartDocument(sa)); }
            case 2: return ("EndDocument", w => w.WriteEndDocument(), w => w.WriteEndDocument());
            case 3: case 4: case 5:
                return ($"StartElement({prefix ?? "null"},{name ?? "null"},{ns ?? "null"})", w => w.WriteStartElement(prefix, name, ns), w => w.WriteStartElement(prefix, name, ns));
            case 6: case 7:
                return ($"StartElement({name ?? "null"})", w => w.WriteStartElement(name), w => w.WriteStartElement(name));
            case 8: case 9: return ("EndElement", w => w.WriteEndElement(), w => w.WriteEndElement());
            case 10: return ("FullEndElement", w => w.WriteFullEndElement(), w => w.WriteFullEndElement());
            case 11: case 12:
                return ($"Attribute({prefix ?? "null"},{name ?? "null"},{ns ?? "null"},{Show(text ?? "null")})", w => w.WriteAttributeString(prefix, name, ns, text), w => w.WriteAttributeString(prefix, name, ns, text));
            case 13: return ($"Attribute({name ?? "null"},{Show(text ?? "null")})", w => w.WriteAttributeString(name, text), w => w.WriteAttributeString(name, text));
            case 14: case 15: return ($"String({Show(text ?? "null")})", w => w.WriteString(text), w => w.WriteString(text));
            case 16: return ($"CData({Show(text ?? "null")})", w => w.WriteCData(text), w => w.WriteCData(text));
            case 17: return ($"Comment({Show(text ?? "null")})", w => w.WriteComment(text), w => w.WriteComment(text));
            case 18: return ($"PI({name ?? "null"},{Show(text ?? "null")})", w => w.WriteProcessingInstruction(name, text), w => w.WriteProcessingInstruction(name, text));
            case 19: { string ws = Pick(" ", "\n", "\t ", "x", ""); return ($"Whitespace({Show(ws)})", w => w.WriteWhitespace(ws), w => w.WriteWhitespace(ws)); }
            case 20: return ($"ElementString({name ?? "null"},{Show(text ?? "null")})", w => w.WriteElementString(name, text), w => w.WriteElementString(name, text));
            default: return ($"Raw({Show(text ?? "null")})", w => w.WriteRaw(text), w => w.WriteRaw(text));
        }
    }

    // ---- the reader ----

    // Whether the document being made may have mistakes in it.
    static bool s_broken;
    // The encoding the declaration names, matching the bytes (null: none fits).
    static string s_declEncoding;

    // Mostly false; in a broken document, true now and then.
    static bool Mistake() => s_broken && s_random.Next(12) == 0;

    static string RandomReaderName() => s_random.Next(10) switch
    {
        0 when s_big && s_random.Next(3) == 0 => new string('n', s_random.Next(1, 5000)),
        0 when Mistake() => Pick(":a", "1a", "a:b:c", "-x", "a:", "xx:y"),
        0 => Pick("p:a", "q:b", "\u00E9l", "_x", "a.b-c", "A1"),
        1 => Pick("p:item", "item"),
        _ => Pick("a", "b", "c", "item", "root", "x"),
    };

    // Whether the document being made is a big one: past the reader's buffers.
    static bool s_big;

    static string RandomReaderText(bool inAttribute)
    {
        int length = s_random.Next(4) == 0 ? 0 : s_big && s_random.Next(4) == 0 ? s_random.Next(6000) : s_random.Next(10);
        var b = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            switch (s_random.Next(20))
            {
                case 0: b.Append(Pick("&amp;", "&lt;", "&gt;", "&quot;", "&apos;")); break;
                case 1: b.Append(Pick("&#65;", "&#x41;", "&#xE9;", "&#x1F600;", "&#9;", "&#10;", "&#x20;", "&#13;")); break;
                case 2: if (Mistake()) b.Append(Pick("&foo;", "&amp", "& ", "&1x;", "&;", "&#0;", "&#xD800;", "&#99999999999;", "&#x;", "&#12a;", "&#xFFFE;")); break;
                case 3: b.Append(Pick('\n', '\r', '\t', ' ')); break;
                case 4: b.Append(Pick("\r\n", "  ", "\n\n")); break;
                case 5: b.Append(Mistake() ? "]]>" : Pick("--", "?>", "'", "\"", ">")); break;
                case 6: if (Mistake()) b.Append(Pick('\u0001', '\uFFFE', '\uD800', '\uDC00', '<')); break;
                case 7: b.Append(Pick('\u00E9', '\u20AC', '\u00A0', '\u0085', '\u2028')); break;
                case 8: b.Append("😀"); break;
                case 9: b.Append(Pick("1", "-2", " 3 ", "4.5", "true", "0", "1e3", "INF", "99999999999", "-0")); break;
                default: b.Append((char)s_random.Next('a', 'z' + 1)); break;
            }
        }
        return b.ToString();
    }

    static string RandomXmlDeclaration()
    {
        var b = new StringBuilder("<?xml");
        if (!Mistake()) b.Append(Pick(" version=\"1.0\"", " version='1.0'", " version = \"1.0\"", " version=\"1.0\""));
        else b.Append(Pick("", " version=\"2.0\"", " version=\"1.0", " version=\"1.1\""));
        if (s_random.Next(3) == 0 && (s_declEncoding != null || s_broken))
            b.Append(" encoding=\"" + (Mistake() || s_declEncoding == null ? Pick("bogus", "", "windows-1252", "utf-32", "utf-8", "UTF-8", "utf-16", "UTF-16", "iso-8859-1", "us-ascii", "ucs-4", "utf-16BE") : s_declEncoding) + "\"");
        if (s_random.Next(4) == 0) b.Append(" standalone=" + (Mistake() ? "\"maybe\"" : Pick("\"yes\"", "'no'")));
        if (Mistake()) b.Append(Pick(" foo=\"1\"", "x", " encoding=\"utf-8\""));
        b.Append(Mistake() ? ">" : Pick("?>", "?>", " ?>"));
        return b.ToString();
    }

    static string CommentText()
    {
        string c = RandomReaderText(false);
        while (c.Contains("--")) c = c.Replace("--", "-");
        return c.EndsWith("-") && !Mistake() ? c + "x" : c;
    }

    static void RandomMisc(StringBuilder b)
    {
        int n = s_random.Next(3);
        for (int i = 0; i < n; i++)
        {
            switch (s_random.Next(4))
            {
                case 0: b.Append("<!--" + CommentText() + "-->"); break;
                case 1: b.Append("<?" + (Mistake() ? Pick("XmL", "xml") : Pick("pi", "target", "xml-stylesheet")) + Pick("", " ", " data ", " a=\"b\"") + "?>"); break;
                default: b.Append(Pick("\n", " ", "\r\n", "\t")); break;
            }
        }
    }

    static void RandomElement(StringBuilder b, int depth)
    {
        string name = RandomReaderName();
        b.Append('<').Append(name);
        var used = new HashSet<string>();
        if (depth == 0 && !s_broken)
        {
            b.Append(" xmlns:p=\"urn:a\" xmlns:q='urn:b'");
            used.Add("xmlns:p");
            used.Add("xmlns:q");
        }
        int attributes = s_random.Next(4);
        for (int i = 0; i < attributes; i++)
        {
            string an = s_random.Next(5) switch
            {
                0 when Mistake() => Pick("xmlns:xml", "xmlns:xmlns", "xmlns:", "zz:w", "xml:other"),
                0 => Pick("xmlns", "xmlns:p", "xmlns:q"),
                1 => Pick("xml:space", "xml:lang"),
                2 => Pick("p:x", "q:y", "xmlns:p"),
                _ => Pick("id", "a", "b", "n"),
            };
            string value = an.StartsWith("xmlns") ? (Mistake() ? Pick("", "http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/") : Pick("urn:a", "urn:b"))
                : an == "xml:space" ? (Mistake() ? "bogus" : Pick("preserve", "default", " preserve "))
                : an == "xml:lang" ? Pick("en", "tr", "")
                : RandomReaderText(true);
            if (!used.Add(an) && !Mistake())
                continue;
            char quote = s_random.Next(4) == 0 ? '\'' : '"';
            b.Append(Mistake() ? "" : Pick(" ", " ", "\n", "  ")).Append(an).Append(Pick("=", "=", " = ")).Append(quote).Append(value.Replace(quote.ToString(), "")).Append(quote);
        }
        b.Append(Pick("", "", " ", "\n"));
        if (depth > 3 || s_random.Next(5) == 0)
        {
            b.Append("/>");
            return;
        }
        b.Append('>');
        int children = s_big && depth < 2 ? s_random.Next(60) : s_random.Next(5);
        for (int i = 0; i < children; i++)
        {
            switch (s_random.Next(9))
            {
                case 0: case 1: RandomElement(b, depth + 1); break;
                case 2: b.Append("<![CDATA[" + RandomReaderText(false).Replace("]]>", "]]") + "]]>"); break;
                case 3: b.Append("<!--" + CommentText() + "-->"); break;
                case 4: b.Append("<?" + (Mistake() ? "xml" : Pick("pi", "t")) + Pick("", " x", " ?") + "?>"); break;
                case 5: b.Append(Pick(" ", "\n  ", "\r\n", "\t")); break;
                default: b.Append(RandomReaderText(false).Replace("<", "")); break;
            }
        }
        b.Append("</").Append(Mistake() ? RandomReaderName() : name).Append(Pick(">", ">", " >", "\n>"));
    }

    static string RandomDocument(int level)
    {
        s_broken = s_random.Next(3) == 0;
        s_big = s_random.Next(8) == 0;
        var b = new StringBuilder();
        if (Mistake()) b.Append(Pick(" ", "\n"));
        if (s_random.Next(3) != 0) b.Append(RandomXmlDeclaration());
        RandomMisc(b);
        if (s_random.Next(s_broken ? 6 : 30) == 0) b.Append(Pick("<!DOCTYPE root>", "<!DOCTYPE root [<!ELEMENT root ANY><!ENTITY foo 'x'>]>", "<!DOCTYPE root SYSTEM \"x.dtd\">", "<!DOCTYPE root PUBLIC \"-//x\" \"y\">", "<!DOCTYPE>"));
        RandomMisc(b);
        int roots = level == 1 && s_random.Next(2) == 0 ? s_random.Next(4) : 1;
        if (Mistake()) roots = s_random.Next(3);
        for (int i = 0; i < roots; i++)
        {
            if ((level == 1 || Mistake()) && s_random.Next(3) == 0) b.Append(RandomReaderText(false).Replace("<", ""));
            RandomElement(b, 0);
        }
        RandomMisc(b);
        string text = b.ToString();
        // break some documents
        int mutations = s_broken && s_random.Next(2) == 0 ? s_random.Next(1, 3) : 0;
        for (int m = 0; m < mutations && text.Length > 0; m++)
        {
            int at = s_random.Next(text.Length);
            switch (s_random.Next(3))
            {
                case 0: text = text.Remove(at, 1); break;
                case 1: text = text.Insert(at, Pick("<", ">", "&", ";", "\"", "'", "=", "/", " ", "!", "?", "-", "]", "x", "\u0001", "\uD800", ":")); break;
                default: text = text.Substring(0, at); break;
            }
        }
        return text;
    }

    // The input as bytes (and what it is), or null for a TextReader.
    static byte[] Encode(string text, int how, out string what)
    {
        byte[] Bytes(Encoding e) => e.GetBytes(text);
        byte[] Join(byte[] a, byte[] b) { var r = new byte[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }
        switch (how)
        {
            case 1: what = "utf8"; return Bytes(new UTF8Encoding(false));
            case 2: what = "utf8bom"; return Join(new byte[] { 0xEF, 0xBB, 0xBF }, Bytes(new UTF8Encoding(false)));
            case 3: what = "utf16le-bom"; return Join(new byte[] { 0xFF, 0xFE }, Bytes(new UnicodeEncoding(false, false)));
            case 4: what = "utf16be-bom"; return Join(new byte[] { 0xFE, 0xFF }, Bytes(new UnicodeEncoding(true, false)));
            case 5: what = "utf16le"; return Bytes(new UnicodeEncoding(false, false));
            case 6: what = "utf16be"; return Bytes(new UnicodeEncoding(true, false));
            case 7: what = "utf32le-bom"; return Join(new byte[] { 0xFF, 0xFE, 0, 0 }, Bytes(new UTF32Encoding(false, false)));
            case 8: what = "latin1"; return Bytes(Encoding.Latin1);
            case 9:
            {
                what = "utf8-broken";
                byte[] bytes = Bytes(new UTF8Encoding(false));
                if (bytes.Length > 0)
                {
                    int at = s_random.Next(bytes.Length);
                    bytes[at] = Pick<byte>(0xFF, 0xC0, 0x80, 0xE2, 0xED, 0xF4, 0xF8);
                }
                return bytes;
            }
            default: what = "text"; return null;
        }
    }

    // Gives at most a few bytes or chars per call, as pipes and sockets may.
    sealed class TrickleStream : System.IO.MemoryStream
    {
        readonly Random _random;
        public TrickleStream(byte[] bytes, int seed) : base(bytes) { _random = new Random(seed); }
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, _random.Next(1, 8)));
        public override int Read(Span<byte> buffer) => base.Read(buffer.Slice(0, Math.Min(buffer.Length, _random.Next(1, 8))));
    }

    sealed class TrickleReader : System.IO.StringReader
    {
        readonly Random _random;
        public TrickleReader(string s, int seed) : base(s) { _random = new Random(seed); }
        public override int Read(char[] buffer, int index, int count) => base.Read(buffer, index, Math.Min(count, _random.Next(1, 8)));
        public override int Read(Span<char> buffer) => base.Read(buffer.Slice(0, Math.Min(buffer.Length, _random.Next(1, 8))));
    }

    // The reader's buffer positions, read by reflection (debugging only).
    static string Inside(object reader)
    {
        try
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            object ps = reader.GetType().GetField("_ps", flags).GetValue(reader);
            string F(string n) { var f = ps.GetType().GetField(n, flags | System.Reflection.BindingFlags.Public); object v = f?.GetValue(ps); return v is Array arr ? arr.Length.ToString() : v?.ToString() ?? "null"; }
            return $"chars {F("chars")} pos {F("charPos")} used {F("charsUsed")} bytes {F("bytePos")}/{F("bytesUsed")} line {F("lineNo")} start {F("lineStartPos")} eof {F("isEof")}";
        }
        catch (Exception e) { return e.GetType().Name; }
    }

    static string Str(string s) => s == null ? "null" : "'" + Show(s) + "'";

    static string State(Net.XmlReader r)
    {
        var li = (System.Xml.IXmlLineInfo)r;
        return $"{(int)r.NodeType} {Str(r.Name)} {Str(r.LocalName)} {Str(r.Prefix)} {Str(r.NamespaceURI)} {Str(r.Value)} {r.HasValue} d{r.Depth} {r.IsEmptyElement} a{r.AttributeCount} {r.EOF} rs{(int)r.ReadState} sp{(int)r.XmlSpace} {Str(r.XmlLang)} @{li.LineNumber},{li.LinePosition} {r.HasAttributes}";
    }

    static string State(Zero.XmlReader r)
    {
        var li = (Zero.IXmlLineInfo)r;
        return $"{(int)r.NodeType} {Str(r.Name)} {Str(r.LocalName)} {Str(r.Prefix)} {Str(r.NamespaceURI)} {Str(r.Value)} {r.HasValue} d{r.Depth} {r.IsEmptyElement} a{r.AttributeCount} {r.EOF} rs{(int)r.ReadState} sp{(int)r.XmlSpace} {Str(r.XmlLang)} @{li.LineNumber},{li.LinePosition} {r.HasAttributes}";
    }

    static string Result(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (Exception e)
        {
            return "!" + e.GetType().Name + ": " + e.Message;
        }
    }

    static string D(double d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    static string F(float d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    static string M(decimal d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);

    static void CheckReader(int iteration)
    {
        // each document from a seed of its own, so XML_ONLY can make it again
        s_random = new Random(s_seed * 7919 + iteration);
        int level = s_random.Next(3);
        int how = s_random.Next(12) < 2 ? 0 : s_random.Next(1, 10);
        s_declEncoding = how switch
        {
            0 => Pick("utf-8", "utf-16", "us-ascii"),
            1 or 2 or 9 => Pick("utf-8", "UTF-8"),
            3 or 4 => Pick("utf-16", "UTF-16", "ucs-2"),
            8 => Pick("iso-8859-1", "ISO-8859-1", "latin1"),
            _ => null,
        };
        string text = RandomDocument(level);
        var net = new Net.XmlReaderSettings();
        var zero = new Zero.XmlReaderSettings();
        string settings = "";
        void Set(string name, Action a, Action b) { a(); b(); settings += name + " "; }
        Set("level" + level, () => net.ConformanceLevel = (Net.ConformanceLevel)level, () => zero.ConformanceLevel = (Zero.ConformanceLevel)level);
        if (s_random.Next(3) == 0) Set("nows", () => net.IgnoreWhitespace = true, () => zero.IgnoreWhitespace = true);
        if (s_random.Next(4) == 0) Set("nocomments", () => net.IgnoreComments = true, () => zero.IgnoreComments = true);
        if (s_random.Next(4) == 0) Set("nopis", () => net.IgnoreProcessingInstructions = true, () => zero.IgnoreProcessingInstructions = true);
        if (s_random.Next(6) == 0) Set("nocheck", () => net.CheckCharacters = false, () => zero.CheckCharacters = false);
        if (s_random.Next(3) == 0) Set("dtdignore", () => net.DtdProcessing = Net.DtdProcessing.Ignore, () => zero.DtdProcessing = Zero.DtdProcessing.Ignore);
        if (s_random.Next(5) == 0) { int l = s_random.Next(-2, 5), p = s_random.Next(-2, 5); Set($"offsets{l},{p}", () => { net.LineNumberOffset = l; net.LinePositionOffset = p; }, () => { zero.LineNumberOffset = l; zero.LinePositionOffset = p; }); }
        if (s_random.Next(8) == 0) { long m = Pick(1L, 10L, 40L, 100L, 300L); Set("max" + m, () => net.MaxCharactersInDocument = m, () => zero.MaxCharactersInDocument = m); }
        if (s_random.Next(4) == 0) Set("close", () => net.CloseInput = true, () => zero.CloseInput = true);
        if (s_random.Next(40) == 0)
        {
            string na = Result(() => { net.MaxCharactersInDocument = -1; return "ok"; });
            string nb = Result(() => { zero.MaxCharactersInDocument = -1; return "ok"; });
            s_checks++;
            if (na != nb)
                Fail($"reader settings: MaxCharactersInDocument = -1\n  .NET {na}\n  zero {nb}");
        }

        byte[] bytes = Encode(text, how, out string what);
        if (s_verbose && Environment.GetEnvironmentVariable("XML_SAVE") is string save)
            System.IO.File.WriteAllBytes(save, bytes ?? Encoding.UTF8.GetBytes(text));
        settings += what + " ";
        Net.XmlReader a = null;
        Zero.XmlReader b = null;
        bool trickle = s_random.Next(4) == 0;
        int seed = s_random.Next();
        if (trickle) settings += "trickle ";
        System.IO.Stream StreamOf() => trickle ? new TrickleStream(bytes, seed) : new System.IO.MemoryStream(bytes);
        System.IO.TextReader ReaderOf() => trickle ? new TrickleReader(text, seed) : new System.IO.StringReader(text);
        string ca = Result(() => { a = bytes == null ? Net.XmlReader.Create(ReaderOf(), net) : Net.XmlReader.Create(StreamOf(), net); return "ok"; });
        string cb = Result(() => { b = bytes == null ? Zero.XmlReader.Create(ReaderOf(), zero) : Zero.XmlReader.Create(StreamOf(), zero); return "ok"; });
        s_checks++;
        string doc = text.Length > 600 ? Show(text.Substring(0, 300)) + $"...({text.Length} chars)..." + Show(text.Substring(text.Length - 300)) : Show(text);
        if (ca != cb)
        {
            Fail($"reader #{iteration}: {settings} create\n  {doc}\n  .NET {ca}\n  zero {cb}");
            return;
        }
        if (ca != "ok")
            return;
        var calls = new StringBuilder();
        int errors = 0;
        string lastError = "";
        for (int step = 0; step < (s_big ? 2000 : 200); step++)
        {
            (string call, Func<Net.XmlReader, string> onNet, Func<Zero.XmlReader, string> onZero) = RandomReaderCall();
            calls.Append(call).Append("; ");
            string ra = Result(() => onNet(a));
            string rb = Result(() => onZero(b));
            s_readerSteps++;
            s_checks++;
            if (ra != rb)
            {
                Fail($"reader #{iteration}: {settings}\n  {doc}\n  {calls}\n  .NET {ra}\n  zero {rb}");
                return;
            }
            string sa = Result(() => State(a)), sb = Result(() => State(b));
            if (s_verbose)
                Console.WriteLine($"{call}\n  .NET {ra} | {Inside(a)} | {sa}\n  zero {rb} | {Inside(b)} | {sb}");
            s_checks++;
            if (sa != sb)
            {
                Fail($"reader #{iteration}: {settings}\n  {doc}\n  {calls}\n  .NET {sa}\n  zero {sb}");
                return;
            }
            if (ra.StartsWith("!")) lastError = ra;
            if (ra.StartsWith("!") && (++errors > 12 || a.ReadState == Net.ReadState.Error && errors > 2))
                break;
            if (a.EOF && s_random.Next(3) == 0)
                break;
        }
        s_readerDocs++;
        if (Environment.GetEnvironmentVariable("XML_DEBUG") != null && !s_broken && a.ReadState == Net.ReadState.Error && s_readerErrors < 400)
            Console.WriteLine($"DEBUG {settings} | {lastError}");
        if (a.EOF) s_readerEof++;
        if (a.ReadState == Net.ReadState.Error) s_readerErrors++;
        string da = Result(() => { a.Dispose(); return State(a); });
        string db = Result(() => { b.Dispose(); return State(b); });
        s_checks++;
        if (da != db)
            Fail($"reader #{iteration}: {settings}\n  {doc}\n  {calls}Dispose\n  .NET {da}\n  zero {db}");
    }

    static (string, Func<Net.XmlReader, string>, Func<Zero.XmlReader, string>) RandomReaderCall()
    {
        string name = s_random.Next(4) == 0 ? RandomReaderName() : Pick("a", "b", "item", "id", "p:x", "xmlns", "xml:space");
        string ns = Pick("", "urn:a", "urn:b", null);
        int index = s_random.Next(-1, 4);
        switch (s_random.Next(90))
        {
            case 0: return ("MoveToFirstAttribute", r => r.MoveToFirstAttribute().ToString(), r => r.MoveToFirstAttribute().ToString());
            case 1: return ("MoveToNextAttribute", r => r.MoveToNextAttribute().ToString(), r => r.MoveToNextAttribute().ToString());
            case 2: return ("MoveToElement", r => r.MoveToElement().ToString(), r => r.MoveToElement().ToString());
            case 3: return ($"MoveToAttribute({index})", r => { r.MoveToAttribute(index); return "ok"; }, r => { r.MoveToAttribute(index); return "ok"; });
            case 4: return ($"MoveToAttribute({name})", r => r.MoveToAttribute(name).ToString(), r => r.MoveToAttribute(name).ToString());
            case 5: return ($"MoveToAttribute({name},{ns ?? "null"})", r => r.MoveToAttribute(name, ns).ToString(), r => r.MoveToAttribute(name, ns).ToString());
            case 6: case 7: return ("ReadAttributeValue", r => r.ReadAttributeValue().ToString(), r => r.ReadAttributeValue().ToString());
            case 8: return ($"GetAttribute({name})", r => Str(r.GetAttribute(name)), r => Str(r.GetAttribute(name)));
            case 9: return ($"GetAttribute({index})", r => Str(r.GetAttribute(index)), r => Str(r.GetAttribute(index)));
            case 10: return ($"GetAttribute({name},{ns ?? "null"})", r => Str(r.GetAttribute(name, ns)), r => Str(r.GetAttribute(name, ns)));
            case 11: return ($"this[{name}]", r => Str(r[name]), r => Str(r[name]));
            case 12: return ("ReadElementContentAsString", r => Str(r.ReadElementContentAsString()), r => Str(r.ReadElementContentAsString()));
            case 13: return ("ReadElementContentAsInt", r => r.ReadElementContentAsInt().ToString(), r => r.ReadElementContentAsInt().ToString());
            case 14: return ("ReadElementContentAsLong", r => r.ReadElementContentAsLong().ToString(), r => r.ReadElementContentAsLong().ToString());
            case 15: return ("ReadElementContentAsDouble", r => D(r.ReadElementContentAsDouble()), r => D(r.ReadElementContentAsDouble()));
            case 16: return ("ReadElementContentAsDecimal", r => M(r.ReadElementContentAsDecimal()), r => M(r.ReadElementContentAsDecimal()));
            case 17: return ("ReadElementContentAsBoolean", r => r.ReadElementContentAsBoolean().ToString(), r => r.ReadElementContentAsBoolean().ToString());
            case 18: return ("ReadContentAsString", r => Str(r.ReadContentAsString()), r => Str(r.ReadContentAsString()));
            case 19: return ("ReadContentAsInt", r => r.ReadContentAsInt().ToString(), r => r.ReadContentAsInt().ToString());
            case 20: return ("ReadContentAsDouble", r => D(r.ReadContentAsDouble()), r => D(r.ReadContentAsDouble()));
            case 21: return ("ReadContentAsFloat", r => F(r.ReadContentAsFloat()), r => F(r.ReadContentAsFloat()));
            case 22: return ("ReadContentAsBoolean", r => r.ReadContentAsBoolean().ToString(), r => r.ReadContentAsBoolean().ToString());
            case 23: return ("ReadElementString", r => Str(r.ReadElementString()), r => Str(r.ReadElementString()));
            case 24: return ("ReadInnerXml", r => Str(r.ReadInnerXml()), r => Str(r.ReadInnerXml()));
            case 25: return ("ReadOuterXml", r => Str(r.ReadOuterXml()), r => Str(r.ReadOuterXml()));
            case 26: return ("Skip", r => { r.Skip(); return "ok"; }, r => { r.Skip(); return "ok"; });
            case 27: return ($"ReadToFollowing({name})", r => r.ReadToFollowing(name).ToString(), r => r.ReadToFollowing(name).ToString());
            case 28: return ($"ReadToDescendant({name})", r => r.ReadToDescendant(name).ToString(), r => r.ReadToDescendant(name).ToString());
            case 29: return ($"ReadToNextSibling({name})", r => r.ReadToNextSibling(name).ToString(), r => r.ReadToNextSibling(name).ToString());
            case 30: return ("IsStartElement", r => r.IsStartElement().ToString(), r => r.IsStartElement().ToString());
            case 31: return ($"IsStartElement({name})", r => r.IsStartElement(name).ToString(), r => r.IsStartElement(name).ToString());
            case 32: return ("MoveToContent", r => ((int)r.MoveToContent()).ToString(), r => ((int)r.MoveToContent()).ToString());
            case 33: return ("ReadStartElement", r => { r.ReadStartElement(); return "ok"; }, r => { r.ReadStartElement(); return "ok"; });
            case 34: return ($"ReadStartElement({name})", r => { r.ReadStartElement(name); return "ok"; }, r => { r.ReadStartElement(name); return "ok"; });
            case 35: return ("ReadEndElement", r => { r.ReadEndElement(); return "ok"; }, r => { r.ReadEndElement(); return "ok"; });
            case 36: return ($"LookupNamespace({Pick("p", "q", "", "xml", "xmlns", "zz")})", r => Str(r.LookupNamespace("p")), r => Str(r.LookupNamespace("p")));
            case 37: return ($"ReadToFollowing({name},{ns ?? "null"})", r => r.ReadToFollowing(name, ns ?? "").ToString(), r => r.ReadToFollowing(name, ns ?? "").ToString());
            case 38: return ("ReadElementContentAsString(a,'')", r => Str(r.ReadElementContentAsString("a", "")), r => Str(r.ReadElementContentAsString("a", "")));
            case 39: return ("ReadContentAsLong", r => r.ReadContentAsLong().ToString(), r => r.ReadContentAsLong().ToString());
            case 40: return ("ReadContentAsDecimal", r => M(r.ReadContentAsDecimal()), r => M(r.ReadContentAsDecimal()));
            case 41: return ("ReadElementContentAsFloat", r => F(r.ReadElementContentAsFloat()), r => F(r.ReadElementContentAsFloat()));
            default: return ("Read", r => r.Read().ToString(), r => r.Read().ToString());
        }
    }

    static void Fail(string what)
    {
        s_failures++;
        Console.WriteLine("FAIL " + what);
    }
}
