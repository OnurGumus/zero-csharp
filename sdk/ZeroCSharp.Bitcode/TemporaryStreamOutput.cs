using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string StreamWriterType = "System.IO.StreamWriter";
    const string TextWriterType = "System.IO.TextWriter";
    const string TextDispose = "System.Void System.IO.TextWriter::Dispose()";
    const string CopyStream = "System.Void System.IO.Stream::CopyTo(System.IO.Stream)";
    const string ReadMinimum = $"System.Int32 System.IO.Stream::ReadAtLeast({WriteBytes},System.Int32,System.Boolean)";
    const string CopyChunks = "System.Void System.IO.Stream::CopyTo(System.IO.Stream,System.Int32)";

    // The only encoding constants tracked by the application pass are
    // null (the default) and Encoding.UTF8. A caller's Encoding can run
    // arbitrary code in GetBytes, even when both streams are local.
    static bool StreamWriterCreation(MethodReference ctor, Value[] args) =>
        ctor.DeclaringType.FullName == StreamWriterType &&
        (Takes(ctor, StreamType) ||
         Takes(ctor, StreamType, "System.Text.Encoding", "System.Int32", "System.Boolean") &&
            args[2].Receiver == TemporaryReceiver.Constant) && args[1].Is(TemporaryReceiver.Stream);

    static bool StreamWriterOperation(MethodReference call, Code code, HashSet<string> contracts)
    {
        if (FromCore(call.DeclaringType) && call.FullName == "System.Void System.IDisposable::Dispose()")
            return contracts.Contains(TextDispose);
        if (call.DeclaringType.Scope.Name != "BflatLib" ||
            call.DeclaringType.FullName is not (StreamWriterType or TextWriterType) ||
            call.ReturnType.MetadataType != MetadataType.Void) return false;
        if (call.FullName is TextDispose or "System.Void System.IO.TextWriter::Close()") return contracts.Contains(call.FullName);
        if (call.Name == "WriteLine" && Takes(call, "System.String"))
            return contracts.Contains(call.FullName);
        // A nonvirtual call to TextWriter.Write would bypass the override.
        if (call.DeclaringType.FullName == TextWriterType && code != Code.Callvirt) return false;
        return (call.Name == "Write" && Takes(call, "System.String") || call.Name == "Flush" && Takes(call)) &&
            contracts.Contains(call.FullName.Replace(TextWriterType + "::", StreamWriterType + "::"));
    }

    // Check the actual bodies behind the two public entry points, including
    // TextWriter's inherited WriteLine and IDisposable implementation. The
    // stream leaves below have the same exact receiver requirement as Read
    // and Write in StreamCall. Neither end of CopyTo may be user-defined.
    static void VerifyStreamOutput(ModuleDefinition module, List<string> signatures)
    {
        var writer = module.GetType(StreamWriterType);
        var text = module.GetType(TextWriterType);
        var stream = module.GetType(StreamType);
        var seen = new HashSet<MethodDefinition>();
        if (writer.BaseType != text || text.BaseType.FullName != "System.Object" ||
            !text.Interfaces.Any(i => FromCore(i.InterfaceType) && i.InterfaceType.FullName == "System.IDisposable") ||
            writer.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            writer.Methods.Any(m => m.Name is "WriteLine" or "get_NewLine" or "Close" || m.Name == "Dispose" && Takes(m)) ||
            writer.Methods.Concat(text.Methods).Any(m => m.HasOverrides) ||
            text.Methods.Single(m => m.FullName == TextDispose) is not
                { IsPublic: true, IsVirtual: true, IsFinal: true })
            throw new ToolFailure("temporary-contracts", "Cannot verify StreamWriter dispatch.");

        // These can also be invoked through a TextWriter reference.
        foreach (string signature in new[] { "Write(System.String)", "Flush()" })
            Visit(Override(text.Methods.Single(m => m.FullName == $"System.Void {TextWriterType}::{signature}")));

        foreach (var name in new[] { "System.IO.FileStream", "System.IO.MemoryStream" })
        {
            var type = module.GetType(name);
            if (type.BaseType != stream || type.Methods.Any(m => m.Name == "CopyTo" ||
                m.Overrides.Any(o => o.Name == "CopyTo")))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {name}.CopyTo dispatch.");
        }
        foreach (var m in stream.Methods.Where(m => m.FullName is CopyStream or CopyChunks or ReadMinimum))
            Verify(m);
        Visit(writer.Methods.Single(m => m.FullName == "System.Void System.IO.StreamWriter::set_AutoFlush(System.Boolean)"));
        foreach (var m in writer.Methods.Where(m => m.IsConstructor && m.IsPublic &&
            (Takes(m, StreamType) || Takes(m, StreamType, "System.Text.Encoding", "System.Int32", "System.Boolean")) ||
            m.FullName is "System.Void System.IO.StreamWriter::Write(System.String)" or
                "System.Void System.IO.StreamWriter::Flush()"))
            Verify(m);
        foreach (var m in text.Methods.Where(m => m.FullName is TextDispose or "System.Void System.IO.TextWriter::Close()" or
            "System.Void System.IO.TextWriter::WriteLine(System.String)"))
            Verify(m);

        void Verify(MethodDefinition m)
        {
            Visit(m);
            signatures.Add(m.FullName);
        }

        MethodDefinition Override(MethodDefinition slot)
        {
            var impl = writer.Methods.SingleOrDefault(x =>
                x.FullName == slot.FullName.Replace(TextWriterType + "::", StreamWriterType + "::"));
            if (!slot.IsVirtual || !slot.IsNewSlot || slot.IsFinal || impl is not { IsVirtual: true, IsNewSlot: false })
                throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {slot.FullName}");
            return impl;
        }

        void Visit(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody || m.Body.HasExceptionHandlers)
                throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Stind_Ref or
                    Code.Stelem_Ref or Code.Calli or Code.Ldftn or Code.Ldvirtftn ||
                    op.Operand is FieldReference { DeclaringType.FullName: not (TextWriterType or StreamWriterType) })
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition target &&
                    (target.DeclaringType == writer || target.DeclaringType == text ||
                     target.FullName is CopyStream or CopyChunks))
                {
                    if (target.DeclaringType == text && target.Name is "Write" or "Dispose" && target.HasParameters)
                    {
                        if (op.OpCode.Code != Code.Callvirt)
                            throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {target.FullName}");
                        Visit(Override(target));
                    }
                    else Visit(target);
                }
                else if (!StreamOutputLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static bool StreamOutputLeaf(MethodReference call)
    {
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName is CharSpanName or "System.Span`1<System.Char>" or ReadBytes or WriteBytes ||
                call.DeclaringType.FullName == "System.Text.Encoding" && call.Name is
                    "get_Default" or "get_Preamble" or "get_CodePage" or "GetByteCount" or "GetBytes" ||
                call.FullName is "System.Void System.Object::.ctor()" or
                    "System.Void System.ArgumentNullException::.ctor(System.String)" or
                    "System.Void System.ArgumentOutOfRangeException::.ctor(System.String)" or
                    "System.Void System.ObjectDisposedException::.ctor(System.String)" or
                    "System.Int32 System.Math::Min(System.Int32,System.Int32)" or
                    "System.Int32 System.Math::Max(System.Int32,System.Int32)" or
                    "System.Boolean System.Char::IsLowSurrogate(System.Char)" or
                    "System.Boolean System.Char::IsHighSurrogate(System.Char)";
        return call is MethodDefinition && call.FullName is
            "System.Void System.IO.EndOfStreamException::.ctor()" or
            "SystemKind FileSystem::get_System()" or
            $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" or
            $"System.Int32 Utf8::Encode({CharSpanName},System.Int32&,{WriteBytes})" or
            "System.Boolean System.IO.Stream::get_CanSeek()" or "System.Int64 System.IO.Stream::get_Position()" or
            $"System.Int32 System.IO.Stream::Read({WriteBytes})" or $"System.Void System.IO.Stream::Write({ReadBytes})" or
            "System.Void System.IO.Stream::Write(System.Byte[],System.Int32,System.Int32)" or
            "System.Void System.IO.Stream::Dispose()" or "System.Void System.IO.Stream::Flush()";
    }
}
