open System
open System.Threading.Channels
open System.Threading.Tasks

// Sends 1..10 and closes; the reader's loop ends there.
let produce (channel: Channel<int>) =
    task {
        for i in 1 .. 10 do
            do! channel.Writer.WriteAsync(i)
        channel.Writer.Complete()
    }

let consume (channel: Channel<int>) =
    task {
        let mutable sum = 0
        let mutable more = true
        while more do
            let! waiting = channel.Reader.WaitToReadAsync()
            let mutable value = 0
            if waiting && channel.Reader.TryRead(&value) then sum <- sum + value
            else more <- waiting
        return sum
    }

[<Safety "Both tasks finish here and only their sum leaves">]
let sumNumbers (work: Arena) =
    use scope = work.OpenObjectScope()
    let channel = Channel.CreateBounded<int>(2)
    let writing = produce channel
    let reading = consume channel
    Task.WhenAll(writing, reading :> Task).Wait()
    reading.Result

[<Safety "The channel and its tasks finish before the arena closes">]
let run () =
    let work = Arena.Create(16un * 1024un)
    try
        for i in 1 .. 2 do
            Console.WriteLine(sumNumbers work)
    finally
        work.Destroy()

run ()
