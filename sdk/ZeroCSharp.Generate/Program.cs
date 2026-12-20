// zero-generate <out-dir> <sample.cs>... [-- <library sources>...]
//
// For each sample, runs the SDK's source generators over the sample together
// with the library sources (zerocore/ and lib/, given after --), and writes
// what they generate for it to <out-dir>/<sample>.g.cs. A sample they write
// nothing for gets no file (an old one is deleted). Exit code 1 on a
// generator's error, which is printed as the compiler would.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: zero-generate <out-dir> <sample.cs>... -- <library sources>...");
    return 2;
}
string outDir = args[0];
int split = Array.IndexOf(args, "--");
string[] samples = args[1..(split < 0 ? args.Length : split)];
string[] library = split < 0 ? Array.Empty<string>() : args[(split + 1)..];

var parse = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.None)
    .WithFeatures(new[] { new KeyValuePair<string, string>("updated-memory-safety-rules", "true") });
var trees = library.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), parse, path)).ToList();
var options = new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Disable);
var generators = new[] { new ZeroCSharp.Json.JsonGenerator().AsSourceGenerator(), new ZeroCSharp.Xml.XmlGenerator().AsSourceGenerator(), new ZeroCSharp.Shapes.ShapeGenerator().AsSourceGenerator(), new ZeroCSharp.Shapes.InvocationGenerator().AsSourceGenerator() };

Directory.CreateDirectory(outDir);
int status = 0;
foreach (string sample in samples)
{
    SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(sample), parse, sample);
    var compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(sample), trees.Append(tree), Array.Empty<MetadataReference>(), options);
    GeneratorDriver driver = CSharpGeneratorDriver.Create(generators, parseOptions: parse);
    driver = driver.RunGenerators(compilation);
    GeneratorDriverRunResult result = driver.GetRunResult();
    foreach (Diagnostic diagnostic in result.Diagnostics)
    {
        Console.Error.WriteLine(diagnostic.ToString());
        if (diagnostic.Severity == DiagnosticSeverity.Error)
            status = 1;
    }
    // A generator's file with nothing but comments counts as nothing.
    var text = new StringBuilder();
    foreach (GeneratedSourceResult source in result.Results.SelectMany(r => r.GeneratedSources).OrderBy(s => s.HintName, StringComparer.Ordinal))
        if (source.SyntaxTree.GetRoot().DescendantNodes().Any())
            text.Append(source.SourceText.ToString());
    string output = Path.Combine(outDir, Path.GetFileNameWithoutExtension(sample) + ".g.cs");
    if (text.Length == 0)
        File.Delete(output);
    else if (!File.Exists(output) || File.ReadAllText(output) != text.ToString())
        File.WriteAllText(output, text.ToString());
}
return status;
