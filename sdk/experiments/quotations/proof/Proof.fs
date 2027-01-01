module Proof

// Three steps of x -> 3*x + 1, with ordinary Int32 wraparound.
[<Prove>]
let threeSteps (x: int) = Kernel.run x = 27 * x + 13
