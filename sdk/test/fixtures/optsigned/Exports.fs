namespace Signed

open System.Collections.Generic
open System.Runtime.InteropServices
open Microsoft.Extensions.Configuration

module Exports =
    [<UnmanagedCallersOnly(EntryPoint = "signed_port")>]
    let port () : int =
        let settings =
            ConfigurationBuilder()
                .AddInMemoryCollection([| KeyValuePair<string, string>("Port", "2525") |])
                .Build()
        settings.GetValue<int>("Port")
