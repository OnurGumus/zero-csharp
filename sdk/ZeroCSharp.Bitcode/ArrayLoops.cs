// Managed numeric kernels shared by the native and WebAssembly backends.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class ArrayLoops
{
    public record Candidate(string Symbol, string Array, int Stride, MethodDefinitionHandle Method,
        TypeDefinitionHandle Element);

    // NativeAOT's simple names only. Skip overloads, generics, explicit
    // layouts and any element type with a reference or padding.
    static string Name(MetadataReader md, TypeDefinition type)
    {
        var parent = type.GetDeclaringType();
        string prefix = parent.IsNil ? md.GetString(type.Namespace) : Name(md, md.GetTypeDefinition(parent));
        return (prefix.Length == 0 ? "" : prefix.Replace('.', '_') + "_") + md.GetString(type.Name);
    }

    // Only managed element and field access. In particular an Unsafe helper
    // could disappear during inlining, leaving IR that looks like a normal
    // field access but observes the array header or an unrelated address.
    static bool IsNumericLoop(PEReader pe, MetadataReader md, MethodDefinition method, EntityHandle element)
    {
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        if (!body.ExceptionRegions.IsEmpty) return false;
        bool sqrt = false;
        foreach (var instruction in Instruction.Decode(body.GetILBytes()!))
        {
            switch ((ILOpCode)instruction.Op)
            {
                case ILOpCode.Nop or ILOpCode.Ldarg_0 or ILOpCode.Ldarg_1:
                case >= ILOpCode.Ldloc_0 and <= ILOpCode.Stloc_3:
                case ILOpCode.Ldloc_s or ILOpCode.Stloc_s or ILOpCode.Dup:
                case ILOpCode.Ldc_i4_0 or ILOpCode.Ldc_i4_1 or ILOpCode.Ldc_r8:
                case ILOpCode.Ldlen or ILOpCode.Conv_i4 or ILOpCode.Ldind_r8 or ILOpCode.Stind_r8:
                case ILOpCode.Add or ILOpCode.Sub or ILOpCode.Mul or ILOpCode.Div:
                case ILOpCode.Br or ILOpCode.Br_s or ILOpCode.Blt or ILOpCode.Blt_s:
                case ILOpCode.Bne_un or ILOpCode.Bne_un_s or ILOpCode.Ret:
                    break;
                case ILOpCode.Ldelema:
                    if (MetadataTokens.EntityHandle(instruction.Token) != element) return false;
                    break;
                case ILOpCode.Ldflda or ILOpCode.Ldfld or ILOpCode.Stfld:
                    var field = MetadataTokens.EntityHandle(instruction.Token);
                    if (field.Kind != HandleKind.FieldDefinition ||
                        md.GetFieldDefinition((FieldDefinitionHandle)field).GetDeclaringType() != element)
                        return false;
                    break;
                case ILOpCode.Call:
                    var target = MetadataTokens.EntityHandle(instruction.Token);
                    if (target.Kind != HandleKind.MemberReference || sqrt) return false;
                    var call = md.GetMemberReference((MemberReferenceHandle)target);
                    if (call.Parent.Kind != HandleKind.TypeReference || !md.StringComparer.Equals(call.Name, "Sqrt"))
                        return false;
                    var owner = md.GetTypeReference((TypeReferenceHandle)call.Parent);
                    if (!md.StringComparer.Equals(owner.Namespace, "System") || !md.StringComparer.Equals(owner.Name, "Math"))
                        return false;
                    if (owner.ResolutionScope.Kind != HandleKind.AssemblyReference ||
                        !md.StringComparer.Equals(md.GetAssemblyReference((AssemblyReferenceHandle)owner.ResolutionScope).Name,
                            "System.Private.CoreLib") ||
                        !md.GetBlobBytes(call.Signature).AsSpan().SequenceEqual(new byte[] { 0, 1, 13, 13 }))
                        return false;
                    sqrt = true;
                    break;
                default:
                    return false;
            }
        }
        return sqrt;
    }

    public static IEnumerable<Candidate> Candidates(PEReader pe)
    {
        if (!pe.HasMetadata) yield break;
        var md = pe.GetMetadataReader();
        string assembly = md.GetString(md.GetAssemblyDefinition().Name).Replace('.', '_').Replace('-', '_');
        // The same symbol can come from A.B.C and A_B.C. Check every
        // definition, including methods with a different signature. The
        // native linker only sees the flattened name.
        string Symbol(MethodDefinition method) =>
            assembly + "_" + Name(md, md.GetTypeDefinition(method.GetDeclaringType())) + "__" + md.GetString(method.Name);
        ILookup<string, MethodDefinitionHandle>? definitions = null;
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.Static) == 0 || method.RelativeVirtualAddress == 0 ||
                (method.ImplAttributes & (MethodImplAttributes.Synchronized | MethodImplAttributes.NoOptimization)) != 0)
                continue;
            // static void Run(T[] items, int iterations)
            var sig = md.GetBlobReader(method.Signature);
            if (sig.RemainingBytes < 7 || sig.ReadByte() != 0 || sig.ReadCompressedInteger() != 2
                || sig.ReadByte() != 1 || sig.ReadByte() != 0x1d || sig.ReadByte() != 0x11)
                continue;
            var element = sig.ReadTypeHandle();
            if (element.Kind != HandleKind.TypeDefinition || sig.RemainingBytes != 1 || sig.ReadByte() != 8)
                continue;
            var type = md.GetTypeDefinition((TypeDefinitionHandle)element);
            if ((type.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.SequentialLayout
                || !type.GetLayout().IsDefault || type.GetGenericParameters().Count != 0)
                continue;
            var fields = type.GetFields().Select(md.GetFieldDefinition)
                .Where(f => (f.Attributes & FieldAttributes.Static) == 0).ToArray();
            if (fields.Length is < 2 or > 16 ||
                fields.Any(f => !md.GetBlobBytes(f.Signature).AsSpan().SequenceEqual(new byte[] { 6, 13 })))
                continue;
            var owner = md.GetTypeDefinition(method.GetDeclaringType());
            if (owner.GetGenericParameters().Count != 0 || !IsNumericLoop(pe, md, method, element))
                continue;
            string symbol = Symbol(method);
            definitions ??= md.MethodDefinitions.ToLookup(h => Symbol(md.GetMethodDefinition(h)));
            if (definitions[symbol].Count() != 1) continue;
            string array = assembly + "_" + Name(md, type);
            if (Regex.IsMatch(symbol, @"^[A-Za-z_][A-Za-z0-9_]*$") && Regex.IsMatch(array, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                yield return new(symbol, array, fields.Length * 8, handle, (TypeDefinitionHandle)element);
        }
    }
}
