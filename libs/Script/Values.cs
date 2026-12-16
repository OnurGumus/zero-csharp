namespace ZeroScript;

public sealed partial class ScriptEngine
{
    ref partial struct Parser
    {
        // The opening quote was scanned as punctuation. Consume the body
        // here so the formula parser never needs the literal scanner.
        bool Literal()
        {
            int start = _vm._literalCount;
            while (_end < _source.Length)
            {
                char c = _source[_end++];
                if (c == '"')
                {
                    int length = _vm._literalCount - start;
                    Next();
                    return Operand(Kind.String, Op.Literal, (start << 16) | length);
                }
                if (c < ' ') return Fail();
                if (c == '\\')
                {
                    if (_end == _source.Length) return Fail();
                    c = _source[_end++];
                    switch (c)
                    {
                        case '"': case '\\': break;
                        case 'n': c = '\n'; break;
                        case 'r': c = '\r'; break;
                        case 't': c = '\t'; break;
                        default: return Fail();
                    }
                }
                if (_vm._literalCount == _vm._literalCapacity ||
                    _vm._literalCount - start == MaxStringLength) return Limit();
                _vm._characters[_vm._literalCount++] = c;
            }
            return Fail();
        }

        bool StringOperator(Op op, Kind right)
        {
            if (op == Op.Subscript && right == Kind.Int) return Operand(Kind.Int, Op.CharAt);
            if (right != Kind.String) return TypeError();
            if (op == Op.Add) return Operand(Kind.String, Op.Concat);
            if (op == Op.Equal) return Operand(Kind.Bool, Op.TextEqual);
            if (op == Op.NotEqual) return Operand(Kind.Bool, Op.TextNotEqual);
            return TypeError();
        }

        bool Member()
        {
            if (_values == 0 || _vm._types[_values - 1] is not (Kind.String or Kind.Array))
                return TypeError();
            Next();
            if (!Need("length")) return false;
            _vm._types[_values - 1] = Kind.Int;
            return Emit(Op.Length);
        }

        // A record is a compile-time name followed by its fields in the
        // symbol table. Only the fields occupy runtime slots. Do not make
        // the new names visible until every initializer has been checked.
        bool Record(Local name)
        {
            if (name.Mutable) return TypeError();
            int first = _locals + 1;
            int end = first;
            do
            {
                if (end == _vm._names.Length || _nextSlot == _vm._names.Length) return Limit();
                if (!Letter(Current)) return Fail();
                for (int i = first; i < end; i++)
                {
                    Local other = _vm._names[i];
                    if (Is(_source.Slice(other.Start, other.Length))) return Fail();
                }
                var field = new Local { Start = _start, Length = _end - _start, Slot = _nextSlot++ };
                Next();
                if (!Need(":") || !Expression(out field.Type)) return false;
                if (field.Type == Kind.Array) return TypeError();
                if (!Emit(Op.Store, field.Slot)) return false;
                _vm._names[end++] = field;
            } while (Take(","));
            if (!Need("}") || !Need(";")) return false;
            name.Type = Kind.Record;
            name.Slot = end - first;
            _vm._names[_locals] = name;
            _locals = end;
            return true;
        }

        bool Field(int record, int count)
        {
            if (!Need(".")) return false;
            for (int i = 1; i <= count; i++)
            {
                Local field = _vm._names[record + i];
                if (!Is(_source.Slice(field.Start, field.Length))) continue;
                Next();
                return Operand(field.Type, Op.Load, field.Slot);
            }
            return Fail();
        }
    }
}
