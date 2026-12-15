using System.Diagnostics;
using System.Globalization;
using System.Text;
using ZeroBitcode;
using ZeroScript;

static class Sandbox
{
    public static RuleResult Run(ReadOnlySpan<char> source, int input, int fuel, string text)
    {
        string module = Path.Combine(AppContext.BaseDirectory, "ZeroScriptRunner.wasm");
        if (!File.Exists(module))
            throw new IOException("Missing ZeroScriptRunner.wasm. Install the packaged ZeroScript.Cli tool.");

        // Do not use the SDK's general-purpose wasm-run. No --dir, --env,
        // sockets, or caller-supplied paths are passed into this WASI instance.
        string exe = OperatingSystem.IsWindows() ? "wasmtime.exe" : "wasmtime";
        string runtime = Path.GetFullPath(Path.Combine(Tools.WasmtimeFolder(), exe));
        int length = Math.Min(text.Length, ScriptEngine.MaxStringLength + 1);
        var info = new ProcessStartInfo(runtime)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList =
            {
                "run", "-W", "fuel=100000000", "-W", "max-memory-size=16777216",
                "-W", "timeout=2s", module, "--cli",
                input.ToString(CultureInfo.InvariantCulture),
                fuel.ToString(CultureInfo.InvariantCulture),
                length.ToString(CultureInfo.InvariantCulture)
            }
        };
        using var child = Process.Start(info) ?? throw new IOException("Cannot start Wasmtime.");
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        var send = Send(child.StandardInput, string.Concat(text.AsSpan(0, length), source));
        // The guest's two-second deadline excludes Wasmtime startup and host I/O.
        if (!child.WaitForExit(10000))
        {
            child.Kill();
            child.WaitForExit();
            throw new IOException("Wasmtime did not exit within ten seconds.");
        }
        if (child.ExitCode != 0)
        {
            string detail = errors.GetAwaiter().GetResult().Trim();
            throw new IOException($"Wasmtime exited with code {child.ExitCode}. {detail}");
        }
        send.GetAwaiter().GetResult();
        return Decode(output.GetAwaiter().GetResult(), source.Length, fuel);
    }

    static async Task Send(StreamWriter writer, string request)
    {
        using (writer) await writer.WriteAsync(request);
    }

    // Match the fixed header in ZeroScript.Wasm. A script's text result can
    // contain newlines, so only split the numeric fields.
    static RuleResult Decode(string output, int sourceLength, int fuel)
    {
        using var reader = new StringReader(output);
        int Number() => int.TryParse(reader.ReadLine(), CultureInfo.InvariantCulture, out int n)
            ? n : throw new InvalidDataException("Missing sandbox result.");
        var status = (ScriptStatus)Number();
        int offset = Number(), used = Number(), heap = Number(), value = Number(), length = Number();
        string text = reader.ReadToEnd();
        if (!Enum.IsDefined(status) || offset < -1 || offset > sourceLength ||
            used < 0 || used > fuel || heap < 0 || heap > ScriptEngine.MaxHeapWords ||
            length < -1 || length > ScriptEngine.MaxStringLength || text.Length != Math.Max(0, length))
            throw new InvalidDataException("Invalid sandbox result.");
        return new(status, offset, used, heap, value, length < 0 ? null : text);
    }
}
