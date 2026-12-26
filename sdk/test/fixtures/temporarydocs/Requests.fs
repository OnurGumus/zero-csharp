open System

// Makes a list of count numbers and adds them up.
let sumUpTo (memory: Arena) count =
    use scope = Temporary.Open(memory)
    let numbers = ResizeArray<int>()
    for i in 1 .. count do
        numbers.Add i
    let mutable sum = 0L
    for i in 0 .. numbers.Count - 1 do
        sum <- sum + int64 numbers[i]
    sum

let serve memory (count: int) =
    try
        let sum = sumUpTo memory count
        Console.Write count   // printfn would leave an object behind
        Console.Write " numbers: "
        Console.WriteLine sum
    with :? OutOfMemoryException ->
        Console.Write count
        Console.WriteLine " numbers: too many"

// All the objects one request makes go here, up to 1 MB.
let memory = Arena.Create(1024un, "request", maxCapacity = 1048576un)
for count in [ 1000; 10_000_000; 2000 ] do
    serve memory count
