// Test: recovering from a throw in F# with Catch.result (lib/Catch.cs's
// Catch.Run as F# has it), the parts docs/how-to/errors/recover-from-errors.md
// shows next to Catches.cs's and Network.cs's. Exit code = number of failed
// checks. The SDK's tests (fsharp_doc_samples) build it as an F# zero
// project's Program.fs and compare what it prints with
// tests/expected/Catches.fs.txt.

open System
open System.IO
open System.Net.Sockets

let mutable failures = 0
let check (name: string) ok =
    if not ok then
        failures <- failures + 1
        printfn "  failed: %s" name

// docs:copy
// Copies a file. A failure is one to report and go on from.
let copy (from: string) (``to``: string) =
    Catch.result (fun () ->
        use source = new FileStream(from, FileMode.Open, FileAccess.Read)
        use target = new FileStream(``to``, FileMode.Create)
        source.CopyTo(target))
// docs:end

let mutable failedCopies = 0
// docs:report
match copy "no-such-file" "copy.tmp" with
| Ok () -> ()
| Error (:? IOException) ->
    failedCopies <- failedCopies + 1  // count it, report it, and go on
| Error e -> raise e                  // not an I/O failure: pass it on
// docs:end
check "copy failed, and went on" (failedCopies = 1)

// docs:defer
let withSlot (slots: System.Threading.SemaphoreSlim) (work: unit -> unit) =
    Catch.result (fun () ->
        slots.Wait()
        let release = Catch.Defer(fun () -> slots.Release() |> ignore)
        work ()
        slots.Release() |> ignore
        release.Cancel() |> ignore)
// docs:end

let slots = new System.Threading.SemaphoreSlim(1, 1)
let slotFailure = withSlot slots (fun () -> raise (IOException("send")))
check "slot returned after failure" (Result.isError slotFailure && slots.CurrentCount = 1)
check "slot returned after success" (Result.isOk (withSlot slots (fun () -> ())) && slots.CurrentCount = 1)
slots.Dispose()

// docs:serve-catch
// Every fiber that should survive a throw needs a Catch of its own: a throw
// while serving (here, for a message that starts with '!') ends this
// connection, not the program.
let serveGuarded (client: TcpClient) =
    let served =
        Catch.result (fun () ->
            use stream = client.GetStream()
            let buffer: byte[] = Array.zeroCreate 512
            let mutable n = stream.Read(Span<byte>(buffer))
            while n > 0 do
                if buffer[0] = byte '!' then
                    raise (IOException("a bad request"))
                stream.Write(ReadOnlySpan<byte>(buffer, 0, n))
                n <- stream.Read(Span<byte>(buffer)))
    client.Dispose() // runs either way: Catch.result always returns
    Result.isOk served
// docs:end
check "a server to call" (not (obj.ReferenceEquals(box serveGuarded, null)))

// docs:keep
// A log opened at its first line, wherever that is written from: kept, it
// stays open when the work around it fails. A ref cell, since a closure
// can't change a let mutable from outside.
let log = ref (null: FileStream)
let kept: Result<unit, exn> =
    Catch.result (fun () ->
        log.Value <- new FileStream("catches.log", FileMode.Create)
        Catch.Keep(log.Value) // stored above: closing it is ours now
        log.Value.WriteByte(byte '1')
        raise (IOException("the work failed")))
log.Value.WriteByte(byte '2') // still open
log.Value.Dispose()
// docs:end
let texts = Arena.Create()
check "kept open" (Result.isError kept && File.TryReadAllText(texts, "catches.log") = (true, "12"))

// docs:arena
// The Reset comes after Catch.result, so it runs whether the work returned
// or threw, and frees what either left in the arena.
let work = Arena.Create()

[<Safety "nothing from the arena is used after the Reset">]
let attempt () =
    let failure: Result<unit, exn> =
        Catch.result (fun () ->
            let numbers = work.AllocSpan<int>(1000)
            numbers.Fill(1)
            raise (IOException("the disk is full")))
    let failed = Result.isError failure // look at it here, before the Reset
    work.Reset()
    failed

let mutable attemptsFailed = 0
for _ in 1 .. 3 do
    if attempt () then attemptsFailed <- attemptsFailed + 1
// docs:end
check "three failures, arena reset" (attemptsFailed = 3 && work.Used = 0un)

// docs:retry
let connect (host: string) : unit =
    raise (IOException(String.Concat("no answer from ", host)))

// Tries up to limit times. What a failed attempt makes, the exception and
// its message included, goes to the arena, and the Reset after the attempt
// frees it: nothing else ever would.
[<Safety "nothing made in the scope is used after the Reset">]
let retry (attempts: Arena) limit =
    let mutable failed = 0
    let mutable connected = false
    while not connected && failed < limit do
        let result =
            Catch.result (fun () ->
                use _ = attempts.AllocateObjectsHere()
                connect "example.org")
        match result with
        | Ok () -> connected <- true
        | Error _ ->
            failed <- failed + 1 // the error is the arena's: use it here
            attempts.Reset()
    failed
// docs:end
check "retried" (retry (Arena.Create()) 5 = 5)

// A list of count numbers: count * 4 bytes, and more while it grows.
let collect count =
    let numbers = ResizeArray<int>()
    for i in 0 .. count - 1 do
        numbers.Add i
    numbers.Count

// docs:budget
// Past the arena's 4 KB, the request's next allocation throws an
// OutOfMemoryException; the Reset frees what the request made.
[<Safety "nothing made in the scope is used after the Reset">]
let handle (request: Arena) =
    let result =
        Catch.result (fun () ->
            use _ = request.AllocateObjectsHere()
            collect 100_000)    // a list of 400 KB
    request.Reset()
    result
// docs:end
let request = Arena.Create(1024un, maxCapacity = 4096un)
check "over budget" (match handle request with
                     | Error (:? OutOfMemoryException) -> request.Used = 0un
                     | _ -> false)
[<Safety "nothing from the arena is used after this">]
let destroyRequest () = request.Destroy()
destroyRequest ()

// docs:state
// What the code changed before it threw stays changed: here, a ref cell's
// value, as C#'s state passed by ref.
let calls = ref 0
let changed: Result<unit, exn> =
    Catch.result (fun () ->
        calls.Value <- calls.Value + 1
        raise (InvalidOperationException("after the changes")))
// calls.Value is 1: it stays as it was
// docs:end
check "state kept" (calls.Value = 1 && Result.isError changed)

// abs throws for MinValue, which has no positive twin, as FSharp.Core does.
let mutable minValue = Int32.MinValue
let mutable minValue64 = Int64.MinValue
let mutable minValue16 = Int16.MinValue
let mutable minValue8 = SByte.MinValue
let mutable minNative : nativeint = IntPtr.MinValue
let overflows f = match Catch.result f with
                  | Error (:? OverflowException) -> true
                  | _ -> false
check "abs of Int32.MinValue throws" (overflows (fun () -> abs minValue |> ignore))
check "and of Int64, Int16 and SByte MinValue" (overflows (fun () -> abs minValue64 |> ignore)
                                                && overflows (fun () -> abs minValue16 |> ignore)
                                                && overflows (fun () -> abs minValue8 |> ignore))
check "abs of nativeint MinValue throws" (overflows (fun () -> abs minNative |> ignore))
check "abs keeps nativeint width" (abs (minNative + 1n) = IntPtr.MaxValue)
check "while MinValue + 1 gives MaxValue" (abs (minValue + 1) = Int32.MaxValue
                                           && abs (minValue64 + 1L) = Int64.MaxValue
                                           && abs (minValue16 + 1s) = Int16.MaxValue
                                           && abs (minValue8 + 1y) = SByte.MaxValue)

// list.[i], with FSharp.Core's errors: a negative index on a non-empty list
// is "must be non-negative", anything past the end (even negative, on an
// empty list) is out of range; the parameter is "n" in both, at the end of
// the message as .NET puts it.
let mutable items = [ 10; 20; 30 ]
let mutable noItems: int list = []
let indexError (l: int list) i =
    match Catch.result (fun () -> l.[i] |> ignore) with
    | Error (:? ArgumentException as e) when e.Message.EndsWith("(Parameter 'n')") ->
        if e.Message.StartsWith("The input must be non-negative.") then "negative"
        elif e.Message.StartsWith("The index was outside the range") then "range"
        else e.Message
    | Error e -> e.Message
    | Ok () -> "none"
check "list.[i] reads the item" (items.[0] = 10 && items.[2] = 30)
check "list.[-1] is negative" (indexError items -1 = "negative")
check "list.[3] is out of range" (indexError items 3 = "range")
check "[].[-1] is out of range" (indexError noItems -1 = "range")

File.Delete("catches.log") |> ignore
printfn "%s" (if failures = 0 then "All checks passed." else sprintf "%d checks FAILED." failures)
exit failures
