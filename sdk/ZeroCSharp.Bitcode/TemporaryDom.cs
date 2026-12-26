using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Dom = "System.Xml.XmlDocument";
    const string Node = "System.Xml.XmlNode";
    const string DomElement = "System.Xml.XmlElement";
    const string DomList = "System.Xml.XmlNodeList";
    const string DomMatches = "System.Xml.XmlElementList";
    const string TextOutput = "System.IO.TextWriter";
    const string StringOutput = "System.IO.StringWriter";
    const string NewDom = $"System.Void {Dom}::.ctor()";
    const string NewOutput = $"System.Void {StringOutput}::.ctor()";
    const string SaveDom = $"System.Void {Dom}::Save({TextOutput})";
    const string FindTags = $"{DomList} {Dom}::GetElementsByTagName(System.String)";
    const string IterateTags = $"System.Collections.IEnumerator {DomList}::GetEnumerator()";
    const string OutputText = $"System.String {StringOutput}::ToString()";
    const string OutputDispose = $"System.Void {TextOutput}::Dispose()";

    // Only a parameterless document has a private name table. LoadXml and
    // InnerXml parse into it. Every link we allow joins two local nodes,
    // so following a link cannot introduce an older node or a user override.
    static Value? DomCall(MethodReference m, Value[] args, Lazy<HashSet<string>> contracts)
    {
        if (!m.HasThis) return null;
        var self = args[0];
        Value Local(R kind) => new(TemporaryOrigin.Allocation, m.Name, kind);
        if (FromCore(m.DeclaringType))
        {
            if (self.Receiver == R.DomIterator)
            {
                if (m.FullName == "System.Object System.Collections.IEnumerator::get_Current()")
                    return Local(R.DomNode);
                if (m.FullName is "System.Boolean System.Collections.IEnumerator::MoveNext()" or
                    "System.Void System.IDisposable::Dispose()") return default(Value);
            }
            if (self.Is(R.StringWriter))
            {
                if (m.FullName == "System.String System.Object::ToString()" && contracts.Value.Contains(OutputText))
                    return self.Read();
                if (m.FullName == "System.Void System.IDisposable::Dispose()" && contracts.Value.Contains(OutputDispose))
                    return default(Value);
            }
            return null;
        }
        if (m.DeclaringType.Scope.Name != "BflatLib" ||
            m.DeclaringType.FullName is not (Dom or Node or DomElement or DomList or TextOutput or StringOutput) ||
            !contracts.Value.Contains(m.FullName)) return null;
        if (self.Is(R.StringWriter) && m.FullName == OutputDispose) return default(Value);
        if (self.Receiver == R.DomList && m.FullName == IterateTags)
            return self with { Receiver = R.DomIterator };
        if (!self.Is(R.DomDocument) && !self.Is(R.DomNode)) return null;
        if (m.DeclaringType.FullName == Dom && !self.Is(R.DomDocument)) return null;
        return m.FullName switch
        {
            SaveDom => args[1].Is(R.StringWriter) ? default(Value) : null,
            FindTags => self.Read() with { Receiver = R.DomList },
            $"{Node} {Node}::AppendChild({Node})" or $"{Node} {Node}::RemoveChild({Node})" =>
                args[1].Is(R.DomNode) ? args[1] : null,
            _ when m.ReturnType.MetadataType == MetadataType.String => self.Read(),
            _ when m.ReturnType.MetadataType == MetadataType.Void => default(Value),
            _ => Local(R.DomNode)
        };
    }

    static void VerifyDom(ModuleDefinition module, List<string> signatures,
        Action<MethodDefinition, Value[], R?> check)
    {
        var seen = new HashSet<MethodDefinition>();
        var document = module.GetType(Dom);
        var matches = module.GetType(DomMatches);
        var output = module.GetType(StringOutput);
        var writer = module.GetType(TextOutput);
        // Follow the parameterless constructors down to the private
        // name table. Its entry array is stored on a fresh receiver.
        var implementation = module.GetType("System.Xml.XmlImplementation");
        var table = module.GetType("System.Xml.NameTable");
        CheckDomDependency(document, implementation.FullName, implementation.FullName, seen);
        CheckDomDependency(implementation, table.FullName, "System.Xml.XmlNameTable", seen);
        check(table.Methods.Single(m => m.IsConstructor && !m.IsStatic && Takes(m)),
            [new Value(TemporaryOrigin.Allocation, "document name table")], null);
        foreach (var m in table.Methods.Where(m => m.IsVirtual)) CheckXmlStores(m, seen);
        CheckDomDependency(output, "System.Text.StringBuilder", "System.Text.StringBuilder", seen);

        var entry = writer.Methods.Single(m => m.FullName == OutputDispose);
        var slot = writer.Methods.Single(m => m.Name == "Dispose" && Takes(m, "System.Boolean"));
        var close = output.Methods.Single(m => m.Name == "Dispose" && Takes(m, "System.Boolean"));
        var format = output.Methods.Single(m => m.FullName == OutputText);
        if (output.BaseType != writer || !entry.IsPublic || !entry.IsVirtual || !entry.IsFinal ||
            !slot.IsVirtual || !slot.IsNewSlot || !close.IsVirtual || close.IsNewSlot ||
            !format.IsVirtual || format.IsNewSlot || output.Methods.Any(m => m.Name == "Dispose" && Takes(m)) ||
            output.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            writer.Methods.Concat(output.Methods).Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", "Cannot verify StringWriter dispatch.");

        // The two built-in cursors do not implement IDisposable. The
        // isinst/Dispose in a foreach finally can never invoke user code.
        var factory = document.Methods.Single(m => m.FullName == FindTags);
        var iterate = matches.Methods.Single(m => m.Name == "GetEnumerator" && Takes(m));
        string[] cursors = ["System.Xml.XmlElementListEnumerator", "System.Xml.XmlEmptyElementListEnumerator"];
        CheckXmlStores(factory, seen);
        CheckXmlStores(iterate, seen);
        CheckFreshReturns(factory, [DomMatches]);
        CheckFreshReturns(iterate, cursors);
        if (matches.BaseType.FullName != DomList || !matches.IsSealed || !iterate.IsVirtual || iterate.IsNewSlot ||
            matches.Methods.Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", "Cannot verify XmlElementList dispatch.");
        foreach (string name in cursors)
        {
            var cursor = module.GetType(name);
            if (!cursor.IsSealed || cursor.BaseType.FullName != "System.Object" ||
                cursor.Interfaces.Count != 1 || cursor.Interfaces[0].InterfaceType.FullName != "System.Collections.IEnumerator")
                throw new ToolFailure("temporary-contracts", $"Cannot verify {name} dispatch.");
            foreach (var m in cursor.Methods) CheckXmlStores(m, seen);
        }
        signatures.Add(IterateTags);

        // The DOM parser uses Catch.Run to invoke the load and fragment
        // callbacks. Include their bodies and the virtual node overrides
        // that direct calls in the XML helpers cannot reach.
        foreach (var type in module.Types.Where(t => t.Namespace == "System.Xml"))
        {
            if (type.FullName is Dom or "System.Xml.XmlLoader")
                foreach (var op in type.Methods.Single(m => m.IsConstructor && m.IsStatic).Body.Instructions)
                    if (op.OpCode.Code == Code.Ldftn && op.Operand is MethodDefinition callback)
                        CheckXmlStores(callback, seen);
            for (var parent = type; parent != null; parent = parent.BaseType as TypeDefinition)
                if (parent.FullName is Node or "System.Xml.XmlTextWriter")
                {
                    foreach (var m in type.Methods.Where(m => m.IsVirtual)) CheckXmlStores(m, seen);
                    break;
                }
        }
        foreach (var m in writer.Methods.Concat(output.Methods))
            if (m.Name is "Write" or "Flush" or "Dispose" or "get_Encoding" || m.IsConstructor)
                CheckXmlStores(m, seen);

        foreach (var type in new[] { document, module.GetType(Node), module.GetType(DomElement), output, writer })
        foreach (var m in type.Methods)
        {
            if (!m.IsPublic || !m.HasThis || !m.HasBody || m.HasGenericParameters) continue;
            if (m.FullName is NewDom or NewOutput or SaveDom or FindTags or OutputText or OutputDispose or
                $"System.Void {Dom}::LoadXml(System.String)" or
                $"{DomElement} {Dom}::get_DocumentElement()" or
                $"{DomElement} {Dom}::CreateElement(System.String)" or
                $"{DomElement} {Dom}::CreateElement(System.String,System.String)" or
                $"System.Xml.XmlText {Dom}::CreateTextNode(System.String)" or
                $"System.Xml.XmlDeclaration {Dom}::CreateXmlDeclaration(System.String,System.String,System.String)" or
                $"{DomElement} {Node}::get_Item(System.String)" or
                $"{Node} {Node}::get_FirstChild()" or $"{Node} {Node}::get_NextSibling()" or
                $"{Node} {Node}::AppendChild({Node})" or $"{Node} {Node}::RemoveChild({Node})" or
                $"System.String {Node}::get_InnerText()" or $"System.String {Node}::get_OuterXml()" or
                $"System.Void {Node}::set_InnerText(System.String)" or $"System.Void {Node}::set_InnerXml(System.String)" or
                $"System.String {DomElement}::GetAttribute(System.String)" or
                $"System.Void {DomElement}::SetAttribute(System.String,System.String)")
            {
                CheckXmlStores(m, seen);
                signatures.Add(m.FullName);
            }
        }

        // A cached node, name table or builder would invalidate the
        // assumption that its owner was constructed in the current scope.
        foreach (var m in seen)
        foreach (var op in m.Body.Instructions)
            if (op.OpCode.Code == Code.Ldsfld && op.Operand is FieldReference field &&
                field.FieldType.FullName is Dom or Node or DomElement or DomList or DomMatches or
                    "System.Xml.XmlNameTable" or "System.Xml.NameTable" or "System.Xml.XmlImplementation" or
                    "System.Text.StringBuilder" or StringOutput or TextOutput)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
    }

    static void CheckDomDependency(TypeDefinition type, string dependency,
        string parameter, HashSet<MethodDefinition> seen)
    {
        var ctor = type.Methods.Single(m => m.IsConstructor && !m.IsStatic && Takes(m));
        CheckXmlStores(ctor, seen);
        if (ctor.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Newobj, Operand: MethodReference make },
                { OpCode.Code: Code.Call, Operand: MethodDefinition init },
                { OpCode.Code: Code.Ret }] ||
            make.DeclaringType.FullName != dependency || !Takes(make) ||
            (dependency == "System.Text.StringBuilder" ? !FromCore(make.DeclaringType) :
                make.DeclaringType != type.Module.GetType(dependency)) ||
            init.DeclaringType != type || !init.IsConstructor || !Takes(init, parameter))
            throw new ToolFailure("temporary-contracts", $"Cannot verify private {dependency} for {type.FullName}.");
    }

    static void CheckFreshReturns(MethodDefinition method, string[] types)
    {
        var ops = method.Body.Instructions;
        var returns = ops.Where(i => i.OpCode.Code == Code.Ret).ToArray();
        if (returns.Length == 0 || returns.Any(ret =>
                ret.Previous is not { OpCode.Code: Code.Newobj, Operand: MethodDefinition ctor } ||
                !types.Contains(ctor.DeclaringType.FullName) ||
                ops.Any(i => i.Operand == ret || i.Operand is Mono.Cecil.Cil.Instruction[] targets && targets.Contains(ret))))
            throw new ToolFailure("temporary-contracts", $"Cannot verify local result of {method.FullName}.");
    }
}
