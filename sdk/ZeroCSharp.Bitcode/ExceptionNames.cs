// Zero's Type has no name. Generate exact type comparisons when packing
// the console logger, keeping the strings out of the core library.
using Mono.Cecil;
using System.Text;

namespace ZeroBitcode;

static class ExceptionNames
{
    public static void Write(string directory, string output)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(directory);
        var options = new ReaderParameters { AssemblyResolver = resolver };
        using var core = ModuleDefinition.ReadModule(Path.Combine(directory, "System.Private.CoreLib.dll"), options);
        using var lib = ModuleDefinition.ReadModule(Path.Combine(directory, "BflatLib.dll"), options);

        var code = new StringBuilder("""
            #nullable enable
            namespace Microsoft.Extensions.Logging.Console;

            static class ExceptionNames
            {
                internal static string? Of(System.Type type)
                {

            """);
        foreach (var type in core.Types.Concat(lib.Types).Where(t => t.IsPublic && !t.HasGenericParameters &&
                     t.IsClass && t.Name.EndsWith("Exception", StringComparison.Ordinal) && IsException(t))
                 .OrderBy(t => t.FullName, StringComparer.Ordinal))
            code.AppendLine($"        if (type == typeof(global::{type.FullName})) return \"{type.FullName}\";");
        code.AppendLine("        return null;").AppendLine("    }").AppendLine("}");
        Files.WriteText(output, code.ToString());
    }

    static bool IsException(TypeDefinition? type)
    {
        for (; type != null; type = type.BaseType?.Resolve())
            if (type.FullName == "System.Exception") return true;
        return false;
    }
}
