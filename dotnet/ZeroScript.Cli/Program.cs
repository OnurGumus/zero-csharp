using System.Globalization;
using System.Text;
using System.Text.Json;
using ZeroScript;

// The editor and other callers exchange UTF-8 regardless of the Windows code page.
Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);

const string usage = """
    zeroscript eval "return input * 2;" --input 21
    zeroscript check <file.zs|-> [--json]
    zeroscript run <file.zs|-> [options] [--sandbox] [--json]
    zeroscript repl [options]

    Options for eval, run and repl
      --input N   Signed 32-bit integer (default 0)
      --text S    String input (default empty)
      --fuel N    Execution budget (default 100000)

    Check compiles without executing. Use --json with check or run for tooling.
    Use run --sandbox to compile and run in Wasmtime (downloaded on first use).
    Use - for standard input. In the REPL enter one complete program per
    line, or :quit to exit. No host functions are registered.
    """;

if (args is ["--help" or "-h"])
{
    Console.WriteLine(usage);
    return 0;
}
if (args.Length == 0 || args[0] is not ("run" or "eval" or "repl" or "check"))
    return Error(usage, 2);

bool check = args[0] == "check", json = false, sandbox = false;
bool repl = args[0] == "repl";
if (!repl && args.Length < 2) return Error(usage, 2);
int input = 0, fuel = 100000;
string text = "";
for (int i = repl ? 1 : 2; i < args.Length; i++)
{
    string option = args[i];
    if (option == "--sandbox" && args[0] == "run" && !sandbox)
    {
        sandbox = true;
        continue;
    }
    if (option == "--json" && (check || args[0] == "run") && !json)
    {
        json = true;
        continue;
    }
    if (check || i + 1 >= args.Length) return Error(usage, 2);
    string value = args[++i];
    switch (option)
    {
        case "--input" when int.TryParse(value, CultureInfo.InvariantCulture, out input):
        case "--fuel" when int.TryParse(value, CultureInfo.InvariantCulture, out fuel) && fuel >= 0:
            break;
        case "--text":
            text = value;
            break;
        default:
            return Error($"Invalid option or value for {option}\n{usage}", 2);
    }
}

var vm = sandbox ? null : new ScriptEngine();
try
{
    if (args[0] == "eval") return Evaluate(args[1]);
    // Detect a byte order mark on redirected input just as File.OpenText does.
    using var stream = !repl && args[1] != "-" ? File.OpenText(args[1])
        : Console.IsInputRedirected ? new StreamReader(Console.OpenStandardInput()) : null;
    TextReader reader = stream ?? Console.In;
    if (repl)
    {
        while (true)
        {
            if (!Console.IsInputRedirected) Console.Write("zs> ");
            string? line = reader.ReadLine();
            if (line is null or ":quit") return 0;
            if (!string.IsNullOrWhiteSpace(line)) Evaluate(line);
        }
    }

    var buffer = new char[ScriptEngine.MaxSourceLength + 1];
    int length = reader.ReadBlock(buffer, 0, buffer.Length);
    return Evaluate(buffer.AsSpan(0, length));
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
{
    return Error(e.Message, 2);
}

int Evaluate(ReadOnlySpan<char> source)
{
    RuleResult result;
    if (sandbox)
    {
        try
        {
            result = Sandbox.Run(source, input, fuel, text);
        }
        catch (Exception e) when (e is ZeroBitcode.ToolFailure or IOException or
            UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            return Error($"Sandbox failed: {e.Message}", 2);
        }
    }
    else
    {
        var compiled = vm!.Compile(source) == ScriptStatus.Ready;
        if (compiled && !check && vm.Start(input, fuel, text: text) == ScriptStatus.Running)
            vm.Run();
        result = new(vm.Status, compiled ? -1 : vm.ErrorOffset,
            fuel - vm.FuelRemaining, vm.HeapWordsUsed, vm.Value,
            vm.HasTextValue ? vm.TextValue.ToString() : null);
    }
    var status = result.Status;
    if (result.ErrorOffset >= 0)
    {
        int offset = source.Length > ScriptEngine.MaxSourceLength
            ? ScriptEngine.MaxSourceLength : result.ErrorOffset;
        int line = 1, column = 1;
        for (int i = 0; i < offset; i++)
        {
            if (source[i] == '\r' || source[i] == '\n')
            {
                if (source[i] == '\r' && i + 1 < offset && source[i + 1] == '\n') i++;
                line++;
                column = 1;
            }
            else column++;
        }
        string code = status.ToString();
        if (json)
        {
            string message = status switch
            {
                ScriptStatus.SyntaxError when offset == source.Length =>
                    "Unexpected end of rule. Check for a final return, semicolon or closing delimiter.",
                ScriptStatus.SyntaxError =>
                    "Check the syntax and names here. Standalone rules have no host functions.",
                ScriptStatus.TypeError =>
                    "Check operand types, assignments and the type of the returned value.",
                ScriptStatus.CompileLimitExceeded when source.Length > ScriptEngine.MaxSourceLength =>
                    $"Source exceeds {ScriptEngine.MaxSourceLength} UTF-16 units.",
                ScriptStatus.CompileLimitExceeded =>
                    "A compiler limit was reached. Shorten the rule or reduce nesting.",
                _ => code
            };
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = code, diagnostics = new[] { new { code, message, offset, line, column } }
            }));
            return 1;
        }
        if (source.Length > ScriptEngine.MaxSourceLength)
            return Error($"CompileLimitExceeded (maximum {ScriptEngine.MaxSourceLength} UTF-16 units)");
        return Error($"{code} at line {line}, column {column}");
    }

    if (check)
    {
        Console.WriteLine(json ? JsonSerializer.Serialize(new
        {
            status = status.ToString(), diagnostics = Array.Empty<object>()
        }) : status.ToString());
        return 0;
    }

    if (json)
    {
        object? value = null;
        if (status == ScriptStatus.Completed)
            value = result.Text is null ? result.Value : result.Text;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            status = status.ToString(), value, fuelUsed = result.FuelUsed,
            heapWordsUsed = result.HeapWordsUsed, diagnostics = Array.Empty<object>()
        }));
        return status == ScriptStatus.Completed ? 0 : 1;
    }
    if (status != ScriptStatus.Completed) return Error(status.ToString());
    Console.WriteLine(result.Text ?? result.Value.ToString(CultureInfo.InvariantCulture));
    return 0;
}

static int Error(string message, int exit = 1)
{
    Console.Error.WriteLine(message);
    return exit;
}

readonly record struct RuleResult(ScriptStatus Status, int ErrorOffset, int FuelUsed,
    int HeapWordsUsed, int Value, string? Text);
