// DOM check: check-xml.sh makes two classes from this file, one over .NET's
// System.Xml (DomCheckNet) and one over lib/'s (DomCheckZero), by replacing
// XML_NS and DomCheckTWIN. Run(seed) loads a random document (right or
// broken, by LoadXml, Load from a TextReader, a Stream or an XmlReader, or
// InnerXml) or builds one by API, then makes random navigation and mutation
// calls, from a Random with that seed, writing what each step gives (or
// throws) to a trace; the two traces must be the same, line for line.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using X = XML_NS;

static class DomCheckTWIN
{
    static Random r;
    static StringBuilder trace;
    static X.XmlDocument doc, other;
    static List<X.XmlNode> pool;
    static List<X.XmlNodeList> lists;

    static T Pick<T>(params T[] items) => items[r.Next(items.Length)];

    static string Show(string s)
    {
        if (s == null) return "(null)";
        var b = new StringBuilder();
        foreach (char c in s)
            b.Append(c >= 0x20 && c < 0x7F ? c.ToString() : $"\\u{(int)c:X4}");
        return b.ToString();
    }

    static void Step(string what, Func<string> f)
    {
        string result;
        try
        {
            result = f();
        }
        catch (Exception e)
        {
            result = e.GetType().Name + ": " + Show(e.Message);
        }
        trace.Append(what).Append(" -> ").Append(result).Append('\n');
    }

    // ---- random input ----

    static string Text()
    {
        int length = r.Next(5) == 0 ? 0 : r.Next(7);
        var b = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            switch (r.Next(16))
            {
                case 0: b.Append(Pick('&', '<', '>', '"', '\'')); break;
                case 1: b.Append(Pick("\n", "\r\n", "\t", " ", "  ", "\r")); break;
                case 2: b.Append(Pick("]]>", "--", "?>", "-", "&amp;", "&lt;")); break;
                case 3: if (r.Next(4) == 0) b.Append((char)r.Next(1, 0x20)); else b.Append('x'); break;
                case 4: b.Append(Pick('\u00E9', '\u00A0', '\u2028', 'Z', '\uFFFE')); break;
                case 5: b.Append(Pick("\uD83D\uDE00", "\uD800", "\uDC00")); break;
                default: b.Append((char)r.Next('a', 'z' + 1)); break;
            }
        }
        return b.ToString();
    }

    static string Space() => Pick("", " ", "\n", "\t ", "\r\n  ", "  ");

    static string LocalName() => r.Next(14) == 0
        ? Pick("", "1a", "a b", "a:b", "-x", "\u00E9", "xmlns", "xml", "a:b:c", ":a", "a:", "*", null)
        : Pick("a", "b", "c", "item", "root", "x");

    static string QName() => r.Next(5) == 0 ? Pick("p:a", "q:b", "xml:lang", "xmlns:p", "xmlns", "p:", ":p", "p:q:r") : LocalName();

    static string Prefix() => r.Next(3) switch
    {
        0 => null,
        1 => Pick("", "p", "q", "xml", "xmlns", "1p", "a b"),
        _ => Pick("p", "q"),
    };

    static string Ns() => r.Next(4) switch
    {
        0 => null,
        1 => Pick("", "http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/", "*"),
        _ => Pick("urn:a", "urn:b"),
    };

    // A random document's text, mostly well formed.
    static string Document()
    {
        var b = new StringBuilder();
        if (r.Next(10) == 0) b.Append(Pick("\uFEFF", " ", "\n"));
        if (r.Next(4) == 0) b.Append(Pick("<?xml version=\"1.0\"?>", "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n", "<?xml version='1.0' standalone='no'?>", "<?xml version=\"1.0\" encoding=\"utf-16\"?>", "<?xml version=\"1.1\"?>", "<?xml version=\"2.0\"?>", "<?xml encoding=\"utf-8\"?>"));
        if (r.Next(5) == 0) b.Append(Pick("<!-- c -->", "\n", "<?pi x?>", " <!--x-->\r\n"));
        Element(b, 0, new List<string>());
        if (r.Next(6) == 0) b.Append(Pick(" ", "\n", "<?pi x?>", "<!--e-->", "\r\n"));
        if (r.Next(25) == 0) b.Append(Pick("<x/>", "y", "<", "&amp;"));
        if (r.Next(30) == 0) b.Insert(r.Next(b.Length + 1), Pick("<", ">", "&", "&foo;", "]]>", "</x>", "\u0001"));
        return b.ToString();
    }

    static string Content() => r.Next(14) switch
    {
        0 => Pick("text", " ", "\n  ", "a &lt; b", "1", "x\r\ny", "\r", "a\tb"),
        1 => Pick("<!-- note -->", "<?pi data?>", "<![CDATA[x < y]]>", "<![CDATA[]]>", "<?x?>"),
        2 => Pick("&amp;", "&#32;", "&#x20;", "&#65;", "&#x1F600;", "&gt;&apos;&quot;"),
        3 => r.Next(4) == 0 ? Pick("&foo;", "&e;", "a&b;c") : "<e/>",
        4 => Pick(" \n ", "\t", "\r\n"),
        _ => null,
    };

    static void Element(StringBuilder b, int depth, List<string> prefixes)
    {
        string prefix = prefixes.Count > 0 && r.Next(4) == 0 ? Pick(prefixes.ToArray()) : null;
        string name = (prefix != null ? prefix + ":" : "") + Pick("a", "b", "c", "item");
        b.Append('<').Append(name);
        var added = new List<string>();
        int attrs = r.Next(4);
        for (int i = 0; i < attrs; i++)
        {
            switch (r.Next(9))
            {
                case 0: { string p = Pick("p", "q"); if (!added.Contains(p)) { added.Add(p); b.Append(" xmlns:").Append(p).Append("=\"").Append(Pick("urn:a", "urn:b")).Append('"'); } break; }
                case 1: b.Append(" xmlns=\"").Append(Pick("urn:a", "urn:d", "")).Append('"'); i = attrs; break;
                case 2: b.Append(" xml:lang=\"en\""); i = attrs; break;
                case 3: b.Append(" xml:space=\"").Append(Pick("preserve", "default")).Append('"'); i = attrs; break;
                case 4: if (prefixes.Count > 0) { b.Append(' ').Append(Pick(prefixes.ToArray())).Append(":t=\"1\""); i = attrs; } break;
                default: b.Append(' ').Append(Pick("x", "y", "z")).Append(i).Append(Space().Length > 1 ? " = " : "=").Append(Pick("\"1\"", "\"a&amp;b\"", "' v '", "\"\"", "\"x\r\ny\"", "\"t\tu\"", "\"&#32;\"", "\"&foo;\"", "\"a&#10;b\"", "'&lt;'")); break;
            }
        }
        var scope = new List<string>(prefixes);
        scope.AddRange(added);
        if (r.Next(4) == 0 || depth > 3)
        {
            b.Append(Pick("/>", " />"));
            return;
        }
        b.Append('>');
        int children = r.Next(5);
        for (int i = 0; i < children; i++)
        {
            string c = Content();
            if (c != null)
                b.Append(c);
            else
                Element(b, depth + 1, scope);
        }
        b.Append("</").Append(name).Append('>');
    }

    // A fragment for InnerXml, ReadNode or XmlDeclaration's InnerText.
    static string Fragment() => r.Next(18) switch
    {
        0 => "",
        1 => Pick("<a/>", "<a>1</a>", "<p:a/>", "<p:a xmlns:p='urn:a'/>", "<a xmlns='urn:a'><b/></a>", "<b xmlns=''/>", "<b xmlns:p='urn:a'/>"),
        2 => Pick("text", "a &lt; b", "&amp;", "&foo;", "x&e;y", "&#65;"),
        3 => Pick("<a/><b/>", " <a/> ", "<!--c--><?pi d?>", "<![CDATA[c]]>", "\r\n<a/>\r\n"),
        4 => Pick("<a", "</a>", "<a></b>", "&", "<a x='1' x='2'/>", "<?xml version='1.0'?><a/>"),
        5 => Pick("<q:x/>", "<a xml:space='preserve'> </a>", "<a x='&foo;'/>", "<a x='&lt;&e;'/>"),
        6 => Pick("version='1.0'", "version=\"1.0\" encoding=\"utf-8\"", "version='1.0' standalone='yes'", "version='2.0'", "encoding='x'", "version='1.0' standalone='maybe'", "version='1.0'  encoding='latin1' standalone='no'", "version=1.0", "", "version='1.0' x='y'"),
        _ => Text(),
    };

    // ---- the tree ----

    static List<X.XmlNode> All(X.XmlNode root)
    {
        var all = new List<X.XmlNode>();
        Walk(root, all, 0);
        return all;
    }

    static void Walk(X.XmlNode n, List<X.XmlNode> all, int depth)
    {
        if (n == null || depth > 40 || all.Count > 400) return;
        all.Add(n);
        if (n.Attributes != null)
            for (int i = 0; i < n.Attributes.Count; i++)
                Walk(n.Attributes[i], all, depth + 1);
        for (X.XmlNode c = n.FirstChild; c != null; c = c.NextSibling)
            Walk(c, all, depth + 1);
    }

    static void AddPool(X.XmlNode n)
    {
        if (n != null && !pool.Contains(n) && pool.Count < 40)
            pool.Add(n);
    }

    static List<X.XmlNode> Candidates()
    {
        var list = All(doc);
        list.AddRange(pool);
        list.AddRange(All(other));
        return list;
    }

    static string Describe(X.XmlNode n)
    {
        if (n == null) return "(null)";
        string where;
        if (n == doc) where = "doc";
        else if (n == other) where = "other";
        else
        {
            int i = All(doc).IndexOf(n);
            if (i >= 0) where = "d" + i;
            else if ((i = pool.IndexOf(n)) >= 0) where = "p" + i;
            else if ((i = All(other).IndexOf(n)) >= 0) where = "o" + i;
            else where = "?";
        }
        return where + ":" + (int)n.NodeType + ":" + Show(n.Name);
    }

    static X.XmlNode RandomNode(List<X.XmlNode> candidates) => r.Next(25) == 0 ? null : candidates[r.Next(candidates.Count)];

    // A new node, or null (with the exception in the trace) if making it threw.
    static X.XmlNode NewNode(X.XmlDocument d)
    {
        try
        {
            return MakeNode(d);
        }
        catch (Exception e)
        {
            trace.Append("new -> ").Append(e.GetType().Name).Append(": ").Append(Show(e.Message)).Append('\n');
            return null;
        }
    }

    static T Try<T>(Func<T> f) where T : class
    {
        try
        {
            return f();
        }
        catch (Exception e)
        {
            trace.Append("try -> ").Append(e.GetType().Name).Append(": ").Append(Show(e.Message)).Append('\n');
            return null;
        }
    }

    static X.XmlNode MakeNode(X.XmlDocument d)
    {
        switch (r.Next(14))
        {
            case 0: return d.CreateElement(QName());
            case 1: return d.CreateElement(QName(), Ns());
            case 2: return d.CreateElement(Prefix(), LocalName(), Ns());
            case 3: return d.CreateTextNode(Text());
            case 4: return d.CreateComment(Text());
            case 5: return d.CreateCDataSection(Text());
            case 6: return d.CreateProcessingInstruction(Pick("pi", "x-y", "xml", "", "a b", null), Text());
            case 7: return d.CreateAttribute(QName());
            case 8: return d.CreateAttribute(QName(), Ns());
            case 9: return d.CreateWhitespace(Pick(" ", "\n", "", "x", "\r\n\t", null));
            case 10: return d.CreateSignificantWhitespace(Pick(" ", "\t", "y ", null));
            case 11: { var f = d.CreateDocumentFragment(); f.AppendChild(d.CreateElement("f1")); if (r.Next(2) == 0) f.AppendChild(d.CreateTextNode("t")); if (r.Next(2) == 0) f.AppendChild(d.CreateElement("f2")); return f; }
            case 12: return d.CreateXmlDeclaration(Pick("1.0", "1.1", "2.0", "1.", "1.0a"), Pick(null, "", "utf-8", "UTF-16", "latin1", "x-bogus"), Pick(null, "", "yes", "no", "maybe"));
            default:
                return r.Next(3) switch
                {
                    0 => d.CreateEntityReference(Pick("lt", "amp", "foo", "#x", "quot")),
                    1 => d.CreateDocumentType(Pick("a", "root"), Pick(null, "-//X//EN"), Pick(null, "x.dtd"), Pick(null, "", "<!ELEMENT a ANY>")),
                    _ => d.CreateNode((X.XmlNodeType)Pick(1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 13, 14, 17, 6, 12, 15, 0), Prefix(), Pick("n", "p:n", "x"), Ns()),
                };
        }
    }

    // A node that elements can have as a child, mostly.
    static X.XmlNode NewChild() => Try(() => r.Next(6) switch
    {
        0 => doc.CreateTextNode(Text()),
        1 => doc.CreateComment(Text()),
        2 => doc.CreateCDataSection(Text()),
        3 => r.Next(3) == 0 ? doc.CreateWhitespace(Pick(" ", "\n")) : doc.CreateSignificantWhitespace(Pick(" ", "\t")),
        4 => r.Next(4) == 0 ? (X.XmlNode)doc.CreateEntityReference(Pick("lt", "foo")) : doc.CreateProcessingInstruction("pi", Text()),
        _ => doc.CreateElement(QName(), Pick("", "urn:a")),
    });

    static string NodeInfo(X.XmlNode n)
    {
        if (n == null) return "(null)";
        return (int)n.NodeType + "|" + Show(n.Name) + "|" + Show(n.LocalName) + "|" + Show(n.Prefix) + "|" + Show(n.NamespaceURI) + "|" + Show(n.Value) + "|" + n.HasChildNodes + "|" + n.IsReadOnly + "|" + Show(n.BaseURI);
    }

    static X.XmlWriterSettings WriterSettings()
    {
        var s = new X.XmlWriterSettings();
        s.OmitXmlDeclaration = r.Next(2) == 0;
        s.Indent = r.Next(2) == 0;
        if (r.Next(3) == 0) s.ConformanceLevel = (X.ConformanceLevel)r.Next(3);
        if (r.Next(4) == 0) s.NewLineHandling = (X.NewLineHandling)r.Next(3);
        if (r.Next(4) == 0) s.NewLineOnAttributes = true;
        if (r.Next(4) == 0) s.IndentChars = Pick("\t", " ", "");
        if (r.Next(5) == 0) s.CheckCharacters = false;
        if (r.Next(5) == 0) s.NamespaceHandling = X.NamespaceHandling.OmitDuplicates;
        return s;
    }

    static X.XmlReaderSettings ReaderSettings()
    {
        var s = new X.XmlReaderSettings();
        s.IgnoreWhitespace = r.Next(3) == 0;
        s.IgnoreComments = r.Next(4) == 0;
        s.IgnoreProcessingInstructions = r.Next(4) == 0;
        if (r.Next(5) == 0) s.CheckCharacters = false;
        if (r.Next(4) == 0) s.ConformanceLevel = (X.ConformanceLevel)r.Next(3);
        if (r.Next(6) == 0) s.DtdProcessing = X.DtdProcessing.Ignore;
        return s;
    }

    static string Bytes(byte[] bytes)
    {
        var b = new StringBuilder();
        foreach (byte x in bytes)
            b.Append(x >= 0x20 && x < 0x7F ? ((char)x).ToString() : $"<{x:X2}>");
        return b.ToString();
    }

    static void Load(X.XmlDocument d, string text)
    {
        switch (r.Next(6))
        {
            case 0: d.Load(new StringReader(text)); break;
            case 1:
            {
                Encoding e = Pick<Encoding>(new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode);
                byte[] pre = e.GetPreamble();
                byte[] body = e.GetBytes(text);
                var bytes = new byte[pre.Length + body.Length];
                pre.CopyTo(bytes, 0);
                body.CopyTo(bytes, pre.Length);
                d.Load(new MemoryStream(bytes));
                break;
            }
            case 2:
            {
                using X.XmlReader reader = X.XmlReader.Create(new StringReader(text), ReaderSettings());
                d.Load(reader);
                break;
            }
            case 3: d.InnerXml = text; break;
            default: d.LoadXml(text); break;
        }
    }

    public static string Run(int seed)
    {
        r = new Random(seed);
        trace = new StringBuilder();
        doc = new X.XmlDocument();
        other = new X.XmlDocument();
        pool = new List<X.XmlNode>();
        lists = new List<X.XmlNodeList>();
        doc.PreserveWhitespace = r.Next(2) == 0;
        if (r.Next(4) != 0)
        {
            string text = Document();
            Step("load " + doc.PreserveWhitespace + " " + Show(text), () => { Load(doc, text); return Show(doc.OuterXml); });
        }
        else
        {
            Step("build", () =>
            {
                if (r.Next(2) == 0) doc.AppendChild(doc.CreateXmlDeclaration("1.0", Pick(null, "utf-8"), Pick(null, "yes")));
                if (r.Next(3) == 0) doc.AppendChild(doc.CreateComment(Text()));
                X.XmlElement root = doc.CreateElement(Pick("root", "p:root"), Pick("", "urn:a"));
                doc.AppendChild(root);
                root.SetAttribute("id", "1");
                X.XmlElement child = doc.CreateElement("child");
                child.InnerText = Text();
                root.AppendChild(child);
                root.AppendChild(doc.CreateTextNode(Text()));
                if (r.Next(2) == 0) root.AppendChild(doc.CreateCDataSection(Text()));
                return Show(doc.OuterXml);
            });
        }
        if (r.Next(3) == 0)
        {
            string text = Document();
            other.PreserveWhitespace = r.Next(2) == 0;
            Step("other " + Show(text), () => { other.LoadXml(text); return Show(other.OuterXml); });
        }
        int steps = r.Next(1, 26);
        for (int step = 0; step < steps; step++)
        {
            List<X.XmlNode> all = Candidates();
            X.XmlNode target = all[r.Next(all.Count)];
            X.XmlNode anyTarget = target;
            // mostly an element or another node that has children
            if (r.Next(3) != 0)
            {
                var containers = all.FindAll(n => n is X.XmlElement || (r.Next(4) == 0 && n.FirstChild != null));
                if (containers.Count > 0) target = containers[r.Next(containers.Count)];
            }
            X.XmlNode node2 = RandomNode(all);
            // mostly a node that can be a child: from the pool, or a new one
            if (r.Next(3) == 0 && pool.Count > 0) node2 = pool[r.Next(pool.Count)];
            else if (r.Next(4) == 0) node2 = NewChild();
            string where = Describe(target);
            X.XmlElement element = target as X.XmlElement;
            int op = r.Next(48);
            switch (op)
            {
                case 0: Step(where + " OuterXml", () => Show(target.OuterXml)); break;
                case 1: Step(where + " InnerXml", () => Show(target.InnerXml)); break;
                case 2: Step(where + " InnerText", () => Show(target.InnerText)); break;
                case 3: Step(where + " Info", () => NodeInfo(target)); break;
                case 4:
                    Step(where + " Navigate", () =>
                        Describe(target.ParentNode) + ";" + Describe(target.FirstChild) + ";" + Describe(target.LastChild) + ";" +
                        Describe(target.NextSibling) + ";" + Describe(target.PreviousSibling) + ";" + Describe(target.PreviousText) + ";" +
                        (target.OwnerDocument == doc ? "doc" : target.OwnerDocument == other ? "other" : Describe(target.OwnerDocument)) + ";" +
                        target.ChildNodes.Count + ";" + (target.Attributes?.Count.ToString() ?? "-") + ";" + Describe((target as X.XmlAttribute)?.OwnerElement));
                    break;
                case 5: { string v = Text(); Step(where + " InnerText=" + Show(v), () => { target.InnerText = v; return Show(target.OuterXml); }); break; }
                case 6: case 7: { string v = Fragment(); Step(where + " InnerXml=" + Show(v), () => { target.InnerXml = v; return Show(target.OuterXml) + " " + target.ChildNodes.Count; }); break; }
                case 8: { string v = r.Next(6) == 0 ? null : Text(); Step(Describe(anyTarget) + " Value=" + Show(v), () => { anyTarget.Value = v; return Show(anyTarget.OuterXml) + " " + Show(anyTarget.Value); }); break; }
                case 9: case 10:
                {
                    X.XmlNode n = r.Next(3) == 0 ? NewNode(r.Next(8) == 0 ? other : doc) : node2;
                    Step(where + " AppendChild " + Describe(n), () => { if (r.Next(3) == 0) AddPool(n); return Describe(target.AppendChild(n)) + " " + Show(target.OuterXml); });
                    break;
                }
                case 11:
                {
                    X.XmlNode n = r.Next(3) == 0 ? NewNode(doc) : node2;
                    Step(where + " PrependChild " + Describe(n), () => Describe(target.PrependChild(n)) + " " + Show(target.OuterXml));
                    break;
                }
                case 12: case 13:
                {
                    X.XmlNode n = r.Next(3) == 0 ? NewNode(doc) : node2;
                    X.XmlNode refNode = r.Next(3) != 0 && target.ChildNodes.Count > 0 ? target.ChildNodes[r.Next(target.ChildNodes.Count)] : r.Next(2) == 0 ? null : RandomNode(all);
                    bool before = op == 12;
                    Step(where + (before ? " InsertBefore " : " InsertAfter ") + Describe(n) + " " + Describe(refNode), () =>
                        Describe(before ? target.InsertBefore(n, refNode) : target.InsertAfter(n, refNode)) + " " + Show(target.OuterXml));
                    break;
                }
                case 14:
                {
                    X.XmlNode child = r.Next(4) != 0 && target.ChildNodes.Count > 0 ? target.ChildNodes[r.Next(target.ChildNodes.Count)] : node2;
                    if (r.Next(2) == 0 && anyTarget.ParentNode != null) { child = anyTarget; target = anyTarget.ParentNode; where = Describe(target); }
                    Step(where + " RemoveChild " + Describe(child), () => { X.XmlNode removed = target.RemoveChild(child); if (r.Next(2) == 0) AddPool(removed); return Describe(removed) + " " + Show(target.OuterXml); });
                    break;
                }
                case 15:
                {
                    X.XmlNode n = r.Next(3) == 0 ? NewNode(doc) : node2;
                    X.XmlNode child = r.Next(4) != 0 && target.ChildNodes.Count > 0 ? target.ChildNodes[r.Next(target.ChildNodes.Count)] : RandomNode(all);
                    if (r.Next(2) == 0 && anyTarget.ParentNode != null) { child = anyTarget; target = anyTarget.ParentNode; where = Describe(target); }
                    Step(where + " ReplaceChild " + Describe(n) + " " + Describe(child), () => Describe(target.ReplaceChild(n, child)) + " " + Show(target.OuterXml));
                    break;
                }
                case 16: Step(where + " RemoveAll", () => { target.RemoveAll(); return Show(target.OuterXml); }); break;
                case 17: { bool deep = r.Next(2) == 0; Step(where + " CloneNode " + deep, () => { X.XmlNode c = r.Next(5) == 0 ? target.Clone() : target.CloneNode(deep); AddPool(c); return NodeInfo(c) + " " + Show(c.OuterXml) + " " + (c.OwnerDocument == doc); }); break; }
                case 18:
                {
                    bool deep = r.Next(2) == 0;
                    X.XmlDocument into = r.Next(3) == 0 ? other : doc;
                    Step(where + " ImportNode " + deep + " " + (into == doc), () => { X.XmlNode c = into.ImportNode(r.Next(30) == 0 ? null : target, deep); AddPool(c); return NodeInfo(c) + " " + Show(c.OuterXml); });
                    break;
                }
                case 19: Step(where + " Normalize", () => { target.Normalize(); return Show(target.OuterXml) + " " + target.ChildNodes.Count; }); break;
                case 20:
                {
                    string p = Pick("p", "q", "xml", "xmlns", "", "z", null);
                    string ns = Pick("urn:a", "urn:b", "urn:d", "", "http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/");
                    Step(where + " Namespaces " + Show(p) + " " + ns, () => Show(target.GetNamespaceOfPrefix(p)) + ";" + Show(target.GetPrefixOfNamespace(ns)));
                    break;
                }
                case 21: { string n = QName(); string l = LocalName(); string ns = Ns(); Step(where + " Indexers " + Show(n) + " " + Show(l) + " " + Show(ns), () => Describe(target[n]) + ";" + Describe(target[l, ns])); break; }
                case 22:
                    Step(where + " Enumerate", () =>
                    {
                        var b = new StringBuilder();
                        foreach (X.XmlNode c in target) b.Append(Describe(c)).Append(',');
                        b.Append('|');
                        X.XmlNodeList cn = target.ChildNodes;
                        int i = r.Next(-1, cn.Count + 2);
                        b.Append(cn.Count).Append(' ').Append(Describe(cn[i])).Append(' ').Append(Describe(cn.Item(i)));
                        IEnumerator en = cn.GetEnumerator();
                        if (r.Next(2) == 0) en.MoveNext();
                        try { b.Append(' ').Append(Describe((X.XmlNode)en.Current)); }
                        catch (Exception e) { b.Append(' ').Append(e.GetType().Name).Append(": ").Append(e.Message); }
                        return b.ToString();
                    });
                    break;
                case 23: case 24:
                {
                    string n = QName(); string l = LocalName(); string ns = Ns(); string v = Text();
                    int which = r.Next(16);
                    Step(where + " Attr" + which + " " + Show(n) + " " + Show(l) + " " + Show(ns) + " " + Show(v), () =>
                    {
                        if (element == null) return "-";
                        switch (which)
                        {
                            case 0: return Show(element.GetAttribute(n));
                            case 1: return Show(element.GetAttribute(l, ns));
                            case 2: element.SetAttribute(n, v); break;
                            case 3: return Show(element.SetAttribute(l, ns, v)) + " " + Show(element.OuterXml);
                            case 4: element.RemoveAttribute(n); break;
                            case 5: element.RemoveAttribute(l, ns); break;
                            case 6: return element.HasAttribute(n) + " " + element.HasAttribute(l, ns) + " " + element.HasAttributes;
                            case 7: return Describe(element.GetAttributeNode(n)) + " " + Describe(element.GetAttributeNode(l, ns));
                            case 8: { X.XmlAttribute a = node2 as X.XmlAttribute ?? doc.CreateAttribute(n); return Describe(element.SetAttributeNode(a)) + " " + Show(element.OuterXml); }
                            case 9: return Describe(element.SetAttributeNode(l, ns)) + " " + Show(element.OuterXml);
                            case 10: return Describe(element.RemoveAttributeNode(node2 as X.XmlAttribute)) + " " + Show(element.OuterXml);
                            case 11: return Describe(element.RemoveAttributeNode(l, ns)) + " " + Show(element.OuterXml);
                            case 12: return Describe(element.RemoveAttributeAt(r.Next(-1, 4))) + " " + Show(element.OuterXml);
                            case 13: element.RemoveAllAttributes(); break;
                            case 14: return element.IsEmpty + " " + element.HasChildNodes;
                            default: element.IsEmpty = r.Next(2) == 0; break;
                        }
                        return Show(element.OuterXml);
                    });
                    break;
                }
                case 25: case 26:
                {
                    int which = r.Next(14);
                    string n = QName(); string l = LocalName(); string ns = Ns();
                    X.XmlAttribute a1 = node2 as X.XmlAttribute;
                    if (a1 == null && r.Next(2) == 0) a1 = Try(() => doc.CreateAttribute(QName(), Pick("", "urn:a")));
                    Step(where + " Attributes" + which + " " + Describe(a1) + " " + Show(n), () =>
                    {
                        X.XmlAttributeCollection attrs = target.Attributes;
                        if (attrs == null) return "-";
                        X.XmlAttribute refA = attrs.Count > 0 && r.Next(4) != 0 ? attrs[r.Next(attrs.Count)] : RandomNode(all) as X.XmlAttribute;
                        switch (which)
                        {
                            case 0: return Describe(attrs.Append(a1)) + " " + Show(target.OuterXml);
                            case 1: return Describe(attrs.Prepend(a1)) + " " + Show(target.OuterXml);
                            case 2: return Describe(attrs.InsertBefore(a1, refA)) + " " + Show(target.OuterXml);
                            case 3: return Describe(attrs.InsertAfter(a1, refA)) + " " + Show(target.OuterXml);
                            case 4: return Describe(attrs.Remove(refA)) + " " + Show(target.OuterXml);
                            case 5: return Describe(attrs.RemoveAt(r.Next(-1, 4))) + " " + Show(target.OuterXml);
                            case 6: attrs.RemoveAll(); return Show(target.OuterXml);
                            case 7: return Describe(attrs.SetNamedItem(r.Next(5) == 0 ? node2 : a1)) + " " + Show(target.OuterXml);
                            case 8: return Describe(attrs.GetNamedItem(n)) + " " + Describe(attrs.GetNamedItem(l, ns)) + " " + Describe(attrs[n]) + " " + Describe(attrs[l, ns]);
                            case 9: return Describe(attrs.RemoveNamedItem(n)) + " " + Describe(attrs.RemoveNamedItem(l, ns)) + " " + Show(target.OuterXml);
                            case 10: { int i = r.Next(-1, 4); return Describe(attrs.Item(i)) + " " + Describe(attrs[i]); }
                            case 11:
                            {
                                var arr = new X.XmlAttribute[attrs.Count + 1];
                                attrs.CopyTo(arr, 1);
                                var b = new StringBuilder();
                                foreach (X.XmlAttribute a in arr) b.Append(Describe(a)).Append(',');
                                var objs = new object[attrs.Count];
                                ((ICollection)attrs).CopyTo(objs, 0);
                                foreach (object o in objs) b.Append(Describe((X.XmlNode)o)).Append(',');
                                return b.ToString() + ((ICollection)attrs).Count;
                            }
                            default:
                            {
                                var b = new StringBuilder();
                                foreach (X.XmlAttribute a in attrs) b.Append(Describe(a)).Append('=').Append(Show(a.Value)).Append(' ').Append(a.Specified).Append(',');
                                return b.ToString();
                            }
                        }
                    });
                    break;
                }
                case 27: case 28:
                {
                    bool ns = r.Next(3) == 0;
                    string n = Pick("a", "b", "*", "p:a", "item", "zz", "c");
                    string nsUri = Pick("*", "", "urn:a", "urn:zz", null);
                    Step(where + " GetElementsByTagName " + n + (ns ? " " + Show(nsUri) : ""), () =>
                    {
                        X.XmlNodeList list;
                        if (target is X.XmlDocument d) list = ns ? d.GetElementsByTagName(n, nsUri) : d.GetElementsByTagName(n);
                        else if (element != null) list = ns ? element.GetElementsByTagName(n, nsUri) : element.GetElementsByTagName(n);
                        else return "-";
                        lists.Add(list);
                        return "#" + (lists.Count - 1) + " " + list.Count;
                    });
                    break;
                }
                case 29:
                {
                    if (lists.Count == 0) break;
                    int li = r.Next(lists.Count);
                    int which = r.Next(5);
                    Step("list #" + li + " " + which, () =>
                    {
                        X.XmlNodeList list = lists[li];
                        switch (which)
                        {
                            case 0: return list.Count.ToString();
                            case 1: { int i = r.Next(-1, 5); return Describe(list[i]) + " " + Describe(list.Item(i)); }
                            case 2:
                            {
                                var b = new StringBuilder();
                                foreach (X.XmlNode n in list) b.Append(Describe(n)).Append(',');
                                return b.ToString();
                            }
                            case 3:
                            {
                                // enumerate while changing the tree
                                var b = new StringBuilder();
                                IEnumerator en = list.GetEnumerator();
                                int k = 0;
                                while (en.MoveNext() && k < 20)
                                {
                                    X.XmlNode n = (X.XmlNode)en.Current;
                                    b.Append(Describe(n)).Append(',');
                                    if (k++ == 0 && n.ParentNode != null && r.Next(2) == 0)
                                        n.ParentNode.AppendChild(doc.CreateElement(Pick("a", "b", "x")));
                                    else if (k == 2 && n.ParentNode != null && r.Next(2) == 0)
                                        n.ParentNode.RemoveChild(n);
                                }
                                return b.ToString();
                            }
                            default: ((IDisposable)list).Dispose(); return "disposed " + list.Count;
                        }
                    });
                    break;
                }
                case 30: case 31:
                {
                    X.XmlDocument d = r.Next(6) == 0 ? other : doc;
                    Step("Create " + (d == doc), () => { X.XmlNode n = NewNode(d); AddPool(n); return Describe(n) + " " + NodeInfo(n) + " " + Show(n.OuterXml); });
                    break;
                }
                case 32:
                {
                    int which = r.Next(9);
                    int offset = r.Next(-1, 6), count = r.Next(-1, 6);
                    string v = r.Next(6) == 0 ? null : Text();
                    Step(Describe(anyTarget) + " CharacterData" + which + " " + offset + " " + count + " " + Show(v), () =>
                    {
                        if (!(anyTarget is X.XmlCharacterData cd)) return "-";
                        switch (which)
                        {
                            case 0: return Show(cd.Substring(offset, count));
                            case 1: cd.AppendData(v); break;
                            case 2: cd.InsertData(offset, v); break;
                            case 3: cd.DeleteData(offset, count); break;
                            case 4: cd.ReplaceData(offset, count, v); break;
                            case 5: return cd.Length + " " + Show(cd.Data);
                            case 6: cd.Data = v; break;
                            case 7: if (cd is X.XmlText t) { X.XmlText s = t.SplitText(offset); AddPool(s); return Describe(s) + " " + Show(s.Data) + " " + Show(t.Data) + " " + Describe(t.ParentNode); } return "-";
                            default: return Show(cd.InnerText);
                        }
                        return Show(cd.Data) + " " + Show(cd.ParentNode?.OuterXml);
                    });
                    break;
                }
                case 33:
                {
                    string v = r.Next(6) == 0 ? null : Text();
                    string f = Fragment();
                    int which = r.Next(6);
                    Step(Describe(anyTarget) + " Special" + which + " " + Show(v) + " " + Show(f), () =>
                    {
                        switch (anyTarget)
                        {
                            case X.XmlProcessingInstruction pi:
                                if (which < 3) pi.Data = v; else pi.InnerText = v;
                                return Show(pi.Target) + " " + Show(pi.Data) + " " + Show(pi.OuterXml);
                            case X.XmlDeclaration decl:
                                switch (which)
                                {
                                    case 0: decl.Encoding = v; break;
                                    case 1: decl.Standalone = Pick("yes", "no", "", null, "maybe", v); break;
                                    case 2: decl.InnerText = f; break;
                                    case 3: decl.Value = f; break;
                                }
                                return Show(decl.Version) + "|" + Show(decl.Encoding) + "|" + Show(decl.Standalone) + "|" + Show(decl.OuterXml);
                            case X.XmlDocumentType dt:
                                return Show(dt.PublicId) + "|" + Show(dt.SystemId) + "|" + Show(dt.InternalSubset) + "|" + dt.Entities.Count + "|" + dt.Notations.Count + "|" + Show(dt.OuterXml);
                            case X.XmlEntityReference er:
                                return Show(er.OuterXml) + " " + Show(er.InnerText) + " " + er.ChildNodes.Count;
                            case X.XmlAttribute a:
                                if (which == 0) a.Prefix = Prefix();
                                return Show(a.Name) + " " + a.Specified + " " + a.IsNs() + " " + Show(a.OuterXml);
                            case X.XmlElement e:
                                if (which == 0) e.Prefix = Prefix();
                                return Show(e.Name) + " " + Show(e.OuterXml);
                            default:
                                return "-";
                        }
                    });
                    break;
                }
                case 34: case 35:
                {
                    int how = r.Next(6);
                    X.XmlWriterSettings settings = WriterSettings();
                    Step(where + " Save" + how, () =>
                    {
                        switch (how)
                        {
                            case 0: { var w = new StringWriter(); doc.Save(w); return Show(w.ToString()); }
                            case 1: { var m = new MemoryStream(); doc.Save(m); return Bytes(m.ToArray()); }
                            case 2: { var sb = new StringBuilder(); using (X.XmlWriter w = X.XmlWriter.Create(sb, settings)) doc.Save(w); return Show(sb.ToString()); }
                            case 3: { var sb = new StringBuilder(); using (X.XmlWriter w = X.XmlWriter.Create(sb, settings)) target.WriteTo(w); return Show(sb.ToString()); }
                            case 4: { var sb = new StringBuilder(); using (X.XmlWriter w = X.XmlWriter.Create(sb, settings)) target.WriteContentTo(w); return Show(sb.ToString()); }
                            default: { var m = new MemoryStream(); using (X.XmlWriter w = X.XmlWriter.Create(m, settings)) doc.Save(w); return Bytes(m.ToArray()); }
                        }
                    });
                    break;
                }
                case 36:
                    Step("Doc", () =>
                        Describe(doc.DocumentElement) + ";" + Describe(doc.DocumentType) + ";" + Describe(doc.FirstChild as X.XmlDeclaration) + ";" +
                        Show(doc.Name) + ";" + Describe(doc.GetElementById("1")) + ";" + doc.Implementation.HasFeature("XML", Pick("1.0", "2.0", "3.0", null)) + ";" +
                        target.Supports(Pick("XML", "xml", "Core"), Pick("1.0", null, "3.0")) + ";" + (doc.NameTable.Get("item") != null));
                    break;
                case 37:
                {
                    string f = Fragment();
                    X.XmlReaderSettings settings = ReaderSettings();
                    settings.ConformanceLevel = X.ConformanceLevel.Fragment;
                    int skip = r.Next(3);
                    Step("ReadNode " + Show(f) + " " + skip, () =>
                    {
                        using X.XmlReader reader = X.XmlReader.Create(new StringReader(f), settings);
                        for (int i = 0; i < skip; i++) reader.Read();
                        if (skip == 2) reader.MoveToFirstAttribute();
                        X.XmlNode n = doc.ReadNode(reader);
                        if (n != null) AddPool(n);
                        return NodeInfo(n) + " " + Show(n?.OuterXml) + " " + reader.NodeType;
                    });
                    break;
                }
                case 38:
                {
                    string text = Document();
                    bool ws = r.Next(2) == 0;
                    Step("reload " + ws + " " + Show(text), () => { doc.PreserveWhitespace = ws; Load(doc, text); return Show(doc.OuterXml); });
                    break;
                }
                case 39:
                {
                    int which = r.Next(4);
                    string s = Pick("element", "attribute", "text", "cdatasection", "comment", "whitespace", "Element", "bogus", "document", "entity", "notation", "processinginstruction", "documentfragment", "significantwhitespace", "entityreference", "documenttype");
                    Step("CreateNode " + which + " " + s, () => { X.XmlNode n = which == 0 ? doc.CreateNode(s, "n", "urn:a") : doc.CreateNode((X.XmlNodeType)r.Next(-1, 19), Pick("n", "p:n"), Ns()); AddPool(n); return NodeInfo(n); });
                    break;
                }
                case 40:
                {
                    // move between parents and documents
                    X.XmlNode n = node2;
                    X.XmlNode into = RandomNode(all);
                    Step(where + " Move " + Describe(n) + " " + Describe(into), () =>
                    {
                        if (into == null || n == null) return "-";
                        X.XmlNode moved = into.OwnerDocument != null && n.OwnerDocument != into.OwnerDocument && r.Next(2) == 0 ? into.OwnerDocument.ImportNode(n, true) : n;
                        into.AppendChild(moved);
                        return Describe(moved.ParentNode) + " " + Show(doc.OuterXml) + " " + Show(other.OuterXml);
                    });
                    break;
                }
                case 41: Step(where + " Elements", () => { if (element == null) return "-"; var b = new StringBuilder(); foreach (X.XmlNode n in element.GetElementsByTagName("*")) b.Append(n.Name).Append(','); return b.ToString(); }); break;
                case 42: { bool ws = r.Next(2) == 0; Step("PreserveWhitespace " + ws, () => { doc.PreserveWhitespace = ws; return Show(doc.InnerXml); }); break; }
                case 43:
                {
                    int i = r.Next(-1, 4);
                    Step(where + " Item " + i, () => Describe(target.ChildNodes.Item(i)) + " " + Describe(target.Attributes?.Item(i)));
                    break;
                }
                case 44: Step(where + " OwnerDocument.OuterXml", () => Show((target.OwnerDocument ?? (X.XmlDocument)target).OuterXml)); break;
                default: Step(where + " Save indented", () => { var w = new StringWriter(); doc.Save(w); return Show(w.ToString()); }); break;
            }
        }
        Step("final", () => Show(doc.OuterXml) + " " + Show(other.OuterXml));
        return trace.ToString();
    }

    static bool IsNs(this X.XmlAttribute a) => a.NamespaceURI == "http://www.w3.org/2000/xmlns/";
}
