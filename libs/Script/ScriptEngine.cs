#nullable enable
using System;

namespace ZeroScript;

public enum ScriptStatus
{
    Empty, Ready, Running, Completed, InvalidLimits, SyntaxError, TypeError,
    CompileLimitExceeded, StackLimitExceeded, MemoryLimitExceeded,
    FuelExhausted, IndexOutOfRange, ArithmeticError, InvalidBytecode, CallDepthExceeded,
    PermissionDenied, InHostCall, HostError, InvalidInput,
    AwaitingHost, Canceled, TimedOut, AsyncCallLimitExceeded
}

internal enum Op : byte
{
    Constant, Boolean, Input, Load, Store, Array, Read, Write, Label, Jump, JumpFalse, Call, HostCall, InputField, Await, Return,
    Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual,
    Add, Subtract, Multiply, Divide, Remainder, Negate, Not,
    Literal, TextInput, Concat, TextEqual, TextNotEqual, Length, CharAt, ReturnText,
    Scope, Rewind, Promote,
    // Parser delimiters only.
    Group, Subscript
}

internal struct Instruction
{
    public Op Op;
    public int Arg;
}

/// <summary>
/// One reusable compiler and VM per host execution context. Single owner.
/// Only Compile can write the private instruction stream.
/// </summary>
public sealed partial class ScriptEngine
{
    public const int MaxSourceLength = 4096;
    public const int MaxHeapWords = 1024;
    public const int MaxStackSlots = 64;

    public const int MaxCallDepth = 16;
    const int MaxParameters = 4;

    internal struct Function
    {
        public int Start, Length, Entry, Arity;
    }

    readonly Function[] _functions;
    readonly int[] _returns;
    int _main, _functionCount, _depth, _base, _callLimit;

    readonly Instruction[] _code;
    readonly int[] _locals;
    readonly int[] _stack;
    readonly int[] _heap;
    int _ip, _sp, _input, _heapLimit, _stackLimit, _clear;
    bool _compiled;
    readonly HostState? _calls;
    ScriptHost? Host => _calls?.Table;

    /// <summary>Union of permissions used by the verified program.</summary>
    public uint RequiredPermissions => _calls?.Required ?? 0;

    /// <summary>Bind trusted functions to this engine and freeze their signatures.</summary>
    public ScriptEngine(ScriptHost host, bool compact = false) : this(compact)
    {
        host.Freeze();
        _calls = new BoundHost(host);
    }

    /// <summary>Compact mode reduces the fixed workspace for small machines.</summary>
    public ScriptEngine(bool compact = false)
    {
        _literalCapacity = compact ? 32 : 1024;
        _characters = new char[_literalCapacity + (compact ? 16 : MaxStringLength)];
        _code = new Instruction[compact ? 32 : 512];
        _functions = new Function[compact ? 2 : 16];
        _returns = new int[compact ? 2 : MaxCallDepth];
        _names = new Local[compact ? 4 : 32];
        _locals = new int[_names.Length * (_returns.Length + 1)];
        _stack = new int[compact ? 8 : MaxStackSlots];
        _heap = new int[compact ? 16 : MaxHeapWords];
        _incoming = new uint[_code.Length];
        _localTypes = new Kind[_names.Length];
        _blocks = new Block[compact ? 4 : 16];
        _operators = new Op[compact ? 8 : 64];
        _types = new Kind[_stack.Length];
        _callSites = new CallSite[_operators.Length];
    }

    public ScriptStatus Status { get; private set; }
    public int Value { get; private set; }
    public int FuelRemaining { get; private set; }
    public int HeapWordsUsed { get; private set; }

    /// <summary>Start a fresh execution of the last successful compilation.</summary>
    public ScriptStatus Start(int input = 0, int fuel = 100000,
                              int heapWords = MaxHeapWords,
                              int stackSlots = MaxStackSlots,
                              int callDepth = MaxCallDepth,
                              uint permissions = 0, string text = "")
        => BeginStart(input, fuel, heapWords, stackSlots, callDepth, permissions, text, false);

    ScriptStatus BeginStart(int input, int fuel, int heapWords, int stackSlots,
                            int callDepth, uint permissions, string text, bool supplied)
    {
        if (!_compiled || Status == ScriptStatus.InHostCall)
            return Status;
        Value = FuelRemaining = HeapWordsUsed = _clear = _sp = 0;
        _depth = _base = _position = 0;
        _resultLength = -1;
        _ip = _main;
        if (fuel < 0 || heapWords < 0 || heapWords > MaxHeapWords ||
            stackSlots < 0 || stackSlots > MaxStackSlots ||
            callDepth < 0 || callDepth > MaxCallDepth)
            return Status = ScriptStatus.InvalidLimits;
        if (_calls != null)
        {
            ScriptStatus access = _calls.Start(permissions, supplied);
            if (access != ScriptStatus.Running) return Status = access;
        }
        _input = input;
        _callLimit = Math.Min(callDepth, _returns.Length);
        _heapLimit = Math.Min(heapWords, _heap.Length);
        _stackLimit = Math.Min(stackSlots, _stack.Length);
        FuelRemaining = fuel;
        if (_usesText && !_statements!.Prepare(this, text)) return Status;
        // Every local has a dominating initializer. Array storage is cleared
        // before the next instruction is allowed to observe it.
        return Status = FuelRemaining == 0 ? ScriptStatus.FuelExhausted : ScriptStatus.Running;
    }

    public ScriptStatus Run() => Step(int.MaxValue);

    /// <summary>Run at most this many units. Pausing preserves the total budget.</summary>
    public ScriptStatus Step(int units)
    {
        if (Status != ScriptStatus.Running)
            return Status;
        int slice = Bounds.Slice(FuelRemaining, units);
        while (slice > 0)
        {
            if (_clear < HeapWordsUsed)
            {
                _heap[_clear++] = 0;
                slice--;
                FuelRemaining--;
            }
            else if (_code[_ip].Op is Op.HostCall or Op.InputField or Op.Await)
                _calls!.Step(this, ref slice);
            else
            {
                slice--;
                FuelRemaining--;
                Execute(_code[_ip++]);
            }
            if (Status != ScriptStatus.Running)
                return Status;
        }
        if (FuelRemaining == 0)
            Status = ScriptStatus.FuelExhausted;
        return Status;
    }

    void Push(int value)
    {
        if (_sp >= _stackLimit)
            Status = ScriptStatus.StackLimitExceeded;
        else
            _stack[_sp++] = value;
    }

    int Pop() => _stack[--_sp];

    void Allocate(int count)
    {
        int start = HeapWordsUsed;
        int first = Bounds.Reserve(start, 1, _heapLimit);
        int end = Bounds.Reserve(first, count, _heapLimit);
        if (end < 0)
        {
            Status = ScriptStatus.MemoryLimitExceeded;
            return;
        }
        _heap[start] = count;
        _clear = first;
        HeapWordsUsed = end;
        Push(start);
    }

    // A call consumes at most MaxParameters values. The verifier checks
    // each body with an empty operand stack, so the caller's operands
    // below the arguments stay untouched until the result is pushed.
    void Call(int id)
    {
        if (!Bounds.CanCall(_depth, _callLimit, _returns.Length))
        {
            Status = ScriptStatus.CallDepthExceeded;
            return;
        }
        Function function = _functions[id];
        int next = Bounds.NextFrame(_base, _names.Length, _locals.Length);
        if (next < 0)
        {
            Status = ScriptStatus.StackLimitExceeded;
            return;
        }
        _returns[_depth++] = _ip;
        _base = next;
        for (int i = function.Arity - 1; i >= 0; i--)
            _locals[_base + i] = Pop();
        _ip = function.Entry;
    }

    // Stack effects and local types are checked by the verifier. Scripts
    // cannot supply bytecode, jump destinations or raw array addresses.
    void Execute(Instruction instruction)
    {
        Op op = instruction.Op;
        int arg = instruction.Arg;
        switch (op)
        {
            case Op.Scope: case Op.Rewind: case Op.Promote:
            case Op.Literal: case Op.TextInput: case Op.Concat:
            case Op.TextEqual: case Op.TextNotEqual: case Op.Length:
            case Op.CharAt: case Op.ReturnText:
                _statements!.Execute(this, op, arg);
                return;
            case Op.Label: return;
            case Op.Boolean:
            case Op.Constant: Push(arg); return;
            case Op.Input: Push(_input); return;
            case Op.Load: Push(_locals[_base + arg]); return;
            case Op.Store: _locals[_base + arg] = Pop(); return;
            case Op.Jump: _ip = arg; return;
            case Op.JumpFalse:
                if (Pop() == 0) _ip = arg;
                return;
            case Op.Call: Call(arg); return;
            case Op.Return:
                if (_depth > 0)
                {
                    _ip = _returns[--_depth];
                    _base -= _names.Length;
                    return;
                }
                Value = Pop();
                Status = ScriptStatus.Completed;
                return;
            case Op.Negate: Push(unchecked(-Pop())); return;
            case Op.Not: Push(Pop() == 0 ? 1 : 0); return;
            case Op.Array: Allocate(Pop()); return;
            case Op.Read:
            case Op.Write:
                int value = op == Op.Write ? Pop() : 0;
                int index = Pop();
                int start = Pop();
                int address = Bounds.Element(start, _heap[start], index, HeapWordsUsed);
                if (address < 0)
                    Status = ScriptStatus.IndexOutOfRange;
                else if (op == Op.Write)
                    _heap[address] = value;
                else
                    Push(_heap[address]);
                return;
        }

        int b = Pop();
        int a = Pop();
        if ((op == Op.Divide || op == Op.Remainder) &&
            (b == 0 || (a == int.MinValue && b == -1)))
        {
            Status = ScriptStatus.ArithmeticError;
            return;
        }
        unchecked
        {
            switch (op)
            {
                case Op.Add: Push(a + b); break;
                case Op.Subtract: Push(a - b); break;
                case Op.Multiply: Push(a * b); break;
                case Op.Divide: Push(a / b); break;
                case Op.Remainder: Push(a % b); break;
                case Op.Equal: Push(a == b ? 1 : 0); break;
                case Op.NotEqual: Push(a != b ? 1 : 0); break;
                case Op.Less: Push(a < b ? 1 : 0); break;
                case Op.LessEqual: Push(a <= b ? 1 : 0); break;
                case Op.Greater: Push(a > b ? 1 : 0); break;
                case Op.GreaterEqual: Push(a >= b ? 1 : 0); break;
            }
        }
    }
}
