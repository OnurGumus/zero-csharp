// Tutorial step 4. For step 5 change Questions to 2 and Players to 2.
open System

[<Literal>]
let Questions = 6
let Players = 1

let mutable seed = 2026u

let next limit =
    seed <- seed * 1103515245u + 12345u
    int ((seed >>> 16) % uint limit)

let buffer: char[] = Array.zeroCreate 32

// docs:outcome
type Outcome =
    | Right
    | Wrong of answer: int64
    | Skipped
    | EndOfInput
// docs:end

// Asks until the answer is a number, empty, or the input ends.
let rec ask i a b =
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        EndOfInput
    elif length > buffer.Length then
        printfn "that's %d characters; answers are at most %d" length buffer.Length
        ask i a b
    else
        let answer = ReadOnlySpan<char>(buffer, 0, length).Trim()
        let mutable value = 0L
        if answer.Length = 0 then
            printfn "skipped"
            Skipped
        elif not (Int64.TryParse(answer, &value)) then
            printfn "\"%s\" isn't a number" (answer.ToString())
            ask i a b
        elif value = int64 (a + b) then
            printfn "right"
            Right
        // docs:wrong
        else
            printfn "no, it's %d" (a + b)
            Wrong value
        // docs:end

// docs:keep
[<Struct>]
type Mistake = { A: int; B: int; Answer: int64 }

let mistakes = Array.zeroCreate<Mistake> Questions
// docs:end

// docs:start
let play () =
    seed <- 2026u
    let mutable wrong = 0
    // docs:end

    // docs:record
    let remember a b answer =
        mistakes[wrong] <- { A = a; B = b; Answer = answer }
        wrong <- wrong + 1
    // docs:end

    // docs:loop
    let rec quiz i right asked =
        if i > Questions then
            right, asked
        else
            let a = next 50
            let b = next 50
            match ask i a b with
            | EndOfInput -> right, asked
            | Right -> quiz (i + 1) (right + 1) (asked + 1)
            | Wrong answer ->
                remember a b answer
                quiz (i + 1) right (asked + 1)
            | Skipped -> quiz (i + 1) right (asked + 1)
    // docs:end

    printfn "%d questions. An empty answer skips one." Questions
    let right, asked = quiz 1 0 0
    // docs:report
    printfn "%d of %d right" right asked
    if wrong > 0 then printfn "Mistakes:"
    for i in 0 .. wrong - 1 do
        let m = mistakes[i]
        printfn "  %d + %d = %d, not %d" m.A m.B (m.A + m.B) m.Answer
    right
    // docs:end

// docs:score
let perfectScores first second =
    use scope = Temporary.Open()
    let counts = Array.zeroCreate<int> (Questions + 1)
    counts[first] <- counts[first] + 1
    counts[second] <- counts[second] + 1
    counts[Questions]
// docs:end

// docs:play
let first = play ()
if Players = 2 then
    let second = play ()
    let perfect = perfectScores first second
    printfn "Perfect scores: %d" perfect
// docs:end
