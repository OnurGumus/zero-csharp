#nullable enable
using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    public const int MaxStringLength = 256;

    // Literal pool followed by a separate buffer for the current result.
    readonly char[] _characters;
    readonly int _literalCapacity;
    int _literalCount, _position, _resultLength;
    bool _usesText;
    StringRuntime? _strings;

    public bool HasTextValue => Status == ScriptStatus.Completed && _resultLength >= 0;

    /// <summary>Valid until the next Start or compilation on this engine.</summary>
    public ReadOnlySpan<char> TextValue => HasTextValue
        ? new ReadOnlySpan<char>(_characters, _literalCapacity, _resultLength) : default;

    // Only the statement compiler binds these operations. This keeps the
    // standalone formula evaluator small enough for constrained targets.
    abstract class StringRuntime
    {
        internal abstract bool Prepare(ScriptEngine vm, string text);
        internal abstract void Execute(ScriptEngine vm, Op op, int arg);
    }

    sealed class StringOperations : StringRuntime
    {
        internal static readonly StringOperations Instance = new StringOperations();

        // Snapshot text once at Start. Never retain a caller-owned reference
        // across slices. All TextInput instructions refer to the first header.
        internal override bool Prepare(ScriptEngine vm, string text)
        {
            if (text is null)
            {
                vm.Status = ScriptStatus.InvalidLimits;
                return false;
            }
            int end = Bounds.StringEnd(0, text.Length, 0, MaxStringLength, vm._heapLimit);
            if (end < 0)
            {
                vm.Status = ScriptStatus.MemoryLimitExceeded;
                return false;
            }
            if (end > vm.FuelRemaining)
            {
                vm.FuelRemaining = 0;
                vm.Status = ScriptStatus.FuelExhausted;
                return false;
            }
            vm.FuelRemaining -= end;
            vm._heap[0] = text.Length;
            for (int i = 0; i < text.Length; i++) vm._heap[1 + i] = text[i];
            vm._clear = vm.HeapWordsUsed = end;
            return true;
        }

        // First unit checks the operation and reserves its destination.
        // Every subsequent unit copies or compares one UTF-16 code unit.
        // Keep the operands in place until the last unit, even across Step.
        internal override void Execute(ScriptEngine vm, Op op, int arg)
        {
            int[] heap = vm._heap;
            if (op == Op.TextInput) { vm.Push(0); return; }
            if (op == Op.Length) { vm.Push(heap[vm.Pop()]); return; }
            if (op == Op.CharAt)
            {
                int index = vm.Pop(), start = vm.Pop();
                int address = Bounds.Element(start, heap[start], index, vm.HeapWordsUsed);
                if (address < 0) vm.Status = ScriptStatus.IndexOutOfRange;
                else vm.Push(heap[address]);
                return;
            }

            int pos = vm._position;
            if (op == Op.ReturnText)
            {
                int start = vm._stack[vm._sp - 1];
                if (pos > 0) vm._characters[vm._literalCapacity + pos - 1] = (char)heap[start + pos];
                if (pos == heap[start])
                {
                    vm._resultLength = pos;
                    vm.Status = ScriptStatus.Completed;
                    return;
                }
            }
            else if (op == Op.TextEqual || op == Op.TextNotEqual)
            {
                int a = vm._stack[vm._sp - 2], b = vm._stack[vm._sp - 1];
                bool same = heap[a + pos] == heap[b + pos]; // At zero compare lengths.
                if (!same || pos == heap[a])
                {
                    vm._sp -= 2;
                    vm.Push(same == (op == Op.TextEqual) ? 1 : 0);
                    vm._position = 0;
                    return;
                }
            }
            else if (Build(vm, op == Op.Literal, arg, pos))
                return;

            vm._position++;
            vm._ip--;
        }

        // A partially written string is always the last object in the heap.
        // Neither its address nor its contents are visible until completion.
        static bool Build(ScriptEngine vm, bool literal, int arg, int pos)
        {
            int[] heap = vm._heap;
            int a = literal ? 0 : vm._stack[vm._sp - 2];
            int b = literal ? 0 : vm._stack[vm._sp - 1];
            int left = literal ? arg & 65535 : heap[a];
            int right = literal ? 0 : heap[b];
            if (pos == 0)
            {
                int start = vm.HeapWordsUsed;
                int end = Bounds.StringEnd(start, left, right, MaxStringLength, vm._heapLimit);
                if (end < 0)
                {
                    vm.Status = ScriptStatus.MemoryLimitExceeded;
                    return true;
                }
                heap[start] = left + right;
                vm._clear = vm.HeapWordsUsed = end;
            }
            int length = left + right;
            int dest = Bounds.StringStart(vm.HeapWordsUsed, length);
            if (pos > 0)
                heap[dest + pos] = literal ? vm._characters[(arg >> 16) + pos - 1]
                    : pos <= left ? heap[a + pos] : heap[b + pos - left];
            if (pos == length)
            {
                if (!literal) vm._sp -= 2;
                vm.Push(dest);
                vm._position = 0;
                return true;
            }
            return false;
        }
    }
}
