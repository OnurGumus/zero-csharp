using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

sealed partial class Reflection
{
    TypeReference SystemType(string name) => module.ImportReference(core.GetType("System." + name));

    MethodReference Helper(string name) => module.ImportReference(
        api.GetType("Zero.Reflection.Reflect").Methods.Single(m => m.Name == name));

    MethodReference TypeMethod(string name) => module.ImportReference(
        core.GetType("System.Type").Methods.Single(m => m.Name == name));

    void EmitType(ILProcessor il, TypeReference type)
    {
        il.Emit(OpCodes.Ldtoken, module.ImportReference(type));
        il.Emit(OpCodes.Call, TypeMethod("GetTypeFromHandle"));
    }

    MethodDefinition NewFactory(string name, TypeReference result)
    {
        var table = new TypeDefinition("", "<Zero" + name + ">",
            TypeAttributes.Abstract | TypeAttributes.Sealed, SystemType("Object"));
        module.Types.Add(table);
        var create = new MethodDefinition("Create", MethodAttributes.Assembly | MethodAttributes.Static, result);
        table.Methods.Add(create);
        return create;
    }

    MethodDefinition Dispatch(Query kind)
    {
        var cases = known.Values.Select(t => (Target: t, Create: Factory(kind, t))).ToArray();
        var dispatch = NewFactory(kind + "Dispatch", cases[0].Create.ReturnType);
        dispatch.Parameters.Add(new ParameterDefinition(SystemType("Type")));
        var il = dispatch.Body.GetILProcessor();
        foreach (var (target, create) in cases)
        {
            var next = Mono.Cecil.Cil.Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg_0);
            EmitType(il, target);
            il.Emit(OpCodes.Call, TypeMethod("op_Equality"));
            il.Emit(OpCodes.Brfalse, next);
            il.Emit(OpCodes.Call, create);
            il.Emit(OpCodes.Ret);
            il.Append(next);
        }
        il.Emit(OpCodes.Call, Helper("UnknownType"));
        il.Emit(OpCodes.Throw);
        return dispatch;
    }

    MethodDefinition Factory(Query kind, TypeReference target)
    {
        var key = (kind, Key(target));
        if (factories.TryGetValue(key, out var cached)) return cached;
        string descriptor = kind switch
        {
            Query.TypeInfo => "TypeDescriptor",
            Query.Properties => "Property",
            Query.Methods => "Method",
            Query.Constructors => "Constructor",
            Query.UnionCases => "UnionCase",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var ctor = module.ImportReference(api.GetType("Zero.Reflection." + descriptor)
            .Methods.Single(m => m.IsConstructor && !m.IsStatic));
        var create = NewFactory(kind.ToString() + factories.Count, kind == Query.TypeInfo
            ? ctor.DeclaringType : new ArrayType(ctor.DeclaringType));
        factories.Add(key, create);
        var il = create.Body.GetILProcessor();
        if (kind == Query.TypeInfo)
        {
            var definition = target.Resolve();
            EmitType(il, target);
            il.Emit(OpCodes.Ldstr, definition.Name);
            if (definition.BaseType == null) il.Emit(OpCodes.Ldnull);
            else EmitType(il, Close(definition.BaseType, target));
            EmitTypes(il, Interfaces(target).ToArray());
            il.Emit(OpCodes.Newobj, ctor);
            il.Emit(OpCodes.Ret);
            return create;
        }
        var members = Members(kind, target).OrderBy(m => m.Tag).ToArray();
        il.Emit(OpCodes.Ldc_I4, members.Length);
        il.Emit(OpCodes.Newarr, ctor.DeclaringType);
        for (int i = 0; i < members.Length; i++)
        {
            var member = members[i];
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            if (kind != Query.Constructors) il.Emit(OpCodes.Ldstr, member.Name);
            if (kind == Query.Properties)
            {
                EmitType(il, member.Result);
                EmitCallback(il, ctor.Parameters[2].ParameterType, member, kind, i);
                if (member.Setter == null) il.Emit(OpCodes.Ldnull);
                else EmitCallback(il, ctor.Parameters[3].ParameterType, member, kind, i, setter: true);
            }
            else
            {
                if (kind == Query.Methods)
                {
                    EmitType(il, member.Owner);
                    EmitType(il, member.Result);
                    il.Emit(OpCodes.Ldc_I4, member.Method.IsStatic ? 1 : 0);
                }
                if (kind == Query.UnionCases) il.Emit(OpCodes.Ldc_I4, member.Tag);
                EmitTypes(il, member.Parameters);
                EmitCallback(il, ctor.Parameters[^1].ParameterType, member, kind, i);
            }
            il.Emit(OpCodes.Newobj, ctor);
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Ret);
        return create;
    }

    void EmitTypes(ILProcessor il, TypeReference[] types)
    {
        il.Emit(OpCodes.Ldc_I4, types.Length);
        il.Emit(OpCodes.Newarr, SystemType("Type"));
        for (int i = 0; i < types.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            EmitType(il, types[i]);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    internal static MethodReference Bind(ModuleDefinition module, MethodDefinition method, TypeReference owner)
    {
        var original = module.ImportReference(method);
        if (owner is not GenericInstanceType) return original;
        var bound = new MethodReference(original.Name, original.ReturnType, module.ImportReference(owner))
        {
            HasThis = original.HasThis
        };
        foreach (var parameter in original.Parameters)
            bound.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        return bound;
    }

    // zerocore cannot box or unbox Nullable<T> directly. Only T crosses
    // the object boundary, including when a closed generic supplied T?.
    static TypeReference? NullableElement(TypeReference type) =>
        type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } nullable
            ? nullable.GenericArguments[0] : null;

    void ConvertValue(ILProcessor il, string helper, TypeReference type)
    {
        var convert = new GenericInstanceMethod(Helper(helper));
        convert.GenericArguments.Add(module.ImportReference(type));
        il.Emit(OpCodes.Call, convert);
    }

    void ConvertArgument(ILProcessor il, TypeReference type)
    {
        if (NullableElement(type) is { } element)
            ConvertValue(il, "NullableArgument", element);
        else
            ConvertValue(il, "Argument", type);
    }

    // Match the descriptor delegate exactly. The call itself has its
    // original typed signature, including for virtual/interface dispatch.
    void EmitCallback(ILProcessor factory, TypeReference callback, Member member,
                      Query kind, int index, bool setter = false)
    {
        var obj = SystemType("Object");
        var action = new MethodDefinition((setter ? "Write" : "Invoke") + index,
            MethodAttributes.Private | MethodAttributes.Static, setter ? SystemType("Void") : obj);
        action.Parameters.Add(new ParameterDefinition(obj));
        if (setter || kind != Query.Properties)
            action.Parameters.Add(new ParameterDefinition(setter ? obj : new ArrayType(obj)));
        factory.Body.Method.DeclaringType.Methods.Add(action);
        var il = action.Body.GetILProcessor();
        var method = setter ? member.Setter! : member.Method;
        if (!method.IsStatic && !method.IsConstructor)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, module.ImportReference(member.Owner));
        }
        if (setter)
        {
            il.Emit(OpCodes.Ldarg_1);
            ConvertArgument(il, member.Result);
        }
        for (int i = 0; i < member.Parameters.Length; i++)
        {
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldelem_Ref);
            ConvertArgument(il, member.Parameters[i]);
        }
        il.Emit(method.IsConstructor ? OpCodes.Newobj : method.IsStatic ? OpCodes.Call : OpCodes.Callvirt,
                Bind(module, method, member.Owner));
        if (!setter && !method.IsConstructor)
        {
            if (member.Result.MetadataType == MetadataType.Void) il.Emit(OpCodes.Ldnull);
            else if (NullableElement(member.Result) is { } element)
                ConvertValue(il, "NullableResult", element);
            else if (member.Result.IsValueType) il.Emit(OpCodes.Box, module.ImportReference(member.Result));
        }
        il.Emit(OpCodes.Ret);

        var ctor = new MethodReference(".ctor", SystemType("Void"), callback) { HasThis = true };
        ctor.Parameters.Add(new ParameterDefinition(obj));
        ctor.Parameters.Add(new ParameterDefinition(SystemType("IntPtr")));
        factory.Emit(OpCodes.Ldnull);
        factory.Emit(OpCodes.Ldftn, action);
        factory.Emit(OpCodes.Newobj, ctor);
    }
}
