module Greeting

// ZERO is set in every ZeroCSharp.Sdk build, ZERO_DOTNET in the .NET one.
// (F# has no #error: a type error stops the build instead.)
#if !ZERO
let private zeroMissing : int = "ZERO isn't defined in a ZeroCSharp.Sdk build"
#endif

[<NoThrow>]
let private targetName () =
#if ZERO_DOTNET
    "on .NET"
#else
    "on zero"
#endif

let hello (name: string) = "hello " + name + " " + targetName ()
