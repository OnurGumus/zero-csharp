module Program

open System
open System.IO
open Microsoft.Extensions.Configuration

[<EntryPoint>]
let main _ =
    File.WriteAllText("settings.json", """{"Server":{"Port":2000,"Name":"demo"}}""")
    let args = [| "--Server:Port=4000" |]
    // docs:configuration
    let settings =
        ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("settings.json")
            .AddJsonFile("local.json", optional = true)
            .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
            .AddCommandLine(args)
            .Build()
    let port = settings.GetValue<int>("Server:Port", 8080)
    // docs:end
    File.Delete("settings.json") |> ignore
    if port <> 4000 || settings.GetSection("server").["Name"] <> "demo" then
        failwith "section"
    if settings.["Nested:Value"] <> "a=b" then failwith "environment"
    printfn "configuration passed"
    0
