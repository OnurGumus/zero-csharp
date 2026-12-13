// Checks that every target has every C function zerocore and lib/ call.
//
// Why: a [DllImport("libc")] or [DllImport("*")] in zerocore or lib/ is a
// direct call to a C function, which each target provides in its own way:
// its C library, or its runtime file (mac/runtime.c, dos/runtime.c, ...) for
// what the library lacks or names differently. A function one target lacks
// shows only when a program that calls it is linked for that target, often
// a user's, long after the change. And a function a runtime file defines
// with other argument types than the C# side declares links fine and goes
// wrong at run time: on WebAssembly the call traps, on the C64 arguments
// land in the wrong registers.
//
//   C#:  [DllImport("libc")] static extern long lseek(int fd, long offset, int whence);
//   C:   int lseek(int fd, int offset, int whence) { ... }     <- reported: offset is 4 bytes, not 8
//
// So, for one target: the imports (read from the IL of that target's
// zerocore and of lib/) against the functions its runtime sources define
// (parsed) and its libraries export (nm). Each import is needed on every
// target, unless allowed.txt says why not (a function only lib/Dos.cs calls
// needn't exist on the C64). For functions a runtime source defines, the
// argument and return sizes are compared too.
//
// Usage: dotnet run -- <allowed.txt> <target> <pointer bytes> <long bytes> <int bytes> <prefix>
//          --assemblies a.dll ... --sources x.c y.S ... --libs l.a l.tbd ...
// Prints problems as "<target>: ..." lines. Exit code 1 if there are any.

using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

var lists = new Dictionary<string, List<string>> { ["--assemblies"] = new(), ["--sources"] = new(), ["--libs"] = new() };
var positional = new List<string>();
List<string> current = positional;
foreach (string a in args)
{
    if (lists.TryGetValue(a, out var l))
        current = l;
    else
        current.Add(a);
}
if (positional.Count != 6)
{
    Console.Error.WriteLine("usage: <allowed.txt> <target> <pointer> <long> <int> <prefix|-> --assemblies ... --sources ... --libs ...");
    return 2;
}
string target = positional[1];
// Both Linux C libraries must cover the same imports.
string platform = target == "musl" ? "linux" : target;
var sizes = new CSizes(int.Parse(positional[2]), int.Parse(positional[3]), int.Parse(positional[4]));
string prefix = positional[5] == "-" ? "" : positional[5];

// allowed.txt: "<targets>: <Type>::<import>  # why", where <targets> is a
// comma-separated list or *, <Type> may be *, and <import> may be * or end
// with * (a prefix).
var allowed = new List<(string[] Targets, string Type, string Import, string Line)>();
var used = new HashSet<string>();
foreach (string raw in File.ReadAllLines(positional[0]))
{
    string line = raw.Trim();
    if (line.Length == 0 || line.StartsWith('#'))
        continue;
    int hash = line.IndexOf(" # ", StringComparison.Ordinal);
    int colon = line.IndexOf(": ", StringComparison.Ordinal);
    if (hash < 0 || colon < 0 || colon > hash)
    {
        Console.Error.WriteLine($"{positional[0]}: expected \"<targets>: <Type>::<import> # why\": {line}");
        return 2;
    }
    string[] who = line[..colon].Split(',', StringSplitOptions.TrimEntries);
    string what = line[(colon + 2)..hash].Trim();
    int sep = what.IndexOf("::", StringComparison.Ordinal);
    allowed.Add((who, what[..sep], what[(sep + 2)..], line));
}
bool IsAllowed(string type, string import, string kind)
{
    foreach (var a in allowed)
    {
        if ((a.Targets.Contains("*") || a.Targets.Contains(platform))
            && (a.Type == "*" || a.Type == type)
            && (a.Import == "*" || a.Import == import || a.Import == import + kind
                || (a.Import.EndsWith('*') && import.StartsWith(a.Import[..^1], StringComparison.Ordinal))))
        {
            used.Add(a.Line);
            return true;
        }
    }
    return false;
}

// What the target has: name -> the C signature, or null if only the name
// is known (assembly, libraries).
var defined = new Dictionary<string, CFunction?>(StringComparer.Ordinal);
foreach (string source in lists["--sources"])
{
    if (source.EndsWith(".S", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".s", StringComparison.Ordinal))
    {
        string text = File.ReadAllText(source);
        foreach (Match m in Regex.Matches(text, @"^\s*\.(globl|global|weak)\s+([A-Za-z_][\w$.]*)", RegexOptions.Multiline))
        {
            string name = m.Groups[2].Value;
            // A weak reference (x64's backtrace) supplies no definition.
            if (m.Groups[1].Value != "weak" || Regex.IsMatch(text, $@"^\s*{Regex.Escape(name)}:", RegexOptions.Multiline))
                defined.TryAdd(name, null);
        }
    }
    else
    {
        string text = CSource.WithIncludes(source, new HashSet<string>());
        foreach (CFunction f in CSource.Functions(text, sizes))
            defined[f.Name] = f;
        // Assembly at a C file's top level: __asm__(".globl name\n" ...).
        foreach (Match m in Regex.Matches(text, @"\.(?:globl|global)\s+([A-Za-z_][\w$.]*)"))
            defined.TryAdd(m.Groups[1].Value, null);
    }
}
foreach (string library in lists["--libs"])
{
    IEnumerable<string> names = library.EndsWith(".tbd", StringComparison.Ordinal)
        ? Regex.Matches(File.ReadAllText(library), @"(?<![\w$])(_[A-Za-z_]\w*)").Select(m => m.Groups[1].Value)
        : Nm(library);
    foreach (string name in names)
        defined.TryAdd(name, null);
}
if (Environment.GetEnvironmentVariable("SHIMS_DUMP") == "1")
    foreach (var (name, f) in defined.OrderBy(d => d.Key, StringComparer.Ordinal))
        if (f != null)
            Console.Error.WriteLine($"[defined] {name}");
// Mach-O names start with _; so do macOS assembly symbols.
foreach (string name in defined.Keys.Where(n => n.StartsWith('_')).ToList())
    defined.TryAdd(name[1..], defined[name]);

var problems = new SortedSet<string>(StringComparer.Ordinal);
var imports = new Dictionary<string, Import>(StringComparer.Ordinal);
foreach (string assembly in lists["--assemblies"])
    foreach (Import import in Import.Read(assembly))
        imports.TryAdd(import.Type + "::" + import.Name, import);

foreach (Import import in imports.Values)
{
    string symbol = prefix + import.Name;
    if (!defined.TryGetValue(symbol, out CFunction? c))
    {
        if (!IsAllowed(import.Type, import.Name, ""))
            problems.Add($"{target}: {import.Type}::{import.Name} calls {symbol}, which {target} doesn't have");
        continue;
    }
    if (c == null)
        continue; // a library's or assembly's: no signature to compare
    string? mismatch = Compare(import, c, sizes);
    if (mismatch != null && !IsAllowed(import.Type, import.Name, " (signature)"))
        problems.Add($"{target}: {import.Type}::{import.Name}: {mismatch}");
}

foreach (string p in problems)
    Console.WriteLine(p);
// Lines for this target nothing matched (only checked for lines naming it,
// not for * lines, which other targets may use).
foreach (var a in allowed)
    if (a.Targets.Contains(platform) && !used.Contains(a.Line))
        Console.WriteLine($"{target}: allowed.txt has a line nothing needs any more: {a.Line}");
int stale = allowed.Count(a => a.Targets.Contains(platform) && !used.Contains(a.Line));
Console.Error.WriteLine($"[shims] {target}: {imports.Count} imports, {problems.Count + stale} problem(s)");
return problems.Count + stale > 0 ? 1 : 0;

static IEnumerable<string> Nm(string library)
{
    // A shared library's symbols are in its dynamic table (-D): a stripped
    // one has no other.
    bool shared = Regex.IsMatch(Path.GetFileName(library), @"\.so(\.|$)");
    string[] arguments = shared ? ["-D", "-g", "--defined-only", "-j", library] : ["-g", "--defined-only", "-j", library];
    var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("NM") ?? "nm", arguments)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var p = Process.Start(start)!;
    string output = p.StandardOutput.ReadToEnd();
    p.StandardError.ReadToEnd();
    p.WaitForExit();
    foreach (string line in output.Split('\n'))
    {
        string name = line.Trim();
        if (name.Length == 0 || name.EndsWith(':'))
            continue;
        // A Windows import library has both name and __imp_name.
        if (name.StartsWith("__imp_", StringComparison.Ordinal))
            name = name[6..];
        // An ELF symbol's version (memcpy@@GLIBC_2.14).
        int at = name.IndexOf('@');
        yield return at > 0 ? name[..at] : name;
    }
}

// Argument and return sizes, in the classes that matter for the call: on
// the 6502 every size is its own (bytes go in registers one by one); on
// the others everything up to 4 bytes is passed alike, 8 bytes another way,
// and floats their own way.
static string? Compare(Import import, CFunction c, CSizes sizes)
{
    if (c.Variadic)
        return null;
    if (import.Parameters.Count != c.Parameters.Count)
        return $"C# passes {import.Parameters.Count} argument(s), {c.Name} takes {c.Parameters.Count}";
    for (int i = 0; i < c.Parameters.Count; i++)
    {
        string? a = sizes.Class(import.Parameters[i]), b = sizes.Class(c.Parameters[i]);
        if (a != null && b != null && a != b)
            return $"argument {i + 1} is {Describe(import.Parameters[i])} in C#, {Describe(c.Parameters[i])} in {c.Name}";
    }
    string? r1 = sizes.Class(import.Return), r2 = sizes.Class(c.Return);
    if (r1 != null && r2 != null && r1 != r2)
        return $"returns {Describe(import.Return)} in C#, {Describe(c.Return)} in {c.Name}";
    return null;
}

static string Describe(CType t) => t.Kind switch
{
    CKind.Void => "nothing",
    CKind.Pointer => "a pointer",
    CKind.NativeInt => "nint/nuint",
    CKind.Float => $"a {t.Bytes * 8}-bit float",
    CKind.Integer => $"{t.Bytes} byte(s)",
    _ => "something else",
};

// NativeInt: C#'s nint and nuint, the size of a pointer except on the C64,
// whose code comes from a 32-bit WebAssembly build: there they stay 32-bit
// while pointers become 16-bit (sdk/ZeroCSharp.Bitcode/Ll2Mos.cs).
enum CKind { Void, Integer, Float, Pointer, NativeInt, Unknown }

readonly record struct CType(CKind Kind, int Bytes);

record CFunction(string Name, CType Return, List<CType> Parameters, bool Variadic);

record CSizes(int Pointer, int Long, int Int)
{
    // null: can't compare (a struct, or a type we don't know).
    public string? Class(CType t)
    {
        bool small = Pointer == 2; // the 6502
        return t.Kind switch
        {
            CKind.Void => "void",
            CKind.Float => "f" + t.Bytes,
            CKind.Pointer => small ? "i" + Pointer : Pointer == 8 ? "i8" : "i4",
            CKind.NativeInt => small ? "i4" : Pointer == 8 ? "i8" : "i4",
            CKind.Integer => small ? "i" + t.Bytes : t.Bytes == 8 ? "i8" : "i4",
            _ => null,
        };
    }
}

static class CSource
{
    // The file with its own #include "..." files in place, as the compiler
    // sees it (dos/runtime.c takes its terminal functions from
    // win/console-keys.h). System headers <...> declare, they don't define.
    public static string WithIncludes(string path, HashSet<string> seen)
    {
        string full = Path.GetFullPath(path);
        if (!seen.Add(full))
            return "";
        string directory = Path.GetDirectoryName(full)!;
        return Regex.Replace(File.ReadAllText(full), @"^[ \t]*#[ \t]*include[ \t]+""([^""]+)""", m =>
        {
            string included = Path.Combine(directory, m.Groups[1].Value);
            return File.Exists(included) ? WithIncludes(included, seen) : "";
        }, RegexOptions.Multiline);
    }

    // Top-level function definitions: a type, a name, a parameter list and
    // a body. Comments and preprocessor lines go first; `static` ones and
    // declarations without a body aren't definitions anyone can link to.
    public static IEnumerable<CFunction> Functions(string text, CSizes sizes)
    {
        text = Regex.Replace(text, @"/\*.*?\*/", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        text = Regex.Replace(text, @"//[^\n]*", "");
        text = ExpandMacros(text);
        // A function named by a macro (#define KEYS_POLL poll, which
        // win/runtime.c defines as keys_poll first): the first definition
        // wins, as `#ifndef` around the later ones makes it.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"^[ \t]*#[ \t]*define[ \t]+([A-Za-z_]\w*)[ \t]+([A-Za-z_]\w*)[ \t]*$", RegexOptions.Multiline))
            names.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
        text = Regex.Replace(text, @"^\s*#[^\n]*(\\\n[^\n]*)*", "", RegexOptions.Multiline);
        var typedefs = new Dictionary<string, CType>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"\btypedef\s+([^;{}()]+?)\s*\b([A-Za-z_]\w*)\s*;"))
            typedefs[m.Groups[2].Value] = Parse(m.Groups[1].Value, sizes, typedefs);
        foreach (Match m in Regex.Matches(text, @"\btypedef\s+[^;{}]*?\(\s*\*\s*([A-Za-z_]\w*)\s*\)\s*\([^;]*\)\s*;"))
            typedefs[m.Groups[1].Value] = new CType(CKind.Pointer, sizes.Pointer);
        foreach (Match m in Regex.Matches(text, @"\btypedef\s+struct\b[^;]*?\}\s*([A-Za-z_]\w*)\s*;", RegexOptions.Singleline))
            typedefs.TryAdd(m.Groups[1].Value, new CType(CKind.Unknown, 0));

        // At depth 0 only: the body of a function is skipped.
        int depth = 0, statementStart = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                for (i++; i < text.Length && text[i] != c; i++)
                    if (text[i] == '\\') i++;
                continue;
            }
            if (c == '{')
            {
                if (depth == 0)
                {
                    var f = Definition(text[statementStart..i], sizes, typedefs);
                    if (f != null)
                        yield return names.TryGetValue(f.Name, out string? real) ? f with { Name = real } : f;
                }
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                    statementStart = i + 1;
            }
            else if (c == ';' && depth == 0)
            {
                statementStart = i + 1;
            }
        }
    }

    // Runtime files define families of functions with macros
    // (X87_1(cos, "fcos") in dos/runtime.c): a function-like macro used at
    // the start of a line is replaced by its body, its parameters by the
    // arguments, so the definitions inside are seen.
    static string ExpandMacros(string text)
    {
        var macros = new Dictionary<string, (string[] Parameters, string Body)>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"^[ \t]*#[ \t]*define[ \t]+([A-Za-z_]\w*)\(([^)]*)\)((?:[^\n]*\\\n)*[^\n]*)", RegexOptions.Multiline))
        {
            string body = m.Groups[3].Value.Replace("\\\n", "\n");
            if (body.Contains('{'))
                macros[m.Groups[1].Value] = (m.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries), body);
        }
        if (macros.Count == 0)
            return text;
        var result = new System.Text.StringBuilder();
        int at = 0;
        foreach (Match m in Regex.Matches(text, @"^[ \t]*([A-Za-z_]\w*)[ \t]*\(", RegexOptions.Multiline))
        {
            if (m.Index < at || !macros.TryGetValue(m.Groups[1].Value, out var macro))
                continue;
            // The arguments, up to the matching parenthesis.
            int start = m.Index + m.Length, depth = 1, i = start;
            for (; i < text.Length && depth > 0; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') depth--;
            }
            string[] arguments = Split(text[start..(i - 1)]).Select(x => x.Trim()).ToArray();
            if (arguments.Length != macro.Parameters.Length)
                continue;
            string body = macro.Body;
            for (int k = 0; k < arguments.Length; k++)
                body = Regex.Replace(body, $@"\b{Regex.Escape(macro.Parameters[k])}\b", arguments[k].Replace("$", "$$"));
            body = Regex.Replace(body, @"\s*##\s*", "");
            result.Append(text, at, m.Index - at).Append('\n').Append(body).Append('\n');
            at = i;
        }
        result.Append(text, at, text.Length - at);
        return result.ToString();
    }

    static CFunction? Definition(string head, CSizes sizes, Dictionary<string, CType> typedefs)
    {
        head = Regex.Replace(head, @"__attribute__\s*\(\(.*?\)\)", " ", RegexOptions.Singleline);
        head = Regex.Replace(head, @"__declspec\s*\([^)]*\)", " ");
        head = Regex.Replace(head, @"\s+", " ").Trim();
        Match m = Regex.Match(head, @"^(?<ret>[A-Za-z_][\w\s\*]*?)\s*\b(?<name>[A-Za-z_]\w*)\s*\((?<params>[^()]*(\([^()]*\)[^()]*)*)\)$");
        if (!m.Success)
            return null;
        string ret = m.Groups["ret"].Value;
        if (Regex.IsMatch(ret, @"\b(static|typedef|struct|enum|union)\b") && !Regex.IsMatch(ret, @"\bstruct\b.*\*"))
            return null;
        if (Regex.IsMatch(ret, @"\bstatic\b"))
            return null;
        var parameters = new List<CType>();
        bool variadic = false;
        string list = m.Groups["params"].Value.Trim();
        if (list != "" && list != "void")
        {
            foreach (string p in Split(list))
            {
                if (p.Trim() == "...")
                {
                    variadic = true;
                    continue;
                }
                parameters.Add(Parse(StripName(p), sizes, typedefs));
            }
        }
        return new CFunction(m.Groups["name"].Value, Parse(ret, sizes, typedefs), parameters, variadic);
    }

    static IEnumerable<string> Split(string list)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < list.Length; i++)
        {
            if (list[i] == '(') depth++;
            else if (list[i] == ')') depth--;
            else if (list[i] == ',' && depth == 0)
            {
                yield return list[start..i];
                start = i + 1;
            }
        }
        yield return list[start..];
    }

    // "const char *path" -> "const char *"; "int (*f)(int)" -> a pointer.
    static string StripName(string p)
    {
        p = p.Trim();
        if (p.Contains("(*"))
            return "void *";
        p = Regex.Replace(p, @"\[[^\]]*\]$", "*"); // an array parameter is a pointer
        Match m = Regex.Match(p, @"^(.*?[\s\*])([A-Za-z_]\w*)$");
        if (m.Success && !IsTypeWord(m.Groups[2].Value))
            return m.Groups[1].Value;
        return p;
    }

    static bool IsTypeWord(string w) => w is "int" or "long" or "short" or "char" or "unsigned" or "signed" or "float" or "double" or "void" or "_Bool" or "bool";

    public static CType Parse(string type, CSizes sizes, Dictionary<string, CType> typedefs)
    {
        type = Regex.Replace(type, @"\b(const|volatile|extern|inline|__inline__|restrict|__restrict|register|IMPORT|EFIAPI|NORETURN|noreturn|_Noreturn)\b", " ").Trim();
        if (type.Contains('*'))
            return new CType(CKind.Pointer, sizes.Pointer);
        string[] words = type.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return new CType(CKind.Unknown, 0);
        if (words.Length == 1 && typedefs.TryGetValue(words[0], out CType known))
            return known;
        int longs = words.Count(w => w == "long");
        if (words.Contains("void")) return new CType(CKind.Void, 0);
        if (words.Contains("double")) return new CType(CKind.Float, longs > 0 ? 16 : 8);
        if (words.Contains("float")) return new CType(CKind.Float, 4);
        if (words.Contains("char") || words.Contains("_Bool") || words.Contains("bool")) return new CType(CKind.Integer, 1);
        if (words.Contains("short")) return new CType(CKind.Integer, 2);
        if (longs >= 2) return new CType(CKind.Integer, 8);
        if (longs == 1) return new CType(CKind.Integer, sizes.Long);
        if (words.Contains("int") || words.Contains("unsigned") || words.Contains("signed")) return new CType(CKind.Integer, sizes.Int);
        return words[^1] switch
        {
            "int8_t" or "uint8_t" => new CType(CKind.Integer, 1),
            "int16_t" or "uint16_t" or "char16_t" => new CType(CKind.Integer, 2),
            "int32_t" or "uint32_t" or "char32_t" or "socklen_t" or "mode_t" or "pid_t" or "uid_t" or "gid_t" or "useconds_t" or "clockid_t" => new CType(CKind.Integer, 4),
            "int64_t" or "uint64_t" or "time_t" or "off64_t" => new CType(CKind.Integer, 8),
            "size_t" or "ssize_t" or "intptr_t" or "uintptr_t" or "ptrdiff_t" or "usize" or "isize" => new CType(CKind.Integer, sizes.Pointer),
            "wchar_t" => new CType(CKind.Integer, sizes.Long == 4 && sizes.Pointer == 8 ? 2 : 4),
            _ => new CType(CKind.Unknown, 0),
        };
    }
}

// A [DllImport] of module "libc", "libm.so.6" or "*": a direct call to a C
// function.
sealed record Import(string Type, string Name, CType Return, List<CType> Parameters)
{
    public static IEnumerable<Import> Read(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        MetadataReader md = pe.GetMetadataReader();
        foreach (MethodDefinitionHandle h in md.MethodDefinitions)
        {
            MethodDefinition method = md.GetMethodDefinition(h);
            MethodImport import = method.GetImport();
            if (import.Module.IsNil)
                continue;
            string module = md.GetString(md.GetModuleReference(import.Module).Name);
            if (module != "libc" && module != "*" && module != "libm.so.6")
                continue;
            string name = md.GetString(import.Name);
            if (name.Length == 0)
                name = md.GetString(method.Name);
            var sig = method.DecodeSignature(new Types(), null);
            yield return new Import(TypeName(md, method.GetDeclaringType()), name, sig.ReturnType, sig.ParameterTypes.ToList());
        }
    }

    static string TypeName(MetadataReader md, TypeDefinitionHandle h)
    {
        TypeDefinition t = md.GetTypeDefinition(h);
        string name = md.GetString(t.Name);
        if (t.IsNested)
            return TypeName(md, t.GetDeclaringType()) + "/" + name;
        string ns = md.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    // C# types as the C side sees them. Pointer sizes are filled in by
    // CSizes.Class (Bytes 0 for a pointer here).
    sealed class Types : ISignatureTypeProvider<CType, object?>
    {
        public CType GetPrimitiveType(PrimitiveTypeCode code) => code switch
        {
            PrimitiveTypeCode.Void => new CType(CKind.Void, 0),
            PrimitiveTypeCode.Boolean or PrimitiveTypeCode.Byte or PrimitiveTypeCode.SByte => new CType(CKind.Integer, 1),
            PrimitiveTypeCode.Char or PrimitiveTypeCode.Int16 or PrimitiveTypeCode.UInt16 => new CType(CKind.Integer, 2),
            PrimitiveTypeCode.Int32 or PrimitiveTypeCode.UInt32 => new CType(CKind.Integer, 4),
            PrimitiveTypeCode.Int64 or PrimitiveTypeCode.UInt64 => new CType(CKind.Integer, 8),
            PrimitiveTypeCode.Single => new CType(CKind.Float, 4),
            PrimitiveTypeCode.Double => new CType(CKind.Float, 8),
            PrimitiveTypeCode.IntPtr or PrimitiveTypeCode.UIntPtr => new CType(CKind.NativeInt, 0),
            PrimitiveTypeCode.String or PrimitiveTypeCode.Object => new CType(CKind.Pointer, 0),
            _ => new CType(CKind.Unknown, 0),
        };
        public CType GetPointerType(CType e) => new(CKind.Pointer, 0);
        public CType GetByReferenceType(CType e) => new(CKind.Pointer, 0);
        public CType GetFunctionPointerType(MethodSignature<CType> s) => new(CKind.Pointer, 0);
        public CType GetSZArrayType(CType e) => new(CKind.Pointer, 0);
        public CType GetArrayType(CType e, ArrayShape s) => new(CKind.Pointer, 0);
        public CType GetGenericInstantiation(CType g, System.Collections.Immutable.ImmutableArray<CType> a) => g;
        public CType GetGenericMethodParameter(object? c, int i) => new(CKind.Unknown, 0);
        public CType GetGenericTypeParameter(object? c, int i) => new(CKind.Unknown, 0);
        public CType GetModifiedType(CType m, CType u, bool r) => u;
        public CType GetPinnedType(CType e) => e;
        public CType GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => new(CKind.Unknown, 0);
        // A class is a reference (a pointer); a struct or enum we can't size here.
        public CType GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte kind)
            => kind == (byte)SignatureTypeKind.Class ? new(CKind.Pointer, 0) : new(CKind.Unknown, 0);
        public CType GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte kind)
            => kind == (byte)SignatureTypeKind.Class ? new(CKind.Pointer, 0) : new(CKind.Unknown, 0);
    }
}
