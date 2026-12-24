// Starting programs, as .NET 11 does: Process, ProcessStartInfo and the
// one-call forms Process.Run and Process.RunAndCaptureText, with their
// ProcessExitStatus. Underneath are lib/ProcessNative.cs (fork and execve,
// or Windows' CreateProcessW) and lib/SafeHandles.cs.
//
//   ProcessTextOutput result = Process.RunAndCaptureText("git", new[] { "status", "--short" });
//   if (result.ExitStatus.ExitCode == 0) Out.Line(result.StandardOutput);
//
//   ProcessExitStatus status = Process.Run("make", timeout: TimeSpan.FromMinutes(5));
//
//   var start = new ProcessStartInfo("sort") { RedirectStandardInput = true, RedirectStandardOutput = true };
//   using Process sort = Process.Start(start)!;
//   sort.StandardInput.WriteLine("b");
//   sort.StandardInput.WriteLine("a");
//   sort.StandardInput.Close();
//   string sorted = sort.StandardOutput.ReadToEnd();
//   sort.WaitForExit();
//
// Waiting for a program, or for its output, lets the other fibers and tasks
// run (lib/Fibers.cs), as a socket does. The async methods (RunAsync,
// WaitForExitAsync...) run on a fiber of their own.
//
// What differs from .NET:
// - Linux, macOS, Android and Windows. Elsewhere (WebAssembly, DOS, UEFI,
//   microcontrollers, the C64) Start throws PlatformNotSupportedException.
// - Text is UTF-8 both ways; the Standard*Encoding properties aren't here.
// - No UseShellExecute (opening documents), user names and passwords,
//   window styles, Exited events or OutputDataReceived callbacks, and no
//   GetProcesses or GetCurrentProcess: a program can see only its own
//   children. ReadAllLinesAsync isn't here either.
// - Environment is a ProcessEnvironment, with the IDictionary members code
//   uses on it (the indexer, Add, Remove, ContainsKey, TryGetValue, Count),
//   not an IDictionary<string, string?>.
// - Kill(entireProcessTree: true) kills the program only, not its children.
// - Unix: a child that ends stays a zombie until waited for (WaitForExit,
//   HasExited, ExitCode, a Run...), or until the program ends; .NET reaps
//   its children by itself. StartAndForget's child ends up reaped only when
//   the program ends.
// - A throw ends the program unless a Catch.Run waits for it (lib/Catch.cs).

#nullable enable annotations
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace System.Diagnostics;

/// <summary>What program to start, and how.</summary>
public sealed class ProcessStartInfo
{
    Collection<string>? _argumentList;
    ProcessEnvironment? _environment;

    /// <summary>Nothing to start yet: set FileName.</summary>
    public ProcessStartInfo() { }

    /// <summary>Starts fileName.</summary>
    public ProcessStartInfo(string fileName) => FileName = fileName;

    /// <summary>Starts fileName with arguments, split as a command line is (Arguments).</summary>
    public ProcessStartInfo(string fileName, string? arguments)
    {
        FileName = fileName;
        Arguments = arguments;
    }

    /// <summary>Starts fileName with these arguments, each passed as it is (ArgumentList).</summary>
    public ProcessStartInfo(string fileName, IEnumerable<string> arguments)
    {
        FileName = fileName;
        if (arguments == null)
            throw new ArgumentNullException(nameof(arguments));
        foreach (string argument in arguments)
            ArgumentList.Add(argument);
    }

    /// <summary>
    /// The program: a path, or a name looked for in PATH (on Unix also next to this
    /// program and in the current directory first, as .NET does).
    /// </summary>
    public string FileName { get; set; } = "";

    /// <summary>
    /// The arguments as one string, split into separate ones the way Windows
    /// splits a command line (double quotes group, backslashes escape quotes).
    /// Not with ArgumentList.
    /// </summary>
    public string? Arguments { get; set; }

    /// <summary>The arguments, each passed as it is. Not with Arguments.</summary>
    public Collection<string> ArgumentList => _argumentList ??= new Collection<string>();

    /// <summary>Where the program starts; null or empty: this program's current directory.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>
    /// The program's environment: this program's, until it's changed here. Setting
    /// a name's value to null removes it.
    /// </summary>
    public ProcessEnvironment Environment => _environment ??= new ProcessEnvironment(ProcessNative.CurrentEnvironment());

    internal bool EnvironmentChanged => _environment != null;

    /// <summary>Whether Process.StandardInput writes to the program.</summary>
    public bool RedirectStandardInput { get; set; }

    /// <summary>Whether Process.StandardOutput reads what the program writes.</summary>
    public bool RedirectStandardOutput { get; set; }

    /// <summary>Whether Process.StandardError reads the program's errors.</summary>
    public bool RedirectStandardError { get; set; }

    /// <summary>A file, pipe end or device to be the program's standard input. Not with RedirectStandardInput.</summary>
    public SafeFileHandle? StandardInputHandle { get; set; }

    /// <summary>A file, pipe end or device to be the program's standard output. Not with RedirectStandardOutput.</summary>
    public SafeFileHandle? StandardOutputHandle { get; set; }

    /// <summary>A file, pipe end or device to be the program's standard error. Not with RedirectStandardError.</summary>
    public SafeFileHandle? StandardErrorHandle { get; set; }

    /// <summary>
    /// Starts it detached from this program's terminal, so it outlives it: in a
    /// session of its own on Unix, without a console on Windows (DETACHED_PROCESS).
    /// </summary>
    public bool StartDetached { get; set; }

    /// <summary>Windows: no console window. Elsewhere nothing.</summary>
    public bool CreateNoWindow { get; set; }

    /// <summary>Must stay false: zero mode doesn't open documents with their application.</summary>
    public bool UseShellExecute { get; set; }
}

/// <summary>
/// A program's environment variables, as ProcessStartInfo.Environment holds them:
/// names are case-sensitive, except on Windows.
/// </summary>
public sealed class ProcessEnvironment : IEnumerable<string>
{
    readonly Collection<string> _names = new Collection<string>();
    readonly Collection<string?> _values = new Collection<string?>();

    internal ProcessEnvironment(string[] entries)
    {
        foreach (string entry in entries)
        {
            int equals = 1; // from 1: Windows has names like "=C:"
            while (equals < entry.Length && entry[equals] != '=')
                equals++;
            if (equals < entry.Length)
                this[entry.Substring(0, equals)] = entry.Substring(equals + 1);
        }
    }

    int Find(string name)
    {
        bool ignoreCase = ProcessNative.Windows;
        for (int i = 0; i < _names.Count; i++)
            if (string.Equals(_names[i], name, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>The value of name; reading one that isn't there throws, as a dictionary does.</summary>
    public string? this[string name]
    {
        get => TryGetValue(name, out string? value) ? value : throw new KeyNotFoundException("The given key '" + name + "' was not present in the dictionary.");
        set
        {
            int i = Find(name ?? throw new ArgumentNullException(nameof(name)));
            if (i >= 0)
                _values[i] = value;
            else
            {
                _names.Add(name);
                _values.Add(value);
            }
        }
    }

    /// <summary>Adds a variable that isn't there yet.</summary>
    public void Add(string name, string? value)
    {
        if (Find(name) >= 0)
            throw new ArgumentException("An item with the same key has already been added. Key: " + name);
        this[name] = value;
    }

    /// <summary>Removes name: false if it wasn't there.</summary>
    public bool Remove(string name)
    {
        int i = Find(name);
        if (i < 0)
            return false;
        _names.RemoveAt(i);
        _values.RemoveAt(i);
        return true;
    }

    /// <summary>Whether name is set.</summary>
    public bool ContainsKey(string name) => Find(name) >= 0;

    /// <summary>The value of name, if it's set.</summary>
    public bool TryGetValue(string name, out string? value)
    {
        int i = Find(name);
        value = i < 0 ? null : _values[i];
        return i >= 0;
    }

    /// <summary>How many variables there are.</summary>
    public int Count => _names.Count;

    /// <summary>Removes every variable.</summary>
    public void Clear()
    {
        _names.Clear();
        _values.Clear();
    }

    /// <summary>The names.</summary>
    public IEnumerable<string> Keys => _names;

    /// <summary>The names.</summary>
    public IEnumerator<string> GetEnumerator() => _names.GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    // "NAME=value" for each with a value.
    internal string[] ToEntries()
    {
        int n = 0;
        for (int i = 0; i < _values.Count; i++)
            if (_values[i] != null)
                n++;
        string[] entries = new string[n];
        n = 0;
        for (int i = 0; i < _values.Count; i++)
            if (_values[i] != null)
                entries[n++] = _names[i] + "=" + _values[i];
        return entries;
    }
}

/// <summary>How a program ended.</summary>
public sealed class ProcessExitStatus
{
    /// <summary>A status: exit code, whether it was killed for a timeout or cancel, and the signal that ended it.</summary>
    public ProcessExitStatus(int exitCode, bool canceled, PosixSignal? signal = null)
    {
        ExitCode = exitCode;
        Canceled = canceled;
        Signal = signal;
    }

    /// <summary>What it returned; 128 + the signal's number if a signal ended it (Unix).</summary>
    public int ExitCode { get; }

    /// <summary>Whether it was killed because a timeout ran out or a token was canceled.</summary>
    public bool Canceled { get; }

    /// <summary>The signal that ended it (Unix), or null.</summary>
    public PosixSignal? Signal { get; }
}

/// <summary>What Process.RunAndCaptureText gives: how the program ended, and what it wrote.</summary>
public sealed class ProcessTextOutput
{
    /// <summary>The result of a run.</summary>
    public ProcessTextOutput(ProcessExitStatus exitStatus, string standardOutput, string standardError, int processId)
    {
        ExitStatus = exitStatus;
        StandardOutput = standardOutput;
        StandardError = standardError;
        ProcessId = processId;
    }

    /// <summary>How it ended.</summary>
    public ProcessExitStatus ExitStatus { get; }

    /// <summary>All it wrote to its standard output.</summary>
    public string StandardOutput { get; }

    /// <summary>All it wrote to its standard error.</summary>
    public string StandardError { get; }

    /// <summary>Its id while it ran.</summary>
    public int ProcessId { get; }
}

/// <summary>A line a program wrote, and to which stream (Process.ReadAllLines).</summary>
public readonly struct ProcessOutputLine
{
    /// <summary>A line, without its end.</summary>
    public ProcessOutputLine(string content, bool standardError)
    {
        Content = content;
        StandardError = standardError;
    }

    /// <summary>The line, without "\n" or "\r\n".</summary>
    public string Content { get; }

    /// <summary>Whether it came from standard error (else standard output).</summary>
    public bool StandardError { get; }

    /// <summary>The line.</summary>
    public override string ToString() => Content;
}

/// <summary>A program this one started.</summary>
public class Process : IDisposable
{
    // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
    static readonly Func<ProcessStartInfo, CancellationToken, ProcessTextOutput> s_capture = static (info, token) => Capture(info, 0, token);
    static readonly Func<Process, CancellationToken, (string, string)> s_readAllText = static (p, token) =>
    {
        (Bytes output, Bytes errors) = p.ReadAll(0, token);
        return (output.ToText(), errors.ToText());
    };
    static readonly Func<Process, CancellationToken, (byte[], byte[])> s_readAllBytes = static (p, token) =>
    {
        (Bytes output, Bytes errors) = p.ReadAll(0, token);
        return (output.ToArray(), errors.ToArray());
    };

    ProcessStartInfo? _startInfo;
    SafeProcessHandle? _handle;
    StreamWriter? _standardInput;
    StreamReader? _standardOutput;
    StreamReader? _standardError;
    PipeStream? _outputPipe, _errorPipe;
    bool _disposed;

    /// <summary>A Process to Start once StartInfo is set.</summary>
    public Process() { }

    /// <summary>What Start starts.</summary>
    public ProcessStartInfo StartInfo
    {
        get => _startInfo ??= new ProcessStartInfo();
        set => _startInfo = value ?? throw new ArgumentNullException(nameof(value));
    }

    // ---- starting ---------------------------------------------------------------

    /// <summary>Starts StartInfo's program: true (false only if this already runs one).</summary>
    public bool Start()
    {
        if (_handle != null)
            throw new InvalidOperationException("The process has already been started.");
        ProcessStartInfo info = StartInfo;
        _handle = StartChild(info, false, out int input, out int output, out int error);
        if (input >= 0)
            _standardInput = new StreamWriter(new PipeStream(input, writes: true)) { AutoFlush = true };
        if (output >= 0)
            _standardOutput = new StreamReader(_outputPipe = new PipeStream(output, writes: false));
        if (error >= 0)
            _standardError = new StreamReader(_errorPipe = new PipeStream(error, writes: false));
        return true;
    }

    /// <summary>Starts startInfo's program.</summary>
    public static Process? Start(ProcessStartInfo startInfo)
    {
        var process = new Process { StartInfo = startInfo ?? throw new ArgumentNullException(nameof(startInfo)) };
        process.Start();
        return process;
    }

    /// <summary>Starts fileName.</summary>
    public static Process Start(string fileName) => Start(new ProcessStartInfo(fileName))!;

    /// <summary>Starts fileName with arguments, split as a command line is.</summary>
    public static Process Start(string fileName, string arguments) => Start(new ProcessStartInfo(fileName, arguments))!;

    /// <summary>Starts fileName with these arguments, each as it is.</summary>
    public static Process Start(string fileName, IEnumerable<string> arguments) => Start(new ProcessStartInfo(fileName, arguments))!;

    /// <summary>
    /// Starts fileName with its standard streams on the null device and lets go of
    /// it: its id.
    /// </summary>
    public static int StartAndForget(string fileName, IEnumerable<string>? arguments = null)
        => StartAndForget(arguments == null ? new ProcessStartInfo(fileName) : new ProcessStartInfo(fileName, arguments));

    /// <summary>
    /// Starts startInfo's program and lets go of it: its id. Streams without a
    /// handle go to the null device.
    /// </summary>
    public static int StartAndForget(ProcessStartInfo startInfo)
    {
        if (startInfo == null)
            throw new ArgumentNullException(nameof(startInfo));
        ThrowIfRedirected(startInfo);
        using SafeProcessHandle handle = StartChild(startInfo, true, out _, out _, out _);
        return handle.ProcessId;
    }

    // What .NET says when a form that keeps no streams is asked to redirect.
    internal static void ThrowIfRedirected(ProcessStartInfo info)
    {
        if (info.RedirectStandardInput || info.RedirectStandardOutput || info.RedirectStandardError)
            throw new InvalidOperationException("The RedirectStandardInput, RedirectStandardOutput, and RedirectStandardError properties cannot be used by SafeProcessHandle.Start or Process.StartAndForget. Use the StandardInputHandle, StandardOutputHandle, and StandardErrorHandle properties.");
    }

    // Starts the program: its handle, and the program's own ends of the
    // pipes asked for (-1 where none). silent: streams with neither a pipe
    // nor a handle go to the null device.
    internal static SafeProcessHandle StartChild(ProcessStartInfo info, bool silent, out int input, out int output, out int error)
    {
        input = output = error = -1;
        if (!ProcessNative.Supported)
            throw new PlatformNotSupportedException("Starting programs needs Linux, macOS, Android or Windows.");
        if (info.UseShellExecute)
            throw new PlatformNotSupportedException("UseShellExecute isn't supported: start the program itself.");
        if (string.IsNullOrEmpty(info.FileName))
            throw new InvalidOperationException("Cannot start process because a file name has not been provided.");
        if (info.RedirectStandardInput && info.StandardInputHandle != null
            || info.RedirectStandardOutput && info.StandardOutputHandle != null
            || info.RedirectStandardError && info.StandardErrorHandle != null)
            throw new InvalidOperationException("A standard stream can be redirected or given a handle, not both.");
        bool hasList = info.ArgumentList.Count > 0;
        if (hasList && !string.IsNullOrEmpty(info.Arguments))
            throw new InvalidOperationException("Only one of Arguments or ArgumentList may be used.");

        var request = new ProcessNative.Request { Input = -1, Output = -1, Error = -1 };
        string[] arguments = hasList ? ToArray(info.ArgumentList) : SplitArguments(info.Arguments);
        if (ProcessNative.Windows)
        {
            request.FileName = info.FileName;
            request.CommandLine = hasList || string.IsNullOrEmpty(info.Arguments)
                ? JoinArguments(info.FileName, arguments)
                : JoinArguments(info.FileName, Array.Empty<string>()) + " " + info.Arguments;
        }
        else
        {
            string? resolved = ProcessNative.Resolve(info.FileName);
            if (resolved == null)
                throw StartFailed(info, 2, 0);
            request.FileName = resolved;
        }
        request.Arguments = arguments;
        request.Environment = info.EnvironmentChanged ? info.Environment.ToEntries() : null;
        request.WorkingDirectory = string.IsNullOrEmpty(info.WorkingDirectory) ? null : info.WorkingDirectory;
        request.Detached = info.StartDetached;
        request.NoWindow = info.CreateNoWindow;

        // The handles given, checked before any pipe is made (a throw here
        // leaves nothing open).
        int givenInput = HandleOf(info.StandardInputHandle, -1);
        int givenOutput = HandleOf(info.StandardOutputHandle, -1);
        int givenError = HandleOf(info.StandardErrorHandle, -1);

        // The child's ends: closed here once it has them (or failed to start).
        int childInput = -1, childOutput = -1, childError = -1, nullFd = -1;
        int failure = 0;
        if (info.RedirectStandardInput)
            failure = Pipe(out childInput, out input, childReads: true);
        if (failure == 0 && info.RedirectStandardOutput)
            failure = Pipe(out childOutput, out output, childReads: false);
        if (failure == 0 && info.RedirectStandardError)
            failure = Pipe(out childError, out error, childReads: false);
        if (failure == 0 && silent && (info.StandardInputHandle == null && !info.RedirectStandardInput
            || info.StandardOutputHandle == null && !info.RedirectStandardOutput
            || info.StandardErrorHandle == null && !info.RedirectStandardError))
            failure = ProcessNative.OpenNull(out nullFd);
        int otherwise = silent ? nullFd : -1;
        request.Input = info.RedirectStandardInput ? childInput : info.StandardInputHandle != null ? givenInput : otherwise;
        request.Output = info.RedirectStandardOutput ? childOutput : info.StandardOutputHandle != null ? givenOutput : otherwise;
        request.Error = info.RedirectStandardError ? childError : info.StandardErrorHandle != null ? givenError : otherwise;

        int pid = 0, exitFd = -1, windowsError = 0;
        if (failure == 0)
            failure = ProcessNative.Start(request, out pid, out exitFd, out windowsError);
        ProcessNative.Close(childInput);
        ProcessNative.Close(childOutput);
        ProcessNative.Close(childError);
        ProcessNative.Close(nullFd);
        if (failure != 0)
        {
            ProcessNative.Close(input);
            ProcessNative.Close(output);
            ProcessNative.Close(error);
            input = output = error = -1;
            throw StartFailed(info, failure, windowsError);
        }
        return new SafeProcessHandle(pid, exitFd);
    }

    static int HandleOf(SafeFileHandle? handle, int otherwise)
    {
        if (handle == null)
            return otherwise;
        if (handle.IsInvalid || handle.IsClosed)
            throw new ArgumentException("A standard stream's handle is invalid or closed.");
        return handle.Fd;
    }

    // A pipe: the child's end, and the program's own (non-blocking).
    static int Pipe(out int childEnd, out int ownEnd, bool childReads)
    {
        int error = ProcessNative.CreatePipe(out int read, out int write);
        childEnd = childReads ? read : write;
        ownEnd = childReads ? write : read;
        if (error == 0)
            ProcessNative.MakeNonBlocking(ownEnd);
        return error;
    }

    // On Windows the exception carries CreateProcessW's error, as .NET's does
    // there (windowsError; errno is win/runtime.c's reading of it), and names
    // it when errno says no more than EINVAL.
    static Win32Exception StartFailed(ProcessStartInfo info, int errno, int windowsError)
    {
        string why = ProcessNative.NotFound(errno) ? "No such file or directory"
            : errno == 13 ? "Permission denied"
            : windowsError != 0 ? "Windows error " + windowsError.ToString()
            : "errno " + errno.ToString();
        string directory = string.IsNullOrEmpty(info.WorkingDirectory) ? Directory.GetCurrentDirectory() : info.WorkingDirectory!;
        return new Win32Exception(windowsError != 0 ? windowsError : errno,
            "An error occurred trying to start process '" + info.FileName + "' with working directory '" + directory + "'. " + why);
    }

    static string[] ToArray(Collection<string> list)
    {
        string[] array = new string[list.Count];
        for (int i = 0; i < array.Length; i++)
            array[i] = list[i];
        return array;
    }

    // Splits a command line into arguments as .NET does on Unix (and as
    // Windows programs do): spaces and tabs separate, double quotes group,
    // backslashes before a quote escape it, "" inside quotes is a quote.
    internal static string[] SplitArguments(string? line)
    {
        var arguments = new Collection<string>();
        if (line != null)
        {
            int i = 0;
            while (i < line.Length)
            {
                while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
                    i++;
                if (i == line.Length)
                    break;
                arguments.Add(NextArgument(line, ref i));
            }
        }
        return ToArray(arguments);
    }

    static string NextArgument(string line, ref int i)
    {
        var argument = new Text.StringBuilder();
        bool inQuotes = false;
        while (i < line.Length)
        {
            int backslashes = 0;
            while (i < line.Length && line[i] == '\\')
            {
                i++;
                backslashes++;
            }
            if (backslashes > 0)
            {
                if (i >= line.Length || line[i] != '"')
                    argument.Append('\\', backslashes);
                else
                {
                    argument.Append('\\', backslashes / 2);
                    if (backslashes % 2 != 0)
                    {
                        argument.Append('"');
                        i++;
                    }
                }
                continue;
            }
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i < line.Length - 1 && line[i + 1] == '"')
                {
                    argument.Append('"');
                    i++;
                }
                else
                    inQuotes = !inQuotes;
                i++;
                continue;
            }
            if ((c == ' ' || c == '\t') && !inQuotes)
                break;
            argument.Append(c);
            i++;
        }
        return argument.ToString();
    }

    // A Windows command line: the program, then each argument quoted so the
    // program splits it back as it was (.NET's PasteArguments).
    internal static string JoinArguments(string fileName, string[] arguments)
    {
        var line = new Text.StringBuilder();
        if (fileName.Length > 0 && fileName[0] == '"')
            line.Append(fileName);
        else
        {
            line.Append('"');
            line.Append(fileName);
            line.Append('"');
        }
        foreach (string argument in arguments)
        {
            line.Append(' ');
#if ZERO_DOTNET
            AppendQuoted(line, argument);
#else
            Environment.AppendQuoted(line, argument);
#endif
        }
        return line.ToString();
    }

#if ZERO_DOTNET
    static void AppendQuoted(Text.StringBuilder line, string argument)
    {
        bool plain = argument.Length > 0;
        foreach (char c in argument)
            if (c == ' ' || c == '\t' || c == '\n' || c == '\v' || c == '"')
                plain = false;
        if (plain)
        {
            line.Append(argument);
            return;
        }
        line.Append('"');
        int i = 0;
        while (i < argument.Length)
        {
            int backslashes = 0;
            while (i < argument.Length && argument[i] == '\\')
            {
                i++;
                backslashes++;
            }
            if (i == argument.Length)
                line.Append('\\', backslashes * 2);
            else if (argument[i] == '"')
            {
                line.Append('\\', backslashes * 2 + 1);
                line.Append('"');
                i++;
            }
            else
            {
                line.Append('\\', backslashes);
                line.Append(argument[i]);
                i++;
            }
        }
        line.Append('"');
    }

#endif

    // ---- one call: Run, RunAndCaptureText ------------------------------------

    /// <summary>
    /// Runs fileName and waits for it to end: how it did. Its standard streams are
    /// this program's, or the null device if silent. After timeout it's killed
    /// (Canceled is true then).
    /// </summary>
    public static ProcessExitStatus Run(string fileName, IEnumerable<string>? arguments = null, bool silent = false, TimeSpan? timeout = null)
    {
        ProcessStartInfo info = arguments == null ? new ProcessStartInfo(fileName) : new ProcessStartInfo(fileName, arguments);
        using SafeProcessHandle handle = StartChild(info, silent, out _, out _, out _);
        return handle.WaitOrKill(Deadline(timeout), default);
    }

    /// <summary>
    /// Runs startInfo's program and waits for it to end, killing it after timeout.
    /// Its streams are this program's or the handles given: no Redirect*.
    /// </summary>
    public static ProcessExitStatus Run(ProcessStartInfo startInfo, TimeSpan? timeout = null)
    {
        using SafeProcessHandle handle = SafeProcessHandle.Start(startInfo);
        return handle.WaitOrKill(Deadline(timeout), default);
    }

    /// <summary>Run, on a fiber of its own; the program is killed if the token is canceled (Canceled is true then).</summary>
    public static Task<ProcessExitStatus> RunAsync(string fileName, IEnumerable<string>? arguments = null, bool silent = false, CancellationToken cancellationToken = default)
    {
        ProcessStartInfo info = arguments == null ? new ProcessStartInfo(fileName) : new ProcessStartInfo(fileName, arguments);
        SafeProcessHandle handle = StartChild(info, silent, out _, out _, out _);
        return RunOnFiber(handle, default, (h, _) =>
        {
            using (h)
                return h.WaitOrKill(0, cancellationToken);
        });
    }

    /// <summary>Run with startInfo, on a fiber of its own; the program is killed if the token is canceled.</summary>
    public static Task<ProcessExitStatus> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        SafeProcessHandle handle = SafeProcessHandle.Start(startInfo);
        return RunOnFiber(handle, default, (h, _) =>
        {
            using (h)
                return h.WaitOrKill(0, cancellationToken);
        });
    }

    /// <summary>
    /// Runs fileName, capturing what it writes to its standard output and error,
    /// and waits for it to end. After timeout it's killed, and TimeoutException is thrown.
    /// </summary>
    public static ProcessTextOutput RunAndCaptureText(string fileName, IEnumerable<string>? arguments = null, TimeSpan? timeout = null)
    {
        ProcessStartInfo info = arguments == null ? new ProcessStartInfo(fileName) : new ProcessStartInfo(fileName, arguments);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        return RunAndCaptureText(info, timeout);
    }

    /// <summary>RunAndCaptureText with startInfo, which must redirect standard output and error.</summary>
    public static ProcessTextOutput RunAndCaptureText(ProcessStartInfo startInfo, TimeSpan? timeout = null)
        => Capture(startInfo, Deadline(timeout), default);

    /// <summary>RunAndCaptureText, on a fiber of its own; the program is killed if the token is canceled, and the task canceled.</summary>
    public static Task<ProcessTextOutput> RunAndCaptureTextAsync(string fileName, IEnumerable<string>? arguments = null, CancellationToken cancellationToken = default)
    {
        ProcessStartInfo info = arguments == null ? new ProcessStartInfo(fileName) : new ProcessStartInfo(fileName, arguments);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        return RunAndCaptureTextAsync(info, cancellationToken);
    }

    /// <summary>RunAndCaptureTextAsync with startInfo, which must redirect standard output and error.</summary>
    public static Task<ProcessTextOutput> RunAndCaptureTextAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        => RunOnFiber(startInfo ?? throw new ArgumentNullException(nameof(startInfo)), cancellationToken, s_capture);

    static ProcessTextOutput Capture(ProcessStartInfo startInfo, long deadline, CancellationToken token)
    {
        if (startInfo == null)
            throw new ArgumentNullException(nameof(startInfo));
        if (!startInfo.RedirectStandardOutput || !startInfo.RedirectStandardError)
            throw new InvalidOperationException("RedirectStandardOutput and RedirectStandardError must both be set to true when calling Process.RunAndCaptureText with a ProcessStartInfo.");
        using Process process = Start(startInfo)!;
        process.CloseInput();
        var output = new Bytes();
        var errors = new Bytes();
        int read = process.ReadBoth(ref output, ref errors, deadline, token);
        ProcessExitStatus status;
        if (read < 0)
        {
            process._handle!.MarkKilled();
            process._handle.Kill();
            process._handle.Wait(0, default);
            if (read == -1)
                throw new IOException("Polling the program's output failed.");
            if (read == -3)
                throw new OperationCanceledException(token);
            throw new TimeoutException();
        }
        status = process._handle!.WaitOrKill(deadline, token);
        if (status.Canceled)
        {
            if (token.IsCancellationRequested)
                throw new OperationCanceledException(token);
            throw new TimeoutException();
        }
        return new ProcessTextOutput(status, output.ToText(), errors.ToText(), process.Id);
    }

    // ---- the running program --------------------------------------------------

    SafeProcessHandle Handle => _handle ?? throw new InvalidOperationException("No process is associated with this object.");

    /// <summary>The program's id.</summary>
    public int Id => Handle.ProcessId;

    /// <summary>Its handle: for waiting, signals and killing.</summary>
    public SafeProcessHandle SafeHandle => Handle;

    /// <summary>Whether it has ended.</summary>
    public bool HasExited => Handle.HasExited;

    /// <summary>What it returned (128 + the signal's number if a signal ended it); it must have ended.</summary>
    public int ExitCode => Handle.Poll()?.ExitCode ?? throw new InvalidOperationException("Process must exit before requested information can be determined.");

    /// <summary>Writes to its standard input (StartInfo.RedirectStandardInput), flushing each write.</summary>
    public StreamWriter StandardInput => _standardInput ?? throw new InvalidOperationException("StandardIn has not been redirected.");

    /// <summary>Reads its standard output (StartInfo.RedirectStandardOutput).</summary>
    public StreamReader StandardOutput => _standardOutput ?? throw new InvalidOperationException("StandardOut has not been redirected or the process hasn't started yet.");

    /// <summary>Reads its standard error (StartInfo.RedirectStandardError).</summary>
    public StreamReader StandardError => _standardError ?? throw new InvalidOperationException("StandardError has not been redirected.");

    void CloseInput()
    {
        _standardInput?.Dispose();
        _standardInput = null;
    }

    /// <summary>Kills it (SIGKILL; TerminateProcess on Windows); nothing if it has ended.</summary>
    public void Kill() => Handle.Kill();

    /// <summary>Kills it. entireProcessTree changes nothing here: its children live on.</summary>
    public void Kill(bool entireProcessTree) => Handle.Kill();

    /// <summary>Waits until it has ended.</summary>
    public void WaitForExit() => Handle.Wait(0, default);

    /// <summary>Waits at most milliseconds (-1: for ever) for it to end: whether it did.</summary>
    public bool WaitForExit(int milliseconds)
        => Handle.Wait(milliseconds < 0 ? 0 : Clock.Monotonic + Math.Max(milliseconds, 0) * 1_000_000L + (milliseconds == 0 ? 1 : 0), default) != null;

    /// <summary>Waits at most timeout for it to end: whether it did.</summary>
    public bool WaitForExit(TimeSpan timeout) => Handle.Wait(Deadline(timeout), default) != null;

    /// <summary>Waits until it has ended, on a fiber of its own; canceled (without killing it) if the token is first.</summary>
    public Task WaitForExitAsync(CancellationToken cancellationToken = default)
        => Handle.WaitForExitAsync(cancellationToken);

    /// <summary>Waits until it has ended: how.</summary>
    public ProcessExitStatus WaitForExitStatus() => Handle.WaitForExit();

    /// <summary>Waits at most timeout for it to end: true and how, or false.</summary>
    public bool TryWaitForExitStatus(TimeSpan timeout, out ProcessExitStatus exitStatus) => Handle.TryWaitForExit(timeout, out exitStatus);

    /// <summary>Waits until it has ended, on a fiber of its own: how. Canceled (not killed) if the token is first.</summary>
    public Task<ProcessExitStatus> WaitForExitStatusAsync(CancellationToken cancellationToken = default)
        => Handle.WaitForExitAsync(cancellationToken);

    // ---- reading everything it writes -------------------------------------------

    /// <summary>
    /// Reads its standard output and error (both redirected) to their ends, at the
    /// same time so that neither fills up: the text of each. TimeoutException
    /// after timeout.
    /// </summary>
    public (string StandardOutput, string StandardError) ReadAllText(TimeSpan? timeout = null)
    {
        (Bytes output, Bytes errors) = ReadAll(Deadline(timeout), default);
        return (output.ToText(), errors.ToText());
    }

    /// <summary>ReadAllText, as bytes.</summary>
    public (byte[] StandardOutput, byte[] StandardError) ReadAllBytes(TimeSpan? timeout = null)
    {
        (Bytes output, Bytes errors) = ReadAll(Deadline(timeout), default);
        return (output.ToArray(), errors.ToArray());
    }

    /// <summary>ReadAllText, on a fiber of its own.</summary>
    public Task<(string StandardOutput, string StandardError)> ReadAllTextAsync(CancellationToken cancellationToken = default)
        => RunOnFiber<Process, (string StandardOutput, string StandardError)>(this, cancellationToken, s_readAllText);

    /// <summary>ReadAllBytes, on a fiber of its own.</summary>
    public Task<(byte[] StandardOutput, byte[] StandardError)> ReadAllBytesAsync(CancellationToken cancellationToken = default)
        => RunOnFiber<Process, (byte[] StandardOutput, byte[] StandardError)>(this, cancellationToken, s_readAllBytes);

    (Bytes, Bytes) ReadAll(long deadline, CancellationToken token)
    {
        if (_outputPipe == null)
            throw new InvalidOperationException("StandardOut has not been redirected or the process hasn't started yet.");
        if (_errorPipe == null)
            throw new InvalidOperationException("StandardError has not been redirected.");
        var output = new Bytes();
        var errors = new Bytes();
        int read = ReadBoth(ref output, ref errors, deadline, token);
        if (read == -1)
            throw new IOException("Polling the program's output failed.");
        if (read == -3)
            throw new OperationCanceledException(token);
        if (read < 0)
            throw new TimeoutException();
        return (output, errors);
    }

    // Reads both pipes to their ends: 0, -2 at the deadline, -3 if canceled.
    int ReadBoth(ref Bytes output, ref Bytes errors, long deadline, CancellationToken token)
    {
        int outFd = _outputPipe?.Fd ?? -1;
        int errFd = _errorPipe?.Fd ?? -1;
        byte[] chunk = new byte[4096];
        while (outFd >= 0 || errFd >= 0)
        {
            int ready = ProcessNative.WaitEither(outFd, errFd, deadline, token);
            if (ready < 0)
                return ready;
            if ((ready & 1) != 0 && !Pull(ref outFd, ref output, chunk))
                outFd = -1;
            if ((ready & 2) != 0 && !Pull(ref errFd, ref errors, chunk))
                errFd = -1;
        }
        return 0;
    }

    // One read from a pipe poll said is ready: false at its end.
    static bool Pull(ref int fd, ref Bytes into, byte[] chunk)
    {
        int n = ProcessNative.ReadReady(fd, chunk);
        if (n > 0)
            into.Append(new ReadOnlySpan<byte>(chunk, 0, n));
        return n != 0 && n != -1;
    }

    /// <summary>
    /// The lines it writes to its standard output and error (both redirected), as
    /// they come, each with the stream it came from. TimeoutException after timeout.
    /// </summary>
    public IEnumerable<ProcessOutputLine> ReadAllLines(TimeSpan? timeout = null)
    {
        if (_outputPipe == null)
            throw new InvalidOperationException("StandardOut has not been redirected or the process hasn't started yet.");
        if (_errorPipe == null)
            throw new InvalidOperationException("StandardError has not been redirected.");
        return Lines(_outputPipe.Fd, _errorPipe.Fd, Deadline(timeout));
    }

    static IEnumerable<ProcessOutputLine> Lines(int outFd, int errFd, long deadline)
    {
        var output = new Bytes();
        var errors = new Bytes();
        byte[] chunk = new byte[4096];
        while (outFd >= 0 || errFd >= 0)
        {
            int ready = ProcessNative.WaitEither(outFd, errFd, deadline, default);
            if (ready == -1)
                throw new IOException("Polling the program's output failed.");
            if (ready < 0)
                throw new TimeoutException();
            if ((ready & 1) != 0 && !Pull(ref outFd, ref output, chunk))
                outFd = -1;
            while (output.TakeLine(outFd < 0) is string line)
                yield return new ProcessOutputLine(line, false);
            if ((ready & 2) != 0 && !Pull(ref errFd, ref errors, chunk))
                errFd = -1;
            while (errors.TakeLine(errFd < 0) is string line)
                yield return new ProcessOutputLine(line, true);
        }
    }

    // ---- ending -----------------------------------------------------------------

    /// <summary>Closes the pipes to it and lets go of it, without waiting for it or killing it.</summary>
    public void Close() => Dispose();

    /// <summary>Closes the pipes to it and lets go of it, without waiting for it or killing it.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _standardInput?.Dispose();
        _standardOutput?.Dispose();
        _standardError?.Dispose();
        _handle?.Dispose();
    }

    // ---- helpers ----------------------------------------------------------------

    // When a timeout runs out (Clock.Monotonic), or 0 for none.
    internal static long Deadline(TimeSpan? timeout)
    {
        if (timeout is not TimeSpan t)
            return 0;
        if (t == Timeout.InfiniteTimeSpan)
            return 0;
        // As .NET: from 0 to int.MaxValue milliseconds (24.8 days).
        if (t < TimeSpan.Zero || t.Ticks / TimeSpan.TicksPerMillisecond > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        return Clock.Monotonic + Math.Max(t.Ticks * 100, 1);
    }

    sealed class FiberJob<TState, TResult>
    {
        // Made by the static constructor (scripts/static-stores).
        public static readonly Action<FiberJob<TState, TResult>> Run = static j =>
        {
            Exception? thrown = Catch.Run(() => j.Body(j.State, j.Token), out TResult? result);
            if (thrown is OperationCanceledException)
                j.Completion.TrySetCanceled(j.Token);
            else if (thrown != null)
                j.Completion.TrySetException(thrown);
            else
                j.Completion.TrySetResult(result!);
        };

        public TState State = default!;
        public Func<TState, CancellationToken, TResult> Body = default!;
        public CancellationToken Token;
        public TaskCompletionSource<TResult> Completion = default!;
    }

    // Runs body on a new fiber; the task gets its result, is canceled if it
    // throws OperationCanceledException, and fails if it throws anything else.
    internal static Task<TResult> RunOnFiber<TState, TResult>(TState state, CancellationToken token, Func<TState, CancellationToken, TResult> body)
    {
        if (token.IsCancellationRequested)
            return Task.FromCanceled<TResult>(token);
        var job = new FiberJob<TState, TResult> { State = state, Body = body, Token = token, Completion = new TaskCompletionSource<TResult>() };
        Fiber.Spawn(job, FiberJob<TState, TResult>.Run);
        return job.Completion.Task;
    }

    // A growing byte buffer, for what a program writes.
    struct Bytes
    {
        [ScopeSafe("a local output buffer of one ReadToEnd-style call (Process.cs: `var output = new Bytes()`), passed by ref and gone when it returns", nameof(Append))]
        byte[]? _data;
        int _count;

        public void Append(ReadOnlySpan<byte> bytes)
        {
            if (_data == null || _count + bytes.Length > _data.Length)
            {
                byte[] bigger = new byte[Math.Max(_count + bytes.Length, _data == null ? 256 : _data.Length * 2)];
                if (_data != null)
                    new ReadOnlySpan<byte>(_data, 0, _count).CopyTo(bigger);
                _data = bigger;
            }
            bytes.CopyTo(new Span<byte>(_data, _count, bytes.Length));
            _count += bytes.Length;
        }

        public readonly string ToText()
        {
            if (_count == 0)
                return "";
            ReadOnlySpan<byte> bytes = new ReadOnlySpan<byte>(_data, 0, _count);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                bytes = bytes.Slice(3);
            return FileSystem.ToString(bytes);
        }

        public readonly byte[] ToArray()
        {
            byte[] array = new byte[_count];
            if (_count > 0)
                new ReadOnlySpan<byte>(_data, 0, _count).CopyTo(array);
            return array;
        }

        // The first whole line, without "\n" or "\r\n", taken off the front;
        // at the end, what's left (if anything) is the last line. Null if
        // there's no line yet.
        public string? TakeLine(bool atEnd)
        {
            if (_count == 0)
                return null;
            ReadOnlySpan<byte> bytes = new ReadOnlySpan<byte>(_data, 0, _count);
            int newline = 0;
            while (newline < bytes.Length && bytes[newline] != '\n')
                newline++;
            if (newline == bytes.Length)
                newline = -1;
            if (newline < 0 && !atEnd)
                return null;
            int end = newline < 0 ? _count : newline;
            int length = end > 0 && bytes[end - 1] == '\r' ? end - 1 : end;
            string line = FileSystem.ToString(bytes.Slice(0, length));
            int taken = newline < 0 ? _count : newline + 1;
            bytes.Slice(taken).CopyTo(new Span<byte>(_data, 0, _count - taken));
            _count -= taken;
            return line;
        }
    }
}

// The program's own end of a pipe to a child, as a Stream: what
// StandardInput, StandardOutput and StandardError are made of. A read or
// write that would wait lets the other fibers run.
sealed class PipeStream : Stream
{
    int _fd;
    readonly bool _writes;

    internal PipeStream(int fd, bool writes)
    {
        _fd = fd;
        _writes = writes;
    }

    internal int Fd => _fd;

    public override bool CanRead => !_writes && _fd >= 0;
    public override bool CanSeek => false;
    public override bool CanWrite => _writes && _fd >= 0;
    public override long Length => throw new NotSupportedException("A pipe has no length.");
    public override long Position
    {
        get => throw new NotSupportedException("A pipe has no position.");
        set => throw new NotSupportedException("A pipe has no position.");
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) => Read(new Span<byte>(buffer, offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_fd < 0)
            throw new ObjectDisposedException(nameof(PipeStream));
        if (_writes)
            throw new NotSupportedException("This is the writing end of the pipe.");
        int n = ProcessNative.Read(_fd, buffer, 0, default);
        return n < 0 ? 0 : n; // an error reads as the end, as a broken pipe does
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(new ReadOnlySpan<byte>(buffer, offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_fd < 0)
            throw new ObjectDisposedException(nameof(PipeStream));
        if (!_writes)
            throw new NotSupportedException("This is the reading end of the pipe.");
        if (ProcessNative.Write(_fd, buffer, 0, default) != 0)
            throw new IOException(ProcessNative.IsBrokenPipe(ProcessNative.Errno) ? "Broken pipe: the program has stopped reading." : "Writing to the program failed.");
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A pipe can't seek.");

    public override void SetLength(long value) => throw new NotSupportedException("A pipe has no length.");

    protected override void Dispose(bool disposing)
    {
        if (_fd >= 0)
        {
            ProcessNative.Close(_fd);
            _fd = -1;
        }
    }
}
