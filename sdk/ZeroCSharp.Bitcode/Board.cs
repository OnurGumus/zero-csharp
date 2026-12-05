// zero-bitcode board-run: dotnet run of a Pico 2 program on a real board
// (ZeroRun=board), as the repository's arm/board.sh runs one.
//
//   zero-bitcode board-run BOARD.elf BOARD.uf2 [--serial PORT] [--timeout SECONDS] [-- ARG...]
//
// 1. The arguments go into a copy of the program, in the 256-byte slot
//    arm/rp2350.c reads at startup (a board has no command line): the magic
//    "ZERO-ARGUMENTS:1", the count, then each argument and a zero byte.
// 2. The console's serial port is opened before the program starts, so
//    nothing it prints is lost: --serial, PICO_SERIAL, or the first USB
//    serial port (/dev/cu.usbmodem*, /dev/ttyACM*, or a COM port on Windows).
// 3. The program is installed the first way that works: copied to a Pico 2
//    in BOOTSEL mode (the drive named RP2350), or written to flash over a
//    Debug Probe with OpenOCD.
// 4. What arrives on the console is printed until the "--- exit code N ---"
//    line rp2350.c ends with, and the tool exits with N.
using System.Diagnostics;
using System.Text;

namespace ZeroBitcode;

static class Board
{
    static ToolFailure Fail(string message) => new("board-run", message);

    const string Magic = "ZERO-ARGUMENTS:1";
    const int SlotSize = 256;
    const int MaxArguments = 8;

    public static int Run(string[] args)
    {
        string? serialOption = null;
        int timeout = 0;
        var files = new List<string>();
        var programArgs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--")
            {
                programArgs.AddRange(args[(i + 1)..]);
                break;
            }
            if (args[i] == "--serial" && i + 1 < args.Length) serialOption = args[++i];
            else if (args[i] == "--timeout" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out timeout) || timeout < 0)
                    throw Fail($"--timeout takes a number of seconds, not {args[i]}");
            }
            else files.Add(args[i]);
        }
        if (files.Count != 2)
            throw Fail("usage: zero-bitcode board-run BOARD.elf BOARD.uf2 [--serial PORT] [--timeout SECONDS] [-- ARG...]");
        string elf = files[0], uf2 = files[1];
        foreach (var file in files)
            if (!File.Exists(file)) throw Fail($"no {file}: build the program first (dotnet build -p:ZeroTarget=pico2)");

        string copies = Directory.CreateTempSubdirectory("zero-board-").FullName;
        SerialConsole? listener = null;
        try
        {
            string elfCopy = Path.Combine(copies, Path.GetFileName(elf));
            string uf2Copy = Path.Combine(copies, Path.GetFileName(uf2));
            File.WriteAllBytes(elfCopy, WithArguments(elf, programArgs));
            File.WriteAllBytes(uf2Copy, WithArguments(uf2, programArgs));

            string? serial = serialOption ?? Environment.GetEnvironmentVariable("PICO_SERIAL");
            if (string.IsNullOrEmpty(serial)) serial = FindSerial();
            if (serial != null) listener = SerialConsole.Open(serial);

            Install(Path.GetFileNameWithoutExtension(uf2), elfCopy, uf2Copy, () => listener?.Forget());

            if (listener == null)
            {
                Note("Installed. No serial port found for its console (set PICO_SERIAL, or ZeroBoardSerial, to one).");
                return 0;
            }
            return listener.PrintUntilExit(timeout);
        }
        finally
        {
            listener?.Dispose();
            try { Directory.Delete(copies, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>The file's bytes with the arguments in its one empty argument slot.</summary>
    public static byte[] WithArguments(string file, IReadOnlyList<string> args)
    {
        byte[] data = File.ReadAllBytes(file);
        byte[] empty = new byte[SlotSize];
        Encoding.ASCII.GetBytes(Magic).CopyTo(empty, 0);
        int at = data.AsSpan().IndexOf(empty);
        if (at < 0 || data.AsSpan(at + 1).IndexOf(empty) >= 0)
            throw Fail($"{file} has no empty argument slot: rebuild it with this SDK");
        if (args.Count > MaxArguments) throw Fail($"at most {MaxArguments} arguments");
        var slot = new List<byte>(Encoding.ASCII.GetBytes(Magic)) { (byte)args.Count };
        foreach (var arg in args)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(arg);
            if (Array.IndexOf(bytes, (byte)0) >= 0) throw Fail("an argument can't hold a zero character");
            slot.AddRange(bytes);
            slot.Add(0);
        }
        if (slot.Count > SlotSize)
            throw Fail($"the arguments take more than {SlotSize - Magic.Length - 1} bytes");
        slot.CopyTo(data, at);
        return data;
    }

    static void Note(string line) => Console.Error.WriteLine(line);

    static string? FindSerial()
    {
        if (OperatingSystem.IsWindows()) return WindowsSerial();
        foreach (var pattern in new[] { "cu.usbmodem", "ttyACM" })
        {
            var found = Directory.Exists("/dev")
                ? Directory.GetFiles("/dev", pattern + "*").Order(StringComparer.Ordinal).FirstOrDefault()
                : null;
            if (found != null) return found;
        }
        return null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static string? WindowsSerial()
    {
        // The ports Windows has, from the registry, as mode.com and
        // SerialPort.GetPortNames list them: USB serial ports (usbser) first.
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        if (key == null) return null;
        var ports = key.GetValueNames()
            .Select(name => (name, port: key.GetValue(name) as string))
            .Where(p => p.port != null)
            .OrderBy(p => p.name.Contains("USBSER", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(p => p.port!)
            .ToList();
        return ports.FirstOrDefault();
    }

    static void Install(string name, string elf, string uf2, Action starting)
    {
        string? drive = FindDrive();
        if (drive != null)
        {
            Note($"Copying {name}.uf2 to {drive}...");
            // In BOOTSEL mode no program runs: what arrives is the new one's.
            File.Copy(uf2, Path.Combine(drive, name + ".uf2"), overwrite: true);
            return;
        }
        // OpenOCD reads its -c commands as Tcl: braces keep the path whole.
        // Two runs: the first writes the program and leaves the board
        // halted, so what has arrived on the console by its end is the old
        // program's (its "--- exit code" line would end the run) and is
        // dropped; the second starts the new one. One run with a marker
        // between the two can't tell them apart: OpenOCD goes on to start
        // the program without waiting for anyone to read the marker.
        //
        // The start isn't OpenOCD's "reset run": it resets each core in
        // turn, and core 1's reset (SYSRESETREQ from core 1 resets only core
        // 1 on the RP2350) came after the new program had started it,
        // sending it back to the boot ROM (a real Pico 2, samples/Cores.cs).
        // So both cores are let go of (DHCSR without C_DEBUGEN), then core 0
        // restarts the whole chip once (AIRCR SYSRESETREQ).
        string tclPath = "{" + elf.Replace('\\', '/') + "}";
        Note($"Writing {name}.elf to flash with OpenOCD...");
        RunOpenOcd($"program {tclPath} verify");
        starting();
        RunOpenOcd("init",
            "targets rp2350.cm1", "mww 0xE000EDF0 0xA05F0000",
            "targets rp2350.cm0", "mww 0xE000EDF0 0xA05F0000", "mww 0xE000ED0C 0x05FA0004");
    }

    static void RunOpenOcd(params string[] commands)
    {
        var openocd = new ProcessStartInfo("openocd")
        {
            ArgumentList = { "-f", "interface/cmsis-dap.cfg", "-f", "target/rp2350.cfg", "-c", "adapter speed 5000" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string command in commands)
        {
            openocd.ArgumentList.Add("-c");
            openocd.ArgumentList.Add(command);
        }
        openocd.ArgumentList.Add("-c");
        openocd.ArgumentList.Add("shutdown");
        Process process;
        try
        {
            process = Process.Start(openocd)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw Fail("No Pico 2 to install on: hold BOOTSEL while plugging it in (it shows up as a drive "
                + "named RP2350), or connect a Debug Probe and install a current OpenOCD, one with "
                + "RP2350 support (macOS: brew install --HEAD open-ocd).");
        }
        // OpenOCD writes its progress to stderr; kept, and shown if it fails.
        var log = new StringBuilder();
        DataReceivedEventHandler keep = (_, e) =>
        {
            if (e.Data == null) return;
            lock (log) log.AppendLine(e.Data);
        };
        process.OutputDataReceived += keep;
        process.ErrorDataReceived += keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            string text;
            lock (log) text = log.ToString();
            Console.Error.Write(text);
            if (text.Contains("rp2350.cfg", StringComparison.Ordinal) && text.Contains("couldn't open", StringComparison.OrdinalIgnoreCase))
                throw Fail("this OpenOCD has no RP2350 support: install a current one (macOS: brew install --HEAD open-ocd)");
            throw Fail("OpenOCD couldn't write the program (above): is the Debug Probe's D port wired to the Pico 2's DEBUG pins, and the Pico 2 powered?");
        }
    }


    static string? FindDrive()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady && drive.VolumeLabel == "RP2350") return drive.RootDirectory.FullName;
                }
                catch (IOException) { }
            }
            return null;
        }
        string user = Environment.UserName;
        foreach (var candidate in new[] { "/Volumes/RP2350", $"/media/{user}/RP2350", $"/run/media/{user}/RP2350" })
            if (Directory.Exists(candidate)) return candidate;
        return null;
    }

    /// <summary>The board's console: what arrives on its serial port.</summary>
    sealed class SerialConsole : IDisposable
    {
        readonly Process? _reader;
        readonly Stream _input;
        // What has arrived and isn't shown yet: emptied as it's shown, so a
        // board that talks for hours doesn't fill the host's memory.
        readonly MemoryStream _received = new();
        readonly Thread _thread;
        volatile bool _closed;

        SerialConsole(Process? reader, Stream input)
        {
            _reader = reader;
            _input = input;
            _thread = new Thread(Read) { IsBackground = true };
            _thread.Start();
        }

        public static SerialConsole Open(string serial)
        {
            if (OperatingSystem.IsWindows())
            {
                // mode sets the port's speed, which Windows keeps for the next
                // open: 115200 baud, 8 bits, no parity, one stop bit. Named
                // with its .com: Process looks for a .exe when it has none.
                string port = serial.StartsWith(@"\\.\", StringComparison.Ordinal) ? serial[4..] : serial;
                using (var mode = Process.Start(new ProcessStartInfo("mode.com", $"{port} BAUD=115200 PARITY=n DATA=8 STOP=1")
                {
                    RedirectStandardOutput = true,
                })!)
                {
                    mode.StandardOutput.ReadToEnd();
                    mode.WaitForExit();
                    if (mode.ExitCode != 0) throw Fail($"Can't set up {port} for its console (mode failed on it)");
                }
                try
                {
                    var stream = new FileStream(@"\\.\" + port, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1);
                    return new SerialConsole(null, stream);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw Fail($"Can't open {port} for its console: {e.Message} (is a terminal program using it?)");
                }
            }
            // stty sets the port up through the same open that reads it, so
            // nothing can put it back to its old speed in between: the R it
            // prints says the port is open and set up, then cat passes on what
            // arrives. A port that never answers leaves open() waiting, so
            // the R gets two seconds.
            if (!File.Exists(serial)) throw Fail($"There is no serial port {serial}");
            var info = new ProcessStartInfo("/bin/sh")
            {
                // The port on descriptor 3, not stdin: the terminal's input
                // stays with dotnet run.
                ArgumentList = { "-c", "exec 3<\"$1\" && stty 115200 raw -echo <&3 && printf R && exec cat <&3", "sh", serial },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            var reader = Process.Start(info)!;
            var output = reader.StandardOutput.BaseStream;
            var ready = new byte[1];
            var read = output.ReadAsync(ready, 0, 1);
            if (!read.Wait(TimeSpan.FromSeconds(2)))
            {
                try { reader.Kill(); } catch (InvalidOperationException) { }
                throw Fail($"Can't open {serial} for its console (no answer in 2 seconds)");
            }
            if (read.Result != 1 || ready[0] != (byte)'R')
            {
                string why = reader.StandardError.ReadToEnd().Trim();
                throw Fail($"Can't read {serial} for its console{(why.Length > 0 ? ": " + why : "")}"
                    + (OperatingSystem.IsLinux() ? " (are you in the dialout group?)" : ""));
            }
            return new SerialConsole(reader, output);
        }

        /// <summary>Drops what has arrived so far: it isn't the new program's.</summary>
        public void Forget()
        {
            lock (_received) _received.SetLength(0);
        }

        void Read()
        {
            var buffer = new byte[4096];
            try
            {
                int n;
                while ((n = _input.Read(buffer, 0, buffer.Length)) > 0)
                    lock (_received) _received.Write(buffer, 0, n);
            }
            catch (Exception) when (_closed) { }
            catch (IOException) { }
        }

        /// <summary>Prints what arrives until rp2350.c's "--- exit code N ---" line; returns N.</summary>
        public int PrintUntilExit(int timeoutSeconds)
        {
            var stdout = Console.OpenStandardOutput();
            var line = new List<byte>();
            var clock = Stopwatch.StartNew();
            while (timeoutSeconds == 0 || clock.Elapsed.TotalSeconds < timeoutSeconds)
            {
                byte[] fresh;
                lock (_received)
                {
                    fresh = _received.ToArray();
                    _received.SetLength(0);
                }
                if (fresh.Length == 0)
                {
                    if (!_thread.IsAlive) throw Fail("the serial port closed: was the board unplugged?");
                    Thread.Sleep(50);
                    continue;
                }
                // What the board sends is bytes, not always text (a restart
                // starts with noise): passed on as they come, without \r or \0.
                var output = new List<byte>(fresh.Length);
                foreach (byte b in fresh)
                {
                    if (b == '\r' || b == 0) continue;
                    output.Add(b);
                    if (b != '\n')
                    {
                        line.Add(b);
                        continue;
                    }
                    if (ExitCode(line) is int code)
                    {
                        stdout.Write(output.ToArray());
                        stdout.Flush();
                        return code;
                    }
                    line.Clear();
                }
                stdout.Write(output.ToArray());
                stdout.Flush();
            }
            Note($"board-run: no exit after {timeoutSeconds} seconds");
            return 124;
        }

        static int? ExitCode(List<byte> line)
        {
            string text = Encoding.Latin1.GetString(line.ToArray());
            const string start = "--- exit code ", end = " ---";
            // The length first: "--- exit code ---" has both ends, overlapping.
            if (text.Length <= start.Length + end.Length
                || !text.StartsWith(start, StringComparison.Ordinal) || !text.EndsWith(end, StringComparison.Ordinal))
                return null;
            return int.TryParse(text.AsSpan(start.Length, text.Length - start.Length - end.Length),
                System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture,
                out int code) ? code : null;
        }

        public void Dispose()
        {
            _closed = true;
            if (_reader != null)
            {
                try { _reader.Kill(); } catch (InvalidOperationException) { }
                _reader.Dispose();
            }
            _input.Dispose();
        }
    }
}
