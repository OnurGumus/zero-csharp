using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CompressionPackage = "ZeroCSharp.Compression";
    const string Compression = "System.IO.Compression.";
    const string Archive = Compression + "ZipArchive";
    const string Entry = Archive + "Entry";
    const string EntryList = $"System.Collections.Generic.IReadOnlyList`1<{Entry}>";

    // The package owns its codecs, buffers and archive entries. Its only
    // stream inputs here are exact local streams. Check the dispatch and
    // reject publication outside this graph before recording the binary.
    static void CompressionContracts(string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        if (module.Assembly.Name.Name != CompressionPackage ||
            module.GetType(Archive)?.IsSealed != true || module.GetType(Entry)?.IsSealed != true)
            throw new ToolFailure("temporary-contracts", $"Cannot verify ZIP types in '{file}'.");
        foreach (var name in new[] { "GZipStream", "DeflateStream", "ZLibStream", "ZipArchive/EntryStream" })
        {
            var type = module.GetType(Compression + name);
            if (type?.IsSealed != true || type.BaseType.FullName !=
                (name == "ZipArchive/EntryStream" ? Archive + "/ForwardStream" : Compression + "CompressionStream"))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {name} dispatch.");
        }
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods))
        {
            if (method.IsPInvokeImpl || method.Name == "CopyTo" ||
                method.Overrides.Any(m => m.FullName != "System.Void System.Collections.Generic.IHasCollectionHome::Copied(System.IntPtr)"))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            if (!method.HasBody) continue;
            foreach (var op in method.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Stind_Ref or Code.Stelem_Ref or
                    Code.Calli or Code.Ldftn or Code.Ldvirtftn ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldDefinition { IsInitOnly: true, RVA: > 0 } ||
                    op.Operand is FieldReference field && field.DeclaringType.Scope != module)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is MethodReference call && call.DeclaringType.Scope != module && !CompressionLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName} through {call.FullName}");
            }
        }
        signatures.Add(CompressionPackage + " " + Fingerprint(file));
    }

    static bool CompressionLeaf(MethodReference call)
    {
        var type = call.DeclaringType;
        if (type.Scope.Name == "BflatLib")
            return type.FullName == StreamType && call.Name is ".ctor" or "get_CanRead" or "get_CanWrite" or
                "get_CanSeek" or "get_Length" or "get_Position" or "set_Position" or "ValidateBufferArguments" or
                "Read" or "ReadByte" or "ReadExactly" or "Write" or "WriteByte" or "Dispose" or "Flush" ||
                call.FullName is CopyStream or "System.Void System.IO.FileStream::.ctor(System.String,System.IO.FileMode,System.IO.FileAccess)" ||
                type.FullName == "System.MemoryExtensions" && call.Name == "AsSpan";
        if (!FromCore(type)) return false;
        return type.GetElementType().FullName switch
        {
            "System.ReadOnlySpan`1" or "System.Span`1" or "System.Buffers.Binary.BinaryPrimitives" => true,
            "System.Collections.Generic.CollectionHome" or "System.Collections.Generic.CollectionHome/Scope" => true,
            "System.Collections.Generic.List`1" => call.Name is ".ctor" or "Add" or "get_Count" or "GetEnumerator",
            "System.Collections.Generic.List`1/Enumerator" => call.Name is "MoveNext" or "get_Current",
            "System.Collections.Generic.IReadOnlyList`1" => call.Name == "get_Item",
            "System.Collections.Generic.IReadOnlyCollection`1" => call.Name == "get_Count",
            "System.String" => call.Name is ".ctor" or "Substring" or "LastIndexOf" or "op_Equality" or "IsNullOrEmpty",
            "System.Text.Encoding" => call.Name is "get_UTF8" or "GetString" or "GetBytes",
            "System.Runtime.CompilerServices.RuntimeHelpers" => call.Name == "CreateSpan",
            "System.Math" => call.Name == "Min",
            "System.IDisposable" => call.Name == "Dispose",
            "System.IO.InvalidDataException" => call.Name == ".ctor" && Takes(call, "System.String"),
            "System.ArgumentNullException" => call.Name == "ThrowIfNull",
            "System.Object" or "System.Attribute" or "System.Exception" or "System.IO.IOException" or
            "System.ArgumentException" or "System.ArgumentOutOfRangeException" or "System.InvalidOperationException" or
            "System.NotSupportedException" or "System.ObjectDisposedException" => call.Name == ".ctor",
            _ => false
        };
    }

    static bool CompressionConstructor(MethodReference ctor, Value[] inputs, Lazy<HashSet<string>> contracts) =>
        ctor.DeclaringType.Scope.Name == CompressionPackage &&
        ctor.DeclaringType.FullName is Compression + "GZipStream" or Compression + "DeflateStream" or Compression + "ZLibStream" &&
        (Takes(ctor, StreamType, Compression + "CompressionMode", "System.Boolean") ||
         Takes(ctor, StreamType, Compression + "CompressionLevel", "System.Boolean")) &&
        inputs[1].Is(R.Stream) && contracts.Value.Contains(CompressionPackage);

    static Value? ArchiveCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        // ZipFile creates a new FileStream. Entries and the read-only
        // index belong to that archive. A caller's archive can instead
        // wrap a custom Stream whose virtual methods retain their inputs.
        var type = call.DeclaringType;
        bool local = args.Length > 0 && args[0].Is(R.Zip);
        Value zip = fresh with { Receiver = R.Zip };
        if (local && FromCore(type))
        {
            if (call.FullName is "System.Void System.IDisposable::Dispose()" or
                $"System.Int32 System.Collections.Generic.IReadOnlyCollection`1<{Entry}>::get_Count()")
                return default(Value);
            if (call.FullName == $"!0 {EntryList}::get_Item(System.Int32)") return zip;
        }
        if (type.Scope.Name != CompressionPackage || !contracts.Value.Contains(CompressionPackage)) return null;
        if (call.FullName is $"{Archive} {Compression}ZipFile::Open(System.String,{Archive}Mode)" or
            $"{Archive} {Compression}ZipFile::OpenRead(System.String)") return zip;
        if (!local) return null;
        return call.FullName switch
        {
            $"{Entry} {Archive}::CreateEntry(System.String,{Compression}CompressionLevel)" or
            $"{Entry} {Archive}::GetEntry(System.String)" or $"{EntryList} {Archive}::get_Entries()" or
            $"{Entry} {Compression}ZipFileExtensions::CreateEntryFromFile({Archive},System.String,System.String,{Compression}CompressionLevel)" => zip,
            $"{StreamType} {Entry}::Open()" => fresh with { Receiver = R.Stream },
            $"System.String {Entry}::get_FullName()" => fresh.Read(),
            $"System.Int64 {Entry}::get_Length()" or
            $"System.Void {Compression}ZipFileExtensions::ExtractToFile({Entry},System.String,System.Boolean)" => default(Value),
            _ => null
        };
    }
}
