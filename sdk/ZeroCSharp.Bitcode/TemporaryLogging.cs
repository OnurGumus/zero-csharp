using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

// Logging inside a Temporary scope. The console is done with a message when
// the call returns, and the package copies text and plain values for any other
// provider (Caller.cs of ZeroCSharp.Extensions.Logging). So those may be the
// scope's. An object of a class may not: its ToString could keep a text in it,
// and a provider the object. Nor may an exception of the scope.
static partial class TemporaryCheck
{
    const string LoggingPackage = "ZeroCSharp.Extensions.Logging";
    const string Logging = "Microsoft.Extensions.Logging.";
    const string LogMethods = Logging + "LoggerExtensions";
    const string EventId = Logging + "EventId";

    static bool FromLogging(MethodReference call, string type) =>
        call.DeclaringType.Scope is AssemblyNameReference { Name: LoggingPackage } && call.DeclaringType.FullName == type;

    // What Caller.IsPlain formats without any code of the program.
    static bool LogScalar(TypeReference type) =>
        type.MetadataType == MetadataType.String || CollectionScalar(type) ||
        FromCore(type) && (type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } maybe
            ? LogScalar(maybe.GenericArguments[0])
            : type.FullName is "System.Decimal" or "System.DateTime" or "System.DateTimeOffset" or "System.TimeSpan" or
                "System.DateOnly" or "System.TimeOnly" or "System.Guid") ||
        type.IsValueType && type is not GenericInstanceType && IsEnum(type);

    static bool IsEnum(TypeReference type)
    {
        try { return type.Resolve() is { IsEnum: true }; }
        catch (AssemblyResolutionException) { return false; }
    }

    static Value? LogCall(MethodDefinition method, Op op, MethodReference call, Value[] inputs, Lazy<HashSet<string>> contracts)
    {
        if (call.DeclaringType.Scope is not AssemblyNameReference { Name: LoggingPackage } ||
            !contracts.Value.Contains(LoggingPackage)) return null;
        if (FromLogging(call, EventId) && call is { HasThis: false, Name: "op_Implicit" } && Takes(call, "System.Int32"))
            return default(Value);
        if (FromLogging(call, Logging + "ILogger") && call.Name == "IsEnabled")
            return OwnLogger(method.Module, []) is { } own
                ? throw Unknown(method, op, $"ILogger.IsEnabled, which may call {own}")
                : default(Value);
        if (!FromLogging(call, LogMethods) || call.HasThis || !call.Name.StartsWith("Log")) return null;
        if (call.Parameters[^1].ParameterType is ArrayType)
            throw Unknown(method, op, "a log message with an array of values. Pass up to six values");
        if (call is GenericInstanceMethod { GenericArguments: var types } &&
            types.FirstOrDefault(t => !LogScalar(t)) is { } type)
            throw Unknown(method, op, $"a log message with a value of type {type.Name}. Pass text, numbers, dates or enums");
        for (int i = 0; i < inputs.Length; i++)
            if (call.Parameters[i].ParameterType.FullName == "System.Exception" && inputs[i].Origin != TemporaryOrigin.Outside)
                throw Unknown(method, op, "a logged exception from the scope. Log its Message");
        return default(Value);
    }

    static bool NewEventId(MethodReference ctor, Lazy<HashSet<string>>? contracts) =>
        ctor.HasThis && FromLogging(ctor, EventId) && Takes(ctor, "System.Int32", "System.String") &&
        contracts != null && contracts.Value.Contains(LoggingPackage);

    // The factory's loggers ask filters and providers with the heap in use. An
    // ILogger written by the program can be called directly, in the scope. It
    // must then only compare and return.
    static string? OwnLogger(ModuleDefinition module, HashSet<string> seen)
    {
        foreach (var type in module.GetTypes().Where(t => t.Interfaces.Any(i =>
            i.InterfaceType.Scope.Name == LoggingPackage && i.InterfaceType.Name is "ILogger" or "ILogger`1")))
        foreach (var asked in type.Methods.Where(m => m.Name.EndsWith("IsEnabled")))
            if (!asked.HasBody || asked.Body.Instructions.Any(i => i.OpCode.Code is Code.Newobj or Code.Newarr or Code.Box or
                Code.Call or Code.Callvirt or Code.Calli or Code.Stsfld or Code.Stfld or Code.Stobj or Code.Stind_Ref or Code.Stelem_Ref))
                return asked.DeclaringType.Name + ".IsEnabled";
        // Only a library that knows the package can have one.
        foreach (var name in module.AssemblyReferences)
        {
            if (name.Name is "BflatLib" or "System.Private.CoreLib" or "FSharp.Core" or "FSharp.Control" or LoggingPackage ||
                !seen.Add(name.Name)) continue;
            AssemblyDefinition? library;
            try { library = module.AssemblyResolver.Resolve(name); }
            catch (AssemblyResolutionException) { return "a logger in " + name.Name; }
            if (OwnLogger(library.MainModule, seen) is { } own) return own;
        }
        return null;
    }

    // The package itself is compiled with the SDK. Check that every way to log
    // goes through the methods that copy, before a program may rely on it.
    static void LoggingContracts(string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        ToolFailure Bad(string what) => new("temporary-contracts", $"Cannot verify {what} in '{file}'.");
        var type = module.GetType(LogMethods) ?? throw Bad(LogMethods);
        string[] Calls(MethodDefinition m, string on) => m.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Where(c => c.DeclaringType.FullName == on).Select(c => c.Name).ToArray();
        foreach (var method in type.Methods.Where(m => m.IsPublic && m.Name.StartsWith("Log")))
            if (method.Body.Instructions.Count(i => i.Operand is MethodReference) != 1 ||
                Calls(method, LogMethods) is not ["Write" or "WriteAll"]) throw Bad(method.FullName);
        foreach (var method in type.Methods.Where(m => m.Name is "Write" or "WriteAll"))
        {
            string caller = Logging + "Caller";
            if (!Calls(method, Logging + "Round").Contains("IsNeeded") ||
                Calls(method, caller) is not ["Of", "get_MustCopy", "LogCopy"]) throw Bad(method.FullName);
        }
        signatures.Add(LoggingPackage + " " + Fingerprint(file));
    }
}
