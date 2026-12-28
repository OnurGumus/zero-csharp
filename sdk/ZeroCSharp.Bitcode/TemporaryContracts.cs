using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using System.Security.Cryptography;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CheckedCore = "<checked core>";

    // The SDK carries the implementation it verified. A different library
    // must never inherit summaries just because its signatures still match.
    static string Fingerprint(string library)
    {
        using var input = File.OpenRead(library);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    // Resolve by assembly identity, including renamed DLLs. Check every
    // candidate so argument order cannot hide a conflicting implementation.
    // A caller without a reference list cannot use generated contracts.
    static HashSet<string> ReadContracts(string[] references, bool checkCore)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "temporary-contracts.txt");
        if (!File.Exists(path)) return [];
        string[] lines = File.ReadAllLines(path);
        bool found = false, local = true;
        bool core = false, matches = true;
        bool reflection = false, reflectionMatches = true, fsharp = false, fsharpMatches = true;
        bool printf = false, printfMatches = true;
        bool cache = false, cacheMatches = true;
        bool logging = false, loggingMatches = true;
        bool http = false, httpMatches = true;
        bool dataMatches = true, compression = false, compressionMatches = true;
        HashSet<string> providers = new(StringComparer.Ordinal);
        foreach (string file in references.Distinct())
        {
            try
            {
                string? name = System.Reflection.AssemblyName.GetAssemblyName(file).Name;
                if (string.Equals(name, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase))
                {
                    core = true;
                    if (checkCore) matches &= lines.Contains(CheckedCore + Fingerprint(file));
                    continue;
                }
                if (!string.Equals(name, "BflatLib", StringComparison.OrdinalIgnoreCase))
                {
                    local = false;
                    if (string.Equals(name, "FSharp.Core", StringComparison.OrdinalIgnoreCase))
                    {
                        fsharp = true;
                        string fingerprint = Fingerprint(file);
                        fsharpMatches &= lines.Contains(ReflectionUnbox + fingerprint);
                        printfMatches &= lines.Contains(PrintfCore + " " + fingerprint);
                    }
                    if (string.Equals(name, PrintfAssembly, StringComparison.OrdinalIgnoreCase))
                    {
                        printf = true;
                        printfMatches &= lines.Contains(PrintfAssembly + " " + Fingerprint(file));
                    }
                    if (string.Equals(name, ReflectionApi, StringComparison.OrdinalIgnoreCase))
                    {
                        reflection = true;
                        reflectionMatches &= lines.Contains(ReflectionApi + " " + Fingerprint(file));
                    }
                    if (string.Equals(name, HttpAssembly, StringComparison.OrdinalIgnoreCase))
                    {
                        http = true;
                        httpMatches &= lines.Contains(HttpAssembly + " " + Fingerprint(file));
                    }
                    if (string.Equals(name, CachePackage, StringComparison.OrdinalIgnoreCase))
                    {
                        cache = true;
                        cacheMatches &= lines.Contains(CachePackage + " " + Fingerprint(file));
                    }
                    if (string.Equals(name, LoggingPackage, StringComparison.OrdinalIgnoreCase))
                    {
                        logging = true;
                        loggingMatches &= lines.Contains(LoggingPackage + " " + Fingerprint(file));
                    }
                    if (string.Equals(name, CompressionPackage, StringComparison.OrdinalIgnoreCase))
                    {
                        compression = true;
                        compressionMatches &= lines.Contains(CompressionPackage + " " + Fingerprint(file));
                    }
                    if (name != null && (name.Equals(DataPackage, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(SqlitePackage, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(PgPackage, StringComparison.OrdinalIgnoreCase)))
                    {
                        providers.Add(name);
                        dataMatches &= lines.Contains(name + " " + Fingerprint(file));
                    }
                    continue;
                }
                if (lines.Length == 0 || lines[0] != Fingerprint(file))
                    throw new ToolFailure("temporary-contracts", $"Temporary contracts do not match '{file}'.");
                found = true;
            }
            catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                throw new ToolFailure("temporary-contracts", $"Cannot check reference '{file}': {e.Message}");
            }
        }
        if (!found)
            throw new ToolFailure("temporary-contracts", "Cannot verify temporary contracts without a BflatLib reference.");
        var contracts = new HashSet<string>(lines.Skip(1), StringComparer.Ordinal);
        if (checkCore && core && matches) contracts.Add(CheckedCore);
        if (reflection && reflectionMatches)
        {
            contracts.Add(ReflectionApi);
            if (fsharp && fsharpMatches) contracts.Add(ReflectionUnbox);
        }
        if (printf && fsharp && printfMatches) contracts.Add(PrintfAssembly);
        if (cache && cacheMatches) contracts.Add(CachePackage);
        if (logging && loggingMatches) contracts.Add(LoggingPackage);
        if (http && httpMatches) contracts.Add(HttpAssembly);
        if (compression && compressionMatches) contracts.Add(CompressionPackage);
        if (dataMatches) contracts.UnionWith(providers);
        if (local) contracts.Add(ClosedXmlProgram);
        return contracts;
    }

    // Check the implementation IL when building the payload. Arguments that
    // can carry references are potentially temporary, never trusted merely
    // because the API has an ownership annotation. Only the selected exact
    // receivers and signatures below may use these results.
    internal static void WriteContracts(string library, string output, string[] packages)
    {
        using var module = ModuleDefinition.ReadModule(library);
        var signatures = new List<string> { Fingerprint(library) };
        Value stream = new(TemporaryOrigin.Allocation, "stream", TemporaryReceiver.Stream);
        Value reader = new(TemporaryOrigin.Allocation, "reader", TemporaryReceiver.StreamReader);
        void Check(MethodDefinition method, Value[] args, TemporaryReceiver? factory = null)
        {
            if (!method.HasBody || method.Body.HasExceptionHandlers || method.HasGenericParameters)
                throw new ToolFailure("temporary-contracts", $"Cannot check {method.FullName}");
            Value? result;
            try
            {
                result = Analyze(method, method.Body.Instructions.ToArray(), args, 0, -1, contracts: null);
            }
            catch (Refusal error)
            {
                throw new ToolFailure("temporary-contracts", error.Diagnostic(library));
            }
            if (factory is { } kind && result?.Is(kind) != true)
                throw new ToolFailure("temporary-contracts", $"{method.FullName} must always return a new local {kind}");
        }
        void Verify(MethodDefinition method, Value[] args, TemporaryReceiver? factory = null)
        {
            Check(method, args, factory);
            signatures.Add(method.FullName);
        }
        foreach (var m in module.GetType("File").Methods)
            if (m.IsPublic && m.IsStatic && m.ReturnType.FullName == "System.IO.FileStream" &&
                m.Parameters.All(PlainArgument))
                Verify(m, m.Parameters.Select(p => CollectionScalar(p.ParameterType)
                    ? default : new Value(TemporaryOrigin.Alias, p.Name)).ToArray(), factory: TemporaryReceiver.Stream);
        VerifyTryOpen(module, signatures);
        var text = module.GetType("System.IO.TextReader");
        var concrete = module.GetType(ReaderType);
        foreach (var m in concrete.Methods.Where(m => m.IsPublic && m.HasThis && m.IsConstructor))
            if (Takes(m, StreamType) || Takes(m, StreamType, "System.Boolean"))
                Verify(m, Takes(m, StreamType) ? [reader, stream] : [reader, stream, default]);

        // StreamCall uses the same summary for a virtual call through
        // TextReader. A hidden method would leave the base body unchecked.
        foreach (string name in new[] { "ReadLine", "ReadToEnd" })
        {
            var baseRead = text.Methods.SingleOrDefault(m =>
                m.FullName == $"System.String System.IO.TextReader::{name}()");
            var read = concrete.Methods.SingleOrDefault(m =>
                m.FullName == $"System.String {ReaderType}::{name}()");
            if (baseRead is not { IsPublic: true, HasThis: true, IsVirtual: true, IsNewSlot: true, IsFinal: false } ||
                read is not { IsPublic: true, HasThis: true, IsVirtual: true, IsNewSlot: false })
                throw new ToolFailure("temporary-contracts", $"Cannot verify StreamReader.{name} dispatch.");
            Verify(read, [reader]);
        }

        // Both the public call and IDisposable.Dispose enter TextReader.
        // Only grant the virtual call below for this exact dispatch chain.
        var entry = text.Methods.Single(m => m.FullName == ReaderDispose);
        var slot = text.Methods.Single(m => m.FullName == ReaderDisposeSlot);
        var implementation = concrete.Methods.Single(m => m.FullName == ReaderDisposeOverride);
        if (concrete.BaseType != text || !entry.IsPublic || !entry.IsVirtual || !entry.IsFinal ||
            !slot.IsVirtual || !slot.IsNewSlot || !implementation.IsVirtual || implementation.IsNewSlot ||
            concrete.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            concrete.Methods.Any(m => m.Name == "Dispose" && Takes(m)) ||
            text.Methods.Concat(concrete.Methods).Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", "Cannot verify StreamReader disposal dispatch.");
        Verify(implementation, [reader, default]);
        Verify(entry, [reader]);
        VerifyFileOperations(module, signatures);
        VerifyConsoleInput(module, signatures);
        VerifyNetwork(module, signatures);
        VerifyTls(module, signatures);
        VerifyCertificates(module, signatures);
        VerifyCrypto(module, signatures);
        VerifyStreamOutput(module, signatures);
        VerifySynchronousWaits(module, signatures);
        VerifyFiberGroup(module, signatures);
        VerifyRequestJoin(module, signatures);
        VerifyThreadJoins(module, signatures);
        VerifyProcesses(module, signatures);
        VerifyCatchAction(module, signatures);
        VerifyJsonReader(module, signatures);
        VerifyJson(module, (method, args) => Verify(method, args));
        VerifyWriter(module, (method, args) => Verify(method, args));
        VerifySerializer(module, signatures);
        VerifyXml(module, signatures, Verify);
        VerifyXmlSerializer(module, signatures);
        VerifyTree(module, signatures, Verify);
        VerifyDom(module, signatures, Check);
        VerifyNodes(module, signatures);
        VerifyJsonViews(module, signatures, Check);
        VerifyRegex(module, signatures);
        VerifyTextBuilders(module, signatures);
        // Integer parsing, hexadecimal formatting and tensor operations use zerocore. A replacement
        // core with the same public signatures cannot use these summaries.
        var refs = Path.GetDirectoryName(Path.GetFullPath(library))!;
        foreach (var layout in new[] { ".", "../native/llp64", "../native/arm", "../native/wasm",
            "../native/c64", "../native/cx16" })
        {
            var core = Path.Combine(refs, layout, "System.Private.CoreLib.dll");
            if (!File.Exists(core)) continue;
            VerifyHexBytes(core);
            signatures.Add(CheckedCore + Fingerprint(core));
        }
        string reflection = Path.Combine(refs, ReflectionApi + ".dll");
        if (File.Exists(reflection)) VerifyReflectionApi(reflection, signatures);
        var fsharp = Path.Combine(refs, "fsharp", "FSharp.Core.dll");
        if (File.Exists(fsharp)) VerifyReflectionUnbox(fsharp, signatures);
        var printf = Path.Combine(refs, PrintfAssembly + ".dll");
        if (File.Exists(fsharp) && File.Exists(printf)) VerifyPrintf(library, printf, fsharp, signatures);
        if (packages.Length > 0 && System.Reflection.AssemblyName.GetAssemblyName(packages[^1]).Name == LoggingPackage)
        {
            LoggingContracts(packages[^1], signatures);
            packages = packages[..^1];
        }
        if (packages.Length == 6 || packages.Length > 0 &&
            System.Reflection.AssemblyName.GetAssemblyName(packages[^1]).Name == CachePackage)
        {
            CacheContracts(packages[^1], signatures);
            packages = packages[..^1];
        }
        if (packages.Length >= 3)
        {
            DatabaseContracts(packages, signatures);
            packages = packages[3..];
        }
        if (packages.Length >= 1) CompressionContracts(packages[0], signatures);
        if (packages.Length == 2) HttpContracts(module, packages[1], signatures);
        File.WriteAllLines(output, signatures);
    }

    // For the leftover bytes in StreamReader.Fill, the compiler takes
    // the address of a local span, loads this._bytes and converts it to
    // a writable span. Accept only that sequence with no branch into it.
    static bool IsSpanCopy(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        if (address.Operand is not VariableDefinition { VariableType.FullName: ReadBytes }) return false;
        // Utf8JsonWriter.Flush copies from its byte array to the
        // span returned by the verified buffer's GetSpan.
        if (address.Next is { OpCode.Code: Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3 } local &&
            local.Next is { OpCode.Code: Code.Call, Operand: MethodReference spanCopy } invoke &&
            region.Contains(invoke) && !targets.Contains(local) && !targets.Contains(invoke) && SpanCopy(spanCopy))
            return true;
        if (address.Next is not { OpCode.Code: Code.Ldarg_0 } load ||
            load.Next is not { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { FieldType.FullName: "System.Byte[]" } } field ||
            field.Next is not { OpCode.Code: Code.Call, Operand: MethodReference cast } convert ||
            convert.Next is not { OpCode.Code: Code.Call, Operand: MethodReference method } copy) return false;
        return region.Contains(copy) && !targets.Contains(load) && !targets.Contains(field) &&
            !targets.Contains(convert) && !targets.Contains(copy) && ArrayToSpan(cast) && SpanCopy(method);
    }

    static bool ArrayToSpan(MethodReference m) => !m.HasThis && m.Name == "op_Implicit" &&
        FromCore(m.DeclaringType) && m.DeclaringType.FullName is WriteBytes or "System.Span`1<System.Char>" &&
        Takes(m, "!0[]");

    static bool SpanCopy(MethodReference m) => m.HasThis && m.Name == "CopyTo" &&
        FromCore(m.DeclaringType) && m.DeclaringType.FullName == ReadBytes && Takes(m, "System.Span`1<!0>");

    static bool LibraryException(MethodReference ctor) =>
        ctor is MethodDefinition { FullName: "System.Void System.Xml.XmlException::.ctor(System.String,System.String,System.Xml.IXmlLineInfo)" } ||
        FromCore(ctor.DeclaringType) && ctor.FullName is
        "System.Void System.ArgumentNullException::.ctor(System.String)" or
        "System.Void System.ObjectDisposedException::.ctor(System.String)" or
        "System.Void System.InvalidOperationException::.ctor(System.String)" or
        "System.Void System.ArgumentOutOfRangeException::.ctor(System.String,System.String)" or
        "System.Void System.IndexOutOfRangeException::.ctor()" or
        "System.Void System.FormatException::.ctor()";

    // Trusted leaves for the library pass. CheckPath may return its input
    // or a new string. CompleteLength and the UTF8 decoder borrow spans.
    // Append copies chars into a local builder.
    static Value? LibraryLeaf(Op op, MethodReference call, Value[] args, Value fresh)
    {
        Value nothing = default;
        if (call is MethodDefinition)
        {
            // The receiver is exactly StreamReader. Its override is
            // verified separately before accepting the public entry.
            if (op.OpCode.Code == Code.Callvirt && call.FullName == ReaderDisposeSlot &&
                args[0].Is(TemporaryReceiver.StreamReader)) return nothing;
            if (call.FullName == $"{XDoc} {XDoc}::Parse(System.String,{LinqXml}.LoadOptions)")
                return fresh with { Receiver = TemporaryReceiver.XDocument };
            if (call.FullName == $"{XElem} {XElem}::Parse(System.String,{LinqXml}.LoadOptions)")
                return fresh with { Receiver = TemporaryReceiver.XElement };
            if (call.FullName == "System.String File::CheckPath(System.String)") return fresh.Read();
            if (call.FullName is "System.Int32 System.IO.Stream::Read(System.Byte[],System.Int32,System.Int32)" or
                "System.Void System.IO.Stream::Dispose()" && args[0].Is(TemporaryReceiver.Stream)) return nothing;
            if (call.FullName is "System.Int32 System.IO.StreamReader::CompleteLength(System.ReadOnlySpan`1<System.Byte>)" or
                "System.Int32 Utf8::Decode(System.ReadOnlySpan`1<System.Byte>,System.Span`1<System.Char>)") return nothing;
        }
        if (WriterLeaf(call, args) is { } writer) return writer;
        if (JsonLeaf(call, fresh) is { } json) return json;
        if (ArrayToSpan(call) || FromCore(call.DeclaringType) &&
            call.FullName == $"System.ReadOnlySpan`1<!0> {ReadBytes}::op_Implicit(!0[])") return args[0].Read();
        if (SpanCopy(call)) return nothing;
        if (call.DeclaringType.Scope.Name == "System.Private.CoreLib" &&
            call.FullName == "System.Text.StringBuilder System.Text.StringBuilder::Append(System.ReadOnlySpan`1<System.Char>)" &&
            args[0].Is(TemporaryReceiver.StringBuilder)) return args[0];
        return null;
    }
}
