// [Comptime] on a class or struct: its static fields are worked out while
// the program is compiled, and the build fails if they can't be.
//
//   [Comptime]
//   static class Squares
//   {
//       public static readonly int[] Table = Make();
//       static int[] Make()
//       {
//           var t = new int[256];
//           for (int i = 0; i < t.Length; i++) t[i] = i * i;
//           return t;
//       }
//   }
//
// The native compiler (ILC) runs a type's static constructor while it
// compiles, when it can, and stores the statics it filled in as data: the
// program starts with them in place, runs no code for them, and the table
// above takes no heap. When it can't, it compiles the static constructor and
// says nothing, and the code runs the first time the type is used. With
// [Comptime], the SDK reports that as ZERO017 (in Sdk.targets'
// ZeroNativeBuild) instead.
//
// ILC's interpreter stops at ^, >>, >>> and ~, arrays of references
// (string[]), formatting, native calls, pointers, more than 100,000 IL
// instructions, and arrays of more than 8,192 elements. ZERO017 quotes its
// reason (bflat --verbose). Within that, loops, calls, arrays of numbers and
// structs, lambdas and string literals are fine.
//
// Checked in optimized SDK builds (Release; ILC runs nothing while
// compiling unoptimized code, so Debug isn't checked), on the targets bflat
// compiles itself: not the C64 and the microcontrollers, which NativeAOT-LLVM
// compiles. In F# ([<Comptime>]) a type with static values always fails:
// fsc sets them from its file's startup class, which stores into other
// types' statics, and ILC won't run that. Elsewhere, and on .NET, the
// attribute does nothing.
[System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct,
    Inherited = false)]
public sealed class ComptimeAttribute : System.Attribute
{
}
