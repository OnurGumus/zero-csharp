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

    // A box, or a direct call of ToString.
    internal static TypeReference? Of(Op op) => op.Operand is TypeReference t &&
        (op.OpCode.Code == Code.Box || (op.OpCode.Code == Code.Constrained &&
            op.Next?.Operand is MethodReference { Name: "ToString" })) ? Boxed(t) : null;

    // A nullable value is boxed, and shown, as the value in it.
    internal static TypeReference Boxed(TypeReference type) =>
        type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } nullable ? nullable.GenericArguments[0] : type;

    // What a log message can show of a value: an array or a list as its items.
    static IEnumerable<TypeReference> Shown(TypeReference type) => Boxed(type) switch
    {
        ArrayType array => Shown(array.ElementType),
        GenericInstanceType generic => generic.GenericArguments.SelectMany(Shown),
        var value => [value]
    };

    internal static IEnumerable<TypeReference> InGenericCode(ModuleDefinition module)
    {
        var formatted = new HashSet<GenericParameter>();
        var given = new Dictionary<GenericParameter, List<TypeReference>>();
        var logged = new List<TypeReference>();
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
                            foreach (var type in log.GenericArguments.SelectMany(Shown))
                                if (type is GenericParameter value) formatted.Add(value);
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
        // The program's own generic code can pass a list on to a log message.
        bool logs = module.GetMemberReferences().Any(m => m.DeclaringType.FullName == LogMethods);

        // From each formatted parameter back to the types given for it.
        var next = new Queue<GenericParameter>(formatted);
        while (next.TryDequeue(out var parameter))
            foreach (var type in given.GetValueOrDefault(parameter) ?? [])
                foreach (var part in logs ? Shown(type) : [Boxed(type)])
                    if (part is not GenericParameter outer) yield return part;
                    else if (formatted.Add(outer)) next.Enqueue(outer);
    }
}
