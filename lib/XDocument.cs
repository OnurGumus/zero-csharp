// LINQ to XML: .NET's System.Xml.Linq, so code written against it compiles
// here and on .NET alike.
//
//   XDocument doc = XDocument.Parse(text);
//   foreach (XElement book in doc.Root.Elements("book"))
//       Console.WriteLine((string)book.Element("title") + " " + (int)book.Attribute("year"));
//   doc.Root.Add(new XElement("book", new XAttribute("id", 3)));
//   string saved = doc.ToString();
//
// Ported from .NET's System.Private.Xml.Linq (MIT; lib/THIRD-PARTY-NOTICES.txt):
// the node classes, XName and XNamespace, the Extensions class, and the
// messages. It reads with lib/'s XmlReader and writes with its XmlWriter.
// scripts/xml-check compares it with .NET 11 over random trees, random
// documents and random changes: the text, every query's answer, line info,
// and each exception's type and message.
//
// What differs from .NET:
// - XName and XNamespace are atomized in plain dictionaries made under
//   ObjectAllocator.Lasting() and kept for the whole program (.NET keeps them
//   in tables of weak references, which zero mode doesn't have).
// - No Changed and Changing events (zerocore's delegates don't combine), no
//   XStreamingElement, no XPath, no CreateReader or CreateWriter, no Load or
//   Save with a file name or URI, no async methods.
// - No DateTime, DateTimeOffset, TimeSpan or Guid conversions; a DateTime
//   given as content is written with its ToString().
// - Annotations are found with Annotation<T>, Annotations<T> and
//   RemoveAnnotations<T>; the overloads that take a Type aren't here.
// - XObject, XName, XNamespace and XDeclaration implement ISpanFormattable
//   (giving ToString), so $"{node}" builds in zero mode, whose interpolation
//   takes only that.
// - Document order (InDocumentOrder) sorts with an insertion sort.
#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace System.Xml.Linq
{
    // From BaseUriAnnotation.cs
    internal sealed class BaseUriAnnotation
    {
        internal string baseUri;

        public BaseUriAnnotation(string baseUri)
        {
            this.baseUri = baseUri;
        }
    }

    // From Extensions.cs
        public static class Extensions
    {
                public static IEnumerable<XAttribute> Attributes(this IEnumerable<XElement?> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetAttributes(source, null);
        }

                public static IEnumerable<XAttribute> Attributes(this IEnumerable<XElement?> source, XName? name)
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetAttributes(source, name) : XAttribute.EmptySequence;
        }

                public static IEnumerable<XElement> Ancestors<T>(this IEnumerable<T?> source) where T : XNode
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetAncestors(source, null, false);
        }

                public static IEnumerable<XElement> Ancestors<T>(this IEnumerable<T?> source, XName? name) where T : XNode
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetAncestors(source, name, false) : XElement.EmptySequence;
        }

                public static IEnumerable<XElement> AncestorsAndSelf(this IEnumerable<XElement?> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetAncestors(source, null, true);
        }

                public static IEnumerable<XElement> AncestorsAndSelf(this IEnumerable<XElement?> source, XName? name)
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetAncestors(source, name, true) : XElement.EmptySequence;
        }

                public static IEnumerable<XNode> Nodes<T>(this IEnumerable<T?> source) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return NodesIterator(source);
        }

        private static IEnumerable<XNode> NodesIterator<T>(IEnumerable<T?> source) where T : XContainer
        {
            foreach (XContainer? root in source)
            {
                if (root != null)
                {
                    XNode? n = root.LastNode;
                    if (n != null)
                    {
                        do
                        {
                            n = n.next!;
                            yield return n;
                        } while (n.parent == root && n != root.content);
                    }
                }
            }
        }

                public static IEnumerable<XNode> DescendantNodes<T>(this IEnumerable<T?> source) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetDescendantNodes(source, false);
        }

                public static IEnumerable<XElement> Descendants<T>(this IEnumerable<T?> source) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetDescendants(source, null, false);
        }

                public static IEnumerable<XElement> Descendants<T>(this IEnumerable<T?> source, XName? name) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetDescendants(source, name, false) : XElement.EmptySequence;
        }

                public static IEnumerable<XNode> DescendantNodesAndSelf(this IEnumerable<XElement?> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetDescendantNodes(source, true);
        }

                public static IEnumerable<XElement> DescendantsAndSelf(this IEnumerable<XElement?> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetDescendants(source, null, true);
        }

                public static IEnumerable<XElement> DescendantsAndSelf(this IEnumerable<XElement?> source, XName? name)
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetDescendants(source, name, true) : XElement.EmptySequence;
        }

                public static IEnumerable<XElement> Elements<T>(this IEnumerable<T?> source) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return GetElements(source, null);
        }

                public static IEnumerable<XElement> Elements<T>(this IEnumerable<T?> source, XName? name) where T : XContainer
        {
            ArgumentNullException.ThrowIfNull(source);

            return name != null ? GetElements(source, name) : XElement.EmptySequence;
        }

                public static IEnumerable<T> InDocumentOrder<T>(this IEnumerable<T> source) where T : XNode?
        {
            ArgumentNullException.ThrowIfNull(source);

            return DocumentOrderIterator<T>(source);
        }

        private static IEnumerable<T> DocumentOrderIterator<T>(IEnumerable<T> source) where T : XNode?
        {
            int count;
            T[] items = XLinqHelpers.ToArray(source, out count);
            if (count > 0)
            {
                XLinqHelpers.Sort(items, count, XNode.DocumentOrderComparer);
                for (int i = 0; i != count; ++i) yield return items[i];
            }
        }

                public static void Remove(this IEnumerable<XAttribute?> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            int count;
            XAttribute?[] attributes = XLinqHelpers.ToArray(source, out count);
            for (int i = 0; i < count; i++)
            {
                attributes[i]?.Remove();
            }
        }

                public static void Remove<T>(this IEnumerable<T?> source) where T : XNode
        {
            ArgumentNullException.ThrowIfNull(source);

            int count;
            T?[] nodes = XLinqHelpers.ToArray(source, out count);
            for (int i = 0; i < count; i++)
            {
                nodes[i]?.Remove();
            }
        }

        private static IEnumerable<XAttribute> GetAttributes(IEnumerable<XElement?> source, XName? name)
        {
            foreach (XElement? e in source)
            {
                if (e != null)
                {
                    XAttribute? a = e.lastAttr;
                    if (a != null)
                    {
                        do
                        {
                            a = a.next!;
                            if (name == null || a.name == name) yield return a;
                        } while (a.parent == e && a != e.lastAttr);
                    }
                }
            }
        }

        private static IEnumerable<XElement> GetAncestors<T>(IEnumerable<T?> source, XName? name, bool self) where T : XNode
        {
            foreach (XNode? node in source)
            {
                if (node != null)
                {
                    XElement? e = (self ? node : node.parent) as XElement;
                    while (e != null)
                    {
                        if (name == null || e.name == name) yield return e;
                        e = e.parent as XElement;
                    }
                }
            }
        }

        private static IEnumerable<XNode> GetDescendantNodes<T>(IEnumerable<T?> source, bool self) where T : XContainer
        {
            foreach (XContainer? root in source)
            {
                if (root != null)
                {
                    if (self) yield return root;
                    XNode? n = root;
                    while (true)
                    {
                        XContainer? c = n as XContainer;
                        XNode? first;
                        if (c != null && (first = c.FirstNode) != null)
                        {
                            n = first;
                        }
                        else
                        {
                            while (n != null && n != root && n == n.parent!.content) n = n.parent;
                            if (n == null || n == root) break;
                            n = n.next!;
                        }
                        yield return n;
                    }
                }
            }
        }

        private static IEnumerable<XElement> GetDescendants<T>(IEnumerable<T?> source, XName? name, bool self) where T : XContainer
        {
            foreach (XContainer? root in source)
            {
                if (root != null)
                {
                    if (self)
                    {
                        XElement e = (XElement)root;
                        if (name == null || e.name == name) yield return e;
                    }
                    XNode? n = root;
                    XContainer? c = root;
                    while (true)
                    {
                        if (c != null && c.content is XNode)
                        {
                            n = ((XNode)c.content).next;
                        }
                        else
                        {
                            while (n != null && n != root && n == n.parent!.content) n = n.parent;
                            if (n == null || n == root) break;
                            n = n.next;
                        }
                        XElement? e = n as XElement;
                        if (e != null && (name == null || e.name == name)) yield return e;
                        c = e;
                    }
                }
            }
        }

        private static IEnumerable<XElement> GetElements<T>(IEnumerable<T?> source, XName? name) where T : XContainer
        {
            foreach (XContainer? root in source)
            {
                if (root != null)
                {
                    XNode? n = root.content as XNode;
                    if (n != null)
                    {
                        do
                        {
                            n = n.next!;
                            XElement? e = n as XElement;
                            if (e != null && (name == null || e.name == name)) yield return e;
                        } while (n.parent == root && n != root.content);
                    }
                }
            }
        }
    }

    // From LineInfoAnnotation.cs
        internal class LineInfoAnnotation
    {
        internal int lineNumber;
        internal int linePosition;

        public LineInfoAnnotation(int lineNumber, int linePosition)
        {
            this.lineNumber = lineNumber;
            this.linePosition = linePosition;
        }
    }

    // From LineInfoEndElementAnnotation.cs
        internal sealed class LineInfoEndElementAnnotation : LineInfoAnnotation
    {
        public LineInfoEndElementAnnotation(int lineNumber, int linePosition)
            : base(lineNumber, linePosition)
        { }
    }

    // From XAttribute.cs
    public class XAttribute : XObject
    {
                public static IEnumerable<XAttribute> EmptySequence
        {
            get
            {
                return Array.Empty<XAttribute>();
            }
        }

        internal XAttribute? next;
        internal XName name;
        internal string value;

                public XAttribute(XName name, object value)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(value);

            string s = XContainer.GetStringValue(value);
            ValidateAttribute(name, s);
            this.name = name;
            this.value = s;
        }

                public XAttribute(XAttribute other)
        {
            ArgumentNullException.ThrowIfNull(other);

            name = other.name;
            value = other.value;
        }

                public bool IsNamespaceDeclaration
        {
            get
            {
                string namespaceName = name.NamespaceName;
                if (namespaceName.Length == 0)
                {
                    return name.LocalName == "xmlns";
                }
                return (object)namespaceName == (object)XNamespace.xmlnsPrefixNamespace;
            }
        }

                public XName Name
        {
            get { return name; }
        }

                public XAttribute? NextAttribute
        {
            get { return parent != null && ((XElement)parent).lastAttr != this ? next : null; }
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Attribute;
            }
        }

                public XAttribute? PreviousAttribute
        {
            get
            {
                if (parent == null) return null;
                XAttribute a = ((XElement)parent).lastAttr!;
                while (a.next != this)
                {
                    a = a.next!;
                }
                return a != ((XElement)parent).lastAttr ? a : null;
            }
        }

                public string Value
        {
            get
            {
                return value;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                ValidateAttribute(name, value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                this.value = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public void Remove()
        {
            if (parent == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingParent);
            ((XElement)parent).RemoveAttribute(this);
        }

                public void SetValue(object value)
        {
            ArgumentNullException.ThrowIfNull(value);

            Value = XContainer.GetStringValue(value);
        }

                public override string ToString()
        {
            using (StringWriter sw = new StringWriter(CultureInfo.InvariantCulture))
            {
                XmlWriterSettings ws = new XmlWriterSettings();
                ws.ConformanceLevel = ConformanceLevel.Fragment;
                using (XmlWriter w = XmlWriter.Create(sw, ws))
                {
                    w.WriteAttributeString(GetPrefixOfNamespace(name.Namespace), name.LocalName, name.NamespaceName, value);
                }
                return new string(sw.ToString().AsSpan().Trim());
            }
        }

        public static explicit operator string?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return attribute.value;
        }

                        public static explicit operator bool(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToBoolean(attribute.value.ToLowerInvariant());
        }

        public static explicit operator bool?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToBoolean(attribute.value.ToLowerInvariant());
        }

                        public static explicit operator int(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToInt32(attribute.value);
        }

        public static explicit operator int?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToInt32(attribute.value);
        }

                        public static explicit operator uint(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToUInt32(attribute.value);
        }

        public static explicit operator uint?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToUInt32(attribute.value);
        }

                        public static explicit operator long(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToInt64(attribute.value);
        }

        public static explicit operator long?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToInt64(attribute.value);
        }

                        public static explicit operator ulong(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToUInt64(attribute.value);
        }

        public static explicit operator ulong?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToUInt64(attribute.value);
        }

                        public static explicit operator float(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToSingle(attribute.value);
        }

        public static explicit operator float?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToSingle(attribute.value);
        }

                        public static explicit operator double(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToDouble(attribute.value);
        }

        public static explicit operator double?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToDouble(attribute.value);
        }

                        public static explicit operator decimal(XAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            return XLinqConvert.ToDecimal(attribute.value);
        }

        public static explicit operator decimal?(XAttribute? attribute)
        {
            if (attribute == null) return null;
            return XLinqConvert.ToDecimal(attribute.value);
        }


        internal int GetDeepHashCode()
        {
            return name.GetHashCode() ^ value.GetHashCode();
        }

        internal string? GetPrefixOfNamespace(XNamespace ns)
        {
            string namespaceName = ns.NamespaceName;
            if (namespaceName.Length == 0) return "";
            if (parent != null) return ((XElement)parent).GetPrefixOfNamespace(ns);
            if ((object)namespaceName == (object)XNamespace.xmlPrefixNamespace) return "xml";
            if ((object)namespaceName == (object)XNamespace.xmlnsPrefixNamespace) return "xmlns";
            return null;
        }

        private static void ValidateAttribute(XName name, string value)
        {
            // The following constraints apply for namespace declarations:
            string namespaceName = name.NamespaceName;
            if ((object)namespaceName == (object)XNamespace.xmlnsPrefixNamespace)
            {
                if (value.Length == 0)
                {
                    // The empty namespace name can only be declared by
                    // the default namespace declaration
                    throw new ArgumentException(LinqSR.Format(LinqSR.Argument_NamespaceDeclarationPrefixed, name.LocalName));
                }
                else if (value == XNamespace.xmlPrefixNamespace)
                {
                    // 'http://www.w3.org/XML/1998/namespace' can only
                    // be declared by the 'xml' prefix namespace declaration.
                    if (name.LocalName != "xml") throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXml);
                }
                else if (value == XNamespace.xmlnsPrefixNamespace)
                {
                    // 'http://www.w3.org/2000/xmlns/' must not be declared
                    // by any namespace declaration.
                    throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXmlns);
                }
                else
                {
                    string localName = name.LocalName;
                    if (localName == "xml")
                    {
                        // No other namespace name can be declared by the 'xml'
                        // prefix namespace declaration.
                        throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXml);
                    }
                    else if (localName == "xmlns")
                    {
                        // The 'xmlns' prefix must not be declared.
                        throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXmlns);
                    }
                }
            }
            else if (namespaceName.Length == 0 && name.LocalName == "xmlns")
            {
                if (value == XNamespace.xmlPrefixNamespace)
                {
                    // 'http://www.w3.org/XML/1998/namespace' can only
                    // be declared by the 'xml' prefix namespace declaration.
                    throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXml);
                }
                else if (value == XNamespace.xmlnsPrefixNamespace)
                {
                    // 'http://www.w3.org/2000/xmlns/' must not be declared
                    // by any namespace declaration.
                    throw new ArgumentException(LinqSR.Argument_NamespaceDeclarationXmlns);
                }
            }
        }
    }

    // From XCData.cs
        public class XCData : XText
    {
                public XCData(string value) : base(value) { }

                public XCData(XCData other) : base(other) { }

        internal XCData(XmlReader r) : base(r) { }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.CDATA;
            }
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteCData(text);
        }

        internal override XNode CloneNode()
        {
            return new XCData(this);
        }
    }

    // From XComment.cs
        public class XComment : XNode
    {
        internal string value;

                public XComment(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            this.value = value;
        }

                public XComment(XComment other)
        {
            ArgumentNullException.ThrowIfNull(other);

            this.value = other.value;
        }

        internal XComment(XmlReader r)
        {
            value = r.Value;
            r.Read();
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Comment;
            }
        }

                public string Value
        {
            get
            {
                return value;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                this.value = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteComment(value);
        }

        internal override XNode CloneNode()
        {
            return new XComment(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            XComment? other = node as XComment;
            return other != null && value == other.value;
        }

        internal override int GetDeepHashCode()
        {
            return value.GetHashCode();
        }
    }

    // From XContainer.cs
        public abstract class XContainer : XNode
    {
        internal object? content;

        internal XContainer() { }

        internal XContainer(XContainer other)
        {
            ArgumentNullException.ThrowIfNull(other);

            if (other.content is string)
            {
                this.content = other.content;
            }
            else
            {
                XNode? n = (XNode?)other.content;
                if (n != null)
                {
                    do
                    {
                        n = n.next!;
                        AppendNodeSkipNotify(n.CloneNode());
                    } while (n != other.content);
                }
            }
        }

                public XNode? FirstNode
        {
            get
            {
                return LastNode?.next;
            }
        }

                public XNode? LastNode
        {
            get
            {
                if (content == null) return null;
                XNode? n = content as XNode;
                if (n != null) return n;
                string? s = content as string;
                if (s != null)
                {
                    if (s.Length == 0) return null;
                    XText t = new XText(s);
                    t.parent = this;
                    t.next = t;
                    content = t; // .NET: Interlocked.CompareExchange(ref content, t, s)
                }
                return (XNode)content;
            }
        }

                public void Add(object? content)
        {
            if (SkipNotify())
            {
                AddContentSkipNotify(content);
                return;
            }
            if (content == null) return;
            XNode? n = content as XNode;
            if (n != null)
            {
                AddNode(n);
                return;
            }
            string? s = content as string;
            if (s != null)
            {
                AddString(s);
                return;
            }
            XAttribute? a = content as XAttribute;
            if (a != null)
            {
                AddAttribute(a);
                return;
            }
            object?[]? o = content as object?[];
            if (o != null)
            {
                foreach (object? obj in o) Add(obj);
                return;
            }
            IEnumerable? e = content as IEnumerable;
            if (e != null)
            {
                foreach (object? obj in e) Add(obj);
                return;
            }
            AddString(GetStringValue(content));
        }

                public void Add(params object?[] content)
        {
            Add((object)content);
        }

                public void AddFirst(object? content)
        {
            new Inserter(this, null).Add(content);
        }

                public void AddFirst(params object?[] content)
        {
            AddFirst((object)content);
        }


                public IEnumerable<XNode> DescendantNodes()
        {
            return GetDescendantNodes(false);
        }

                public IEnumerable<XElement> Descendants()
        {
            return GetDescendants(null, false);
        }

                public IEnumerable<XElement> Descendants(XName? name)
        {
            return name != null ? GetDescendants(name, false) : XElement.EmptySequence;
        }

                public XElement? Element(XName name)
        {
            XNode? n = content as XNode;
            if (n != null)
            {
                do
                {
                    n = n.next!;
                    XElement? e = n as XElement;
                    if (e != null && e.name == name) return e;
                } while (n != content);
            }
            return null;
        }

                public IEnumerable<XElement> Elements()
        {
            return GetElements(null);
        }

                public IEnumerable<XElement> Elements(XName? name)
        {
            return name != null ? GetElements(name) : XElement.EmptySequence;
        }

                public IEnumerable<XNode> Nodes()
        {
            XNode? n = LastNode;
            if (n != null)
            {
                do
                {
                    n = n.next!;
                    yield return n;
                } while (n.parent == this && n != content);
            }
        }

                public void RemoveNodes()
        {
            if (SkipNotify())
            {
                RemoveNodesSkipNotify();
                return;
            }
            while (content != null)
            {
                string? s = content as string;
                if (s != null)
                {
                    if (s.Length > 0)
                    {
                        ConvertTextToNode();
                    }
                    else
                    {
                        if (this is XElement)
                        {
                            // Change in the serialization of an empty element:
                            // from start/end tag pair to empty tag
                            NotifyChanging(this, XObjectChangeEventArgs.Value);
                            if ((object)s != (object)content) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
                            content = null;
                            NotifyChanged(this, XObjectChangeEventArgs.Value);
                        }
                        else
                        {
                            content = null;
                        }
                    }
                }
                XNode? last = content as XNode;
                if (last != null)
                {
                    XNode n = last.next!;
                    NotifyChanging(n, XObjectChangeEventArgs.Remove);
                    if (last != content || n != last.next) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
                    if (n != last)
                    {
                        last.next = n.next;
                    }
                    else
                    {
                        content = null;
                    }
                    n.parent = null;
                    n.next = null;
                    NotifyChanged(n, XObjectChangeEventArgs.Remove);
                }
            }
        }

                public void ReplaceNodes(object? content)
        {
            content = GetContentSnapshot(content);
            RemoveNodes();
            Add(content);
        }

                public void ReplaceNodes(params object?[] content)
        {
            ReplaceNodes((object)content);
        }

        internal virtual void AddAttribute(XAttribute a)
        {
        }

        internal virtual void AddAttributeSkipNotify(XAttribute a)
        {
        }

        internal void AddContentSkipNotify(object? content)
        {
            if (content == null) return;
            XNode? n = content as XNode;
            if (n != null)
            {
                AddNodeSkipNotify(n);
                return;
            }
            string? s = content as string;
            if (s != null)
            {
                AddStringSkipNotify(s);
                return;
            }
            XAttribute? a = content as XAttribute;
            if (a != null)
            {
                AddAttributeSkipNotify(a);
                return;
            }
            object?[]? o = content as object?[];
            if (o != null)
            {
                foreach (object? obj in o) AddContentSkipNotify(obj);
                return;
            }
            IEnumerable? e = content as IEnumerable;
            if (e != null)
            {
                foreach (object? obj in e) AddContentSkipNotify(obj);
                return;
            }
            AddStringSkipNotify(GetStringValue(content));
        }

        internal void AddNode(XNode n)
        {
            ValidateNode(n, this);
            if (n.parent != null)
            {
                n = n.CloneNode();
            }
            else
            {
                XNode p = this;
                while (p.parent != null) p = p.parent;
                if (n == p) n = n.CloneNode();
            }
            ConvertTextToNode();
            AppendNode(n);
        }

        internal void AddNodeSkipNotify(XNode n)
        {
            ValidateNode(n, this);
            if (n.parent != null)
            {
                n = n.CloneNode();
            }
            else
            {
                XNode p = this;
                while (p.parent != null) p = p.parent;
                if (n == p) n = n.CloneNode();
            }
            ConvertTextToNode();
            AppendNodeSkipNotify(n);
        }

        internal void AddString(string s)
        {
            ValidateString(s);
            if (content == null)
            {
                if (s.Length > 0)
                {
                    AppendNode(new XText(s));
                }
                else
                {
                    if (this is XElement)
                    {
                        // Change in the serialization of an empty element:
                        // from empty tag to start/end tag pair
                        NotifyChanging(this, XObjectChangeEventArgs.Value);
                        if (content != null) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
                        content = s;
                        NotifyChanged(this, XObjectChangeEventArgs.Value);
                    }
                    else
                    {
                        content = s;
                    }
                }
            }
            else if (s.Length > 0)
            {
                ConvertTextToNode();
                XText? tn = content as XText;
                if (tn != null && !(tn is XCData))
                {
                    tn.Value += s;
                }
                else
                {
                    AppendNode(new XText(s));
                }
            }
        }

        internal void AddStringSkipNotify(string s)
        {
            ValidateString(s);
            if (content == null)
            {
                content = s;
            }
            else if (s.Length > 0)
            {
                string? stringContent = content as string;
                if (stringContent != null)
                {
                    content = stringContent + s;
                }
                else
                {
                    XText? tn = content as XText;
                    if (tn != null && !(tn is XCData))
                    {
                        tn.text += s;
                    }
                    else
                    {
                        AppendNodeSkipNotify(new XText(s));
                    }
                }
            }
        }

        internal void AppendNode(XNode n)
        {
            bool notify = NotifyChanging(n, XObjectChangeEventArgs.Add);
            if (n.parent != null) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
            AppendNodeSkipNotify(n);
            if (notify) NotifyChanged(n, XObjectChangeEventArgs.Add);
        }

        internal void AppendNodeSkipNotify(XNode n)
        {
            n.parent = this;
            if (content == null || content is string)
            {
                n.next = n;
            }
            else
            {
                XNode x = (XNode)content;
                n.next = x.next;
                x.next = n;
            }
            content = n;
        }

        internal override void AppendText(StringBuilder sb)
        {
            string? s = content as string;
            if (s != null)
            {
                sb.Append(s);
            }
            else
            {
                XNode? n = (XNode?)content;
                if (n != null)
                {
                    do
                    {
                        n = n.next!;
                        n.AppendText(sb);
                    } while (n != content);
                }
            }
        }

        private string? GetTextOnly()
        {
            if (content == null) return null;
            string? s = content as string;
            if (s == null)
            {
                XNode n = (XNode)content;
                do
                {
                    n = n.next!;
                    if (n.NodeType != XmlNodeType.Text) return null;
                    s += ((XText)n).Value;
                } while (n != content);
            }
            return s;
        }

        private string CollectText(ref XNode? n)
        {
            string s = "";
            while (n != null && n.NodeType == XmlNodeType.Text)
            {
                s += ((XText)n).Value;
                n = n != content ? n.next : null;
            }
            return s;
        }

        internal bool ContentsEqual(XContainer e)
        {
            if (content == e.content) return true;
            string? s = GetTextOnly();
            if (s != null) return s == e.GetTextOnly();
            XNode? n1 = content as XNode;
            XNode? n2 = e.content as XNode;
            if (n1 != null && n2 != null)
            {
                n1 = n1.next;
                n2 = n2.next;
                while (true)
                {
                    if (CollectText(ref n1) != e.CollectText(ref n2)) break;
                    if (n1 == null && n2 == null) return true;
                    if (n1 == null || n2 == null || !n1.DeepEquals(n2)) break;
                    n1 = n1 != content ? n1.next : null;
                    n2 = n2 != e.content ? n2.next : null;
                }
            }
            return false;
        }

        internal int ContentsHashCode()
        {
            string? s = GetTextOnly();
            if (s != null) return s.GetHashCode();
            int h = 0;
            XNode? n = content as XNode;
            if (n != null)
            {
                do
                {
                    n = n.next;
                    string text = CollectText(ref n);
                    if (text.Length > 0)
                    {
                        h ^= text.GetHashCode();
                    }
                    if (n == null) break;
                    h ^= n.GetDeepHashCode();
                } while (n != content);
            }
            return h;
        }

        internal void ConvertTextToNode()
        {
            string? s = content as string;
            if (!string.IsNullOrEmpty(s))
            {
                XText t = new XText(s);
                t.parent = this;
                t.next = t;
                content = t;
            }
        }

        internal IEnumerable<XNode> GetDescendantNodes(bool self)
        {
            if (self) yield return this;
            XNode n = this;
            while (true)
            {
                XContainer? c = n as XContainer;
                XNode? first;
                if (c != null && (first = c.FirstNode) != null)
                {
                    n = first;
                }
                else
                {
                    while (n != null && n != this && n == n.parent!.content) n = n.parent;
                    if (n == null || n == this) break;
                    n = n.next!;
                }
                yield return n;
            }
        }

        internal IEnumerable<XElement> GetDescendants(XName? name, bool self)
        {
            if (self)
            {
                XElement e = (XElement)this;
                if (name == null || e.name == name) yield return e;
            }
            XNode n = this;
            XContainer? c = this;
            while (true)
            {
                if (c != null && c.content is XNode)
                {
                    n = ((XNode)c.content).next!;
                }
                else
                {
                    while (n != this && n == n.parent!.content) n = n.parent;
                    if (n == this) break;
                    n = n.next!;
                }
                XElement? e = n as XElement;
                if (e != null && (name == null || e.name == name)) yield return e;
                c = e;
            }
        }

        private IEnumerable<XElement> GetElements(XName? name)
        {
            XNode? n = content as XNode;
            if (n != null)
            {
                do
                {
                    n = n.next!;
                    XElement? e = n as XElement;
                    if (e != null && (name == null || e.name == name)) yield return e;
                } while (n.parent == this && n != content);
            }
        }

        internal static string GetStringValue(object value)
        {
            string? s = value switch
            {
                string stringValue => stringValue,
                int intValue => XLinqConvert.ToString(intValue),
                double doubleValue => XLinqConvert.ToString(doubleValue),
                long longValue => XLinqConvert.ToString(longValue),
                float floatValue => XLinqConvert.ToString(floatValue),
                decimal decimalValue => XLinqConvert.ToString(decimalValue),
                short shortValue => XLinqConvert.ToString(shortValue),
                sbyte sbyteValue => XLinqConvert.ToString(sbyteValue),
                bool boolValue => XLinqConvert.ToString(boolValue),
                XObject => throw new ArgumentException(LinqSR.Argument_XObjectValue),
                _ => value.ToString()
            };

            if (s == null) throw new ArgumentException(LinqSR.Argument_ConvertToString);
            return s;
        }

        internal void ReadContentFrom(XmlReader r)
        {
            if (r.ReadState != ReadState.Interactive) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedInteractive);

            ContentReader cr = new ContentReader(this);
            while (cr.ReadContentFrom(this, r) && r.Read()) ;

            // Materialize any text still buffered when the reader stops at end-of-input rather
            // than a matching EndElement (e.g. document-level trailing whitespace on an XDocument).
            cr.FlushBufferedText();
        }

        internal void ReadContentFrom(XmlReader r, LoadOptions o)
        {
            if ((o & (LoadOptions.SetBaseUri | LoadOptions.SetLineInfo)) == 0)
            {
                ReadContentFrom(r);
                return;
            }
            if (r.ReadState != ReadState.Interactive) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedInteractive);

            ContentReader cr = new ContentReader(this, r, o);
            while (cr.ReadContentFromContainer(this, r) && r.Read()) ;

            // Materialize any text still buffered when the reader stops at end-of-input rather
            // than a matching EndElement (e.g. document-level trailing whitespace on an XDocument).
            cr.FlushBufferedText();
        }

        private sealed class ContentReader
        {
            private NamespaceCache _eCache;
            private NamespaceCache _aCache;
            private readonly IXmlLineInfo? _lineInfo;
            [ScopeSafe("a ContentReader is made for one Add/ReadContentFrom call (XDocument.cs: `new ContentReader(this, ...)`) and ends with it", nameof(ReadContentFrom), nameof(ReadContentFromContainer))]
            private XContainer _currentContainer;
            private string? _baseUri;
            private string? _textValue;
            [ScopeSafe("a ContentReader is made for one Add/ReadContentFrom call and ends with it", nameof(BufferText))]
            private StringBuilder? _textBuffer;

            public ContentReader(XContainer rootContainer)
            {
                _currentContainer = rootContainer;
            }

            public ContentReader(XContainer rootContainer, XmlReader r, LoadOptions o)
            {
                _currentContainer = rootContainer;
                _baseUri = (o & LoadOptions.SetBaseUri) != 0 ? r.BaseURI : null;
                _lineInfo = (o & LoadOptions.SetLineInfo) != 0 ? r as IXmlLineInfo : null;
            }

            private void BufferText(string value)
            {
                if (_textBuffer is not null)
                {
                    _textBuffer.Append(value);
                }
                else if (_textValue is null)
                {
                    _textValue = value;
                }
                else
                {
                    _textBuffer = new StringBuilder(_textValue).Append(value);
                    _textValue = null;
                }
            }

            // A single text node is retained as its original string. Consecutive text nodes are
            // promoted to a StringBuilder and materialized in one pass rather than being
            // concatenated one chunk at a time. Some readers (notably the one used by
            // DataContractSerializer over a stream) deliver a single logical text value as many
            // small text nodes; appending each of them individually via AddStringSkipNotify
            // concatenates immutable strings and degrades to O(n^2). Every read loop calls this
            // once before handling any non-text node (so document order is preserved) and once
            // more after the loop ends (so trailing buffered text is not lost when the reader
            // stops at end-of-input rather than an EndElement).
            internal void FlushBufferedText()
            {
                if (_textBuffer is StringBuilder buffer)
                {
                    if (buffer.Length > 0)
                    {
                        _currentContainer.AddStringSkipNotify(buffer.ToString());
                    }

                    _textBuffer = null;
                }
                else if (!string.IsNullOrEmpty(_textValue))
                {
                    _currentContainer.AddStringSkipNotify(_textValue);
                }

                _textValue = null;
            }

            public bool ReadContentFrom(XContainer rootContainer, XmlReader r)
            {
                XmlNodeType nodeType = r.NodeType;
                if (nodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    BufferText(r.Value);
                    return true;
                }

                // Any non-text node ends the current run of text, so materialize it first.
                FlushBufferedText();

                switch (nodeType)
                {
                    case XmlNodeType.Element:
                        XElement e = new XElement(_eCache.Get(r.NamespaceURI).GetName(r.LocalName));
                        if (r.MoveToFirstAttribute())
                        {
                            do
                            {
                                e.AppendAttributeSkipNotify(new XAttribute(_aCache.Get(r.Prefix.Length == 0 ? "" : r.NamespaceURI).GetName(r.LocalName), r.Value));
                            } while (r.MoveToNextAttribute());
                            r.MoveToElement();
                        }
                        _currentContainer.AddNodeSkipNotify(e);
                        if (!r.IsEmptyElement)
                        {
                            _currentContainer = e;
                        }
                        break;
                    case XmlNodeType.EndElement:
                        _currentContainer.content ??= "";
                        if (_currentContainer == rootContainer) return false;
                        _currentContainer = _currentContainer.parent!;
                        break;
                    case XmlNodeType.CDATA:
                        _currentContainer.AddNodeSkipNotify(new XCData(r.Value));
                        break;
                    case XmlNodeType.Comment:
                        _currentContainer.AddNodeSkipNotify(new XComment(r.Value));
                        break;
                    case XmlNodeType.ProcessingInstruction:
                        _currentContainer.AddNodeSkipNotify(new XProcessingInstruction(r.Name, r.Value));
                        break;
                    case XmlNodeType.DocumentType:
                        _currentContainer.AddNodeSkipNotify(new XDocumentType(r.LocalName, r.GetAttribute("PUBLIC"), r.GetAttribute("SYSTEM"), r.Value));
                        break;
                    case XmlNodeType.EntityReference:
                        if (!r.CanResolveEntity) throw new InvalidOperationException(LinqSR.InvalidOperation_UnresolvedEntityReference);
                        r.ResolveEntity();
                        break;
                    case XmlNodeType.EndEntity:
                        break;
                    default:
                        throw new InvalidOperationException(LinqSR.Format(LinqSR.InvalidOperation_UnexpectedNodeType, nodeType));
                }
                return true;
            }

            public bool ReadContentFromContainer(XContainer rootContainer, XmlReader r)
            {
                XNode? newNode = null;
                string baseUri = r.BaseURI;
                XmlNodeType nodeType = r.NodeType;

                // Fast path: coalesce a run of adjacent text. Text that must carry its own
                // baseUri or line info can't be coalesced, so it falls through to be created as a
                // standalone XText node in the switch below.
                if (nodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace
                    && !((_baseUri != null && _baseUri != baseUri) || (_lineInfo != null && _lineInfo.HasLineInfo())))
                {
                    BufferText(r.Value);
                    return true;
                }

                // Any other node ends the current run of text, so materialize it first.
                FlushBufferedText();

                switch (nodeType)
                {
                    case XmlNodeType.Element:
                    {
                        XElement e = new XElement(_eCache.Get(r.NamespaceURI).GetName(r.LocalName));
                        if (_baseUri != null && _baseUri != baseUri)
                        {
                            e.SetBaseUri(baseUri);
                        }
                        if (_lineInfo != null && _lineInfo.HasLineInfo())
                        {
                            e.SetLineInfo(_lineInfo.LineNumber, _lineInfo.LinePosition);
                        }
                        if (r.MoveToFirstAttribute())
                        {
                            do
                            {
                                XAttribute a = new XAttribute(_aCache.Get(r.Prefix.Length == 0 ? "" : r.NamespaceURI).GetName(r.LocalName), r.Value);
                                if (_lineInfo != null && _lineInfo.HasLineInfo())
                                {
                                    a.SetLineInfo(_lineInfo.LineNumber, _lineInfo.LinePosition);
                                }
                                e.AppendAttributeSkipNotify(a);
                            } while (r.MoveToNextAttribute());
                            r.MoveToElement();
                        }
                        _currentContainer.AddNodeSkipNotify(e);
                        if (!r.IsEmptyElement)
                        {
                            _currentContainer = e;
                            if (_baseUri != null)
                            {
                                _baseUri = baseUri;
                            }
                        }
                        break;
                    }
                    case XmlNodeType.EndElement:
                    {
                        _currentContainer.content ??= "";
                        // Store the line info of the end element tag.
                        // Note that since we've got EndElement the current container must be an XElement
                        XElement? e = _currentContainer as XElement;
                        Debug.Assert(e != null, "EndElement received but the current container is not an element.");
                        if (e != null && _lineInfo != null && _lineInfo.HasLineInfo())
                        {
                                e.SetEndElementLineInfo(_lineInfo.LineNumber, _lineInfo.LinePosition);
                        }
                        if (_currentContainer == rootContainer) return false;
                        if (_baseUri != null && _currentContainer.HasBaseUri)
                        {
                                _baseUri = _currentContainer.parent!.BaseUri;
                        }
                        _currentContainer = _currentContainer.parent!;
                        break;
                    }
                    case XmlNodeType.Text:
                    case XmlNodeType.SignificantWhitespace:
                    case XmlNodeType.Whitespace:
                        // Only reached for text that needs its own baseUri/line info; plain text
                        // runs are coalesced by the fast path above.
                        newNode = new XText(r.Value);
                        break;
                    case XmlNodeType.CDATA:
                        newNode = new XCData(r.Value);
                        break;
                    case XmlNodeType.Comment:
                        newNode = new XComment(r.Value);
                        break;
                    case XmlNodeType.ProcessingInstruction:
                        newNode = new XProcessingInstruction(r.Name, r.Value);
                        break;
                    case XmlNodeType.DocumentType:
                        newNode = new XDocumentType(r.LocalName, r.GetAttribute("PUBLIC"), r.GetAttribute("SYSTEM"), r.Value);
                        break;
                    case XmlNodeType.EntityReference:
                        if (!r.CanResolveEntity) throw new InvalidOperationException(LinqSR.InvalidOperation_UnresolvedEntityReference);
                        r.ResolveEntity();
                        break;
                    case XmlNodeType.EndEntity:
                        break;
                    default:
                        throw new InvalidOperationException(LinqSR.Format(LinqSR.InvalidOperation_UnexpectedNodeType, nodeType));
                }

                if (newNode != null)
                {
                    if (_baseUri != null && _baseUri != baseUri)
                    {
                        newNode.SetBaseUri(baseUri);
                    }

                    if (_lineInfo != null && _lineInfo.HasLineInfo())
                    {
                        newNode.SetLineInfo(_lineInfo.LineNumber, _lineInfo.LinePosition);
                    }

                    _currentContainer.AddNodeSkipNotify(newNode);
                }

                return true;
            }
        }

        internal void RemoveNode(XNode n)
        {
            bool notify = NotifyChanging(n, XObjectChangeEventArgs.Remove);
            if (n.parent != this) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);

            Debug.Assert(content != null);
            XNode p = (XNode)content;
            while (p.next != n) p = p.next!;
            if (p == n)
            {
                content = null;
            }
            else
            {
                if (content == n) content = p;
                p.next = n.next;
            }
            n.parent = null;
            n.next = null;
            if (notify) NotifyChanged(n, XObjectChangeEventArgs.Remove);
        }

        private void RemoveNodesSkipNotify()
        {
            XNode? n = content as XNode;
            if (n != null)
            {
                do
                {
                    XNode next = n.next!;
                    n.parent = null;
                    n.next = null;
                    n = next;
                } while (n != content);
            }
            content = null;
        }

        // Validate insertion of the given node. previous is the node after which insertion
        // will occur. previous == null means at beginning, previous == this means at end.
        internal virtual void ValidateNode(XNode node, XNode? previous)
        {
        }

        internal virtual void ValidateString(string s)
        {
        }

        internal void WriteContentTo(XmlWriter writer)
        {
            if (content != null)
            {
                string? stringContent = content as string;
                if (stringContent != null)
                {
                    if (this is XDocument)
                    {
                        writer.WriteWhitespace(stringContent);
                    }
                    else
                    {
                        writer.WriteString(stringContent);
                    }
                }
                else
                {
                    XNode n = (XNode)content;
                    do
                    {
                        n = n.next!;
                        n.WriteTo(writer);
                    } while (n != content);
                }
            }
        }

        private static void AddContentToList(List<object?> list, object? content)
        {
            IEnumerable? e = content is string ? null : content as IEnumerable;
            if (e == null)
            {
                list.Add(content);
            }
            else
            {
                foreach (object? obj in e)
                {
                    if (obj != null) AddContentToList(list, obj);
                }
            }
        }

        internal static object? GetContentSnapshot(object? content)
        {
            if (content is string || !(content is IEnumerable)) return content;
            List<object?> list = new List<object?>();
            AddContentToList(list, content);
            return list;
        }
    }

    // From XDeclaration.cs
        public class XDeclaration : ISpanFormattable
    {
        // ISpanFormattable (not on .NET's) so that $"{x}" builds in zero mode,
        // whose interpolation takes only that; it gives ToString().
        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            string text = ToString();
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        private string? _version;
        private string? _encoding;
        private string? _standalone;

                public XDeclaration(string? version, string? encoding, string? standalone)
        {
            _version = version;
            _encoding = encoding;
            _standalone = standalone;
        }

                public XDeclaration(XDeclaration other)
        {
            ArgumentNullException.ThrowIfNull(other);

            _version = other._version;
            _encoding = other._encoding;
            _standalone = other._standalone;
        }

        internal XDeclaration(XmlReader r)
        {
            _version = r.GetAttribute("version");
            _encoding = r.GetAttribute("encoding");
            _standalone = r.GetAttribute("standalone");
            r.Read();
        }

                public string? Encoding
        {
            get { return _encoding; }
            set { _encoding = value; }
        }

                public string? Standalone
        {
            get { return _standalone; }
            set { _standalone = value; }
        }

                public string? Version
        {
            get { return _version; }
            set { _version = value; }
        }

                public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml");
            if (_version != null)
            {
                sb.Append(" version=\"");
                sb.Append(_version);
                sb.Append('\"');
            }
            if (_encoding != null)
            {
                sb.Append(" encoding=\"");
                sb.Append(_encoding);
                sb.Append('\"');
            }
            if (_standalone != null)
            {
                sb.Append(" standalone=\"");
                sb.Append(_standalone);
                sb.Append('\"');
            }
            sb.Append("?>");
            return sb.ToString();
        }
    }

    // From XDocument.cs
        public class XDocument : XContainer
    {
        private XDeclaration? _declaration;

                public XDocument()
        {
        }

                public XDocument(params object?[] content)
            : this()
        {
            AddContentSkipNotify(content);
        }

                public XDocument(XDeclaration? declaration, params object?[] content)
            : this(content)
        {
            _declaration = declaration;
        }

                public XDocument(XDocument other)
            : base(other)
        {
            if (other._declaration != null)
            {
                _declaration = new XDeclaration(other._declaration);
            }
        }

                public XDeclaration? Declaration
        {
            get { return _declaration; }
            set { _declaration = value; }
        }

                public XDocumentType? DocumentType
        {
            get
            {
                return GetFirstNode<XDocumentType>();
            }
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Document;
            }
        }

                public XElement? Root
        {
            get
            {
                return GetFirstNode<XElement>();
            }
        }



                public static XDocument Load(Stream stream)
        {
            return Load(stream, LoadOptions.None);
        }

                public static XDocument Load(Stream stream, LoadOptions options)
        {
            XmlReaderSettings rs = GetXmlReaderSettings(options);
            using (XmlReader r = XmlReader.Create(stream, rs))
            {
                return Load(r, options);
            }
        }

                public static XDocument Load(TextReader textReader)
        {
            return Load(textReader, LoadOptions.None);
        }

                public static XDocument Load(TextReader textReader, LoadOptions options)
        {
            XmlReaderSettings rs = GetXmlReaderSettings(options);
            using (XmlReader r = XmlReader.Create(textReader, rs))
            {
                return Load(r, options);
            }
        }

                public static XDocument Load(XmlReader reader)
        {
            return Load(reader, LoadOptions.None);
        }

                public static XDocument Load(XmlReader reader, LoadOptions options)
        {
            ArgumentNullException.ThrowIfNull(reader);

            if (reader.ReadState == ReadState.Initial) reader.Read();

            XDocument d = InitLoad(reader, options);

            if (reader.NodeType == XmlNodeType.XmlDeclaration)
            {
                d.Declaration = new XDeclaration(reader);
            }

            d.ReadContentFrom(reader, options);

            if (!reader.EOF) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedEndOfFile);
            if (d.Root == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingRoot);
            return d;
        }

                private static XDocument InitLoad(XmlReader reader, LoadOptions options)
        {
            XDocument d = new XDocument();
            if ((options & LoadOptions.SetBaseUri) != 0)
            {
                string? baseUri = reader.BaseURI;
                if (!string.IsNullOrEmpty(baseUri))
                {
                    d.SetBaseUri(baseUri);
                }
            }
            if ((options & LoadOptions.SetLineInfo) != 0)
            {
                IXmlLineInfo? li = reader as IXmlLineInfo;
                if (li != null && li.HasLineInfo())
                {
                    d.SetLineInfo(li.LineNumber, li.LinePosition);
                }
            }
            return d;
        }

                public static XDocument Parse(string text)
        {
            return Parse(text, LoadOptions.None);
        }

                public static XDocument Parse(string text, LoadOptions options)
        {
            using (StringReader sr = new StringReader(text))
            {
                XmlReaderSettings rs = GetXmlReaderSettings(options);
                using (XmlReader r = XmlReader.Create(sr, rs))
                {
                    return Load(r, options);
                }
            }
        }

                public void Save(Stream stream)
        {
            Save(stream, GetSaveOptionsFromAnnotations());
        }

                public void Save(Stream stream, SaveOptions options)
        {
            XmlWriterSettings ws = GetXmlWriterSettings(options);
            if (_declaration != null && !string.IsNullOrEmpty(_declaration.Encoding))
            {
#if ZERO_DOTNET
                try
                {
                    ws.Encoding = Encoding.GetEncoding(_declaration.Encoding);
                }
                catch (ArgumentException)
                {
                }
#else
                // No catch in zero mode: an encoding zerocore doesn't have
                // keeps the default, as .NET's swallowed ArgumentException does.
                // UTF-7 throws NotSupportedException there, which .NET lets
                // through: GetEncoding throws it here too.
                Encoding? declared = Encoding.Find(_declaration.Encoding);
                if (declared == null && Encoding.IsUtf7Name(_declaration.Encoding))
                    declared = Encoding.GetEncoding(_declaration.Encoding);
                if (declared != null)
                    ws.Encoding = declared;
#endif
            }
            using (XmlWriter w = XmlWriter.Create(stream, ws))
            {
                Save(w);
            }
        }

                public void Save(TextWriter textWriter)
        {
            Save(textWriter, GetSaveOptionsFromAnnotations());
        }

                public void Save(TextWriter textWriter, SaveOptions options)
        {
            XmlWriterSettings ws = GetXmlWriterSettings(options);
            using (XmlWriter w = XmlWriter.Create(textWriter, ws))
            {
                Save(w);
            }
        }

                public void Save(XmlWriter writer)
        {
            WriteTo(writer);
        }



                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            if (_declaration != null && _declaration.Standalone == "yes")
            {
                writer.WriteStartDocument(true);
            }
            else if (_declaration != null && _declaration.Standalone == "no")
            {
                writer.WriteStartDocument(false);
            }
            else
            {
                writer.WriteStartDocument();
            }
            WriteContentTo(writer);
            writer.WriteEndDocument();
        }

        internal override void AddAttribute(XAttribute a)
        {
            throw new ArgumentException(LinqSR.Argument_AddAttribute);
        }

        internal override void AddAttributeSkipNotify(XAttribute a)
        {
            throw new ArgumentException(LinqSR.Argument_AddAttribute);
        }

        internal override XNode CloneNode()
        {
            return new XDocument(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            XDocument? other = node as XDocument;
            return other != null && ContentsEqual(other);
        }

        internal override int GetDeepHashCode()
        {
            return ContentsHashCode();
        }

        private T? GetFirstNode<T>() where T : XNode
        {
            XNode? n = content as XNode;
            if (n != null)
            {
                do
                {
                    n = n.next!;
                    T? e = n as T;
                    if (e != null) return e;
                } while (n != content);
            }
            return null;
        }

        internal override void ValidateNode(XNode node, XNode? previous)
        {
            switch (node.NodeType)
            {
                case XmlNodeType.Text:
                    ValidateString(((XText)node).Value);
                    break;
                case XmlNodeType.Element:
                    ValidateDocument(previous, XmlNodeType.DocumentType, XmlNodeType.None);
                    break;
                case XmlNodeType.DocumentType:
                    ValidateDocument(previous, XmlNodeType.None, XmlNodeType.Element);
                    break;
                case XmlNodeType.CDATA:
                    throw new ArgumentException(LinqSR.Format(LinqSR.Argument_AddNode, XmlNodeType.CDATA));
                case XmlNodeType.Document:
                    throw new ArgumentException(LinqSR.Format(LinqSR.Argument_AddNode, XmlNodeType.Document));
            }
        }

        private void ValidateDocument(XNode? previous, XmlNodeType allowBefore, XmlNodeType allowAfter)
        {
            XNode? n = content as XNode;
            if (n != null)
            {
                if (previous == null) allowBefore = allowAfter;
                do
                {
                    n = n.next!;
                    XmlNodeType nt = n.NodeType;
                    if (nt == XmlNodeType.Element || nt == XmlNodeType.DocumentType)
                    {
                        if (nt != allowBefore) throw new InvalidOperationException(LinqSR.InvalidOperation_DocumentStructure);
                        allowBefore = XmlNodeType.None;
                    }
                    if (n == previous) allowBefore = allowAfter;
                } while (n != content);
            }
        }

        internal override void ValidateString(string s)
        {
            if (XLinqHelpers.ContainsNonWhitespace(s))
            {
                throw new ArgumentException(LinqSR.Argument_AddNonWhitespace);
            }
        }
    }

    // From XDocumentType.cs
        public class XDocumentType : XNode
    {
        private string _name;
        private string? _publicId;
        private string? _systemId;
        private string? _internalSubset;

                public XDocumentType(string name, string? publicId, string? systemId, string? internalSubset)
        {
            _name = XLinqConvert.VerifyName(name);
            _publicId = publicId;
            _systemId = systemId;
            _internalSubset = internalSubset;
        }

                public XDocumentType(XDocumentType other)
        {
            ArgumentNullException.ThrowIfNull(other);

            _name = other._name;
            _publicId = other._publicId;
            _systemId = other._systemId;
            _internalSubset = other._internalSubset;
        }

        internal XDocumentType(XmlReader r)
        {
            _name = r.Name;
            _publicId = r.GetAttribute("PUBLIC");
            _systemId = r.GetAttribute("SYSTEM");
            _internalSubset = r.Value;
            r.Read();
        }

                public string? InternalSubset
        {
            get
            {
                return _internalSubset;
            }
            set
            {
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                _internalSubset = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public string Name
        {
            get
            {
                return _name;
            }
            set
            {
                value = XLinqConvert.VerifyName(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Name);
                _name = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Name);
            }
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.DocumentType;
            }
        }

                public string? PublicId
        {
            get
            {
                return _publicId;
            }
            set
            {
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                _publicId = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public string? SystemId
        {
            get
            {
                return _systemId;
            }
            set
            {
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                _systemId = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteDocType(_name, _publicId, _systemId, _internalSubset);
        }

        internal override XNode CloneNode()
        {
            return new XDocumentType(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            XDocumentType? other = node as XDocumentType;
            return other != null && _name == other._name && _publicId == other._publicId &&
                _systemId == other.SystemId && _internalSubset == other._internalSubset;
        }

        internal override int GetDeepHashCode()
        {
            return _name.GetHashCode() ^
                (_publicId != null ? _publicId.GetHashCode() : 0) ^
                (_systemId != null ? _systemId.GetHashCode() : 0) ^
                (_internalSubset != null ? _internalSubset.GetHashCode() : 0);
        }
    }

    // From XElement.cs
    public class XElement : XContainer
    {
                public static IEnumerable<XElement> EmptySequence
        {
            get
            {
                return Array.Empty<XElement>();
            }
        }

        internal XName name = null!;
        internal XAttribute? lastAttr;

                public XElement(XName name)
        {
            ArgumentNullException.ThrowIfNull(name);

            this.name = name;
        }

                public XElement(XName name, object? content)
            : this(name)
        {
            AddContentSkipNotify(content);
        }

                public XElement(XName name, params object?[] content) : this(name, (object)content) { }

                public XElement(XElement other)
            : base(other)
        {
            this.name = other.name;
            XAttribute? a = other.lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    AppendAttributeSkipNotify(new XAttribute(a));
                } while (a != other.lastAttr);
            }
        }

        internal XElement()
            : this("default"!)
        {
        }

        internal XElement(XmlReader r)
            : this(r, LoadOptions.None)
        {
        }

        private XElement(AsyncConstructionSentry _)
        {
            // Dummy ctor used to avoid public default ctor.  This is used
            // by async methods meant to perform the same operations as
            // the XElement constructors that do synchronous processing;
            // the async methods instead construct an XElement using this
            // constructor (which doesn't do any processing) and then themselves
            // do the async processing.  This is because ctors can't be 'async'.
        }
        private struct AsyncConstructionSentry { }

        internal XElement(XmlReader r, LoadOptions o)
        {
            ReadElementFrom(r, o);
        }



                public XAttribute? FirstAttribute
        {
            get { return lastAttr?.next; }
        }

                public bool HasAttributes
        {
            get { return lastAttr != null; }
        }

                public bool HasElements
        {
            get
            {
                XNode? n = content as XNode;
                if (n != null)
                {
                    do
                    {
                        if (n is XElement) return true;
                        n = n.next!;
                    } while (n != content);
                }
                return false;
            }
        }

                public bool IsEmpty
        {
            get { return content == null; }
        }

                public XAttribute? LastAttribute
        {
            get { return lastAttr; }
        }

                public XName Name
        {
            get
            {
                return name;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Name);
                name = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Name);
            }
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Element;
            }
        }

                public string Value
        {
            get
            {
                if (content == null) return "";
                string? s = content as string;
                if (s != null) return s;
                StringBuilder sb = new StringBuilder();
                AppendText(sb);
                return sb.ToString();
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                RemoveNodes();
                Add(value);
            }
        }

                public IEnumerable<XElement> AncestorsAndSelf()
        {
            return GetAncestors(null, true);
        }

                public IEnumerable<XElement> AncestorsAndSelf(XName? name)
        {
            return name != null ? GetAncestors(name, true) : XElement.EmptySequence;
        }

                public XAttribute? Attribute(XName name)
        {
            XAttribute? a = lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    if (a.name == name) return a;
                } while (a != lastAttr);
            }
            return null;
        }

                public IEnumerable<XAttribute> Attributes()
        {
            return GetAttributes(null);
        }

                public IEnumerable<XAttribute> Attributes(XName? name)
        {
            return name != null ? GetAttributes(name) : XAttribute.EmptySequence;
        }

                public IEnumerable<XNode> DescendantNodesAndSelf()
        {
            return GetDescendantNodes(true);
        }

                public IEnumerable<XElement> DescendantsAndSelf()
        {
            return GetDescendants(null, true);
        }

                public IEnumerable<XElement> DescendantsAndSelf(XName? name)
        {
            return name != null ? GetDescendants(name, true) : XElement.EmptySequence;
        }

                public XNamespace GetDefaultNamespace()
        {
            string? namespaceName = GetNamespaceOfPrefixInScope("xmlns", null);
            return namespaceName != null ? XNamespace.Get(namespaceName) : XNamespace.None;
        }

                public XNamespace? GetNamespaceOfPrefix(string prefix)
        {
            XLinqHelpers.ThrowIfNullOrEmpty(prefix, nameof(prefix));
            if (prefix == "xmlns") return XNamespace.Xmlns;
            string? namespaceName = GetNamespaceOfPrefixInScope(prefix, null);
            if (namespaceName != null) return XNamespace.Get(namespaceName);
            if (prefix == "xml") return XNamespace.Xml;
            return null;
        }

                public string? GetPrefixOfNamespace(XNamespace ns)
        {
            ArgumentNullException.ThrowIfNull(ns);

            string namespaceName = ns.NamespaceName;
            bool hasInScopeNamespace = false;
            XElement? e = this;
            do
            {
                XAttribute? a = e.lastAttr;
                if (a != null)
                {
                    bool hasLocalNamespace = false;
                    do
                    {
                        a = a.next!;
                        if (a.IsNamespaceDeclaration)
                        {
                            if (a.Value == namespaceName)
                            {
                                if (a.Name.NamespaceName.Length != 0 &&
                                    (!hasInScopeNamespace ||
                                     GetNamespaceOfPrefixInScope(a.Name.LocalName, e) == null))
                                {
                                    return a.Name.LocalName;
                                }
                            }
                            hasLocalNamespace = true;
                        }
                    }
                    while (a != e.lastAttr);
                    hasInScopeNamespace |= hasLocalNamespace;
                }
                e = e.parent as XElement;
            }
            while (e != null);
            if ((object)namespaceName == (object)XNamespace.xmlPrefixNamespace)
            {
                if (!hasInScopeNamespace || GetNamespaceOfPrefixInScope("xml", null) == null) return "xml";
            }
            else if ((object)namespaceName == (object)XNamespace.xmlnsPrefixNamespace)
            {
                return "xmlns";
            }
            return null;
        }



                public static XElement Load(Stream stream)
        {
            return Load(stream, LoadOptions.None);
        }

                public static XElement Load(Stream stream, LoadOptions options)
        {
            XmlReaderSettings rs = GetXmlReaderSettings(options);
            using (XmlReader r = XmlReader.Create(stream, rs))
            {
                return Load(r, options);
            }
        }

                public static XElement Load(TextReader textReader)
        {
            return Load(textReader, LoadOptions.None);
        }

                public static XElement Load(TextReader textReader, LoadOptions options)
        {
            XmlReaderSettings rs = GetXmlReaderSettings(options);
            using (XmlReader r = XmlReader.Create(textReader, rs))
            {
                return Load(r, options);
            }
        }

                public static XElement Load(XmlReader reader)
        {
            return Load(reader, LoadOptions.None);
        }

                public static XElement Load(XmlReader reader, LoadOptions options)
        {
            ArgumentNullException.ThrowIfNull(reader);

            if (reader.MoveToContent() != XmlNodeType.Element) throw new InvalidOperationException(LinqSR.Format(LinqSR.InvalidOperation_ExpectedNodeType, XmlNodeType.Element, reader.NodeType));
            XElement e = new XElement(reader, options);
            reader.MoveToContent();
            if (!reader.EOF) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedEndOfFile);
            return e;
        }

                public static XElement Parse(string text)
        {
            return Parse(text, LoadOptions.None);
        }

                public static XElement Parse(string text, LoadOptions options)
        {
            using (StringReader sr = new StringReader(text))
            {
                XmlReaderSettings rs = GetXmlReaderSettings(options);
                using (XmlReader r = XmlReader.Create(sr, rs))
                {
                    return Load(r, options);
                }
            }
        }

                public void RemoveAll()
        {
            RemoveAttributes();
            RemoveNodes();
        }

                public void RemoveAttributes()
        {
            if (SkipNotify())
            {
                RemoveAttributesSkipNotify();
                return;
            }
            while (lastAttr != null)
            {
                XAttribute a = lastAttr.next!;
                NotifyChanging(a, XObjectChangeEventArgs.Remove);
                if (lastAttr == null || a != lastAttr.next) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
                if (a != lastAttr)
                {
                    lastAttr.next = a.next;
                }
                else
                {
                    lastAttr = null;
                }
                a.parent = null;
                a.next = null;
                NotifyChanged(a, XObjectChangeEventArgs.Remove);
            }
        }

                public void ReplaceAll(object? content)
        {
            content = GetContentSnapshot(content);
            RemoveAll();
            Add(content);
        }

                public void ReplaceAll(params object?[] content)
        {
            ReplaceAll((object)content);
        }

                public void ReplaceAttributes(object? content)
        {
            content = GetContentSnapshot(content);
            RemoveAttributes();
            Add(content);
        }

                public void ReplaceAttributes(params object?[] content)
        {
            ReplaceAttributes((object)content);
        }


                public void Save(Stream stream)
        {
            Save(stream, GetSaveOptionsFromAnnotations());
        }

                public void Save(Stream stream, SaveOptions options)
        {
            XmlWriterSettings ws = GetXmlWriterSettings(options);
            using (XmlWriter w = XmlWriter.Create(stream, ws))
            {
                Save(w);
            }
        }

                public void Save(TextWriter textWriter)
        {
            Save(textWriter, GetSaveOptionsFromAnnotations());
        }

                public void Save(TextWriter textWriter, SaveOptions options)
        {
            XmlWriterSettings ws = GetXmlWriterSettings(options);
            using (XmlWriter w = XmlWriter.Create(textWriter, ws))
            {
                Save(w);
            }
        }

                public void Save(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteStartDocument();
            WriteTo(writer);
            writer.WriteEndDocument();
        }

                public void SetAttributeValue(XName name, object? value)
        {
            XAttribute? a = Attribute(name);
            if (value == null)
            {
                if (a != null) RemoveAttribute(a);
            }
            else
            {
                if (a != null)
                {
                    a.Value = GetStringValue(value);
                }
                else
                {
                    AppendAttribute(new XAttribute(name, value));
                }
            }
        }

                public void SetElementValue(XName name, object? value)
        {
            XElement? e = Element(name);
            if (value == null)
            {
                if (e != null) RemoveNode(e);
            }
            else
            {
                if (e != null)
                {
                    e.Value = GetStringValue(value);
                }
                else
                {
                    AddNode(new XElement(name, GetStringValue(value)));
                }
            }
        }

                public void SetValue(object value)
        {
            ArgumentNullException.ThrowIfNull(value);

            Value = GetStringValue(value);
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            new ElementWriter(writer).WriteElement(this);
        }

        public static explicit operator string?(XElement? element)
        {
            if (element == null) return null;
            return element.Value;
        }

                        public static explicit operator bool(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToBoolean(element.Value.ToLowerInvariant());
        }

        public static explicit operator bool?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToBoolean(element.Value.ToLowerInvariant());
        }

                        public static explicit operator int(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToInt32(element.Value);
        }

        public static explicit operator int?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToInt32(element.Value);
        }

                        public static explicit operator uint(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToUInt32(element.Value);
        }

        public static explicit operator uint?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToUInt32(element.Value);
        }

                        public static explicit operator long(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToInt64(element.Value);
        }

        public static explicit operator long?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToInt64(element.Value);
        }

                        public static explicit operator ulong(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToUInt64(element.Value);
        }

        public static explicit operator ulong?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToUInt64(element.Value);
        }

                        public static explicit operator float(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToSingle(element.Value);
        }

        public static explicit operator float?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToSingle(element.Value);
        }

                        public static explicit operator double(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToDouble(element.Value);
        }

        public static explicit operator double?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToDouble(element.Value);
        }

                        public static explicit operator decimal(XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            return XLinqConvert.ToDecimal(element.Value);
        }

        public static explicit operator decimal?(XElement? element)
        {
            if (element == null) return null;
            return XLinqConvert.ToDecimal(element.Value);
        }


        internal override void AddAttribute(XAttribute a)
        {
            if (Attribute(a.Name) != null) throw new InvalidOperationException(LinqSR.InvalidOperation_DuplicateAttribute);
            if (a.parent != null) a = new XAttribute(a);
            AppendAttribute(a);
        }

        internal override void AddAttributeSkipNotify(XAttribute a)
        {
            if (Attribute(a.Name) != null) throw new InvalidOperationException(LinqSR.InvalidOperation_DuplicateAttribute);
            if (a.parent != null) a = new XAttribute(a);
            AppendAttributeSkipNotify(a);
        }

        internal void AppendAttribute(XAttribute a)
        {
            bool notify = NotifyChanging(a, XObjectChangeEventArgs.Add);
            if (a.parent != null) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
            AppendAttributeSkipNotify(a);
            if (notify) NotifyChanged(a, XObjectChangeEventArgs.Add);
        }

        internal void AppendAttributeSkipNotify(XAttribute a)
        {
            a.parent = this;
            if (lastAttr == null)
            {
                a.next = a;
            }
            else
            {
                a.next = lastAttr.next;
                lastAttr.next = a;
            }
            lastAttr = a;
        }

        private bool AttributesEqual(XElement e)
        {
            XAttribute? a1 = lastAttr;
            XAttribute? a2 = e.lastAttr;
            if (a1 != null && a2 != null)
            {
                do
                {
                    a1 = a1.next!;
                    a2 = a2.next!;
                    if (a1.name != a2.name || a1.value != a2.value) return false;
                } while (a1 != lastAttr);
                return a2 == e.lastAttr;
            }
            return a1 == null && a2 == null;
        }

        internal override XNode CloneNode()
        {
            return new XElement(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            XElement? e = node as XElement;
            return e != null && name == e.name && ContentsEqual(e) && AttributesEqual(e);
        }

        private IEnumerable<XAttribute> GetAttributes(XName? name)
        {
            XAttribute? a = lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    if (name == null || a.name == name) yield return a;
                } while (a.parent == this && a != lastAttr);
            }
        }

        private string? GetNamespaceOfPrefixInScope(string prefix, XElement? outOfScope)
        {
            XElement? e = this;
            while (e != outOfScope)
            {
                Debug.Assert(e != null);
                XAttribute? a = e.lastAttr;
                if (a != null)
                {
                    do
                    {
                        a = a.next!;
                        if (a.IsNamespaceDeclaration && a.Name.LocalName == prefix) return a.Value;
                    }
                    while (a != e.lastAttr);
                }
                e = e.parent as XElement;
            }
            return null;
        }

        internal override int GetDeepHashCode()
        {
            int h = name.GetHashCode();
            h ^= ContentsHashCode();
            XAttribute? a = lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    h ^= a.GetDeepHashCode();
                } while (a != lastAttr);
            }
            return h;
        }

        private void ReadElementFrom(XmlReader r, LoadOptions o)
        {
            ReadElementFromImpl(r, o);

            if (!r.IsEmptyElement)
            {
                r.Read();
                ReadContentFrom(r, o);
            }

            r.Read();
        }

                private void ReadElementFromImpl(XmlReader r, LoadOptions o)
        {
            if (r.ReadState != ReadState.Interactive) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedInteractive);
            name = XNamespace.Get(r.NamespaceURI).GetName(r.LocalName);
            if ((o & LoadOptions.SetBaseUri) != 0)
            {
                string? baseUri = r.BaseURI;
                if (!string.IsNullOrEmpty(baseUri))
                {
                    SetBaseUri(baseUri);
                }
            }
            IXmlLineInfo? li = null;
            if ((o & LoadOptions.SetLineInfo) != 0)
            {
                li = r as IXmlLineInfo;
                if (li != null && li.HasLineInfo())
                {
                    SetLineInfo(li.LineNumber, li.LinePosition);
                }
            }
            if (r.MoveToFirstAttribute())
            {
                do
                {
                    XAttribute a = new XAttribute(XNamespace.Get(r.Prefix.Length == 0 ? "" : r.NamespaceURI).GetName(r.LocalName), r.Value);
                    if (li != null && li.HasLineInfo())
                    {
                        a.SetLineInfo(li.LineNumber, li.LinePosition);
                    }
                    AppendAttributeSkipNotify(a);
                } while (r.MoveToNextAttribute());
                r.MoveToElement();
            }
        }

        internal void RemoveAttribute(XAttribute a)
        {
            bool notify = NotifyChanging(a, XObjectChangeEventArgs.Remove);
            if (a.parent != this) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
            XAttribute? p = lastAttr!, n;
            while ((n = p.next!) != a) p = n;
            if (p == a)
            {
                lastAttr = null;
            }
            else
            {
                if (lastAttr == a) lastAttr = p;
                p.next = a.next;
            }
            a.parent = null;
            a.next = null;
            if (notify) NotifyChanged(a, XObjectChangeEventArgs.Remove);
        }

        private void RemoveAttributesSkipNotify()
        {
            if (lastAttr != null)
            {
                XAttribute a = lastAttr;
                do
                {
                    XAttribute next = a.next!;
                    a.parent = null;
                    a.next = null;
                    a = next;
                } while (a != lastAttr);
                lastAttr = null;
            }
        }

        internal void SetEndElementLineInfo(int lineNumber, int linePosition)
        {
            AddAnnotation(new LineInfoEndElementAnnotation(lineNumber, linePosition));
        }

        internal override void ValidateNode(XNode node, XNode? previous)
        {
            if (node is XDocument) throw new ArgumentException(LinqSR.Format(LinqSR.Argument_AddNode, XmlNodeType.Document));
            if (node is XDocumentType) throw new ArgumentException(LinqSR.Format(LinqSR.Argument_AddNode, XmlNodeType.DocumentType));
        }
    }

    // From XHelper.cs
    internal static class XHelper
    {
    }

    // From XLinq.cs
    internal struct Inserter
    {
        private readonly XContainer _parent;
        private XNode? _previous;
        [ScopeSafe("Inserter is a struct made for one Add call (XDocument.cs: `new Inserter(...).Add(content)`); the text it gathers goes into the tree through the stores listed for XContainer", nameof(AddString))]
        private string? _text;

        public Inserter(XContainer parent, XNode? anchor)
        {
            _parent = parent;
            _previous = anchor;
            _text = null;
        }

        public void Add(object? content)
        {
            AddContent(content);
            if (_text != null)
            {
                if (_parent.content == null)
                {
                    if (_parent.SkipNotify())
                    {
                        _parent.content = _text;
                    }
                    else
                    {
                        if (_text.Length > 0)
                        {
                            InsertNode(new XText(_text));
                        }
                        else
                        {
                            if (_parent is XElement)
                            {
                                // Change in the serialization of an empty element:
                                // from empty tag to start/end tag pair
                                _parent.NotifyChanging(_parent, XObjectChangeEventArgs.Value);
                                if (_parent.content != null) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
                                _parent.content = _text;
                                _parent.NotifyChanged(_parent, XObjectChangeEventArgs.Value);
                            }
                            else
                            {
                                _parent.content = _text;
                            }
                        }
                    }
                }
                else if (_text.Length > 0)
                {
                    XText? prevXText = _previous as XText;
                    if (prevXText != null && !(_previous is XCData))
                    {
                        prevXText.Value += _text;
                    }
                    else
                    {
                        _parent.ConvertTextToNode();
                        InsertNode(new XText(_text));
                    }
                }
            }
        }

        private void AddContent(object? content)
        {
            if (content == null) return;
            XNode? n = content as XNode;
            if (n != null)
            {
                AddNode(n);
                return;
            }
            string? s = content as string;
            if (s != null)
            {
                AddString(s);
                return;
            }
            object?[]? o = content as object?[];
            if (o != null)
            {
                foreach (object? obj in o) AddContent(obj);
                return;
            }
            IEnumerable? e = content as IEnumerable;
            if (e != null)
            {
                foreach (object? obj in e) AddContent(obj);
                return;
            }
            if (content is XAttribute) throw new ArgumentException(LinqSR.Argument_AddAttribute);
            AddString(XContainer.GetStringValue(content));
        }

        private void AddNode(XNode n)
        {
            _parent.ValidateNode(n, _previous);
            if (n.parent != null)
            {
                n = n.CloneNode();
            }
            else
            {
                XNode p = _parent;
                while (p.parent != null) p = p.parent;
                if (n == p) n = n.CloneNode();
            }
            _parent.ConvertTextToNode();
            if (_text != null)
            {
                if (_text.Length > 0)
                {
                    XText? prevXText = _previous as XText;
                    if (prevXText != null && !(_previous is XCData))
                    {
                        prevXText.Value += _text;
                    }
                    else
                    {
                        InsertNode(new XText(_text));
                    }
                }
                _text = null;
            }
            InsertNode(n);
        }

        private void AddString(string s)
        {
            _parent.ValidateString(s);
            _text += s;
        }

        // Prepends if previous == null, otherwise inserts after previous
        private void InsertNode(XNode n)
        {
            bool notify = _parent.NotifyChanging(n, XObjectChangeEventArgs.Add);
            if (n.parent != null) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
            n.parent = _parent;
            if (_parent.content == null || _parent.content is string)
            {
                n.next = n;
                _parent.content = n;
            }
            else if (_previous == null)
            {
                XNode last = (XNode)_parent.content;
                n.next = last.next;
                last.next = n;
            }
            else
            {
                n.next = _previous.next;
                _previous.next = n;
                if (_parent.content == _previous) _parent.content = n;
            }
            _previous = n;
            if (notify) _parent.NotifyChanged(n, XObjectChangeEventArgs.Add);
        }
    }

    // From XLinq.cs

    internal struct NamespaceCache
    {
        [ScopeSafe("XNamespace.Get returns the shared namespace from XNamespace's own table; the cache only remembers which one", nameof(Get))]
        private XNamespace _ns;
        private string _namespaceName;

        public XNamespace Get(string namespaceName)
        {
            if ((object)namespaceName == (object)_namespaceName) return _ns;
            _namespaceName = namespaceName;
            _ns = XNamespace.Get(namespaceName);
            return _ns;
        }
    }

    // From XLinq.cs

    internal struct ElementWriter
    {
        private readonly XmlWriter _writer;
        private NamespaceResolver _resolver;

        public ElementWriter(XmlWriter writer)
        {
            _writer = writer;
            _resolver = default;
        }

        public void WriteElement(XElement e)
        {
            PushAncestors(e);
            XElement root = e;
            XNode n = e;
            while (true)
            {
                XElement? current = n as XElement;
                if (current != null)
                {
                    WriteStartElement(current);
                    if (current.content == null)
                    {
                        WriteEndElement();
                    }
                    else
                    {
                        string? s = current.content as string;
                        if (s != null)
                        {
                            _writer.WriteString(s);
                            WriteFullEndElement();
                        }
                        else
                        {
                            n = ((XNode)current.content).next!;
                            continue;
                        }
                    }
                }
                else
                {
                    n.WriteTo(_writer);
                }
                while (n != root && n == n.parent!.content)
                {
                    n = n.parent;
                    WriteFullEndElement();
                }
                if (n == root) break;
                n = n.next!;
            }
        }

        private string? GetPrefixOfNamespace(XNamespace ns, bool allowDefaultNamespace)
        {
            string namespaceName = ns.NamespaceName;
            if (namespaceName.Length == 0) return "";
            string? prefix = _resolver.GetPrefixOfNamespace(ns, allowDefaultNamespace);
            if (prefix != null) return prefix;
            if ((object)namespaceName == (object)XNamespace.xmlPrefixNamespace) return "xml";
            if ((object)namespaceName == (object)XNamespace.xmlnsPrefixNamespace) return "xmlns";
            return null;
        }

        private void PushAncestors(XElement? e)
        {
            while (true)
            {
                e = e!.parent as XElement;
                if (e == null) break;
                XAttribute? a = e.lastAttr;
                if (a != null)
                {
                    do
                    {
                        a = a.next!;
                        if (a.IsNamespaceDeclaration)
                        {
                            _resolver.AddFirst(a.Name.NamespaceName.Length == 0 ? "" : a.Name.LocalName, XNamespace.Get(a.Value));
                        }
                    } while (a != e.lastAttr);
                }
            }
        }

        private void PushElement(XElement e)
        {
            _resolver.PushScope();
            XAttribute? a = e.lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    if (a.IsNamespaceDeclaration)
                    {
                        _resolver.Add(a.Name.NamespaceName.Length == 0 ? "" : a.Name.LocalName, XNamespace.Get(a.Value));
                    }
                } while (a != e.lastAttr);
            }
        }

        private void WriteEndElement()
        {
            _writer.WriteEndElement();
            _resolver.PopScope();
        }

        private void WriteFullEndElement()
        {
            _writer.WriteFullEndElement();
            _resolver.PopScope();
        }

        private void WriteStartElement(XElement e)
        {
            PushElement(e);
            XNamespace ns = e.Name.Namespace;
            _writer.WriteStartElement(GetPrefixOfNamespace(ns, true), e.Name.LocalName, ns.NamespaceName);
            XAttribute? a = e.lastAttr;
            if (a != null)
            {
                do
                {
                    a = a.next!;
                    ns = a.Name.Namespace;
                    string localName = a.Name.LocalName;
                    string namespaceName = ns.NamespaceName;
                    _writer.WriteAttributeString(GetPrefixOfNamespace(ns, false), localName, namespaceName.Length == 0 && localName == "xmlns" ? XNamespace.xmlnsPrefixNamespace : namespaceName, a.Value);
                } while (a != e.lastAttr);
            }
        }
    }

    // From XLinq.cs

    internal struct NamespaceResolver
    {
        private sealed class NamespaceDeclaration
        {
            public string prefix = null!;
            public XNamespace ns = null!;
            public int scope;
            public NamespaceDeclaration prev = null!;
        }

        private int _scope;
        [ScopeSafe("the resolver is a field of ElementWriter, a struct that lives for one XNode Save/WriteTo call", nameof(Add), nameof(AddFirst))]
        private NamespaceDeclaration? _declaration;
        private NamespaceDeclaration? _rover;

        public void PushScope()
        {
            _scope++;
        }

        public void PopScope()
        {
            NamespaceDeclaration? d = _declaration;
            if (d != null)
            {
                do
                {
                    d = d.prev;
                    if (d.scope != _scope) break;
                    if (d == _declaration)
                    {
                        _declaration = null;
                    }
                    else
                    {
                        _declaration!.prev = d.prev;
                    }
                    _rover = null;
                } while (d != _declaration && _declaration != null);
            }
            _scope--;
        }

        public void Add(string prefix, XNamespace ns)
        {
            NamespaceDeclaration d = new NamespaceDeclaration();
            d.prefix = prefix;
            d.ns = ns;
            d.scope = _scope;
            if (_declaration == null)
            {
                _declaration = d;
            }
            else
            {
                d.prev = _declaration.prev;
            }
            _declaration.prev = d;
            _rover = null;
        }

        public void AddFirst(string prefix, XNamespace ns)
        {
            NamespaceDeclaration d = new NamespaceDeclaration();
            d.prefix = prefix;
            d.ns = ns;
            d.scope = _scope;
            if (_declaration == null)
            {
                d.prev = d;
            }
            else
            {
                d.prev = _declaration.prev;
                _declaration.prev = d;
            }
            _declaration = d;
            _rover = null;
        }

        // Only elements allow default namespace declarations. The rover
        // caches the last namespace declaration used by an element.
        public string? GetPrefixOfNamespace(XNamespace ns, bool allowDefaultNamespace)
        {
            if (_rover != null && _rover.ns == ns && (allowDefaultNamespace || _rover.prefix.Length > 0)) return _rover.prefix;
            NamespaceDeclaration? d = _declaration;
            if (d != null)
            {
                do
                {
                    d = d.prev;
                    if (d.ns == ns)
                    {
                        NamespaceDeclaration x = _declaration!.prev;
                        while (x != d && x.prefix != d.prefix)
                        {
                            x = x.prev;
                        }
                        if (x == d)
                        {
                            if (allowDefaultNamespace)
                            {
                                _rover = d;
                                return d.prefix;
                            }
                            else if (d.prefix.Length > 0)
                            {
                                return d.prefix;
                            }
                        }
                    }
                } while (d != _declaration);
            }
            return null;
        }
    }

    // From XLinq.cs



    // From XLinq.cs

        public enum XObjectChange
    {
                Add,

                Remove,

                Name,

                Value,
    }

    // From XLinq.cs

        [Flags]
    public enum LoadOptions
    {
                None = 0x00000000,

                PreserveWhitespace = 0x00000001,

                SetBaseUri = 0x00000002,

                SetLineInfo = 0x00000004,
    }

    // From XLinq.cs

        [Flags]
    public enum SaveOptions
    {
                None = 0x00000000,

                DisableFormatting = 0x00000001,

                OmitDuplicateNamespaces = 0x00000002,
    }

    // From XLinq.cs

        [Flags]
    public enum ReaderOptions
    {
                None = 0x00000000,

                OmitDuplicateNamespaces = 0x00000001,
    }

    // From XName.cs
        public sealed class XName : IEquatable<XName>, ISpanFormattable
    {
        // ISpanFormattable (not on .NET's) so that $"{x}" builds in zero mode,
        // whose interpolation takes only that; it gives ToString().
        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            string text = ToString();
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        private readonly XNamespace _ns;
        private readonly string _localName;
        private readonly int _hashCode;

                internal XName(XNamespace ns, string localName)
        {
            _ns = ns;
            _localName = XLinqConvert.VerifyNCName(localName);
            _hashCode = ns.GetHashCode() ^ localName.GetHashCode();
        }

                public string LocalName
        {
            get { return _localName; }
        }

                public XNamespace Namespace
        {
            get { return _ns; }
        }

                public string NamespaceName
        {
            get { return _ns.NamespaceName; }
        }

                public override string ToString()
        {
            if (_ns.NamespaceName.Length == 0) return _localName;
            return "{" + _ns.NamespaceName + "}" + _localName;
        }

                public static XName Get(string expandedName)
        {
            XLinqHelpers.ThrowIfNullOrEmpty(expandedName, nameof(expandedName));
            if (expandedName[0] == '{')
            {
                int i = expandedName.LastIndexOf('}');
                if (i <= 1 || i == expandedName.Length - 1) throw new ArgumentException(LinqSR.Format(LinqSR.Argument_InvalidExpandedName, expandedName));
                return XNamespace.Get(expandedName, 1, i - 1).GetName(expandedName, i + 1, expandedName.Length - i - 1);
            }
            else
            {
                return XNamespace.None.GetName(expandedName);
            }
        }

                public static XName Get(string localName, string namespaceName)
        {
            return XNamespace.Get(namespaceName).GetName(localName);
        }

        [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(expandedName))]
        public static implicit operator XName?(string? expandedName)
        {
            return expandedName != null ? Get(expandedName) : null;
        }

                public override bool Equals(object? obj)
        {
            return (object)this == obj;
        }

                public override int GetHashCode()
        {
            return _hashCode;
        }

        // The overloads of == and != are included to enable comparisons between
        // XName and string (e.g. element.Name == "foo"). C#'s predefined reference
        // equality operators require one operand to be convertible to the type of
        // the other through reference conversions only and do not consider the
        // implicit conversion from string to XName.

                public static bool operator ==(XName? left, XName? right)
        {
            return (object?)left == (object?)right;
        }

                public static bool operator !=(XName? left, XName? right)
        {
            return (object?)left != (object?)right;
        }

                bool IEquatable<XName>.Equals(XName? other)
        {
            return (object)this == (object?)other;
        }
    }

    // From XNamespace.cs. Atomized as .NET's are (one XNamespace per name,
    // one XName per namespace and local name, compared by reference), but in
    // plain dictionaries that keep them for good, made under
    // ObjectAllocator.Lasting() so no object scope frees them: zero mode has
    // no weak references.
    public sealed class XNamespace : ISpanFormattable
    {
        // ISpanFormattable (not on .NET's) so that $"{x}" builds in zero mode,
        // whose interpolation takes only that; it gives ToString().
        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            string text = ToString();
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        internal const string xmlPrefixNamespace = "http://www.w3.org/XML/1998/namespace";
        internal const string xmlnsPrefixNamespace = "http://www.w3.org/2000/xmlns/";
        private static readonly object s_lock = new object();
        private static Dictionary<string, XNamespace>? s_namespaces;
        private readonly string _namespaceName;
        private readonly int _hashCode;
        private readonly Dictionary<string, XName> _names = new Dictionary<string, XName>();

        internal XNamespace(string namespaceName)
        {
            _namespaceName = namespaceName;
            _hashCode = namespaceName.GetHashCode();
        }

        public string NamespaceName => _namespaceName;

        public XName GetName(string localName)
        {
            ArgumentNullException.ThrowIfNull(localName);
            return GetName(localName, 0, localName.Length);
        }

        public override string ToString() => _namespaceName;

        public static XNamespace None => Get("");
        public static XNamespace Xml => Get(xmlPrefixNamespace);
        public static XNamespace Xmlns => Get(xmlnsPrefixNamespace);

        public static XNamespace Get(string namespaceName)
        {
            ArgumentNullException.ThrowIfNull(namespaceName);
            return Get(namespaceName, 0, namespaceName.Length);
        }

        [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(namespaceName))]
        public static implicit operator XNamespace?(string? namespaceName) =>
            namespaceName != null ? Get(namespaceName) : null;

        public static XName operator +(XNamespace ns, string localName)
        {
            ArgumentNullException.ThrowIfNull(ns);
            return ns.GetName(localName);
        }

        public override bool Equals(object? obj) => (object)this == obj;
        public override int GetHashCode() => _hashCode;
        public static bool operator ==(XNamespace left, XNamespace right) => (object)left == (object)right;
        public static bool operator !=(XNamespace left, XNamespace right) => (object)left != (object)right;

        internal XName GetName(string localName, int index, int count)
        {
            string name = index == 0 && count == localName.Length ? localName : localName.Substring(index, count);
            lock (s_lock)
            {
                if (_names.TryGetValue(name, out XName? found))
                    return found;
                // Out of memory here throws into a Catch.Run, which leaves
                // s_lock (Catch.cs, "locks"); the table keeps the names it had.
                XName created;
                using (System.Runtime.ObjectAllocator.Lasting())
                {
                    created = new XName(this, new string(name.AsSpan()));
                    _names[created.LocalName] = created;
                }
                return created;
            }
        }

        internal static XNamespace Get(string namespaceName, int index, int count)
        {
            string name = index == 0 && count == namespaceName.Length ? namespaceName : namespaceName.Substring(index, count);
            lock (s_lock)
            {
                if (s_namespaces != null && s_namespaces.TryGetValue(name, out XNamespace? found))
                    return found;
                // As in GetName.
                XNamespace created;
                using (System.Runtime.ObjectAllocator.Lasting())
                {
                    s_namespaces ??= new Dictionary<string, XNamespace>();
                    // xml, xmlns and none keep the constants themselves: .NET's code
                    // compares those names by reference.
                    string kept = name.Length == 0 ? "" : name == xmlPrefixNamespace ? xmlPrefixNamespace
                        : name == xmlnsPrefixNamespace ? xmlnsPrefixNamespace : new string(name.AsSpan());
                    created = new XNamespace(kept);
                    s_namespaces[created.NamespaceName] = created;
                }
                return created;
            }
        }
    }

    // From XNode.cs
        public abstract class XNode : XObject
    {
        internal XNode? next;

        internal XNode() { }

                public XNode? NextNode
        {
            get
            {
                return parent == null || this == parent.content ? null : next;
            }
        }

                public XNode? PreviousNode
        {
            get
            {
                if (parent == null) return null;
                Debug.Assert(parent.content != null);
                XNode n = ((XNode)parent.content!).next!;
                XNode? p = null;
                while (n != this)
                {
                    p = n;
                    n = n.next!;
                }
                return p;
            }
        }

                public static XNodeDocumentOrderComparer DocumentOrderComparer { get; } = new XNodeDocumentOrderComparer();

                public static XNodeEqualityComparer EqualityComparer { get; } = new XNodeEqualityComparer();

                public void AddAfterSelf(object? content)
        {
            if (parent == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingParent);
            new Inserter(parent, this).Add(content);
        }

                public void AddAfterSelf(params object?[] content)
        {
            AddAfterSelf((object)content);
        }

                public void AddBeforeSelf(object? content)
        {
            if (parent == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingParent);
            XNode? p = (XNode)parent.content!;
            while (p.next != this) p = p.next!;
            if (p == parent.content) p = null;
            new Inserter(parent, p).Add(content);
        }

                public void AddBeforeSelf(params object?[] content)
        {
            AddBeforeSelf((object)content);
        }

                public IEnumerable<XElement> Ancestors()
        {
            return GetAncestors(null, false);
        }

                public IEnumerable<XElement> Ancestors(XName? name)
        {
            return name != null ? GetAncestors(name, false) : XElement.EmptySequence;
        }

                public static int CompareDocumentOrder(XNode? n1, XNode? n2)
        {
            if (n1 == n2) return 0;
            if (n1 == null) return -1;
            if (n2 == null) return 1;
            if (n1.parent != n2.parent)
            {
                int height = 0;
                XNode p1 = n1;
                while (p1.parent != null)
                {
                    p1 = p1.parent;
                    height++;
                }
                XNode p2 = n2;
                while (p2.parent != null)
                {
                    p2 = p2.parent;
                    height--;
                }
                if (p1 != p2) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingAncestor);
                if (height < 0)
                {
                    do
                    {
                        n2 = n2.parent!;
                        height++;
                    } while (height != 0);
                    if (n1 == n2) return -1;
                }
                else if (height > 0)
                {
                    do
                    {
                        n1 = n1.parent!;
                        height--;
                    } while (height != 0);
                    if (n1 == n2) return 1;
                }
                while (n1.parent != n2.parent)
                {
                    n1 = n1.parent!;
                    n2 = n2.parent!;
                }
            }
            else if (n1.parent == null)
            {
                throw new InvalidOperationException(LinqSR.InvalidOperation_MissingAncestor);
            }
            XNode n = (XNode)n1.parent!.content!;
            while (true)
            {
                n = n.next!;
                if (n == n1) return -1;
                if (n == n2) return 1;
            }
        }



                public IEnumerable<XNode> NodesAfterSelf()
        {
            XNode n = this;
            while (n.parent != null && n != n.parent.content)
            {
                n = n.next!;
                yield return n;
            }
        }

                public IEnumerable<XNode> NodesBeforeSelf()
        {
            if (parent != null)
            {
                XNode n = (XNode)parent.content!;
                do
                {
                    n = n.next!;
                    if (n == this) break;
                    yield return n;
                } while (parent != null && parent == n.parent);
            }
        }

                public IEnumerable<XElement> ElementsAfterSelf()
        {
            return GetElementsAfterSelf(null);
        }

                public IEnumerable<XElement> ElementsAfterSelf(XName? name)
        {
            return name != null ? GetElementsAfterSelf(name) : XElement.EmptySequence;
        }

                public IEnumerable<XElement> ElementsBeforeSelf()
        {
            return GetElementsBeforeSelf(null);
        }

                public IEnumerable<XElement> ElementsBeforeSelf(XName? name)
        {
            return name != null ? GetElementsBeforeSelf(name) : XElement.EmptySequence;
        }

                public bool IsAfter(XNode? node)
        {
            return CompareDocumentOrder(this, node) > 0;
        }

                public bool IsBefore(XNode? node)
        {
            return CompareDocumentOrder(this, node) < 0;
        }

                public static XNode ReadFrom(XmlReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);

            if (reader.ReadState != ReadState.Interactive) throw new InvalidOperationException(LinqSR.InvalidOperation_ExpectedInteractive);
            switch (reader.NodeType)
            {
                case XmlNodeType.Text:
                case XmlNodeType.SignificantWhitespace:
                case XmlNodeType.Whitespace:
                    return new XText(reader);
                case XmlNodeType.CDATA:
                    return new XCData(reader);
                case XmlNodeType.Comment:
                    return new XComment(reader);
                case XmlNodeType.DocumentType:
                    return new XDocumentType(reader);
                case XmlNodeType.Element:
                    return new XElement(reader);
                case XmlNodeType.ProcessingInstruction:
                    return new XProcessingInstruction(reader);
                default:
                    throw new InvalidOperationException(LinqSR.Format(LinqSR.InvalidOperation_UnexpectedNodeType, reader.NodeType));
            }
        }

                public void Remove()
        {
            if (parent == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingParent);
            parent.RemoveNode(this);
        }

                public void ReplaceWith(object? content)
        {
            if (parent == null) throw new InvalidOperationException(LinqSR.InvalidOperation_MissingParent);
            XContainer c = parent;
            XNode? p = (XNode)parent.content!;
            while (p.next != this) p = p.next!;
            if (p == parent.content) p = null;
            parent.RemoveNode(this);
            if (p != null && p.parent != c) throw new InvalidOperationException(LinqSR.InvalidOperation_ExternalCode);
            new Inserter(c, p).Add(content);
        }

                public void ReplaceWith(params object?[] content)
        {
            ReplaceWith((object)content);
        }

                public override string ToString()
        {
            return GetXmlString(GetSaveOptionsFromAnnotations());
        }

                public string ToString(SaveOptions options)
        {
            return GetXmlString(options);
        }

                public static bool DeepEquals(XNode? n1, XNode? n2)
        {
            if (n1 == n2) return true;
            if (n1 == null || n2 == null) return false;
            return n1.DeepEquals(n2);
        }

                public abstract void WriteTo(XmlWriter writer);

        internal virtual void AppendText(StringBuilder sb)
        {
        }

        internal abstract XNode CloneNode();

        internal abstract bool DeepEquals(XNode node);

        internal IEnumerable<XElement> GetAncestors(XName? name, bool self)
        {
            XElement? e = (self ? this : parent) as XElement;
            while (e != null)
            {
                if (name == null || e.name == name) yield return e;
                e = e.parent as XElement;
            }
        }

        private IEnumerable<XElement> GetElementsAfterSelf(XName? name)
        {
            XNode n = this;
            while (n.parent != null && n != n.parent.content)
            {
                n = n.next!;
                XElement? e = n as XElement;
                if (e != null && (name == null || e.name == name)) yield return e;
            }
        }

        private IEnumerable<XElement> GetElementsBeforeSelf(XName? name)
        {
            if (parent != null)
            {
                XNode n = (XNode)parent.content!;
                do
                {
                    n = n.next!;
                    if (n == this) break;
                    XElement? e = n as XElement;
                    if (e != null && (name == null || e.name == name)) yield return e;
                } while (parent != null && parent == n.parent);
            }
        }

        internal abstract int GetDeepHashCode();

        // The settings simulate a non-validating processor with the external
        // entity resolution disabled. The processing of the internal subset is
        // enabled by default. In order to prevent DoS attacks, the expanded
        // size of the internal subset is limited to 10 million characters.
        internal static XmlReaderSettings GetXmlReaderSettings(LoadOptions o)
        {
            XmlReaderSettings rs = new XmlReaderSettings();
            if ((o & LoadOptions.PreserveWhitespace) == 0) rs.IgnoreWhitespace = true;

            // DtdProcessing.Parse; Parse is not defined in the public contract
            rs.DtdProcessing = (DtdProcessing)2;
            rs.MaxCharactersFromEntities = (long)1e7;
            // rs.XmlResolver = null;
            return rs;
        }

        internal static XmlWriterSettings GetXmlWriterSettings(SaveOptions o)
        {
            XmlWriterSettings ws = new XmlWriterSettings();
            if ((o & SaveOptions.DisableFormatting) == 0) ws.Indent = true;
            if ((o & SaveOptions.OmitDuplicateNamespaces) != 0) ws.NamespaceHandling |= NamespaceHandling.OmitDuplicates;
            return ws;
        }

        private string GetXmlString(SaveOptions o)
        {
            using (StringWriter sw = new StringWriter(CultureInfo.InvariantCulture))
            {
                XmlWriterSettings ws = new XmlWriterSettings();
                ws.OmitXmlDeclaration = true;
                if ((o & SaveOptions.DisableFormatting) == 0) ws.Indent = true;
                if ((o & SaveOptions.OmitDuplicateNamespaces) != 0) ws.NamespaceHandling |= NamespaceHandling.OmitDuplicates;
                if (this is XText) ws.ConformanceLevel = ConformanceLevel.Fragment;
                using (XmlWriter w = XmlWriter.Create(sw, ws))
                {
                    XDocument? n = this as XDocument;
                    if (n != null)
                    {
                        n.WriteContentTo(w);
                    }
                    else
                    {
                        WriteTo(w);
                    }
                }
                return sw.ToString();
            }
        }
    }

    // From XNodeDocumentOrderComparer.cs
        public sealed class XNodeDocumentOrderComparer :
        IComparer<XNode?>
    {
                public int Compare(XNode? x, XNode? y)
        {
            return XNode.CompareDocumentOrder(x, y);
        }

    }

    // From XNodeEqualityComparer.cs
        public sealed class XNodeEqualityComparer :
        IEqualityComparer<XNode>
    {
                public bool Equals(XNode? x, XNode? y)
        {
            return XNode.DeepEquals(x, y);
        }

                public int GetHashCode(XNode obj)
        {
            return obj != null ? obj.GetDeepHashCode() : 0;
        }


    }

    // From XObject.cs
        public abstract class XObject : IXmlLineInfo, ISpanFormattable
    {
        // ISpanFormattable (not on .NET's) so that $"{x}" builds in zero mode,
        // whose interpolation takes only that; it gives ToString().
        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString() ?? "";

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            string text = ToString() ?? "";
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        internal XContainer? parent;
        internal object? annotations;

        internal XObject() { }

                public string BaseUri
        {
            get
            {
                XObject? o = this;
                while (true)
                {
                    while (o != null && o.annotations == null)
                    {
                        o = o.parent;
                    }
                    if (o == null) break;
                    BaseUriAnnotation? a = o.Annotation<BaseUriAnnotation>();
                    if (a != null) return a.baseUri;
                    o = o.parent;
                }
                return "";
            }
        }

                public XDocument? Document
        {
            get
            {
                XObject n = this;
                while (n.parent != null) n = n.parent;

                XDocument? doc = n as XDocument;

                return doc;
            }
        }

                public abstract XmlNodeType NodeType { get; }

                public XElement? Parent
        {
            get { return parent as XElement; }
        }

                public void AddAnnotation(object annotation)
        {
            ArgumentNullException.ThrowIfNull(annotation);

            if (annotations == null)
            {
                annotations = annotation is object[]? new object[] { annotation } : annotation;
            }
            else
            {
                object?[]? a = annotations as object[];
                if (a == null)
                {
                    annotations = new object[] { annotations, annotation };
                }
                else
                {
                    int i = 0;
                    while (i < a.Length && a[i] != null) i++;
                    if (i == a.Length)
                    {
                        var more = new object?[i * 2];
                        a.AsSpan().CopyTo(more);
                        a = more;
                        annotations = a;
                    }
                    a[i] = annotation;
                }
            }
        }

                public T? Annotation<T>() where T : class
        {
            if (annotations != null)
            {
                object?[]? a = annotations as object[];
                if (a == null) return annotations as T;
                for (int i = 0; i < a.Length; i++)
                {
                    object? obj = a[i];
                    if (obj == null) break;
                    T? result = obj as T;
                    if (result != null) return result;
                }
            }
            return null;
        }

                public IEnumerable<T> Annotations<T>() where T : class
        {
            if (annotations != null)
            {
                object?[]? a = annotations as object[];
                if (a == null)
                {
                    T? result = annotations as T;
                    if (result != null) yield return result;
                }
                else
                {
                    for (int i = 0; i < a.Length; i++)
                    {
                        object? obj = a[i];
                        if (obj == null) break;
                        T? result = obj as T;
                        if (result != null) yield return result;
                    }
                }
            }
        }

                public void RemoveAnnotations<T>() where T : class
        {
            if (annotations != null)
            {
                object?[]? a = annotations as object[];
                if (a == null)
                {
                    if (annotations is T) annotations = null;
                }
                else
                {
                    int i = 0, j = 0;
                    while (i < a.Length)
                    {
                        object? obj = a[i];
                        if (obj == null) break;
                        if (!(obj is T)) a[j++] = obj;
                        i++;
                    }
                    if (j == 0)
                    {
                        annotations = null;
                    }
                    else
                    {
                        while (j < i) a[j++] = null;
                    }
                }
            }
        }



        bool IXmlLineInfo.HasLineInfo()
        {
            return Annotation<LineInfoAnnotation>() != null;
        }

        int IXmlLineInfo.LineNumber
        {
            get
            {
                LineInfoAnnotation? a = Annotation<LineInfoAnnotation>();
                if (a != null) return a.lineNumber;
                return 0;
            }
        }

        int IXmlLineInfo.LinePosition
        {
            get
            {
                LineInfoAnnotation? a = Annotation<LineInfoAnnotation>();
                if (a != null) return a.linePosition;
                return 0;
            }
        }

        internal bool HasBaseUri
        {
            get
            {
                return Annotation<BaseUriAnnotation>() != null;
            }
        }

        internal bool NotifyChanged(object sender, XObjectChangeEventArgs e)
        {
            bool notify = false;
            XObject? o = this;
            while (true)
            {
                while (o != null && o.annotations == null)
                {
                    o = o.parent;
                }
                if (o == null) break;
                XObjectChangeAnnotation? a = o.Annotation<XObjectChangeAnnotation>();
                if (a != null)
                {
                    notify = true;
                    a.changed?.Invoke(sender, e);
                }
                o = o.parent;
            }
            return notify;
        }

        internal bool NotifyChanging(object sender, XObjectChangeEventArgs e)
        {
            bool notify = false;
            XObject? o = this;
            while (true)
            {
                while (o != null && o.annotations == null)
                {
                    o = o.parent;
                }
                if (o == null) break;
                XObjectChangeAnnotation? a = o.Annotation<XObjectChangeAnnotation>();
                if (a != null)
                {
                    notify = true;
                    a.changing?.Invoke(sender, e);
                }
                o = o.parent;
            }
            return notify;
        }

        internal void SetBaseUri(string baseUri)
        {
            AddAnnotation(new BaseUriAnnotation(baseUri));
        }

        internal void SetLineInfo(int lineNumber, int linePosition)
        {
            AddAnnotation(new LineInfoAnnotation(lineNumber, linePosition));
        }

        internal bool SkipNotify()
        {
            XObject? o = this;
            while (true)
            {
                while (o != null && o.annotations == null)
                {
                    o = o.parent;
                }
                if (o == null) return true;
                if (o.Annotation<XObjectChangeAnnotation>() != null) return false;
                o = o.parent;
            }
        }

        // A SaveOptions annotation, boxed, or null (.NET: AnnotationForSealedType).
        internal object? FindSaveOptions()
        {
            object[]? a = annotations as object[];
            if (a == null)
                return annotations is SaveOptions ? annotations : null;
            for (int i = 0; i < a.Length; i++)
            {
                object obj = a[i];
                if (obj == null) break;
                if (obj is SaveOptions) return obj;
            }
            return null;
        }

                internal SaveOptions GetSaveOptionsFromAnnotations()
        {
            XObject? o = this;
            while (true)
            {
                while (o != null && o.annotations == null)
                {
                    o = o.parent;
                }
                if (o == null)
                {
                    return SaveOptions.None;
                }
                object? saveOptions = o.FindSaveOptions();
                if (saveOptions != null)
                {
                    return (SaveOptions)saveOptions;
                }
                o = o.parent;
            }
        }
    }

    // From XObjectChangeAnnotation.cs
    internal sealed class XObjectChangeAnnotation
    {
        internal EventHandler<XObjectChangeEventArgs>? changing;
        internal EventHandler<XObjectChangeEventArgs>? changed;
    }

    // From XObjectChangeEventArgs.cs
        public class XObjectChangeEventArgs : EventArgs
    {
        private readonly XObjectChange _objectChange;

                public static readonly XObjectChangeEventArgs Add = new XObjectChangeEventArgs(XObjectChange.Add);

                public static readonly XObjectChangeEventArgs Remove = new XObjectChangeEventArgs(XObjectChange.Remove);

                public static readonly XObjectChangeEventArgs Name = new XObjectChangeEventArgs(XObjectChange.Name);

                public static readonly XObjectChangeEventArgs Value = new XObjectChangeEventArgs(XObjectChange.Value);

                public XObjectChangeEventArgs(XObjectChange objectChange)
        {
            _objectChange = objectChange;
        }

                public XObjectChange ObjectChange
        {
            get { return _objectChange; }
        }
    }

    // From XProcessingInstruction.cs
        public class XProcessingInstruction : XNode
    {
        internal string target;
        internal string data;

                public XProcessingInstruction(string target, string data)
        {
            ArgumentNullException.ThrowIfNull(data);

            ValidateName(target);
            this.target = target;
            this.data = data;
        }

                public XProcessingInstruction(XProcessingInstruction other)
        {
            ArgumentNullException.ThrowIfNull(other);

            this.target = other.target;
            this.data = other.data;
        }

        internal XProcessingInstruction(XmlReader r)
        {
            target = r.Name;
            data = r.Value;
            r.Read();
        }

                public string Data
        {
            get
            {
                return data;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                data = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.ProcessingInstruction;
            }
        }

                public string Target
        {
            get
            {
                return target;
            }
            set
            {
                ValidateName(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Name);
                target = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Name);
            }
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteProcessingInstruction(target, data);
        }

        internal override XNode CloneNode()
        {
            return new XProcessingInstruction(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            XProcessingInstruction? other = node as XProcessingInstruction;
            return other != null && target == other.target && data == other.data;
        }

        internal override int GetDeepHashCode()
        {
            return target.GetHashCode() ^ data.GetHashCode();
        }

        private static void ValidateName(string name)
        {
            XLinqConvert.VerifyNCName(name);
            if (string.Equals(name, "xml", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(LinqSR.Format(LinqSR.Argument_InvalidPIName, name));
        }
    }

    // From XText.cs
        public class XText : XNode
    {
        internal string text;

                public XText(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            text = value;
        }

                public XText(XText other)
        {
            ArgumentNullException.ThrowIfNull(other);

            text = other.text;
        }

        internal XText(XmlReader r)
        {
            text = r.Value;
            r.Read();
        }

                public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Text;
            }
        }

                public string Value
        {
            get
            {
                return text;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                bool notify = NotifyChanging(this, XObjectChangeEventArgs.Value);
                text = value;
                if (notify) NotifyChanged(this, XObjectChangeEventArgs.Value);
            }
        }

                public override void WriteTo(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            if (parent is XDocument)
            {
                writer.WriteWhitespace(text);
            }
            else
            {
                writer.WriteString(text);
            }
        }

        internal override void AppendText(StringBuilder sb)
        {
            sb.Append(text);
        }

        internal override XNode CloneNode()
        {
            return new XText(this);
        }

        internal override bool DeepEquals(XNode node)
        {
            return node != null && NodeType == node.NodeType && text == ((XText)node).text;
        }

        internal override int GetDeepHashCode()
        {
            return text.GetHashCode();
        }
    }

    // .NET's messages for System.Xml.Linq (Strings.resx).
    internal static class LinqSR
    {
        internal const string Argument_AddAttribute = "An attribute cannot be added to content.";
        internal const string Argument_AddNode = "A node of type {0} cannot be added to content.";
        internal const string Argument_AddNonWhitespace = "Non-whitespace characters cannot be added to content.";
        internal const string Argument_ConvertToString = "The argument cannot be converted to a string.";
        internal const string Argument_InvalidExpandedName = "'{0}' is an invalid expanded name.";
        internal const string Argument_InvalidPIName = "'{0}' is an invalid name for a processing instruction.";
        internal const string Argument_NamespaceDeclarationPrefixed = "The prefix '{0}' cannot be bound to the empty namespace name.";
        internal const string Argument_NamespaceDeclarationXml = "The prefix 'xml' is bound to the namespace name 'http://www.w3.org/XML/1998/namespace'. Other prefixes must not be bound to this namespace name, and it must not be declared as the default namespace.";
        internal const string Argument_NamespaceDeclarationXmlns = "The prefix 'xmlns' is bound to the namespace name 'http://www.w3.org/2000/xmlns/'. It must not be declared. Other prefixes must not be bound to this namespace name, and it must not be declared as the default namespace.";
        internal const string Argument_XObjectValue = "An XObject cannot be used as a value.";
        internal const string InvalidOperation_DocumentStructure = "This operation would create an incorrectly structured document.";
        internal const string InvalidOperation_DuplicateAttribute = "Duplicate attribute.";
        internal const string InvalidOperation_ExpectedEndOfFile = "The XmlReader state should be EndOfFile after this operation.";
        internal const string InvalidOperation_ExpectedInteractive = "The XmlReader state should be Interactive.";
        internal const string InvalidOperation_ExpectedNodeType = "The XmlReader must be on a node of type {0} instead of a node of type {1}.";
        internal const string InvalidOperation_ExternalCode = "This operation was corrupted by external code.";
        internal const string InvalidOperation_MissingAncestor = "A common ancestor is missing.";
        internal const string InvalidOperation_MissingParent = "The parent is missing.";
        internal const string InvalidOperation_MissingRoot = "The root element is missing.";
        internal const string InvalidOperation_UnexpectedNodeType = "The XmlReader should not be on a node of type {0}.";
        internal const string InvalidOperation_UnresolvedEntityReference = "The XmlReader cannot resolve entity references.";
        internal static string Format(string format, params object?[] args) => XmlChars.Format(format, ToStrings(args));
        // Enum names: zero mode's enum ToString gives the number.
        internal static string NodeTypeName(XmlNodeType type) => type switch
        {
            XmlNodeType.None => "None",
            XmlNodeType.Element => "Element",
            XmlNodeType.Attribute => "Attribute",
            XmlNodeType.Text => "Text",
            XmlNodeType.CDATA => "CDATA",
            XmlNodeType.EntityReference => "EntityReference",
            XmlNodeType.Entity => "Entity",
            XmlNodeType.ProcessingInstruction => "ProcessingInstruction",
            XmlNodeType.Comment => "Comment",
            XmlNodeType.Document => "Document",
            XmlNodeType.DocumentType => "DocumentType",
            XmlNodeType.DocumentFragment => "DocumentFragment",
            XmlNodeType.Notation => "Notation",
            XmlNodeType.Whitespace => "Whitespace",
            XmlNodeType.SignificantWhitespace => "SignificantWhitespace",
            XmlNodeType.EndElement => "EndElement",
            XmlNodeType.EndEntity => "EndEntity",
            XmlNodeType.XmlDeclaration => "XmlDeclaration",
            _ => ((int)type).ToString(),
        };

        private static string?[] ToStrings(object?[] args)
        {
            var strings = new string?[args.Length];
            for (int i = 0; i < args.Length; i++)
                strings[i] = args[i] is XmlNodeType type ? NodeTypeName(type) : args[i]?.ToString();
            return strings;
        }
    }

    // XmlConvert's members LINQ to XML uses, as .NET's.
    internal static class XLinqConvert
    {
        internal static string ToString(int value) => value.ToString(null, CultureInfo.InvariantCulture);
        internal static string ToString(long value) => value.ToString(null, CultureInfo.InvariantCulture);
        internal static string ToString(short value) => value.ToString(null, CultureInfo.InvariantCulture);
        internal static string ToString(sbyte value) => value.ToString(null, CultureInfo.InvariantCulture);
        internal static string ToString(decimal value) => value.ToString(null, CultureInfo.InvariantCulture);
        internal static string ToString(bool value) => value ? "true" : "false";
        internal static string ToString(double value) => XmlChars.ToString(value);
        internal static string ToString(float value) => XmlChars.ToString(value);

        internal static bool ToBoolean(string s) => XmlConvert.ToBoolean(s);
        internal static int ToInt32(string s) => XmlConvert.ToInt32(s);
        internal static long ToInt64(string s) => XmlConvert.ToInt64(s);
        internal static decimal ToDecimal(string s) => XmlConvert.ToDecimal(s);
        internal static double ToDouble(string s) => XmlConvert.ToDouble(s);
        internal static float ToSingle(string s) => XmlConvert.ToSingle(s);
        internal static uint ToUInt32(string s) => uint.Parse(s, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, NumberFormatInfo.InvariantInfo);
        internal static ulong ToUInt64(string s) => ulong.Parse(s, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, NumberFormatInfo.InvariantInfo);

        // A name without a prefix: XmlException at the first character that can't be in one.
        internal static string VerifyNCName(string name)
        {
            XmlChars.ThrowIfNullOrEmpty(name, nameof(name));
            int end = XmlChars.ParseNCName(name, 0);
            if (end != name.Length)
                throw InvalidNameChar(name, end);
            return name;
        }

        // A name, colons allowed anywhere (ParseNameNoNamespaces).
        internal static string VerifyName(string name)
        {
            XmlChars.ThrowIfNullOrEmpty(name, nameof(name));
            int end = ParseName(name);
            if (end != name.Length)
                throw InvalidNameChar(name, end);
            return name;
        }

        private static int ParseName(string s)
        {
            int i = 0;
            if (i < s.Length && (XmlChars.IsNCNameStartChar(s[i]) || s[i] == ':'))
            {
                i++;
                while (i < s.Length && (XmlChars.IsNCNameChar(s[i]) || s[i] == ':'))
                    i++;
            }
            return i;
        }

        private static XmlException InvalidNameChar(string name, int index) =>
            new XmlException(index == 0 ? "Name cannot begin with the '{0}' character, hexadecimal value {1}." : "The '{0}' character, hexadecimal value {1}, cannot be included in a name.",
                XmlException.BuildCharExceptionArgs(name, index), 0, index + 1, null);
    }

    // What .NET's LINQ to XML takes from elsewhere (EnumerableHelpers and the like).
    internal static class XLinqHelpers
    {
        internal static T[] ToArray<T>(IEnumerable<T> source, out int count)
        {
            var items = new List<T>();
            foreach (T item in source)
                items.Add(item);
            count = items.Count;
            return items.ToArray();
        }

        // Sorts the first count items (an insertion sort: document order is
        // usually nearly sorted already).
        internal static void Sort<T>(T[] items, int count, IComparer<T> comparer)
        {
            for (int i = 1; i < count; i++)
            {
                T item = items[i];
                int j = i - 1;
                while (j >= 0 && comparer.Compare(items[j], item) > 0)
                {
                    items[j + 1] = items[j];
                    j--;
                }
                items[j + 1] = item;
            }
        }

        internal static bool ContainsNonWhitespace(string s)
        {
            foreach (char c in s)
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n')
                    return true;
            return false;
        }

        internal static void ThrowIfNullOrEmpty(string value, string paramName) => XmlChars.ThrowIfNullOrEmpty(value, paramName);
    }
}
