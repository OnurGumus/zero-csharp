#nullable enable annotations
using System.Runtime.CompilerServices;

namespace System.Runtime
{
    // Objects that the C# compiler makes the first time the code runs, and
    // keeps in hidden static fields: the delegate of a lambda that captures
    // nothing, or of a static method used as a delegate, and the array behind
    // some constant ReadOnlySpans.
    //
    //   if (<>c.<>9__0 == null)
    //       <>c.<>9__0 = new Func<int, int>(<>c.<>9.Main);
    //
    // If that first time is inside an object scope (lib/Arena.cs), the object
    // would go in the scope's arena, and the field would point at freed memory
    // after it. The program can neither see the field nor change where the
    // object goes. So the build puts a call to NextObject where such an object
    // is about to be made: bflat does it for native programs
    // (CompilerCacheILProvider.cs in the fork), zero-bitcode for the targets
    // that go through LLVM bitcode (sdk/ZeroCSharp.Bitcode/CompilerCaches.cs).
    public static class CompilerCache
    {
        // False until a scope opens. Nothing sets it in a program without
        // object scopes, so ILC drops the calls there.
        private static bool s_scopes;

        // False until MakeNextOnHeap is called, so that a program without
        // such objects doesn't look for its mark.
        internal static bool s_asked;

        // Whether a thread can have a mark. s_asked is enough for the answer,
        // but not for the size: ILC sees its write in MakeNextOnHeap before
        // it drops the calls to that. s_scopes makes it drop this, too.
        internal static bool Asked
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_scopes && s_asked;
        }

        /// <summary>From here on, objects may go to an arena that is freed (lib/Arena.cs calls it).</summary>
        public static void ScopeOpened() => s_scopes = true;

        /// <summary>The next object this thread makes goes to the heap, where it lasts for the whole program.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void NextObject()
        {
            if (s_scopes)
                ObjectAllocator.MakeNextOnHeap();
        }
    }
}
