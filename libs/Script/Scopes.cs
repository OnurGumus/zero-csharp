namespace ZeroScript;

public sealed partial class ScriptEngine
{
    // Arrays and strings are flat rows. Move one word per unit of fuel,
    // from low to high so even overlapping copies leave unread words intact.
    // The original header may already be overwritten when Step resumes.
    void LeaveScope(int mark, bool promote)
    {
        int end = mark;
        if (promote)
        {
            int start = _stack[_sp - 1];
            int length = _heap[_position == 0 ? start : mark];
            end = Bounds.PromotionEnd(mark, start, length, HeapWordsUsed);
            if (end < 0)
            {
                Status = ScriptStatus.InvalidBytecode;
                return;
            }
            if (start > mark)
            {
                _heap[mark + _position] = _heap[start + _position];
                if (_position < length)
                {
                    _position++;
                    _ip--;
                    return;
                }
                _position = 0;
                _stack[_sp - 1] = mark;
            }
        }
        _clear = HeapWordsUsed = end;
    }

    ref partial struct Parser
    {
        // A checkpoint is a hidden local in the current call frame. Slots
        // increase throughout a body, so slot + 1 also identifies the scope
        // on branch labels. Zero denotes the enclosing function or main.
        byte ScopeId => _depth == 0 ? (byte)0 : _vm._blocks[_depth - 1].ScopeId;

        bool Label() => Emit(Op.Label, ScopeId);

        bool OpenScope(ScopeForm form, int target = 0)
        {
            if (_depth == _vm._blocks.Length || _nextSlot == _vm._names.Length)
                return Limit();
            if (!Need("{")) return false;
            int slot = _nextSlot++;
            _vm._blocks[_depth++] = new Block {
                Locals = _locals, ScopeId = (byte)(slot + 1),
                Scope = form, Target = (byte)target
            };
            return Emit(Op.Scope, slot);
        }

        bool ExitScope(Block block, Op op)
            => Emit(op, block.ScopeId - 1);

        bool Yield()
        {
            if (_depth == 0) return Fail();
            Block block = _vm._blocks[_depth - 1];
            if (block.Scope is not (ScopeForm.Declare or ScopeForm.Assign)) return Fail();
            if (!StatementValue(out Kind type) || !Need(";") || !Need("}") || !Need(";"))
                return false;
            _depth--;
            _locals = block.Locals;
            Local target = _vm._names[block.Target];
            if (block.Scope == ScopeForm.Declare)
            {
                if (_nextSlot == _vm._names.Length) return Limit();
                target.Type = type;
                target.Slot = _nextSlot++;
                target.Pending = false;
                _vm._names[block.Target] = target;
            }
            else if (target.Type != type) return TypeError();
            Op exit = type is Kind.Array or Kind.String ? Op.Promote : Op.Rewind;
            return ExitScope(block, exit) && Emit(Op.Store, target.Slot);
        }
    }
}
