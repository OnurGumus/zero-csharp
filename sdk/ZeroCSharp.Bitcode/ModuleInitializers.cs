// The C64, the Commander X16 and the microcontrollers run no
// [ModuleInitializer] (zerocore/Runtime/Startup.cs), but NativeAOT-LLVM
// compiles every module's, and all it calls: one enum of a referenced library
// that is turned into text brought 12 KB of names and tables nobody reads into
// a C64 program. So these targets compile a copy of each assembly whose module
// has no constructor. A copy, because a library's dll serves every target;
// patched in place, so that its debug information still fits.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ZeroBitcode;

static class ModuleInitializers
{
    // The assembly to compile instead: a copy in FOLDER, or PATH itself if its
    // module has no constructor.
    public static string Drop(string path, string folder)
    {
        byte[] image = File.ReadAllBytes(path);
        int flags = ConstructorFlags(image);
        if (flags < 0)
            return path;
        // Without RTSpecialName, .cctor is a name like any other, and nothing
        // calls the method. Its body stays: the C# compiler can give another
        // method with the same code the same body.
        image[flags + 1] &= unchecked((byte)~((int)MethodAttributes.RTSpecialName >> 8));
        Directory.CreateDirectory(folder);
        string copy = Path.Combine(folder, Path.GetFileName(path));
        File.WriteAllBytes(copy, image);
        string symbols = Path.ChangeExtension(path, ".pdb");
        // (File.Copy would keep a read-only file read-only, and Windows then
        // refuses the next build to delete it.)
        if (File.Exists(symbols))
            File.WriteAllBytes(Path.ChangeExtension(copy, ".pdb"), File.ReadAllBytes(symbols));
        return copy;
    }

    // Where the file has the flags (2 bytes) of <Module>..cctor, or -1.
    static int ConstructorFlags(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image));
        if (!pe.HasMetadata)
            return -1;
        MetadataReader md = pe.GetMetadataReader();
        // The first type is always <Module>.
        foreach (MethodDefinitionHandle handle in md.GetTypeDefinition(md.TypeDefinitions.First()).GetMethods())
        {
            if (!md.StringComparer.Equals(md.GetMethodDefinition(handle).Name, ".cctor"))
                continue;
            // A row of the MethodDef table: RVA (4 bytes), ImplFlags (2), Flags.
            return pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodDef)
                + (MetadataTokens.GetRowNumber(handle) - 1) * md.GetTableRowSize(TableIndex.MethodDef) + 6;
        }
        return -1;
    }
}
