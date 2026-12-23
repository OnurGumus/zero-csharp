#if !ZERO_DOTNET
#nullable enable annotations
namespace System.Runtime.CompilerServices
{
    // Called by the SDK's generated code. The callback is synchronous and
    // state points to the enclosing method's stack, never a boxed closure.
    public static class ExceptionRegion
    {
        // A shared generic method can have a two-word function pointer.
        // Only a managed call knows how to pass its instantiation argument.
        private struct GenericCall
        {
            internal unsafe delegate*<void*, void> Body;
            internal unsafe void* State;
        }

        private static unsafe void Invoke(void* context)
        {
            GenericCall* call = (GenericCall*)context;
            // SAFETY: ProtectGeneric keeps the callback and state on its stack.
            unsafe { call->Body(call->State); }
        }

        public static unsafe Exception? ProtectGeneric(delegate*<void*, void> body, void* state)
        {
            // SAFETY: Protect completes synchronously.
            unsafe
            {
                GenericCall call = new GenericCall { Body = body, State = state };
                return Protect(&Invoke, &call);
            }
        }

        public static unsafe Exception? Protect(delegate*<void*, void> body, void* state)
        {
            // An internal mark leaves locks, handles and Catch.Defer with
            // their public owner. A handler may still need them.
            CatchFrame mark = default;
            mark.Kind = CatchKind.Region;
            Catch.Recovery recovery = default;
            // SAFETY: the callback and its state cannot outlive this mark.
            unsafe
            {
                ScratchCheckpoint scratch = default;
                recovery.Capture(&scratch);
                CatchFrames.Run(&mark, body, state);
                if (mark.Exception != null)
                    recovery.RestoreAllocator();
                recovery.RestoreScratch(&scratch, mark.Exception != null);
            }
            return mark.Exception;
        }

        // The generated IL ends the path with throw, even though Resume
        // always jumps to an outer mark or ends the program.
        public static Exception Resume(Exception error)
        {
            CatchFrames.Resume(error);
            return error;
        }
    }
}
#endif
