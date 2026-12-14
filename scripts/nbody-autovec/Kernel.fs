namespace NBodySample

[<Struct; NoEquality; NoComparison>]
type Body =
    val mutable X: float
    val mutable Y: float
    val mutable Z: float
    val mutable Vx: float
    val mutable Vy: float
    val mutable Vz: float
    val mutable Mass: float

module Kernel =
    let advance (bodies: Body[]) (steps: int) =
        let dt = 0.01
        for _ = 1 to steps do
            for i = 0 to bodies.Length - 1 do
                // Refer to the array elements so velocity updates persist.
                let a = &bodies[i]
                for j = i + 1 to bodies.Length - 1 do
                    let b = &bodies[j]
                    let x = a.X - b.X
                    let y = a.Y - b.Y
                    let z = a.Z - b.Z
                    let d2 = x*x + y*y + z*z
                    let scale = dt / (d2 * sqrt d2)
                    let fromB = b.Mass * scale
                    let fromA = a.Mass * scale
                    a.Vx <- a.Vx - x * fromB
                    a.Vy <- a.Vy - y * fromB
                    a.Vz <- a.Vz - z * fromB
                    b.Vx <- b.Vx + x * fromA
                    b.Vy <- b.Vy + y * fromA
                    b.Vz <- b.Vz + z * fromA

            for i = 0 to bodies.Length - 1 do
                let a = &bodies[i]
                a.X <- a.X + a.Vx * dt
                a.Y <- a.Y + a.Vy * dt
                a.Z <- a.Z + a.Vz * dt
