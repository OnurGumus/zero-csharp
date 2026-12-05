// zero-bitcode qemu-run: dotnet run of a microcontroller program in QEMU,
// with its arguments, as the repository's arm/run.sh runs one.
//
//   zero-bitcode qemu-run MACHINE PROGRAM.elf NAME [-- ARG...]
//
// QEMU hands the program its command line as one string, which the program's
// startup splits at spaces: each argument goes in its own arg= of
// -semihosting-config, with %XX for '%', a space, a tab and a line break
// (arm/semihost.c decodes them), and a comma written twice, as QEMU's option
// syntax wants. A terminal's typing reaches the program through QEMU's
// console; other input (a file, a pipe) is saved to a file the program reads
// instead, because the console can't say the input ended.
using System.Diagnostics;

namespace ZeroBitcode;

static class Qemu
{
    static ToolFailure Fail(string message) => new("qemu-run", message);

    // An empty argument is %00: written as nothing, the startup's split would
    // lose it between two spaces; decoded, it ends the C string at once.
    public static string Encode(string text) => text.Length == 0 ? "%00" : text
        .Replace("%", "%25").Replace(" ", "%20").Replace("\t", "%09").Replace("\n", "%0A")
        .Replace(",", ",,");

    public static int Run(string[] args)
    {
        int dashes = Array.IndexOf(args, "--");
        string[] mine = dashes < 0 ? args : args[..dashes];
        string[] programArgs = dashes < 0 ? [] : args[(dashes + 1)..];
        if (mine.Length != 3)
            throw Fail("usage: zero-bitcode qemu-run MACHINE PROGRAM.elf NAME [-- ARG...]");
        string machine = mine[0], program = mine[1], name = mine[2];
        if (!File.Exists(program)) throw Fail($"no {program}: build the program first");

        var info = new ProcessStartInfo("qemu-system-arm")
        {
            ArgumentList = { "-M", machine, "-nographic", "-serial", "none", "-monitor", "none" },
        };
        string config = "enable=on,target=native,arg=" + Encode(name);
        string? input = null;
        if (!Console.IsInputRedirected)
        {
            info.ArgumentList.Add("-chardev");
            info.ArgumentList.Add("stdio,id=console");
            config += ",chardev=console";
        }
        else
        {
            input = Path.GetTempFileName();
            using (var file = File.Create(input))
                Console.OpenStandardInput().CopyTo(file);
            config += ",arg=" + Encode("--zero-stdin=" + input);
            info.RedirectStandardInput = true;
        }
        foreach (string arg in programArgs)
            config += ",arg=" + Encode(arg);
        info.ArgumentList.Add("-semihosting-config");
        info.ArgumentList.Add(config);
        info.ArgumentList.Add("-kernel");
        info.ArgumentList.Add(program);
        try
        {
            Process qemu;
            try
            {
                qemu = Process.Start(info)!;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                throw Fail("there is no qemu-system-arm, which runs the program: install QEMU "
                    + "(macOS: brew install qemu; Ubuntu: apt install qemu-system-arm; Windows: "
                    + "https://www.qemu.org/download/), or run it on a real Pico 2 with -p:ZeroRun=board");
            }
            if (info.RedirectStandardInput) qemu.StandardInput.Close();
            qemu.WaitForExit();
            return qemu.ExitCode;
        }
        finally
        {
            if (input != null) File.Delete(input);
        }
    }
}
