using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

// The types a program turns into text inside its own generic code. In
// "show<'T> value = value.ToString()" only the callers know what 'T is, and one
// of them can be generic itself. Generic code of a library isn't followed, but
// the values of a log message are known to become text.
static class FormattedTypes
{
    internal const string LogMethods = "Microsoft.Extensions.Logging.LoggerExtensions";

    const string LoggingPackage = "ZeroCSharp.Extensions.Logging";

    // Whether the program can log: itself, or through a library that it gives
    // its values to, as in "note log Color.Red". C# programs ask the same with
    // GetTypeByMetadataName, but fsc writes down only the references it used.
    internal static bool Logs(ModuleDefinition module)
    {
        var seen = new HashSet<string>();
        bool Uses(ModuleDefinition module)
        {
            foreach (var name in module.AssemblyReferences)
            {
                if (name.Name == LoggingPackage) return true;
                if (name.Name is "BflatLib" or "System.Private.CoreLib" or "FSharp.Core" or "FSharp.Control" || !seen.Add(name.Name)) continue;
                try
                {
                    if (module.AssemblyResolver.Resolve(name) is { } library && Uses(library.MainModule)) return true;
                }
                catch (AssemblyResolutionException) { } // not one of the program's libraries
            }
            return false;
        }
        return Uses(module);
    }

    // A box, or a direct call of ToString.
    internal static TypeReference? Of(Op op) => op.Operand is TypeReference t &&
        (op.OpCode.Code == Code.Box || (op.OpCode.Code == Code.Constrained &&
            op.Next?.Operand is MethodReference { Name: "ToString" })) ? Boxed(t) : null;

    // A nullable value is boxed, and shown, as the value in it.
    internal static TypeReference Boxed(TypeReference type) =>
        type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } nullable ? nullable.GenericArguments[0] : type;

    internal static IEnumerable<TypeReference> InGenericCode(ModuleDefinition module)
    {
        var formatted = new HashSet<GenericParameter>();
        var given = new Dictionary<GenericParameter, List<TypeReference>>();
        void Give(IGenericParameterProvider? definition, IList<TypeReference> arguments)
        {
            for (int i = 0; i < arguments.Count; i++)
            {
                if (definition != null)
                {
                    var parameter = definition.GenericParameters[i];
                    if (!given.TryGetValue(parameter, out var types)) given.Add(parameter, types = []);
                    types.Add(arguments[i]);
                }
                Look(arguments[i]);
            }
        }
        void Look(TypeReference? type)
        {
            if (type is GenericInstanceType instance)
                Give(instance.ElementType as TypeDefinition, instance.GenericArguments);
            else if (type is TypeSpecification part) Look(part.ElementType);
        }
        var logged = new List<TypeReference>();
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            foreach (var op in method.Body.Instructions)
            {
                if (Of(op) is GenericParameter parameter) formatted.Add(parameter);
                switch (op.Operand)
                {
                    case TypeReference type:
                        Look(type);
                        break;
                    case MethodReference call:
                        if (call is GenericInstanceMethod { DeclaringType.FullName: LogMethods } log)
                            foreach (var type in log.GenericArguments)
                                if (Boxed(type) is GenericParameter value) formatted.Add(value);
                                else logged.Add(type);
                        if (call is GenericInstanceMethod generic)
                            Give(call.DeclaringType.GetElementType() is TypeDefinition
                                ? generic.ElementMethod.Resolve() : null, generic.GenericArguments);
                        Look(call.DeclaringType);
                        break;
                    case FieldReference field:
                        Look(field.DeclaringType);
                        break;
                }
            }

        foreach (var type in logged) yield return type;
        if (Logs(module))
            foreach (var type in Items(module)) yield return type;

        // From each formatted parameter back to the types given for it.
        var next = new Queue<GenericParameter>(formatted);
        while (next.TryDequeue(out var parameter))
            foreach (var type in given.GetValueOrDefault(parameter) ?? [])
                if (Boxed(type) is not GenericParameter outer) yield return type;
                else if (formatted.Add(outer)) next.Enqueue(outer);
    }

    // A log message shows an array or a list as its items, however it got
    // there: in an object, or through the program's own code. So in a program
    // that logs, these are all that its arrays and generic types can hold.
    static IEnumerable<TypeReference> Items(ModuleDefinition module)
    {
        var items = new List<TypeReference>();
        void Look(TypeReference? type)
        {
            if (type is ArrayType array) items.Add(array.ElementType);
            if (type is GenericInstanceType generic)
                foreach (var argument in generic.GenericArguments)
                {
                    items.Add(argument);
                    Look(argument);
                }
            else if (type is TypeSpecification part) Look(part.ElementType);
        }
        foreach (var type in module.GetTypes())
        {
            Look(type.BaseType);
            foreach (var its in type.Interfaces) Look(its.InterfaceType);
            foreach (var method in type.Methods.Where(m => m.HasBody))
                foreach (var op in method.Body.Instructions)
                {
                    if (op.Operand is TypeReference made)
                    {
                        if (op.OpCode.Code == Code.Newarr) items.Add(made);
                        Look(made);
                    }
                    else if (op.Operand is MemberReference member)
                    {
                        Look(member.DeclaringType);
                        Look((member as MethodReference)?.ReturnType ?? (member as FieldReference)?.FieldType);
                        if (member is GenericInstanceMethod call)
                            foreach (var argument in call.GenericArguments)
                            {
                                items.Add(argument);
                                Look(argument);
                            }
                    }
                }
        }
        return items;
    }
}
