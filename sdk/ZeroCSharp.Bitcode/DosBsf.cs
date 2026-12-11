// zero-bitcode dos-bsf PROGRAM.exe ADDRESS...: turns each `rep bsf` at the
// given addresses (hexadecimal, as llvm-objdump prints them) into `nop; bsf`,
// the same length, in place.
//
// Why: LLVM compiles a count of trailing zeros whose value at zero doesn't
// matter to `rep bsf` whenever it doesn't optimize for size, for any x86, and
// no switch turns that off. Any C# can lead to one: x / n, with n known to be
// 1, 2 or 4, becomes a shift by n's trailing zeros. `rep bsf` is the encoding
// of tzcnt (BMI1, 2013), which newer processors run faster; older ones run it
// as bsf, but a 386 isn't documented to ignore the rep, and build.sh's check
// for instructions newer than a 386 refuses it. Without BMI1, LLVM never uses
// tzcnt's own answer at zero, so bsf is what it means. (Turning LLVM's
// assembly back into an object doesn't work: it can't read back its own COFF
// section names for C# types, Array<UInt8>.)

using System.Reflection.PortableExecutable;

namespace ZeroBitcode;

static class DosBsf
{
    public static void Run(string program, string[] addresses)
    {
        byte[] bytes = File.ReadAllBytes(program);
        PEHeaders headers;
        using (var reader = new PEReader(new MemoryStream(bytes)))
            headers = reader.PEHeaders;
        ulong imageBase = headers.PEHeader!.ImageBase;
        foreach (string text in addresses)
        {
            if (!ulong.TryParse(text.TrimEnd(':'), System.Globalization.NumberStyles.HexNumber, null, out ulong address))
                throw new ToolFailure("dos-bsf", $"{text} isn't a hexadecimal address");
            int offset = FileOffset(headers, address - imageBase)
                ?? throw new ToolFailure("dos-bsf", $"{text} isn't in a section of {program}");
            // rep bsf, with a 16-bit operand's prefix before or after the rep.
            if (Is(bytes, offset, 0xF3, 0x0F, 0xBC) || Is(bytes, offset, 0xF3, 0x66, 0x0F, 0xBC))
                bytes[offset] = 0x90;                       // nop, then [66] 0F BC: bsf
            else if (Is(bytes, offset, 0x66, 0xF3, 0x0F, 0xBC))
            {
                bytes[offset] = 0x90;                       // the prefix stays next to its instruction
                bytes[offset + 1] = 0x66;
            }
            else
                throw new ToolFailure("dos-bsf", $"no rep bsf at {text} in {program}");
            // Each one named: a decode of bytes that aren't code would show here.
            Console.WriteLine($"[dos]   {Path.GetFileName(program)}: rep bsf at {text.TrimEnd(':')} made bsf");
        }
        File.WriteAllBytes(program, bytes);
    }

    static int? FileOffset(PEHeaders headers, ulong rva)
    {
        foreach (SectionHeader section in headers.SectionHeaders)
            if (rva >= (ulong)section.VirtualAddress && rva < (ulong)section.VirtualAddress + (ulong)section.SizeOfRawData)
                return (int)(rva - (ulong)section.VirtualAddress) + section.PointerToRawData;
        return null;
    }

    static bool Is(byte[] bytes, int offset, params byte[] expected)
    {
        if (offset < 0 || offset + expected.Length > bytes.Length)
            return false;
        for (int k = 0; k < expected.Length; k++)
            if (bytes[offset + k] != expected[k])
                return false;
        return true;
    }
}
