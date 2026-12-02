// LINQ to XML check: check-xml.sh makes two classes from this file, one over
// .NET's System.Xml.Linq (LinqCheckNet) and one over lib/'s (LinqCheckZero),
// by replacing LINQ_NS, XML_NS and LinqCheckTWIN. Run(seed) parses or
// builds a random tree and makes random changes and queries, from a Random
// with that seed, writing what each step gives (or throws) to a trace; the
// two traces must be the same, line for line.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using L = LINQ_NS;
using X = XML_NS;

static class LinqCheckTWIN
{
    static Random r;
    static StringBuilder trace;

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

    static string Text()
    {
        int length = r.Next(5) == 0 ? 0 : r.Next(7);
        var b = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            switch (r.Next(14))
            {
                case 0: b.Append(Pick('&', '<', '>', '"', '\'')); break;
                case 1: b.Append(Pick("\n", "\r\n", "\t", " ", "  ")); break;
                case 2: b.Append(Pick("]]>", "--", "?>", "-")); break;
                case 3: if (r.Next(4) == 0) b.Append((char)r.Next(1, 0x20)); else b.Append('x'); break;
                case 4: b.Append(Pick('\u00E9', '\u00A0', '\u2028', 'Z')); break;
                default: b.Append((char)r.Next('a', 'z' + 1)); break;
            }
        }
        return b.ToString();
    }

    static string LocalName() => r.Next(18) == 0
        ? Pick("", "1a", "a b", "a:b", "-x", "\u00E9", "xmlns", "xml")
        : Pick("a", "b", "c", "item", "root", "x");

    static string Ns() => r.Next(4) switch
    {
        0 => Pick("urn:a", "urn:b"),
        1 => r.Next(6) == 0 ? Pick("http://www.w3.org/XML/1998/namespace", "http://www.w3.org/2000/xmlns/") : "urn:a",
        _ => "",
    };

    static L.XName Name()
    {
        string local = LocalName();
        string ns = Ns();
        return ns.Length == 0 ? L.XName.Get(local) : L.XName.Get(local, ns);
    }

    // A random document's text, mostly well formed.
    static string Document()
    {
        var b = new StringBuilder();
        if (r.Next(4) == 0) b.Append(Pick("<?xml version=\"1.0\"?>", "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n"));
        if (r.Next(5) == 0) b.Append("<!-- c -->");
        Element(b, 0, new List<string>());
        if (r.Next(6) == 0) b.Append(Pick(" ", "\n", "<?pi x?>", "<!--e-->"));
        if (r.Next(25) == 0) b.Append(Pick("<x/>", "y", "<"));
        return b.ToString();
    }

    static void Element(StringBuilder b, int depth, List<string> prefixes)
    {
        string prefix = prefixes.Count > 0 && r.Next(4) == 0 ? Pick(prefixes.ToArray()) : null;
        string name = (prefix != null ? prefix + ":" : "") + Pick("a", "b", "c", "item");
        b.Append('<').Append(name);
        var added = new List<string>();
        int attrs = r.Next(4);
        for (int i = 0; i < attrs; i++)
        {
            switch (r.Next(6))
            {
                case 0: { string p = Pick("p", "q"); if (!added.Contains(p)) { added.Add(p); b.Append(" xmlns:").Append(p).Append("=\"").Append(Pick("urn:a", "urn:b")).Append('"'); } break; }
                case 1: b.Append(" xmlns=\"").Append(Pick("urn:a", "urn:d", "")).Append('"'); i = attrs; break;
                case 2: b.Append(" xml:lang=\"en\""); i = attrs; break;
                default: b.Append(' ').Append(Pick("x", "y", "z")).Append(i).Append("=\"").Append(Pick("1", "2.5", "true", "a&amp;b", " v ", "")).Append('"'); break;
            }
        }
        var scope = new List<string>(prefixes);
        scope.AddRange(added);
        if (r.Next(4) == 0 || depth > 3)
        {
            b.Append("/>");
            return;
        }
        b.Append('>');
        int children = r.Next(4);
        for (int i = 0; i < children; i++)
        {
            switch (r.Next(7))
            {
                case 0: b.Append(Pick("text", " ", "\n  ", "a &lt; b", "1")); break;
                case 1: b.Append(Pick("<!-- note -->", "<?pi data?>", "<![CDATA[x < y]]>")); break;
                default: Element(b, depth + 1, scope); break;
            }
        }
        b.Append("</").Append(name).Append('>');
    }

    // Every node and attribute in the tree, in a fixed order.
    static List<L.XObject> All(L.XContainer root)
    {
        var all = new List<L.XObject> { root };
        foreach (L.XNode n in root.DescendantNodes())
        {
            all.Add(n);
            if (n is L.XElement e)
                foreach (L.XAttribute a in e.Attributes())
                    all.Add(a);
        }
        if (root is L.XElement re)
            foreach (L.XAttribute a in re.Attributes())
                all.Add(a);
        return all;
    }

    static string Describe(L.XObject o) => o switch
    {
        null => "(null)",
        L.XElement e => "element " + Show(e.Name.ToString()),
        L.XAttribute a => "attribute " + Show(a.Name.ToString()) + "=" + Show(a.Value),
        L.XDocument => "document",
        L.XCData c => "cdata " + Show(c.Value),
        L.XText t => "text " + Show(t.Value),
        L.XComment c => "comment " + Show(c.Value),
        L.XProcessingInstruction p => "pi " + p.Target,
        L.XDocumentType => "doctype",
        _ => "?",
    };

    static object Content(List<L.XObject> all)
    {
        switch (r.Next(12))
        {
            case 0: return Text();
            case 1: return new L.XElement(Name(), r.Next(2) == 0 ? Text() : null);
            case 2: return new L.XAttribute(Name(), Text());
            case 3: return new L.XComment(Text());
            case 4: return new L.XCData(Text());
            case 5: return new L.XProcessingInstruction(Pick("pi", "xml", "x-y"), Text());
            case 6: return new object[] { Text(), new L.XElement("n", 1), null };
            case 7: return null;
            case 8: return r.Next(3) switch { 0 => (object)42, 1 => 2.5, _ => true };
            case 9: return new List<L.XElement> { new L.XElement("l1"), new L.XElement("l2") };
            default: return all[r.Next(all.Count)];
        }
    }

    public static string Run(int seed)
    {
        r = new Random(seed);
        trace = new StringBuilder();
        L.XContainer root = null;
        string text = Document();
        L.LoadOptions options = (L.LoadOptions)(r.Next(4) switch { 0 => 0, 1 => 1, 2 => 4, _ => 5 });
        int how = r.Next(5);
        Step($"load {how} {(int)options} {Show(text)}", () =>
        {
            switch (how)
            {
                case 0: root = L.XDocument.Parse(text, options); break;
                case 1: root = L.XElement.Parse(text, options); break;
                case 2: root = L.XDocument.Load(new StringReader(text), options); break;
                case 3:
                {
                    var settings = new X.XmlReaderSettings { IgnoreWhitespace = r.Next(2) == 0, IgnoreComments = r.Next(3) == 0 };
                    using X.XmlReader reader = X.XmlReader.Create(new StringReader(text), settings);
                    root = L.XDocument.Load(reader, options);
                    break;
                }
                default:
                {
                    // Built by API instead.
                    var e = new L.XElement(Name(), new L.XAttribute("id", 1), new L.XElement("child", Text()), Text());
                    root = r.Next(2) == 0 ? new L.XDocument(new L.XDeclaration("1.0", null, null), e) : e;
                    break;
                }
            }
            return root.ToString(L.SaveOptions.DisableFormatting);
        });
        if (root == null)
            return trace.ToString();
        int steps = r.Next(1, 22);
        for (int step = 0; step < steps; step++)
        {
            List<L.XObject> all = All(root);
            L.XObject target = all[r.Next(all.Count)];
            L.XElement element = target as L.XElement ?? target.Parent ?? (root as L.XDocument)?.Root ?? root as L.XElement;
            L.XContainer container = target as L.XContainer ?? target.Parent ?? root;
            L.XNode node = target as L.XNode;
            L.XAttribute attribute = target as L.XAttribute;
            string where = "#" + all.IndexOf(target) + " " + Describe(target);
            int op = r.Next(40);
            switch (op)
            {
                case 0: Step(where + " ToString", () => Show(target.ToString())); break;
                case 1: Step(where + " ToString(flat)", () => node == null ? "-" : Show(node.ToString(L.SaveOptions.DisableFormatting))); break;
                case 2: Step(where + " ToString(omit)", () => node == null ? "-" : Show(node.ToString(L.SaveOptions.OmitDuplicateNamespaces | L.SaveOptions.DisableFormatting))); break;
                case 3: Step(where + " Value", () => target switch { L.XElement e => Show(e.Value), L.XAttribute a => Show(a.Value), L.XText t => Show(t.Value), L.XComment c => Show(c.Value), _ => "-" }); break;
                case 4: { string v = Text(); Step(where + " Value=" + Show(v), () => { switch (target) { case L.XElement e: e.Value = v; break; case L.XAttribute a: a.Value = v; break; case L.XText t: t.Value = v; break; case L.XComment c: c.Value = v; break; } return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break; }
                case 5: { L.XName n = null; string v = Text(); Step(where + " SetAttributeValue", () => { n = Name(); element.SetAttributeValue(n, r.Next(4) == 0 ? null : v); return Show(element.ToString(L.SaveOptions.DisableFormatting)); }); break; }
                case 6: { string v = Text(); Step(where + " SetElementValue", () => { element.SetElementValue(Name(), r.Next(4) == 0 ? null : v); return Show(element.ToString(L.SaveOptions.DisableFormatting)); }); break; }
                case 7: Step(where + " Add", () => { container.Add(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 8: Step(where + " AddFirst", () => { container.AddFirst(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 9: Step(where + " AddAfterSelf", () => { if (node == null) return "-"; node.AddAfterSelf(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 10: Step(where + " AddBeforeSelf", () => { if (node == null) return "-"; node.AddBeforeSelf(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 11: Step(where + " Remove", () => { if (attribute != null) attribute.Remove(); else if (node != null) node.Remove(); else return "-"; return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 12: Step(where + " RemoveAll", () => { element.RemoveAll(); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 13: Step(where + " RemoveNodes", () => { container.RemoveNodes(); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 14: Step(where + " RemoveAttributes", () => { element.RemoveAttributes(); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 15: Step(where + " ReplaceWith", () => { if (node == null) return "-"; node.ReplaceWith(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 16: Step(where + " ReplaceAll", () => { element.ReplaceAll(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 17: Step(where + " ReplaceNodes", () => { container.ReplaceNodes(Content(all)); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 18: Step(where + " ReplaceAttributes", () => { element.ReplaceAttributes(new L.XAttribute(Name(), Text())); return Show(element.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 19:
                    Step(where + " Elements", () =>
                    {
                        var b = new StringBuilder();
                        foreach (L.XElement e in container.Elements()) b.Append(Show(e.Name.ToString())).Append(',');
                        b.Append('|');
                        foreach (L.XElement e in container.Descendants()) b.Append(e.Name.LocalName).Append(',');
                        b.Append('|');
                        foreach (L.XElement e in container.Elements(Name())) b.Append(e.Name.LocalName).Append(',');
                        return b.ToString();
                    });
                    break;
                case 20:
                    Step(where + " Navigate", () =>
                    {
                        if (node == null) return Describe(target.Parent) + " " + (target.Document != null);
                        var b = new StringBuilder();
                        b.Append(Describe(node.Parent)).Append(';').Append(Describe(node.NextNode)).Append(';').Append(Describe(node.PreviousNode)).Append(';');
                        int n = 0;
                        foreach (L.XNode x in node.NodesAfterSelf()) n++;
                        foreach (L.XElement x in node.ElementsBeforeSelf()) n += 10;
                        foreach (L.XElement x in node.Ancestors()) n += 100;
                        b.Append(n).Append(';').Append(node.Document != null);
                        return b.ToString();
                    });
                    break;
                case 21:
                    Step(where + " Convert", () =>
                    {
                        if (attribute != null)
                            return Pick(0, 1, 2, 3, 4, 5, 6, 7) switch
                            {
                                0 => ((int)attribute).ToString(),
                                1 => ((double)attribute).ToString("R"),
                                2 => ((bool)attribute).ToString(),
                                3 => ((decimal)attribute).ToString(),
                                4 => ((long?)attribute)?.ToString() ?? "null",
                                5 => ((uint)attribute).ToString(),
                                6 => ((float)attribute).ToString("R"),
                                _ => (string)attribute,
                            };
                        L.XElement e = element;
                        return Pick(0, 1, 2, 3, 4) switch
                        {
                            0 => ((int?)e)?.ToString() ?? "null",
                            1 => ((double)e).ToString("R"),
                            2 => ((bool?)e)?.ToString() ?? "null",
                            3 => ((ulong)e).ToString(),
                            _ => Show((string)e),
                        };
                    });
                    break;
                case 22:
                    Step(where + " Namespaces", () =>
                    {
                        var b = new StringBuilder();
                        b.Append(element.GetDefaultNamespace().NamespaceName).Append(';');
                        b.Append(element.GetNamespaceOfPrefix(Pick("p", "q", "xml", "xmlns"))?.NamespaceName ?? "null").Append(';');
                        b.Append(element.GetPrefixOfNamespace(Pick("urn:a", "urn:b", "urn:d", "http://www.w3.org/XML/1998/namespace")) ?? "null");
                        return b.ToString();
                    });
                    break;
                case 23: Step(where + " Name=", () => { L.XName n = Name(); if (element == null) return "-"; element.Name = n; return Show(element.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 24: { string expanded = Pick("{urn:a}x", "x", "{}x", "{urn:a}", "{x", "", "{urn:b}1y", "p:x"); Step("XName.Get " + expanded, () => L.XName.Get(expanded).ToString()); break; }
                case 25:
                {
                    L.XObject other = all[r.Next(all.Count)];
                    Step(where + " DeepEquals/Order #" + all.IndexOf(other), () =>
                    {
                        if (node == null || !(other is L.XNode on)) return "-";
                        return L.XNode.DeepEquals(node, on) + " " + L.XNode.CompareDocumentOrder(node, on);
                    });
                    break;
                }
                case 26:
                    Step(where + " Save", () =>
                    {
                        var w = new StringWriter();
                        if (root is L.XDocument d) d.Save(w, (L.SaveOptions)r.Next(4)); else ((L.XElement)root).Save(w, (L.SaveOptions)r.Next(4));
                        return Show(w.ToString());
                    });
                    break;
                case 27:
                    Step(where + " WriteTo", () =>
                    {
                        if (node == null) return "-";
                        var output = new StringBuilder();
                        using (X.XmlWriter w = X.XmlWriter.Create(output, new X.XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = X.ConformanceLevel.Auto, Indent = r.Next(2) == 0 }))
                            node.WriteTo(w);
                        return Show(output.ToString());
                    });
                    break;
                case 28:
                    Step(where + " LineInfo", () =>
                    {
                        var info = (X.IXmlLineInfo)target;
                        return info.HasLineInfo() + " " + info.LineNumber + " " + info.LinePosition;
                    });
                    break;
                case 29: Step(where + " Flags", () => element == null ? "-" : element.IsEmpty + " " + element.HasElements + " " + element.HasAttributes + " " + (element.FirstAttribute?.Name.ToString() ?? "-") + " " + (element.LastNode == null ? "-" : Describe(element.LastNode))); break;
                case 30: Step(where + " Copy", () => { if (element == null) return "-"; var copy = new L.XElement(element); return L.XNode.DeepEquals(copy, element) + " " + Show(copy.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 31: Step(where + " Attribute", () => { L.XAttribute a = element?.Attribute(Name()); return a == null ? "null" : Show(a.ToString()) + " " + a.IsNamespaceDeclaration + " " + Describe(a.NextAttribute) + " " + Describe(a.PreviousAttribute); }); break;
                case 32: Step(where + " Element", () => Describe(container.Element(Name()))); break;
                case 33:
                    Step(where + " DescendantNodes", () =>
                    {
                        var b = new StringBuilder();
                        foreach (L.XNode n in container.DescendantNodes()) b.Append((int)n.NodeType).Append(',');
                        if (container is L.XElement ce) foreach (L.XElement e in ce.DescendantsAndSelf()) b.Append(e.Name.LocalName[0]);
                        if (container is L.XElement ce2) foreach (L.XElement e in ce2.AncestorsAndSelf()) b.Append('^');
                        return b.ToString();
                    });
                    break;
                case 34:
                    Step(where + " InDocumentOrder", () =>
                    {
                        var list = new List<L.XElement>();
                        foreach (L.XElement e in root.Descendants()) list.Insert(0, e);
                        var b = new StringBuilder();
                        foreach (L.XElement e in L.Extensions.InDocumentOrder(list)) b.Append(e.Name.LocalName).Append(',');
                        return b.ToString();
                    });
                    break;
                case 35: Step(where + " Remove sequence", () => { var list = new List<L.XElement>(); foreach (L.XElement e in container.Elements()) list.Add(e); L.Extensions.Remove(list); return Show(root.ToString(L.SaveOptions.DisableFormatting)); }); break;
                case 36: Step(where + " Declaration", () => root is L.XDocument d ? Show(d.Declaration?.ToString() ?? "null") + " " + Describe(d.Root) : "-"); break;
                case 37: Step(where + " new XAttribute", () => { var a = new L.XAttribute(Name(), Text()); element.Add(a); return Show(a.ToString()); }); break;
                case 38: Step(where + " Parse fragment", () => Show(L.XElement.Parse(Pick("<a/>", "<a>1</a>", "<a", "<p:a/>", "<a xmlns='urn:a'><b/></a>", " <a/> ", "<a/><b/>")).ToString())); break;
                default: Step(where + " ToString(indent)", () => Show(root.ToString())); break;
            }
        }
        return trace.ToString();
    }
}
