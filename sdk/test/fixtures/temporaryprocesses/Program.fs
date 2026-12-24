open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks
open Microsoft.Win32.SafeHandles

// docs:capture
let showOutput (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let result = Process.RunAndCaptureText(program, args)
    Console.Write(result.StandardOutput)
    Console.Write(result.StandardError)
    result.ExitStatus.ExitCode
// docs:end

// docs:run
let runOnce (program: string) (args: string[]) =
    use scope = Temporary.Open()
    Process.Run(program, args, true).ExitCode
// docs:end

// docs:timeout
let timedOut (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let limit = Nullable(TimeSpan.FromMilliseconds(200L))
    Process.Run(program, args, false, limit).Canceled
// docs:end

// docs:streams
let talk (program: string) =
    use scope = Temporary.Open()
    let start = ProcessStartInfo(program, [| "cat" |])
    start.RedirectStandardInput <- true
    start.RedirectStandardOutput <- true
    use cat = Process.Start(start)
    cat.StandardInput.WriteLine("hello")
    cat.StandardInput.Write("world\n")
    cat.StandardInput.Close()
    Console.WriteLine(cat.StandardOutput.ReadLine())
    Console.Write(cat.StandardOutput.ReadToEnd())
    cat.WaitForExit()
    cat.ExitCode
// docs:end

// docs:lines
let showLines (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use child = Process.Start(info)
    for line in child.ReadAllLines() do
        if line.StandardError then Console.Write("error: ")
        Console.WriteLine(line.Content)
    child.WaitForExit()
    child.ExitCode
// docs:end

// docs:environment
let withName (program: string) (args: string[]) (directory: string) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.WorkingDirectory <- directory
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    info.Environment["NAME"] <- "Ada"
    info.Environment.Remove("HOME") |> ignore
    let result = Process.RunAndCaptureText(info)
    Console.Write(result.StandardOutput)
    result.ExitStatus.ExitCode
// docs:end

// docs:missing
let tryStart (program: string) =
    let error = Catch.Run(Action(fun () -> Process.Run(program) |> ignore))
    match error with null -> true | _ -> false

let canStart (program: string) =
    use scope = Temporary.Open()
    tryStart program
// docs:end

// docs:pipe
let pipe (program: string) =
    use scope = Temporary.Open()
    let mutable read: SafeFileHandle = null
    let mutable write: SafeFileHandle = null
    SafeFileHandle.CreateAnonymousPipe(&read, &write, false, false)
    let producer = ProcessStartInfo(program, [| "echo"; "pipe" |])
    producer.StandardOutputHandle <- write
    let consumer = ProcessStartInfo(program, [| "cat" |])
    consumer.StandardInputHandle <- read
    consumer.RedirectStandardOutput <- true
    consumer.RedirectStandardError <- true
    use first = SafeProcessHandle.Start(producer)
    write.Dispose()
    let result = Process.RunAndCaptureText(consumer)
    read.Dispose()
    first.WaitForExit() |> ignore
    Console.Write(result.StandardOutput)
    result.ExitStatus.ExitCode
// docs:end

// docs:batch
let startBatch (program: string) (args: string[]) count =
    Task.Run(Action(fun () ->
        let mutable i = 0
        while i < count && runOnce program args = 0 do
            i <- i + 1))
// docs:end

#if REJECT
let mutable saved = ""

let badSave (program: string) =
    use scope = Temporary.Open()
    saved <- Process.RunAndCaptureText(program).StandardOutput

let badReturn (program: string) =
    use scope = Temporary.Open()
    Process.Run(program)

let badArguments (program: string) (args: seq<string>) =
    use scope = Temporary.Open()
    Process.Run(program, args) |> ignore

let badInfo (info: ProcessStartInfo) =
    use scope = Temporary.Open()
    Process.RunAndCaptureText(info) |> ignore

let badOuter (info: ProcessStartInfo) (path: string) =
    use scope = Temporary.Open()
    info.WorkingDirectory <- path.Trim()

let badLine (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.RedirectStandardOutput <- true
    use child = Process.Start(info)
    for line in child.ReadAllLines() do saved <- line.Content

let badInput (child: Process) =
    use scope = Temporary.Open()
    child.StandardInput.Write("text")

let badHandle (program: string) (args: string[]) (handle: SafeFileHandle) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.StandardInputHandle <- handle

let badAsync (program: string) (token: System.Threading.CancellationToken) =
    use scope = Temporary.Open()
    Process.RunAsync(program, null, false, token) |> ignore

let badPipe () =
    use scope = Temporary.Open()
    let mutable read: SafeFileHandle = null
    let mutable write: SafeFileHandle = null
    SafeFileHandle.CreateAnonymousPipe(&read, &write, false, false)
    read

let badAlias () =
    use scope = Temporary.Open()
    let mutable handle: SafeFileHandle = null
    SafeFileHandle.CreateAnonymousPipe(&handle, &handle, false, false)
#endif

let child (args: string[]) =
    match args[0] with
    | "echo" -> Console.WriteLine(args[1]); 0
    | "cat" ->
        let mutable line = Console.ReadLine()
        while not (isNull line) do
            Console.WriteLine(line.ToUpperInvariant())
            line <- Console.ReadLine()
        0
    | "env" ->
        Console.WriteLine(Environment.GetEnvironmentVariable("NAME"))
        if isNull (Environment.GetEnvironmentVariable("HOME")) then 0 else 1
    | "fail" -> Console.Error.WriteLine("problem"); 7
    | "sleep" -> Fiber.Sleep(10000); 0
    | _ -> 99

[<EntryPoint>]
let main args =
    if args.Length <> 0 then child args
    else
        let self = Environment.ProcessPath
        let dir = Directory.GetCurrentDirectory()
        let echo, fail, env = [| "echo"; "a b" |], [| "fail" |], [| "env" |]
        let sleep = [| "sleep" |]
        (startBatch self echo 2).Wait()
        let mutable before = 0L
        for i in 0 .. 4 do
            if showOutput self echo <> 0 then exit 1
            if runOnce self fail <> 7 then exit 2
            if not (timedOut self sleep) then exit 3
            if talk self <> 0 then exit 4
            if showLines self fail <> 7 then exit 5
            if withName self env dir <> 0 then exit 6
            if canStart "zero-no-such-program-anywhere" then exit 7
            if pipe self <> 0 then exit 8
            if i = 0 then before <- GC.GetTotalAllocatedBytes()
            if GC.GetTotalAllocatedBytes() <> before then exit 9
        0
