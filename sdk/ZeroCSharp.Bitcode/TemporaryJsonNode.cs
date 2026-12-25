using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Nodes = "System.Text.Json.Nodes";
    const string JNode = Nodes + ".JsonNode";
    const string JObject = Nodes + ".JsonObject";
    const string JArray = Nodes + ".JsonArray";
    const string JValue = Nodes + ".JsonValue";
    const string NodeOptions = Nodes + ".JsonNodeOptions";
    const string OptionalNodeOptions = $"System.Nullable`1<{NodeOptions}>";
    const string ParseNode = $"{JNode} {JNode}::Parse(System.String,{OptionalNodeOptions},{Options})";
    const string CreateNode = $"{JNode} {JNode}::CreateNode({Element},{OptionalNodeOptions})";
    const string NewObject = $"System.Void {JObject}::.ctor({OptionalNodeOptions})";
    const string NewArray = $"System.Void {JArray}::.ctor({OptionalNodeOptions})";
    const string NewSettings = $"System.Void {SerializerOptions}::.ctor()";
    const string SetIndent = $"System.Void {SerializerOptions}::set_WriteIndented(System.Boolean)";
    const string FormatNode = $"System.String {JNode}::ToJsonString({SerializerOptions})";
    const string AddValue = $"System.Void {JArray}::Add(T)";
    const string ReadValue = $"T {JNode}::GetValue()";

    static bool DefaultNodeOptions(Op op, HashSet<Op> region, HashSet<Op> targets)
    {
        static bool Optional(TypeReference type) =>
            type is GenericInstanceType { GenericArguments: [{ FullName: NodeOptions, Scope.Name: "BflatLib" }] } &&
            FromCore(type) && type.FullName == OptionalNodeOptions;
        return op.Operand is VariableDefinition v && Optional(v.VariableType) &&
            op.Next is { OpCode.Code: Code.Initobj, Operand: TypeReference init } && Optional(init) &&
            region.Contains(op.Next) && !targets.Contains(op.Next);
    }

    static Value? NodeConstructor(MethodReference ctor, Value fresh, Lazy<HashSet<string>> contracts)
    {
        if (ctor.DeclaringType.Scope.Name != "BflatLib") return null;
        var kind = ctor.FullName switch
        {
            NewObject or NewArray => R.JsonNode,
            NewSettings => R.JsonSettings,
            _ => R.Unknown
        };
        return kind != R.Unknown && contracts.Value.Contains(ctor.FullName)
            ? fresh with { Receiver = kind } : null;
    }

    // A node points back to its parent. No operation can introduce an
    // older node, including through Add<T>, a params array or a setter.
    static Value? NodeCall(MethodReference m, Value[] args, Lazy<HashSet<string>> contracts)
    {
        var type = m.DeclaringType;
        if (type.Scope.Name != "BflatLib" || type.FullName is not (JNode or JObject or JArray or JValue or SerializerOptions))
            return null;
        if (m is GenericInstanceMethod generic)
        {
            if (!m.HasThis || !args[0].Is(R.JsonNode) || generic.GenericArguments.Count != 1) return null;
            var argument = generic.GenericArguments[0].MetadataType;
            if (m.FullName == $"System.Void {JArray}::Add<System.String>(!!0)" &&
                argument == MetadataType.String && contracts.Value.Contains(AddValue)) return default(Value);
            if (type.FullName == JNode && m.Name == "GetValue" && !m.HasParameters &&
                argument is MetadataType.Int32 or MetadataType.String && contracts.Value.Contains(ReadValue))
                return args[0].Read(argument == MetadataType.Int32);
            return null;
        }
        if (!contracts.Value.Contains(m.FullName)) return null;
        if (m.FullName == SetIndent) return args[0].Is(R.JsonSettings) ? default(Value) : null;
        Value local = new(TemporaryOrigin.Allocation, m.Name, R.JsonNode);
        if (!m.HasThis && m.Name is "Parse" or "op_Implicit" or "Create") return local;
        var self = args[0];
        if (!self.Is(R.JsonNode)) return null;
        switch (m.Name)
        {
            case "AsArray": case "AsObject": return self;
            case "get_Item": return local;
            case "set_Item": case "Add": case "Insert":
                return TemporaryFlow.CanAttachJson(args[^1].Origin, args[^1].Receiver) ? default(Value) : null;
            case "get_Count": case "Remove": return default(Value);
            case "op_Explicit": return self.Read(m.ReturnType.MetadataType == MetadataType.Int32);
            case "GetPath": return self.Read();
            case "ToJsonString":
                return args[1].Receiver == R.Constant || args[1].Is(R.JsonSettings) ? self.Read() : null;
            default: return null;
        }
    }

    static void VerifyNodes(ModuleDefinition module, List<string> signatures)
    {
        var node = module.GetType(JNode);
        var value = module.GetType(JValue);
        var settings = module.GetType(SerializerOptions);
        if (!settings.IsSealed || value.BaseType != node ||
            module.GetType(NodeOptions).Fields.Any(f => !f.IsStatic && f.FieldType.MetadataType != MetadataType.Boolean))
            throw new ToolFailure("temporary-contracts", "Cannot verify JSON node options.");
        foreach (string type in new[] { JObject, JArray, JValue + "OfElement", JValue + "Primitive" })
        {
            var concrete = module.GetType(type);
            if (!concrete.IsSealed || concrete.BaseType != (type is JObject or JArray ? node : value))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {type} dispatch.");
        }

        // Instance is the only shared object these methods may read.
        // A readonly reference alone does not stop it retaining a key.
        var comparer = module.GetType(Nodes + ".OrdinalIgnoreCaseComparer");
        if (!comparer.IsSealed || comparer.HasGenericParameters ||
            comparer.BaseType.FullName != "System.Object" || !FromCore(comparer.BaseType))
            throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {comparer.FullName}.");
        foreach (var field in comparer.Fields)
            if (!field.IsStatic)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Shared comparer has state in {field.FullName}.");

        // The reader, writer and collection implementations are reviewed
        // leaves. Include lazy expansion of arrays and objects, the parent
        // setters and all virtual conversions and WriteTo implementations.
        var seen = new HashSet<MethodDefinition>();
        foreach (var t in module.Types.Where(t => t.Namespace == Nodes || t == settings))
        foreach (var m in t.Methods)
        {
            if (t != settings || m.FullName is NewSettings or SetIndent || m.Name == "get_WriterOptions")
                CheckNodeStores(m, seen);
            if (m.FullName == CreateNode) CheckNodeResult(m, null);
            if (!m.IsPublic || !m.HasBody) continue;
            switch (m.FullName)
            {
                case ParseNode:
                    CheckNodeResult(m, CreateNode);
                    break;
                case $"{JNode} {JNode}::op_Implicit(System.Int32)":
                case $"{JNode} {JNode}::op_Implicit(System.String)":
                case $"{JNode} {JNode}::op_Implicit(System.Double)":
                    CheckNodeResult(m, $"{JValue} {JValue}::Create({m.Parameters[0].ParameterType.FullName},{OptionalNodeOptions})");
                    break;
                case $"{JValue} {JValue}::Create(System.Int32,{OptionalNodeOptions})":
                case $"{JValue} {JValue}::Create(System.String,{OptionalNodeOptions})":
                case $"{JValue} {JValue}::Create(System.Double,{OptionalNodeOptions})":
                    CheckNodeResult(m, null);
                    break;
                case NewObject: case NewArray: case NewSettings: case SetIndent: case FormatNode:
                case AddValue: case ReadValue:
                case $"{JObject} {JNode}::AsObject()":
                case $"{JArray} {JNode}::AsArray()":
                case $"{JNode} {JNode}::get_Item(System.String)":
                case $"{JNode} {JNode}::get_Item(System.Int32)":
                case $"System.Void {JNode}::set_Item(System.String,{JNode})":
                case $"System.Void {JNode}::set_Item(System.Int32,{JNode})":
                case $"System.String {JNode}::GetPath()":
                case $"System.Int32 {JNode}::op_Explicit({JNode})":
                case $"System.String {JNode}::op_Explicit({JNode})":
                case $"System.Boolean {JObject}::Remove(System.String)":
                case $"System.Int32 {JArray}::get_Count()":
                case $"System.Void {JArray}::Add({JNode})":
                case $"System.Void {JArray}::Insert(System.Int32,{JNode})":
                    break;
                default: continue;
            }
            signatures.Add(m.FullName);
        }
    }

    static void CheckNodeResult(MethodDefinition m, string? factory)
    {
        var ops = m.Body.Instructions;
        var returns = ops.Where(i => i.OpCode.Code == Code.Ret).ToArray();
        bool Local(Op producer) => factory != null
            ? producer.OpCode.Code == Code.Call && producer.Operand is MethodDefinition call && call.FullName == factory
            : producer.OpCode.Code == Code.Ldnull ||
              producer.OpCode.Code == Code.Newobj && producer.Operand is MethodDefinition ctor &&
              ctor.DeclaringType.FullName is JObject or JArray or JValue + "OfElement" or JValue + "Primitive";
        if (returns.Length == 0 || returns.Any(ret => !Local(ret.Previous) ||
            ops.Any(i => i.Operand == ret || i.Operand is Op[] targets && targets.Contains(ret))))
            throw new ToolFailure("temporary-contracts", $"Cannot verify local result of {m.FullName}.");
    }

    static void CheckNodeStores(MethodDefinition m, HashSet<MethodDefinition> seen)
    {
        if (!m.HasBody || m.IsConstructor && m.IsStatic || !seen.Add(m)) return;
        foreach (var op in m.Body.Instructions)
        {
            if (op.OpCode.Code is Code.Stsfld or Code.Ldsflda ||
                op.OpCode.Code == Code.Ldsfld && (op.Operand is not FieldDefinition
                    { DeclaringType.FullName: Nodes + ".OrdinalIgnoreCaseComparer", Name: "Instance",
                      IsStatic: true, IsInitOnly: true } field || field.FieldType != field.DeclaringType))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
            if (op.Operand is MethodReference call && call.GetElementMethod() is MethodDefinition callee &&
                (callee.DeclaringType.Namespace == Nodes || callee.DeclaringType.DeclaringType?.Namespace == Nodes ||
                 callee.DeclaringType.FullName == SerializerOptions))
                CheckNodeStores(callee, seen);
        }
    }
}
