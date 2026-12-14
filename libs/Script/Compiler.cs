using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    enum Kind : byte { Int, Bool, Array }

    struct Local
    {
        public int Start, Length;
        public Kind Type;
        public bool Mutable;
    }

    struct Block
    {
        public int Locals, Branch, Loop;
        public bool AllowElse;
    }

    // All compiler scratch space is reusable. Neither nested blocks nor
    // nested expressions cause recursive calls on the host's stack.
    readonly Local[] _names;
    readonly Block[] _blocks;
    readonly Op[] _operators;
    readonly Kind[] _types;

    public int ErrorOffset { get; private set; }

    /// <summary>Replace the current program. A failed compile disables execution.</summary>
    public ScriptStatus Compile(ReadOnlySpan<char> source)
    {
        _compiled = false;
        Value = FuelRemaining = HeapWordsUsed = ErrorOffset = 0;
        if (source.Length > MaxSourceLength)
            return Status = ScriptStatus.CompileLimitExceeded;
        var parser = new Parser(this, source);
        Status = parser.Compile();
        _compiled = Status == ScriptStatus.Ready;
        return Status;
    }

    ref struct Parser
    {
        readonly ScriptEngine _vm;
        readonly ReadOnlySpan<char> _source;
        int _start, _end, _pc, _locals, _depth, _ops, _values;
        ScriptStatus _error;

        public Parser(ScriptEngine vm, ReadOnlySpan<char> source)
        {
            _vm = vm;
            _source = source;
        }

        static bool Digit(char c) => c >= '0' && c <= '9';
        static bool Letter(char c) => c == '_' || (c >= 'a' && c <= 'z') ||
                                      (c >= 'A' && c <= 'Z');

        char Current => _start < _source.Length ? _source[_start] : '\0';

        void Next()
        {
            while (_end < _source.Length && _source[_end] is ' ' or '\t' or '\r' or '\n')
                _end++;
            _start = _end;
            if (_end == _source.Length) return;
            char c = _source[_end++];
            if (Letter(c))
            {
                while (_end < _source.Length && (Letter(_source[_end]) || Digit(_source[_end])))
                    _end++;
            }
            else if (Digit(c))
            {
                while (_end < _source.Length && Digit(_source[_end]))
                    _end++;
            }
            else if (c is '=' or '<' or '>' or '!' &&
                     _end < _source.Length && _source[_end] == '=')
                _end++;
        }

        bool Is(ReadOnlySpan<char> text)
        {
            if (_end - _start != text.Length) return false;
            for (int i = 0; i < text.Length; i++)
                if (text[i] != _source[_start + i]) return false;
            return true;
        }

        bool Take(string text)
        {
            if (!Is(text)) return false;
            Next();
            return true;
        }

        bool Fail(ScriptStatus status = ScriptStatus.SyntaxError)
        {
            _vm.ErrorOffset = _start;
            _error = status;
            return false;
        }

        bool Limit() => Fail(ScriptStatus.CompileLimitExceeded);
        bool TypeError() => Fail(ScriptStatus.TypeError);
        bool Need(string text) => Take(text) || Fail();

        bool Emit(Op op, int arg = 0)
        {
            if (_pc == _vm._code.Length) return Limit();
            _vm._code[_pc++] = new Instruction { Op = op, Arg = arg };
            return true;
        }

        int Find()
        {
            for (int i = 0; i < _locals; i++)
            {
                Local name = _vm._names[i];
                if (Is(_source.Slice(name.Start, name.Length))) return i;
            }
            return -1;
        }

        public ScriptStatus Compile()
        {
            Next();
            bool returned = false;
            while (_start < _source.Length)
            {
                if (returned) { Fail(); return _error; }
                if (Is("return") && _depth == 0) returned = true;
                if (!Statement()) return _error;
            }
            if (_depth != 0 || !returned) { Fail(); return _error; }
            return ScriptStatus.Ready;
        }

        bool Statement()
        {
            if (Take("}")) return CloseBlock();
            if (Is("while") || Is("if"))
            {
                if (_depth == _vm._blocks.Length) return Limit();
                bool loop = Is("while");
                Next();
                int begin = _pc;
                if (!Need("(") || !Expression(out Kind condition) || !Need(")") ||
                    !Need("{")) return false;
                if (condition != Kind.Bool) return TypeError();
                _vm._blocks[_depth++] = new Block {
                    Locals = _locals, Branch = _pc, Loop = loop ? begin : -1,
                    AllowElse = !loop
                };
                return Emit(Op.JumpFalse);
            }
            if (Take("return"))
            {
                if (!Expression(out Kind result) || !Need(";")) return false;
                return result == Kind.Int ? Emit(Op.Return) : TypeError();
            }
            if (Is("let") || Is("var"))
            {
                bool mutable = Is("var");
                Next();
                if (_locals == _vm._names.Length) return Limit();
                if (!Letter(Current) || Find() >= 0 || Is("input") || Is("true") ||
                    Is("false") || Is("array") || Is("if") || Is("else") ||
                    Is("while") || Is("return") || Is("var") || Is("let"))
                    return Fail();
                var local = new Local { Mutable = mutable, Start = _start, Length = _end - _start };
                Next();
                if (!Need("=") || !Expression(out local.Type) || !Need(";")) return false;
                _vm._names[_locals] = local;
                return Emit(Op.Store, _locals++);
            }

            int slot = Find();
            if (slot < 0) return Fail();
            Local target = _vm._names[slot];
            if (!target.Mutable) return TypeError();
            Next();
            bool element = Take("[");
            if (element)
            {
                if (target.Type != Kind.Array) return TypeError();
                if (!Emit(Op.Load, slot) || !Expression(out Kind index) || !Need("]"))
                    return false;
                if (index != Kind.Int) return TypeError();
            }
            if (!Need("=") || !Expression(out Kind value) || !Need(";")) return false;
            if (value != (element ? Kind.Int : target.Type)) return TypeError();
            return element ? Emit(Op.Write) : Emit(Op.Store, slot);
        }

        bool CloseBlock()
        {
            if (_depth == 0) return Fail();
            Block block = _vm._blocks[--_depth];
            _locals = block.Locals;
            if (block.Loop >= 0 && !Emit(Op.Jump, block.Loop)) return false;
            int branch = block.Branch;
            if (block.AllowElse && Take("else"))
            {
                block.AllowElse = false;
                block.Branch = _pc;
                if (!Need("{") || !Emit(Op.Jump)) return false;
                _vm._blocks[_depth++] = block;
            }
            _vm._code[branch].Arg = _pc;
            return true;
        }

        static int Precedence(Op op) => op switch
        {
            Op.Equal or Op.NotEqual => 1,
            Op.Less or Op.LessEqual or Op.Greater or Op.GreaterEqual => 2,
            Op.Add or Op.Subtract => 3,
            Op.Multiply or Op.Divide or Op.Remainder => 4,
            Op.Negate or Op.Not => 5,
            _ => 0
        };

        Op Binary() => Current switch
        {
            '+' => Op.Add, '-' => Op.Subtract, '*' => Op.Multiply,
            '/' => Op.Divide, '%' => Op.Remainder,
            '<' => Is("<=") ? Op.LessEqual : Op.Less,
            '>' => Is(">=") ? Op.GreaterEqual : Op.Greater,
            '=' when Is("==") => Op.Equal,
            '!' when Is("!=") => Op.NotEqual,
            _ => Op.Group
        };

        bool Operator(Op op)
        {
            if (_ops == _vm._operators.Length) return Limit();
            _vm._operators[_ops++] = op;
            return true;
        }

        bool Operand(Kind type, Op op, int arg = 0)
        {
            if (_values == _vm._types.Length) return Limit();
            _vm._types[_values++] = type;
            return Emit(op, arg);
        }

        bool Atom()
        {
            if (Digit(Current))
            {
                int number = 0;
                for (int i = _start; i < _end; i++)
                {
                    int digit = _source[i] - '0';
                    if (number > (int.MaxValue - digit) / 10) return Fail();
                    number = number * 10 + digit;
                }
                Next();
                return Operand(Kind.Int, Op.Constant, number);
            }
            if (Take("true")) return Operand(Kind.Bool, Op.Constant, 1);
            if (Take("false")) return Operand(Kind.Bool, Op.Constant);
            if (Take("input")) return Operand(Kind.Int, Op.Input);
            int slot = Find();
            if (slot < 0) return Fail();
            Next();
            return Operand(_vm._names[slot].Type, Op.Load, slot);
        }

        bool Reduce(Op op)
        {
            Kind[] types = _vm._types;
            if (_values == 0) return Fail();
            Kind right = types[--_values];
            if (op == Op.Array)
                return right == Kind.Int ? Operand(Kind.Array, Op.Array) : TypeError();
            if (op == Op.Not || op == Op.Negate)
                return right == (op == Op.Not ? Kind.Bool : Kind.Int)
                    ? Operand(right, op) : TypeError();
            if (_values == 0) return Fail();
            Kind left = types[--_values];
            if (op == Op.Subscript)
                return left == Kind.Array && right == Kind.Int
                    ? Operand(Kind.Int, Op.Read) : TypeError();
            if (op == Op.Equal || op == Op.NotEqual)
                return left == right && left != Kind.Array
                    ? Operand(Kind.Bool, op) : TypeError();
            if (left != Kind.Int || right != Kind.Int) return TypeError();
            return Operand(Precedence(op) == 2 ? Kind.Bool : Kind.Int, op);
        }

        // Shunting yard. Each operator is pushed and reduced once. A closing
        // delimiter at depth zero belongs to the enclosing statement.
        bool Expression(out Kind type)
        {
            type = Kind.Int;
            _ops = _values = 0;
            bool wantAtom = true;
            while (true)
            {
                if (wantAtom)
                {
                    if (Take("(")) { if (!Operator(Op.Group)) return false; }
                    else if (Take("array")) { if (!Need("(") || !Operator(Op.Array)) return false; }
                    else if (Take("-")) { if (!Operator(Op.Negate)) return false; }
                    else if (Take("!")) { if (!Operator(Op.Not)) return false; }
                    else
                    {
                        if (!Atom()) return false;
                        wantAtom = false;
                    }
                    continue;
                }
                if (Take("["))
                {
                    if (!Operator(Op.Subscript)) return false;
                    wantAtom = true;
                    continue;
                }
                Op next = Binary();
                int precedence = Precedence(next);
                while (_ops > 0)
                {
                    Op top = _vm._operators[_ops - 1];
                    if (Precedence(top) == 0 || Precedence(top) < precedence) break;
                    _ops--;
                    if (!Reduce(top)) return false;
                }
                if (precedence > 0)
                {
                    if (!Operator(next)) return false;
                    Next();
                    wantAtom = true;
                }
                else if (_ops > 0)
                {
                    Op delimiter = _vm._operators[--_ops];
                    if (!Need(delimiter == Op.Subscript ? "]" : ")")) return false;
                    if (delimiter != Op.Group && !Reduce(delimiter)) return false;
                }
                else
                {
                    if (_values != 1) return Fail();
                    type = _vm._types[0];
                    return true;
                }
            }
        }
    }
}
