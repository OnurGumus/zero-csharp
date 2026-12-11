// zero-bitcode thread-capture PROGRAM.dll [REFERENCE.dll...]: the SDK's
// ZERO028, an arena, an ArenaList or a Dict shared between threads without
// a lock (the rules: scripts/thread-capture/Program.cs and Capture.cs,
// compiled in here). The references are zerocore and lib/ (and any other
// library the program's code reaches), whose code a body's calls are
// followed into. Writes one MSBuild warning line per report, at the
// method's first line when the program has a portable PDB next to it.

using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

#nullable disable

static class ThreadCaptureCommand
{
    public static int Run(string program, string[] references)
    {
        var own = new Module(program);
        var modules = new List<Module> { own };
        // The first of a name: the SDK passes zerocore and lib/ first, then
        // the program's references, which may name them again.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileName(program) };
        foreach (string path in references)
            if (File.Exists(path) && names.Add(Path.GetFileName(path)))
                modules.Add(new Module(path));
        var world = new World(modules);
        var capture = new Capture(world);
        using MetadataReaderProvider pdb = OpenPdb(program);
        MetadataReader pdbReader = pdb?.GetMetadataReader();
        foreach (MethodDefinitionHandle h in own.Reader.MethodDefinitions)
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
            capture.HandOffs(own, h, found, offsets);
            foreach (string report in found)
            {
                string where = Location(pdbReader, h, offsets.GetValueOrDefault(report)) ?? program;
                string method = Readable(own, h);
                string what = report[(report.IndexOf(": ", StringComparison.Ordinal) + 2)..];
                Console.WriteLine($"{where}: warning ZERO028: {method} {what}. An arena, ArenaList or Dict must not be used "
                    + "by two threads at once: give each thread its own, wait for the thread first, or take a lock around it.");
            }
        }
        return 0;
    }

    static MetadataReaderProvider OpenPdb(string program)
    {
        string path = Path.ChangeExtension(program, ".pdb");
        if (!File.Exists(path))
            return null;
        try
        {
            var stream = File.OpenRead(path);
            var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
            provider.GetMetadataReader();
            return provider;
        }
        catch (BadImageFormatException)
        {
            return null; // a Windows PDB: no lines
        }
    }

    // file(line,column) of the statement an IL offset is in: the last
    // sequence point at or before it (the method's first if none is).
    static string Location(MetadataReader pdb, MethodDefinitionHandle h, int offset)
    {
        if (pdb is null)
            return null;
        MethodDebugInformation info = pdb.GetMethodDebugInformation(MetadataTokens.MethodDebugInformationHandle(MetadataTokens.GetRowNumber(h)));
        SequencePoint? best = null;
        foreach (SequencePoint point in info.GetSequencePoints())
        {
            if (point.IsHidden)
                continue;
            if (best is null || point.Offset <= offset && point.Offset >= best.Value.Offset)
                best = point;
        }
        if (best is not { } b)
            return null;
        return $"{pdb.GetString(pdb.GetDocument(b.Document).Name)}({b.StartLine},{b.StartColumn})";
    }

    // "Cases.AddsAfterHandOff", and for an async method's state machine
    // (Cases/<AwaitsTooLate>d__6::MoveNext) the method it was written as.
    static string Readable(Module m, MethodDefinitionHandle h)
    {
        string name = m.MethodName(h);
        int sep = name.IndexOf("::", StringComparison.Ordinal);
        string type = name[..sep], member = name[(sep + 2)..];
        int nested = type.LastIndexOf('/');
        if (member == "MoveNext" && nested >= 0 && type[(nested + 1)..] is ['<', ..] inner && inner.IndexOf('>') is > 1 and var close)
            return type[..nested].Replace('/', '.') + "." + inner[1..close];
        return type.Replace('/', '.') + "." + member;
    }
}
