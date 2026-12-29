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

    // What one check-temporary was given: a program and its libraries.
    internal static string[] s_together = [];

    static bool FromLogging(MethodReference call, string type) =>
        call.DeclaringType.Scope is AssemblyNameReference { Name: LoggingPackage } && call.DeclaringType.FullName == type;

    // What Caller.IsPlain formats without any code of the program.
    static bool LogScalar(TypeReference type) =>
        type.MetadataType is MetadataType.String or MetadataType.IntPtr or MetadataType.UIntPtr || CollectionScalar(type) ||
        FromCore(type) && (type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } maybe
            ? LogScalar(maybe.GenericArguments[0])
            : type.FullName is "System.Decimal" or "System.DateTime" or "System.DateTimeOffset" or "System.TimeSpan" or
                "System.DateOnly" or "System.TimeOnly" or "System.Guid" or "System.Half") ||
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
            return inputs[0].Read().From(inputs[0]); // may be an address: the rules of an int
        if (FromLogging(call, Logging + "ILogger") && call.Name == "IsEnabled")
            return OwnLogger(method.Module) is { } own
                ? throw Unknown(method, op, $"ILogger.IsEnabled, which may call {own}")
                : default(Value);
        if (!FromLogging(call, LogMethods) || call.HasThis || !call.Name.StartsWith("Log")) return null;
        if (call.Parameters.Any(p => p.ParameterType is ArrayType))
            throw Unknown(method, op, "a log message with an array of values. Pass up to six values");
        if (call is GenericInstanceMethod { GenericArguments: var types } &&
            types.FirstOrDefault(t => !LogScalar(t)) is { } type)
            throw Unknown(method, op, $"a log message with a value of type {type.Name}. Pass text, numbers, dates or enums");
        for (int i = 0; i < inputs.Length; i++)
            if (call.Parameters[i].ParameterType.FullName == "System.Exception" && inputs[i].Origin != TemporaryOrigin.Outside)
                throw Unknown(method, op, "a logged exception from the scope. Catch it around the scope and log it there");
            // A provider's copy of it would outlive the scope's memory. A number that an object
            // has isn't followed, here or anywhere: storing an address in one hides it.
            else if (inputs[i].IsAddress)
                throw Unknown(method, op, "a logged address in the scope. Log the value it points to");
        return default(Value);
    }

    static bool NewEventId(MethodReference ctor, Lazy<HashSet<string>>? contracts) =>
        ctor.HasThis && FromLogging(ctor, EventId) && Takes(ctor, "System.Int32", "System.String") &&
        contracts != null && contracts.Value.Contains(LoggingPackage);

    // The factory's loggers ask filters and providers with the heap in use. An
    // ILogger written by the program can be called directly, in the scope. It
    // must then only compare and return.
    static string? OwnLogger(ModuleDefinition module)
    {
        var seen = new HashSet<string>();
        if (OwnLogger(module, seen) is { } own) return own;
        // A library can't see the loggers that a program passes to it. The
        // program's build checks the library again, with the program.
        foreach (string file in s_together)
        {
            using var other = ModuleDefinition.ReadModule(file, new ReaderParameters { AssemblyResolver = module.AssemblyResolver });
            if (OwnLogger(other, seen) is { } passed) return passed;
        }
        return null;
    }

    static string? OwnLogger(ModuleDefinition module, HashSet<string> seen)
    {
        IEnumerable<(TypeDefinition Type, ulong Levels)> loggers;
        try { loggers = module.GetTypes().SelectMany(LoggerParts).ToHashSet(); }
        catch (AssemblyResolutionException e) { return "a logger in " + e.AssemblyReference.Name; }
        foreach (var asked in loggers.SelectMany(t => t.Type.Methods.Where(m => m.Name.EndsWith("IsEnabled") &&
            !m.IsAbstract && // what overrides an abstract one is a logger's, too
            m.Parameters.Count == 1 && IsLevel(m.Parameters[0].ParameterType, t.Levels))))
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

    // The types that a logger's methods may come from: its own, its bases, which
    // need not be loggers themselves, and interfaces with a body for a method.
    // None for a type that isn't a logger, whatever its methods are called.
    // Levels has a bit for each type parameter that is LogLevel there: in a
    // Base<LogLevel>, IsEnabled(T) is a logger's method, but not in a Base<Flag>.
    static HashSet<(TypeDefinition Type, ulong Levels)> LoggerParts(TypeDefinition type)
    {
        var parts = new HashSet<(TypeDefinition, ulong)>();
        bool logger = false;
        void Add(TypeReference? from, ulong outer)
        {
            if (from == null) return;
            if (from.Scope is AssemblyNameReference { Name: LoggingPackage })
            {
                // An interface of the package has no bodies, and its classes are safe to ask.
                logger |= from.Name is "ILogger" or "ILogger`1" || !from.Resolve().IsInterface;
                return;
            }
            ulong levels = 0;
            if (from is GenericInstanceType closed)
                for (int i = 0; i < closed.GenericArguments.Count && i < 64; i++)
                    if (IsLevel(closed.GenericArguments[i], outer)) levels |= 1UL << i;
            if (FromCore(from) || from.Resolve() is not { } own || !parts.Add((own, levels))) return;
            foreach (var one in own.Interfaces) Add(one.InterfaceType, levels);
            Add(own.BaseType, levels);
        }
        Add(type, 0);
        return logger ? parts : [];
    }

    static bool IsLevel(TypeReference type, ulong levels) => type is GenericParameter p
        ? p.Type == GenericParameterType.Type && p.Position < 64 && (levels >> p.Position & 1) != 0
        : type.FullName == Logging + "LogLevel";

    // zero-bitcode boxed-scopes, too: a logger that writes to a file, as in any
    // .NET program, would leave a copy of each message on the heap.
    internal static void WarnOfKeptMessages(string file, string[] references)
    {
        using var resolver = new DefaultAssemblyResolver();
        foreach (string dir in references.Select(r => Path.GetDirectoryName(Path.GetFullPath(r))!).Distinct())
            resolver.AddSearchDirectory(dir);
        using var program = ModuleDefinition.ReadModule(file, new ReaderParameters { AssemblyResolver = resolver });
        // A program may know the package only through a library's logger.
        if (!program.AssemblyReferences.Any(r => r.Name == LoggingPackage) &&
            !references.Any(r => Path.GetFileNameWithoutExtension(r) == LoggingPackage)) return;
        try { program.ReadSymbols(); }
        catch (SymbolsNotMatchingException) { }
        catch (SymbolsNotFoundException) { }
        foreach (var type in program.GetTypes().Where(t => !t.IsInterface && !t.IsAbstract))
        {
            var interfaces = new HashSet<string>();
            void Add(TypeDefinition own)
            {
                foreach (var one in own.Interfaces.Select(i => i.InterfaceType))
                    if (one.Scope.Name == LoggingPackage) interfaces.Add(one.Name);
                    else if (!FromCore(one) && one.Resolve() is { } inner) Add(inner); // IAppLogger : ILogger
            }
            MethodDefinition? log = null;
            try
            {
                for (TypeReference? t = type; t != null && !FromCore(t) && t.Scope.Name != LoggingPackage; )
                {
                    if (t.Resolve() is not { } own) break;
                    // The build of a library warns of its own loggers, but not
                    // of an abstract one: that is up to what derives from it.
                    if (log == null && own.Module != program && !own.IsAbstract) break;
                    Add(own);
                    log ??= own.Methods.FirstOrDefault(m => m.HasBody && m.Parameters.Count == 5 &&
                        m.Parameters[2].ParameterType.FullName == Logging + "LogValues");
                    t = own.BaseType;
                }
            }
            catch (AssemblyResolutionException) { continue; } // only a warning
            if (log == null || !interfaces.Overlaps(["ILogger", "ILogger`1"]) || interfaces.Contains("IKeepsNothing")) continue;
            string where = type.Methods.Prepend(log).SelectMany(m => m.DebugInformation.SequencePoints).FirstOrDefault(p => !p.IsHidden) is { } point
                ? $"{point.Document.Url}({point.StartLine},{point.StartColumn})" : file;
            Console.WriteLine($"{where}: warning ZERO042: {type.Name} gets a copy of each message, because it may keep it, " +
                "and nothing frees the copies. If it is done with a message when Log returns, add IKeepsNothing to the class.");
        }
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
            string[] fields = method.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>()
                .Where(f => f.DeclaringType.FullName == caller).Select(f => f.Name).ToArray();
            if (Calls(method, caller) is not ["Of", "LogCopy"] || fields is not ["Needed", "KeepsNothing"]) throw Bad(method.FullName);
        }
        signatures.Add(LoggingPackage + " " + Fingerprint(file));
    }
}
