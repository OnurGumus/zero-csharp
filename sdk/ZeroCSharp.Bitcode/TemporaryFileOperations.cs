using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string NewFileInfo = "System.Void FileInfo::.ctor(System.String)";

    const string FileExists = $"System.Boolean File::Exists({CharSpanName})";

    const string ReadFileBytes = "System.Byte[] File::ReadAllBytes(System.String)";
    const string ReadCheckedBytes = $"System.Int32 File::ReadChecked(File,{WriteBytes})";

    static bool FileOperation(MethodReference m) => m.FullName is ReadFileBytes or
        "System.Void File::Copy(System.String,System.String)" or
        "System.Void File::Copy(System.String,System.String,System.Boolean)" or
        "System.Void File::Move(System.String,System.String)" or
        "System.Void File::Move(System.String,System.String,System.Boolean)" or
        "System.Void File::Delete(System.String)" or FileExists;

    static bool FileProperty(MethodReference m) => m.FullName is
        "System.String FileSystemInfo::get_Name()" or
        "System.String FileSystemInfo::get_FullName()" or
        "System.Boolean FileSystemInfo::get_Exists()" or
        "System.Void FileSystemInfo::Refresh()" or
        "System.DateTime FileSystemInfo::get_LastWriteTimeUtc()" or
        "System.Int64 FileInfo::get_Length()";

    static Value? FileCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (call.DeclaringType.Scope.Name != "BflatLib") return null;
        if (!call.HasThis && FileOperation(call) && contracts.Value.Contains(call.FullName))
            return call.FullName == ReadFileBytes ? fresh : default(Value);
        if (!call.HasThis || !args[0].Is(TemporaryReceiver.FileInfo) ||
            !FileProperty(call) || !contracts.Value.Contains(call.FullName)) return null;
        // Both strings belong to the local descriptor. The timestamp and
        // the other scalar results contain no references.
        return call.ReturnType.MetadataType == MetadataType.String ? args[0].Read() : default(Value);
    }

    // Follow the string overloads through path validation, cached metadata
    // and error creation. The synchronous span operations borrow their paths.
    static void VerifyFileOperations(ModuleDefinition module, List<string> signatures)
    {
        var file = module.GetType("File");
        var info = module.GetType("FileInfo");
        var common = module.GetType("FileSystemInfo");
        if (!info.IsSealed || info.BaseType != common || info.Methods.Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", "Cannot verify FileInfo dispatch.");

        var seen = new HashSet<MethodDefinition>();
        foreach (var m in file.Methods.Concat(info.Methods).Concat(common.Methods))
        {
            if (!m.IsPublic || !(m.FullName == NewFileInfo || FileOperation(m) || FileProperty(m))) continue;
            if (m.IsStatic != FileOperation(m) || m.IsVirtual)
                throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {m.FullName}");
            Visit(m);
            signatures.Add(m.FullName);
        }

        void Visit(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldftn or Code.Ldvirtftn or
                        Code.Calli or Code.Stind_Ref or Code.Stelem_Ref or Code.Stobj or Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldReference
                        { FullName: "System.DateTime System.DateTime::UnixEpoch" } ||
                    op.OpCode.Code == Code.Stfld && op.Operand is FieldReference field &&
                        !(m.IsConstructor && field.DeclaringType == m.DeclaringType ||
                          m.DeclaringType == common && field.DeclaringType == common &&
                          field.Name is "_error" or "_loaded"))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");

                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition target && (target.DeclaringType == info ||
                    target.DeclaringType == common || target.FullName is FileExists or ReadCheckedBytes || target.DeclaringType == file &&
                    target.Parameters.Any(p => p.ParameterType.MetadataType == MetadataType.String) ||
                    target.FullName is "System.Void System.IO.FileNotFoundException::.ctor(System.String,System.String)" or
                        "System.String Path::GetFullPath(System.String)"))
                {
                    if (target.IsVirtual)
                        throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {target.FullName}");
                    Visit(target);
                }
                else if (!FileLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static bool FileLeaf(MethodReference call)
    {
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName switch
            {
                ReadBytes or WriteBytes => call.Name is ".ctor" or "get_Length" or "get_Item" or "Slice" or "ToArray" or "op_Implicit",
                "System.Object" or "System.IO.IOException" or "System.IO.DirectoryNotFoundException" or
                    "System.IO.PathTooLongException" or "System.UnauthorizedAccessException" or
                    "System.Span`1<System.Char>" => call.Name == ".ctor",
                "System.ArgumentNullException" => call.Name == "ThrowIfNull",
                "System.ArgumentException" => call.Name is ".ctor" or "ThrowIfNullOrEmpty",
                "System.String" => call.Name is ".ctor" or "Concat" or "get_Length" or "get_Chars",
                CharSpanName => call.Name is "get_Length" or "get_Item" or "Slice" or "get_IsEmpty",
                "System.DateTime" => call.Name is "AddTicks" or "FromFileTimeUtc",
                _ => false
            };

        if (call is GenericInstanceMethod { ElementMethod: MethodDefinition } && call.FullName is
            "System.Span`1<T> System.MemoryExtensions::AsSpan<System.Byte>(T[])" or
            "System.Span`1<T> System.MemoryExtensions::AsSpan<System.Byte>(T[],System.Int32)") return true;
        return call is MethodDefinition && call.FullName is
            $"File File::Open({CharSpanName},System.Char,System.Boolean,FileError&,System.Boolean)" or
            "System.Boolean File::get_IsOpen()" or "System.Int64 File::get_Length()" or
            $"System.Int32 File::Read({WriteBytes})" or "System.Void File::Close()" or
            "System.Void FileSystem::ClearError()" or "System.Boolean FileSystem::get_ErrorSet()" or
            "System.Void System.IO.EndOfStreamException::.ctor()" or
            "System.Void File::TooLong(File)" or "System.Void HeldRoom::Free()" or
            $"{WriteBytes} HeldRoom::Bytes(System.Int32)" or $"{WriteBytes} HeldRoom::Grow({ReadBytes},System.Int32)" or
            "System.Boolean File::get_FullPaths()" or "System.Int32 File::get_FullRoom()" or
            "System.Void File::FreePath(HeldRoom&)" or "System.Exception Catch::NoMemory()" or
            $"FileError File::DeleteFull({CharSpanName})" or
            $"System.Int32 FileSystem::PathRoom({CharSpanName},System.Int32)" or
            $"System.Boolean File::ToCPath({CharSpanName},{WriteBytes})" or
            $"System.IntPtr File::OpenC({WriteBytes},System.Char,System.Boolean,System.Boolean)" or
            "System.Void File::CloseHandle(System.IntPtr)" or
            $"FileError File::Copy({CharSpanName},{CharSpanName},System.Boolean)" or
            $"FileError File::Move({CharSpanName},{CharSpanName},System.Boolean)" or
            $"System.Boolean Directory::Exists({CharSpanName})" or
            "SystemKind FileSystem::get_System()" or "System.Boolean FileSystem::get_HasCalls()" or
            "System.Boolean FileSystem/Status::get_IsDirectory()" or
            $"FileError FileSystem::EntryStatus({CharSpanName},FileSystem/Status&)" or
            "System.Boolean Path::IsSeparator(System.Char)" or
            $"System.String Path::GetFullPath({CharSpanName})" or
            $"{CharSpanName} Path::FullPath({CharSpanName},System.Span`1<System.Char>,HeldRoom&)" or
            $"{CharSpanName} Path::GetFileName({CharSpanName})" or
            $"{CharSpanName} Path::GetDirectoryName({CharSpanName})" or
            $"{CharSpanName} Path::GetPathRoot({CharSpanName})" or
            $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" or
            $"System.Int32 System.MemoryExtensions::IndexOf({CharSpanName},System.Char)" or
            $"System.Boolean System.MemoryExtensions::SequenceEqual({CharSpanName},{CharSpanName})";
    }
}
