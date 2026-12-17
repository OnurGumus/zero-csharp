namespace ZeroScript;

public sealed partial class ScriptEngine
{
    // Only jumps between statements are legal. Every label therefore has
    // an empty operand stack. Locals have a fixed type per slot per body.
    readonly uint[] _incoming;
    readonly Kind[] _localTypes;

    bool Verify(int count)
    {
        if (count <= 0 || count > _code.Length || _main < 0 || _main >= count ||
            (uint)_functionCount > (uint)_functions.Length)
            return false;
        for (int i = 0; i < count; i++) _incoming[i] = uint.MaxValue;

        int first = 0;
        for (int i = 0; i < _functionCount; i++)
        {
            Function fn = _functions[i];
            int end = i + 1 == _functionCount ? _main : _functions[i + 1].Entry;
            if (fn.Entry != first || end <= first || end > _main ||
                (uint)fn.Arity > MaxParameters || !VerifyBody(first, end, fn.Arity, i + 1))
                return false;
            first = end;
        }
        return first == _main && VerifyBody(_main, count, 0, _functionCount);
    }

    bool VerifyBody(int first, int end, int arity, int visible)
    {
        int sp = 0, scope = 0, depth = 0;
        uint assigned = (1u << arity) - 1, seen = assigned;
        for (int i = 0; i < arity; i++) _localTypes[i] = Kind.Int;
        for (int pc = first; pc < end; pc++)
        {
            Instruction ins = _code[pc];
            int arg = ins.Arg;
            switch (ins.Op)
            {
                case Op.Scope:
                    // The marker and every inner slot must be fresh. No
                    // instruction can load or replace a live checkpoint.
                    if (sp != 0 || depth == _blocks.Length ||
                        (uint)arg >= (uint)_localTypes.Length ||
                        (seen >> arg) != 0) return false;
                    _blocks[depth++].ScopeId = (byte)scope;
                    scope = arg + 1;
                    seen |= 1u << arg;
                    break;
                case Op.Promote:
                case Op.Rewind:
                    if (depth == 0 || arg != scope - 1 || sp > 1) return false;
                    bool reference = sp == 1 && _types[0] is Kind.Array or Kind.String;
                    if (reference != (ins.Op == Op.Promote)) return false;
                    assigned &= (1u << arg) - 1;
                    scope = _blocks[--depth].ScopeId;
                    break;
                case Op.Label:
                    if (sp != 0 || arg != scope) return false;
                    assigned &= _incoming[pc];
                    _incoming[pc] = assigned;
                    break;
                case Op.JumpFalse:
                case Op.Jump:
                    if (ins.Op == Op.JumpFalse && !Consume(ref sp, Kind.Bool)) return false;
                    if (sp != 0 || arg < first || arg >= end ||
                        _code[arg].Op != Op.Label || _code[arg].Arg != scope)
                        return false;
                    // Intersect forward paths. A back edge must preserve all
                    // assumptions already used at the loop header. Keeping
                    // even unreachable fallthrough paths is conservative.
                    if (arg < pc && (assigned & _incoming[arg]) != _incoming[arg])
                        return false;
                    _incoming[arg] &= assigned;
                    break;
                case Op.Return:
                    if (scope != 0 || sp != 1 || !Consume(ref sp, Kind.Int)) return false;
                    break;
                case Op.ReturnText:
                    if (scope != 0 || first != _main || sp != 1 ||
                        !Consume(ref sp, Kind.String)) return false;
                    break;
                case Op.Literal:
                    int length = arg & 65535;
                    if (length > MaxStringLength ||
                        Bounds.Reserve(arg >> 16, length, _literalCount) < 0 ||
                        !Produce(ref sp, Kind.String)) return false;
                    break;
                case Op.TextInput:
                    _usesText = true;
                    if (!Produce(ref sp, Kind.String)) return false;
                    break;
                case Op.Length:
                    if (sp == 0 || _types[sp - 1] is not (Kind.Array or Kind.String)) return false;
                    _types[sp - 1] = Kind.Int;
                    break;
                case Op.CharAt:
                    if (!Consume(ref sp, Kind.Int) || !Consume(ref sp, Kind.String) ||
                        !Produce(ref sp, Kind.Int)) return false;
                    break;
                case Op.TextEqual:
                case Op.TextNotEqual:
                case Op.Concat:
                    if (!Consume(ref sp, Kind.String) || !Consume(ref sp, Kind.String) ||
                        !Produce(ref sp, ins.Op == Op.Concat ? Kind.String : Kind.Bool)) return false;
                    break;
                case Op.InputField:
                    if (_calls?.Input == null || (uint)arg >= (uint)_calls.Input.Count)
                        return false;
                    var field = _calls.Input[arg];
                    if (!Produce(ref sp, field.Type)) return false;
                    _calls.Required |= field.Required;
                    _calls.UsedFields |= 1u << arg;
                    break;
                case Op.Await:
                case Op.HostCall:
                    if (_calls?.Table == null || (uint)arg >= (uint)_calls.Table.Count) return false;
                    var host = _calls.Table[arg];
                    if ((ins.Op == Op.Await) != host.IsAsync) return false;
                    for (int i = 0; i < host.Arity; i++)
                        if (!Consume(ref sp, Kind.Int)) return false;
                    if (!Produce(ref sp, host.Predicate ? Kind.Bool : Kind.Int)) return false;
                    _calls.Required |= host.Required;
                    break;
                case Op.Call:
                    if ((uint)arg >= (uint)visible) return false;
                    for (int i = 0; i < _functions[arg].Arity; i++)
                        if (!Consume(ref sp, Kind.Int)) return false;
                    if (!Produce(ref sp, Kind.Int)) return false;
                    break;
                case Op.Load:
                    if ((uint)arg >= (uint)_localTypes.Length || (assigned & (1u << arg)) == 0 ||
                        !Produce(ref sp, _localTypes[arg])) return false;
                    break;
                case Op.Store:
                    if (sp != 1 || (uint)arg >= (uint)_localTypes.Length) return false;
                    Kind type = _types[--sp];
                    uint bit = 1u << arg;
                    if (arg < scope && (type is Kind.Array or Kind.String ||
                        (assigned & bit) == 0)) return false;
                    if ((seen & bit) != 0 && _localTypes[arg] != type) return false;
                    seen |= bit;
                    assigned |= bit;
                    _localTypes[arg] = type;
                    break;
                case Op.Write:
                    if (!Consume(ref sp, Kind.Int) || !Consume(ref sp, Kind.Int) ||
                        !Consume(ref sp, Kind.Array)) return false;
                    break;
                default:
                    if (!VerifyOperator(ins, ref sp)) return false;
                    break;
            }
        }
        return _code[end - 1].Op is Op.Return or Op.ReturnText;
    }

    // The expression entry point cannot branch or access locals. Its
    // entire program is a single expression followed by exactly one return.
    bool VerifyExpression(int count)
    {
        if (count < 2 || count > _code.Length || _code[count - 1].Op != Op.Return)
            return false;
        int sp = 0;
        for (int pc = 0; pc < count - 1; pc++)
            if (!VerifyOperator(_code[pc], ref sp)) return false;
        return sp == 1 && _types[0] == Kind.Int;
    }

    bool VerifyOperator(Instruction ins, ref int sp)
    {
        int arg = ins.Arg;
        switch (ins.Op)
        {
            case Op.Constant:
            case Op.Input:
                return Produce(ref sp, Kind.Int);
            case Op.Boolean:
                return (uint)arg <= 1 && Produce(ref sp, Kind.Bool);
            case Op.Array:
                return Consume(ref sp, Kind.Int) && Produce(ref sp, Kind.Array);
            case Op.Read:
                if (!Consume(ref sp, Kind.Int) || !Consume(ref sp, Kind.Array)) return false;
                return Produce(ref sp, Kind.Int);
            case Op.Equal:
            case Op.NotEqual:
                if (sp < 2 || _types[sp - 1] is not (Kind.Int or Kind.Bool) ||
                    _types[sp - 1] != _types[sp - 2]) return false;
                sp -= 2;
                return Produce(ref sp, Kind.Bool);
            case Op.Negate:
            case Op.Not:
                if (sp == 0 || _types[sp - 1] != (ins.Op == Op.Not ? Kind.Bool : Kind.Int))
                    return false;
                return true;
            case Op.Add: case Op.Subtract: case Op.Multiply:
            case Op.Divide: case Op.Remainder:
            case Op.Less: case Op.LessEqual: case Op.Greater: case Op.GreaterEqual:
                if (!Consume(ref sp, Kind.Int) || !Consume(ref sp, Kind.Int)) return false;
                bool comparison = ins.Op is Op.Less or Op.LessEqual or Op.Greater or Op.GreaterEqual;
                return Produce(ref sp, comparison ? Kind.Bool : Kind.Int);
            default:
                return false;
        }
    }

    bool Consume(ref int sp, Kind type) => sp > 0 && _types[--sp] == type;

    bool Produce(ref int sp, Kind type)
    {
        if (sp == _types.Length) return false;
        _types[sp++] = type;
        return true;
    }
}
