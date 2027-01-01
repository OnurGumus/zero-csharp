using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string ConsoleReadLine = "System.String System.Console::ReadLine()";
    const string ConsoleReadChar = "System.Int32 System.Console::Read()";

    static bool ConsoleInput(MethodReference m) => m.FullName is ConsoleReadLine or ConsoleReadChar;

    static Value? ConsoleRead(MethodReference call, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (call.HasThis || call.DeclaringType.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            !ConsoleInput(call) || !contracts.Value.Contains(call.FullName)) return null;
        // The line is a new string in the scope. A character is a number.
        return call.FullName == ConsoleReadLine ? fresh.Read() : default(Value);
    }

    // The input and output buffers are static storage of a fixed size (the
    // output's of a thread, native memory: OutThreadsLeaf), and
    // what is kept between two reads is numbers. The line and its builder
    // are the only objects, so nothing made in the scope outlives it.
    // read() waits with the whole thread: no other fiber runs meanwhile.
    static void VerifyConsoleInput(ModuleDefinition module, List<string> signatures)
    {
        var console = module.GetType("System.Console");
        var seen = new HashSet<MethodDefinition>();
        foreach (string signature in new[] { ConsoleReadLine, ConsoleReadChar })
        {
            var entry = console.Methods.SingleOrDefault(m => m.FullName == signature);
            if (entry is not { IsPublic: true, IsStatic: true })
                throw new ToolFailure("temporary-contracts", $"Cannot find {signature}");
            Visit(entry);
            signatures.Add(signature);
        }

        void Visit(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody || m.Body.HasExceptionHandlers || m.HasGenericParameters)
                throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            // The first use would run it, and could allocate in the scope.
            if (m.DeclaringType.Methods.Any(other => other is { IsConstructor: true, IsStatic: true }))
                throw new ToolFailure("temporary-contracts", $"Cannot verify the static constructor of {m.DeclaringType.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Ldftn or Code.Ldvirtftn or Code.Calli or Code.Newarr or Code.Box or
                        Code.Stind_Ref or Code.Stelem_Ref or Code.Stelem_Any or Code.Stfld or
                        Code.Stobj or Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code is Code.Ldsfld or Code.Stsfld && !CollectionScalar(((FieldReference)op.Operand).FieldType) ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldDefinition { FieldType.FullName: "In/Buffer" or "Out/Buffer" })
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");

                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition { IsStatic: true, IsPInvokeImpl: false } target &&
                    target.DeclaringType.FullName is "In" or "Out")
                    Visit(target);
                else if (!ConsoleLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static bool ConsoleLeaf(MethodReference call) => call is MethodDefinition
        ? call.FullName is "System.IntPtr In::read(System.Int32,System.Byte*,System.UIntPtr)" or
            "System.IntPtr Out::write(System.Int32,System.Byte*,System.UIntPtr)"
        : FromCore(call.DeclaringType) && call.FullName is
            "System.Void System.Text.StringBuilder::.ctor()" or
            "System.Text.StringBuilder System.Text.StringBuilder::Append(System.Char)" or
            "System.String System.Object::ToString()" || OutThreadsLeaf(call);

    // A thread's own output buffer, in native memory (zerocore's
    // OutThreads): these copy bytes into it and write it out.
    static bool OutThreadsLeaf(MethodReference call) => FromCore(call.DeclaringType) && call.FullName is
        "System.Boolean System.Runtime.OutThreads::get_Any()" or
        "System.Void System.Runtime.OutThreads::Put(System.Byte)" or
        "System.Void System.Runtime.OutThreads::Flush()";
}
