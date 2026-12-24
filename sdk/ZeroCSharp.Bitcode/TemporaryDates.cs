using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // All five are core value types with no references. Their text is
    // temporary, but values computed from their numeric parts can leave.
    static bool DateValue(TypeReference type) => FromCore(type) && type.FullName is
        "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan";

    // Keep constructors with a Calendar and any callback-taking overloads
    // out of the scalar cases.
    static bool DateOperation(MethodReference call) =>
        DateValue(call.DeclaringType) &&
        (call.HasThis ? call.Name == ".ctor" :
            call.Name is "FromHours" or "FromMinutes" or "FromMilliseconds" or "FromUnixTimeSeconds" or
                "op_Equality" or "op_Subtraction" or "op_Multiply") &&
        call.Parameters.All(p => CollectionScalar(p.ParameterType) || DateValue(p.ParameterType) ||
            FromCore(p.ParameterType) && p.ParameterType.FullName == "System.DateTimeKind") &&
        (call.ReturnType.MetadataType == MetadataType.Void || CollectionScalar(call.ReturnType) || DateValue(call.ReturnType));

    // Consume a date address only together with its exact, straight-line
    // use. In particular no byref becomes an ordinary scalar on the stack.
    static Op? DateRead(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        var type = address.Operand switch
        {
            VariableDefinition v => v.VariableType,
            ParameterDefinition p => p.ParameterType,
            _ => null
        };
        bool Direct(Op i) => region.Contains(i) && !targets.Contains(i);
        var arg = address.Next;
        // F# reads the parts of a CalendarTime through its address.
        if (type is { FullName: "CalendarTime", Scope.Name: "BflatLib" } && Direct(arg) &&
            arg.OpCode.Code == Code.Ldfld && arg.Operand is FieldReference
                { DeclaringType: { FullName: "CalendarTime", Scope.Name: "BflatLib" },
                  FieldType.MetadataType: MetadataType.Int32 }) return arg;
        if (type == null || !DateValue(type)) return null;

        bool Load(Op i) => Direct(i) && i.OpCode.Code is >= Code.Ldc_I4_M1 and <= Code.Ldc_R8 or
            >= Code.Ldarg_0 and <= Code.Ldloc_3 or Code.Ldarg or Code.Ldarg_S or Code.Ldloc or Code.Ldloc_S;
        MethodReference? Instance(Op i) =>
            Direct(i) && i.OpCode.Code == Code.Call && i.Operand is MethodReference { HasThis: true } m &&
            FromCore(m.DeclaringType) && m.DeclaringType.FullName == type.FullName ? m : null;

        if (Instance(arg) is { HasParameters: false, Name:
            "get_Year" or "get_Month" or "get_Day" or "get_Hour" or "get_Minute" or "get_Second" or
            "get_DayOfWeek" or "get_DayOfYear" or "get_Kind" or "get_DayNumber" or "get_Days" or
            "ToUniversalTime" or "ToUnixTimeSeconds" }) return arg;
        if (!Load(arg)) return null;

        var next = arg.Next;
        if (Instance(next)?.FullName is
            "System.DateTime System.DateTime::AddDays(System.Double)" or
            "System.DateTime System.DateTime::AddMonths(System.Int32)") return next;
        if (Load(next) && Instance(next.Next)?.FullName == "System.Boolean System.TimeOnly::IsBetween(System.TimeOnly,System.TimeOnly)")
            return next.Next;

        // ToOffset and Add may take a freshly calculated duration.
        if (Direct(next) && next.OpCode.Code == Code.Call && next.Operand is MethodReference
            { HasThis: false, FullName: "System.TimeSpan System.TimeSpan::FromHours(System.Int32)" } hours &&
            FromCore(hours.DeclaringType)) next = next.Next;
        if (Instance(next)?.FullName == "System.DateTimeOffset System.DateTimeOffset::ToOffset(System.TimeSpan)") return next;
        if (Direct(next) && next.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            next.Operand is VariableDefinition { VariableType.MetadataType: MetadataType.Int32 } &&
            Instance(next.Next)?.FullName == "System.TimeOnly System.TimeOnly::Add(System.TimeSpan,System.Int32&)") return next.Next;
        return null;
    }
}
