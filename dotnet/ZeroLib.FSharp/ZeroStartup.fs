// The first file of every F# program the SDK builds for .NET, so that it runs
// before the program's own first line: a C# program has ZeroStartup.cs for it.
module internal ZeroStartup

NativeResolver.UseUtf8Console()
