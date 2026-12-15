// Run after dotnet build dotnet/ZeroScript -c Release -f net11.0
#r "../ZeroScript/bin/Release/net11.0/ZeroScript.dll"
open System
open System.Threading
open System.Threading.Tasks
open ZeroScript

// docs:quote
let quote (item: int) = task {
    let lookup = Func<int, CancellationToken, Task<int>>(fun id token -> task {
        do! Task.Delay(10, token)
        return id * 2
    })

    let readPrices = 1u
    let host = ScriptHost()
    if not (host.TryAddAsync("price", readPrices, 5, lookup)) then return -1
    else
        let vm = ScriptEngine(host)
        let rule = "return await price(input);"
        if vm.Compile(rule.AsSpan()) <> ScriptStatus.Ready then return -1
        elif vm.Start(input = item, fuel = 7, permissions = readPrices)
             <> ScriptStatus.Running then return -1
        else
            let! status = vm.RunAsync(timeoutMilliseconds = 1000,
                                      maxAsyncCalls = 1)
            return if status = ScriptStatus.Completed then vm.Value else -1
}
// docs:end

let result = (quote 21).GetAwaiter().GetResult()
if result <> 42 then failwithf "Expected 42, got %d" result
printfn "%d" result
