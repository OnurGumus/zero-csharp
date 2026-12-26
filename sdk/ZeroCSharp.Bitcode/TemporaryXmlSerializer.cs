using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string XS = "System.Xml.Serialization.XmlSerializer";
    const string XSReader = "System.Xml.Serialization.XmlSerializationReader";
    const string XSWriter = "System.Xml.Serialization.XmlSerializationWriter";
    const string XSRegistry = XS + "Registry";
    const string XSNames = XS + "Namespaces";
    const string NewSerializer = $"System.Void {XS}::.ctor(System.Type)";
    const string NewNames = $"System.Void {XSNames}::.ctor()";
    const string AddPrefix = $"System.Void {XSNames}::Add(System.String,System.String)";
    const string ReadXml = $"System.Object {XS}::Deserialize(System.IO.TextReader)";
    const string WriteXml = $"System.Void {XS}::Serialize(System.IO.TextWriter,System.Object)";
    const string WritePrefixed = $"System.Void {XS}::Serialize({XW},System.Object,{XSNames})";
    const string FromHandle = "System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)";

    // Check the public wrappers, including the callbacks that Catch.Run
    // actually invokes. The registry and its entries are long-lived. No
    // operation on a message may write to either of them.
    static void VerifyXmlSerializer(ModuleDefinition module, List<string> signatures)
    {
        // References to Add must come from the application, where the
        // exact allocation preceding each call is checked.
        if (module.GetTypes().SelectMany(t => t.Methods).Any(m => m.HasBody &&
            m.Body.Instructions.Any(i => i.Operand is MethodReference
                { DeclaringType.FullName: XSRegistry, Name: "Add" })))
            throw new ToolFailure("temporary-contracts", "Unexpected library XML serializer registration.");
        var seen = new HashSet<MethodDefinition>();
        foreach (var name in new[] { XS, XSRegistry, XSNames, XSReader, XSWriter })
        foreach (var m in module.GetType(name).Methods)
        {
            if (name == XSRegistry && m.Name == "Add") continue;
            Inspect(m);
            if (m.IsPublic && m.HasThis && m.FullName is NewSerializer or NewNames or AddPrefix or
                ReadXml or WriteXml or WritePrefixed)
                signatures.Add(m.FullName);
        }

        void Inspect(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody || m.Body.HasExceptionHandlers)
                throw new ToolFailure("temporary-contracts", $"Cannot check {m.FullName}");
            foreach (var i in m.Body.Instructions)
            {
                bool allowed = i.OpCode.Code switch
                {
                    Code.Ldsfld => m.DeclaringType.FullName == XSRegistry &&
                        i.Operand is FieldDefinition { DeclaringType.FullName: XSRegistry, Name: "s_first" },
                    Code.Stsfld or Code.Ldsflda or Code.Calli or Code.Ldvirtftn => false,
                    Code.Stfld => i.Operand is FieldDefinition field && field.DeclaringType.FullName switch
                    {
                        XS => m.IsConstructor && field.IsInitOnly && field.Name == "_typed",
                        XSReader or XSWriter or XSNames => field.DeclaringType == m.DeclaringType,
                        _ => field.DeclaringType.DeclaringType?.FullName == XS
                    },
                    _ => true
                };
                if (!allowed)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {i}");
                if (i.Operand is not MethodReference call) continue;
                if (call.GetElementMethod() is MethodDefinition target)
                {
                    if (target.DeclaringType.FullName == XSRegistry && target.Name == "Add")
                        throw new ToolFailure("temporary-contracts", $"Unexpected serializer registration in {m.FullName}");
                    if (target.DeclaringType.FullName is XS or XSReader or XSWriter or XSRegistry or XSNames ||
                        target.DeclaringType.DeclaringType?.FullName == XS)
                        Inspect(target);
                    else if (target.DeclaringType.Namespace == "System.Xml")
                        CheckXmlStores(target, seen);
                    else if (target.FullName != CatchAction)
                        throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
                }
                else if (!FromCore(call.DeclaringType) || call.DeclaringType.FullName is not
                    ("System.Action" or "System.ArgumentException" or "System.ArgumentNullException" or
                     "System.Char" or "System.Globalization.CultureInfo" or "System.Int32" or "System.Int64" or
                     "System.InvalidCastException" or "System.InvalidOperationException" or
                     "System.NotImplementedException" or "System.Object" or "System.String" or
                     "System.Text.StringBuilder" or "System.Text.UTF8Encoding" or "System.Type") && !IsList(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static Value? XmlSerializationCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts)
    {
        if (!call.HasThis || call.DeclaringType.Scope.Name != "BflatLib" ||
            call.DeclaringType.FullName is not (XS or XSNames) || !contracts.Value.Contains(call.FullName))
            return null;
        if (call.FullName == AddPrefix && args[0].Is(R.XmlNamespaces)) return default(Value);
        if (!args[0].Is(R.XmlSerializer)) return null;
        return call.FullName switch
        {
            ReadXml when args[1].Is(R.StringReader) => args[0].Read(),
            WriteXml when args[1].Is(R.StringWriter) => default(Value),
            WritePrefixed when args[1].Is(R.XmlWriter) && args[3].Is(R.XmlNamespaces) => default(Value),
            _ => null
        };
    }

    // Only accept the complete new XmlSerializer(typeof(LocalModel))
    // sequence. Consuming it as a unit prevents substitution at a join.
    static Op? LocalXmlSerializer(MethodDefinition method, Op token, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        if (token.Operand is not TypeDefinition model || model.IsValueType ||
            token.Next is not { OpCode.Code: Code.Call, Operand: MethodReference
                { FullName: FromHandle } type } get || !FromCore(type.DeclaringType) ||
            get.Next is not { OpCode.Code: Code.Newobj, Operand: MethodReference
                { FullName: NewSerializer, DeclaringType.Scope.Name: "BflatLib" } } create ||
            !region.Contains(get) || !region.Contains(create) || targets.Contains(get) || targets.Contains(create) ||
            !contracts.Value.Contains(NewSerializer)) return null;
        if (!contracts.Value.Contains(ClosedXmlProgram) || !CheckXmlRegistrations(method.Module, model))
            throw Unknown(method, token, "an unverified XML serializer registration or model");
        return create;
    }

    // Registration is public. Check every possible insertion in a
    // self-contained executable. A library alone cannot know who else
    // will register a serializer before its entry point runs.
    const string ClosedXmlProgram = "<local XML registrations>";
    static bool CheckXmlRegistrations(ModuleDefinition module, TypeDefinition model)
    {
        if (module.EntryPoint == null || module.AssemblyReferences.Any(r =>
            r.Name is not ("BflatLib" or "System.Private.CoreLib"))) return false;
        bool found = false;
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var op in method.Body.Instructions)
        {
            if (op.Operand is not MethodReference { DeclaringType.FullName: XSRegistry, Name: "Add" }) continue;
            if (op.OpCode.Code != Code.Call || method.Body.HasExceptionHandlers ||
                method.Body.Instructions.Any(i => i.Operand is Op or Op[]) ||
                op.Previous is not { OpCode.Code: Code.Newobj, Operand: MethodDefinition
                    { HasParameters: false } ctor } make ||
                make.Previous is not { OpCode.Code: Code.Ldstr } ns ||
                ns.Previous is not { OpCode.Code: Code.Call, Operand: MethodReference
                    { FullName: FromHandle } get } load || !FromCore(get.DeclaringType) ||
                load.Previous is not { OpCode.Code: Code.Ldtoken, Operand: TypeDefinition root })
                return false;
            if (root != model || (string)ns.Operand != "") continue;
            if (!CheckXmlCodec(ctor.DeclaringType)) return false;
            found = true;
        }
        return found;
    }

    // The stored instance must be stateless. Check the actual overrides
    // and both pipelines, not an attribute or a generated class name.
    static bool CheckXmlCodec(TypeDefinition serializer)
    {
        static bool Pipeline(TypeDefinition t, string parent) =>
            t.IsSealed && !t.HasFields && !t.HasGenericParameters &&
            t.BaseType is { Scope.Name: "BflatLib" } b && b.FullName == parent &&
            t.Methods.All(m => !m.HasOverrides && !m.IsStatic && !m.HasGenericParameters &&
                m.HasBody && !m.Body.HasExceptionHandlers && m.Name != "Finalize");

        if (!Pipeline(serializer, XS)) return false;
        var models = new HashSet<TypeDefinition>();
        foreach (bool write in new[] { false, true })
        {
            string factory = write ? "CreateWriter" : "CreateReader";
            string run = write ? "Serialize" : "Deserialize";
            var factories = serializer.Methods.Where(m => m.Name == factory).ToArray();
            var overrides = serializer.Methods.Where(m => m.Name == run).ToArray();
            if (factories is not [{ IsVirtual: true, IsNewSlot: false } make] ||
                overrides is not [{ IsVirtual: true, IsNewSlot: false } entry] ||
                make.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray() is not
                    [{ OpCode.Code: Code.Newobj, Operand: MethodDefinition { HasParameters: false } ctor },
                     { OpCode.Code: Code.Ret }] ||
                !Pipeline(ctor.DeclaringType, write ? XSWriter : XSReader)) return false;
            var codec = ctor.DeclaringType;
            foreach (var m in codec.Methods.Append(entry).Concat(serializer.Methods.Where(m => m.IsConstructor)))
            {
                foreach (var p in m.Parameters)
                    if (p.ParameterType is TypeDefinition model && !model.IsValueType)
                        models.Add(model);
                foreach (var i in m.Body.Instructions)
                {
                    if (i.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Ldflda or
                        Code.Calli or Code.Ldftn or Code.Ldvirtftn or Code.Cpobj or Code.Stobj or Code.Stind_Ref or
                        Code.Cpblk or Code.Initblk || write && i.OpCode.Code is Code.Stfld or Code.Stelem_Ref)
                        throw Unknown(m, i, "an unverified XML codec store or callback");
                    if (i.Operand is FieldReference field &&
                        (field is not FieldDefinition f || !PlainXmlModel(f.DeclaringType)))
                        throw Unknown(m, i, "XML field " + field.Name);
                    if (i.Operand is MethodReference call && !XmlCodecCall(call, codec, write))
                        throw Unknown(m, i, call.DeclaringType.Name + "." + call.Name);
                }
            }
        }
        // Cycle detection calls Equals on the actual object, which may
        // be a subclass of the declared element type.
        foreach (var t in serializer.Module.GetTypes())
            for (var ancestor = t; ancestor != null; ancestor = ancestor.BaseType as TypeDefinition)
                if (models.Contains(ancestor) && !PlainXmlModel(t)) return false;
        return true;
    }

    // Deserialization starts with only a local reader and creates the
    // object graph itself. No shared field initializers, property hooks or
    // virtual Equals (called by the writer's cycle check) may run here.
    static bool PlainXmlModel(TypeDefinition type)
    {
        if (!type.IsClass || type.IsValueType || type.IsExplicitLayout || type.HasGenericParameters ||
            type.Methods.Any(m => m.HasOverrides || m.Name is "Finalize" or ".cctor" or "Equals"))
            return false;
        if (type.BaseType is TypeDefinition parent ? !PlainXmlModel(parent) :
            type.BaseType?.FullName != "System.Object" || !FromCore(type.BaseType)) return false;
        foreach (var ctor in type.Methods.Where(m => m.IsConstructor && !m.HasParameters))
        {
            if (!ctor.HasBody || ctor.Body.HasExceptionHandlers) return false;
            foreach (var i in ctor.Body.Instructions)
                if (i.OpCode.Code switch
                {
                    Code.Ldarg_0 or Code.Ret or Code.Nop => false,
                    Code.Call => i.Operand is not MethodReference { Name: ".ctor", HasParameters: false } init ||
                        init.DeclaringType != type.BaseType,
                    Code.Newobj => i.Operand is not MethodReference { HasParameters: false } list || !IsList(list),
                    Code.Stfld => i.Operand is not FieldDefinition field || field.DeclaringType != type,
                    _ => true
                }) return false;
        }
        return true;
    }

    static bool XmlCodecCall(MethodReference call, TypeDefinition codec, bool write)
    {
        var type = call.DeclaringType;
        if (call is MethodDefinition local)
        {
            if (type == codec) return true;
            if (!PlainXmlModel(local.DeclaringType)) return false;
            return !write && local.IsConstructor && !local.HasParameters ||
                AccessorField(local) != null && (!write || local.IsGetter);
        }
        if (FromCore(type))
        {
            if (IsList(call)) return call.Name is "get_Item" or "get_Count" ||
                !write && (call.Name == ".ctor" && !call.HasParameters || call.Name == "Add");
            return type.FullName switch
            {
                "System.Object" => call.Name == "GetType",
                "System.Type" => call.Name is "GetTypeFromHandle" or "op_Equality" or "op_Inequality",
                "System.String" => call.Name == "op_Equality",
                "System.Nullable`1<System.Int32>" => call.Name is ".ctor" or "get_Value" or "get_HasValue",
                "System.Int64" => call.Name == "ToString",
                "System.Globalization.CultureInfo" => call.Name == "get_InvariantCulture",
                _ => false
            };
        }
        if (type.Scope.Name != "BflatLib") return false;
        return type.FullName switch
        {
            XS => call.Name == ".ctor" && !call.HasParameters,
            XSReader => !write && call.Name is ".ctor" or "get_Reader" or "GetXsiType" or "ReadNull" or
                "ReadString" or "SkipAttributes" or "ReadEndElement" or "UnknownNode" or "IsXmlnsAttribute" or
                "EnsureArrayIndex" or "ShrinkArray" or "CreateAbstractTypeException" or
                "CreateUnknownConstantException" or "CreateUnknownNodeException" or "CreateUnknownTypeException",
            XSWriter => write && call.Name is ".ctor" or "TopLevelElement" or "WriteStartDocument" or
                "WriteStartElement" or "WriteEndElement" or "WriteAttribute" or "WriteElementString" or
                "WriteElementStringRaw" or "WriteNullableStringLiteralRaw" or "WriteNullTagLiteral" or
                "WriteValue" or "WriteXsiType" or "CreateInvalidCastException" or
                "CreateInvalidEnumValueException" or "CreateUnknownTypeException",
            XR => !write && call.Name is "MoveToContent" or "MoveToElement" or "MoveToNextAttribute" or
                "ReadStartElement" or "ReadElementContentAsString" or "Skip" or "get_IsEmptyElement" or
                "get_LocalName" or "get_Name" or "get_NamespaceURI" or "get_NodeType" or "get_Value",
            "System.Xml.XmlQualifiedName" => call.Name is "get_Name" or "get_Namespace" or "op_Equality",
            "System.Xml.XmlConvert" => call.Name is "ToString" or "ToInt32" or "ToDouble" or "ToDecimal",
            _ => false
        };
    }
}
