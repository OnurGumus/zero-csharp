using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;

public static class Exports
{
    public static T? Load<T>(IConfiguration config) => config.Get<T>();
    public static int Load<T>(string value) => value.Length;

    [UnmanagedCallersOnly(EntryPoint = "text_length")]
    public static int Length() => Load<ExportsData>("abc");
}

public class ExportsData { public int Port { get; set; } }
