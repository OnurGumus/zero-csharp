using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string LinqXml = "System.Xml.Linq";
    const string XDoc = LinqXml + ".XDocument";
    const string XElem = LinqXml + ".XElement";
    const string XAttr = LinqXml + ".XAttribute";
    const string XNode = LinqXml + ".XNode";
    const string XContainer = LinqXml + ".XContainer";
    const string XName = LinqXml + ".XName";
    const string XNs = LinqXml + ".XNamespace";
    const string XSequence = $"System.Collections.Generic.IEnumerable`1<{XElem}>";
    const string XEnumerator = $"System.Collections.Generic.IEnumerator`1<{XElem}>";
    const string ParseTree = $"{XDoc} {XDoc}::Parse(System.String)";
    const string ParseElement = $"{XElem} {XElem}::Parse(System.String)";
    const string Children = $"{XSequence} {XContainer}::Elements({XName})";
    const string NewElement = $"System.Void {XElem}::.ctor({XName})";
    const string TextElement = $"System.Void {XElem}::.ctor({XName},System.Object)";
    const string SetAttribute = $"System.Void {XElem}::SetAttributeValue({XName},System.Object)";
    const string AddChild = $"System.Void {XContainer}::Add(System.Object)";
    const string TreeString = $"System.String {XNode}::ToString()";

    // The overloads taking object can enumerate arbitrary content, invoke
    // ToString or attach a previously unparented node. Only admit a string
    // load immediately before the call, with no alternate way into it.
    static bool TreeText(MethodDefinition method, Op call, HashSet<Op> region, HashSet<Op> targets)
    {
        var load = call.Previous;
        if (!region.Contains(load) || targets.Contains(call)) return false;
        if (load.OpCode.Code == Code.Ldstr) return true;
        if (load.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3)
            return method.Body.Variables[Local(load)].VariableType.MetadataType == MetadataType.String;
        if (load.OpCode.Code is not (Code.Ldarg or Code.Ldarg_S or >= Code.Ldarg_0 and <= Code.Ldarg_3))
            return false;
        int index = load.Operand is ParameterDefinition p ? p.Index :
            load.OpCode.Code - Code.Ldarg_0 - (method.HasThis ? 1 : 0);
        return index >= 0 && method.Parameters[index].ParameterType.MetadataType == MetadataType.String;
    }

    static Value? TreeCall(MethodDefinition method, Op op, MethodReference m, Value[] args,
        HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        Value Local(R kind) => new(TemporaryOrigin.Allocation, m.Name, kind);
        var type = m.DeclaringType;
        if (m.HasThis && FromCore(type))
        {
            // Only the iterator from Elements on our own tree. Never
            // generalize these calls to an IEnumerable supplied by the user.
            var owner = args[0];
            if (owner.Receiver == R.XElements &&
                m.FullName == $"System.Collections.Generic.IEnumerator`1<!0> {XSequence}::GetEnumerator()")
                return owner with { Receiver = R.XIterator };
            if (owner.Receiver == R.XIterator)
            {
                if (m.FullName == $"!0 {XEnumerator}::get_Current()") return Local(R.XElement);
                if (m.FullName is "System.Boolean System.Collections.IEnumerator::MoveNext()" or
                    "System.Void System.IDisposable::Dispose()") return default(Value);
            }
            if ((owner.Is(R.XDocument) || owner.Is(R.XElement)) && op.OpCode.Code == Code.Callvirt &&
                m.FullName == "System.String System.Object::ToString()" && contracts.Value.Contains(TreeString))
                return owner.Read();
            return null;
        }
        if (type.Scope.Name != "BflatLib" || type.Namespace != LinqXml || !contracts.Value.Contains(m.FullName))
            return null;
        if (op.OpCode.Code == Code.Newobj)
            return m.FullName == NewElement || m.FullName == TextElement && TreeText(method, op, region, targets)
                ? Local(R.XElement) : null;
        if (!m.HasThis)
        {
            if (m.FullName == ParseTree) return Local(R.XDocument);
            if (m.FullName == ParseElement) return Local(R.XElement);
            if (type.FullName is XName or XNs) return new Value(TemporaryOrigin.Alias, m.Name);
            if (type.FullName == XAttr && args[0].Is(R.XAttribute))
                return m.ReturnType.MetadataType == MetadataType.String ? args[0].Read() : default(Value);
            return null;
        }

        // Parsing creates a closed tree. Add can only link another local
        // element. Thus every child and attribute reached here is local too.
        var self = args[0];
        if (self.Is(R.XDocument) && type.FullName == XDoc) return Local(R.XElement);
        if (self.Is(R.XDocument) || self.Is(R.XElement))
        {
            if (m.FullName == Children) return self.Read() with { Receiver = R.XElements };
            if (m.FullName == AddChild) return args[1].Is(R.XElement) ? default(Value) : null;
            if (type.FullName == XContainer && m.Name == "Element") return Local(R.XElement);
            if (type.FullName == XNode && m.Name == "ToString") return self.Read();
        }
        if (self.Is(R.XElement))
        {
            if (m.FullName == SetAttribute) return TreeText(method, op, region, targets) ? default(Value) : null;
            if (type.FullName == XElem && m.Name == "Attribute") return Local(R.XAttribute);
            if (type.FullName == XNode && m.Name == "Remove") return default(Value);
        }
        if (self.Is(R.XAttribute) && type.FullName == XAttr || self.Is(R.XElement) && type.FullName == XElem)
        {
            if (m.Name == "get_Value") return self.Read();
            if (m.Name == "set_Value") return default(Value);
        }
        return null;
    }

    static void VerifyTree(ModuleDefinition module, List<string> signatures,
        Action<MethodDefinition, Value[], R?> verify)
    {
        VerifyCachedNames(module);
        var seen = new HashSet<MethodDefinition>();
        var container = module.GetType(XContainer);
        var element = module.GetType(XElem);
        var document = module.GetType(XDoc);
        var node = module.GetType(XNode);
        var format = node.Methods.SingleOrDefault(m => m.FullName == TreeString);
        if (document.BaseType != container || element.BaseType != container || container.BaseType != node ||
            format is not { IsPublic: true, IsVirtual: true, IsNewSlot: false } ||
            node.BaseType.FullName != LinqXml + ".XObject" ||
            !module.GetType(XName).IsSealed || !module.GetType(XNs).IsSealed ||
            new[] { document, element, container }.Any(t => t.Methods.Any(m => m.HasOverrides ||
                m.Name == "ToString" && !m.HasParameters)))
            throw new ToolFailure("temporary-contracts", "Cannot verify LINQ to XML dispatch.");

        // Locate the compiler-generated iterator through its construction,
        // without depending on its generated name or sequence number.
        var factory = container.Methods.Single(m => m.FullName == $"{XSequence} {XContainer}::GetElements({XName})");
        var ctor = factory.Body.Instructions.Single(i => i.OpCode.Code == Code.Newobj).Operand as MethodDefinition;
        if (ctor?.DeclaringType is not { IsSealed: true } iterator || iterator.DeclaringType != container ||
            !iterator.Interfaces.Any(i => i.InterfaceType.FullName == XEnumerator) ||
            !iterator.Interfaces.Any(i => i.InterfaceType.FullName == XSequence))
            throw new ToolFailure("temporary-contracts", "Cannot verify XContainer.Elements iterator.");
        foreach (var m in iterator.Methods) CheckXmlStores(m, seen);

        // Reading and formatting a tree use reviewed library helpers,
        // including virtual WriteTo and CloneNode on concrete node types.
        foreach (var t in module.Types.Where(t => t.Namespace == LinqXml))
        foreach (var m in t.Methods)
        {
            if (m.IsVirtual && m.Name is "WriteTo" or "CloneNode" or "AppendText") CheckXmlStores(m, seen);
            if (!m.IsPublic || !m.HasBody || m.HasGenericParameters) continue;
            switch (m.FullName)
            {
                case ParseTree: case ParseElement:
                    verify(m, [new Value(TemporaryOrigin.Alias, "XML source")],
                        t == document ? R.XDocument : R.XElement);
                    break;
                case NewElement: case TextElement: case SetAttribute: case AddChild: case Children: case TreeString:
                case $"{XElem} {XDoc}::get_Root()":
                case $"{XElem} {XContainer}::Element({XName})":
                case $"{XAttr} {XElem}::Attribute({XName})":
                case $"System.String {XAttr}::get_Value()":
                case $"System.String {XElem}::get_Value()":
                case $"System.Void {XAttr}::set_Value(System.String)":
                case $"System.Void {XElem}::set_Value(System.String)":
                case $"System.String {XAttr}::op_Explicit({XAttr})":
                case $"System.Int32 {XAttr}::op_Explicit({XAttr})":
                case $"System.Void {XNode}::Remove()":
                case $"System.String {XNode}::ToString({LinqXml}.SaveOptions)":
                case $"{XName} {XName}::op_Implicit(System.String)":
                case $"{XName} {XName}::Get(System.String)":
                case $"{XNs} {XNs}::op_Implicit(System.String)":
                case $"{XNs} {XNs}::Get(System.String)":
                case $"{XNs} {XNs}::get_Xml()":
                case $"{XName} {XNs}::op_Addition({XNs},System.String)":
                    signatures.Add(m.FullName);
                    break;
                default: continue;
            }
            CheckXmlStores(m, seen);
        }
    }

    // A parsed tree and its iterators must not come from a shared instance.
    static bool AllowedTreeStatic(MethodDefinition m, Op op) =>
        (m.DeclaringType.DeclaringType ?? m.DeclaringType).Namespace != LinqXml ||
        op.Operand is FieldDefinition { DeclaringType.FullName: XNs, Name: "s_lock" or "s_namespaces" } or
            FieldDefinition { DeclaringType.FullName: LinqXml + ".XObjectChangeEventArgs",
                Name: "Value" or "Add" or "Remove" or "Name" };

    // XNamespace intentionally keeps copies of distinct names for the
    // program lifetime. The only static assignment is the new dictionary
    // inside Lasting. The keys must be the copies owned by the new names.
    static bool NamespaceTableInit(MethodDefinition m, Op op) =>
        m.FullName == $"{XNs} {XNs}::Get(System.String,System.Int32,System.Int32)" &&
        op.Operand is FieldDefinition { Name: "s_namespaces", DeclaringType.FullName: XNs } field &&
        op.Previous is { OpCode.Code: Code.Newobj, Operand: MethodReference ctor } &&
        ctor.DeclaringType.FullName == field.FieldType.FullName && Takes(ctor);

    static void VerifyCachedNames(ModuleDefinition module)
    {
        foreach (string name in new[] { "Get", "GetName" })
        {
            var method = module.GetType(XNs).Methods.Single(m =>
                m.Name == name && Takes(m, "System.String", "System.Int32", "System.Int32"));
            var ops = method.Body.Instructions;
            var scope = ops.SingleOrDefault(i => i.Operand is MethodReference
                { FullName: "System.Runtime.ObjectAllocator/LastingScope System.Runtime.ObjectAllocator::Lasting()" });
            var copy = ops.SingleOrDefault(i => i.OpCode.Code == Code.Newobj &&
                i.Operand is MethodReference { FullName: $"System.Void System.String::.ctor({CharSpanName})" });
            var set = ops.SingleOrDefault(i => i.Operand is MethodReference { Name: "set_Item" });
            var ctor = ops.SingleOrDefault(i => i.OpCode.Code == Code.Newobj &&
                i.Operand is MethodDefinition c && c.DeclaringType == method.ReturnType);
            // Only string literals (the built-in namespaces) may bypass
            // the copy on the way into the constructor.
            bool CopiedOrLiteral(Op producer) => producer == copy ||
                method.IsStatic && producer.OpCode.Code == Code.Ldstr;
            if (scope == null || copy == null || set == null || ctor == null ||
                !CopiedOrLiteral(ctor.Previous) ||
                ops.Any(i => i.Operand == ctor && (i.OpCode.Code is not (Code.Br or Code.Br_S) ||
                    !CopiedOrLiteral(i.Previous))) ||
                (copy.Next != ctor && copy.Next.Operand != ctor) ||
                Local(ctor.Next) < 0 || Local(ctor.Next) != Local(set.Previous) ||
                Local(ctor.Next) != Local(set.Previous.Previous.Previous) ||
                set.Previous.Previous.Operand is not MethodDefinition getter ||
                getter.FullName != (method.IsStatic ? $"System.String {XNs}::get_NamespaceName()" :
                    $"System.String {XName}::get_LocalName()") ||
                !method.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally &&
                    h.TryStart == scope.Next.Next && Within(copy, h.TryStart, h.TryEnd) &&
                    Within(ctor, h.TryStart, h.TryEnd) && Within(set, h.TryStart, h.TryEnd) &&
                    ops.Where(i => i.OpCode.Code == Code.Stsfld).All(i => Within(i, h.TryStart, h.TryEnd))))
                throw new ToolFailure("temporary-contracts",
                    $"ZERO035: A temporary XML name may be saved in the permanent cache by {method.FullName}.");
        }
    }
}
