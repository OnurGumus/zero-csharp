using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Child = "System.Diagnostics.Process";
    const string StartInfo = Child + "StartInfo";
    const string ChildEnvironment = Child + "Environment";
    const string ChildResult = Child + "TextOutput";
    const string ChildStatus = Child + "ExitStatus";
    const string ChildLine = Child + "OutputLine";
    const string PipeEnd = "Microsoft.Win32.SafeHandles.SafeFileHandle";
    const string ChildHandle = "Microsoft.Win32.SafeHandles.SafeProcessHandle";
    const string ProcessTimeout = "System.Nullable`1<System.TimeSpan>";
    const string ProcessArgs = "System.Collections.Generic.IEnumerable`1<System.String>";
    const string ProcessLines = $"System.Collections.Generic.IEnumerable`1<{ChildLine}>";
    const string ProcessCursor = $"System.Collections.Generic.IEnumerator`1<{ChildLine}>";
    const string MakePipe = $"System.Void {PipeEnd}::CreateAnonymousPipe({PipeEnd}&,{PipeEnd}&,System.Boolean,System.Boolean)";

    static bool ProcessEntry(MethodReference m) => m.FullName is
        $"System.Void {StartInfo}::.ctor(System.String,{ProcessArgs})" or
        $"System.Void {StartInfo}::set_RedirectStandardInput(System.Boolean)" or
        $"System.Void {StartInfo}::set_RedirectStandardOutput(System.Boolean)" or
        $"System.Void {StartInfo}::set_RedirectStandardError(System.Boolean)" or
        $"System.Void {StartInfo}::set_StandardInputHandle({PipeEnd})" or
        $"System.Void {StartInfo}::set_StandardOutputHandle({PipeEnd})" or
        $"System.Void {StartInfo}::set_WorkingDirectory(System.String)" or
        $"{ChildEnvironment} {StartInfo}::get_Environment()" or
        $"System.Void {ChildEnvironment}::set_Item(System.String,System.String)" or
        $"System.Boolean {ChildEnvironment}::Remove(System.String)" or
        $"{Child} {Child}::Start({StartInfo})" or
        $"{ChildStatus} {Child}::Run(System.String,{ProcessArgs},System.Boolean,{ProcessTimeout})" or
        $"{ChildResult} {Child}::RunAndCaptureText(System.String,{ProcessArgs},{ProcessTimeout})" or
        $"{ChildResult} {Child}::RunAndCaptureText({StartInfo},{ProcessTimeout})" or
        $"System.String {ChildResult}::get_StandardOutput()" or
        $"System.String {ChildResult}::get_StandardError()" or
        $"{ChildStatus} {ChildResult}::get_ExitStatus()" or
        $"System.Int32 {ChildStatus}::get_ExitCode()" or $"System.Boolean {ChildStatus}::get_Canceled()" or
        $"System.Int32 {Child}::get_ExitCode()" or $"System.Void {Child}::WaitForExit()" or
        $"{StreamWriterType} {Child}::get_StandardInput()" or $"{ReaderType} {Child}::get_StandardOutput()" or
        $"{ProcessLines} {Child}::ReadAllLines({ProcessTimeout})" or
        $"System.Boolean {ChildLine}::get_StandardError()" or $"System.String {ChildLine}::get_Content()" or
        MakePipe or $"{ChildHandle} {ChildHandle}::Start({StartInfo})" or
        $"{ChildStatus} {ChildHandle}::WaitForExit()" or $"System.Void {ChildHandle}::Dispose()" or
        $"System.Void {PipeEnd}::Dispose()" or $"System.Void {Child}::Dispose()";

    // Neither out address may be selected by a branch, point at an older
    // object's field, or be reused as the other end of the pipe.
    static Op? PipeCreation(Op first, HashSet<Op> region, HashSet<Op> targets)
    {
        bool Direct(Op i) => region.Contains(i) && !targets.Contains(i);
        bool End(Op i) => i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            i.Operand is VariableDefinition { VariableType: { FullName: PipeEnd, Scope.Name: "BflatLib" } };
        if (!region.Contains(first) || !End(first) || !Direct(first.Next) || !End(first.Next) ||
            Local(first) == Local(first.Next)) return null;
        var read = first.Next.Next;
        if (!Direct(read) || read.OpCode.Code != Code.Ldc_I4_0 ||
            !Direct(read.Next) || read.Next.OpCode.Code != Code.Ldc_I4_0) return null;
        var call = read.Next.Next;
        return Direct(call) && call.OpCode.Code == Code.Call && call.Operand is MethodReference
            { FullName: MakePipe, DeclaringType.Scope.Name: "BflatLib" } ? call : null;
    }

    static bool LineRead(Op i, HashSet<Op> region, HashSet<Op> targets) =>
        i.Operand is VariableDefinition { VariableType: { FullName: ChildLine, Scope.Name: "BflatLib" } } &&
        region.Contains(i) && region.Contains(i.Next) && !targets.Contains(i.Next) &&
        i.Next is { OpCode.Code: Code.Call, Operand: MethodReference
            { DeclaringType: { FullName: ChildLine, Scope.Name: "BflatLib" } } getter } && ProcessEntry(getter);

    static bool ProcessAddress(Op i, HashSet<Op> region, HashSet<Op> targets) =>
        LineRead(i, region, targets) || PipeCreation(i, region, targets) != null ||
        i.Previous != null && PipeCreation(i.Previous, region, targets) != null;

    // ProcessStartInfo enumerates its arguments. Only arrays and the null
    // default are known not to call user code during that enumeration.
    static bool ChildArguments(Value value) => value.Receiver is R.StringArray or R.Constant;

    static Value? ProcessCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        var type = call.DeclaringType;
        Value local = fresh with { Receiver = R.Process };
        if (call.HasThis && FromCore(type) && args[0].Is(R.Process))
        {
            if (call.FullName is $"System.Collections.Generic.IEnumerator`1<!0> {ProcessLines}::GetEnumerator()" or
                $"!0 {ProcessCursor}::get_Current()") return local;
            if (call.FullName is "System.Boolean System.Collections.IEnumerator::MoveNext()" or
                "System.Void System.IDisposable::Dispose()") return default(Value);
        }
        if (type.Scope.Name != "BflatLib" || !ProcessEntry(call) || !contracts.Value.Contains(call.FullName) ||
            call.FullName == MakePipe || type.FullName == ChildLine || call.Name == ".ctor") return null;
        if (call.HasThis)
        {
            if (!args[0].Is(R.Process)) return null;
            if (call.Name is "set_StandardInputHandle" or "set_StandardOutputHandle" && !args[1].Is(R.Process))
                return null;
        }
        else if (call.Parameters[0].ParameterType.FullName == StartInfo ? !args[0].Is(R.Process) :
            !ChildArguments(args[1])) return null;
        return call.ReturnType.FullName switch
        {
            "System.Void" or "System.Int32" or "System.Boolean" => default(Value),
            "System.String" => fresh.Read(),
            StreamWriterType => fresh with { Receiver = R.StreamWriter },
            ReaderType => fresh with { Receiver = R.StreamReader },
            _ => local
        };
    }

    // Follow the synchronous process implementation and its iterator.
    // ProcessNative is the audited OS boundary: it borrows buffers for
    // the duration of each call. No task, user callback or cancellation
    // registration may be reachable through the selected entry points.
    static void VerifyProcesses(ModuleDefinition module, List<string> signatures)
    {
        var process = module.GetType(Child);
        var pipe = module.GetType("System.Diagnostics.PipeStream");
        var iterator = process.NestedTypes.Single(t => t.Name.StartsWith("<Lines>d__"));
        var types = new[] { Child, StartInfo, ChildEnvironment, ChildResult, ChildStatus, ChildLine,
            PipeEnd, ChildHandle }.Select(module.GetType).Append(pipe).Append(iterator).ToHashSet();
        foreach (var type in new[] { process, module.GetType(PipeEnd), module.GetType(ChildHandle) })
            if (type.BaseType.FullName != "System.Object" ||
                !type.Interfaces.Any(i => FromCore(i.InterfaceType) && i.InterfaceType.FullName == "System.IDisposable") ||
                !type.Methods.Any(m => m.Name == "Dispose" && m.IsPublic && m.IsVirtual && m.IsFinal && ProcessEntry(m)))
                throw new ToolFailure("temporary-contracts", $"Cannot verify disposal of {type.FullName}");
        var seen = new HashSet<MethodDefinition>();
        var stream = module.GetType(StreamType);
        var collection = module.GetType("System.Collections.ObjectModel.Collection`1");
        if (pipe.BaseType != stream || pipe.Methods.Any(m => m.Name == "Close" || m.HasOverrides) ||
            pipe.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable"))
            throw new ToolFailure("temporary-contracts", "Cannot verify PipeStream dispatch.");
        Visit(stream.Methods.Single(m => m.FullName == "System.Void System.IO.Stream::Dispose()"));
        foreach (var type in types)
        {
            if (type != process && !type.IsSealed || type != iterator && type.Methods.Any(m =>
                m.Overrides.Any(o => o.Name == "Dispose")))
                throw new ToolFailure("temporary-contracts", $"Cannot verify process type {type.FullName}");
            foreach (var m in type.Methods)
            {
                if (m.IsPublic && ProcessEntry(m))
                {
                    Visit(m);
                    signatures.Add(m.FullName);
                }
                else if (type == iterator || type == pipe && m.Name is "Read" or "Write" or "Flush" or "Dispose") Visit(m);
            }
        }

        void Visit(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsflda or Code.Ldftn or Code.Ldvirtftn or
                    Code.Calli || op.OpCode.Code == Code.Stobj && op.Operand is TypeReference { IsValueType: false } ||
                    op.OpCode.Code == Code.Stind_Ref && m.FullName != MakePipe ||
                    op.OpCode.Code == Code.Ldsfld && op.Operand is not FieldReference
                        { FullName: "System.TimeSpan System.Threading.Timeout::InfiniteTimeSpan" or
                            "System.TimeSpan System.TimeSpan::Zero" } ||
                    op.OpCode.Code == Code.Stfld && op.Operand is FieldReference field &&
                    !(field.DeclaringType is TypeDefinition owner && types.Contains(owner)) &&
                    field.DeclaringType.GetElementType() != collection &&
                    field.DeclaringType.FullName is not ("ProcessNative/Request" or "System.Diagnostics.Process/Bytes"))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition target && (types.Contains(target.DeclaringType) ||
                    target.DeclaringType.FullName == "System.Diagnostics.Process/Bytes" ||
                    target.FullName is "System.Void System.IO.Stream::.ctor()" or "System.Void System.IO.Stream::Close()" or
                        $"System.Boolean ProcessNative::WaitForExit({ChildHandle},System.Int64,System.Threading.CancellationToken)"))
                    Visit(target);
                else if (call.DeclaringType.GetElementType() == collection &&
                    call.Name is ".ctor" or "get_Item" or "set_Item" or "Add" or "Insert" or "get_Count" or "RemoveAt")
                    Visit(call.Resolve());
                else if ((m.DeclaringType == pipe || m.DeclaringType == stream) && op.OpCode.Code == Code.Callvirt &&
                    call.FullName is "System.Void System.IO.Stream::Dispose(System.Boolean)" or
                        $"System.Int32 System.IO.Stream::Read({WriteBytes})" or
                        $"System.Void System.IO.Stream::Write({ReadBytes})")
                    Visit(pipe.Methods.Single(p => p.IsVirtual && !p.IsNewSlot &&
                        p.FullName == call.FullName.Replace("System.IO.Stream::", pipe.FullName + "::")));
                else if (!ProcessLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static bool ProcessLeaf(MethodReference call)
    {
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName switch
            {
                "System.Object" => call.Name is ".ctor" or "ToString",
                "System.String" => call.Name is "Concat" or "Substring" or "get_Length" or "Equals" or "get_Chars" or "IsNullOrEmpty",
                "System.Array" => call.Name == "Empty",
                "System.Runtime.Enumeration" => call.FullName is
                    "System.Void System.Runtime.Enumeration::Enter(System.Runtime.Enumeration&,System.IDisposable)" or
                    "System.Void System.Runtime.Enumeration::Leave(System.Runtime.Enumeration&)",
                ProcessArgs => call.Name == "GetEnumerator",
                "System.Collections.Generic.IEnumerator`1<System.String>" => call.Name == "get_Current",
                "System.Collections.IEnumerator" => call.Name == "MoveNext",
                "System.IDisposable" => call.Name == "Dispose",
                "System.Text.StringBuilder" => call.Name is ".ctor" or "Append",
                "System.Threading.Interlocked" => call.FullName is
                    "System.Int32 System.Threading.Interlocked::CompareExchange(System.Int32&,System.Int32,System.Int32)" or
                    "System.Int32 System.Threading.Interlocked::Exchange(System.Int32&,System.Int32)",
                "System.Threading.Volatile" => call.FullName is "System.Void System.Threading.Volatile::Write(System.Int32&,System.Int32)" or
                    "System.Int32 System.Threading.Volatile::Read(System.Int32&)",
                "System.TimeSpan" => call.Name is "op_Equality" or "op_LessThan" or "get_Ticks",
                ProcessTimeout or "System.Nullable`1<System.Runtime.InteropServices.PosixSignal>" =>
                    call.Name is ".ctor" or "get_HasValue" or "GetValueOrDefault",
                "System.ReadOnlySpan`1<T>" or "System.Span`1<T>" => call.Name is ".ctor" or "CopyTo" or "op_Implicit",
                ReadBytes or WriteBytes => call.Name is ".ctor" or "get_Item" or "get_Length" or
                    "Slice" or "CopyTo" or "op_Implicit",
                "System.Math" => call.Name == "Max",
                "System.Int32" => call.Name == "ToString",
                "System.Environment" => call.Name == "AppendQuoted",
                _ => call.Name == ".ctor" && call.DeclaringType.Name.EndsWith("Exception")
            };
        if (call is not MethodDefinition) return false;
        return call.DeclaringType.FullName switch
        {
            "ProcessNative" => call.Name is "NotFound" or "TryReap" or "Wait" or "get_Supported" or
                "get_Windows" or "CreatePipe" or "OpenNull" or "ReadReady" or "Signal" or "Start" or "ToLinux" or
                "WaitEither" or "get_SigKill" or "Close" or "MakeNonBlocking" or "Resolve" or "CurrentEnvironment" or
                "Read" or "Write" or "get_Errno" or "IsBrokenPipe",
            _ => call.FullName is "System.Int64 Clock::get_Monotonic()" or
                "System.Boolean System.Threading.CancellationToken::get_IsCancellationRequested()" or
                "System.Void System.OperationCanceledException::.ctor(System.Threading.CancellationToken)" or
                "System.Void System.IO.IOException::.ctor(System.String)" or
                "System.Void System.ComponentModel.Win32Exception::.ctor(System.Int32,System.String)" or
                "System.String Directory::GetCurrentDirectory()" or $"System.String FileSystem::ToString({ReadBytes})" or
                "System.Int32 Fiber::MillisecondsUntil(System.Int64)" or
                "System.Boolean Fiber::Sleep(System.Int64,System.Threading.CancellationToken)" or
                "System.Void System.IO.StreamReader::.ctor(System.IO.Stream)" or
                "System.Void System.IO.StreamWriter::.ctor(System.IO.Stream)" or
                "System.Void System.IO.StreamWriter::set_AutoFlush(System.Boolean)" or ReaderDispose or TextDispose
        };
    }
}
