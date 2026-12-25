using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string StreamType = "System.IO.Stream";
    const string ReaderType = "System.IO.StreamReader";
    const string ReaderDispose = "System.Void System.IO.TextReader::Dispose()";
    const string ReaderDisposeSlot = "System.Void System.IO.TextReader::Dispose(System.Boolean)";
    const string ReaderDisposeOverride = "System.Void System.IO.StreamReader::Dispose(System.Boolean)";
    const string StreamReadArray = $"System.Int32 {StreamType}::Read(System.Byte[],System.Int32,System.Int32)";
    const string StreamWriteArray = $"System.Void {StreamType}::Write(System.Byte[],System.Int32,System.Int32)";
    const string ReadBytes = "System.ReadOnlySpan`1<System.Byte>";
    const string WriteBytes = "System.Span`1<System.Byte>";

    const string TryOpenStream = "System.Boolean System.IO.FileStream::TryOpen(System.String,System.IO.FileMode,System.IO.FileAccess,System.IO.FileStream&,FileError&,System.Int32)";
    const string OpenStreamCtor = "System.Void System.IO.FileStream::.ctor(System.String,System.IO.FileMode,System.IO.FileAccess,System.Int32,FileError&)";

    // The wrapper stores only null or the new FileStream into the out slot.
    // Its private constructor is the same leaf as the public constructors.
    static void VerifyTryOpen(ModuleDefinition module, List<string> signatures)
    {
        var method = module.GetType("System.IO.FileStream").Methods.Single(m => m.FullName == TryOpenStream);
        var il = method.Body.Instructions;
        if (!method.IsStatic || method.Body.HasExceptionHandlers ||
            !il.Select(i => i.OpCode.Code).SequenceEqual(new[] {
                Code.Ldarg_0, Code.Ldarg_1, Code.Ldarg_2, Code.Ldarg_S, Code.Ldarg_S, Code.Newobj,
                Code.Stloc_0, Code.Ldarg_3, Code.Ldarg_S, Code.Ldind_I4, Code.Brfalse_S, Code.Ldnull,
                Code.Br_S, Code.Ldloc_0, Code.Stind_Ref, Code.Ldarg_3, Code.Ldind_Ref, Code.Ldnull,
                Code.Cgt_Un, Code.Ret }) ||
            il[3].Operand != method.Parameters[5] || il[4].Operand != method.Parameters[4] ||
            il[5].Operand is not MethodDefinition { FullName: OpenStreamCtor } ||
            il[8].Operand != method.Parameters[4] || il[10].Operand != il[13] || il[12].Operand != il[14])
            throw new ToolFailure("temporary-contracts", "Cannot verify FileStream.TryOpen.");
        signatures.Add(TryOpenStream);
    }

    // Consume both out locals and a literal buffer size together. No jump
    // may enter the sequence with a different address on the stack.
    static bool StreamOutputs(Op op, HashSet<Op> region, HashSet<Op> targets)
    {
        static bool Address(Op i, string type) => i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            i.Operand is VariableDefinition { VariableType: var t } && t.FullName == type && t.Scope.Name == "BflatLib";
        bool Direct(Op i) => region.Contains(i) && !targets.Contains(i);
        return region.Contains(op) && Address(op, "System.IO.FileStream") &&
            Direct(op.Next) && Address(op.Next, "FileError") &&
            Direct(op.Next.Next) && op.Next.Next.OpCode.Code is >= Code.Ldc_I4_0 and <= Code.Ldc_I4 &&
            Direct(op.Next.Next.Next) && op.Next.Next.Next is { OpCode.Code: Code.Call,
                Operand: MethodReference { HasThis: false, FullName: TryOpenStream,
                    DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" } } };
    }

    // Consume the complete lowering of u8 and stackalloc byte[n]. Never
    // admit a free-standing field address or pointer into the analysis.
    static bool ByteSpanLiteral(Op op, HashSet<Op> region, HashSet<Op> targets, out Op after)
    {
        after = op;
        bool literal = op.OpCode.Code == Code.Ldsflda;
        if (literal && op.Operand is not FieldDefinition { IsStatic: true, IsInitOnly: true, RVA: > 0 } ||
            op.Next is not { OpCode.Code: >= Code.Ldc_I4_0 and <= Code.Ldc_I4, Next: { } make } ||
            !region.Contains(make) || targets.Contains(op.Next) || targets.Contains(make) ||
            make.OpCode.Code != Code.Newobj || make.Operand is not MethodReference ctor ||
            ctor.Name != ".ctor" || !FromCore(ctor.DeclaringType) ||
            ctor.DeclaringType.FullName != (literal ? ReadBytes : WriteBytes) ||
            !Takes(ctor, "System.Void*", "System.Int32")) return false;
        after = make.Next;
        return true;
    }

    static bool ByteArrayData(Op op, HashSet<Op> region, HashSet<Op> targets) =>
        op.Operand is FieldDefinition { IsStatic: true, RVA: > 0 } &&
        op.Previous is { OpCode.Code: Code.Dup, Previous: { OpCode.Code: Code.Newarr,
            Operand: TypeReference { MetadataType: MetadataType.Byte } } } &&
        region.Contains(op.Previous.Previous) && !targets.Contains(op.Previous) && !targets.Contains(op) &&
        op.Next is { OpCode.Code: Code.Call, Operand: MethodReference method } &&
        region.Contains(op.Next) && !targets.Contains(op.Next) && FromCore(method.DeclaringType) &&
        method.FullName == "System.Void System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray(System.Array,System.RuntimeFieldHandle)";

    static bool ByteArraySpan(MethodReference ctor) =>
        ctor.Name == ".ctor" && FromCore(ctor.DeclaringType) && ctor.DeclaringType.FullName is ReadBytes or WriteBytes &&
        Takes(ctor, "!0[]");

    // A reader may call a virtual Read with its *own* temporary buffer.
    // Accept only streams of known implementations allocated here. Never
    // credit a derived class, an argument, or a value read from a field.
    static Value? StreamConstructor(MethodReference ctor, Value[] inputs, Lazy<HashSet<string>>? contracts)
    {
        bool library = contracts == null;
        if (library && FromCore(ctor.DeclaringType))
        {
            if (ctor.FullName == "System.Void System.String::.ctor(System.Char[],System.Int32,System.Int32)") return inputs[0];
            if (ctor.DeclaringType.FullName is CharSpanName or ReadBytes && Takes(ctor, "!0[]", "System.Int32", "System.Int32"))
                return inputs[1].Read();
        }
        if (library ? ctor is not MethodDefinition : ctor.DeclaringType.Scope.Name != "BflatLib") return null;
        if (contracts != null && ctor.DeclaringType.FullName is "System.IO.FileStream" or "System.IO.MemoryStream" &&
            contracts.Value.Count == 0) return null;
        // Audited leaves. These constructors retain the path or byte array
        // only in the new stream. MemoryStream growth uses its own home.
        if (ctor.DeclaringType.FullName == "System.IO.FileStream" &&
            (Takes(ctor, "System.String", "System.IO.FileMode") ||
             Takes(ctor, "System.String", "System.IO.FileMode", "System.IO.FileAccess") ||
             Takes(ctor, "System.String", "System.IO.FileMode", "System.IO.FileAccess", "System.IO.FileShare") ||
             Takes(ctor, "System.String", "System.IO.FileMode", "System.IO.FileAccess", "System.IO.FileShare", "System.Int32")) ||
            ctor.DeclaringType.FullName == "System.IO.MemoryStream" &&
            (Takes(ctor) || Takes(ctor, "System.Int32") || Takes(ctor, "System.Byte[]") ||
             Takes(ctor, "System.Byte[]", "System.Boolean")))
            return inputs[0] with { Receiver = TemporaryReceiver.Stream };
        if (contracts != null && StreamWriterCreation(ctor, inputs) && contracts.Value.Contains(ctor.FullName))
            return inputs[0] with { Receiver = TemporaryReceiver.StreamWriter };
        if (contracts != null && ctor.DeclaringType.FullName == ReaderType &&
            inputs.Length >= 2 && (inputs[1].Is(TemporaryReceiver.Stream) || inputs[1].Is(TemporaryReceiver.Tls)) &&
            contracts.Value.Contains(ctor.FullName))
            return inputs[0] with { Receiver = TemporaryReceiver.StreamReader };
        return null;
    }

    static Value? StreamCall(MethodReference call, Value[] inputs, MethodDefinition method, Op op,
        Lazy<HashSet<string>> contracts)
    {
        Value nothing = default;
        var type = call.DeclaringType;
        if (!call.HasThis)
        {
            if (type.Scope.Name == "BflatLib" && call.ReturnType.FullName == "System.IO.FileStream" &&
                contracts.Value.Contains(call.FullName))
                return new Value(TemporaryOrigin.Allocation, $"{call.Name} at {method.Name} IL_{op.Offset:x4}", TemporaryReceiver.Stream);
            return null;
        }
        if (inputs[0].Is(TemporaryReceiver.StreamWriter))
            return StreamWriterOperation(call, op.OpCode.Code, contracts.Value) ? nothing : null;
        bool stream = inputs[0].Is(TemporaryReceiver.Stream);
        bool reader = inputs[0].Is(TemporaryReceiver.StreamReader);
        if (!stream && !reader) return null;
        if (reader && call.Name == "Dispose" && Takes(call) &&
            (!contracts.Value.Contains(ReaderDispose) || !contracts.Value.Contains(ReaderDisposeOverride)))
            return null;
        if (FromCore(type) && call.FullName == "System.Void System.IDisposable::Dispose()") return nothing;
        if (type.Scope.Name != "BflatLib") return null;
        if (reader && type.FullName is ReaderType or "System.IO.TextReader" && Takes(call))
        {
            if (call.Name == "Dispose") return nothing;
            // A nonvirtual call to the base method bypasses the override.
            if ((type.FullName == ReaderType || op.OpCode.Code == Code.Callvirt) &&
                call.ReturnType.MetadataType == MetadataType.String &&
                contracts.Value.Contains($"System.String {ReaderType}::{call.Name}()"))
                return inputs[0].Read();
        }
        if (stream && call.FullName is CopyStream or CopyChunks &&
            inputs[1].Is(TemporaryReceiver.Stream) && contracts.Value.Contains(call.FullName))
            return nothing;
        if (stream && call.FullName == ReadMinimum && contracts.Value.Contains(ReadMinimum)) return nothing;
        // These checked streams copy synchronously.
        if (stream && type.FullName is StreamType or "System.IO.FileStream" or "System.IO.MemoryStream")
        {
            bool safe = call.Name switch
            {
                "Dispose" or "Flush" or "get_Length" or "get_Position" or "ReadByte" => Takes(call),
                "WriteByte" => Takes(call, "System.Byte"),
                "set_Position" => Takes(call, "System.Int64"),
                "Seek" => Takes(call, "System.Int64", "System.IO.SeekOrigin"),
                "Read" or "ReadExactly" => Takes(call, WriteBytes) ||
                    Takes(call, "System.Byte[]", "System.Int32", "System.Int32"),
                "Write" => Takes(call, ReadBytes) || Takes(call, "System.Byte[]", "System.Int32", "System.Int32"),
                _ => false
            };
            if (safe && (call.ReturnType.MetadataType == MetadataType.Void || CollectionScalar(call.ReturnType)))
                return nothing;
        }
        return null;
    }
}
