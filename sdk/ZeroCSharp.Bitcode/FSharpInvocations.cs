// fsc can't run the C# InvocationGenerator. Add the same registrations to
// the SDK's private copy of the F# program, after fsc has closed the types.
// No reflection, DynamicInvoke or runtime code generation on the target.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using ZeroCSharp.Shapes;

namespace ZeroBitcode;

sealed class FSharpInvocations(ModuleDefinition module, ModuleDefinition core)
{
    const string EnumType = "System.Enum", DelegateType = "System.Delegate";

    static bool Multicast(MethodReference call) =>
        call.DeclaringType.FullName == DelegateType && call.Name is "Combine" or "Remove" or "RemoveAll";

    static bool Supported(TypeReference type, bool parameter) => type switch
    {
        IModifierType modifier => Supported(modifier.ElementType, parameter),
        ByReferenceType reference => parameter && Supported(reference.ElementType, false),
        PointerType or FunctionPointerType => false,
        _ => true
    };

    // String.Format("{0}", access) has only the box to show for itself.
    internal static bool Needed(ModuleDefinition module) =>
        module.GetMemberReferences().OfType<MethodReference>().Any(call => Multicast(call) ||
            call.DeclaringType.FullName == EnumType || call.Name == "ToString") ||
        module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Any(op => op.OpCode.Code == Code.Box && op.Operand is TypeReference { IsPrimitive: false } boxed && FormattedTypes.Boxed(boxed) is var t &&
                (t is GenericParameter || (t is not TypeSpecification && t.Resolve() is { IsEnum: true }))) ||
        FormattedTypes.Logs(module);

    public static bool Add(ModuleDefinition module, string corePath)
    {
        var enums = new Dictionary<string, TypeReference>();
        var delegates = new Dictionary<string, TypeReference>();
        void Consider(TypeReference t, bool isEnum)
        {
            if (isEnum) t = FormattedTypes.Boxed(t);
            if (t.ContainsGenericParameter || t is TypeSpecification and not GenericInstanceType ||
                (!isEnum && t.IsValueType) || t.IsPrimitive) return;
            var types = isEnum ? enums : delegates;
            string key = Reflection.Key(t);
            if (types.ContainsKey(key)) return;
            var definition = t.Resolve();
            if (definition?.BaseType?.FullName != (isEnum ? EnumType : "System.MulticastDelegate")) return;
            // A box or constrained. operand can be the only mention of
            // an external enum. Its TypeRef has no valuetype signature
            // until we write the generic RegisterNames<T> call.
            if (isEnum)
            {
                if (!t.IsValueType) t.IsValueType = true;
            }
            else
            {
                var invoke = definition.Methods.Single(m => m.Name == "Invoke");
                if (!Supported(invoke.ReturnType, false) ||
                    invoke.Parameters.Any(p => !Supported(p.ParameterType, true))) return;
            }
            types.Add(key, t);
        }

        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            var body = method.Body.Instructions;
            bool combines = body.Any(i => i.Operand is MethodReference call && Multicast(call));
            if (combines)
            {
                foreach (var p in method.Parameters) Consider(p.ParameterType, false);
                foreach (var v in method.Body.Variables) Consider(v.VariableType, false);
            }
            foreach (var op in body)
            {
                if (op.Operand is GenericInstanceMethod generic && generic.DeclaringType.FullName == EnumType)
                    foreach (var argument in generic.GenericArguments) Consider(argument, true);
                // 'string value' boxes, checks for null and then calls
                // Object.ToString. Other code can format the box later.
                // Direct calls use constrained. instead.
                if (FormattedTypes.Of(op) is { } receiver) Consider(receiver, true);

                // Combine erases both arguments to System.Delegate. fsc keeps
                // the concrete type on the constructor, locals and result cast.
                if (!combines) continue;
                switch (op.Operand)
                {
                    case TypeReference t when op.OpCode.Code is Code.Unbox_Any or Code.Castclass or Code.Isinst:
                        Consider(t, false);
                        break;
                    case MethodReference call when op.OpCode.Code == Code.Newobj:
                        Consider(call.DeclaringType, false);
                        break;
                    case MethodReference call:
                        Consider(call.ReturnType, false);
                        break;
                    case FieldReference field:
                        Consider(field.FieldType, false);
                        break;
                }
            }
        }
        foreach (var type in FormattedTypes.InGenericCode(module)) Consider(type, true);
        if (enums.Count + delegates.Count == 0) return false;
        using var core = ModuleDefinition.ReadModule(corePath);
        new FSharpInvocations(module, core).Emit(enums.Values, delegates.Values);
        return true;
    }

    TypeReference Import(string name) => module.ImportReference(core.GetType(name));

    MethodReference Register(string owner, string name, TypeReference t)
    {
        var method = core.GetType(owner).Methods.Single(m => m.Name == name);
        var closed = new GenericInstanceMethod(module.ImportReference(method));
        closed.GenericArguments.Add(t);
        return closed;
    }

    void Emit(IEnumerable<TypeReference> enums, IEnumerable<TypeReference> delegates)
    {
        var global = module.Types[0];
        var init = global.Methods.FirstOrDefault(m => m.Name == ".cctor");
        if (init == null)
        {
            init = new MethodDefinition(".cctor", MethodAttributes.Static | MethodAttributes.Private |
                MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
            global.Methods.Add(init);
            init.Body.GetILProcessor().Emit(OpCodes.Ret);
        }
        var register = new MethodDefinition("<ZeroInvocations>", MethodAttributes.Static |
            MethodAttributes.Private, module.TypeSystem.Void);
        global.Methods.Add(register);
        var il = register.Body.GetILProcessor();
        foreach (var t in enums) EnumTable(il, t);
        int id = 0;
        foreach (var t in delegates) Invoker(il, t, ++id);
        il.Emit(OpCodes.Ret);
        init.Body.Instructions.Insert(0, Op.Create(OpCodes.Call, register));
    }

    internal void EnumTable(ILProcessor il, TypeReference t)
    {
        var definition = t.Resolve();
        var fields = EnumConstant.InOrder(definition.Fields.Where(f => f.IsLiteral)
            .Select(f => (f.Name, Bits: EnumConstant.Bits(f.Constant))).ToArray());
        il.Emit(OpCodes.Ldc_I4, fields.Length);
        il.Emit(OpCodes.Newarr, module.TypeSystem.String);
        for (int i = 0; i < fields.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldstr, fields[i].Name);
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Ldc_I4, fields.Length);
        il.Emit(OpCodes.Newarr, module.TypeSystem.UInt64);
        for (int i = 0; i < fields.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldc_I8, unchecked((long)fields[i].Bits));
            il.Emit(OpCodes.Stelem_I8);
        }
        bool flags = definition.CustomAttributes.Any(a => a.AttributeType.FullName == "System.FlagsAttribute");
        il.Emit(flags ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, Register(EnumType, "RegisterNames", t));
    }

    void Invoker(ILProcessor init, TypeReference t, int id)
    {
        var type = t.Resolve();
        var invoke = type.Methods.Single(m => m.Name == "Invoke");
        var parent = core.GetType(DelegateType).NestedTypes.Single(n => n.Name == "Invocation");
        var wrapper = new TypeDefinition("", $"<ZeroInvocation{id}>", TypeAttributes.Sealed,
            module.ImportReference(parent));
        module.Types.Add(wrapper);
        var items = new ArrayType(Import(DelegateType));
        var ctor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        wrapper.Methods.Add(ctor);
        ctor.Parameters.Add(new ParameterDefinition(items));
        var il = ctor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, module.ImportReference(parent.Methods.Single(m => m.IsConstructor)));
        il.Emit(OpCodes.Ret);

        // Close the element of T& without losing the managed reference or
        // the InAttribute modifier that fsc places around an inref<T>.
        TypeReference Closed(TypeReference arg) => arg switch
        {
            ByReferenceType r => new ByReferenceType(Closed(r.ElementType)),
            RequiredModifierType m => new RequiredModifierType(module.ImportReference(m.ModifierType),
                Closed(m.ElementType)),
            OptionalModifierType m => new OptionalModifierType(module.ImportReference(m.ModifierType),
                Closed(m.ElementType)),
            _ => module.ImportReference(Reflection.Close(arg, t))
        };
        var run = new MethodDefinition("Invoke", MethodAttributes.Public, Closed(invoke.ReturnType));
        wrapper.Methods.Add(run);
        foreach (var p in invoke.Parameters)
            run.Parameters.Add(new ParameterDefinition(p.Name,
                p.Attributes & (ParameterAttributes.In | ParameterAttributes.Out), Closed(p.ParameterType)));
        il = run.Body.GetILProcessor();
        var field = module.ImportReference(parent.Fields.Single(f => f.Name == "Items"));
        var index = new VariableDefinition(module.TypeSystem.Int32);
        run.Body.Variables.Add(index);
        run.Body.InitLocals = true;
        // Keep a non-void result on the stack until we know whether
        // another handler follows. Multicast lists are never empty.
        var loop = Op.Create(OpCodes.Ldarg_0);
        var done = Op.Create(OpCodes.Ret);
        il.Append(loop);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(OpCodes.Castclass, t);
        // ldarg forwards the caller's address unchanged to every handler.
        foreach (var p in run.Parameters) il.Emit(OpCodes.Ldarg, p);
        il.Emit(OpCodes.Callvirt, Reflection.Bind(module, invoke, t));
        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, index);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Bge, done);
        if (run.ReturnType.MetadataType != MetadataType.Void) il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Br, loop);
        il.Append(done);

        var factory = new MethodDefinition("Create", MethodAttributes.Static | MethodAttributes.Assembly,
            Import(DelegateType));
        wrapper.Methods.Add(factory);
        factory.Parameters.Add(new ParameterDefinition(items));
        il = factory.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Newobj, ctor);
        il.Emit(OpCodes.Ldftn, run);
        il.Emit(OpCodes.Newobj, Reflection.Bind(module, type.Methods.Single(m => m.Name == ".ctor"), t));
        il.Emit(OpCodes.Ret);

        var registration = Register(DelegateType, "RegisterInvocation", t);
        var func = registration.Parameters[0].ParameterType;
        var callback = new MethodReference(".ctor", module.TypeSystem.Void, func) { HasThis = true };
        callback.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        callback.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
        init.Emit(OpCodes.Ldnull);
        init.Emit(OpCodes.Ldftn, factory);
        init.Emit(OpCodes.Newobj, callback);
        init.Emit(OpCodes.Call, registration);
    }
}
