using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string ReadFloats = "System.ReadOnlySpan`1<System.Single>";
    const string WriteFloats = "System.Span`1<System.Single>";
    const string Primitives = "System.Numerics.Tensors.TensorPrimitives";
    const string TensorClass = "System.Numerics.Tensors.Tensor";
    const string Table = TensorClass + "`1<System.Single>";
    const string Mask = TensorClass + "`1<System.Boolean>";
    const string TensorView = TensorClass + "Span`1<System.Single>";
    const string ReadView = "System.Numerics.Tensors.ReadOnlyTensorSpan`1<System.Single>";
    const string ReadMask = "System.Numerics.Tensors.ReadOnlyTensorSpan`1<System.Boolean>";
    const string Shape = "System.ReadOnlySpan`1<System.IntPtr>";
    const string Ranges = "System.ReadOnlySpan`1<System.Buffers.NRange>";
    const string Tables = $"System.ReadOnlySpan`1<{Table}>";
    const string GenericTable = TensorClass + "`1<!!0>";
    const string GenericRead = "System.Numerics.Tensors.ReadOnlyTensorSpan`1<!!0>";
    const string AsShape = $"System.ReadOnlySpan`1<!0> {Shape}::op_Implicit(!0[])";
    const string Destination = $"{TensorView}& modreq(System.Runtime.InteropServices.InAttribute)";
    const string Broadcast = $"({ReadView}&,{ReadView}&,{TensorView}&)";
    const string Filter = $"System.Numerics.Tensors.TensorSpan`1<!!0>& modreq(System.Runtime.InteropServices.InAttribute) {TensorClass}::FilteredUpdate<System.Single>(System.Numerics.Tensors.TensorSpan`1<!!0>&,{ReadMask}&,!!0)";

    // These are core primitives, like DateTime and ReadOnlySpan<byte>.
    // Tensor<T> is sealed. Admit only the numeric overloads below: a
    // general T could run user code or store references through a view.
    // The array, text, mask and every view stay in the round, even when
    // the original tensor belongs to the caller.
    static Value? TensorCall(MethodReference call, Value fresh)
    {
        if (call.DeclaringType.Name is not ("Tensor" or "Tensor`1" or "NIndex" or "NRange" or
            "ReadOnlySpan`1" or "Span`1" or "TensorPrimitives") ||
            !CoreSignature(call)) return null;
        switch (call.FullName)
        {
            // These operations consume numeric spans synchronously. Only
            // SoftMax writes through a span, and it writes floats.
            case $"System.Void {Primitives}::SoftMax({ReadFloats},{WriteFloats})":
            case $"System.Single {Primitives}::Max({ReadFloats})":
            case $"System.Single {Primitives}::CosineSimilarity({ReadFloats},{ReadFloats})":
            case "System.Buffers.NRange System.Buffers.NRange::get_All()":
            case "System.Buffers.NIndex System.Buffers.NIndex::op_Implicit(System.IntPtr)":
                return default(Value);
            case $"System.ReadOnlySpan`1<!0> {ReadFloats}::op_Implicit(!0[])":
            case $"System.Span`1<!0> {WriteFloats}::op_Implicit(!0[])":
            case AsShape:
            case $"System.ReadOnlySpan`1<!0> {Ranges}::op_Implicit(!0[])":
            case $"System.ReadOnlySpan`1<!0> {Tables}::op_Implicit(!0[])":
            case $"{GenericTable} {TensorClass}::Create<System.Single>(!!0[],{Shape})":
            case $"{Table} {TensorClass}::op_Addition({Table},{Table})":
            case $"{GenericTable} {TensorClass}::Transpose<System.Single>({GenericTable})":
            case $"{GenericTable} {TensorClass}::Reshape<System.Single>({GenericTable},{Shape})":
            case $"{GenericTable} {TensorClass}::Stack<System.Single>(System.ReadOnlySpan`1<{GenericTable}>)":
            case $"{GenericTable} {TensorClass}::Concatenate<System.Single>(System.ReadOnlySpan`1<{GenericTable}>)":
            case $"System.String {Table}::ToString({Shape})":
            case $"System.Numerics.Tensors.TensorSpan`1<!0> {Table}::op_Implicit({TensorClass}`1<!0>)":
            case $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {Table}::op_Implicit({TensorClass}`1<!0>)":
            case $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {Mask}::op_Implicit({TensorClass}`1<!0>)":
            case $"System.Numerics.Tensors.TensorSpan`1<!0> {Table}::AsTensorSpan()":
            case $"System.Numerics.Tensors.TensorSpan`1<!0> {Table}::AsTensorSpan({Ranges})":
            case $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {Table}::AsReadOnlyTensorSpan()":
            case $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {Table}::AsReadOnlyTensorSpan({Ranges})":
            case $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {Mask}::AsReadOnlyTensorSpan()":
                return fresh.Read();
            default: return null;
        }
    }

    static Value? TensorConstructor(MethodReference ctor, Value fresh)
    {
        if (ctor.DeclaringType.Name is not ("NIndex" or "NRange" or "ReadOnlySpan`1" or "Span`1") ||
            !CoreSignature(ctor)) return null;
        return ctor.FullName switch
        {
            "System.Void System.Buffers.NIndex::.ctor(System.IntPtr,System.Boolean)" or
                "System.Void System.Buffers.NRange::.ctor(System.Buffers.NIndex,System.Buffers.NIndex)" => default(Value),
            $"System.Void {ReadFloats}::.ctor(!0[])" or $"System.Void {WriteFloats}::.ctor(!0[])" or
            $"System.Void {Ranges}::.ctor(!0[])" or $"System.Void {Tables}::.ctor(!0[])" or
                $"System.Void {Shape}::.ctor(!0[])" => fresh.Read(),
            _ => null
        };
    }

    // Consume the addresses and their call together. There is no general
    // permission to load the address of a local or to pass it to a helper.
    static Op? TensorRead(Op first, HashSet<Op> region, HashSet<Op> targets, out bool scalar)
    {
        scalar = false;
        bool Direct(Op op) => region.Contains(op) && !targets.Contains(op);
        static string? View(Op op) => op.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            op.Operand is VariableDefinition { VariableType: var t } && CoreType(t)
            ? t.FullName : null;
        if (!region.Contains(first) || View(first) is not (TensorView or ReadView) || !Direct(first.Next)) return null;
        var next = first.Next;
        string? second = View(next);
        if (second is ReadView or ReadMask) next = next.Next;
        if (!Direct(next)) return null;
        // Broadcast two local float views into a caller-owned destination.
        // The inputs are scoped. Only floats are written, and the returned
        // reference to the destination must be discarded immediately.
        if (View(first) == ReadView && second == ReadView &&
            next.OpCode.Code is Code.Ldarga or Code.Ldarga_S &&
            next.Operand is ParameterDefinition { ParameterType: { FullName: TensorView } dest } &&
            CoreType(dest) && Direct(next.Next) &&
            next.Next is { OpCode.Code: Code.Call, Operand: MethodReference write } &&
            CoreSignature(write) && write.FullName is
                $"{Destination} {TensorClass}::Add{Broadcast}" or
                $"{Destination} {TensorClass}::Multiply{Broadcast}" &&
            Direct(next.Next.Next) && next.Next.Next.OpCode.Code == Code.Pop)
            return next.Next;
        bool load = next.OpCode.Code is Code.Ldloc or Code.Ldloc_S or Code.Ldarg or Code.Ldarg_S or
            >= Code.Ldarg_0 and <= Code.Ldloc_3;
        bool shape = load && Direct(next.Next) && next.Next.OpCode.Code == Code.Call &&
            next.Next.Operand is MethodReference { FullName: AsShape } convert && CoreSignature(convert);
        bool factor = !shape && (load || next.OpCode.Code == Code.Ldc_R4);
        if (shape) next = next.Next.Next;
        else if (factor) next = next.Next;
        if (!Direct(next) || next.OpCode.Code != Code.Call ||
            next.Operand is not MethodReference call || !CoreSignature(call)) return null;
        bool single = second == null && !factor && !shape;
        if (View(first) == TensorView)
        {
            if (single && call.FullName == $"System.Numerics.Tensors.ReadOnlyTensorSpan`1<!0> {TensorView}::op_Implicit({TensorClass}Span`1<!0>&)" ||
                second == null && factor && call.FullName == $"System.Void {TensorView}::Fill(!0)" ||
                second == ReadMask && factor && call.FullName == Filter) return next;
            return null;
        }
        scalar = single && call.FullName is $"!!0 {TensorClass}::Sum<System.Single>({GenericRead}&)" or
            $"!!0 {TensorClass}::Average<System.Single>({GenericRead}&)" or
            $"!!0 {TensorClass}::Max<System.Single>({GenericRead}&)" or
            $"System.IntPtr {TensorClass}::IndexOfMax<System.Single>({GenericRead}&)" ||
            second == ReadView && !factor && !shape && call.FullName == $"System.Single {TensorClass}::Dot({ReadView}&,{ReadView}&)";
        if (scalar ||
            second == ReadView && !factor && !shape && call.FullName == $"{Table} {TensorClass}::Add({ReadView}&,{ReadView}&)" ||
            second == null && factor && call.FullName is $"{Table} {TensorClass}::Multiply({ReadView}&,System.Single)" or
                $"{Mask} {TensorClass}::LessThan<System.Single>({GenericRead}&,!!0)" ||
            second == null && shape && call.FullName == $"{GenericRead} {TensorClass}::Reshape<System.Single>({GenericRead}&,{Shape})")
            return next;
        return null;
    }

    // F# copies the ref readonly result even for a wildcard binding.
    // Require the same byref local immediately after FilteredUpdate.
    static bool FilteredView(Op read, HashSet<Op> region, HashSet<Op> targets)
    {
        if (read.Operand is not TypeReference { FullName: TensorView } view || !CoreType(view) ||
            targets.Contains(read) || read.Previous is not { } load || targets.Contains(load) ||
            load.OpCode.Code is not (Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3) ||
            load.Previous is not { } store || targets.Contains(store) ||
            store.OpCode.Code is not (Code.Stloc or Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3) ||
            Local(store) != Local(load)) return false;
        return store.Previous is { OpCode.Code: Code.Call, Operand: MethodReference { FullName: Filter } call } op &&
            region.Contains(op) && CoreSignature(call);
    }

    static bool TensorAddress(Op op, HashSet<Op> region, HashSet<Op> targets) =>
        TensorRead(op, region, targets, out _) != null ||
        op.Previous != null && TensorRead(op.Previous, region, targets, out _) != null;
}
