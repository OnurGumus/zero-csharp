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

    static bool CharSpan(TypeReference type) =>
        type.Scope.Name == "System.Private.CoreLib" && type.FullName == "System.ReadOnlySpan`1<System.Char>";

    static bool StringSlice(MethodReference call) =>
        !call.HasThis && CharSpan(call.ReturnType) &&
        (call.DeclaringType.Scope.Name, call.DeclaringType.FullName, call.Name) is
            ("BflatLib", "System.MemoryExtensions", "AsSpan") or
            ("System.Private.CoreLib", "System.String", "op_Implicit") &&
        call.Parameters.Count > 0 && call.Parameters[0].ParameterType.MetadataType == MetadataType.String;

    static bool SlotCall(MethodReference call, string name) =>
        call is GenericInstanceMethod g && !call.HasThis && call.Name == name &&
        call.DeclaringType.Scope.Name == "System.Private.CoreLib" &&
        call.DeclaringType.FullName == "System.Runtime.InteropServices.CollectionsMarshal" &&
        g.GenericArguments.Count == 3 && g.GenericArguments[0].MetadataType == MetadataType.String &&
        g.GenericArguments[1].MetadataType == MetadataType.Int32 && CharSpan(g.GenericArguments[2]);

    static bool NullRefTest(MethodReference call) =>
        call is GenericInstanceMethod g && !call.HasThis && call.Name == "IsNullRef" &&
        call.DeclaringType.Scope.Name == "System.Private.CoreLib" &&
        call.DeclaringType.FullName == "System.Runtime.CompilerServices.Unsafe" &&
        g.GenericArguments.Count == 1 && g.GenericArguments[0].MetadataType == MetadataType.Int32;

    static Value DictionarySlot(Value lookup, MethodDefinition method, Mono.Cecil.Cil.Instruction op)
    {
        if (!lookup.Is(TemporaryReceiver.AlternateLookup))
            throw Unknown(method, op, "an alternate lookup on an unverified dictionary");
        return new(TemporaryOrigin.Alias, lookup.Source, TemporaryReceiver.DictionarySlot);
    }

    static bool IsDictionaryLookup(MethodReference m) =>
        IsDictionary(m) && m.Name == "TryGetValue" && m.Parameters.Count == 2 &&
        m.Parameters[1].ParameterType.IsByReference;

    // The sealed cache validates its immutable clock and storage policy.
    // A plain MemoryCache could dispatch to user code on either path.
    static bool CheckedCache(MethodReference call) =>
        call is { HasThis: true, Name: "get_CheckedStrings", Parameters.Count: 0,
            DeclaringType.Scope.Name: "ZeroCSharp.MemoryCache",
            DeclaringType.FullName: "Microsoft.Extensions.Caching.Memory.MemoryCache" } &&
        call.ReturnType.FullName == call.DeclaringType.FullName &&
        call.ReturnType.Scope.Name == call.DeclaringType.Scope.Name;

    static bool StringCacheRead(MethodReference call, bool lookup) =>
        call is GenericInstanceMethod { HasThis: true,
            DeclaringType.Scope.Name: "ZeroCSharp.MemoryCache",
            DeclaringType.FullName: "Microsoft.Extensions.Caching.Memory.MemoryCache" } g &&
        g.GenericArguments.Count == 1 && g.GenericArguments[0].MetadataType == MetadataType.String &&
        g.Parameters.Count == (lookup ? 2 : 1) &&
        g.Parameters[0].ParameterType.MetadataType == MetadataType.String &&
        (lookup ? g.Name == "TryGetValue" && g.ReturnType.MetadataType == MetadataType.Boolean &&
                  g.Parameters[1].ParameterType is ByReferenceType { ElementType: GenericParameter { Position: 0 } }
                : g.Name == "Get" && g.ReturnType is GenericParameter { Position: 0 });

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
            if (name == "GetAlternateLookup" && call is GenericInstanceMethod g &&
                CharSpan(g.GenericArguments[0]) && call.DeclaringType is GenericInstanceType dictionary &&
                dictionary.GenericArguments[0].MetadataType == MetadataType.String &&
                dictionary.GenericArguments[1].MetadataType == MetadataType.Int32)
            {
                result = owner with { Receiver = TemporaryReceiver.AlternateLookup };
                return true;
            }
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
