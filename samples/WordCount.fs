// The same input and output as WordCount.cs. Run this as Program.fs with
// dotnet run -p:ZeroTarget=wasm < notes.txt, or omit the flag to run natively.

// docs:count
open System

[<EntryPoint>]
let main _ =
    let mutable lines = 0
    let mutable words = 0
    let mutable chars = 0
    let mutable inWord = false
    let mutable c = Console.Read()
    while c >= 0 do
        chars <- chars + 1
        if char c = '\n' then lines <- lines + 1
        if Char.IsWhiteSpace(char c) then
            inWord <- false
        elif not inWord then
            inWord <- true
            words <- words + 1
        c <- Console.Read()
    printfn "%d lines, %d words, %d chars" lines words chars
    if chars = 0 then 1 else 0
// docs:end
