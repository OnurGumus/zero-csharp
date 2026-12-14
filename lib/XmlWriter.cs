// XML: .NET's System.Xml XmlWriter, so code written against it compiles here
// and on .NET alike.
//
//   var text = new StringBuilder();
//   using (XmlWriter xml = XmlWriter.Create(text, new XmlWriterSettings { Indent = true }))
//   {
//       xml.WriteStartElement("book");
//       xml.WriteAttributeString("id", "7");
//       xml.WriteElementString("title", "Dune");
//       xml.WriteEndElement();
//   }
//
// XmlWriter.Create gives a writer that checks the document stays well
// formed, as .NET's does: a second root element, an attribute after
// content, a name that isn't a name, or a character XML can't hold throws,
// with .NET's message. Text is escaped (& < > in content; " and line breaks
// too in attributes), elements are indented when asked, and namespaces get
// their xmlns declarations, with prefixes made up where none is given.
//
// The writer follows .NET's own (dotnet/runtime's System.Private.Xml, MIT
// license, see lib/THIRD-PARTY-NOTICES.txt): XmlWellFormedWriter's state
// tables, namespace stack and special attributes, and
// XmlEncodedRawTextWriter's escaping and layout, ported without .NET's
// unsafe pointer loops, async methods and buffer tricks.
// scripts/xml-check compares the output and the exceptions with .NET 11's
// over random sequences of calls.
//
// What differs from .NET:
// - Output goes to a Stream, a TextWriter or a StringBuilder; no file
//   names, no async methods, no XmlWriter over an XmlWriter.
// - The text is handed to the output when it passes 6 KB, at the start of
//   a call, not in the middle of one as .NET's buffer fills: an element
//   whose start tag straddles that point may be written <a></a> where .NET
//   writes <a />, or be indented differently.
// - A character the Stream's encoding can't hold isn't written as a
//   character reference: use an encoding that holds it (UTF-8, UTF-16).
// - Exceptions leave the writer in WriteState.Error as on .NET; in zero
//   mode a throw ends the program unless a Catch.Run waits for it.

#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace System.Xml
{
    /// <summary>What a writer accepts: a whole document, a fragment, or whatever comes first.</summary>
    public enum ConformanceLevel
    {
        Auto = 0,
        Fragment = 1,
        Document = 2,
    }

    /// <summary>What a writer does with line breaks in text.</summary>
    public enum NewLineHandling
    {
        /// <summary>Line breaks become NewLineChars; in attributes, character references.</summary>
        Replace = 0,
        /// <summary>Line breaks that wouldn't read back as they are become character references.</summary>
        Entitize = 1,
        /// <summary>Written as they are.</summary>
        None = 2,
    }

    /// <summary>Where a writer is: before anything, in a start tag, in an attribute, in content, closed.</summary>
    public enum WriteState
    {
        Start = 0,
        Prolog = 1,
        Element = 2,
        Attribute = 3,
        Content = 4,
        Closed = 5,
        Error = 6,
    }

    /// <summary>The xml:space in scope.</summary>
    public enum XmlSpace
    {
        None = 0,
        Default = 1,
        Preserve = 2,
    }

    /// <summary>Whether a writer leaves out namespace declarations already in scope.</summary>
    [Flags]
    public enum NamespaceHandling
    {
        Default = 0,
        OmitDuplicates = 1,
    }

    /// <summary>How XmlWriter.Create's writer writes.</summary>
    public sealed class XmlWriterSettings
    {
        private NamespaceHandling _namespaceHandling;
        private string _indentChars = "  ";
        private string _newLineChars = Environment.NewLine;
        private NewLineHandling _newLineHandling = NewLineHandling.Replace;
        private ConformanceLevel _conformanceLevel = ConformanceLevel.Document;

        public XmlWriterSettings() { }

        /// <summary>The encoding of a Stream's text; UTF-8 with a byte order mark by default.</summary>
        public Encoding Encoding { get; set; } = Encoding.UTF8;

        /// <summary>Whether elements go on lines of their own, indented by depth.</summary>
        public bool Indent { get; set; }

        /// <summary>What one level of indentation is; two spaces by default.</summary>
        public string IndentChars
        {
            get => _indentChars;
            set => _indentChars = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>The line break written; Environment.NewLine by default.</summary>
        public string NewLineChars
        {
            get => _newLineChars;
            set => _newLineChars = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>What happens to line breaks in text.</summary>
        public NewLineHandling NewLineHandling
        {
            get => _newLineHandling;
            set
            {
                if ((uint)value > (uint)NewLineHandling.None)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _newLineHandling = value;
            }
        }

        /// <summary>Whether each attribute goes on a line of its own (with Indent).</summary>
        public bool NewLineOnAttributes { get; set; }

        /// <summary>Whether to leave out the &lt;?xml ...?&gt; declaration.</summary>
        public bool OmitXmlDeclaration { get; set; }

        /// <summary>Whether a whole document, a fragment, or either is written.</summary>
        public ConformanceLevel ConformanceLevel
        {
            get => _conformanceLevel;
            set
            {
                if ((uint)value > (uint)ConformanceLevel.Document)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _conformanceLevel = value;
            }
        }

        /// <summary>Whether characters XML can't hold throw.</summary>
        public bool CheckCharacters { get; set; } = true;

        /// <summary>Whether disposing the writer closes the stream or TextWriter.</summary>
        public bool CloseOutput { get; set; }

        /// <summary>Whether disposing the writer ends the elements still open.</summary>
        public bool WriteEndDocumentOnClose { get; set; } = true;

        /// <summary>Whether namespace declarations already in scope are left out.</summary>
        public NamespaceHandling NamespaceHandling
        {
            get => _namespaceHandling;
            set
            {
                if ((uint)value > (uint)NamespaceHandling.OmitDuplicates)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _namespaceHandling = value;
            }
        }

        /// <summary>A copy.</summary>
        public XmlWriterSettings Clone() => new XmlWriterSettings
        {
            Encoding = Encoding,
            _indentChars = _indentChars,
            _newLineChars = _newLineChars,
            Indent = Indent,
            _newLineHandling = _newLineHandling,
            NewLineOnAttributes = NewLineOnAttributes,
            OmitXmlDeclaration = OmitXmlDeclaration,
            _conformanceLevel = _conformanceLevel,
            CheckCharacters = CheckCharacters,
            CloseOutput = CloseOutput,
            WriteEndDocumentOnClose = WriteEndDocumentOnClose,
            _namespaceHandling = _namespaceHandling,
        };
    }

    /// <summary>Writes XML, one node at a time, checking it stays well formed.</summary>
    public abstract class XmlWriter : IDisposable
    {
        /// <summary>A writer to <paramref name="output"/>, in settings.Encoding.</summary>
        public static XmlWriter Create(Stream output, XmlWriterSettings? settings = null)
        {
            if (output == null)
                throw new ArgumentNullException(nameof(output));
            settings ??= new XmlWriterSettings();
            var raw = new XmlRawTextWriter(new XmlOutput(output, settings.Encoding, settings.CloseOutput), settings, settings.Encoding);
            return new XmlWellFormedWriter(raw, settings);
        }

        /// <summary>A writer to <paramref name="output"/>; the declaration names the writer's Encoding.</summary>
        public static XmlWriter Create(TextWriter output, XmlWriterSettings? settings = null)
        {
            if (output == null)
                throw new ArgumentNullException(nameof(output));
            settings ??= new XmlWriterSettings();
            var raw = new XmlRawTextWriter(new XmlOutput(output, settings.CloseOutput), settings, output.Encoding);
            return new XmlWellFormedWriter(raw, settings);
        }

        /// <summary>A writer that appends to <paramref name="output"/>; its declaration says utf-16.</summary>
        public static XmlWriter Create(StringBuilder output, XmlWriterSettings? settings = null)
        {
            if (output == null)
                throw new ArgumentNullException(nameof(output));
            settings ??= new XmlWriterSettings();
            var raw = new XmlRawTextWriter(new XmlOutput(output), settings, Encoding.Unicode);
            return new XmlWellFormedWriter(raw, settings);
        }

        /// <summary>Where the writer is.</summary>
        public abstract WriteState WriteState { get; }

        /// <summary>The settings it was made with.</summary>
        public virtual XmlWriterSettings? Settings => null;

        /// <summary>The xml:space in scope.</summary>
        public virtual XmlSpace XmlSpace => XmlSpace.Default;

        /// <summary>The xml:lang in scope, or null.</summary>
        public virtual string? XmlLang => "";

        public abstract void WriteStartDocument();
        public abstract void WriteStartDocument(bool standalone);
        public abstract void WriteEndDocument();
        public abstract void WriteDocType(string name, string? pubid, string? sysid, string? subset);
        public abstract void WriteStartElement(string? prefix, string localName, string? ns);
        public abstract void WriteEndElement();
        public abstract void WriteFullEndElement();
        public abstract void WriteStartAttribute(string? prefix, string localName, string? ns);
        public abstract void WriteEndAttribute();
        public abstract void WriteCData(string text);
        public abstract void WriteComment(string text);
        public abstract void WriteProcessingInstruction(string name, string text);
        public abstract void WriteEntityRef(string name);
        public abstract void WriteCharEntity(char ch);
        public abstract void WriteWhitespace(string ws);
        public abstract void WriteString(string text);
        public abstract void WriteSurrogateCharEntity(char lowChar, char highChar);
        public abstract void WriteChars(char[] buffer, int index, int count);
        public abstract void WriteRaw(char[] buffer, int index, int count);
        public abstract void WriteRaw(string data);
        public abstract void WriteBase64(byte[] buffer, int index, int count);
        public abstract void Flush();
        public abstract string? LookupPrefix(string ns);

        public void WriteStartElement(string localName, string ns) => WriteStartElement(null, localName, ns);
        public void WriteStartElement(string localName) => WriteStartElement(null, localName, null);

        public void WriteStartAttribute(string localName, string ns) => WriteStartAttribute(null, localName, ns);
        public void WriteStartAttribute(string localName) => WriteStartAttribute(null, localName, null);

        public void WriteAttributeString(string localName, string value)
        {
            WriteStartAttribute(null, localName, null);
            WriteString(value);
            WriteEndAttribute();
        }

        public void WriteAttributeString(string localName, string ns, string value)
        {
            WriteStartAttribute(null, localName, ns);
            WriteString(value);
            WriteEndAttribute();
        }

        public void WriteAttributeString(string? prefix, string localName, string? ns, string value)
        {
            WriteStartAttribute(prefix, localName, ns);
            WriteString(value);
            WriteEndAttribute();
        }

        public void WriteElementString(string localName, string value) => WriteElementString(null, localName, null, value);
        public void WriteElementString(string localName, string ns, string value) => WriteElementString(null, localName, ns, value);

        public void WriteElementString(string? prefix, string localName, string? ns, string value)
        {
            WriteStartElement(prefix, localName, ns);
            if (value != null && value.Length != 0)
                WriteString(value);
            WriteEndElement();
        }

        /// <summary>A name, checked to be one (it may have a prefix).</summary>
        public virtual void WriteName(string name) => WriteString(XmlChars.VerifyQName(name, xmlException: false));

        /// <summary>A name token, checked.</summary>
        public virtual void WriteNmToken(string name)
        {
            XmlChars.ThrowIfNullOrEmpty(name, nameof(name));
            for (int i = 0; i < name.Length; i++)
                if (!XmlChars.IsNCNameChar(name[i]) && name[i] != ':')
                    throw new ArgumentException(XmlChars.Format("Invalid name character in '{0}'. The '{1}' character, hexadecimal value {2}, cannot be included in a name.", name, XmlChars.CharArgs(name, i)));
            WriteString(name);
        }

        /// <summary>A name in namespace <paramref name="ns"/>, with the prefix that namespace has in scope.</summary>
        public virtual void WriteQualifiedName(string localName, string ns)
        {
            if (!string.IsNullOrEmpty(ns))
            {
                string? prefix = LookupPrefix(ns);
                if (prefix == null)
                    throw new ArgumentException("The '" + ns + "' namespace is not defined.");
                WriteString(prefix);
                WriteString(":");
            }
            WriteString(localName);
        }

        /// <summary>Writes the attributes at the reader's position: all of an element's or
        /// XML declaration's, or the current attribute and those after it.</summary>
        public virtual void WriteAttributes(XmlReader reader, bool defattr)
        {
            ArgumentNullException.ThrowIfNull(reader);

            if (reader.NodeType is XmlNodeType.Element or XmlNodeType.XmlDeclaration)
            {
                if (reader.MoveToFirstAttribute())
                {
                    WriteAttributes(reader, defattr);
                    reader.MoveToElement();
                }
            }
            else if (reader.NodeType != XmlNodeType.Attribute)
            {
                throw new XmlException("The current position on the Reader is neither an element nor an attribute.");
            }
            else
            {
                do
                {
                    if (defattr || !reader.IsDefault)
                    {
                        WriteStartAttribute(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                        while (reader.ReadAttributeValue())
                        {
                            if (reader.NodeType == XmlNodeType.EntityReference)
                            {
                                WriteEntityRef(reader.Name);
                            }
                            else
                            {
                                WriteString(reader.Value);
                            }
                        }
                        WriteEndAttribute();
                    }
                }
                while (reader.MoveToNextAttribute());
            }
        }

        /// <summary>Copies the reader's current node, with its children, and moves the
        /// reader past it.</summary>
        public virtual void WriteNode(XmlReader reader, bool defattr)
        {
            ArgumentNullException.ThrowIfNull(reader);

            int d = reader.NodeType == XmlNodeType.None ? -1 : reader.Depth;
            do
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                        WriteAttributes(reader, defattr);
                        if (reader.IsEmptyElement)
                        {
                            WriteEndElement();
                        }
                        break;
                    case XmlNodeType.Text:
                        // .NET reads XmlReader.Create's reader in chunks here, which
                        // leaves it as ValueForWriteNode does
                        WriteString(reader is XmlTextReaderImpl impl ? impl.ValueForWriteNode() : reader.Value);
                        break;
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        WriteWhitespace(reader.Value);
                        break;
                    case XmlNodeType.CDATA:
                        WriteCData(reader.Value);
                        break;
                    case XmlNodeType.EntityReference:
                        WriteEntityRef(reader.Name);
                        break;
                    case XmlNodeType.XmlDeclaration:
                    case XmlNodeType.ProcessingInstruction:
                        WriteProcessingInstruction(reader.Name, reader.Value);
                        break;
                    case XmlNodeType.DocumentType:
                        WriteDocType(reader.Name, reader.GetAttribute("PUBLIC"), reader.GetAttribute("SYSTEM"), reader.Value);
                        break;
                    case XmlNodeType.Comment:
                        WriteComment(reader.Value);
                        break;
                    case XmlNodeType.EndElement:
                        WriteFullEndElement();
                        break;
                }
            } while (reader.Read() && (d < reader.Depth || (d == reader.Depth && reader.NodeType == XmlNodeType.EndElement)));
        }

        public virtual void WriteValue(string value) { if (value != null) WriteString(value); }
        public virtual void WriteValue(bool value) => WriteString(value ? "true" : "false");
        public virtual void WriteValue(int value) => WriteString(value.ToString(CultureInfo.InvariantCulture));
        public virtual void WriteValue(long value) => WriteString(value.ToString(CultureInfo.InvariantCulture));
        public virtual void WriteValue(decimal value) => WriteString(value.ToString(CultureInfo.InvariantCulture));
        public virtual void WriteValue(float value) => WriteString(XmlChars.ToString(value));
        public virtual void WriteValue(double value) => WriteString(XmlChars.ToString(value));

        /// <summary>Ends what is still open and closes the writer.</summary>
        public virtual void Close() { }

        public void Dispose()
        {
            Dispose(true);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing && WriteState != WriteState.Closed)
                Close();
        }
    }

    /// <summary>An error in XML: text that isn't well formed, or a document that would not be.</summary>
    // (On .NET it derives from SystemException, which zerocore doesn't have.)
    public class XmlException : Exception
    {
        public XmlException() : base("An XML error has occurred.") { }
        public XmlException(string message) : base(message ?? "An XML error has occurred.") { }

        public XmlException(string message, Exception innerException)
            : this(message, innerException, 0, 0) { }

        // .NET's FormatUserMessage: the position is added when there is one.
        public XmlException(string message, Exception? innerException, int lineNumber, int linePosition)
            : base(message == null ? CreateMessage("An XML error has occurred.", null, lineNumber, linePosition)
                : lineNumber == 0 && linePosition == 0 ? message : CreateMessage("{0}", new[] { message }, lineNumber, linePosition), innerException)
        {
            LineNumber = lineNumber;
            LinePosition = linePosition;
        }

        // .NET's internal constructors: a resource string and its arguments,
        // formatted by CreateMessage, which adds the position when the line isn't 0.
        internal XmlException(string res, string arg) : this(res, new[] { arg }, null, 0, 0, null) { }
        internal XmlException(string res, string arg, string sourceUri) : this(res, new[] { arg }, null, 0, 0, sourceUri) { }
        internal XmlException(string res, string?[] args) : this(res, args, null, 0, 0, null) { }
        internal XmlException(string res, string arg, int lineNumber, int linePosition, string sourceUri)
            : this(res, new[] { arg }, null, lineNumber, linePosition, sourceUri) { }
        internal XmlException(string res, string?[] args, int lineNumber, int linePosition, string? sourceUri)
            : this(res, args, null, lineNumber, linePosition, sourceUri) { }
        internal XmlException(string res, string arg, IXmlLineInfo? lineInfo) : this(res, new[] { arg }, lineInfo) { }
        internal XmlException(string res, string?[] args, IXmlLineInfo? lineInfo)
            : this(res, args, null, lineInfo == null ? 0 : lineInfo.LineNumber, lineInfo == null ? 0 : lineInfo.LinePosition, null) { }
        internal XmlException(string res, string arg, Exception? innerException, IXmlLineInfo? lineInfo)
            : this(res, new[] { arg }, innerException, lineInfo == null ? 0 : lineInfo.LineNumber, lineInfo == null ? 0 : lineInfo.LinePosition, null) { }

        internal XmlException(string res, string?[] args, Exception? innerException, int lineNumber, int linePosition, string? sourceUri)
            : base(CreateMessage(res, args, lineNumber, linePosition), innerException)
        {
            LineNumber = lineNumber;
            LinePosition = linePosition;
            SourceUri = sourceUri;
        }

        /// <summary>Where the XML came from; "" for a stream or a TextReader.</summary>
        public string? SourceUri { get; }

        private static string CreateMessage(string res, string?[]? args, int lineNumber, int linePosition)
        {
            string message = args == null ? res : XmlChars.Format(res, args);
            if (lineNumber != 0)
                message = message + " Line " + lineNumber.ToString(CultureInfo.InvariantCulture) + ", position " + linePosition.ToString(CultureInfo.InvariantCulture) + ".";
            return message;
        }

        internal static string[] BuildCharExceptionArgs(string data, int invCharIndex) =>
            BuildCharExceptionArgs(data[invCharIndex], invCharIndex + 1 < data.Length ? data[invCharIndex + 1] : '\0');

        internal static string[] BuildCharExceptionArgs(char[] data, int length, int invCharIndex) =>
            BuildCharExceptionArgs(data[invCharIndex], invCharIndex + 1 < length ? data[invCharIndex + 1] : '\0');

        internal static string[] BuildCharExceptionArgs(char invChar, char nextChar) => XmlChars.CharArgs(invChar, nextChar);

        /// <summary>The line of the error, from 1; 0 if none.</summary>
        public int LineNumber { get; }

        /// <summary>The position in the line, from 1; 0 if none.</summary>
        public int LinePosition { get; }
    }

    // .NET's XmlCharType, XmlConvert and message helpers, as the writer uses them.
    internal static class XmlChars
    {
        internal const string NsXml = "http://www.w3.org/XML/1998/namespace";
        internal const string NsXmlNs = "http://www.w3.org/2000/xmlns/";

        internal static bool IsCharData(char c) =>
            c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD);

        // Written as itself in an attribute value: what needs no escape.
        internal static bool IsAttributeValueChar(char c) =>
            IsCharData(c) && c != '<' && c != '>' && c != '&' && c != '"' && c != '\'' && c != '\t' && c != '\n' && c != '\r';

        // Written as itself in raw text, comments and PIs.
        internal static bool IsTextChar(char c) =>
            IsCharData(c) && c != '<' && c != '&' && c != ']' && c != '\t' && c != '\n' && c != '\r';

        internal static bool IsWhiteSpace(char c) => c == ' ' || c == '\t' || c == '\n' || c == '\r';

        internal static bool IsOnlyWhitespace(string s)
        {
            foreach (char c in s)
                if (!IsWhiteSpace(c))
                    return false;
            return true;
        }

        internal static bool IsNCNameStartChar(char c) =>
            c == '_' || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
            || (c >= 0xC0 && c <= 0xD6) || (c >= 0xD8 && c <= 0xF6) || (c >= 0xF8 && c <= 0x2FF)
            || (c >= 0x370 && c <= 0x37D) || (c >= 0x37F && c <= 0x1FFF) || (c >= 0x200C && c <= 0x200D)
            || (c >= 0x2070 && c <= 0x218F) || (c >= 0x2C00 && c <= 0x2FEF) || (c >= 0x3001 && c <= 0xD7FF)
            || (c >= 0xF900 && c <= 0xFDCF) || (c >= 0xFDF0 && c <= 0xFFFD);

        internal static bool IsNCNameChar(char c) =>
            IsNCNameStartChar(c) || c == '-' || c == '.' || (c >= '0' && c <= '9') || c == 0xB7
            || (c >= 0x300 && c <= 0x36F) || (c >= 0x203F && c <= 0x2040);

        // The length of the NCName at offset.
        internal static int ParseNCName(string s, int offset)
        {
            int i = offset;
            if (i < s.Length && IsNCNameStartChar(s[i]))
            {
                i++;
                while (i < s.Length && IsNCNameChar(s[i]))
                    i++;
            }
            return i - offset;
        }

        internal static int ParseQName(string s)
        {
            int length = ParseNCName(s, 0);
            if (length != 0 && length < s.Length && s[length] == ':')
            {
                int local = ParseNCName(s, length + 1);
                if (local != 0)
                    length += local + 1;
            }
            return length;
        }

        internal static bool IsPublicIdChar(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
            || c == ' ' || c == '\r' || c == '\n' || "-'()+,./:=?;!*#@$_%".IndexOf(c) >= 0;

        internal static int IsPublicId(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (!IsPublicIdChar(s[i]))
                    return i;
            return -1;
        }

        // The index of the first character that isn't character data (pairs allowed), or -1.
        internal static int IsOnlyCharData(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    i++;
                    continue;
                }
                if (!IsCharData(c))
                    return i;
            }
            return -1;
        }

        // XmlException.BuildCharExceptionArgs: the character (both halves of a
        // pair) and its value in hex.
        internal static string[] CharArgs(char invChar, char nextChar)
        {
            if (char.IsHighSurrogate(invChar) && nextChar != 0)
            {
                // as .NET's XmlCharType.CombineSurrogateChar: '|', not '+', so a
                // next char that isn't a low surrogate gives what .NET's gives
                int combined = (nextChar - 0xDC00) | (((invChar - 0xD800) << 10) + 0x10000);
                return new[] { new string(new[] { invChar, nextChar }), "0x" + combined.ToString("X2", CultureInfo.InvariantCulture) };
            }
            return new[] { invChar == 0 ? "." : invChar.ToString(), "0x" + ((int)invChar).ToString("X2", CultureInfo.InvariantCulture) };
        }

        internal static string[] CharArgs(string data, int index) =>
            CharArgs(data[index], index + 1 < data.Length ? data[index + 1] : '\0');

        internal static string Format(string format, params string?[] args)
        {
            var text = new StringBuilder();
            for (int i = 0; i < format.Length; i++)
            {
                char c = format[i];
                if (c == '{' && i + 2 < format.Length && format[i + 2] == '}' && format[i + 1] >= '0' && format[i + 1] <= '9')
                {
                    text.Append(args[format[i + 1] - '0']);
                    i += 2;
                }
                else
                {
                    text.Append(c);
                }
            }
            return text.ToString();
        }

        internal static string Format(string format, string arg0, string[] rest)
        {
            var args = new string[rest.Length + 1];
            args[0] = arg0;
            for (int i = 0; i < rest.Length; i++)
                args[i + 1] = rest[i];
            return Format(format, args);
        }

        internal static ArgumentException InvalidChar(char c, char next) =>
            new ArgumentException(Format("'{0}', hexadecimal value {1}, is an invalid character.", CharArgs(c, next)));

        internal static ArgumentException InvalidSurrogatePair(char low, char high) =>
            new ArgumentException("The surrogate pair (0x" + ((int)high).ToString("X", CultureInfo.InvariantCulture) + ", 0x" + ((int)low).ToString("X", CultureInfo.InvariantCulture) + ") is invalid. A high surrogate character (0xD800 - 0xDBFF) must always be paired with a low surrogate character (0xDC00 - 0xDFFF).");

        internal static ArgumentException InvalidHighSurrogate(char c) =>
            new ArgumentException("Invalid high surrogate character (0x" + ((int)c).ToString("X", CultureInfo.InvariantCulture) + "). A high surrogate character must have a value from range (0xD800 - 0xDBFF).");

        internal const string MissingLowSurrogate = "The surrogate pair is invalid. Missing a low surrogate character.";

        // ArgumentException.ThrowIfNullOrEmpty's two exceptions.
        internal static void ThrowIfNullOrEmpty(string value, string paramName)
        {
            if (string.IsNullOrEmpty(value))
                throw NullOrEmpty(value, paramName);
        }

        internal static Exception NullOrEmpty(string value, string paramName) =>
            value == null ? new ArgumentNullException(paramName) : new ArgumentException("The value cannot be an empty string.", paramName);

        // XmlConvert.VerifyQName.
        internal static string VerifyQName(string name, bool xmlException)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentNullException(nameof(name));
            int end = ParseQName(name);
            if (end != name.Length)
            {
                string message = Format("The '{0}' character, hexadecimal value {1}, cannot be included in a name.", CharArgs(name, end));
                if (xmlException)
                    throw new XmlException(message);
                throw new ArgumentException(message);
            }
            return name;
        }

        // XmlConvert.ToString: INF, -INF, -0, and the round-trip form.
        internal static string ToString(double value)
        {
            if (double.IsNegativeInfinity(value)) return "-INF";
            if (double.IsPositiveInfinity(value)) return "INF";
            if (value == 0 && double.IsNegative(value)) return "-0";
            return value.ToString("R", NumberFormatInfo.InvariantInfo);
        }

        internal static string ToString(float value)
        {
            if (float.IsNegativeInfinity(value)) return "-INF";
            if (float.IsPositiveInfinity(value)) return "INF";
            if (value == 0 && float.IsNegative(value)) return "-0";
            return value.ToString("R", NumberFormatInfo.InvariantInfo);
        }

        // XmlConvert.TrimString: XML whitespace off both ends.
        internal static string Trim(string s)
        {
            int start = 0, end = s.Length;
            while (start < end && IsWhiteSpace(s[start]))
                start++;
            while (end > start && IsWhiteSpace(s[end - 1]))
                end--;
            return s.Substring(start, end - start);
        }

        internal static string TrimStart(string s)
        {
            int start = 0;
            while (start < s.Length && IsWhiteSpace(s[start]))
                start++;
            return s.Substring(start);
        }

        internal static string TrimEnd(string s)
        {
            int end = s.Length;
            while (end > 0 && IsWhiteSpace(s[end - 1]))
                end--;
            return s.Substring(0, end);
        }
    }

    // Where the text goes: a StringBuilder, a TextWriter, or a Stream in an encoding.
    internal sealed class XmlOutput
    {
        private StringBuilder? _builder;
        private TextWriter? _writer;
        private Stream? _stream;
        private readonly Encoding? _encoding;
        private readonly bool _closeOutput;

        internal XmlOutput(StringBuilder builder) { _builder = builder; }

        internal XmlOutput(TextWriter writer, bool closeOutput)
        {
            _writer = writer;
            _closeOutput = closeOutput;
        }

        internal XmlOutput(Stream stream, Encoding encoding, bool closeOutput)
        {
            _stream = stream;
            _encoding = encoding;
            _closeOutput = closeOutput;
            // The byte order mark, at once, unless the stream is past its start (as .NET).
            if (!stream.CanSeek || stream.Position == 0)
            {
                ReadOnlySpan<byte> preamble = encoding.Preamble;
                if (preamble.Length != 0)
                    stream.Write(preamble);
            }
        }

        internal void Write(char[] chars, int index, int count)
        {
            if (count <= 0)
                return;
            if (_builder != null)
            {
                _builder.Append(new ReadOnlySpan<char>(chars, index, count));
            }
            else if (_writer != null)
            {
                _writer.Write(chars, index, count);
            }
            else if (_stream != null)
            {
                byte[] bytes = _encoding!.GetBytes(new string(chars, index, count));
                _stream.Write(bytes, 0, bytes.Length);
            }
        }

        internal void Flush()
        {
            _writer?.Flush();
            _stream?.Flush();
        }

        internal void Close()
        {
            if (_stream != null)
            {
                _stream.Flush();
                if (_closeOutput)
                    _stream.Dispose();
                _stream = null;
            }
            else if (_writer != null)
            {
                _writer.Flush();
                if (_closeOutput)
                    _writer.Dispose();
                _writer = null;
            }
            _builder = null;
        }
    }

    // .NET's XmlEncodedRawTextWriter and XmlEncodedRawTextWriterIndent (MIT):
    // writes what the well-formed writer asks for, escaped, into a buffer
    // whose positions decide the layout (" />" when nothing followed the
    // start tag, a space before the first attribute, indentation where no
    // text was written).
    internal sealed class XmlRawTextWriter
    {
        private const int BufferSize = 2048 * 3;

        private readonly XmlOutput _output;
        private XmlWellFormedWriter? _owner; // set into WriteState.Error when this throws
        private char[] _buf = new char[BufferSize + 64];
        private int _bufPos = 1; // _buf[0]: the last character of what was handed on
        private int _textPos = 1;
        private int _contentPos;
        private int _cdataPos;
        private int _attrEndPos;
        private bool _hadDoubleBracket;
        private bool _inAttributeValue;
        private bool _writeToNull;

        private readonly NewLineHandling _newLineHandling;
        private readonly bool _omitXmlDeclaration;
        private readonly string _newLineChars;
        private readonly bool _checkCharacters;
        private readonly Encoding _encoding;

        // The indenting writer's.
        private readonly bool _indent;
        private int _indentLevel;
        private readonly bool _newLineOnAttributes;
        private readonly string? _indentChars;
        private bool _mixedContent;
        private bool[] _mixedContentStack = new bool[8];
        private int _mixedContentTop;
        private ConformanceLevel _conformanceLevel = ConformanceLevel.Auto;

        // Base64 bytes not yet written: up to two.
        private readonly byte[] _base64Left = new byte[3];
        private int _base64Count;

        internal XmlRawTextWriter(XmlOutput output, XmlWriterSettings settings, Encoding encoding)
        {
            _output = output;
            _newLineHandling = settings.NewLineHandling;
            _omitXmlDeclaration = settings.OmitXmlDeclaration;
            _newLineChars = settings.NewLineChars;
            _checkCharacters = settings.CheckCharacters;
            _encoding = encoding;
            if (_checkCharacters && _newLineHandling == NewLineHandling.Replace)
                ValidateContentChars(_newLineChars, "NewLineChars", false);
            if (settings.Indent)
            {
                _indent = true;
                _indentChars = settings.IndentChars;
                _newLineOnAttributes = settings.NewLineOnAttributes;
                if (_checkCharacters)
                {
                    if (_newLineOnAttributes)
                    {
                        ValidateContentChars(_indentChars, "IndentChars", true);
                        ValidateContentChars(_newLineChars, "NewLineChars", true);
                    }
                    else
                    {
                        ValidateContentChars(_indentChars, "IndentChars", false);
                        if (_newLineHandling != NewLineHandling.Replace)
                            ValidateContentChars(_newLineChars, "NewLineChars", false);
                    }
                }
            }
        }

        internal void SetOwner(XmlWellFormedWriter owner) => _owner = owner;

        private Exception Fail(Exception e)
        {
            _owner?.SetError();
            return e;
        }

        // ---- the buffer ----

        private void Put(char c)
        {
            if (_bufPos == _buf.Length)
            {
                var more = new char[_buf.Length * 2];
                _buf.AsSpan(0, _bufPos).CopyTo(more);
                _buf = more;
            }
            _buf[_bufPos++] = c;
        }

        private void Put(string s)
        {
            for (int i = 0; i < s.Length; i++)
                Put(s[i]);
        }

        // At the start of a call, past the buffer's size: hand the text on.
        private void Spill()
        {
            if (_bufPos > BufferSize)
                FlushBuffer();
        }

        private void FlushBuffer()
        {
            if (!_writeToNull)
                _output.Write(_buf, 1, _bufPos - 1);
            _buf[0] = _buf[_bufPos - 1];
            _textPos = _textPos == _bufPos ? 1 : 0;
            _attrEndPos = _attrEndPos == _bufPos ? 1 : 0;
            _contentPos = 0;
            _cdataPos = 0;
            _bufPos = 1;
        }

        internal void Flush()
        {
            FlushBuffer();
            _output.Flush();
        }

        internal void Close()
        {
            FlushBuffer();
            _writeToNull = true;
            _output.Close();
        }

        // ---- indentation ----

        private void PushMixed(bool value)
        {
            if (_mixedContentTop == _mixedContentStack.Length)
            {
                var more = new bool[_mixedContentStack.Length * 2];
                _mixedContentStack.AsSpan().CopyTo(more);
                _mixedContentStack = more;
            }
            _mixedContentStack[_mixedContentTop++] = value;
        }

        private bool PeekMixed() => _mixedContentTop > 0 && _mixedContentStack[_mixedContentTop - 1];

        private bool PopMixed() => _mixedContentTop > 0 && _mixedContentStack[--_mixedContentTop];

        private void WriteIndent()
        {
            RawText(_newLineChars);
            for (int i = _indentLevel; i > 0; i--)
                RawText(_indentChars!);
        }

        internal void OnRootElement(ConformanceLevel level) => _conformanceLevel = level;

        // ---- markup ----

        internal void WriteXmlDeclaration(string? standalone)
        {
            Spill();
            if (_omitXmlDeclaration)
                return;
            RawText("<?xml version=\"");
            RawText("1.0");
            if (_encoding != null)
            {
                RawText("\" encoding=\"");
                RawText(_encoding.WebName);
            }
            if (standalone != null)
            {
                RawText("\" standalone=\"");
                RawText(standalone);
            }
            RawText("\"?>");
        }

        internal void WriteXmlDeclaration(string xmldecl, bool fromPI)
        {
            if (!_omitXmlDeclaration)
                WriteProcessingInstruction("xml", xmldecl);
        }

        internal void WriteDocType(string name, string? pubid, string? sysid, string? subset)
        {
            Spill();
            if (_indent && !_mixedContent && _textPos != _bufPos)
                WriteIndent();
            RawText("<!DOCTYPE ");
            RawText(name);
            if (pubid != null)
            {
                RawText(" PUBLIC \"");
                RawText(pubid);
                RawText("\" \"");
                if (sysid != null)
                    RawText(sysid);
                Put('"');
            }
            else if (sysid != null)
            {
                RawText(" SYSTEM \"");
                RawText(sysid);
                Put('"');
            }
            else
            {
                Put(' ');
            }
            if (subset != null)
            {
                Put('[');
                RawText(subset);
                Put(']');
            }
            Put('>');
        }

        internal void WriteStartElement(string prefix, string localName)
        {
            Spill();
            if (_indent)
            {
                if (!_mixedContent && _textPos != _bufPos)
                    WriteIndent();
                _indentLevel++;
                PushMixed(_mixedContent);
            }
            Put('<');
            if (!string.IsNullOrEmpty(prefix))
            {
                RawText(prefix);
                Put(':');
            }
            RawText(localName);
            _attrEndPos = _bufPos;
        }

        internal void StartElementContent()
        {
            if (_indent)
            {
                // The root element of a document doesn't inherit mixed content,
                // so whitespace at the top doesn't stop indenting everywhere.
                if (_indentLevel == 1 && _conformanceLevel == ConformanceLevel.Document)
                    _mixedContent = false;
                else
                    _mixedContent = PeekMixed();
            }
            Put('>');
            _contentPos = _bufPos;
        }

        internal void WriteEndElement(string prefix, string localName)
        {
            Spill();
            if (_indent)
            {
                _indentLevel--;
                if (!_mixedContent && _contentPos != _bufPos && _textPos != _bufPos)
                    WriteIndent();
                _mixedContent = PopMixed();
            }
            if (_contentPos != _bufPos)
            {
                Put('<');
                Put('/');
                if (!string.IsNullOrEmpty(prefix))
                {
                    RawText(prefix);
                    Put(':');
                }
                RawText(localName);
                Put('>');
            }
            else
            {
                _bufPos--;
                Put(' ');
                Put('/');
                Put('>');
            }
        }

        internal void WriteFullEndElement(string prefix, string localName)
        {
            Spill();
            if (_indent)
            {
                _indentLevel--;
                if (!_mixedContent && _contentPos != _bufPos && _textPos != _bufPos)
                    WriteIndent();
                _mixedContent = PopMixed();
            }
            Put('<');
            Put('/');
            if (!string.IsNullOrEmpty(prefix))
            {
                RawText(prefix);
                Put(':');
            }
            RawText(localName);
            Put('>');
        }

        internal void WriteStartAttribute(string prefix, string localName)
        {
            Spill();
            if (_indent && _newLineOnAttributes)
                WriteIndent();
            if (_attrEndPos == _bufPos)
                Put(' ');
            if (!string.IsNullOrEmpty(prefix))
            {
                RawText(prefix);
                Put(':');
            }
            RawText(localName);
            Put('=');
            Put('"');
            _inAttributeValue = true;
        }

        internal void WriteEndAttribute()
        {
            Put('"');
            _inAttributeValue = false;
            _attrEndPos = _bufPos;
        }

        internal void WriteNamespaceDeclaration(string prefix, string ns)
        {
            WriteStartNamespaceDeclaration(prefix);
            WriteString(ns);
            WriteEndNamespaceDeclaration();
        }

        internal void WriteStartNamespaceDeclaration(string prefix)
        {
            Spill();
            if (_indent && _newLineOnAttributes)
                WriteIndent();
            if (_attrEndPos == _bufPos)
                Put(' ');
            if (prefix.Length == 0)
            {
                RawText("xmlns=\"");
            }
            else
            {
                RawText("xmlns:");
                RawText(prefix);
                Put('=');
                Put('"');
            }
            _inAttributeValue = true;
        }

        internal void WriteEndNamespaceDeclaration()
        {
            _inAttributeValue = false;
            Put('"');
            _attrEndPos = _bufPos;
        }

        internal void WriteCData(string text)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            Put("<![CDATA[");
            WriteCDataSection(text);
            Put("]]>");
            _textPos = _bufPos;
            _cdataPos = _bufPos;
        }

        internal void WriteComment(string text)
        {
            Spill();
            if (_indent && !_mixedContent && _textPos != _bufPos)
                WriteIndent();
            Put("<!--");
            WriteCommentOrPi(text, '-');
            Put("-->");
        }

        internal void WriteProcessingInstruction(string name, string text)
        {
            Spill();
            if (_indent && !_mixedContent && _textPos != _bufPos)
                WriteIndent();
            Put('<');
            Put('?');
            RawText(name);
            if (text.Length > 0)
            {
                Put(' ');
                WriteCommentOrPi(text, '?');
            }
            Put('?');
            Put('>');
        }

        internal void WriteEntityRef(string name)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            Put('&');
            RawText(name);
            Put(';');
            _textPos = _bufPos;
        }

        internal void WriteCharEntity(char ch)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            string hex = ((int)ch).ToString("X", NumberFormatInfo.InvariantInfo);
            if (_checkCharacters && !XmlChars.IsCharData(ch))
                throw Fail(XmlChars.InvalidChar(ch, '\0'));
            Put("&#x");
            RawText(hex);
            Put(';');
            _textPos = _bufPos;
        }

        internal void WriteSurrogateCharEntity(char lowChar, char highChar)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            int value = ((highChar - 0xD800) << 10) + (lowChar - 0xDC00) + 0x10000;
            Put("&#x");
            RawText(value.ToString("X", NumberFormatInfo.InvariantInfo));
            Put(';');
            _textPos = _bufPos;
        }

        internal void WriteWhitespace(string ws)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            if (_inAttributeValue)
                WriteAttributeTextBlock(ws);
            else
                WriteElementTextBlock(ws);
        }

        internal void WriteString(string text)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            if (_inAttributeValue)
                WriteAttributeTextBlock(text);
            else
                WriteElementTextBlock(text);
        }

        internal void WriteRaw(string data)
        {
            Spill();
            if (_indent)
                _mixedContent = true;
            WriteRawWithCharChecking(data);
            _textPos = _bufPos;
        }

        // XmlRawWriterBase64Encoder: whole groups of three bytes at once, as raw text.
        internal void WriteBase64(byte[] buffer, int index, int count)
        {
            if (_indent)
                _mixedContent = true;
            var chars = new StringBuilder();
            while (count > 0)
            {
                _base64Left[_base64Count++] = buffer[index++];
                count--;
                if (_base64Count == 3)
                {
                    chars.Append(Convert.ToBase64String(new ReadOnlySpan<byte>(_base64Left, 0, 3)));
                    _base64Count = 0;
                }
            }
            if (chars.Length > 0)
                WriteRaw(chars.ToString());
        }

        internal void WriteEndBase64()
        {
            if (_base64Count > 0)
            {
                string rest = Convert.ToBase64String(new ReadOnlySpan<byte>(_base64Left, 0, _base64Count));
                _base64Count = 0;
                WriteRaw(rest);
            }
        }

        // ---- escaping ----

        private void WriteAttributeTextBlock(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (XmlChars.IsAttributeValueChar(ch))
                {
                    Put(ch);
                    continue;
                }
                switch (ch)
                {
                    case '&': Put("&amp;"); break;
                    case '<': Put("&lt;"); break;
                    case '>': Put("&gt;"); break;
                    case '"': Put("&quot;"); break;
                    case '\'': Put('\''); break;
                    case '\t':
                        if (_newLineHandling == NewLineHandling.None) Put(ch); else Put("&#x9;");
                        break;
                    case '\r':
                        if (_newLineHandling == NewLineHandling.None) Put(ch); else Put("&#xD;");
                        break;
                    case '\n':
                        if (_newLineHandling == NewLineHandling.None) Put(ch); else Put("&#xA;");
                        break;
                    default:
                        i = EncodeOther(s, i, entitize: true);
                        break;
                }
            }
        }

        private void WriteElementTextBlock(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (XmlChars.IsAttributeValueChar(ch))
                {
                    Put(ch);
                    continue;
                }
                switch (ch)
                {
                    case '&': Put("&amp;"); break;
                    case '<': Put("&lt;"); break;
                    case '>': Put("&gt;"); break;
                    case '"':
                    case '\'':
                    case '\t':
                        Put(ch);
                        break;
                    case '\n':
                        if (_newLineHandling == NewLineHandling.Replace) RawText(_newLineChars); else Put(ch);
                        break;
                    case '\r':
                        switch (_newLineHandling)
                        {
                            case NewLineHandling.Replace:
                                if (i + 1 < s.Length && s[i + 1] == '\n')
                                    i++;
                                RawText(_newLineChars);
                                break;
                            case NewLineHandling.Entitize:
                                Put("&#xD;");
                                break;
                            default:
                                Put(ch);
                                break;
                        }
                        break;
                    default:
                        i = EncodeOther(s, i, entitize: true);
                        break;
                }
            }
            _textPos = _bufPos;
            _contentPos = 0;
        }

        // Text written as it is, but for surrogates and characters XML can't hold.
        internal void RawText(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch < 0xD800)
                {
                    Put(ch);
                    continue;
                }
                i = EncodeOther(s, i, entitize: false);
            }
        }

        private void WriteRawWithCharChecking(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (XmlChars.IsTextChar(ch))
                {
                    Put(ch);
                    continue;
                }
                switch (ch)
                {
                    case ']':
                    case '<':
                    case '&':
                    case '\t':
                        Put(ch);
                        break;
                    case '\r':
                        if (_newLineHandling == NewLineHandling.Replace)
                        {
                            if (i + 1 < s.Length && s[i + 1] == '\n')
                                i++;
                            RawText(_newLineChars);
                        }
                        else
                        {
                            Put(ch);
                        }
                        break;
                    case '\n':
                        if (_newLineHandling == NewLineHandling.Replace) RawText(_newLineChars); else Put(ch);
                        break;
                    default:
                        i = EncodeOther(s, i, entitize: false);
                        break;
                }
            }
        }

        private void WriteCommentOrPi(string text, char stopChar)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (XmlChars.IsTextChar(ch) && ch != stopChar)
                {
                    Put(ch);
                    continue;
                }
                switch (ch)
                {
                    case '-':
                        Put('-');
                        // A space between two dashes, and before the comment's end.
                        if (ch == stopChar && (i + 1 == text.Length || text[i + 1] == '-'))
                            Put(' ');
                        break;
                    case '?':
                        Put('?');
                        if (ch == stopChar && i + 1 < text.Length && text[i + 1] == '>')
                            Put(' ');
                        break;
                    case ']':
                        Put(']');
                        break;
                    case '\r':
                        if (_newLineHandling == NewLineHandling.Replace)
                        {
                            if (i + 1 < text.Length && text[i + 1] == '\n')
                                i++;
                            RawText(_newLineChars);
                        }
                        else
                        {
                            Put(ch);
                        }
                        break;
                    case '\n':
                        if (_newLineHandling == NewLineHandling.Replace) RawText(_newLineChars); else Put(ch);
                        break;
                    case '<':
                    case '&':
                    case '\t':
                        Put(ch);
                        break;
                    default:
                        i = EncodeOther(text, i, entitize: false);
                        break;
                }
            }
        }

        private void WriteCDataSection(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (XmlChars.IsAttributeValueChar(ch) && ch != ']')
                {
                    Put(ch);
                    continue;
                }
                switch (ch)
                {
                    case '>':
                        // "]]>" in the text: end the section and start another.
                        if (_hadDoubleBracket && _buf[_bufPos - 1] == ']')
                        {
                            Put("]]>");
                            Put("<![CDATA[");
                        }
                        Put('>');
                        break;
                    case ']':
                        _hadDoubleBracket = _buf[_bufPos - 1] == ']';
                        Put(']');
                        break;
                    case '\r':
                        if (_newLineHandling == NewLineHandling.Replace)
                        {
                            if (i + 1 < text.Length && text[i + 1] == '\n')
                                i++;
                            RawText(_newLineChars);
                        }
                        else
                        {
                            Put(ch);
                        }
                        break;
                    case '\n':
                        if (_newLineHandling == NewLineHandling.Replace) RawText(_newLineChars); else Put(ch);
                        break;
                    case '&':
                    case '<':
                    case '"':
                    case '\'':
                    case '\t':
                        Put(ch);
                        break;
                    default:
                        i = EncodeOther(text, i, entitize: false);
                        break;
                }
            }
        }

        // A surrogate (its pair checked), a character XML can't hold, or one
        // that is fine: the index of the last character used.
        private int EncodeOther(string s, int i, bool entitize)
        {
            char ch = s[i];
            if (char.IsSurrogate(ch))
            {
                if (ch <= 0xDBFF)
                {
                    if (i + 1 < s.Length)
                    {
                        char low = s[i + 1];
                        if (low >= 0xDC00 && low <= 0xDFFF)
                        {
                            Put(ch);
                            Put(low);
                            return i + 1;
                        }
                        throw Fail(XmlChars.InvalidSurrogatePair(low, ch));
                    }
                    throw Fail(new ArgumentException(XmlChars.MissingLowSurrogate));
                }
                throw Fail(XmlChars.InvalidHighSurrogate(ch));
            }
            if (ch <= 0x7F || ch >= 0xFFFE)
            {
                if (_checkCharacters)
                    throw Fail(XmlChars.InvalidChar(ch, '\0'));
                if (entitize)
                {
                    Put("&#x");
                    Put(((int)ch).ToString("X", NumberFormatInfo.InvariantInfo));
                    Put(';');
                }
                else
                {
                    Put(ch);
                }
                return i;
            }
            Put(ch);
            return i;
        }

        private static void ValidateContentChars(string chars, string propertyName, bool allowOnlyWhitespace)
        {
            if (allowOnlyWhitespace)
            {
                if (!XmlChars.IsOnlyWhitespace(chars))
                    throw new ArgumentException("XmlWriterSettings." + propertyName + " can contain only valid XML whitespace characters when XmlWriterSettings.CheckCharacters and XmlWriterSettings.NewLineOnAttributes are true.");
                return;
            }
            string? error = null;
            for (int i = 0; i < chars.Length && error == null; i++)
            {
                char c = chars[i];
                if (XmlChars.IsTextChar(c))
                    continue;
                switch (c)
                {
                    case '\n':
                    case '\r':
                    case '\t':
                        continue;
                    case '<':
                    case '&':
                    case ']':
                        error = XmlChars.Format("'{0}', hexadecimal value {1}, is an invalid character.", XmlChars.CharArgs(chars, i));
                        break;
                    default:
                        if (char.IsHighSurrogate(c))
                        {
                            if (i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                            {
                                i++;
                                continue;
                            }
                            error = XmlChars.MissingLowSurrogate;
                        }
                        else if (char.IsLowSurrogate(c))
                        {
                            error = "Invalid high surrogate character (0x" + ((int)c).ToString("X", CultureInfo.InvariantCulture) + "). A high surrogate character must have a value from range (0xD800 - 0xDBFF).";
                        }
                        break;
                }
            }
            if (error != null)
                throw new ArgumentException("XmlWriterSettings." + propertyName + " can contain only valid XML text content characters when XmlWriterSettings.CheckCharacters is true. " + error);
        }
    }

    // .NET's XmlWellFormedWriter (MIT): checks the order of calls against its
    // state tables, keeps the namespaces and attributes of the open elements,
    // and turns xmlns, xml:space and xml:lang attributes into what they mean.
    internal sealed class XmlWellFormedWriter : XmlWriter
    {
        private enum State
        {
            Start = 0,
            TopLevel = 1,
            Document = 2,
            Element = 3,
            Content = 4,
            B64Content = 5,
            B64Attribute = 6,
            AfterRootEle = 7,
            Attribute = 8,
            SpecialAttr = 9,
            EndDocument = 10,
            RootLevelAttr = 11,
            RootLevelSpecAttr = 12,
            RootLevelB64Attr = 13,
            AfterRootLevelAttr = 14,
            Closed = 15,
            Error = 16,

            StartContent = 101,
            StartContentEle = 102,
            StartContentB64 = 103,
            StartDoc = 104,
            StartDocEle = 106,
            EndAttrSEle = 107,
            EndAttrEEle = 108,
            EndAttrSCont = 109,
            EndAttrSAttr = 111,
            PostB64Cont = 112,
            PostB64Attr = 113,
            PostB64RootAttr = 114,
            StartFragEle = 115,
            StartFragCont = 116,
            StartFragB64 = 117,
            StartRootLevelAttr = 118,
        }

        private enum Token
        {
            StartDocument,
            EndDocument,
            PI,
            Comment,
            Dtd,
            StartElement,
            EndElement,
            StartAttribute,
            EndAttribute,
            Text,
            CData,
            AtomicValue,
            Base64,
            RawData,
            Whitespace,
        }

        // A switch, not a static string[]: ILC can't build arrays of references
        // while compiling, and the static constructor would run at startup.
        private static string StateNameAt(int index) => index switch
        {
            0 => "Start",
            1 => "TopLevel",
            2 => "Document",
            3 => "Element Start Tag",
            4 => "Element Content",
            5 => "Element Content",
            6 => "Attribute",
            7 => "EndRootElement",
            8 => "Attribute",
            9 => "Special Attribute",
            10 => "End Document",
            11 => "Root Level Attribute Value",
            12 => "Root Level Special Attribute Value",
            13 => "Root Level Base64 Attribute Value",
            14 => "After Root Level Attribute",
            15 => "Closed",
            16 => "Error",
            _ => "",
        };

        // A switch, not a static string[]: ILC can't build arrays of references
        // while compiling, and the static constructor would run at startup.
        private static string TokenNameAt(int index) => index switch
        {
            0 => "StartDocument",
            1 => "EndDocument",
            2 => "PI",
            3 => "Comment",
            4 => "DTD",
            5 => "StartElement",
            6 => "EndElement",
            7 => "StartAttribute",
            8 => "EndAttribute",
            9 => "Text",
            10 => "CDATA",
            11 => "Atomic value",
            12 => "Base64",
            13 => "RawData",
            14 => "Whitespace",
            _ => "",
        };

        private static readonly WriteState[] s_state2WriteState =
        {
            WriteState.Start, WriteState.Prolog, WriteState.Prolog, WriteState.Element, WriteState.Content,
            WriteState.Content, WriteState.Attribute, WriteState.Content, WriteState.Attribute, WriteState.Attribute,
            WriteState.Content, WriteState.Attribute, WriteState.Attribute, WriteState.Attribute, WriteState.Attribute,
            WriteState.Closed, WriteState.Error,
        };

        // Rows: tokens; columns: State.Start ... State.Error (16 a row, the last unused).
        private static readonly State[] s_stateTableDocument =
        {
            /* StartDocument  */ State.Document, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* EndDocument    */ State.Error, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.Error, State.EndDocument, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* PI             */ State.StartDoc, State.TopLevel, State.Document, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Comment        */ State.StartDoc, State.TopLevel, State.Document, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Dtd            */ State.StartDoc, State.TopLevel, State.Document, State.Error, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* StartElement   */ State.StartDocEle, State.Element, State.Element, State.StartContentEle, State.Element, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrSEle, State.EndAttrSEle, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* EndElement     */ State.Error, State.Error, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrEEle, State.EndAttrEEle, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* StartAttribute */ State.Error, State.Error, State.Error, State.Attribute, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrSAttr, State.EndAttrSAttr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* EndAttribute   */ State.Error, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.Element, State.Element, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Text           */ State.Error, State.Error, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Error, State.Attribute, State.SpecialAttr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* CData          */ State.Error, State.Error, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* AtomicValue    */ State.Error, State.Error, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Error, State.Attribute, State.Error, State.Error, State.Error, State.Error, State.PostB64RootAttr, State.Error, State.Error,
            /* Base64         */ State.Error, State.Error, State.Error, State.StartContentB64, State.B64Content, State.B64Content, State.B64Attribute, State.Error, State.B64Attribute, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* RawData        */ State.StartDoc, State.Error, State.Document, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.Attribute, State.SpecialAttr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Whitespace     */ State.StartDoc, State.TopLevel, State.Document, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.Attribute, State.SpecialAttr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
        };

        private static readonly State[] s_stateTableAuto =
        {
            /* StartDocument  */ State.Document, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* EndDocument    */ State.Error, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.Error, State.EndDocument, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* PI             */ State.TopLevel, State.TopLevel, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Comment        */ State.TopLevel, State.TopLevel, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* Dtd            */ State.StartDoc, State.TopLevel, State.Error, State.Error, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* StartElement   */ State.StartFragEle, State.Element, State.Error, State.StartContentEle, State.Element, State.PostB64Cont, State.PostB64Attr, State.Element, State.EndAttrSEle, State.EndAttrSEle, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* EndElement     */ State.Error, State.Error, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrEEle, State.EndAttrEEle, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* StartAttribute */ State.RootLevelAttr, State.Error, State.Error, State.Attribute, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.EndAttrSAttr, State.EndAttrSAttr, State.Error, State.StartRootLevelAttr, State.StartRootLevelAttr, State.PostB64RootAttr, State.RootLevelAttr, State.Error,
            /* EndAttribute   */ State.Error, State.Error, State.Error, State.Error, State.Error, State.PostB64Cont, State.PostB64Attr, State.Error, State.Element, State.Element, State.Error, State.AfterRootLevelAttr, State.AfterRootLevelAttr, State.PostB64RootAttr, State.Error, State.Error,
            /* Text           */ State.StartFragCont, State.StartFragCont, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Content, State.Attribute, State.SpecialAttr, State.Error, State.RootLevelAttr, State.RootLevelSpecAttr, State.PostB64RootAttr, State.Error, State.Error,
            /* CData          */ State.StartFragCont, State.StartFragCont, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Content, State.EndAttrSCont, State.EndAttrSCont, State.Error, State.Error, State.Error, State.Error, State.Error, State.Error,
            /* AtomicValue    */ State.StartFragCont, State.StartFragCont, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Content, State.Attribute, State.Error, State.Error, State.RootLevelAttr, State.Error, State.PostB64RootAttr, State.Error, State.Error,
            /* Base64         */ State.StartFragB64, State.StartFragB64, State.Error, State.StartContentB64, State.B64Content, State.B64Content, State.B64Attribute, State.B64Content, State.B64Attribute, State.Error, State.Error, State.RootLevelB64Attr, State.Error, State.RootLevelB64Attr, State.Error, State.Error,
            /* RawData        */ State.StartFragCont, State.TopLevel, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.Content, State.Attribute, State.SpecialAttr, State.Error, State.RootLevelAttr, State.RootLevelSpecAttr, State.PostB64RootAttr, State.AfterRootLevelAttr, State.Error,
            /* Whitespace     */ State.TopLevel, State.TopLevel, State.Error, State.StartContent, State.Content, State.PostB64Cont, State.PostB64Attr, State.AfterRootEle, State.Attribute, State.SpecialAttr, State.Error, State.RootLevelAttr, State.RootLevelSpecAttr, State.PostB64RootAttr, State.AfterRootLevelAttr, State.Error,
        };

        private enum NamespaceKind { Written, NeedToWrite, Implied, Special }

        private struct Namespace
        {
            public string Prefix;
            public string NamespaceUri;
            public NamespaceKind Kind;
        }

        private struct ElementScope
        {
            public int PrevNSTop;
            public string Prefix;
            public string LocalName;
            public string NamespaceUri;
            public int XmlSpace; // -1: not set here
            public string XmlLang;
        }

        private struct AttrName
        {
            public string Prefix, NamespaceUri, LocalName;

            public bool IsDuplicate(string prefix, string localName, string namespaceUri) =>
                LocalName == localName && (Prefix == prefix || NamespaceUri == namespaceUri);
        }

        private enum SpecialAttribute { No = 0, DefaultXmlns, PrefixedXmlns, XmlSpace, XmlLang }

        private readonly XmlRawTextWriter _rawWriter;
        private readonly XmlWriterSettings _settings;
        private Namespace[] _nsStack = new Namespace[8];
        private int _nsTop;
        private ElementScope[] _elemScopeStack = new ElementScope[8];
        private int _elemTop;
        private AttrName[] _attrStack = new AttrName[8];
        private int _attrCount;
        private SpecialAttribute _specAttr = SpecialAttribute.No;
        private AttributeValueCache? _attrValueCache;
        private string? _curDeclPrefix;
        private State[] _stateTable;
        private State _currentState;
        private readonly bool _checkCharacters;
        private readonly bool _writeEndDocumentOnClose;
        private readonly bool _omitDuplNamespaces;
        private ConformanceLevel _conformanceLevel;
        private bool _dtdWritten;
        private bool _xmlDeclFollows;

        internal XmlWellFormedWriter(XmlRawTextWriter rawWriter, XmlWriterSettings settings)
        {
            _rawWriter = rawWriter;
            rawWriter.SetOwner(this);
            _settings = settings.Clone();
            _checkCharacters = settings.CheckCharacters;
            _writeEndDocumentOnClose = settings.WriteEndDocumentOnClose;
            _omitDuplNamespaces = (settings.NamespaceHandling & NamespaceHandling.OmitDuplicates) != 0;
            _conformanceLevel = settings.ConformanceLevel;
            _stateTable = _conformanceLevel == ConformanceLevel.Document ? s_stateTableDocument : s_stateTableAuto;
            _currentState = State.Start;
            _nsStack[0] = new Namespace { Prefix = "xmlns", NamespaceUri = XmlChars.NsXmlNs, Kind = NamespaceKind.Special };
            _nsStack[1] = new Namespace { Prefix = "xml", NamespaceUri = XmlChars.NsXml, Kind = NamespaceKind.Special };
            _nsStack[2] = new Namespace { Prefix = "", NamespaceUri = "", Kind = NamespaceKind.Implied };
            _nsTop = 2;
            _elemScopeStack[0] = new ElementScope { Prefix = "", LocalName = "", NamespaceUri = "", PrevNSTop = _nsTop, XmlSpace = (int)XmlSpace.None };
            _elemTop = 0;
        }

        // Every exception leaves .NET's writer in the Error state (its methods
        // catch, set it, and rethrow); here each throw sets it first.
        internal void SetError() => _currentState = State.Error;

        private Exception Fail(Exception e)
        {
            _currentState = State.Error;
            return e;
        }

        public override WriteState WriteState => (int)_currentState <= (int)State.Error ? s_state2WriteState[(int)_currentState] : WriteState.Error;

        public override XmlWriterSettings Settings
        {
            get
            {
                XmlWriterSettings settings = _settings.Clone();
                settings.ConformanceLevel = _conformanceLevel;
                settings.WriteEndDocumentOnClose = _writeEndDocumentOnClose;
                return settings;
            }
        }

        public override void WriteStartDocument() => WriteStartDocumentImpl(null);

        public override void WriteStartDocument(bool standalone) => WriteStartDocumentImpl(standalone ? "yes" : "no");

        public override void WriteEndDocument()
        {
            while (_elemTop > 0)
                WriteEndElement();
            State prevState = _currentState;
            AdvanceState(Token.EndDocument);
            if (prevState != State.AfterRootEle)
                throw Fail(new ArgumentException("Document does not have a root element."));
        }

        public override void WriteDocType(string name, string? pubid, string? sysid, string? subset)
        {
            if (string.IsNullOrEmpty(name))
                throw Fail(XmlChars.NullOrEmpty(name, nameof(name)));
            int end = XmlChars.ParseQName(name);
            if (end != name.Length)
                throw Fail(new XmlException(XmlChars.Format("The '{0}' character, hexadecimal value {1}, cannot be included in a name.", XmlChars.CharArgs(name, end))));
            if (_conformanceLevel == ConformanceLevel.Fragment)
                throw Fail(new InvalidOperationException("DTD is not allowed in XML fragments."));
            AdvanceState(Token.Dtd);
            if (_dtdWritten)
                throw Fail(new InvalidOperationException("The DTD has already been written out."));
            if (_conformanceLevel == ConformanceLevel.Auto)
            {
                _conformanceLevel = ConformanceLevel.Document;
                _stateTable = s_stateTableDocument;
            }
            if (_checkCharacters)
            {
                int i;
                if (pubid != null && (i = XmlChars.IsPublicId(pubid)) >= 0)
                    throw Fail(new ArgumentException(XmlChars.Format("'{0}', hexadecimal value {1}, is an invalid character.", XmlChars.CharArgs(pubid, i)), nameof(pubid)));
                if (sysid != null && (i = XmlChars.IsOnlyCharData(sysid)) >= 0)
                    throw Fail(new ArgumentException(XmlChars.Format("'{0}', hexadecimal value {1}, is an invalid character.", XmlChars.CharArgs(sysid, i)), nameof(sysid)));
                if (subset != null && (i = XmlChars.IsOnlyCharData(subset)) >= 0)
                    throw Fail(new ArgumentException(XmlChars.Format("'{0}', hexadecimal value {1}, is an invalid character.", XmlChars.CharArgs(subset, i)), nameof(subset)));
            }
            _rawWriter.WriteDocType(name, pubid, sysid, subset);
            _dtdWritten = true;
        }

        public override void WriteStartElement(string? prefix, string localName, string? ns)
        {
            if (string.IsNullOrEmpty(localName))
                throw Fail(XmlChars.NullOrEmpty(localName, nameof(localName)));
            CheckNCName(localName);
            AdvanceState(Token.StartElement);

            if (prefix == null)
            {
                if (ns != null)
                    prefix = LookupPrefix(ns);
                prefix ??= "";
            }
            else if (prefix.Length > 0)
            {
                CheckNCName(prefix);
                ns ??= LookupNamespace(prefix);
                if (ns == null || ns.Length == 0)
                    throw Fail(new ArgumentException("Cannot use a prefix with an empty namespace."));
            }
            if (ns == null)
                ns = LookupNamespace(prefix) ?? "";

            if (_elemTop == 0)
                _rawWriter.OnRootElement(_conformanceLevel);

            _rawWriter.WriteStartElement(prefix, localName);

            int top = ++_elemTop;
            if (top == _elemScopeStack.Length)
            {
                var more = new ElementScope[top * 2];
                _elemScopeStack.AsSpan(0, top).CopyTo(more);
                _elemScopeStack = more;
            }
            _elemScopeStack[top] = new ElementScope { Prefix = prefix, LocalName = localName, NamespaceUri = ns, PrevNSTop = _nsTop, XmlSpace = -1 };

            PushNamespaceImplicit(prefix, ns);
            _attrCount = 0;
        }

        public override void WriteEndElement() => EndElement(full: false);

        public override void WriteFullEndElement() => EndElement(full: true);

        private void EndElement(bool full)
        {
            AdvanceState(Token.EndElement);
            int top = _elemTop;
            if (top == 0)
                throw Fail(new XmlException("There was no XML start tag open."));
            ref ElementScope element = ref _elemScopeStack[top];
            if (full)
                _rawWriter.WriteFullEndElement(element.Prefix, element.LocalName);
            else
                _rawWriter.WriteEndElement(element.Prefix, element.LocalName);
            _nsTop = element.PrevNSTop;
            _elemTop = --top;
            if (top == 0)
                _currentState = _conformanceLevel == ConformanceLevel.Document ? State.AfterRootEle : State.TopLevel;
        }

        public override void WriteStartAttribute(string? prefix, string localName, string? namespaceName)
        {
            if (string.IsNullOrEmpty(localName))
            {
                if (prefix == "xmlns")
                {
                    localName = "xmlns";
                    prefix = "";
                }
                else
                {
                    throw Fail(new ArgumentException("The empty string '' is not a valid local name."));
                }
            }
            CheckNCName(localName);
            AdvanceState(Token.StartAttribute);

            if (prefix == null)
            {
                if (namespaceName != null && !(localName == "xmlns" && namespaceName == XmlChars.NsXmlNs))
                    prefix = LookupPrefix(namespaceName);
                prefix ??= "";
            }
            if (namespaceName == null)
            {
                if (prefix.Length > 0)
                    namespaceName = LookupNamespace(prefix);
                namespaceName ??= "";
            }

            bool special = false;
            if (prefix.Length == 0)
            {
                if (localName[0] == 'x' && localName == "xmlns")
                {
                    if (namespaceName.Length > 0 && namespaceName != XmlChars.NsXmlNs)
                        throw Fail(new ArgumentException("Prefix \"xmlns\" is reserved for use by XML."));
                    _curDeclPrefix = "";
                    SetSpecialAttribute(SpecialAttribute.DefaultXmlns);
                    special = true;
                }
                else if (namespaceName.Length > 0)
                {
                    prefix = LookupPrefix(namespaceName);
                    if (string.IsNullOrEmpty(prefix))
                        prefix = GeneratePrefix();
                }
            }
            else
            {
                if (prefix[0] == 'x')
                {
                    if (prefix == "xmlns")
                    {
                        if (namespaceName.Length > 0 && namespaceName != XmlChars.NsXmlNs)
                            throw Fail(new ArgumentException("Prefix \"xmlns\" is reserved for use by XML."));
                        _curDeclPrefix = localName;
                        SetSpecialAttribute(SpecialAttribute.PrefixedXmlns);
                        special = true;
                    }
                    else if (prefix == "xml")
                    {
                        if (namespaceName.Length > 0 && namespaceName != XmlChars.NsXml)
                            throw Fail(new ArgumentException("Prefix \"xml\" is reserved for use by XML and can be mapped only to namespace name \"http://www.w3.org/XML/1998/namespace\"."));
                        if (localName == "space")
                        {
                            SetSpecialAttribute(SpecialAttribute.XmlSpace);
                            special = true;
                        }
                        else if (localName == "lang")
                        {
                            SetSpecialAttribute(SpecialAttribute.XmlLang);
                            special = true;
                        }
                    }
                }
                if (!special)
                {
                    CheckNCName(prefix);
                    if (namespaceName.Length == 0)
                    {
                        // Attributes can't be in the default namespace.
                        prefix = "";
                    }
                    else
                    {
                        string? definedNs = LookupLocalNamespace(prefix);
                        if (definedNs != null && definedNs != namespaceName)
                            prefix = GeneratePrefix();
                    }
                }
            }

            if (!special && prefix.Length != 0)
                PushNamespaceImplicit(prefix, namespaceName);

            AddAttribute(prefix, localName, namespaceName);

            if (_specAttr == SpecialAttribute.No)
                _rawWriter.WriteStartAttribute(prefix, localName);
        }

        public override void WriteEndAttribute()
        {
            AdvanceState(Token.EndAttribute);
            if (_specAttr == SpecialAttribute.No)
            {
                _rawWriter.WriteEndAttribute();
                return;
            }
            string value;
            switch (_specAttr)
            {
                case SpecialAttribute.DefaultXmlns:
                    value = _attrValueCache!.StringValue;
                    if (PushNamespaceExplicit("", value))
                    {
                        _rawWriter.WriteStartNamespaceDeclaration("");
                        _attrValueCache!.Replay(_rawWriter);
                        _rawWriter.WriteEndNamespaceDeclaration();
                    }
                    _curDeclPrefix = null;
                    break;
                case SpecialAttribute.PrefixedXmlns:
                    value = _attrValueCache!.StringValue;
                    if (value.Length == 0)
                        throw Fail(new ArgumentException("Cannot use a prefix with an empty namespace."));
                    if (value == XmlChars.NsXmlNs || (value == XmlChars.NsXml && _curDeclPrefix != "xml"))
                        throw Fail(new ArgumentException("Cannot bind to the reserved namespace."));
                    if (PushNamespaceExplicit(_curDeclPrefix!, value))
                    {
                        _rawWriter.WriteStartNamespaceDeclaration(_curDeclPrefix!);
                        _attrValueCache!.Replay(_rawWriter);
                        _rawWriter.WriteEndNamespaceDeclaration();
                    }
                    _curDeclPrefix = null;
                    break;
                case SpecialAttribute.XmlSpace:
                    _attrValueCache!.Trim();
                    value = _attrValueCache!.StringValue;
                    if (value == "default")
                        _elemScopeStack[_elemTop].XmlSpace = (int)XmlSpace.Default;
                    else if (value == "preserve")
                        _elemScopeStack[_elemTop].XmlSpace = (int)XmlSpace.Preserve;
                    else
                        throw Fail(new ArgumentException("'" + value + "' is an invalid xml:space value."));
                    _rawWriter.WriteStartAttribute("xml", "space");
                    _attrValueCache!.Replay(_rawWriter);
                    _rawWriter.WriteEndAttribute();
                    break;
                case SpecialAttribute.XmlLang:
                    value = _attrValueCache!.StringValue;
                    _elemScopeStack[_elemTop].XmlLang = value;
                    _rawWriter.WriteStartAttribute("xml", "lang");
                    _attrValueCache!.Replay(_rawWriter);
                    _rawWriter.WriteEndAttribute();
                    break;
            }
            _specAttr = SpecialAttribute.No;
            _attrValueCache!.Clear();
        }

        public override void WriteCData(string text)
        {
            text ??= "";
            AdvanceState(Token.CData);
            _rawWriter.WriteCData(text);
        }

        public override void WriteComment(string text)
        {
            text ??= "";
            AdvanceState(Token.Comment);
            _rawWriter.WriteComment(text);
        }

        public override void WriteProcessingInstruction(string name, string text)
        {
            if (string.IsNullOrEmpty(name))
                throw Fail(XmlChars.NullOrEmpty(name, nameof(name)));
            CheckNCName(name);
            text ??= "";
            if (name.Length == 3 && string.Equals(name, "xml", StringComparison.OrdinalIgnoreCase))
            {
                if (_currentState != State.Start)
                    throw Fail(new ArgumentException(_conformanceLevel == ConformanceLevel.Document ? "Cannot write XML declaration. WriteStartDocument method has already written it." : "Cannot write XML declaration. XML declaration can be only at the beginning of the document."));
                _xmlDeclFollows = true;
                AdvanceState(Token.PI);
                _rawWriter.WriteXmlDeclaration(text, fromPI: true);
            }
            else
            {
                AdvanceState(Token.PI);
                _rawWriter.WriteProcessingInstruction(name, text);
            }
        }

        public override void WriteEntityRef(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw Fail(XmlChars.NullOrEmpty(name, nameof(name)));
            CheckNCName(name);
            AdvanceState(Token.Text);
            if (SaveAttrValue)
                _attrValueCache!.WriteEntityRef(name);
            else
                _rawWriter.WriteEntityRef(name);
        }

        public override void WriteCharEntity(char ch)
        {
            if (char.IsSurrogate(ch))
                throw Fail(new ArgumentException(XmlChars.MissingLowSurrogate));
            AdvanceState(Token.Text);
            if (SaveAttrValue)
                _attrValueCache!.WriteCharEntity(ch);
            else
                _rawWriter.WriteCharEntity(ch);
        }

        public override void WriteSurrogateCharEntity(char lowChar, char highChar)
        {
            if (!char.IsSurrogatePair(highChar, lowChar))
                throw Fail(XmlChars.InvalidSurrogatePair(lowChar, highChar));
            AdvanceState(Token.Text);
            if (SaveAttrValue)
                _attrValueCache!.WriteSurrogateCharEntity(lowChar, highChar);
            else
                _rawWriter.WriteSurrogateCharEntity(lowChar, highChar);
        }

        public override void WriteWhitespace(string ws)
        {
            ws ??= "";
            if (!XmlChars.IsOnlyWhitespace(ws))
                throw Fail(new ArgumentException("Only whitespace characters should be used."));
            AdvanceState(Token.Whitespace);
            if (SaveAttrValue)
                _attrValueCache!.WriteWhitespace(ws);
            else
                _rawWriter.WriteWhitespace(ws);
        }

        public override void WriteString(string text)
        {
            if (text == null)
                return;
            AdvanceState(Token.Text);
            if (SaveAttrValue)
                _attrValueCache!.WriteString(text);
            else
                _rawWriter.WriteString(text);
        }

        public override void WriteChars(char[] buffer, int index, int count)
        {
            CheckBuffer(buffer, index, count);
            AdvanceState(Token.Text);
            string text = new string(buffer, index, count);
            if (SaveAttrValue)
            {
                _attrValueCache!.WriteString(text);
                return;
            }
            // .NET's raw writer takes &buffer[index]: an index at the end throws.
            if (index >= buffer.Length)
                throw Fail(new IndexOutOfRangeException());
            _rawWriter.WriteString(text);
        }

        public override void WriteRaw(char[] buffer, int index, int count)
        {
            CheckBuffer(buffer, index, count);
            AdvanceState(Token.RawData);
            string data = new string(buffer, index, count);
            if (SaveAttrValue)
            {
                _attrValueCache!.WriteRaw(data);
                return;
            }
            if (index >= buffer.Length)
                throw Fail(new IndexOutOfRangeException());
            _rawWriter.WriteRaw(data);
        }

        public override void WriteRaw(string data)
        {
            if (data == null)
                return;
            AdvanceState(Token.RawData);
            if (SaveAttrValue)
                _attrValueCache!.WriteRaw(data);
            else
                _rawWriter.WriteRaw(data);
        }

        public override void WriteBase64(byte[] buffer, int index, int count)
        {
            CheckBuffer(buffer, index, count);
            AdvanceState(Token.Base64);
            _rawWriter.WriteBase64(buffer, index, count);
        }

        private void CheckBuffer(Array buffer, int index, int count)
        {
            if (buffer == null)
                throw Fail(new ArgumentNullException(nameof(buffer)));
            if (index < 0)
                throw Fail(new ArgumentOutOfRangeException(nameof(index)));
            if (count < 0)
                throw Fail(new ArgumentOutOfRangeException(nameof(count)));
            if (count > buffer.Length - index)
                throw Fail(new ArgumentOutOfRangeException(nameof(count)));
        }

        public override void Close()
        {
            if (_currentState == State.Closed)
                return;
            if (_writeEndDocumentOnClose)
            {
                while (_currentState != State.Error && _elemTop > 0)
                    WriteEndElement();
            }
            else if (_currentState != State.Error && _elemTop > 0)
            {
                // Ends the start tag ('>') at least.
                AdvanceState(Token.EndElement);
            }
            if (InBase64)
                _rawWriter.WriteEndBase64();
            _rawWriter.Close();
            _currentState = State.Closed;
        }

        public override void Flush() => _rawWriter.Flush();

        public override string? LookupPrefix(string ns)
        {
            if (ns == null)
                throw Fail(new ArgumentNullException(nameof(ns)));
            for (int i = _nsTop; i >= 0; i--)
            {
                if (_nsStack[i].NamespaceUri == ns)
                {
                    string prefix = _nsStack[i].Prefix;
                    for (i++; i <= _nsTop; i++)
                        if (_nsStack[i].Prefix == prefix)
                            return null;
                    return prefix;
                }
            }
            return null;
        }

        public override XmlSpace XmlSpace
        {
            get
            {
                int i;
                for (i = _elemTop; i >= 0 && _elemScopeStack[i].XmlSpace == -1; i--) { }
                return (XmlSpace)_elemScopeStack[i].XmlSpace;
            }
        }

        public override string XmlLang
        {
            get
            {
                int i;
                for (i = _elemTop; i > 0 && _elemScopeStack[i].XmlLang == null; i--) { }
                return _elemScopeStack[i].XmlLang;
            }
        }

        public override void WriteQualifiedName(string localName, string ns)
        {
            if (string.IsNullOrEmpty(localName))
                throw Fail(XmlChars.NullOrEmpty(localName, nameof(localName)));
            CheckNCName(localName);
            AdvanceState(Token.Text);
            string? prefix = "";
            if (!string.IsNullOrEmpty(ns))
            {
                prefix = LookupPrefix(ns);
                if (prefix == null)
                {
                    if (_currentState != State.Attribute)
                        throw Fail(new ArgumentException("The '" + ns + "' namespace is not defined."));
                    prefix = GeneratePrefix();
                    PushNamespaceImplicit(prefix, ns);
                }
            }
            if (SaveAttrValue)
            {
                if (prefix.Length != 0)
                {
                    WriteString(prefix);
                    WriteString(":");
                }
                WriteString(localName);
            }
            else
            {
                if (prefix.Length != 0)
                {
                    _rawWriter.WriteString(prefix);
                    _rawWriter.WriteString(":");
                }
                _rawWriter.WriteString(localName);
            }
        }

        public override void WriteValue(bool value) => WriteAtomic(value ? "true" : "false");
        public override void WriteValue(double value) => WriteAtomic(XmlChars.ToString(value));
        public override void WriteValue(float value) => WriteAtomic(XmlChars.ToString(value));
        public override void WriteValue(decimal value) => WriteAtomic(value.ToString(CultureInfo.InvariantCulture));
        public override void WriteValue(int value) => WriteAtomic(value.ToString(CultureInfo.InvariantCulture));
        public override void WriteValue(long value) => WriteAtomic(value.ToString(CultureInfo.InvariantCulture));

        private void WriteAtomic(string text)
        {
            AdvanceState(Token.AtomicValue);
            _rawWriter.WriteString(text);
        }

        public override void WriteValue(string value)
        {
            if (value == null)
                return;
            if (SaveAttrValue)
            {
                AdvanceState(Token.Text);
                _attrValueCache!.WriteValue(value);
            }
            else
            {
                AdvanceState(Token.AtomicValue);
                _rawWriter.WriteString(value);
            }
        }

        // ---- inside ----

        private bool SaveAttrValue => _specAttr != SpecialAttribute.No;

        private bool InBase64 => _currentState == State.B64Content || _currentState == State.B64Attribute || _currentState == State.RootLevelB64Attr;

        private void SetSpecialAttribute(SpecialAttribute special)
        {
            _specAttr = special;
            if (_currentState == State.Attribute)
                _currentState = State.SpecialAttr;
            else if (_currentState == State.RootLevelAttr)
                _currentState = State.RootLevelSpecAttr;
            _attrValueCache ??= new AttributeValueCache();
        }

        private void WriteStartDocumentImpl(string? standalone)
        {
            AdvanceState(Token.StartDocument);
            if (_conformanceLevel == ConformanceLevel.Auto)
            {
                _conformanceLevel = ConformanceLevel.Document;
                _stateTable = s_stateTableDocument;
            }
            else if (_conformanceLevel == ConformanceLevel.Fragment)
            {
                throw Fail(new InvalidOperationException("WriteStartDocument cannot be called on writers created with ConformanceLevel.Fragment."));
            }
            if (!_xmlDeclFollows)
                _rawWriter.WriteXmlDeclaration(standalone);
        }

        private void StartFragment() => _conformanceLevel = ConformanceLevel.Fragment;

        // A prefix and namespace used in an element's or attribute's name.
        private void PushNamespaceImplicit(string prefix, string ns)
        {
            NamespaceKind kind;
            int existing = LookupNamespaceIndex(prefix);
            if (existing != -1)
            {
                if (existing > _elemScopeStack[_elemTop].PrevNSTop)
                {
                    if (_nsStack[existing].NamespaceUri != ns)
                        throw Fail(new XmlException("The prefix '" + prefix + "' cannot be redefined from '" + _nsStack[existing].NamespaceUri + "' to '" + ns + "' within the same start element tag."));
                    return;
                }
                if (_nsStack[existing].Kind == NamespaceKind.Special)
                {
                    if (prefix == "xml")
                    {
                        if (ns != _nsStack[existing].NamespaceUri)
                            throw Fail(new ArgumentException("Prefix \"xml\" is reserved for use by XML and can be mapped only to namespace name \"http://www.w3.org/XML/1998/namespace\"."));
                        kind = NamespaceKind.Implied;
                    }
                    else
                    {
                        throw Fail(new ArgumentException("Prefix \"xmlns\" is reserved for use by XML."));
                    }
                }
                else
                {
                    kind = _nsStack[existing].NamespaceUri == ns ? NamespaceKind.Implied : NamespaceKind.NeedToWrite;
                }
            }
            else
            {
                if ((ns == XmlChars.NsXml && prefix != "xml") || (ns == XmlChars.NsXmlNs && prefix != "xmlns"))
                    throw Fail(new ArgumentException("Prefix '" + prefix + "' cannot be mapped to namespace name reserved for \"xml\" or \"xmlns\"."));
                kind = NamespaceKind.NeedToWrite;
            }
            AddNamespace(prefix, ns, kind);
        }

        // An xmlns attribute written: whether to write it (always, without OmitDuplicates).
        private bool PushNamespaceExplicit(string prefix, string ns)
        {
            int existing = LookupNamespaceIndex(prefix);
            if (existing != -1 && existing > _elemScopeStack[_elemTop].PrevNSTop)
            {
                if (_nsStack[existing].NamespaceUri != ns)
                    throw Fail(new XmlException("The prefix '" + prefix + "' cannot be redefined from '" + _nsStack[existing].NamespaceUri + "' to '" + ns + "' within the same start element tag."));
                NamespaceKind existingKind = _nsStack[existing].Kind;
                if (existingKind == NamespaceKind.Written)
                    throw Fail(DupAttrException(prefix.Length == 0 ? "" : "xmlns", prefix.Length == 0 ? "xmlns" : prefix));
                _nsStack[existing].Kind = NamespaceKind.Written;
                // NamespaceHandling.OmitDuplicates: a declaration already in effect isn't written.
                return !(_omitDuplNamespaces && existingKind != NamespaceKind.NeedToWrite);
            }
            bool writeItOut = !(existing != -1 && _nsStack[existing].NamespaceUri == ns && _omitDuplNamespaces);
            if ((ns == XmlChars.NsXml && prefix != "xml") || (ns == XmlChars.NsXmlNs && prefix != "xmlns"))
                throw Fail(new ArgumentException("Prefix '" + prefix + "' cannot be mapped to namespace name reserved for \"xml\" or \"xmlns\"."));
            if (prefix.Length > 0 && prefix[0] == 'x')
            {
                if (prefix == "xml")
                {
                    if (ns != XmlChars.NsXml)
                        throw Fail(new ArgumentException("Prefix \"xml\" is reserved for use by XML and can be mapped only to namespace name \"http://www.w3.org/XML/1998/namespace\"."));
                }
                else if (prefix == "xmlns")
                {
                    throw Fail(new ArgumentException("Prefix \"xmlns\" is reserved for use by XML."));
                }
            }
            AddNamespace(prefix, ns, NamespaceKind.Written);
            return writeItOut;
        }

        private void AddNamespace(string prefix, string ns, NamespaceKind kind)
        {
            int top = ++_nsTop;
            if (top == _nsStack.Length)
            {
                var more = new Namespace[top * 2];
                _nsStack.AsSpan(0, top).CopyTo(more);
                _nsStack = more;
            }
            _nsStack[top] = new Namespace { Prefix = prefix, NamespaceUri = ns, Kind = kind };
        }

        private int LookupNamespaceIndex(string prefix)
        {
            for (int i = _nsTop; i >= 0; i--)
                if (_nsStack[i].Prefix == prefix)
                    return i;
            return -1;
        }

        private static XmlException DupAttrException(string prefix, string localName) =>
            new XmlException("'" + (prefix.Length > 0 ? prefix + ":" + localName : localName) + "' is a duplicate attribute name.");

        private void AdvanceState(Token token)
        {
            if ((int)_currentState >= (int)State.Closed)
            {
                if (_currentState == State.Closed || _currentState == State.Error)
                    throw new InvalidOperationException("The Writer is closed or in error state.");
                throw Fail(new InvalidOperationException("Token " + TokenNameAt((int)token) + " in state " + StateName(_currentState) + " would result in an invalid XML document."));
            }
            while (true)
            {
                State newState = _stateTable[((int)token << 4) + (int)_currentState];
                if ((int)newState >= (int)State.Error)
                {
                    switch (newState)
                    {
                        case State.Error:
                            ThrowInvalidStateTransition(token, _currentState);
                            break;
                        case State.StartContent:
                            StartElementContent();
                            newState = State.Content;
                            break;
                        case State.StartContentEle:
                            StartElementContent();
                            newState = State.Element;
                            break;
                        case State.StartContentB64:
                            StartElementContent();
                            newState = State.B64Content;
                            break;
                        case State.StartDoc:
                            WriteStartDocument();
                            newState = State.Document;
                            break;
                        case State.StartDocEle:
                            WriteStartDocument();
                            newState = State.Element;
                            break;
                        case State.EndAttrSEle:
                            WriteEndAttribute();
                            StartElementContent();
                            newState = State.Element;
                            break;
                        case State.EndAttrEEle:
                        case State.EndAttrSCont:
                            WriteEndAttribute();
                            StartElementContent();
                            newState = State.Content;
                            break;
                        case State.EndAttrSAttr:
                            WriteEndAttribute();
                            newState = State.Attribute;
                            break;
                        case State.PostB64Cont:
                            _rawWriter.WriteEndBase64();
                            _currentState = State.Content;
                            continue;
                        case State.PostB64Attr:
                            _rawWriter.WriteEndBase64();
                            _currentState = State.Attribute;
                            continue;
                        case State.PostB64RootAttr:
                            _rawWriter.WriteEndBase64();
                            _currentState = State.RootLevelAttr;
                            continue;
                        case State.StartFragEle:
                            StartFragment();
                            newState = State.Element;
                            break;
                        case State.StartFragCont:
                            StartFragment();
                            newState = State.Content;
                            break;
                        case State.StartFragB64:
                            StartFragment();
                            newState = State.B64Content;
                            break;
                        case State.StartRootLevelAttr:
                            WriteEndAttribute();
                            newState = State.RootLevelAttr;
                            break;
                    }
                }
                _currentState = newState;
                return;
            }
        }

        // Writes the start tag's namespace declarations (the last pushed first), then its '>'.
        private void StartElementContent()
        {
            int start = _elemScopeStack[_elemTop].PrevNSTop;
            for (int i = _nsTop; i > start; i--)
            {
                if (_nsStack[i].Kind == NamespaceKind.NeedToWrite)
                    _rawWriter.WriteNamespaceDeclaration(_nsStack[i].Prefix, _nsStack[i].NamespaceUri);
            }
            _rawWriter.StartElementContent();
        }

        private static string StateName(State state) => (int)state >= (int)State.Error ? "Error" : StateNameAt((int)state);

        internal string? LookupNamespace(string prefix)
        {
            for (int i = _nsTop; i >= 0; i--)
                if (_nsStack[i].Prefix == prefix)
                    return _nsStack[i].NamespaceUri;
            return null;
        }

        private string? LookupLocalNamespace(string prefix)
        {
            for (int i = _nsTop; i > _elemScopeStack[_elemTop].PrevNSTop; i--)
                if (_nsStack[i].Prefix == prefix)
                    return _nsStack[i].NamespaceUri;
            return null;
        }

        private string GeneratePrefix()
        {
            string generated = "p" + (_nsTop - 2).ToString(CultureInfo.InvariantCulture);
            if (LookupNamespace(generated) == null)
                return generated;
            int i = 0;
            string s;
            do
            {
                s = generated + i.ToString(CultureInfo.InvariantCulture);
                i++;
            }
            while (LookupNamespace(s) != null);
            return s;
        }

        private void CheckNCName(string ncname)
        {
            if (!XmlChars.IsNCNameStartChar(ncname[0]))
                throw Fail(InvalidCharsException(ncname, 0));
            for (int i = 1; i < ncname.Length; i++)
                if (!XmlChars.IsNCNameChar(ncname[i]))
                    throw Fail(InvalidCharsException(ncname, i));
        }

        private static ArgumentException InvalidCharsException(string name, int badCharIndex) =>
            new ArgumentException(XmlChars.Format("Invalid name character in '{0}'. The '{1}' character, hexadecimal value {2}, cannot be included in a name.", name, XmlChars.CharArgs(name, badCharIndex)));

        private void ThrowInvalidStateTransition(Token token, State currentState)
        {
            string message = "Token " + TokenNameAt((int)token) + " in state " + StateName(currentState) + " would result in an invalid XML document.";
            if ((currentState == State.AfterRootEle || currentState == State.Start) && _conformanceLevel == ConformanceLevel.Document)
                throw Fail(new InvalidOperationException(message + " Make sure that the ConformanceLevel setting is set to ConformanceLevel.Fragment or ConformanceLevel.Auto if you want to write an XML fragment. "));
            throw Fail(new InvalidOperationException(message));
        }

        private void AddAttribute(string prefix, string localName, string namespaceName)
        {
            int top = _attrCount++;
            if (top == _attrStack.Length)
            {
                var more = new AttrName[top * 2];
                _attrStack.AsSpan(0, top).CopyTo(more);
                _attrStack = more;
            }
            _attrStack[top] = new AttrName { Prefix = prefix, LocalName = localName, NamespaceUri = namespaceName };
            for (int i = 0; i < top; i++)
                if (_attrStack[i].IsDuplicate(prefix, localName, namespaceName))
                    throw Fail(DupAttrException(prefix, localName));
        }

        // The value of an xmlns, xml:space or xml:lang attribute, kept until
        // its end, then replayed to the raw writer: .NET's AttributeValueCache.
        private sealed class AttributeValueCache
        {
            private enum ItemType { EntityRef, CharEntity, SurrogateCharEntity, Whitespace, String, Raw, ValueString }

            private struct Item
            {
                public ItemType Type;
                public string Text;
                public char Char1, Char2;
            }

            private StringBuilder _stringValue = new StringBuilder();
            private string? _singleStringValue;
            private Item[]? _items;
            private int _firstItem;
            private int _lastItem = -1;

            internal string StringValue => _singleStringValue ?? _stringValue.ToString();

            internal void WriteEntityRef(string name)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                switch (name)
                {
                    case "lt": _stringValue.Append('<'); break;
                    case "gt": _stringValue.Append('>'); break;
                    case "quot": _stringValue.Append('"'); break;
                    case "apos": _stringValue.Append('\''); break;
                    case "amp": _stringValue.Append('&'); break;
                    default:
                        _stringValue.Append('&').Append(name).Append(';');
                        break;
                }
                AddItem(new Item { Type = ItemType.EntityRef, Text = name });
            }

            internal void WriteCharEntity(char ch)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                _stringValue.Append(ch);
                AddItem(new Item { Type = ItemType.CharEntity, Char1 = ch });
            }

            internal void WriteSurrogateCharEntity(char lowChar, char highChar)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                _stringValue.Append(highChar).Append(lowChar);
                AddItem(new Item { Type = ItemType.SurrogateCharEntity, Char1 = lowChar, Char2 = highChar });
            }

            internal void WriteWhitespace(string ws)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                _stringValue.Append(ws);
                AddItem(new Item { Type = ItemType.Whitespace, Text = ws });
            }

            internal void WriteString(string text)
            {
                if (_singleStringValue != null)
                {
                    StartComplexValue();
                }
                else if (_lastItem == -1)
                {
                    _singleStringValue = text;
                    return;
                }
                _stringValue.Append(text);
                AddItem(new Item { Type = ItemType.String, Text = text });
            }

            internal void WriteRaw(string data)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                _stringValue.Append(data);
                AddItem(new Item { Type = ItemType.Raw, Text = data });
            }

            internal void WriteValue(string value)
            {
                if (_singleStringValue != null)
                    StartComplexValue();
                _stringValue.Append(value);
                AddItem(new Item { Type = ItemType.ValueString, Text = value });
            }

            internal void Replay(XmlRawTextWriter writer)
            {
                if (_singleStringValue != null)
                {
                    writer.WriteString(_singleStringValue);
                    return;
                }
                for (int i = _firstItem; i <= _lastItem; i++)
                {
                    Item item = _items![i];
                    switch (item.Type)
                    {
                        case ItemType.EntityRef: writer.WriteEntityRef(item.Text); break;
                        case ItemType.CharEntity: writer.WriteCharEntity(item.Char1); break;
                        case ItemType.SurrogateCharEntity: writer.WriteSurrogateCharEntity(item.Char1, item.Char2); break;
                        case ItemType.Whitespace: writer.WriteWhitespace(item.Text); break;
                        case ItemType.String: writer.WriteString(item.Text); break;
                        case ItemType.Raw: writer.WriteRaw(item.Text); break;
                        case ItemType.ValueString: writer.WriteString(item.Text); break;
                    }
                }
            }

            // XML whitespace off both ends, of the value and of what is replayed.
            internal void Trim()
            {
                if (_singleStringValue != null)
                {
                    _singleStringValue = XmlChars.Trim(_singleStringValue);
                    return;
                }
                string before = _stringValue.ToString();
                string after = XmlChars.Trim(before);
                if (before != after)
                {
                    _stringValue = new StringBuilder();
                    _stringValue.Append(after);
                }
                int i = _firstItem;
                while (i == _firstItem && i <= _lastItem)
                {
                    ref Item item = ref _items![i];
                    switch (item.Type)
                    {
                        case ItemType.Whitespace:
                            _firstItem++;
                            break;
                        case ItemType.String:
                        case ItemType.Raw:
                        case ItemType.ValueString:
                            item.Text = XmlChars.TrimStart(item.Text);
                            if (item.Text.Length == 0)
                                _firstItem++;
                            break;
                    }
                    i++;
                }
                i = _lastItem;
                while (i == _lastItem && i >= _firstItem)
                {
                    ref Item item = ref _items![i];
                    switch (item.Type)
                    {
                        case ItemType.Whitespace:
                            _lastItem--;
                            break;
                        case ItemType.String:
                        case ItemType.Raw:
                        case ItemType.ValueString:
                            item.Text = XmlChars.TrimEnd(item.Text);
                            if (item.Text.Length == 0)
                                _lastItem--;
                            break;
                    }
                    i--;
                }
            }

            internal void Clear()
            {
                _singleStringValue = null;
                _lastItem = -1;
                _firstItem = 0;
                _stringValue.Length = 0;
            }

            private void StartComplexValue()
            {
                _stringValue.Append(_singleStringValue!);
                AddItem(new Item { Type = ItemType.String, Text = _singleStringValue! });
                _singleStringValue = null;
            }

            private void AddItem(Item item)
            {
                int index = _lastItem + 1;
                if (_items == null)
                {
                    _items = new Item[4];
                }
                else if (_items.Length == index)
                {
                    var more = new Item[index * 2];
                    _items.AsSpan(0, index).CopyTo(more);
                    _items = more;
                }
                _items[index] = item;
                _lastItem = index;
            }
        }
    }
}
