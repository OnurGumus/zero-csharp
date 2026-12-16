namespace ZeroScript;

public sealed partial class ScriptEngine
{
    ref partial struct Parser
    {
        // Jumps require an empty operand stack. Recognize a whole query only
        // at a statement boundary, never inside a lambda or another expression.
        bool StatementValue(out Kind type)
        {
            type = Kind.Int;
            if (_reserved != 0 || !Letter(Current)) return Expression(out type);
            int local = Find();
            Op load = Op.Load;
            int slot;
            var look = this;
            if (local >= 0 && _vm._names[local].Type == Kind.Array)
            {
                slot = _vm._names[local].Slot;
                look.Next();
            }
            else if (IsInputRecord())
            {
                look.Next();
                if (!look.Take(".")) return Expression(out type);
                var fields = _vm._calls!.Input!;
                slot = 0;
                while (slot < fields.Count && !look.Is(fields[slot].Name)) slot++;
                if (slot == fields.Count || fields[slot].Type != Kind.Array)
                    return Expression(out type);
                load = Op.InputField;
                look.Next();
            }
            else return Expression(out type);
            if (!look.Take(".") || look.Is("length")) return Expression(out type);
            this = look;
            return Query(load, slot, out type);
        }

        // Fuse the pipeline into one ordinary, verified loop. No iterator,
        // closure, intermediate array or unmetered scan runs in the host.
        bool Query(Op load, int slot, out Kind type)
        {
            type = Kind.Int;
            int index = _nextSlot;
            if (Bounds.Reserve(index, 3, _vm._names.Length) < 0) return Limit();
            int item = index + 1, result = index + 2;
            _nextSlot += 3;
            int initial = _pc;
            if (!Emit(Op.Constant) || !Emit(Op.Store, result) ||
                !Emit(Op.Constant) || !Emit(Op.Store, index)) return false;
            int loop = _pc;
            if (!Emit(Op.Label) || !Emit(Op.Load, index) || !Emit(load, slot) ||
                !Emit(Op.Length) || !Emit(Op.Less)) return false;
            int done = _pc;
            if (!Emit(Op.JumpFalse) || !Emit(load, slot) || !Emit(Op.Load, index) ||
                !Emit(Op.Read) || !Emit(Op.Store, item) ||
                !Emit(Op.Load, index) || !Emit(Op.Constant, 1) ||
                !Emit(Op.Add) || !Emit(Op.Store, index)) return false;

            while (Is("Where") || Is("Select"))
            {
                bool filter = Is("Where");
                Next();
                if (!Need("(") || !Lambda(item, filter ? Kind.Bool : Kind.Int) ||
                    !Emit(filter ? Op.JumpFalse : Op.Store, filter ? loop : item) ||
                    !Need(".")) return false;
            }

            bool sum = Is("Sum"), count = Is("Count"), all = Is("All");
            if (!sum && !count && !all && !Is("Any")) return Fail();
            Next();
            if (!Need("(")) return false;
            if (!Take(")"))
            {
                if (!Lambda(item, sum ? Kind.Int : Kind.Bool)) return false;
                if (all && !Emit(Op.Not)) return false;
                if (!Emit(sum ? Op.Store : Op.JumpFalse, sum ? item : loop)) return false;
            }
            else if (all) return TypeError();

            if (sum || count)
            {
                if (!Emit(Op.Load, result) || !Emit(sum ? Op.Load : Op.Constant, sum ? item : 1) ||
                    !Emit(Op.Add) || !Emit(Op.Store, result) || !Emit(Op.Jump, loop)) return false;
            }
            else
            {
                // Any stops on its first match. All stops on its first miss.
                type = Kind.Bool;
                _vm._code[initial] = new Instruction { Op = Op.Boolean, Arg = all ? 1 : 0 };
                if (!Emit(Op.Boolean, all ? 0 : 1) || !Emit(Op.Store, result)) return false;
            }
            _vm._code[done].Arg = _pc;
            return Emit(Op.Label) && Emit(Op.Load, result);
        }

        bool Lambda(int item, Kind expected)
        {
            bool grouped = Take("(");
            if (_locals == _vm._names.Length) return Limit();
            if (!Available()) return Fail();
            _vm._names[_locals++] = new Local {
                Start = _start, Length = _end - _start, Slot = item, Type = Kind.Int
            };
            Next();
            if (grouped && !Need(")")) return false;
            if (!Need("=>") || !Expression(out Kind actual) || !Need(")")) return false;
            _locals--;
            return actual == expected || TypeError();
        }
    }
}
