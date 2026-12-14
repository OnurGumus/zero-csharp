// XmlSerializer: objects to XML and back, with .NET's System.Xml.Serialization
// API, and the code for each type written at build time.
//
//   var serializer = new XmlSerializer(typeof(Order));
//   serializer.Serialize(writer, order);
//   var back = (Order)serializer.Deserialize(new StringReader(text));
//
// .NET's XmlSerializer looks at the type with reflection when it is made and
// writes the code that reads and writes it; zero mode has no reflection. So
// the SDK's generator (sdk/ZeroCSharp.Xml, which the SDK and build.sh run)
// finds every `new XmlSerializer(typeof(T))` in the program and writes that
// code at build time, for T and every type T reaches through its members,
// as .NET's own generator would: classes deriving from
// XmlSerializationWriter and XmlSerializationReader below, and an
// XmlSerializer for each root type, registered by a [ModuleInitializer].
// XmlSerializer(Type) looks the type up there. A program without
// `new XmlSerializer` gets nothing generated and pays nothing.
//
// The XML that comes out (names, namespaces, the xsi and xsd declarations,
// numbers, enums, nil, xsi:type for a derived type the serializer knows),
// how a document is read back (unknown elements and attributes skipped,
// members in any order, missing ones left as the type made them) and the
// exceptions are .NET 11's: scripts/xml-check serializes random object
// graphs and reads random documents, right and broken, with both, and
// compares.
//
// What differs from .NET:
// - The type must be named with typeof where the serializer is made:
//   new XmlSerializer(typeof(T)) or new XmlSerializer(typeof(T), "urn:ns")
//   with a constant namespace. A type the generator didn't see throws
//   InvalidOperationException when the serializer is made, without the
//   type's name, which zero mode doesn't have (the generator warns,
//   ZERO020, at a `new XmlSerializer` whose type it can't tell).
// - What a type can hold: public fields and properties of the primitive
//   types (bool, the integers, float, double, decimal, char), string, enums,
//   nullable values, one-dimensional arrays, List<T>, and public classes
//   (abstract ones too) and structs of these, with a public parameterless
//   constructor; derived types through [XmlInclude] or the graph, as on
//   .NET. No DateTime, TimeSpan, Guid, byte[] or object members, no
//   IXmlSerializable, no [XmlAnyElement], [XmlChoiceIdentifier],
//   [XmlElement(Order)], DataType, Form or [DefaultValue], no
//   XSpecified/ShouldSerializeX, no init-only or required members, no mixed
//   content, no primitive, string or enum as the root. The generator says
//   which member it can't do, at build time (ZERO020), where .NET throws
//   when the serializer is made.
// - Only the constructors (Type) and (Type, string); no
//   XmlAttributeOverrides, no XmlSerializer.FromTypes, no
//   UnknownNode/UnknownElement events, no encodingStyle.
// - A circular reference is found by Equals, as .NET's Hashtable does. A
//   value of a derived type the serializer doesn't know throws as on .NET,
//   its type named only if the program declares it; an object to Serialize
//   that isn't of the serializer's type throws InvalidCastException
//   without its type's name.
// - Deserialize(TextReader) reads with XmlReader.Create where .NET uses the
//   older XmlTextReader: a DTD is skipped (DtdProcessing.Ignore), where .NET
//   parses it, and an entity it doesn't declare is an error, where .NET's
//   XmlTextReader leaves it alone.
// - Errors come back wrapped in InvalidOperationException as on .NET, with
//   lib's Catch.Run; on WebAssembly, where nothing can be caught, the first
//   throw ends the program.
// - The registrations are a [ModuleInitializer], which zerocore doesn't run
//   on the 6502 (its C64 build, which the SDK's microcontroller targets
//   share): there a serializer has no code and throws when made.

#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace System.Xml.Schema
{
    /// <summary>Whether a name is qualified with its namespace (only None, the default, is supported).</summary>
    public enum XmlSchemaForm
    {
        /// <summary>The default.</summary>
        None = 0,
        /// <summary>With its namespace.</summary>
        Qualified = 1,
        /// <summary>Without its namespace.</summary>
        Unqualified = 2,
    }
}

namespace System.Xml
{
    /// <summary>A name and the namespace it is in.</summary>
    public class XmlQualifiedName
    {
        private readonly string _name;
        private readonly string _ns;

        /// <summary>The empty name.</summary>
        public XmlQualifiedName() : this("", "") { }

        /// <summary>A name in no namespace.</summary>
        public XmlQualifiedName(string name) : this(name, "") { }

        /// <summary>A name in a namespace.</summary>
        public XmlQualifiedName(string? name, string? ns)
        {
            _name = name ?? "";
            _ns = ns ?? "";
        }

        /// <summary>The name.</summary>
        public string Name => _name;

        /// <summary>The namespace, empty for none.</summary>
        public string Namespace => _ns;

        /// <summary>Whether both the name and the namespace are empty.</summary>
        public bool IsEmpty => _name.Length == 0 && _ns.Length == 0;

        /// <summary>namespace:name, or the name alone in no namespace.</summary>
        public override string ToString() => _ns.Length == 0 ? _name : _ns + ":" + _name;

        /// <summary>Whether <paramref name="other"/> has the same name and namespace.</summary>
        public override bool Equals(object? other) =>
            other is XmlQualifiedName q && q._name == _name && q._ns == _ns;

        /// <summary>A hash of the name.</summary>
        public override int GetHashCode() => _name.GetHashCode();

        /// <summary>Whether the two have the same name and namespace.</summary>
        public static bool operator ==(XmlQualifiedName a, XmlQualifiedName b) =>
            (object)a == b || (a is not null && b is not null && a._name == b._name && a._ns == b._ns);

        /// <summary>Whether the names or the namespaces differ.</summary>
        public static bool operator !=(XmlQualifiedName a, XmlQualifiedName b) => !(a == b);
    }

    // The rest of XmlConvert's public part (lib/XmlReaderImpl.cs has the
    // reader's): what XmlSerializer's generated code formats and parses with.
    public static partial class XmlConvert
    {
        // .NET's: no sign before an unsigned number ("-0" isn't one).
        private const NumberStyles UnsignedStyles = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

        /// <summary>"true" or "false".</summary>
        public static string ToString(bool value) => value ? "true" : "false";

        /// <summary>The character as a string.</summary>
        public static string ToString(char value) => value.ToString();

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(sbyte value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(byte value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(short value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(ushort value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(int value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(uint value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(long value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(ulong value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The number, in the invariant culture.</summary>
        public static string ToString(decimal value) => value.ToString(null, CultureInfo.InvariantCulture);

        /// <summary>The shortest form that reads back the same; INF, -INF, NaN, -0.</summary>
        public static string ToString(float value) => XmlChars.ToString(value);

        /// <summary>The shortest form that reads back the same; INF, -INF, NaN, -0.</summary>
        public static string ToString(double value) => XmlChars.ToString(value);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed).</summary>
        public static sbyte ToSByte(string s) => sbyte.Parse(s, IntegerStyles, NumberFormatInfo.InvariantInfo);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed, no sign).</summary>
        public static byte ToByte(string s) => byte.Parse(s, UnsignedStyles, NumberFormatInfo.InvariantInfo);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed).</summary>
        public static short ToInt16(string s) => short.Parse(s, IntegerStyles, NumberFormatInfo.InvariantInfo);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed, no sign).</summary>
        public static ushort ToUInt16(string s) => ushort.Parse(s, UnsignedStyles, NumberFormatInfo.InvariantInfo);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed, no sign).</summary>
        public static uint ToUInt32(string s) => uint.Parse(s, UnsignedStyles, NumberFormatInfo.InvariantInfo);

        /// <summary>The number in <paramref name="s"/> (whitespace around it allowed, no sign).</summary>
        public static ulong ToUInt64(string s) => ulong.Parse(s, UnsignedStyles, NumberFormatInfo.InvariantInfo);

        // VerifyNCName: XmlSerializerNamespaces.Add checks its prefixes with it.
        internal static string VerifyNCName(string name)
        {
            if (name.Length == 0)
                throw new ArgumentException("The value cannot be an empty string.", nameof(name));
            int end = ValidateNames.ParseNCName(name, 0);
            if (end != name.Length)
                throw new XmlException(end == 0 ? SR.Xml_BadStartNameChar : SR.Xml_BadNameChar, XmlException.BuildCharExceptionArgs(name, end));
            return name;
        }
    }
}

namespace System.Xml.Serialization
{
    /// <summary>The root element's name and namespace, in place of the type's.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface | AttributeTargets.ReturnValue)]
    public class XmlRootAttribute : Attribute
    {
        private string? _elementName;
        private bool _isNullable = true;

        /// <summary>The type's name and no namespace.</summary>
        public XmlRootAttribute() { }

        /// <summary>The root element named <paramref name="elementName"/>.</summary>
        public XmlRootAttribute(string elementName) { _elementName = elementName; }

        /// <summary>The root element's name.</summary>
        public string ElementName { get => _elementName ?? ""; set => _elementName = value; }

        /// <summary>The namespace of the root element and, unless they have their own, its type's members.</summary>
        public string? Namespace { get; set; }

        /// <summary>An XML Schema type name (not supported).</summary>
        public string? DataType { get; set; }

        /// <summary>Whether a null root is written with xsi:nil.</summary>
        public bool IsNullable { get => _isNullable; set => _isNullable = value; }
    }

    /// <summary>Writes a member as an element: its name and namespace.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
    public class XmlElementAttribute : Attribute
    {
        private string? _elementName;

        /// <summary>An element named after the member.</summary>
        public XmlElementAttribute() { }

        /// <summary>An element named <paramref name="elementName"/>.</summary>
        public XmlElementAttribute(string elementName) { _elementName = elementName; }

        /// <summary>An element for the given type (not supported: no polymorphism).</summary>
        public XmlElementAttribute(Type type) { Type = type; }

        /// <summary>An element named <paramref name="elementName"/> for the given type (not supported).</summary>
        public XmlElementAttribute(string elementName, Type type) { _elementName = elementName; Type = type; }

        /// <summary>The element's name.</summary>
        public string ElementName { get => _elementName ?? ""; set => _elementName = value; }

        /// <summary>The element's namespace.</summary>
        public string? Namespace { get; set; }

        /// <summary>Whether null is written with xsi:nil rather than left out.</summary>
        public bool IsNullable { get; set; }

        /// <summary>The type written (not supported).</summary>
        public Type? Type { get; set; }

        /// <summary>An XML Schema type name (not supported).</summary>
        public string? DataType { get; set; }

        /// <summary>Qualified or not (not supported).</summary>
        public Schema.XmlSchemaForm Form { get; set; }

        /// <summary>The element's place in a sequence (not supported).</summary>
        public int Order { get; set; } = -1;
    }

    /// <summary>Writes a member as an attribute.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
    public class XmlAttributeAttribute : Attribute
    {
        private string? _attributeName;

        /// <summary>An attribute named after the member.</summary>
        public XmlAttributeAttribute() { }

        /// <summary>An attribute named <paramref name="attributeName"/>.</summary>
        public XmlAttributeAttribute(string attributeName) { _attributeName = attributeName; }

        /// <summary>An attribute for the given type (not supported).</summary>
        public XmlAttributeAttribute(Type type) { Type = type; }

        /// <summary>An attribute named <paramref name="attributeName"/> for the given type (not supported).</summary>
        public XmlAttributeAttribute(string attributeName, Type type) { _attributeName = attributeName; Type = type; }

        /// <summary>The attribute's name.</summary>
        public string AttributeName { get => _attributeName ?? ""; set => _attributeName = value; }

        /// <summary>The attribute's namespace: none unless given.</summary>
        public string? Namespace { get; set; }

        /// <summary>An XML Schema type name (not supported).</summary>
        public string? DataType { get; set; }

        /// <summary>Qualified or not (not supported).</summary>
        public Schema.XmlSchemaForm Form { get; set; }

        /// <summary>The type written (not supported).</summary>
        public Type? Type { get; set; }
    }

    /// <summary>Writes a member as the element's text.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
    public class XmlTextAttribute : Attribute
    {
        /// <summary>The member as text.</summary>
        public XmlTextAttribute() { }

        /// <summary>The member as text of the given type (not supported).</summary>
        public XmlTextAttribute(Type type) { Type = type; }

        /// <summary>The type written (not supported).</summary>
        public Type? Type { get; set; }

        /// <summary>An XML Schema type name (not supported).</summary>
        public string? DataType { get; set; }
    }

    /// <summary>Leaves a member out.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
    public class XmlIgnoreAttribute : Attribute
    {
        /// <summary>The member is neither written nor read.</summary>
        public XmlIgnoreAttribute() { }
    }

    /// <summary>The element around an array's or list's items.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
    public class XmlArrayAttribute : Attribute
    {
        private string? _elementName;

        /// <summary>An element named after the member.</summary>
        public XmlArrayAttribute() { }

        /// <summary>An element named <paramref name="elementName"/>.</summary>
        public XmlArrayAttribute(string elementName) { _elementName = elementName; }

        /// <summary>The element's name.</summary>
        public string ElementName { get => _elementName ?? ""; set => _elementName = value; }

        /// <summary>The element's namespace.</summary>
        public string? Namespace { get; set; }

        /// <summary>Whether a null array is written with xsi:nil rather than left out.</summary>
        public bool IsNullable { get; set; }

        /// <summary>Qualified or not (not supported).</summary>
        public Schema.XmlSchemaForm Form { get; set; }

        /// <summary>The element's place in a sequence (not supported).</summary>
        public int Order { get; set; } = -1;
    }

    /// <summary>The elements of an array's or list's items.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
    public class XmlArrayItemAttribute : Attribute
    {
        private string? _elementName;
        private bool _isNullable;
        private bool _isNullableSpecified;

        /// <summary>Items named after their type.</summary>
        public XmlArrayItemAttribute() { }

        /// <summary>Items named <paramref name="elementName"/>.</summary>
        public XmlArrayItemAttribute(string elementName) { _elementName = elementName; }

        /// <summary>Items of the given type (not supported).</summary>
        public XmlArrayItemAttribute(Type type) { Type = type; }

        /// <summary>Items named <paramref name="elementName"/> of the given type (not supported).</summary>
        public XmlArrayItemAttribute(string elementName, Type type) { _elementName = elementName; Type = type; }

        /// <summary>The items' name.</summary>
        public string ElementName { get => _elementName ?? ""; set => _elementName = value; }

        /// <summary>The items' namespace.</summary>
        public string? Namespace { get; set; }

        /// <summary>Whether null items are written with xsi:nil (the default for references and nullable values) or left out.</summary>
        public bool IsNullable
        {
            get => _isNullable;
            set { _isNullable = value; _isNullableSpecified = true; }
        }

        internal bool IsNullableSpecified => _isNullableSpecified;

        /// <summary>The level of nested arrays this applies to.</summary>
        public int NestingLevel { get; set; }

        /// <summary>The type written (not supported).</summary>
        public Type? Type { get; set; }

        /// <summary>An XML Schema type name (not supported).</summary>
        public string? DataType { get; set; }

        /// <summary>Qualified or not (not supported).</summary>
        public Schema.XmlSchemaForm Form { get; set; }
    }

    /// <summary>The XML name and namespace of a type.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface)]
    public class XmlTypeAttribute : Attribute
    {
        private string? _typeName;

        /// <summary>The type's own name.</summary>
        public XmlTypeAttribute() { }

        /// <summary>The type named <paramref name="typeName"/>.</summary>
        public XmlTypeAttribute(string typeName) { _typeName = typeName; }

        /// <summary>The type's XML name: what items of it are named.</summary>
        public string TypeName { get => _typeName ?? ""; set => _typeName = value; }

        /// <summary>The namespace of the type's members' elements.</summary>
        public string? Namespace { get; set; }

        /// <summary>Whether a schema would list the type.</summary>
        public bool IncludeInSchema { get; set; } = true;

        /// <summary>Whether the type has no name of its own in a schema.</summary>
        public bool AnonymousType { get; set; }
    }

    /// <summary>The name an enum value is written as.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public class XmlEnumAttribute : Attribute
    {
        /// <summary>The value's own name.</summary>
        public XmlEnumAttribute() { }

        /// <summary>The value written as <paramref name="name"/>.</summary>
        public XmlEnumAttribute(string name) { Name = name; }

        /// <summary>The name written.</summary>
        public string? Name { get; set; }
    }

    /// <summary>A derived type the serializer should know (not supported: no polymorphism).</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method | AttributeTargets.Interface, AllowMultiple = true)]
    public class XmlIncludeAttribute : Attribute
    {
        /// <summary>The type to include.</summary>
        public XmlIncludeAttribute(Type type) { Type = type; }

        /// <summary>The type to include.</summary>
        public Type Type { get; set; }
    }

    /// <summary>The prefixes and namespaces to declare on the root element.</summary>
    public class XmlSerializerNamespaces
    {
        // In the order added, a prefix added again keeping its place, as
        // .NET's Dictionary does.
        private List<XmlQualifiedName>? _namespaces;

        /// <summary>No namespaces.</summary>
        public XmlSerializerNamespaces() { }

        /// <summary>A copy of <paramref name="namespaces"/>.</summary>
        public XmlSerializerNamespaces(XmlSerializerNamespaces namespaces)
        {
            _namespaces = new List<XmlQualifiedName>();
            if (namespaces._namespaces != null)
                for (int i = 0; i < namespaces._namespaces.Count; i++)
                    _namespaces.Add(namespaces._namespaces![i]);
        }

        /// <summary>The prefixes (names) and namespaces of <paramref name="namespaces"/>.</summary>
        public XmlSerializerNamespaces(XmlQualifiedName[] namespaces)
        {
            _namespaces = new List<XmlQualifiedName>();
            for (int i = 0; i < namespaces.Length; i++)
            {
                if (IndexOf(namespaces[i].Name) >= 0)
                    throw new ArgumentException("An item with the same key has already been added. Key: " + namespaces[i].Name);
                _namespaces.Add(namespaces[i]);
            }
        }

        /// <summary>How many there are.</summary>
        public int Count => _namespaces == null ? 0 : _namespaces.Count;

        /// <summary>Declares <paramref name="prefix"/> for <paramref name="ns"/>; "" for the default namespace.</summary>
        public void Add(string prefix, string ns)
        {
            if (prefix != null && prefix.Length > 0)
                XmlConvert.VerifyNCName(prefix);
            AddInternal(prefix, ns);
        }

        internal void AddInternal(string? prefix, string ns)
        {
            if (prefix == null)
                throw new ArgumentNullException("key");
            _namespaces ??= new List<XmlQualifiedName>();
            var name = new XmlQualifiedName(prefix, ns);
            int index = IndexOf(prefix);
            if (index >= 0)
                _namespaces![index] = name;
            else
                _namespaces.Add(name);
        }

        /// <summary>The prefixes (names) and namespaces, in the order added.</summary>
        public XmlQualifiedName[] ToArray()
        {
            var result = new XmlQualifiedName[Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = _namespaces![i];
            return result;
        }

        internal XmlQualifiedName At(int index) => _namespaces![index];

        private int IndexOf(string prefix)
        {
            if (_namespaces != null)
                for (int i = 0; i < _namespaces!.Count; i++)
                    if (_namespaces![i].Name == prefix)
                        return i;
            return -1;
        }

        internal bool TryLookupPrefix(string ns, out string? prefix)
        {
            prefix = null;
            if (Count == 0 || string.IsNullOrEmpty(ns))
                return false;
            for (int i = 0; i < _namespaces!.Count; i++)
            {
                XmlQualifiedName name = _namespaces![i];
                if (name.Name.Length > 0 && name.Namespace == ns)
                {
                    prefix = name.Name;
                    return true;
                }
            }
            return false;
        }

        internal bool TryLookupNamespace(string prefix, out string? ns)
        {
            ns = null;
            if (Count == 0 || string.IsNullOrEmpty(prefix))
                return false;
            int index = IndexOf(prefix);
            if (index < 0)
                return false;
            ns = _namespaces![index].Namespace;
            return true;
        }
    }

    /// <summary>Writes objects as XML and reads them back, with the code the generator wrote for their type.</summary>
    public class XmlSerializer
    {
        private const string GenError = "There was an error generating the XML document.";
        private const string SerializeErrorDetails = "There is an error in XML document ({0}, {1}).";
        private const string SerializeError = "There is an error in the XML document.";

        // The generated serializer for the type (null in a generated one).
        private readonly XmlSerializer? _typed;

        // A generated serializer's place in the list of them (XmlSerializerRegistry).
        internal Type? _registeredType;
        internal string? _registeredNamespace;
        internal XmlSerializer? _next;

        /// <summary>For the generated serializers, which override the protected methods.</summary>
        protected XmlSerializer() { }

        /// <summary>A serializer for <paramref name="type"/>, whose root element is named after the type.</summary>
        public XmlSerializer(Type type) : this(type, null) { }

        /// <summary>A serializer for <paramref name="type"/> whose elements are in <paramref name="defaultNamespace"/> unless their type says otherwise.</summary>
        public XmlSerializer(Type type, string? defaultNamespace)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));
            _typed = XmlSerializerRegistry.Find(type, defaultNamespace ?? "");
            if (_typed == null)
                throw new InvalidOperationException(
                    "XmlSerializer has no code for this type: zero mode has no reflection, so its code is written at build time, " +
                    "for each type given as new XmlSerializer(typeof(T)) or new XmlSerializer(typeof(T), \"constant namespace\").");
        }

        /// <summary>The generated reader (in a generated serializer).</summary>
        protected virtual XmlSerializationReader CreateReader() => throw new NotImplementedException();

        /// <summary>The generated writer (in a generated serializer).</summary>
        protected virtual XmlSerializationWriter CreateWriter() => throw new NotImplementedException();

        /// <summary>Writes <paramref name="o"/> with <paramref name="writer"/> (in a generated serializer).</summary>
        protected virtual void Serialize(object o, XmlSerializationWriter writer) => throw new NotImplementedException();

        /// <summary>Reads the root element with <paramref name="reader"/> (in a generated serializer).</summary>
        protected virtual object Deserialize(XmlSerializationReader reader) => throw new NotImplementedException();

        /// <summary>Whether the reader is on the start of the root element this serializer reads.</summary>
        public virtual bool CanDeserialize(XmlReader xmlReader)
        {
            if (_typed == null)
                throw new NotImplementedException();
            return _typed.CanDeserialize(xmlReader);
        }

        /// <summary>Writes <paramref name="o"/> to <paramref name="textWriter"/>, indented, with an XML declaration.</summary>
        public void Serialize(TextWriter textWriter, object o) => Serialize(textWriter, o, null);

        /// <summary>Writes <paramref name="o"/> to <paramref name="textWriter"/>, declaring <paramref name="namespaces"/> on the root.</summary>
        public void Serialize(TextWriter textWriter, object o, XmlSerializerNamespaces? namespaces)
        {
            XmlWriter xmlWriter = XmlWriter.Create(textWriter, WriterSettings());
            Serialize(xmlWriter, o, namespaces);
        }

        /// <summary>Writes <paramref name="o"/> to <paramref name="stream"/> as UTF-8, indented, with an XML declaration.</summary>
        public void Serialize(Stream stream, object o) => Serialize(stream, o, null);

        /// <summary>Writes <paramref name="o"/> to <paramref name="stream"/>, declaring <paramref name="namespaces"/> on the root.</summary>
        public void Serialize(Stream stream, object o, XmlSerializerNamespaces? namespaces)
        {
            XmlWriter xmlWriter = XmlWriter.Create(stream, WriterSettings());
            Serialize(xmlWriter, o, namespaces);
        }

        /// <summary>Writes <paramref name="o"/> with <paramref name="xmlWriter"/>.</summary>
        public void Serialize(XmlWriter xmlWriter, object o) => Serialize(xmlWriter, o, null);

        /// <summary>Writes <paramref name="o"/> with <paramref name="xmlWriter"/>, declaring <paramref name="namespaces"/> on the root.</summary>
        public void Serialize(XmlWriter xmlWriter, object o, XmlSerializerNamespaces? namespaces)
        {
            XmlSerializer typed = Typed();
            XmlSerializationWriter writer = typed.CreateWriter();
            writer.Init(xmlWriter, namespaces == null || namespaces.Count == 0 ? DefaultNamespaces() : namespaces);
            Exception? error = Catch.Run(() => typed.Serialize(o, writer));
            if (error != null)
                throw new InvalidOperationException(GenError, error);
            xmlWriter.Flush();
        }

        /// <summary>Reads an object from <paramref name="stream"/>.</summary>
        public object? Deserialize(Stream stream)
        {
            XmlReader xmlReader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true });
            return Deserialize(xmlReader);
        }

        /// <summary>Reads an object from <paramref name="textReader"/>.</summary>
        public object? Deserialize(TextReader textReader)
        {
            XmlReader xmlReader = XmlReader.Create(textReader, new XmlReaderSettings { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore });
            return Deserialize(xmlReader);
        }

        /// <summary>Reads an object from <paramref name="xmlReader"/>, from its next element on.</summary>
        public object? Deserialize(XmlReader xmlReader)
        {
            XmlSerializer typed = Typed();
            XmlSerializationReader reader = typed.CreateReader();
            reader.Init(xmlReader);
            object? result = null;
            Exception? error = Catch.Run(() =>
            {
                // A reader left on the end of a root read before goes on to the next one.
                if (xmlReader.NodeType == XmlNodeType.EndElement && xmlReader.Depth == 0)
                    xmlReader.Read();
                result = typed.Deserialize(reader);
            });
            if (error != null)
            {
                if (xmlReader is IXmlLineInfo lineInfo)
                    throw new InvalidOperationException(SR.Format(SerializeErrorDetails,
                        lineInfo.LineNumber.ToString(CultureInfo.InvariantCulture),
                        lineInfo.LinePosition.ToString(CultureInfo.InvariantCulture)), error);
                throw new InvalidOperationException(SerializeError, error);
            }
            return result;
        }

        private XmlSerializer Typed() => _typed ?? this;

        // Made for each call: a static would be made at startup or on first
        // use, which zero mode's rules keep lib/ from doing.
        private static XmlWriterSettings WriterSettings() =>
            new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };

        private static XmlSerializerNamespaces DefaultNamespaces()
        {
            var namespaces = new XmlSerializerNamespaces();
            namespaces.AddInternal("xsi", XmlSerializationWriter.XsiNamespace);
            namespaces.AddInternal("xsd", "http://www.w3.org/2001/XMLSchema");
            return namespaces;
        }
    }

    /// <summary>
    /// Where the generated code registers its serializers (zero mode's own: .NET
    /// has no such type). Each `new XmlSerializer(typeof(T))` the generator saw
    /// gets one, added by a [ModuleInitializer] before Main.
    /// </summary>
    public static class XmlSerializerRegistry
    {
        [ScopeSafe("XmlSerializer's generated code (sdk/ZeroCSharp.Xml) registers its serializers from a [ModuleInitializer], before Main, when no object scope can be open yet: what it registers lives as long as the program", nameof(Add))]
        private static XmlSerializer? s_first;

        /// <summary>Registers the generated serializer for <paramref name="type"/> and <paramref name="defaultNamespace"/>.</summary>
        public static void Add(Type type, string defaultNamespace, XmlSerializer serializer)
        {
            serializer._registeredType = type;
            serializer._registeredNamespace = defaultNamespace ?? "";
            serializer._next = s_first;
            s_first = serializer;
        }

        internal static XmlSerializer? Find(Type type, string defaultNamespace)
        {
            for (XmlSerializer? s = s_first; s != null; s = s._next)
                if (s._registeredType == type && s._registeredNamespace == defaultNamespace)
                    return s;
            return null;
        }
    }

    /// <summary>The base of the generated writers: .NET's XmlSerializationWriter, the parts its generated code uses.</summary>
    public abstract class XmlSerializationWriter
    {
        internal const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

        private XmlWriter _w = null!; // Set by Init before serialization.
        private XmlSerializerNamespaces? _namespaces;
        [ScopeSafe("generated serialization writers are made for one Serialize call", nameof(TopLevelElement))]
        private List<object>? _objectsInUse;
        private int _tempNamespacePrefix;
        [ScopeSafe("generated serialization writers are made for one Serialize call", nameof(WriteStartElement))]
        private List<int>? _usedPrefixes;

        internal void Init(XmlWriter w, XmlSerializerNamespaces namespaces)
        {
            _w = w;
            _namespaces = namespaces;
        }

        /// <summary>The writer written to.</summary>
        protected XmlWriter Writer { get => _w; set => _w = value; }

        /// <summary>The character as its number.</summary>
        protected static string FromChar(char value) => XmlConvert.ToString((ushort)value);

        /// <summary>The names of the flags in <paramref name="value"/>, separated by spaces.</summary>
        protected static string FromEnum(long value, string[] values, long[] ids, string typeName)
        {
            long original = value;
            var text = new StringBuilder();
            int zero = -1;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == 0)
                {
                    zero = i;
                    continue;
                }
                if (value == 0)
                    break;
                if ((ids[i] & original) == ids[i])
                {
                    if (text.Length != 0)
                        text.Append(' ');
                    text.Append(values[i]);
                    value &= ~ids[i];
                }
            }
            if (value != 0)
                throw new InvalidOperationException(SR.Format(XmlSerializationReader.UnknownConstant, original.ToString(CultureInfo.InvariantCulture), typeName ?? "enum"));
            if (text.Length == 0 && zero >= 0)
                text.Append(values[zero]);
            return text.ToString();
        }

        /// <summary>Writes the XML declaration if nothing was written yet.</summary>
        protected void WriteStartDocument()
        {
            if (_w.WriteState == WriteState.Start)
                _w.WriteStartDocument();
        }

        /// <summary>Starts looking for circular references.</summary>
        protected void TopLevelElement() => _objectsInUse = new List<object>();

        /// <summary>Starts an element; the first one gets the namespace declarations.</summary>
        protected void WriteStartElement(string name, string ns) => WriteStartElement(name, ns, null, null);

        /// <summary>
        /// Starts the element of <paramref name="o"/>, whose type <paramref name="typeName"/>
        /// names in the exception for a circular reference.
        /// </summary>
        protected void WriteStartElement(string name, string ns, object? o, string? typeName)
        {
            if (o != null && _objectsInUse != null)
            {
                for (int i = 0; i < _objectsInUse.Count; i++)
                    if (_objectsInUse[i].Equals(o))
                        throw new InvalidOperationException(SR.Format("A circular reference was detected while serializing an object of type {0}.", typeName));
                _objectsInUse.Add(o);
            }
            string? prefix = null;
            if (_namespaces != null)
            {
                _namespaces.TryLookupPrefix(ns, out prefix);
                _usedPrefixes = ListUsedPrefixes(_namespaces);
            }
            _w.WriteStartElement(prefix, name, ns);
            if (_namespaces != null)
            {
                for (int i = 0; i < _namespaces!.Count; i++)
                {
                    XmlQualifiedName declaration = _namespaces.At(i);
                    string declared = declaration.Name;
                    string uri = declaration.Namespace;
                    if (declared.Length == 0 && string.IsNullOrEmpty(uri))
                        continue;
                    if (string.IsNullOrEmpty(uri))
                    {
                        if (declared.Length > 0)
                            throw new InvalidOperationException(SR.Format("Invalid namespace attribute: xmlns:{0}=\"\".", declared));
                        WriteXmlnsAttribute(declared, uri);
                    }
                    else if (_w.LookupPrefix(uri) == null)
                    {
                        if (prefix == null && declared.Length == 0)
                            break;
                        WriteXmlnsAttribute(declared, uri);
                    }
                }
            }
            _namespaces = null;
        }

        // The numbers n of the prefixes qn the caller's namespaces use, which
        // NextPrefix then leaves alone.
        private static List<int>? ListUsedPrefixes(XmlSerializerNamespaces namespaces)
        {
            List<int>? used = null;
            for (int i = 0; i < namespaces.Count; i++)
            {
                string name = namespaces.At(i).Name;
                if (name.Length <= 1 || name.Length > 1 + 10 || name[0] != 'q')
                    continue;
                long number = 0;
                bool digits = true;
                for (int j = 1; j < name.Length; j++)
                {
                    if (!char.IsDigit(name[j]))
                    {
                        digits = false;
                        break;
                    }
                    number = number * 10 + (name[j] - '0');
                }
                if (digits && number <= int.MaxValue)
                    (used ??= new List<int>()).Add((int)number);
            }
            return used;
        }

        private string NextPrefix()
        {
            if (_usedPrefixes == null)
                return "q" + (++_tempNamespacePrefix).ToString(CultureInfo.InvariantCulture);
            while (_usedPrefixes.Contains(++_tempNamespacePrefix))
            {
            }
            return "q" + _tempNamespacePrefix.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Writes xsi:type, declaring the type's namespace if it isn't yet.</summary>
        protected void WriteXsiType(string name, string ns) =>
            WriteAttribute("type", XsiNamespace, GetQualifiedName(name, ns));

        private string GetQualifiedName(string name, string ns)
        {
            if (string.IsNullOrEmpty(ns))
                return name;
            string? prefix = _w.LookupPrefix(ns);
            if (prefix == null)
            {
                if (ns == "http://www.w3.org/XML/1998/namespace")
                {
                    prefix = "xml";
                }
                else
                {
                    prefix = NextPrefix();
                    WriteXmlnsAttribute(prefix, ns);
                }
            }
            else if (prefix.Length == 0)
            {
                return name;
            }
            return prefix + ":" + name;
        }

        private void WriteXmlnsAttribute(string prefix, string ns)
        {
            if (ns != null)
                _w.WriteAttributeString("xmlns", prefix, null, ns);
        }

        /// <summary>Writes an empty element with xsi:nil="true".</summary>
        protected void WriteNullTagLiteral(string name, string ns)
        {
            if (string.IsNullOrEmpty(name))
                return;
            WriteStartElement(name, ns, null, null);
            _w.WriteAttributeString("nil", XsiNamespace, "true");
            _w.WriteEndElement();
        }

        /// <summary>Writes an empty element.</summary>
        protected void WriteEmptyTag(string name, string ns)
        {
            if (string.IsNullOrEmpty(name))
                return;
            WriteStartElement(name, ns, null, null);
            _w.WriteEndElement();
        }

        /// <summary>Ends an element.</summary>
        protected void WriteEndElement() => _w.WriteEndElement();

        /// <summary>Ends the element of <paramref name="o"/>.</summary>
        protected void WriteEndElement(object o)
        {
            _w.WriteEndElement();
            if (o != null && _objectsInUse != null)
            {
                for (int i = _objectsInUse.Count - 1; i >= 0; i--)
                {
                    if (_objectsInUse[i].Equals(o))
                    {
                        _objectsInUse.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        /// <summary>An element with text, or nothing for null.</summary>
        protected void WriteElementString(string localName, string ns, string value)
        {
            if (value != null)
                _w.WriteElementString(localName, ns, value);
        }

        /// <summary>An element with text written as it is (a number), or nothing for null.</summary>
        protected void WriteElementStringRaw(string localName, string ns, string value)
        {
            if (value != null)
            {
                _w.WriteStartElement(localName, ns);
                _w.WriteRaw(value);
                _w.WriteEndElement();
            }
        }

        /// <summary>An element with text, or one with xsi:nil for null.</summary>
        protected void WriteNullableStringLiteral(string name, string ns, string value)
        {
            if (value == null)
                WriteNullTagLiteral(name, ns);
            else
                WriteElementString(name, ns, value);
        }

        /// <summary>An element with text written as it is, or one with xsi:nil for null.</summary>
        protected void WriteNullableStringLiteralRaw(string name, string ns, string value)
        {
            if (value == null)
                WriteNullTagLiteral(name, ns);
            else
                WriteElementStringRaw(name, ns, value);
        }

        /// <summary>An attribute, or nothing for null.</summary>
        protected void WriteAttribute(string localName, string ns, string value)
        {
            if (value == null || localName == "xmlns" || localName.StartsWith("xmlns:", StringComparison.Ordinal))
                return;
            int colon = localName.IndexOf(':');
            if (colon < 0)
            {
                if (ns == "http://www.w3.org/XML/1998/namespace")
                {
                    string? prefix = _w.LookupPrefix(ns);
                    _w.WriteAttributeString(string.IsNullOrEmpty(prefix) ? "xml" : prefix, localName, ns, value);
                }
                else
                {
                    _w.WriteAttributeString(localName, ns, value);
                }
            }
            else
            {
                _w.WriteAttributeString(localName.Substring(0, colon), localName.Substring(colon + 1), ns, value);
            }
        }

        /// <summary>Text in the element, or nothing for null.</summary>
        protected void WriteValue(string value)
        {
            if (value != null)
                _w.WriteString(value);
        }

        /// <summary>What a value whose type isn't the member's throws: <paramref name="typeName"/> is its type's, if known.</summary>
        protected static Exception CreateUnknownTypeException(string typeName) =>
            new InvalidOperationException(SR.Format("The type {0} was not expected. Use the XmlInclude or SoapInclude attribute to specify types that are not known statically.", typeName));

        /// <summary>What an enum value without a name throws.</summary>
        protected static Exception CreateInvalidEnumValueException(string value, string typeName) =>
            new InvalidOperationException(SR.Format(XmlSerializationReader.UnknownConstant, value, typeName));

        /// <summary>What the root throws when it isn't the serializer's type.</summary>
        protected static Exception CreateInvalidCastException(string typeName) =>
            new InvalidCastException(SR.Format("Unable to cast object to type '{0}'.", typeName));
    }

    /// <summary>The base of the generated readers: .NET's XmlSerializationReader, the parts its generated code uses.</summary>
    public abstract class XmlSerializationReader
    {
        internal const string UnknownConstant = "Instance validation error: '{0}' is not a valid value for {1}.";
        private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";
        private const string InstanceNamespace2000 = "http://www.w3.org/2000/10/XMLSchema-instance";
        private const string InstanceNamespace1999 = "http://www.w3.org/1999/XMLSchema-instance";

        private XmlReader _r = null!; // Set by Init before deserialization.

        internal void Init(XmlReader r) => _r = r;

        /// <summary>The reader read from.</summary>
        protected XmlReader Reader => _r;

        /// <summary>The element's xsi:type, or null.</summary>
        protected XmlQualifiedName? GetXsiType()
        {
            string? type = _r.GetAttribute("type", InstanceNamespace)
                ?? _r.GetAttribute("type", InstanceNamespace2000)
                ?? _r.GetAttribute("type", InstanceNamespace1999);
            if (type == null)
                return null;
            int colon = type.LastIndexOf(':');
            string? prefix = colon < 0 ? null : type.Substring(0, colon);
            string name = type.Substring(colon + 1);
            if (string.IsNullOrEmpty(prefix))
                return new XmlQualifiedName(_r.NameTable.Add(type), _r.LookupNamespace(""));
            string? ns = _r.LookupNamespace(prefix);
            if (ns == null)
                throw new InvalidOperationException(SR.Format("Namespace prefix '{0}' is not defined.", prefix));
            return new XmlQualifiedName(_r.NameTable.Add(name), ns);
        }

        /// <summary>Whether the attribute is a namespace declaration.</summary>
        protected static bool IsXmlnsAttribute(string name)
        {
            if (!name.StartsWith("xmlns", StringComparison.Ordinal))
                return false;
            return name.Length == 5 || name[5] == ':';
        }

        /// <summary>Whether the element has xsi:nil="true"; it is then read past.</summary>
        protected bool ReadNull()
        {
            if (!GetNullAttr())
                return false;
            if (_r.IsEmptyElement)
            {
                _r.Skip();
                return true;
            }
            _r.ReadStartElement();
            while (_r.NodeType != XmlNodeType.EndElement)
                UnknownNode(null);
            ReadEndElement();
            return true;
        }

        /// <summary>Whether the element has xsi:nil="true" (or xsi:null).</summary>
        protected bool GetNullAttr()
        {
            string? value = _r.GetAttribute("nil", InstanceNamespace)
                ?? _r.GetAttribute("null", InstanceNamespace)
                ?? _r.GetAttribute("null", InstanceNamespace2000)
                ?? _r.GetAttribute("null", InstanceNamespace1999);
            return value != null && XmlConvert.ToBoolean(value);
        }

        /// <summary>Goes over the element's attributes, none of which is read.</summary>
        protected void SkipAttributes()
        {
            if (!_r.HasAttributes)
                return;
            while (_r.MoveToNextAttribute())
            {
                if (!IsXmlnsAttribute(_r.Name))
                    UnknownNode(null);
            }
            _r.MoveToElement();
        }

        /// <summary>Reads past a node no member takes.</summary>
        protected void UnknownNode(object? o)
        {
            XmlNodeType type = _r.NodeType;
            if (type == XmlNodeType.None || type == XmlNodeType.Whitespace)
            {
                _r.Read();
                return;
            }
            if (type == XmlNodeType.EndElement || type == XmlNodeType.Attribute)
                return;
            if (type == XmlNodeType.Element)
            {
                _r.Skip();
                return;
            }
            // What .NET's XmlDocument.ReadNode does with the node: takes its
            // value, then reads on.
            if (_r.ReadState == ReadState.Initial)
                _r.Read();
            if (_r.ReadState == ReadState.Interactive)
            {
                if (_r.NodeType == XmlNodeType.ProcessingInstruction)
                    _ = _r.Name;
                _ = _r.Value;
                _r.Read();
            }
        }

        /// <summary>
        /// Reads the end of the element; the root's end is left for the reader's
        /// owner, as .NET 11 does (its UseXmlSerializerReadEndElementWorkaround
        /// switch, on by default), so nothing after the root is read.
        /// </summary>
        protected void ReadEndElement()
        {
            while (_r.NodeType == XmlNodeType.Whitespace)
                _r.Skip();
            if (_r.NodeType == XmlNodeType.None || (_r.NodeType == XmlNodeType.EndElement && _r.Depth == 0))
                return;
            _r.ReadEndElement();
        }

        /// <summary>The text up to the next markup, after <paramref name="value"/>.</summary>
        protected string ReadString(string value)
        {
            string text = _r.ReadString();
            if (string.IsNullOrEmpty(value))
                return text;
            return value + text;
        }

        /// <summary>The character whose number <paramref name="value"/> is.</summary>
        protected static char ToChar(string value) => (char)XmlConvert.ToUInt16(value);

        /// <summary>
        /// The next of the parts of <paramref name="value"/> between whitespace, empty
        /// ones too, as string.Split splits it; null after the last.
        /// </summary>
        protected static string? NextEnumName(string value, ref int index)
        {
            if (index > value.Length)
                return null;
            int end = index;
            while (end < value.Length && !char.IsWhiteSpace(value[end]))
                end++;
            string part = value.Substring(index, end - index);
            index = end + 1;
            return part;
        }

        /// <summary>A room for one more item at <paramref name="index"/>, growing the array.</summary>
        protected static T[] EnsureArrayIndex<T>(T[] a, int index)
        {
            if (a == null)
                return new T[32];
            if (index < a.Length)
                return a;
            var grown = new T[a.Length * 2];
            for (int i = 0; i < index; i++)
                grown[i] = a[i];
            return grown;
        }

        /// <summary>The first <paramref name="length"/> items; null or empty when there are none.</summary>
        protected static T[]? ShrinkArray<T>(T[] a, int length, bool isNullable)
        {
            if (a == null)
                return isNullable ? null : new T[0];
            if (a.Length == length)
                return a;
            var shrunk = new T[length];
            for (int i = 0; i < length; i++)
                shrunk[i] = a[i];
            return shrunk;
        }

        /// <summary>What an xsi:type other than the member's type throws.</summary>
        protected Exception CreateUnknownTypeException(XmlQualifiedName type) =>
            new InvalidOperationException(SR.Format("The specified type was not recognized: name='{0}', namespace='{1}', at {2}.", type.Name, type.Namespace, CurrentTag()));

        /// <summary>What an abstract type without the xsi:type of one derived from it throws.</summary>
        protected Exception CreateAbstractTypeException(string name, string ns) =>
            new InvalidOperationException(SR.Format("The specified type is abstract: name='{0}', namespace='{1}', at {2}.", name, ns, CurrentTag()));

        /// <summary>What an element other than the root throws.</summary>
        protected Exception CreateUnknownNodeException() =>
            new InvalidOperationException(SR.Format("{0} was not expected.", CurrentTag()));

        /// <summary>What a name that isn't one of the enum's values throws.</summary>
        protected static Exception CreateUnknownConstantException(string value, string typeName) =>
            new InvalidOperationException(SR.Format(UnknownConstant, value, typeName));

        private string CurrentTag() => _r.NodeType switch
        {
            XmlNodeType.Element => "<" + _r.LocalName + " xmlns='" + _r.NamespaceURI + "'>",
            XmlNodeType.EndElement => ">",
            XmlNodeType.Text => _r.Value,
            XmlNodeType.CDATA => "CDATA",
            XmlNodeType.Comment => "<--",
            XmlNodeType.ProcessingInstruction => "<?",
            _ => "(unknown)",
        };
    }
}
