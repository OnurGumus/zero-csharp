// zero-layouts <output directory> <input list>
// SDK: the list holds one source, -r reference or -d symbol per line.
// build.sh: -s adds zerocore and lib/ sources for binding only.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ZeroCSharp.Layouts;

string output = args[0];
Directory.CreateDirectory(output);
string[] lines = File.ReadAllLines(args[1]);
var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols:
    lines.Where(s => s.StartsWith("-d ")).Select(s => s[3..]).Where(s => s.Length != 0))
    .WithFeatures(new Dictionary<string, string> { ["updated-memory-safety-rules"] = "true" });
SyntaxTree Read(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(path), parse, path);
var sources = lines.Where(s => s.Length != 0 && !s.StartsWith('-')).Select(Read).ToArray();
var library = lines.Where(s => s.StartsWith("-s ")).Select(s => Read(s[3..]));
var references = lines.Where(s => s.StartsWith("-r ")).Select(s => MetadataReference.CreateFromFile(s[3..]));
var compilation = CSharpCompilation.Create("Layouts", sources.Concat(library), references,
    new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true));

var unsupported = new List<string>();
var paths = new List<string>();
foreach (var tree in sources)
{
    var root = tree.GetRoot();
    var rewriter = new Rewrite(compilation.GetSemanticModel(tree), unsupported);
    SyntaxNode? rewritten;
    try { rewritten = rewriter.Visit(root); }
    catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 1; }
    if (rewritten == root)
    {
        paths.Add(tree.FilePath);
        continue;
    }
    string path = Path.Combine(output, paths.Count + "-" + Path.GetFileName(tree.FilePath));
    string text = $"#line 1 \"{tree.FilePath}\"\n" + rewritten!.ToFullString();
    if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
    paths.Add(path);
}
File.WriteAllLines(Path.Combine(output, "sources.txt"), paths);
File.WriteAllLines(Path.Combine(output, "unsupported.txt"), unsupported);
return 0;
