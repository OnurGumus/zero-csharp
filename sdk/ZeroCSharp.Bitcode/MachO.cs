// zero-bitcode macho-platform OBJECT PLATFORM MINOS: marks a Mach-O object as
// built for another of Apple's platforms, in place.
//
// bflat compiles for Apple's arm64 only as macOS (--os macos), and its object
// says so in its LC_BUILD_VERSION load command. iOS runs the same arm64 code,
// but Apple's ld and ld64.lld both refuse to put an object built for macOS
// into a program for another platform ("has platform macOS, which is
// different from target platform iOS Simulator"). This rewrites the
// command's platform and minimum OS version; the SDK version it names stays.
using System.Buffers.Binary;

namespace ZeroBitcode;

static class MachO
{
    const uint Magic64 = 0xFEEDFACF;
    const uint LcBuildVersion = 0x32;
    const int HeaderSize = 32; // mach_header_64

    // Platform numbers from <mach-o/loader.h>, by the names ld's
    // -platform_version takes.
    static readonly Dictionary<string, uint> Platforms = new()
    {
        ["macos"] = 1,
        ["ios"] = 2,
        ["ios-simulator"] = 7,
    };

    public static void Platform(string[] args)
    {
        if (args.Length != 3)
            throw new ToolFailure("macho-platform", "usage: zero-bitcode macho-platform OBJECT macos|ios|ios-simulator MINOS");
        string path = args[0];
        if (!Platforms.TryGetValue(args[1], out uint platform))
            throw new ToolFailure("macho-platform", $"unknown platform '{args[1]}' (macos, ios or ios-simulator)");
        uint minos = Version(args[2]);

        byte[] data = File.ReadAllBytes(path);
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic64)
            throw new ToolFailure("macho-platform", $"{path}: not a 64-bit Mach-O object");
        uint commands = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        int offset = HeaderSize;
        bool found = false;
        for (uint i = 0; i < commands; i++)
        {
            if (offset + 8 > data.Length)
                throw new ToolFailure("macho-platform", $"{path}: load commands run past the end of the file");
            uint command = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
            if (size < 8 || offset + size > data.Length)
                throw new ToolFailure("macho-platform", $"{path}: a load command of size {size} at {offset}");
            if (command == LcBuildVersion)
            {
                // build_version_command: cmd, cmdsize, platform, minos, sdk, ntools.
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 8), platform);
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + 12), minos);
                found = true;
            }
            offset += (int)size;
        }
        if (!found)
            throw new ToolFailure("macho-platform", $"{path}: no LC_BUILD_VERSION load command");
        File.WriteAllBytes(path, data);
    }

    // Redirect only ARM64_RELOC_BRANCH26 calls in bflat's managed code.
    // Other references (addresses, unwind info and debug symbols) still
    // refer to the original function, as does the new wrapper's fallback.
    public static byte[]? RedirectCalls(byte[] data, string target, string wrapper)
    {
        int Read(int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
        if (data.Length < HeaderSize || (uint)Read(0) != Magic64 || Read(4) != 0x0100000c ||
            Read(12) != 1) return null; // MH_OBJECT, CPU_TYPE_ARM64
        int sym = 0, dysym = 0, section = 0, index = 0, offset = HeaderSize;
        for (int i = 0; i < Read(16); i++)
        {
            int size = Read(offset + 4);
            if (size < 8 || size > data.Length - offset) return null;
            switch (Read(offset))
            {
                case 2: sym = offset; break; // LC_SYMTAB
                case 11: dysym = offset; break; // LC_DYSYMTAB
                case 25: // LC_SEGMENT_64
                    for (int j = 0; j < Read(offset + 64); j++)
                    {
                        int entry = offset + 72 + j * 80;
                        if (!data.AsSpan(entry).StartsWith("__managedcode\0"u8)) continue;
                        section = entry;
                        index = j + 1;
                    }
                    break;
                case (int)LcBuildVersion: break;
                default: return null;
            }
            offset += size;
        }
        if (sym == 0 || dysym == 0 || section == 0) return null;
        int table = Read(sym + 8), count = Read(sym + 12), strings = Read(sym + 16), length = Read(sym + 20);
        // Only bflat's layout with undefined symbols last and a trailing
        // string table. Adding one nlist_64 leaves all old indices valid.
        if (count >= 0xffffff || table + 16L * count != strings || strings + (long)length != data.Length ||
            Read(dysym + 24) + Read(dysym + 28) != count) return null;
        byte[] name = System.Text.Encoding.ASCII.GetBytes(target + "\0");
        byte[] extra = System.Text.Encoding.ASCII.GetBytes(wrapper + "\0");
        int symbol = -1;
        for (int i = 0; i < count; i++)
        {
            int entry = table + 16 * i;
            var text = data.AsSpan(strings + Read(entry));
            if (text.StartsWith(extra)) return null;
            if (!text.StartsWith(name)) continue;
            if (symbol >= 0 || data[entry + 4] != 0x1f || data[entry + 5] != index) return null;
            symbol = i;
        }
        if (symbol < 0) return null;
        var result = new byte[data.Length + 16 + extra.Length];
        void Write(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at), value);
        data.AsSpan(0, strings).CopyTo(result);
        data.AsSpan(strings).CopyTo(result.AsSpan(strings + 16));
        extra.CopyTo(result, data.Length + 16);
        Write(strings, length);
        result[strings + 4] = 1; // N_UNDF | N_EXT
        Write(sym + 12, count + 1);
        Write(sym + 16, strings + 16);
        Write(sym + 20, length + extra.Length);
        Write(dysym + 28, Read(dysym + 28) + 1);
        bool changed = false;
        for (int i = 0; i < Read(section + 60); i++)
        {
            int relocation = Read(section + 56) + i * 8;
            const int branch = 0x2d000000; // external, PC-relative, four bytes
            if (Read(relocation + 4) != (branch | symbol)) continue;
            Write(relocation + 4, branch | count);
            changed = true;
        }
        return changed ? result : null;
    }

    // "17.0" or "17.0.1" as xxxx.yy.zz in nibbles, the way Mach-O stores it.
    static uint Version(string text)
    {
        string[] parts = text.Split('.');
        if (parts.Length is < 1 or > 3 || !parts.All(p => uint.TryParse(p, out _)))
            throw new ToolFailure("macho-platform", $"'{text}' isn't a version such as 17.0");
        uint major = uint.Parse(parts[0]);
        uint minor = parts.Length > 1 ? uint.Parse(parts[1]) : 0;
        uint patch = parts.Length > 2 ? uint.Parse(parts[2]) : 0;
        if (major > 0xFFFF || minor > 0xFF || patch > 0xFF)
            throw new ToolFailure("macho-platform", $"'{text}' is out of range");
        return (major << 16) | (minor << 8) | patch;
    }
}
