// File input shared by GpuGrep and GpuJson on macOS and Linux.
// Validate and consume the same descriptor, including for empty files.
using System;
using System.Diagnostics.Contracts;
using System.Runtime.InteropServices;
using System.Text;

internal static class GpuInput
{
    [DllImport("libc")]
    static unsafe extern int open64(byte* path, int flags, uint mode);
    [DllImport("libc")]
    static unsafe extern int __fxstat64(int version, int fd, byte* stat);
    [DllImport("libc")]
    static unsafe extern nint read(int fd, byte* buffer, nuint count);
    [DllImport("libc", EntryPoint = "close")]
    internal static safe extern int Close(int fd);

    static int CheckedLength(uint mode, long size, int limit)
    {
        Contract.Ensures((Contract.Result<int>() >= 0) ==
            ((mode & 0xf000) == 0x8000 && size >= 0 && size <= limit));
        Contract.Ensures(Contract.Result<int>() == -1 ||
            (Contract.Result<int>() == size && size >= 0 && size <= limit));
        const uint typeMask = 0xf000, regular = 0x8000;
        if ((mode & typeMask) != regular || size < 0 || size > limit)
            return -1;
        return (int)size;
    }

    // The caller owns a successful descriptor. O_NONBLOCK prevents a FIFO
    // from waiting for a writer before we can check its type.
    internal static int Open(ReadOnlySpan<char> path, int limit, out int length)
    {
        length = 0;
        Span<byte> name = stackalloc byte[4096];
        if (path.IsEmpty || path.IndexOf('\0') >= 0 ||
            !Encoding.UTF8.TryGetBytes(path, name.Slice(0, name.Length - 1),
                out int n)) return -1;
        name[n] = 0;
        // O_RDONLY | O_CLOEXEC | O_NONBLOCK on Darwin and Linux.
        int flags = OperatingSystem.IsMacOS() ? 0x1000004 : 0x80800;
        // SAFETY: name is terminated. As in File.UnixCopy, mac/runtime.c
        // supplies the arm64 glibc layout. The stat buffer fits both ABIs.
        unsafe
        {
            int fd;
            fixed (byte* p = name) fd = open64(p, flags, 0);
            if (fd < 0) return -1;
            bool x64 = RuntimeInformation.ProcessArchitecture ==
                Architecture.X64;
            byte* stat = stackalloc byte[256];
            if (__fxstat64(x64 ? 1 : 0, fd, stat) == 0)
            {
                uint mode = *(uint*)(stat + (x64 ? 24 : 16));
                length = CheckedLength(mode, *(long*)(stat + 48), limit);
                if (length >= 0) return fd;
            }
            Close(fd);
            return -1;
        }
    }

    internal static bool Read(int fd, Span<byte> destination)
    {
        while (!destination.IsEmpty)
        {
            nint n;
            // SAFETY: read is bounded by the remaining space in the span.
            unsafe
            {
                fixed (byte* p = destination)
                    n = read(fd, p, (nuint)destination.Length);
            }
            if (n <= 0) return false;
            destination = destination.Slice((int)n);
        }
        return true;
    }

    internal static byte[]? ReadAll(ReadOnlySpan<char> path, int limit)
    {
        int fd = Open(path, limit, out int length);
        if (fd < 0) return null;
        var data = new byte[length];
        bool ok = Read(fd, data);
        Close(fd);
        return ok ? data : null;
    }
}
