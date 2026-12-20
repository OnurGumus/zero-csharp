using Mono.Cecil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    static bool CollectionScalar(TypeReference type) =>
        type.MetadataType is >= MetadataType.Boolean and <= MetadataType.Double;

    static bool PlainArgument(ParameterDefinition p) =>
        CollectionScalar(p.ParameterType) || p.ParameterType.MetadataType == MetadataType.String;

    // A user comparer or a key's GetHashCode/Equals can publish objects.
    // Only construct dictionaries with known keys and the default comparer.
    static bool IsDictionary(MethodReference m) =>
        m.HasThis && m.DeclaringType is GenericInstanceType t &&
        t.Scope.Name == "System.Private.CoreLib" &&
        t.ElementType.FullName == "System.Collections.Generic.Dictionary`2" &&
        (CollectionScalar(t.GenericArguments[0]) || t.GenericArguments[0].MetadataType == MetadataType.String);

    static TemporaryReceiver CollectionConstructor(MethodReference ctor)
    {
        if (ctor.DeclaringType.Scope.Name != "System.Private.CoreLib") return TemporaryReceiver.Unknown;
        var args = ctor.Parameters;
        if (IsDictionary(ctor) && (args.Count == 0 ||
            args.Count == 1 && args[0].ParameterType.MetadataType == MetadataType.Int32))
            return TemporaryReceiver.Dictionary;
        if (ctor.DeclaringType.FullName == "System.Text.StringBuilder" &&
            (args.Count == 0 || args.Count == 1 &&
                args[0].ParameterType.MetadataType is MetadataType.Int32 or MetadataType.String))
            return TemporaryReceiver.StringBuilder;
        if (ctor.DeclaringType.FullName == "System.UriBuilder" &&
            (args.All(p => p.ParameterType.MetadataType is MetadataType.String or MetadataType.Int32) ||
             args.Count == 1 && args[0].ParameterType.FullName == "System.Uri"))
            return TemporaryReceiver.UriBuilder;
        return TemporaryReceiver.Unknown;
    }

    static bool IsDictionaryLookup(MethodReference m) =>
        IsDictionary(m) && m.Name == "TryGetValue" && m.Parameters.Count == 2 &&
        m.Parameters[1].ParameterType.IsByReference;

    // A dictionary constructed here can still contain an older object.
    // Reading an element never grants permission to mutate that object.
    static Value DictionaryValue(MethodReference m, Value owner) =>
        owner.Read(CollectionScalar(((GenericInstanceType)m.DeclaringType).GenericArguments[1]));

    static bool TryCollectionCall(MethodReference call, Value owner, out Value result)
    {
        result = default;
        if (call.DeclaringType.Scope.Name != "System.Private.CoreLib") return false;
        var name = call.Name;
        var type = call.DeclaringType.FullName;
        var args = call.Parameters;
        if (IsDictionary(call))
        {
            if (name is "get_Count" or "get_Capacity") return true;
            if (!owner.Is(TemporaryReceiver.Dictionary)) return false;
            if (name == "get_Item")
            {
                result = DictionaryValue(call, owner);
                return true;
            }
            return name is "Add" or "TryAdd" or "set_Item" or "ContainsKey" or "Clear" or
                "EnsureCapacity" or "TrimExcess" || name == "Remove" && args.Count == 1;
        }

        // C# and F# can target the virtual slot on System.Object. Only an
        // exact builder allocated in the round has a known implementation.
        if (type == "System.Object" && name == "ToString" && args.Count == 0 &&
            (owner.Is(TemporaryReceiver.StringBuilder) || owner.Is(TemporaryReceiver.UriBuilder)))
        {
            result = owner.Read();
            return true;
        }
        if (type == "System.Text.StringBuilder")
        {
            if (name is "get_Length" or "get_Capacity" or "get_Chars") return true;
            if (!owner.Is(TemporaryReceiver.StringBuilder) || !args.All(PlainArgument)) return false;
            switch (name)
            {
                case "set_Length": case "set_Chars": case "EnsureCapacity":
                    return true;
                case "Append": case "AppendLine": case "Clear":
                case "Insert": case "Remove": case "Replace":
                    result = owner;
                    return true;
                case "ToString":
                    result = owner.Read();
                    return true;
            }
        }
        if (type == "System.UriBuilder" && owner.Is(TemporaryReceiver.UriBuilder))
        {
            // Reading Uri can populate the builder's cache.
            switch (name)
            {
                case "get_Port": case "set_Port":
                case "set_Scheme": case "set_Host": case "set_UserName": case "set_Password":
                case "set_Path": case "set_Query": case "set_Fragment":
                    return true;
                case "get_Scheme": case "get_Host": case "get_UserName": case "get_Password":
                case "get_Path": case "get_Query": case "get_Fragment":
                case "get_Uri": case "ToString":
                    result = owner.Read();
                    return true;
            }
        }
        return false;
    }
}
