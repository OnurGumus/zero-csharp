using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string XR = "System.Xml.XmlReader";
    const string XW = "System.Xml.XmlWriter";
    const string XRSettings = XR + "Settings";
    const string XWSettings = XW + "Settings";
    const string XRImpl = "System.Xml.XmlTextReaderImpl";
    const string XWImpl = "System.Xml.XmlWellFormedWriter";
    const string StringInput = "System.IO.StringReader";
    const string NewInput = $"System.Void {StringInput}::.ctor(System.String)";
    const string CreateReader = $"{XR} {XR}::Create(System.IO.TextReader)";
    const string ConfigureReader = $"{XR} {XR}::Create(System.IO.TextReader,{XRSettings})";
    const string CreateWriter = $"{XW} {XW}::Create(System.Text.StringBuilder,{XWSettings})";
    const string XmlInt = "System.Int32 System.Xml.XmlConvert::ToInt32(System.String)";

    static bool XmlOperation(MethodReference m)
    {
        if (!m.HasThis || m.HasGenericParameters ||
            !m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String)) return false;
        int n = m.Parameters.Count;
        return (m.DeclaringType.FullName, m.Name, m.ReturnType.MetadataType) switch
        {
            (XR or XW, "Dispose", MetadataType.Void) => n == 0,
            (XR, "Read", MetadataType.Boolean) => n == 0,
            (XR, "ReadToFollowing", MetadataType.Boolean) => n is 1 or 2,
            (XR, "GetAttribute", MetadataType.String) => n is 1 or 2,
            (XR, "ReadStartElement", MetadataType.Void) => n == 1,
            (XR, "ReadElementContentAsInt", MetadataType.Int32) or
            (XR, "ReadElementContentAsString", MetadataType.String) => n == 0,
            (XW, "WriteStartElement", MetadataType.Void) => n is 1 or 2 or 3,
            (XW, "WriteAttributeString" or "WriteElementString", MetadataType.Void) => n is 2 or 3 or 4,
            (XW, "WriteEndElement" or "Flush", MetadataType.Void) => n == 0,
            _ => false
        };
    }

    static bool XmlSetting(MethodReference m) => m.HasThis && m.FullName is
        $"System.Void {XRSettings}::set_IgnoreWhitespace(System.Boolean)" or
        $"System.Void {XRSettings}::set_IgnoreComments(System.Boolean)" or
        $"System.Void {XWSettings}::set_OmitXmlDeclaration(System.Boolean)" or
        $"System.Void {XWSettings}::set_Indent(System.Boolean)" or
        $"System.Void {XWSettings}::set_NewLineChars(System.String)";

    static Value? XmlConstructor(MethodReference ctor, Value[] args, Lazy<HashSet<string>>? contracts)
    {
        if (contracts == null ? ctor is not MethodDefinition : ctor.DeclaringType.Scope.Name != "BflatLib")
            return null;
        var kind = ctor.FullName switch
        {
            NewInput => R.StringReader,
            NewNames when contracts != null => R.XmlNamespaces,
            NewDom when contracts != null => R.DomDocument,
            NewOutput when contracts != null => R.StringWriter,
            $"System.Void {XRSettings}::.ctor()" or $"System.Void {XWSettings}::.ctor()" => R.XmlSettings,
            _ => R.Unknown
        };
        if (kind != R.Unknown && (contracts == null || contracts.Value.Contains(ctor.FullName)))
            return args[0] with { Receiver = kind };
        if (contracts != null) return null;

        // Only the two factories below can build these pipelines. A stream
        // or TextWriter could call back into user code, as could an input
        // that overrides StringReader.Read or an injected name table.
        return ctor.FullName switch
        {
            $"System.Void {XRImpl}::.ctor(System.IO.TextReader,{XRSettings})"
                when args[1].Is(R.StringReader) && args[2].Is(R.XmlSettings) => args[0] with { Receiver = R.XmlReader },
            "System.Void System.Xml.XmlOutput::.ctor(System.Text.StringBuilder)"
                when args[1].Is(R.StringBuilder) => args[0] with { Receiver = R.XmlOutput },
            $"System.Void System.Xml.XmlRawTextWriter::.ctor(System.Xml.XmlOutput,{XWSettings},System.Text.Encoding)"
                when args[1].Receiver == R.XmlOutput && args[2].Is(R.XmlSettings) => args[0] with { Receiver = R.XmlRawWriter },
            $"System.Void {XWImpl}::.ctor(System.Xml.XmlRawTextWriter,{XWSettings})"
                when args[1].Receiver == R.XmlRawWriter && args[2].Is(R.XmlSettings) => args[0] with { Receiver = R.XmlWriter },
            _ => null
        };
    }

    static Value? XmlCall(MethodReference m, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        bool dispose = m.HasThis && FromCore(m.DeclaringType) &&
            m.FullName == "System.Void System.IDisposable::Dispose()";
        if (m.HasThis && args[0].Is(R.StringReader) &&
            (dispose || m.DeclaringType.Scope.Name == "BflatLib" && m.FullName == ReaderDispose))
            return contracts.Value.Contains(ReaderDispose) &&
                contracts.Value.Contains($"System.Void {StringInput}::Dispose(System.Boolean)") ? default(Value) : null;
        if (dispose)
        {
            string? type = args[0].Is(R.XmlReader) ? XR : args[0].Is(R.XmlWriter) ? XW : null;
            return type != null && contracts.Value.Contains($"System.Void {type}::Dispose()") ? default(Value) : null;
        }
        if (m.DeclaringType.Scope.Name != "BflatLib" ||
            m.DeclaringType.FullName is not (XR or XW or XRSettings or XWSettings or "System.Xml.XmlConvert") ||
            !contracts.Value.Contains(m.FullName)) return null;
        if (!m.HasThis)
        {
            if (m.FullName == XmlInt) return default(Value);
            if (m.FullName == CreateWriter && args[0].Is(R.StringBuilder) && args[1].Is(R.XmlSettings))
                return fresh with { Receiver = R.XmlWriter };
            if (m.FullName is CreateReader or ConfigureReader && args[0].Is(R.StringReader) &&
                (args.Length == 1 || args[1].Is(R.XmlSettings))) return fresh with { Receiver = R.XmlReader };
            return null;
        }
        if (args[0].Is(R.XmlSettings) && XmlSetting(m)) return default(Value);
        if (XmlOperation(m) && args[0].Is(m.DeclaringType.FullName == XR ? R.XmlReader : R.XmlWriter))
            return m.ReturnType.MetadataType == MetadataType.String ? args[0].Read() : default(Value);
        return null;
    }

    static void VerifyXml(ModuleDefinition module, List<string> signatures,
        Action<MethodDefinition, Value[], R?> verify)
    {
        Value Local(R kind) => new(TemporaryOrigin.Allocation, kind.ToString(), kind);
        Value text = new(TemporaryOrigin.Alias, "XML text");
        Value settings = Local(R.XmlSettings);
        var seen = new HashSet<MethodDefinition>();
        var input = module.GetType(StringInput);
        var close = input.Methods.Single(m => m.FullName == $"System.Void {StringInput}::Dispose(System.Boolean)");
        if (input.BaseType != module.GetType("System.IO.TextReader") || !close.IsVirtual || close.IsNewSlot ||
            input.Methods.Any(m => m.HasOverrides || m.Name == "Dispose" && Takes(m)) ||
            input.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable"))
            throw new ToolFailure("temporary-contracts", "Cannot verify StringReader disposal dispatch.");
        verify(close, [Local(R.StringReader), default], null);
        foreach (var read in input.Methods.Where(m => m.Name == "Read")) CheckXmlStores(read, seen);

        foreach (var name in new[] { XRSettings, XWSettings, StringInput })
        {
            var type = module.GetType(name);
            foreach (var m in type.Methods.Where(m => m.IsPublic && (XmlSetting(m) ||
                         m.IsConstructor && m.HasThis && (name == StringInput ? m.FullName == NewInput : Takes(m)))))
            {
                CheckXmlStores(m, seen);
                verify(m, [name == StringInput ? Local(R.StringReader) : settings,
                    .. m.Parameters.Select(p => CollectionScalar(p.ParameterType) ? default : text)], null);
            }
        }

        // Check the public IDisposable entry, the virtual slot, and the
        // concrete Close path. Only exact factory results get these contracts.
        foreach (var (name, impl, kind) in new[] { (XR, XRImpl, R.XmlReader), (XW, XWImpl, R.XmlWriter) })
        {
            var type = module.GetType(name);
            var concrete = module.GetType(impl);
            var self = Local(kind);
            var dispose = type.Methods.Single(m => m.FullName == $"System.Void {name}::Dispose()");
            var slot = type.Methods.Single(m => m.FullName == $"System.Void {name}::Dispose(System.Boolean)");
            if (!concrete.IsSealed || concrete.BaseType != type ||
                !dispose.IsPublic || !dispose.IsVirtual || !dispose.IsFinal || !dispose.IsNewSlot ||
                !slot.IsVirtual || !slot.IsNewSlot || type.Methods.Any(m => m.HasOverrides) ||
                !type.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable" && FromCore(i.InterfaceType)) ||
                concrete.Methods.Any(m => m.Name == "Dispose" ||
                    m.Overrides.Any(o => o.DeclaringType.FullName != "System.Xml.IXmlNamespaceResolver")) ||
                concrete.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable"))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {name} disposal dispatch.");
            verify(slot, [self, default], null);
            foreach (var m in type.Methods.Where(m => m.IsPublic))
            {
                if (m.IsStatic && m.FullName is CreateReader or ConfigureReader or CreateWriter)
                {
                    CheckXmlStores(m, seen);
                    verify(m, m.FullName == CreateWriter ? [Local(R.StringBuilder), settings] :
                        m.FullName == CreateReader ? [Local(R.StringReader)] : [Local(R.StringReader), settings], kind);
                }
                else if (XmlOperation(m))
                {
                    if (m.IsAbstract) signatures.Add(m.FullName);
                    else verify(m, [self, .. m.Parameters.Select(_ => text)], null);
                }
            }
            CheckXmlImplementation(type, concrete, seen);
        }
        var number = module.GetType("System.Xml.XmlConvert").Methods.Single(m => m.IsStatic && m.FullName == XmlInt);
        CheckXmlStores(number, seen);
        signatures.Add(XmlInt);
    }

    // The parser and formatter are reviewed leaves. Additionally reject
    // direct publication anywhere in their XML helper bodies, including
    // the implementations of abstract methods and the disposal path.
    static void CheckXmlImplementation(TypeDefinition type, TypeDefinition concrete, HashSet<MethodDefinition> seen)
    {
        foreach (var method in type.Methods.Concat(concrete.Methods))
        {
            if (method.DeclaringType == concrete && (!method.IsVirtual || method.IsNewSlot) &&
                type.Methods.Any(m => m.Name == method.Name && m.IsVirtual &&
                    m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(
                        method.Parameters.Select(p => p.ParameterType.FullName))))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName} dispatch.");
            if (method.IsVirtual || XmlOperation(method))
                CheckXmlStores(method, seen);
        }
    }

    static void CheckXmlStores(MethodDefinition m, HashSet<MethodDefinition> seen)
    {
        if (!m.HasBody || m.IsConstructor && m.IsStatic || !seen.Add(m)) return;
        foreach (var op in m.Body.Instructions)
        {
            if (op.OpCode.Code == Code.Stsfld && !NamespaceTableInit(m, op) ||
                op.OpCode.Code == Code.Ldsfld && !AllowedTreeStatic(m, op) ||
                op.OpCode.Code == Code.Ldsflda &&
                op.Operand is not FieldDefinition { IsInitOnly: true, RVA: > 0 })
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
            if (op.Operand is MethodReference call && call.GetElementMethod() is MethodDefinition callee &&
                (callee.DeclaringType.FullName is StringOutput or TextOutput ||
                 callee.DeclaringType.Namespace is "System.Xml" or LinqXml ||
                 callee.DeclaringType.DeclaringType?.Namespace is "System.Xml" or LinqXml))
                CheckXmlStores(callee, seen);
        }
    }

    static Value? XmlLibraryCall(MethodReference m, Value[] args)
    {
        if (FromCore(m.DeclaringType) && m.FullName is
            "System.Void System.ArgumentNullException::ThrowIfNull(System.Object,System.String)" or
            "System.String System.Environment::get_NewLine()" or
            "System.Text.Encoding System.Text.Encoding::get_Unicode()") return default(Value);
        if (m is not MethodDefinition) return null;
        if (m.FullName is "System.Void System.Xml.XmlChars::ThrowIfNullOrEmpty(System.String,System.String)" or
            "System.Boolean System.Xml.Ref::Equal(System.String,System.String)" or XmlInt) return default(Value);
        if (m.FullName == "System.String System.Xml.XmlReader::NodeTypeName(System.Xml.XmlNodeType)")
            return new Value(TemporaryOrigin.Alias, "node type");
        if (!m.HasThis) return null;
        var self = args[0];
        if (self.Is(R.XmlSettings) && m.FullName == $"System.Void {XRSettings}::CheckReadOnly(System.String)")
            return default(Value);
        if (self.Is(R.XmlReader) && m.DeclaringType.FullName == XR)
        {
            if (m.FullName is $"System.Boolean {XR}::SetupReadElementContentAsXxx(System.String)" or
                $"System.Void {XR}::FinishReadElementContentAsXxx()") return default(Value);
            if (m.Name == "get_NameTable" && Takes(m)) return self with { Receiver = R.XmlNameTable };
            if (m.Name is "get_Name" or "get_LocalName" or "get_NamespaceURI" or "ReadContentAsString" && Takes(m))
                return self.Read();
            if (m.Name is "Read" or "get_NodeType" or "ReadContentAsInt" or "get_ReadState" or
                "Close" or "MoveToContent" && Takes(m)) return default(Value);
        }
        if (self.Receiver == R.XmlNameTable && m.FullName == "System.String System.Xml.XmlNameTable::Add(System.String)")
            return self.Read();
        if (self.Is(R.XmlWriter) && m.DeclaringType.FullName == XW &&
            (m.Name is "get_WriteState" or "Close" or "WriteEndElement" or "WriteEndAttribute" && Takes(m) ||
             m.Name is "WriteStartElement" or "WriteStartAttribute" && Takes(m, "System.String", "System.String", "System.String") ||
             m.Name == "WriteString" && Takes(m, "System.String"))) return default(Value);
        if ((self.Is(R.XmlReader) || self.Is(R.XmlWriter)) && m.Name == "Dispose" &&
            m.DeclaringType.FullName is XR or XW && Takes(m, "System.Boolean")) return default(Value);
        return null;
    }
}
