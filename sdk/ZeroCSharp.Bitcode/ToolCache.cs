// The SDK and ZeroScript CLI share the same pinned Wasmtime runtime and
// verified download cache. The CLI never needs any of the SDK compilers.
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ZeroBitcode;

/// <summary>A tool's failure: printed as "tool: message", exit code 1.</summary>
sealed class ToolFailure(string tool, string message) : Exception(message)
{
    public string Tool { get; } = tool;
}

static partial class Tools
{
    public static ToolFailure Fail(string message) => new("zero-bitcode", message);

    // wasmtime: runs a WebAssembly program for dotnet run (WasmBuild.cs).
    public const string WasmtimeVersion = "v50.0.1";
    static readonly Dictionary<string, (string File, string Sha256)> Wasmtime = new()
    {
        ["x86_64-linux"] = ("x86_64-linux.tar.xz", "685466455dd42a14774a86c36c8f2e45cbb9bd6d92a850139315df60a75498a5"),
        ["arm64-linux"] = ("aarch64-linux.tar.xz", "d737e077416d78fbfb0a008229ec27d6a0fd5a4924874b8c38b293c850cf4094"),
        ["arm64-macos"] = ("aarch64-macos.tar.xz", "960e5216c7ebd7e9b45e6561d15821b8b801b7d54aee28c7b91921aeb30c65c8"),
        ["x86_64-macos"] = ("x86_64-macos.tar.xz", "ea1818fa8cbb51524847ab2ad22197e0051594fdc96cbd0cc2afb65832e11925"),
        ["x86_64-windows"] = ("x86_64-windows.zip", "c3646ee2de8cfcefe532e75852e1fd2728d78c3fcc43251794803a698d1c30ca"),
        ["arm64-windows"] = ("aarch64-windows.zip", "2fe15ad13e1ed2f975ff530a335aa6cc8cd63548517321fc9e96ab1dec9db046"),
    };

    // This machine as the WASI SDK names its builds: arm64-macos and so on.
    static string WasiHost()
    {
        string arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "arm64",
            _ => throw Fail($"the WASI SDK has no build for this machine ({RuntimeInformation.OSArchitecture})"),
        };
        if (OperatingSystem.IsMacOS()) return arch + "-macos";
        if (OperatingSystem.IsLinux()) return arch + "-linux";
        if (OperatingSystem.IsWindows()) return arch + "-windows";
        throw Fail($"the WASI SDK has no build for this machine ({RuntimeInformation.OSDescription})");
    }

    /// <summary>wasmtime's folder (with the wasmtime program in it), downloaded if needed.</summary>
    public static string WasmtimeFolder()
    {
        string host = WasiHost();
        var (suffix, sha256) = Wasmtime[host];
        string file = $"wasmtime-{WasmtimeVersion}-{suffix}";
        string folder = Path.Combine(CacheRoot(), $"wasmtime-{WasmtimeVersion}-{host}");
        Ensure(folder, $"wasmtime {WasmtimeVersion} ({host})",
            $"https://github.com/bytecodealliance/wasmtime/releases/download/{WasmtimeVersion}/{file}",
            sha256, (archive, into) =>
            {
                MoveOnlyFolder(archive, file, into);
                MakeExecutable(into);
            });
        return folder;
    }

    // Unpacks an archive that holds one folder, as `into`.
    static void MoveOnlyFolder(string archive, string file, string into)
    {
        string unpacked = into + ".unpack";
        if (Directory.Exists(unpacked))
            Directory.Delete(unpacked, recursive: true);
        Directory.CreateDirectory(unpacked);
        if (file.EndsWith(".zip", StringComparison.Ordinal))
            ZipFile.ExtractToDirectory(archive, unpacked);
        else
            Unpack(archive, file, unpacked, executables: null);
        string[] top = Directory.GetDirectories(unpacked);
        if (top.Length != 1)
            throw Fail($"{file} doesn't hold one folder, as expected");
        Directory.Delete(into);
        Directory.Move(top[0], into);
        Directory.Delete(unpacked, recursive: true);
    }

    public static string CacheRoot()
    {
        string? chosen = Environment.GetEnvironmentVariable("ZERO_TOOLS_CACHE");
        if (!string.IsNullOrEmpty(chosen))
            return Path.GetFullPath(chosen);
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroCSharp", "tools");
        string? xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        string cache = string.IsNullOrEmpty(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache")
            : xdg;
        return Path.Combine(cache, "zerocsharp", "tools");
    }

    // .tar.xz (Linux, macOS) or .7z (Windows), by SharpCompress: .NET reads
    // neither, and a system's tar may lack xz (Debian's and Ubuntu's images
    // do) or 7z.
    static void Unpack(string archive, string name, string into, string? executables = "llvm-mos/bin")
    {
        var options = new SharpCompress.Common.ExtractionOptions
        {
            ExtractFullPath = true,
            Overwrite = true,
            // llvm-mos's bin/ has links (clang to clang-<version>, and others).
            SymbolicLinkHandler = (link, target) => File.CreateSymbolicLink(link, target),
        };
        var readerOptions = new SharpCompress.Readers.ReaderOptions();
        if (name.EndsWith(".7z", StringComparison.Ordinal))
        {
            // A 7z archive is read through its index, not as a stream.
            using var sevenZip = SharpCompress.Archives.SevenZip.SevenZipArchive.OpenArchive(archive, readerOptions);
            using var reader = sevenZip.ExtractAllEntries();
            SharpCompress.Readers.IReaderExtensions.WriteAllToDirectory(reader, into, options);
        }
        else
        {
            using var reader = SharpCompress.Readers.ReaderFactory.OpenReader(archive, readerOptions);
            SharpCompress.Readers.IReaderExtensions.WriteAllToDirectory(reader, into, options);
        }

        if (executables != null)
            MakeExecutable(Path.Combine(into, executables));
    }

    // An archive's permissions aren't restored: its programs need to run.
    static void MakeExecutable(string bin)
    {
        if (OperatingSystem.IsWindows())
            return;
        foreach (string program in Directory.EnumerateFiles(bin))
        {
            if (File.ResolveLinkTarget(program, returnFinalTarget: false) is null)
                File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    // Downloads, checks and unpacks into `folder`, once: a finished folder
    // has a .complete file, and a lock keeps two builds from doing it at once.
    static void Ensure(string folder, string what, string url, string sha256, Action<string, string> unpack)
    {
        string done = folder + ".complete";
        if (File.Exists(done))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        using FileStream lockFile = Lock(folder + ".lock");
        if (File.Exists(done))
            return;

        string archive = folder + ".download";
        Console.Error.WriteLine($"zero-bitcode: downloading {what} into {Path.GetDirectoryName(folder)}, once...");
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
            using (Stream source = http.GetStreamAsync(url).GetAwaiter().GetResult())
            using (FileStream target = File.Create(archive))
                source.CopyTo(target);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            throw Fail($"couldn't download {what} from {url}: {e.Message}. The first use needs the internet.");
        }

        string actual;
        using (FileStream stream = File.OpenRead(archive))
            actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (actual != sha256)
        {
            File.Delete(archive);
            throw Fail($"{url} isn't the file expected (SHA-256 {actual}, expected {sha256})");
        }

        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        unpack(archive, folder);
        File.Delete(archive);
        File.WriteAllText(done, url + "\n");
    }

    static FileStream Lock(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (attempt < 3600)
            {
                Thread.Sleep(1000);     // another build is downloading
            }
        }
    }
}
