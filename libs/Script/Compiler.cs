using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    internal enum Kind : byte { Int, Bool, Array, String, Record }

    struct Local
    {
        public int Start, Length, Slot;
        public Kind Type;
        public bool Mutable, Pending;
    }

    struct CallSite
    {
        public int Id, FirstValue, Commas;
    }

    readonly CallSite[] _callSites;

    enum ScopeForm : byte { None, Statement, Declare, Assign }

    struct Block
    {
        public int Locals, Branch, Loop;
        public bool AllowElse;
        public ScopeForm Scope;
        public byte ScopeId, Target;
    }

    // All compiler scratch space is reusable. Neither nested blocks nor
    // nested expressions cause recursive calls on the host's stack.
    readonly Local[] _names;
    readonly Block[] _blocks;
    readonly Op[] _operators;
    readonly Kind[] _types;

    public int ErrorOffset { get; private set; }

    /// <summary>Replace the current program. A failed compile disables execution.</summary>
    public ScriptStatus Compile(ReadOnlySpan<char> source, int maxTokens = 2048,
                                int maxInstructions = 512)
    {
        if (!BeginCompile(source.Length, maxTokens, maxInstructions)) return Status;
        var parser = new Parser(this, source, maxTokens, maxInstructions);
        if (_calls?.Input is ScriptInput fields)
        {
            if (!ValidHostName(fields.Name)) return Status = ScriptStatus.InvalidInput;
            if (Host is ScriptHost host)
                for (int i = 0; i < host.Count; i++)
                    if (host[i].Root == fields.Name) return Status = ScriptStatus.InvalidInput;
        }
        _statements = StatementOperations.Instance;
        ScriptStatus result = parser.Compile();
        return FinishCompile(result, result == ScriptStatus.Ready && Verify(parser.Count));
    }

    /// <summary>Compile a single integer expression without the statement parser.</summary>
    public ScriptStatus CompileExpression(ReadOnlySpan<char> source, int maxTokens = 2048,
                                         int maxInstructions = 512)
    {
        if (!BeginCompile(source.Length, maxTokens, maxInstructions)) return Status;
        var parser = new Parser(this, source, maxTokens, maxInstructions);
        ScriptStatus result = parser.CompileExpression();
        return FinishCompile(result, result == ScriptStatus.Ready && VerifyExpression(parser.Count));
    }

    bool BeginCompile(int length, int tokens, int instructions)
    {
        if (Status == ScriptStatus.InHostCall) return false;
        _compiled = false;
        _usesText = false;
        _literalCount = 0;
        _calls?.Reset();
        Value = FuelRemaining = HeapWordsUsed = ErrorOffset = 0;
        _functionCount = _main = 0;
        Status = tokens < 0 || instructions < 0 ? ScriptStatus.InvalidLimits :
                 length > MaxSourceLength ? ScriptStatus.CompileLimitExceeded : ScriptStatus.Empty;
        return Status == ScriptStatus.Empty;
    }

    ScriptStatus FinishCompile(ScriptStatus result, bool verified)
    {
        if (result != ScriptStatus.Ready) return Status = result;
        if (!verified)
        {
            _calls?.Reset();
            return Status = ScriptStatus.InvalidBytecode;
        }
        _compiled = true;
        return Status = ScriptStatus.Ready;
    }

    internal static bool ValidHostName(ReadOnlySpan<char> name)
    {
        if (name.Length == 0 || name.Length > MaxSourceLength) return false;
        for (int i = 0; i < name.Length; i++)
            if (!Letter(name[i]) && (i == 0 || !Digit(name[i]))) return false;
        return !Reserved(name);
    }

    static bool Digit(char c) => c >= '0' && c <= '9';
    static bool Letter(char c) => c == '_' || (c >= 'a' && c <= 'z') ||
                                  (c >= 'A' && c <= 'Z');

    static bool Reserved(ReadOnlySpan<char> name) => name is
        "input" or "text" or "true" or "false" or "array" or "if" or "else" or
        "while" or "return" or "var" or "let" or "fn" or "int" or "await" or
        "scope" or "yield";

    ref partial struct Parser
    {
        readonly ScriptEngine _vm;
        readonly ReadOnlySpan<char> _source;
        int _start, _end, _pc, _locals, _depth, _ops, _values;
        int _tokens, _nextSlot, _reserved;
        readonly int _codeLimit;
        public int Count => _pc;
        ScriptStatus _error;

        public Parser(ScriptEngine vm, ReadOnlySpan<char> source, int tokens, int instructions)
        {
            _vm = vm;
            _source = source;
            _tokens = tokens;
            _codeLimit = Math.Min(vm._code.Length, instructions);
        }

        char Current => _start < _source.Length ? _source[_start] : '\0';

        void Next()
        {
            while (_end < _source.Length && _source[_end] is ' ' or '\t' or '\r' or '\n')
                _end++;
            _start = _end;
            if (_end == _source.Length) return;
            if (_tokens == 0)
            {
                Limit();
                _start = _end = _source.Length;
                return;
            }
            _tokens--;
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
            else if (c is '-' or '=' && _end < _source.Length && _source[_end] == '>')
                _end++;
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
            if (_error != ScriptStatus.Empty) return false;
            _vm.ErrorOffset = _start;
            _error = status;
            return false;
        }

        bool Limit() => Fail(ScriptStatus.CompileLimitExceeded);
        bool TypeError() => Fail(ScriptStatus.TypeError);
        bool Need(string text) => Take(text) || Fail();

        bool Emit(Op op, int arg = 0)
        {
            if (_pc == _codeLimit) return Limit();
            _vm._code[_pc++] = new Instruction { Op = op, Arg = arg };
            return true;
        }

        int Find()
        {
            for (int i = 0; i < _locals; i++)
            {
                Local name = _vm._names[i];
                if (name.Pending) continue;
                if (Is(_source.Slice(name.Start, name.Length))) return i;
                if (name.Type == Kind.Record) i += name.Slot; // Skip private fields.
            }
            return -1;
        }

        int FindFunction()
        {
            for (int i = 0; i < _vm._functionCount; i++)
            {
                Function fn = _vm._functions[i];
                if (Is(_source.Slice(fn.Start, fn.Length))) return i;
            }
            return -1;
        }

        int FindHost()
        {
            var host = _vm.Host;
            if (host != null)
                for (int i = 0; i < host.Count; i++)
                    if (Is(host[i].Root)) return i;
            return -1;
        }

        // Resolve a registered member to the same fixed table index as a
        // plain function. No receiver or member name enters the VM stack.
        bool HostCall(int id, bool awaited, ref bool wantAtom)
        {
            var host = _vm.Host!;
            var receiver = host[id].Receiver;
            if (receiver != null)
            {
                Next();
                if (!Need(".")) return false;
                while (id < host.Count && (host[id].Receiver != receiver || !Is(host[id].Name)))
                    id++;
                if (id == host.Count) return Fail();
            }
            if (host[id].IsAsync != awaited) return TypeError();
            return BeginCall(awaited ? Op.Await : Op.HostCall, id, out wantAtom);
        }

        bool Available() => Letter(Current) && Find() < 0 && FindFunction() < 0 &&
            FindHost() < 0 && !IsInputRecord() && !Reserved(_source.Slice(_start, _end - _start));

        public ScriptStatus CompileExpression()
        {
            Next();
            if (!Expression<Formula>(out Kind type) || _error != ScriptStatus.Empty) return _error;
            if (_start != _source.Length) { Fail(); return _error; }
            if (type != Kind.Int) { TypeError(); return _error; }
            return Emit(Op.Return) ? ScriptStatus.Ready : _error;
        }

        public ScriptStatus Compile()
        {
            Next();
            while (Take("fn"))
                if (!Declaration()) return _error;
            _vm._main = _pc;
            if (!Body(false)) return _error;
            return _error == ScriptStatus.Empty ? ScriptStatus.Ready : _error;
        }

        // Functions precede the main body. Install the signature before
        // parsing its body so self-calls need no second parsing pass.
        bool Declaration()
        {
            if (_vm._functionCount == _vm._functions.Length) return Limit();
            if (!Available()) return Fail();
            var fn = new Function { Start = _start, Length = _end - _start, Entry = _pc };
            Next();
            if (!Need("(")) return false;
            if (!Is(")"))
            {
                do
                {
                    if (_locals == MaxParameters) return Limit();
                    if (!Available() || Is(_source.Slice(fn.Start, fn.Length))) return Fail();
                    _vm._names[_locals] = new Local {
                        Start = _start, Length = _end - _start, Slot = _locals, Type = Kind.Int
                    };
                    _locals++;
                    Next();
                    if (!Need(":") || !Need("int")) return false;
                } while (Take(","));
            }
            if (!Need(")") || !Need("->") || !Need("int") || !Need("{")) return false;
            fn.Arity = _nextSlot = _locals;
            _vm._functions[_vm._functionCount++] = fn;
            if (!Body(true) || !Need("}")) return false;
            _nextSlot = _locals = 0;
            return true;
        }

        bool Body(bool function)
        {
            while (_start < _source.Length)
            {
                bool last = _depth == 0 && Is("return");
                if (!Statement(function)) return false;
                if (last)
                    return (function ? Is("}") : _start == _source.Length) || Fail();
            }
            return Fail();
        }

        bool Statement(bool function)
        {
            if (Take("}")) return CloseBlock();
            if (Take("scope")) return OpenScope(ScopeForm.Statement);
            if (Take("yield")) return Yield();
            if (Is("while") || Is("if"))
            {
                if (_depth == _vm._blocks.Length) return Limit();
                bool loop = Is("while");
                Next();
                int begin = _pc;
                if (loop && !Label()) return false;
                if (!Need("(") || !StatementValue(out Kind condition) || !Need(")") ||
                    !Need("{")) return false;
                if (condition != Kind.Bool) return TypeError();
                _vm._blocks[_depth] = new Block {
                    Locals = _locals, Branch = _pc, Loop = loop ? begin : -1,
                    AllowElse = !loop, ScopeId = ScopeId
                };
                _depth++;
                return Emit(Op.JumpFalse);
            }
            if (Take("return"))
            {
                if (ScopeId != 0) return Fail();
                if (!StatementValue(out Kind result) || !Need(";")) return false;
                if (!function && result == Kind.String) return Emit(Op.ReturnText);
                return result == Kind.Int ? Emit(Op.Return) : TypeError();
            }
            if (Is("let") || Is("var"))
            {
                bool mutable = Is("var");
                Next();
                if (_nextSlot == _vm._names.Length || _locals == _vm._names.Length) return Limit();
                if (!Available()) return Fail();
                var local = new Local {
                    Mutable = mutable, Start = _start, Length = _end - _start
                };
                Next();
                if (!Need("=")) return false;
                if (Take("scope"))
                {
                    // Reserve the result name without exposing it to its initializer.
                    local.Pending = true;
                    _vm._names[_locals] = local;
                    return OpenScope(ScopeForm.Declare, _locals++);
                }
                if (Take("{")) return Record(local);
                if (!StatementValue(out local.Type) || !Need(";")) return false;
                if (_nextSlot == _vm._names.Length) return Limit();
                local.Slot = _nextSlot++;
                _vm._names[_locals++] = local;
                return Emit(Op.Store, local.Slot);
            }

            int name = Find();
            if (name < 0) return Fail();
            Local target = _vm._names[name];
            int slot = target.Slot;
            if (!target.Mutable) return TypeError();
            Next();
            bool element = Take("[");
            if (element)
            {
                if (target.Type != Kind.Array) return TypeError();
                _reserved = 1; // The array reference is already on the stack.
                if (!Emit(Op.Load, slot) || !Expression(out Kind index) || !Need("]"))
                    return false;
                if (index != Kind.Int) return TypeError();
                _reserved = 2; // Keep both the reference and the index.
            }
            // Only integer elements can be written through an array alias.
            // A reference assigned to an older slot could outlive its storage.
            if (!element && slot < ScopeId && target.Type is Kind.Array or Kind.String)
                return TypeError();
            if (!Need("=")) return false;
            if (!element && Take("scope")) return OpenScope(ScopeForm.Assign, name);
            if (!StatementValue(out Kind value) || !Need(";")) return false;
            _reserved = 0;
            if (value != (element ? Kind.Int : target.Type)) return TypeError();
            return element ? Emit(Op.Write) : Emit(Op.Store, slot);
        }

        bool CloseBlock()
        {
            if (_depth == 0) return Fail();
            Block block = _vm._blocks[--_depth];
            _locals = block.Locals;
            if (block.Scope != ScopeForm.None)
                return block.Scope == ScopeForm.Statement ? ExitScope(block, Op.Rewind) : Fail();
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
            return Label();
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
            '+' => Op.Add, '-' when Is("-") => Op.Subtract, '*' => Op.Multiply,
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
            if (_values == _vm._types.Length - _reserved) return Limit();
            _vm._types[_values++] = type;
            return Emit(op, arg);
        }

        bool Atom<T>(ref bool wantAtom) where T : struct, IBinding
        {
            wantAtom = false;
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
            if (Take("true")) return Operand(Kind.Bool, Op.Boolean, 1);
            if (Take("false")) return Operand(Kind.Bool, Op.Boolean);
            if (Take("input")) return Operand(Kind.Int, Op.Input);
            return T.Name(ref this, ref wantAtom);
        }

        bool IsInputRecord() => _vm._calls?.Input is ScriptInput fields && Is(fields.Name);

        bool InputField()
        {
            ScriptInput fields = _vm._calls!.Input!;
            Next();
            if (!Need(".")) return false;
            for (int i = 0; i < fields.Count; i++)
            {
                if (!Is(fields[i].Name)) continue;
                Next();
                return Operand(fields[i].Type, Op.InputField, i);
            }
            return Fail();
        }

        bool BindName(ref bool wantAtom)
        {
            if (Current == '"') return Literal();
            if (Take("text")) return Operand(Kind.String, Op.TextInput);
            if (Take("await"))
            {
                int target = FindHost();
                if (target < 0) return Fail();
                return HostCall(target, true, ref wantAtom);
            }
            if (IsInputRecord()) return InputField();
            int id = FindFunction();
            if (id >= 0) return BeginCall(Op.Call, id, out wantAtom);
            id = FindHost();
            if (id >= 0) return HostCall(id, false, ref wantAtom);
            int slot = Find();
            if (slot < 0) return Fail();
            Next();
            Local name = _vm._names[slot];
            if (name.Type == Kind.Record) return Field(slot, name.Slot);
            return Operand(name.Type, Op.Load, name.Slot);
        }

        int Arity(Op op, int id) => op == Op.Call
            ? _vm._functions[id].Arity : _vm.Host![id].Arity;

        bool EmitCall(Op op, int id) =>
            Operand(op == Op.HostCall && _vm.Host![id].Predicate ? Kind.Bool : Kind.Int, op, id);

        bool BeginCall(Op op, int id, out bool wantAtom)
        {
            wantAtom = true;
            Next();
            if (!Need("(")) return false;
            if (Take(")"))
            {
                wantAtom = false;
                return Arity(op, id) == 0 ? EmitCall(op, id) : TypeError();
            }
            if (!Operator(op)) return false;
            _vm._callSites[_ops - 1] = new CallSite { Id = id, FirstValue = _values };
            return true;
        }

        bool Argument(ref bool wantAtom)
        {
            CallSite site = _vm._callSites[_ops - 1];
            int count = site.Commas + 1;
            Op op = _vm._operators[_ops - 1];
            int arity = Arity(op, site.Id);
            if (_values != site.FirstValue + count || _vm._types[_values - 1] != Kind.Int)
                return TypeError();
            if (Take(","))
            {
                if (count >= arity) return TypeError();
                _vm._callSites[_ops - 1].Commas++;
                wantAtom = true;
                return true;
            }
            if (!Need(")")) return false;
            if (count != arity) return TypeError();
            _ops--;
            _values = site.FirstValue;
            return EmitCall(op, site.Id);
        }

        bool Reduce<T>(Op op) where T : struct, IBinding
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
            if (left == Kind.String) return T.StringOperator(ref this, op, right);
            if (op == Op.Subscript)
                return left == Kind.Array && right == Kind.Int
                    ? Operand(Kind.Int, Op.Read) : TypeError();
            if (op == Op.Equal || op == Op.NotEqual)
                return left == right && left != Kind.Array
                    ? Operand(Kind.Bool, op) : TypeError();
            if (left != Kind.Int || right != Kind.Int) return TypeError();
            return Operand(Precedence(op) == 2 ? Kind.Bool : Kind.Int, op);
        }

        // The compiler specializes the same operator loop for a formula
        // with no bindings and a full program with locals and calls.
        interface IBinding
        {
            static abstract bool StringOperator(ref Parser parser, Op op, Kind right);
            static abstract bool Member(ref Parser parser);
            static abstract bool Name(ref Parser parser, ref bool wantAtom);
            static abstract bool Argument(ref Parser parser, ref bool wantAtom);
        }

        struct Formula : IBinding
        {
            public static bool StringOperator(ref Parser parser, Op op, Kind right) => parser.Fail();
            public static bool Member(ref Parser parser) => parser.Fail();
            public static bool Name(ref Parser parser, ref bool wantAtom) => parser.Fail();
            public static bool Argument(ref Parser parser, ref bool wantAtom) => parser.Fail();
        }

        struct ProgramBody : IBinding
        {
            public static bool StringOperator(ref Parser parser, Op op, Kind right)
                => parser.StringOperator(op, right);
            public static bool Member(ref Parser parser) => parser.Member();
            public static bool Name(ref Parser parser, ref bool wantAtom)
                => parser.BindName(ref wantAtom);
            public static bool Argument(ref Parser parser, ref bool wantAtom)
                => parser.Argument(ref wantAtom);
        }

        bool Expression(out Kind type) => Expression<ProgramBody>(out type);

        // Shunting yard. Each operator is pushed and reduced once. A closing
        // delimiter at depth zero belongs to the enclosing statement.
        bool Expression<T>(out Kind type) where T : struct, IBinding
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
                    else if (!Atom<T>(ref wantAtom)) return false;
                    continue;
                }
                if (Current == '.')
                {
                    if (!T.Member(ref this)) return false;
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
                    if (!Reduce<T>(top)) return false;
                }
                if (precedence > 0)
                {
                    if (!Operator(next)) return false;
                    Next();
                    wantAtom = true;
                }
                else if (_ops > 0)
                {
                    if (_vm._operators[_ops - 1] is Op.Call or Op.HostCall or Op.Await)
                    {
                        if (!T.Argument(ref this, ref wantAtom)) return false;
                        continue;
                    }
                    Op delimiter = _vm._operators[--_ops];
                    if (!Need(delimiter == Op.Subscript ? "]" : ")")) return false;
                    if (delimiter != Op.Group && !Reduce<T>(delimiter)) return false;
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
