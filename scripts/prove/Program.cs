// Proves properties of zerocore's integer and span code with Z3, for every
// input.
//
// Why: the fuzz harnesses (scripts/*-check, *-fuzz) compare zerocore with
// .NET on a sample of inputs. Bit tricks, overflow guards and fast paths fail
// on one input in billions, and the software fallbacks the C64, DOS and
// WebAssembly run are the paths the host, with its popcnt and lzcnt, never
// takes. Z3 answers "is there any input where this is false?" over all 2^32
// or 2^64 of them, and names the input when there is.
//
// A spec is a static method marked [Prove] that returns bool, in
// specs/Specs.cs. The check reads its IL and the IL of everything it calls
// (zerocore's own methods, inlined), runs it on symbolic arguments and asks
// Z3 for arguments that make it:
//
//   return false                  the property itself
//   fail a Debug.Assert           in the spec or in anything it calls
//   throw or call FailFast        a path the spec's inputs shouldn't reach
//   divide by zero or overflow    div/rem with 0, MinValue / -1
//   shift by the width or more    IL leaves the result unspecified
//   index a span out of range     its indexer and Slice, as .NET throws
//   read or write outside memory  any load or store through a ref, also
//                                 one made by Unsafe.Add, ReadUnaligned or
//                                 MemoryMarshal.GetReference, which nothing
//                                 checks at run time
//
// Prove.Assume(c) in a spec limits its inputs (a precondition). A method
// marked [ProveFails] instead must fail: those keep the check honest. With
// a reason "skipped: ..." it must be skipped for that reason instead.
// X.IsSupported of hardware intrinsics is false: the proof covers the
// software path, the one the 8-, 16- and 32-bit targets run. Each spec is
// proved for each native int width in PROVE_WIDTHS (check.sh sets them per
// zerocore build).
//
// Loops unroll, up to Limit visits of each instruction in the whole spec
// (nested loops count together): a loop with a constant bound within that
// runs exactly; one that runs on past it is reported unless Z3 proves it
// can't.
//
// Spans: a span argument of a spec is any length and any contents, in
// memory of its own: two span arguments never overlap. A loop over a span
// unrolls, so a spec that has one bounds the length with Prove.UpTo, and its
// result says "proved for spans up to N items": nothing longer is proved.
// A span's own members (indexer, Slice, Length), MemoryMarshal.GetReference
// and Unsafe's are modelled as .NET defines them, not read from zerocore:
// what is proved is the code that uses them. Memory is bytes, little-
// endian, as on every target: a region per span argument and per local
// whose address is taken (an out argument), each with its size, so a read
// through a ref is checked against the memory it points into.
//
// Contracts (System.Diagnostics.Contracts, built with CONTRACTS_FULL): a
// method that calls Contract.Requires or Ensures is proved on its own, the
// way Code Contracts' static checker did. Its contract block runs before
// the body, where its Requires are assumed and OldValue keeps its values,
// and again after each return, where its Ensures must hold of the memory
// left and of Contract.Result<T>(), the value returned. A call to it doesn't
// run its body: the block runs before the call on the caller's arguments,
// so its Requires are checked there ("breaks the Requires of X") against
// what the caller knows, and again after it, so its Ensures are all the
// caller learns. So a requirement moves up the calls to the code that
// reads the input. The methods with contracts in the specs' assembly are
// proved, and every one a proof called: a proof that relied on a contract
// which isn't proved isn't proved either. Memory after such a call is
// anything (but what its Ensures say), unless its IL and everything it
// calls write none. Contract.Assert is checked, Assume assumed; Invariant,
// ForAll and the rest are skipped.
//
// So a contract replaces a method's body for everything that calls it:
// adding one to a zerocore method that proofs already call (through
// BinaryPrimitives, Base64) leaves them only its promises. Give it the
// Ensures its callers need (often the exact result: Result == ...), and run
// check.sh again.
//
// [NoAlloc] (by name, as lib's and zerocore's): a method so marked fails
// on every path that makes a class object or an array, calls malloc,
// calloc, realloc or NativeMemory's Alloc*, or calls a contracted method
// that isn't [NoAlloc] too (its body isn't run, so its proof must say so).
// A path that fails anyway isn't counted, and one its Requires rule out
// isn't taken: scripts/no-alloc says "may allocate", this says on which
// inputs. Box isn't modelled at all (a spec that boxes is skipped).
//
// Arrays of numbers are kept as spans are: a region of their own and a
// length, an argument any length; ldelem and stelem are checked against it,
// new T[n] against a negative n.
//
// Null: an array or object argument may be null, so using one (a field,
// its length, an element, a call on it) fails "... of null" unless the code
// or a Requires rules it out (`o != null`, `o is null`); the path that
// checked goes on knowing. A null array made a span is an empty one. In
// an F# assembly, arguments of F# types aren't null (F# can't make them so
// but with Unchecked.defaultof), but for [<AllowNullLiteral>] classes;
// arrays may be (F# passes null arrays too). `this` is never null.
//
// Inputs that can be one another: a caller may pass one object twice (or
// an object as its base type), one array twice, or spans over the same
// memory. A spec is proved once for each way they can coincide (the inputs
// of a block are one object, one array, or spans at any offsets in one
// memory), and a counterexample says which way it was ("when b is a").
// Spans and arrays only read are taken as separate: two memories give every
// value one could. [SeparateInputs] on a spec takes them as separate also
// when it writes: for an API that requires it (Base64); a call to a method
// with a contract and that mark must pass separate spans.
//
// Structs and classes (records too, C#'s and F#'s) whose fields hold
// numbers, bools, chars, enums and structs of those: a struct's value is
// its bytes as one bit-vector, an object is memory of its own with its
// fields one after another (new runs its constructor there). An argument
// of a class type is any object, or null (see Null above). A counterexample
// shows each field, and an enum by its name.
//
// Objects that hold objects: a class's field of a class type holds the
// object's id (0 for null). A reference read from one is null, an object
// already modelled that can be of the field's type (an input, one read
// before, one the spec made and stored), or one not seen yet: a new one of
// each type it can be, at most PoolLimit of a type; a path that needs one
// more fails ("reaches more Link objects than the 4 modelled"), so a spec
// that walks a list it is given (which may also go round in a circle)
// fails. A use that needs to know which object it is (a field, a type
// test, a virtual call) splits the path, one per object. A counterexample
// names them: `a = { Next = Link#1 }, Link#1 = { Next = a }`.
//
// Types: a hierarchy is closed when only its own assembly can derive from
// it (the type isn't visible outside it, or it has no public or protected
// constructor), and a sealed class is one of one. An argument or a field of
// a closed type is an object of one of its classes that aren't abstract
// (or null), so isinst, castclass and a virtual call know the answer: the
// override of the object's own type runs, a cast that can fail fails
// ("casts a Rect to Square"). Of an open type the object may be of a type
// derived from it that isn't read: a type test or a virtual call that
// depends on that is skipped.
//
// What it doesn't do: floats, fields holding strings or arrays, arrays of
// anything but numbers, static fields holding objects, generic types (but
// Span<T>). A spec that reaches one is reported as skipped, with what
// stopped it.
//
// Usage: dotnet Prove.dll <z3> <assembly.dll> ...   (the last one holds the
// specs). Exit code 1 if a spec fails or is skipped. PROVE_ONLY names one
// spec (and the contracts it relies on).

using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: <z3> <assembly.dll> ... <specs.dll>");
    return 2;
}

string z3 = args[0];
var modules = args.Skip(1).Select(p => new Module(p)).ToList();
var world = new World(modules);
Module specs = modules[^1];
string only = Environment.GetEnvironmentVariable("PROVE_ONLY");

int failures = 0, ran = 0;
var probe = new Proof(world, 64);
var widths = (Environment.GetEnvironmentVariable("PROVE_WIDTHS") ?? "32,64").Split(',').Select(int.Parse).ToArray();
// Methods by MethodRef (assembly and handle), not by name: two assemblies
// may define one helper's name, and a proof of one isn't of the other.
var done = new List<(string Name, int Width, MethodRef Ref, bool MustFail, string Reason, bool Refuted, string Result, HashSet<MethodRef> Relies, long Ms)>();
void Prove(Module m, MethodDefinitionHandle h, int width)
{
    bool mustFail = m.Attribute(h, "ProveFailsAttribute", out string reason);
    var sw = Stopwatch.StartNew();
    string result;
    // Once for each way its inputs can be one another (the same object
    // twice, spans over one memory): proved only if every way is. The first
    // way that fails is the answer, named.
    var proof = new Proof(world, width);
    var relies = new HashSet<MethodRef>();
    int? bounded = null;
    try
    {
        result = "proved";
        for (int c = 0; c < proof.AliasCases && result == "proved"; c++)
        {
            if (c > 0)
                proof = new Proof(world, width) { AliasCase = c };
            proof.RunSpec(m, h, z3);
            result = proof.Check(z3);
            relies.UnionWith(proof.Relies);
            if (proof.Bound is int b)
                bounded = Math.Min(bounded ?? int.MaxValue, b);
            if (result != "proved" && proof.AliasNote is string note)
                result += $" (when {note})";
        }
        if (result == "proved" && bounded is int bound)
            result = $"proved for spans up to {bound} items";
    }
    catch (Unsupported e)
    {
        result = "skipped: " + e.Message + (proof.AliasNote is string note ? $" (when {note})" : "");
    }
    string name = m.R.GetString(m.R.GetMethodDefinition(h).Name);
    done.Add((name, width, world.Resolve(m, h).Def, mustFail, reason, proof.Refuted, result, relies, sw.ElapsedMilliseconds));
}
// Finding a contract reads only the calls to Contract (one the check
// can't resolve is no such call). Should reading the method fail anyway,
// it is checked, so that it is reported skipped rather than left out.
bool HasContract(MethodDefinitionHandle h)
{
    try { return probe.Contracts(world.Resolve(specs, h).Def).Has; }
    catch (Unsupported) { return true; }
}
foreach (MethodDefinitionHandle h in specs.R.MethodDefinitions)
{
    // A [Prove] spec, a [NoAlloc] method, or any method of the specs that
    // states a contract.
    if (!specs.HasAttribute(h, "ProveFailsAttribute") && !specs.HasAttribute(h, "ProveAttribute")
        && !specs.HasAttribute(h, "NoAllocAttribute")
        && !HasContract(h))
        continue;
    if (only is { Length: > 0 } && specs.R.GetString(specs.R.GetMethodDefinition(h).Name) != only)
        continue;
    ran++;
    foreach (int width in widths)
        Prove(specs, h, width);
}
// The contracts the proofs relied on are proved too, wherever they are
// (zerocore's own), also when PROVE_ONLY left them out.
for (int i = 0; i < done.Count; i++)
    foreach (MethodRef r in done[i].Relies.ToList())
        if (!done.Any(o => o.Ref == r && o.Width == done[i].Width))
            Prove(r.M, r.H, done[i].Width);
// A proof that called a method with a contract took that contract on
// trust: it holds only if the method keeps it. A method whose contract
// failed or was skipped makes everything that relied on it unproved,
// through any chain of callers.
for (bool changed = true; changed;)
{
    changed = false;
    for (int i = 0; i < done.Count; i++)
    {
        var d = done[i];
        if (!d.Result.StartsWith("proved"))
            continue;
        // Proved only for spans up to some length is not proved: a caller
        // may pass a longer one.
        int b = done.FindIndex(o => o.Width == d.Width && o.Result != "proved" && d.Relies.Contains(o.Ref));
        if (b < 0)
            continue;
        var broken = done[b];
        done[i] = d with { Result = $"relies on the contract of {broken.Ref.Key[..broken.Ref.Key.IndexOf('(')]}, which is {(broken.Result.StartsWith("proved") ? broken.Result : "not proved")}" };
        changed = true;
    }
}
foreach (var d in done)
{
    // A [ProveFails] spec checks the check: Z3 must find its counterexample
    // (a timeout or a z3 that didn't run doesn't count), or, when its reason
    // says so, it must rely on a contract that isn't proved. With a reason,
    // every problem found must be for that reason (or one of "a|b"): another
    // failure beside it is a failure of its own. No question may go
    // unanswered either: "z3 says unknown" beside the expected failure isn't
    // a counterexample.
    // A reason "skipped: ..." says what the prover can't decide: the spec
    // must be skipped for it, never proved.
    bool ok = d.MustFail
        ? d.Reason is { } why && why.StartsWith("skipped: ", StringComparison.Ordinal)
          ? d.Result.StartsWith("skipped: ", StringComparison.Ordinal)
            && why["skipped: ".Length..].Split('|').Select(r => r.Trim()).Any(r => r.Length > 0 && d.Result.Contains(r))
          : (d.Refuted || d.Reason is not null && d.Result.StartsWith("relies on")) && !d.Result.Contains("z3 says unknown")
            && (d.Reason is null || d.Result.Split("\n       ").All(p => d.Reason.Split('|').Any(p.Contains)))
        : d.Result.StartsWith("proved");
    string result = d.Result;
    if (result.StartsWith("proved") && d.Relies.Count > 0)
        result += " (with the contracts of " + string.Join(", ", d.Relies.Select(r => r.Key[..r.Key.IndexOf('(')]).Order()) + ")";
    if (d.MustFail)
        result = ok ? "fails, as it must: " + result : "should fail but " + result;
    if (!ok)
        failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {d.Name} (nint {d.Width}): {result} [{d.Ms} ms]");
}
// A misspelled or renamed spec must not pass by checking nothing.
if (ran == 0)
{
    Console.WriteLine($"FAIL no spec{(only is { Length: > 0 } ? " named " + only : "")}");
    return 1;
}
return failures == 0 ? 0 : 1;

sealed class Unsupported(string message) : Exception(message);

// ---------------------------------------------------------------- metadata

sealed class Module
{
    public readonly MetadataReader R;
    public readonly PEReader Pe;
    public readonly string Name;

    public Module(string path)
    {
        Pe = new PEReader(File.OpenRead(path));
        R = Pe.GetMetadataReader();
        Name = Path.GetFileNameWithoutExtension(path);
    }

    public string TypeName(EntityHandle h) => h.Kind switch
    {
        HandleKind.TypeDefinition => DefName((TypeDefinitionHandle)h),
        HandleKind.TypeReference => RefName((TypeReferenceHandle)h),
        HandleKind.TypeSpecification => R.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(new TypeText(this), null),
        _ => "?",
    };

    string DefName(TypeDefinitionHandle h)
    {
        var t = R.GetTypeDefinition(h);
        string n = R.GetString(t.Name);
        if (t.GetDeclaringType() is { IsNil: false } d)
            return DefName(d) + "/" + n;
        string ns = R.GetString(t.Namespace);
        return ns.Length == 0 ? n : ns + "." + n;
    }

    string RefName(TypeReferenceHandle h)
    {
        var t = R.GetTypeReference(h);
        string n = R.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return RefName((TypeReferenceHandle)t.ResolutionScope) + "/" + n;
        string ns = R.GetString(t.Namespace);
        return ns.Length == 0 ? n : ns + "." + n;
    }

    public bool HasAttribute(MethodDefinitionHandle h, string attributeName)
        => Attribute(h, attributeName, out _);

    // Whether any of these attributes is of the named type (by simple name).
    public bool Has(CustomAttributeHandleCollection attributes, string attributeName)
    {
        foreach (var ca in attributes)
        {
            var a = R.GetCustomAttribute(ca);
            EntityHandle type = a.Constructor.Kind == HandleKind.MemberReference
                ? R.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent
                : R.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType();
            string n = TypeName(type);
            if (n == attributeName || n.EndsWith("." + attributeName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // An F# assembly: its own code can't make an array or an F# type null
    // (but with Unchecked.defaultof).
    public bool IsFSharp => Has(R.GetAssemblyDefinition().GetCustomAttributes(), "FSharpInterfaceDataVersionAttribute");

    // Whether the method has the attribute, and its first argument if that
    // is a string ([ProveFails("calls FailFast")]).
    public bool Attribute(MethodDefinitionHandle h, string attributeName, out string text)
    {
        text = null;
        foreach (var ca in R.GetMethodDefinition(h).GetCustomAttributes())
        {
            var a = R.GetCustomAttribute(ca);
            EntityHandle type = a.Constructor.Kind == HandleKind.MemberReference
                ? R.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent
                : R.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType();
            string n = TypeName(type);
            if (n == attributeName || n.EndsWith("." + attributeName, StringComparison.Ordinal) || n.EndsWith("/" + attributeName, StringComparison.Ordinal))
            {
                // Blob: prolog 0x0001, then a SerString (0xFF for null).
                var blob = R.GetBlobReader(a.Value);
                if (blob.Length > 2 && blob.ReadUInt16() == 1 && blob.RemainingBytes > 0)
                    text = blob.ReadSerializedString();
                return true;
            }
        }
        return false;
    }
}

// Types as text, the same for a definition and a reference to it.
sealed class TypeText(Module m) : ISignatureTypeProvider<string, object>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c.ToString();
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => m.TypeName(h);
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => m.TypeName(h);
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k)
        => r.GetTypeSpecification(h).DecodeSignature(this, c);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[" + new string(',', s.Rank - 1) + "]";
    public string GetPointerType(string e) => e + "*";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPinnedType(string e) => e;
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetModifiedType(string mod, string t, bool req) => t;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
}

sealed record MethodRef(Module M, MethodDefinitionHandle H, string Key);

sealed class World
{
    readonly Dictionary<string, MethodRef> _byKey = new();
    // Keys more than one assembly defines: a reference to one can't be told
    // apart by name, so it isn't followed.
    readonly HashSet<string> _ambiguous = new();
    public readonly List<Module> Modules;

    // Static fields some method may write, by name ("Type::field"): a store
    // from another assembly names the field through a MemberReference.
    public readonly HashSet<string> StoredStatics = new();

    // Enum types by name, with their underlying type ("Int32"), and the
    // names of their values (for counterexamples).
    public readonly Dictionary<string, string> Enums = new();
    public readonly Dictionary<string, Dictionary<ulong, string>> EnumNames = new();

    // Every type the assemblies define, by name; null for a name two define.
    public readonly Dictionary<string, (Module M, TypeDefinitionHandle H)?> Types = new();

    public World(List<Module> modules)
    {
        Modules = modules;
        foreach (Module m in modules)
            foreach (var th in m.R.TypeDefinitions)
            {
                string name = m.TypeName(th);
                if (!Types.TryAdd(name, (m, th)))
                    Types[name] = null;
                var td = m.R.GetTypeDefinition(th);
                if (td.BaseType.IsNil || m.TypeName(td.BaseType) != "System.Enum")
                    continue;
                var names = new Dictionary<ulong, string>();
                foreach (var fh in td.GetFields())
                {
                    var fd = m.R.GetFieldDefinition(fh);
                    if (m.R.GetString(fd.Name) == "value__")
                        Enums.TryAdd(name, fd.DecodeSignature(new TypeText(m), null));
                    else if (!fd.GetDefaultValue().IsNil)
                    {
                        var c = m.R.GetConstant(fd.GetDefaultValue());
                        var blob = m.R.GetBlobReader(c.Value);
                        ulong v = c.TypeCode switch
                        {
                            ConstantTypeCode.SByte => (ulong)blob.ReadSByte(), ConstantTypeCode.Byte => blob.ReadByte(),
                            ConstantTypeCode.Int16 => (ulong)blob.ReadInt16(), ConstantTypeCode.UInt16 => blob.ReadUInt16(),
                            ConstantTypeCode.Int32 => (ulong)blob.ReadInt32(), ConstantTypeCode.UInt32 => blob.ReadUInt32(),
                            ConstantTypeCode.Int64 => (ulong)blob.ReadInt64(), _ => blob.ReadUInt64(),
                        };
                        names.TryAdd(v, m.R.GetString(fd.Name));
                    }
                }
                EnumNames.TryAdd(name, names);
            }
        foreach (Module m in modules)
            foreach (var h in m.R.MethodDefinitions)
            {
                var body0 = m.R.GetMethodDefinition(h).RelativeVirtualAddress;
                if (body0 != 0)
                    foreach (string field in Proof.StoredStatics(m, m.Pe.GetMethodBody(body0).GetILReader()))
                        StoredStatics.Add(field);
            }
        foreach (Module m in modules)
            foreach (var h in m.R.MethodDefinitions)
            {
                var md = m.R.GetMethodDefinition(h);
                var sig = md.DecodeSignature(new TypeText(m), null);
                string key = Key(m.TypeName(md.GetDeclaringType()), m.R.GetString(md.Name), sig);
                if (!_byKey.TryAdd(key, new MethodRef(m, h, key)))
                    _ambiguous.Add(key);
            }
    }

    public MethodRef ByKey(string key) => _ambiguous.Contains(key) ? null : _byKey.GetValueOrDefault(key);

    public static string Key(string type, string name, MethodSignature<string> sig)
        => $"{type}::{name}({string.Join(",", sig.ParameterTypes)}){sig.ReturnType}"
           + (sig.GenericParameterCount > 0 ? "`" + sig.GenericParameterCount : "");

    // The callee of a call token: its definition (if in the assemblies given),
    // its key (for the calls handled by name), the type arguments of its
    // generic type (Span<T>'s T) and its own (Unsafe.Add<T>'s T), as written
    // at the call: they may name the caller's own (!!0).
    public Callee Resolve(Module m, EntityHandle token)
    {
        string[] methodArgs = [];
        if (token.Kind == HandleKind.MethodSpecification)
        {
            var spec = m.R.GetMethodSpecification((MethodSpecificationHandle)token);
            methodArgs = spec.DecodeSignature(new TypeText(m), null).ToArray();
            token = spec.Method;
        }
        string type, name;
        MethodSignature<string> sig;
        MethodDefinitionHandle? local = null;
        if (token.Kind == HandleKind.MethodDefinition)
        {
            // A method of this assembly: that one, whatever others define.
            local = (MethodDefinitionHandle)token;
            var md = m.R.GetMethodDefinition(local.Value);
            type = m.TypeName(md.GetDeclaringType());
            name = m.R.GetString(md.Name);
            sig = md.DecodeSignature(new TypeText(m), null);
        }
        else if (token.Kind == HandleKind.MemberReference)
        {
            var mr = m.R.GetMemberReference((MemberReferenceHandle)token);
            type = m.TypeName(mr.Parent);
            name = m.R.GetString(mr.Name);
            sig = mr.DecodeMethodSignature(new TypeText(m), null);
        }
        else
            throw new Unsupported("a call through " + token.Kind);
        // A member of a generic type instance (Span`1<Byte>): the key names
        // the generic type, as its definition does.
        string[] typeArgs = [];
        if (type.IndexOf('<') is >= 0 and int lt)
        {
            typeArgs = SplitArgs(type[(lt + 1)..^1]);
            type = type[..lt];
        }
        string key = Key(type, name, sig);
        if (local is { } own)
            return new(new MethodRef(m, own, key), key, typeArgs, methodArgs, sig, sig.Header.IsInstance);
        if (_ambiguous.Contains(key))
            throw new Unsupported("a call to " + key + ", which more than one assembly defines");
        return new(_byKey.GetValueOrDefault(key), key, typeArgs, methodArgs, sig, sig.Header.IsInstance);
    }

    // "Byte,System.Span`1<Char>" -> ["Byte", "System.Span`1<Char>"]
    public static string[] SplitArgs(string list)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < list.Length; i++)
        {
            if (list[i] == '<') depth++;
            else if (list[i] == '>') depth--;
            else if (list[i] == ',' && depth == 0) { parts.Add(list[start..i]); start = i + 1; }
        }
        parts.Add(list[start..]);
        return parts.ToArray();
    }
}

sealed record Callee(MethodRef Def, string Key, string[] TypeArgs, string[] MethodArgs, MethodSignature<string> Sig, bool HasThis);

// ---------------------------------------------------------------- terms

// A bit-vector value of Width bits (32, 64 or the native width), as SMT-LIB
// text, with its value when it is a constant. Bool is set for the 0/1 that a
// comparison pushes, so a branch on it tests the comparison itself.
//
// A span, a ref or a span held by address (the receiver of a span's own
// member) has Width 0 and its parts in Span, Ref or Held.
sealed record Val(string Smt, int Width, ulong? K, Cond Bool = null, SpanV Span = null, RefV Ref = null, HeldV Held = null, Cond Null = null, ObjV Obj = null)
{
    // An array or object reference: when it is null (Null; none: never).
    // The null literal itself is a Val of its own, Smt "null".
    public bool IsNullLiteral => Smt == "null" && Span is null && Ref is null;
    public override string ToString() => Smt;
}

// A span: a region of memory, where it starts in it (bytes, 64 bits), its
// length (elements, 32 bits) and the size of an element.
sealed record SpanV(int Mem, Val Start, Val Length, int ElemBytes);

// A ref (managed pointer): a region and a byte offset in it (64 bits).
sealed record RefV(int Mem, Val Offset);

// An object reference that is one of several objects: Smt is its id (32
// bits, 0 for null), Regions the objects it can be. A use that needs the
// object (a field, a type test, a virtual call) splits the path, one per
// object; Beyond, when set, says it can also be an object not modelled (more
// of a type than Proof.PoolLimit), which fails the path that reaches it.
// A Val with Ref set as well is one of those paths: that object, Smt the
// id it was told apart by.
// Type: the declared type it was read as (a class derived from it, or one
// that implements it, at run time).
sealed record ObjV(int[] Regions, string Beyond = null, string Type = null);

// The address of an argument or local that holds a span.
sealed record HeldV(bool IsArg, int Index);

// Memory: a region's bytes are a function from a 64-bit offset to a byte,
// one function per version (Smt.MemFn); Size is how many bytes it holds.
// Logical: an object's or struct's fields, laid out one after another with
// no padding (LayoutOf), not as the target lays them out: what reads it by
// field is right, what reads it by address (Unsafe) would not be.
// Exact: an object of exactly Fields.Type (one made by new, or one of a
// closed hierarchy's cases), not of a type derived from it. PreExisting: an
// object there before the spec ran (an input, or one reached from one).
sealed record Region(string Name, Val Size, bool IsObject = false, bool Logical = false, Layout Fields = null, bool Exact = false, bool PreExisting = false);

sealed record Cond(string Smt, bool? K)
{
    public static readonly Cond True = new("true", true);
    public static readonly Cond False = new("false", false);
}

// How a local or an argument of this type is kept: its width on the IL stack
// and the bits it holds there. Kind 'S' is a span (of ElemBytes elements),
// 'r' a ref; both have StackWidth 0.
sealed record Slot(int StackWidth, int Bits, bool Signed, char Kind = 's', int ElemBytes = 0)
{
    public string Why { get; init; }   // the type, for a slot the check can't model
    // The struct, class or enum it holds, by name (fields and names in
    // counterexamples); a class's slot is a ref ('r') to its object.
    public string Type { get; init; }
    public string Elem { get; init; }  // an array's element type
}

// A struct's or a class's fields: each at its byte offset, as the slot it
// is kept in. A struct's value is its bytes (Size of them) as one number.
sealed record Layout(string Type, int Size, bool IsValueType, List<(string Name, int Offset, Slot Slot)> Fields);

sealed class Smt
{
    public readonly StringBuilder Defs = new();
    int _next;

    public static ulong Mask(int w) => w >= 64 ? ulong.MaxValue : (1UL << w) - 1;
    public static long Sx(ulong k, int w) => w >= 64 ? (long)k : (long)(k << (64 - w)) >> (64 - w);

    // Constants are folded in a ulong, so only up to 64 bits; a wider one
    // (checked arithmetic works at twice the width) is left to Z3.
    public static Val Const(ulong k, int w) { k &= Mask(w); return new($"(_ bv{k} {w})", w, w <= 64 ? k : null); }

    public Val Name(string expr, int w)
    {
        string n = "t" + _next++;
        Defs.Append($"(define-fun {n} () (_ BitVec {w}) {expr})\n");
        return new(n, w, null);
    }

    public Cond Name(string expr)
    {
        string n = "c" + _next++;
        Defs.Append($"(define-fun {n} () Bool {expr})\n");
        return new(n, null);
    }

    // A version of a region's memory: a function of the offset `a`.
    public string MemFn(string body)
    {
        string n = "m" + _next++;
        Defs.Append($"(define-fun {n} ((a (_ BitVec 64))) (_ BitVec 8) {body})\n");
        return n;
    }

    public string FreshMem(string name)
    {
        Defs.Append($"(declare-fun {name} ((_ BitVec 64)) (_ BitVec 8))\n");
        return name;
    }

    public Val Fresh(string name, int w)
    {
        Defs.Append($"(declare-const {name} (_ BitVec {w}))\n");
        return new(name, w, null);
    }

    public Cond And(Cond a, Cond b)
        => a.K == false || b.K == false ? Cond.False : a.K == true ? b : b.K == true ? a : Name($"(and {a.Smt} {b.Smt})");

    public Cond Or(Cond a, Cond b)
        => a.K == true || b.K == true ? Cond.True : a.K == false ? b : b.K == false ? a : Name($"(or {a.Smt} {b.Smt})");

    public Cond Not(Cond a) => a.K is bool k ? (k ? Cond.False : Cond.True) : Name($"(not {a.Smt})");

    // A span, string or ref that is one of two in different memory.
    public static readonly Val Mixed = new("mixed", 0, null);

    public Cond FreshBool(string name)
    {
        Defs.Append($"(declare-const {name} Bool)\n");
        return new(name, null);
    }

    // When a value is null: the literal always, an array or object when its
    // Null says so, anything else never.
    public static Cond NullOf(Val v) => v.IsNullLiteral ? Cond.True : v.Null ?? Cond.False;

    // An object reference's id and the objects it can be (Proof's, which
    // knows the regions); null for a value that isn't one.
    public Func<Val, Val> ObjectId;
    public Func<Val, int[]> ObjectRegions;

    public Val Ite(Cond c, Val a, Val b)
    {
        if (c.K is bool k)
            return k ? a : b;
        // References to different objects, or that are one of several: one
        // of either's, told apart by id.
        if (a.Obj is not null || b.Obj is not null || a.Ref is not null && b.Ref is not null && a.Ref.Mem != b.Ref.Mem)
        {
            Val ia = ObjectId?.Invoke(a), ib = ObjectId?.Invoke(b);
            if (ia is not null && ib is not null)
            {
                int[] regions = ObjectRegions(a).Union(ObjectRegions(b)).Order().ToArray();
                // Two paths one reference split into: that reference again.
                Val id = a.Obj is not null && b.Obj is not null && a.Smt == b.Smt ? new(a.Smt, 32, null) : Ite(c, ia, ib);
                return new(id.Smt, 0, id.K, Null: Compare("=", id, Const(0, 32)), Obj: new(regions, a.Obj?.Beyond ?? b.Obj?.Beyond, a.Obj?.Type is string t && t == b.Obj?.Type ? t : null));
            }
            if (a.Obj is not null || b.Obj is not null)
                throw new Unsupported("an object reference meets something that isn't one");
        }
        // null and an array or object: the other one, null when c says so.
        if (a.IsNullLiteral != b.IsNullLiteral && (a.Span ?? (object)a.Ref ?? b.Span ?? (object)b.Ref) is not null)
        {
            Val other = a.IsNullLiteral ? b : a;
            return other with { Null = Or(And(c, NullOf(a)), And(Not(c), NullOf(b))) };
        }
        Cond nul = a.Null is null && b.Null is null ? null : Or(And(c, NullOf(a)), And(Not(c), NullOf(b)));
        // A reference that is one of two, met again: still one of two, null
        // as either side says.
        if (a.Smt == "mixed" || b.Smt == "mixed")
            return (a.Smt == "mixed" || a.IsNullLiteral || a.Span is not null || a.Ref is not null)
                   && (b.Smt == "mixed" || b.IsNullLiteral || b.Span is not null || b.Ref is not null)
                ? Mixed with { Null = Or(And(c, NullOf(a)), And(Not(c), NullOf(b))) }
                : throw new Unsupported("a reference that is one of two meets a value that isn't");
        if (a.Smt == b.Smt && a.Span is null && a.Ref is null && a.Held is null && b.Held is null)
            return a;
        if (a.Span is not null || b.Span is not null)
        {
            // Spans or strings of different memory (two literals, a message
            // picked by a condition): kept, but unusable as a span; a read
            // through it is unsupported there, not here.
            if (a.Span is null || b.Span is null || a.Span.Mem != b.Span.Mem || a.Span.ElemBytes != b.Span.ElemBytes)
                return Mixed with { Null = nul };
            return new("span", 0, null, Span: new(a.Span.Mem, Ite(c, a.Span.Start, b.Span.Start), Ite(c, a.Span.Length, b.Span.Length), a.Span.ElemBytes), Null: nul);
        }
        if (a.Ref is not null || b.Ref is not null)
        {
            if (a.Ref is null || b.Ref is null || a.Ref.Mem != b.Ref.Mem)
                return Mixed with { Null = nul };
            return new("ref", 0, null, Ref: new(a.Ref.Mem, Ite(c, a.Ref.Offset, b.Ref.Offset)), Null: nul);
        }
        if (a.Held is not null || b.Held is not null)
            return a.Held == b.Held ? a : throw new Unsupported("addresses of different spans meet");
        if (a.Width != b.Width)
            throw new Unsupported("values of different widths meet");
        return Name($"(ite {c.Smt} {a.Smt} {b.Smt})", a.Width);
    }

    public Cond NonZero(Val v)
        => v.IsNullLiteral ? Cond.False
        : v.Span is not null || v.Ref is not null || v.Obj is not null || v.Smt == "mixed" ? Not(NullOf(v))  // brtrue on a reference: not null
        : v.Bool ?? (v.K is ulong k ? (k != 0 ? Cond.True : Cond.False) : Name($"(not (= {v.Smt} (_ bv0 {v.Width})))"));

    public Val FromCond(Cond c)
        => c.K is bool k ? Const(k ? 1UL : 0, 32) with { Bool = c } : Name($"(ite {c.Smt} (_ bv1 32) (_ bv0 32))", 32) with { Bool = c };

    public Val Resize(Val v, int w, bool signed)
    {
        if (v.Width == w)
            return v;
        if (v.K is ulong k && w <= 64)
            return Const(signed ? (ulong)Sx(k, v.Width) : k, w);
        if (w < v.Width)
            return Name($"((_ extract {w - 1} 0) {v.Smt})", w);
        return Name($"((_ {(signed ? "sign" : "zero")}_extend {w - v.Width}) {v.Smt})", w);
    }

    // Keep only `bits` of v (sign- or zero-extended back): conv.i1, conv.u2 ...
    public Val Narrow(Val v, int bits, bool signed, int stackWidth)
    {
        if (bits >= v.Width && v.Width == stackWidth)
            return v;
        if (bits >= v.Width)
            return Resize(v, stackWidth, signed);
        return Resize(Resize(v, bits, false), stackWidth, signed);
    }

    public Val Binary(string op, Val a, Val b)
    {
        int w = a.Width;
        if (a.K is ulong x && b.K is ulong y)
        {
            ulong? r = op switch
            {
                "bvadd" => x + y,
                "bvsub" => x - y,
                "bvmul" => x * y,
                "bvand" => x & y,
                "bvor" => x | y,
                "bvxor" => x ^ y,
                "bvudiv" when y != 0 => x / y,
                "bvurem" when y != 0 => x % y,
                "bvsdiv" when y != 0 && !(Sx(x, w) == Sx(1UL << (w - 1), w) && Sx(y, w) == -1) => (ulong)(Sx(x, w) / Sx(y, w)),
                "bvsrem" when y != 0 && !(Sx(x, w) == Sx(1UL << (w - 1), w) && Sx(y, w) == -1) => (ulong)(Sx(x, w) % Sx(y, w)),
                "bvshl" => y >= (ulong)w ? 0 : x << (int)y,
                "bvlshr" => y >= (ulong)w ? 0 : x >> (int)y,
                "bvashr" => (ulong)(Sx(x, w) >> (int)Math.Min(y, (ulong)w - 1)),
                _ => null,
            };
            if (r is ulong k)
                return Const(k, w);
        }
        // A few identities keep constant-bounded loops constant.
        if (op is "bvand" && (a.K == 0 || b.K == 0)) return Const(0, w);
        if (op is "bvmul" && (a.K == 0 || b.K == 0)) return Const(0, w);
        if (op is "bvadd" or "bvor" or "bvxor" && b.K == 0) return a;
        if (op is "bvadd" or "bvor" or "bvxor" && a.K == 0) return b;
        return Name($"({op} {a.Smt} {b.Smt})", w);
    }

    public Cond Compare(string op, Val a, Val b)
    {
        int w = a.Width;
        if (a.K is ulong x && b.K is ulong y)
            return op switch
            {
                "=" => x == y,
                "bvugt" => x > y,
                "bvult" => x < y,
                "bvuge" => x >= y,
                "bvule" => x <= y,
                "bvsgt" => Sx(x, w) > Sx(y, w),
                "bvslt" => Sx(x, w) < Sx(y, w),
                "bvsge" => Sx(x, w) >= Sx(y, w),
                "bvsle" => Sx(x, w) <= Sx(y, w),
                _ => throw new UnreachableException(),
            } ? Cond.True : Cond.False;
        return Name($"({op} {a.Smt} {b.Smt})");
    }
}

// ---------------------------------------------------------------- execution

sealed class State
{
    public int Pc;
    public Cond Path;
    public Val[] Args;
    public Val[] Locals;
    public List<Val> Stack;
    public ImmutableDictionary<int, string> Mem;   // region -> its memory's current version
    // One of the paths a reference that is one of several objects split
    // into, before the instruction that needed it runs: not merged back.
    public bool Resolved;

    public State Fork(int pc, Cond path) => new()
    {
        Pc = pc, Path = path, Args = (Val[])Args.Clone(), Locals = (Val[])Locals.Clone(), Stack = new(Stack), Mem = Mem,
    };
}

// One run of a method: its IL, how its arguments and locals are kept, the
// region of each whose address is taken (-1 for none) and its generic
// method's type arguments.
sealed class Frame
{
    public MethodRef Method;
    public BlobReader Il;
    public Slot[] ArgSlots, LocalSlots;
    public int[] ArgRegion, LocalRegion;
    public string[] TypeArgs;
    // A method with contracts: how this run treats them (null for one
    // without). A pass at a call site, or the one after a return, runs
    // only the contract block, up to BlockEnd.
    public Pass Pass;
    public int BlockEnd;
}

// The contract block runs before a method's body (Requires hold, OldValue
// keeps its values) and again after it returns (Ensures hold of the memory
// it leaves, OldValue gives the kept values). At a call site (CallSite set)
// both passes stand for the body, which doesn't run: the caller must meet
// Requires and learns Ensures. In the method's own proof the body runs
// between them: Requires are assumed and Ensures must hold (Where).
sealed class Pass
{
    public bool After;
    public string CallSite, Where;
    public Val Result;  // Contract.Result<T>(): the value returned
    public readonly Dictionary<int, Val> Old = new();
    public bool BlockOnly => CallSite is not null || After;
}

sealed record Return(Cond Path, Val Value, ImmutableDictionary<int, string> Mem);

sealed record Obligation(Cond Path, Cond Prop, string What, string Where);

sealed class Proof(World world, int nativeWidth)
{
    const int Limit = 160;
    const int MaxDepth = 40;
    readonly Smt _s = new();
    readonly List<Obligation> _obligations = new();
    readonly List<(string Name, Slot Slot, int Bits)> _inputs = new();
    readonly Stack<string> _calls = new();
    readonly List<Region> _regions = new();
    readonly List<(string Name, int ElemBytes, string Mem, string Start)> _spanInputs = new();
    readonly List<(string Name, Layout Layout)> _objectInputs = new();
    readonly List<(string Name, string Id)> _choiceInputs = new();
    string _z3;
    // The method proved is marked [NoAlloc]: every path that reaches a new
    // object or array, malloc, or a contracted method not marked [NoAlloc]
    // fails. A path that fails anyway (a throw: its exception, a failed
    // check) isn't counted, as scripts/no-alloc doesn't count it.
    bool _noAlloc;
    // Allocations in the method's own contract block (also in what it calls
    // from there), and the paths the block rules out: a Requires or Assume
    // that fails, a throw before EndContractBlock (an old-style Requires).
    // An allocation is fine where the input is one of those, as the method's
    // own proof doesn't take that path (`if (bad) throw new X(new int[1])`).
    readonly List<Obligation> _blockAllocs = new();
    readonly List<Cond> _ruledOut = new();
    int _inOwnBlock;  // calls run from the method's own contract block

    bool InOwnBlock(Frame f, int pc) => OldStyleRequires(f, pc) || _inOwnBlock > 0;

    void Allocates(State st, string what, Frame f, int pc)
    {
        if (!_noAlloc || st.Path.K == false || _quiet > 0)
            return;
        if (InOwnBlock(f, pc))
            _blockAllocs.Add(new(st.Path, Cond.False, what, Where(f.Method, pc)));
        else
            Oblige(st, Cond.False, what, f.Method, pc);
    }

    // The module of the code proved.
    Module _code;

    public void RunSpec(Module m, MethodDefinitionHandle h, string z3)
    {
        _z3 = z3;
        _code = m;
        _s.ObjectId = ObjectId;
        _s.ObjectRegions = ObjectRegions;
        var md = m.R.GetMethodDefinition(h);
        bool instance = !md.Attributes.HasFlag(MethodAttributes.Static);
        var sig = md.DecodeSignature(new TypeText(m), null);
        string where = m.TypeName(md.GetDeclaringType()) + "::" + m.R.GetString(md.Name);
        // A method with a contract is checked against it; a spec (marked
        // [Prove] or [ProveFails]) must return true too, contract or not. A
        // method found only by its contract returns what it likes.
        var self = world.Resolve(m, h).Def;
        bool contracted = Contracts(self).Has;
        bool marked = m.HasAttribute(h, "ProveAttribute") || m.HasAttribute(h, "ProveFailsAttribute");
        _noAlloc = m.HasAttribute(h, "NoAllocAttribute");
        // A spec of another type is checked only for what fails on the way;
        // so is one found only by its contract or its [NoAlloc].
        bool returnsBool = sig.ReturnType == "Boolean" && (marked || !contracted && !_noAlloc);
        var names = md.GetParameters().Select(p => m.R.GetParameter(p)).Where(p => p.SequenceNumber > 0)
            .OrderBy(p => p.SequenceNumber).Select(p => m.R.GetString(p.Name)).ToList();
        // An instance method's object (or struct) is an input too: `this`,
        // any fields, never null.
        string owner = m.TypeName(md.GetDeclaringType());
        if (instance)
            names.Insert(0, "this");
        var args = new Val[sig.ParameterTypes.Length + (instance ? 1 : 0)];
        var mem = ImmutableDictionary<int, string>.Empty;
        var slots = new Slot[args.Length];
        var inNames = new string[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            slots[i] = instance && i == 0 ? new Slot(0, 0, false, 'r') { Type = owner } : SlotOf(sig.ParameterTypes[i - (instance ? 1 : 0)]);
            // In SMT the inputs are in_<name>: a spec's parameter could be called
            // t0 (a name made here) or "and".
            inNames[i] = "in_" + (i < names.Count ? names[i] : "a" + i);
        }
        // Inputs that a caller could make one: the same object twice, one
        // array twice, spans over the same memory. This run proves one way
        // they can coincide (AliasCase); the driver runs every way.
        int[] block = AliasBlocks(m, h, self, slots);
        var blockRegion = new Dictionary<int, (int Region, Val Size, Val OwnerLen, Cond OwnerNull)>();
        bool Shared(int i) => block[i] >= 0 && block.Count(b => b == block[i]) > 1;
        int First(int i) => Array.IndexOf(block, block[i]);
        // What the cases don't model yet: a span over an object's field, and
        // a struct (a struct method's `this`) inside another input.
        var objects = Enumerable.Range(0, args.Length).Where(k => slots[k].Kind == 'r' && slots[k].Type is not null).ToList();
        int spanOnly = Array.FindIndex(slots, sl => sl.Kind == 'S' && sl.Type != "array");
        if (spanOnly >= 0 && objects.Count > 0 && !m.HasAttribute(h, "SeparateInputsAttribute") && WritesMemory(self))
            throw new Unsupported($"span {inNames[spanOnly][3..]} may be over a field of {inNames[objects[0]][3..]}: mark the spec [SeparateInputs] if what it calls requires it isn't");
        foreach (int x in objects)
            foreach (int y in objects)
                if (x < y && (block[x] < 0 || block[x] != block[y])
                    && (Holds(LayoutOf(slots[x].Type), slots[y].Type) || Holds(LayoutOf(slots[y].Type), slots[x].Type)))
                    throw new Unsupported($"input {inNames[x][3..]} or {inNames[y][3..]} may be a struct inside the other");
        for (int i = 0; i < args.Length; i++)
        {
            Slot slot = slots[i];
            string name = inNames[i];
            if (slot.Kind == 'S' && Shared(i))
            {
                // Spans and arrays in one memory: an array of the block owns
                // it (from 0, its length); a span is any part of it. With no
                // array, the memory is of any size.
                int b = block[i];
                int ownerIndex = Enumerable.Range(0, args.Length).FirstOrDefault(k => block[k] == b && slots[k].Type == "array", -1);
                if (!blockRegion.TryGetValue(b, out var shared))
                {
                    string first = inNames[First(i)];
                    Val size, ownerLen = null;
                    Cond ownerNull = null;
                    if (ownerIndex >= 0)
                    {
                        string on = inNames[ownerIndex];
                        ownerLen = _s.Fresh(on + "_len", 32);
                        _s.Defs.Append($"(assert (bvsge {ownerLen.Smt} (_ bv0 32)))\n");
                        size = _s.Binary("bvmul", _s.Resize(ownerLen, 64, false), Smt.Const((ulong)slots[ownerIndex].ElemBytes, 64));
                        ownerNull = NullInput(on);
                    }
                    else
                        size = _s.Fresh(first + "_size", 64);
                    if (nativeWidth < 64)
                        _s.Defs.Append($"(assert (bvult {size.Smt} (_ bv{1UL << nativeWidth} 64)))\n");
                    _regions.Add(new(first, size));
                    mem = mem.SetItem(_regions.Count - 1, _s.FreshMem(first + "_mem"));
                    blockRegion[b] = shared = (_regions.Count - 1, size, ownerLen, ownerNull);
                    if (ownerIndex >= 0)
                        _spanInputs.Add((inNames[ownerIndex], slots[ownerIndex].ElemBytes, first + "_mem", null));
                }
                if (slot.Type == "array")
                {
                    // One array: the same length, the same null.
                    if (i != ownerIndex)
                        _aliases.Add($"{name[3..]} is {inNames[ownerIndex][3..]}");
                    args[i] = new("span", 0, null, Span: new(shared.Region, Smt.Const(0, 64), shared.OwnerLen, slot.ElemBytes), Null: shared.OwnerNull);
                    continue;
                }
                Val start = _s.Fresh(name + "_start", 64), len = _s.Fresh(name + "_len", 32);
                _s.Defs.Append($"(assert (bvsge {len.Smt} (_ bv0 32)))\n");
                Val bytes = _s.Binary("bvmul", _s.Resize(len, 64, false), Smt.Const((ulong)slot.ElemBytes, 64));
                _s.Defs.Append($"(assert (and (bvule {start.Smt} {shared.Size.Smt}) (bvule {bytes.Smt} (bvsub {shared.Size.Smt} {start.Smt}))))\n");
                _spanInputs.Add((name, slot.ElemBytes, inNames[First(i)] + "_mem", start.Smt));
                if (First(i) != i)
                    _aliases.Add($"{name[3..]} shares memory with {inNames[First(i)][3..]}");
                args[i] = new("span", 0, null, Span: new(shared.Region, start, len, slot.ElemBytes));
                continue;
            }
            if (slot.Kind == 'S')
            {
                // Any length, any contents; an array may be null.
                Val len = _s.Fresh(name + "_len", 32);
                _s.Defs.Append($"(assert (bvsge {len.Smt} (_ bv0 32)))\n");
                Val size = _s.Binary("bvmul", _s.Resize(len, 64, false), Smt.Const((ulong)slot.ElemBytes, 64));
                // On a 32-bit target a span (over native memory too) fits in
                // the address space: a bigger one would have two indexes at
                // one address, which can't happen.
                if (nativeWidth < 64)
                    _s.Defs.Append($"(assert (bvult {size.Smt} (_ bv{1UL << nativeWidth} 64)))\n");
                _regions.Add(new(name, size));
                mem = mem.SetItem(_regions.Count - 1, _s.FreshMem(name + "_mem"));
                _spanInputs.Add((name, slot.ElemBytes, name + "_mem", null));
                args[i] = new("span", 0, null, Span: new(_regions.Count - 1, Smt.Const(0, 64), len, slot.ElemBytes),
                    Null: slot.Type == "array" ? NullInput(name) : null);  // F# passes null arrays too
                continue;
            }
            if (slot.Kind == 'r' && slot.Type is not null)
            {
                // An object: any fields, in memory of its own; null too, but
                // `this` and F# code's own types.
                bool mayBeNull = !(instance && i == 0) && !NeverNullInFSharp(m, slot.Type);
                // Of a closed hierarchy with more than one type: one object
                // of each it can be, the input is one of them (or null).
                var concrete = instance && i == 0 ? null : ConcreteTypes(slot.Type);
                if (concrete is not null && !(concrete.Count == 1 && concrete[0] == slot.Type))
                {
                    if (Shared(i))
                        throw new Unsupported($"input {name[3..]}, of several types, that may be another input");
                    Val id = _s.Fresh(name, 32);
                    var cases = new List<int>();
                    foreach (string t in concrete)
                        cases.Add(MakeObject($"{name[3..]} as {TypeShort(t)}", t, true));
                    string one = string.Join(" ", cases.Select(k => $"(= {id.Smt} {IdOf(k).Smt})"));
                    _s.Defs.Append($"(assert (or {(mayBeNull ? $"(= {id.Smt} (_ bv0 32)) " : "")}{one}))\n");
                    _choiceInputs.Add((name, id.Smt));
                    args[i] = new(id.Smt, 0, null, Null: mayBeNull ? _s.Compare("=", id, Smt.Const(0, 32)) : Cond.False, Obj: new(cases.ToArray(), Type: slot.Type));
                    continue;
                }
                Layout l = LayoutOf(slot.Type);
                if (Shared(i) && First(i) != i)
                {
                    // One object with an input before it: its memory, laid
                    // out as the more derived of the two types; null only
                    // if both may be.
                    int j = First(i);
                    int region = args[j].Ref.Mem;
                    int at = _objectInputs.FindIndex(o => o.Name == inNames[j]);
                    if (l.Size > _objectInputs[at].Layout.Size)
                    {
                        _regions[region] = _regions[region] with { Size = Smt.Const((ulong)l.Size, 64), Fields = l };
                        _objectInputs[at] = (inNames[j], l);
                    }
                    if (!mayBeNull)
                        for (int k = 0; k < i; k++)
                            if (block[k] == block[i])
                                args[k] = args[k] with { Null = null };
                    args[i] = args[j];
                    _aliases.Add($"{name[3..]} is {inNames[j][3..]}");
                    continue;
                }
                _regions.Add(new(name, Smt.Const((ulong)l.Size, 64), IsObject: true, Logical: true, Fields: l,
                    Exact: instance && i == 0 ? IsSealed(slot.Type) : concrete is [var only] && only == slot.Type, PreExisting: true));
                mem = mem.SetItem(_regions.Count - 1, _s.FreshMem(name + "_mem"));
                // A constructor's object is new: its fields zero (below), not
                // objects there before.
                if (!(instance && i == 0 && !l.IsValueType && m.R.GetString(md.Name) == ".ctor"))
                    FirstIds(_regions.Count - 1, name + "_mem");
                // A class's constructor runs on the object new just made: its
                // fields zero. (A call to it but through newobj is refused.)
                if (instance && i == 0 && !l.IsValueType && m.R.GetString(md.Name) == ".ctor")
                    for (int k = 0; k < l.Size; k++)
                        _s.Defs.Append($"(assert (= ({name}_mem (_ bv{k} 64)) #x00))\n");
                _objectInputs.Add((name, l));
                args[i] = new("object", 0, null, Ref: new(_regions.Count - 1, Smt.Const(0, 64)), Null: mayBeNull ? NullInput(name) : null);
                continue;
            }
            if (slot.Kind != 's')
                throw new Unsupported("a spec argument of type " + sig.ParameterTypes[i - (instance ? 1 : 0)]);
            Val v;
            if (slot.Type == "Boolean")
            {
                // A bool is 0 or 1, at the stack's 32 bits.
                v = _s.Fresh(name, 32);
                _inputs.Add((name, slot, 32));
                _s.Defs.Append($"(assert (bvule {v.Smt} (_ bv1 32)))\n");
            }
            else
            {
                v = _s.Resize(_s.Fresh(name, slot.Bits), slot.StackWidth, slot.Signed);
                _inputs.Add((name, slot, slot.Bits));
            }
            args[i] = v;
        }
        var pass = contracted ? new Pass { Where = where, Result = FreshResult(sig.ReturnType) } : null;
        var rets = Run(self, args, [], Cond.True, mem, pass);
        bool objectResult = pass?.Result?.Obj is not null;
        Cond thrown = _ruledOut.Aggregate(Cond.False, _s.Or);
        foreach (var a in _blockAllocs)
            _obligations.Add(a with { Prop = thrown });
        foreach (var ret in rets)
        {
            if (returnsBool)
                _obligations.Add(new(ret.Path, _s.NonZero(ret.Value), "returns false", where));
            if (!contracted)
                continue;
            // The contract block again, after this return: its Ensures, of
            // the value returned and the memory left.
            pass.After = true;
            // An object returned is the result itself (it may be one made
            // here, which no fresh reference could stand for).
            if (objectResult)
                pass.Result = ret.Value;
            Cond path = pass.Result is null || objectResult ? ret.Path : _s.And(ret.Path, _s.Compare("=", pass.Result, ret.Value));
            Run(self, args, [], path, ret.Mem, pass);
        }
    }

    // Runs a method on these arguments, under this path and memory; returns
    // each way it returns.
    List<Return> Run(MethodRef method, Val[] args, string[] typeArgs, Cond entry, ImmutableDictionary<int, string> mem, Pass pass = null)
    {
        if (_calls.Count > MaxDepth)
            throw new Unsupported("calls nest too deep (recursion?) in " + method.Key);
        Module m = method.M;
        var md = m.R.GetMethodDefinition(method.H);
        if (md.RelativeVirtualAddress == 0)
            throw new Unsupported("no IL body: " + method.Key);
        // A static constructor runs before the method and could throw; it
        // isn't modeled, so the method isn't either.
        var owner = m.R.GetTypeDefinition(md.GetDeclaringType());
        if (owner.GetMethods().Any(c => m.R.GetString(m.R.GetMethodDefinition(c).Name) == ".cctor"))
            throw new Unsupported("the static constructor of " + m.TypeName(md.GetDeclaringType()));
        var body = m.Pe.GetMethodBody(md.RelativeVirtualAddress);
        if (body.ExceptionRegions.Length > 0)
            throw new Unsupported("try blocks in " + method.Key);
        var f = new Frame { Method = method, Il = body.GetILReader(), TypeArgs = typeArgs, Pass = pass };
        if (pass is { BlockOnly: true })
            f.BlockEnd = Contracts(method).BlockEnd;
        f.LocalSlots = body.LocalSignature.IsNil ? []
            : m.R.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(new TypeText(m), null)
                .Select(t => TrySlotOf(Subst(t, typeArgs)) ?? new Slot(-1, -1, false, 'x') { Why = Subst(t, typeArgs) }).ToArray();
        var sig = md.DecodeSignature(new TypeText(m), null);
        f.ArgSlots = sig.ParameterTypes.Select(t => SlotOf(Subst(t, typeArgs))).ToArray();
        // An instance method's argument 0 is `this`: a ref to the object, or
        // to the struct.
        if ((md.Attributes & MethodAttributes.Static) == 0)
            f.ArgSlots = [new Slot(0, 0, false, 'r') { Type = m.TypeName(md.GetDeclaringType()) }, .. f.ArgSlots];

        // Arguments and locals whose address is taken live in memory of their own.
        f.ArgRegion = Enumerable.Repeat(-1, f.ArgSlots.Length).ToArray();
        f.LocalRegion = Enumerable.Repeat(-1, f.LocalSlots.Length).ToArray();
        var locals = f.LocalSlots.Select(l => l.StackWidth < 0 ? new Val("unsupported: " + l.Why, -1, null) : Zero(l)).ToArray();
        foreach (var (isArg, index) in AddressTaken(f.Il))
        {
            Slot slot = isArg ? f.ArgSlots[index] : f.LocalSlots[index];
            if (slot.Kind != 's' || (isArg ? f.ArgRegion : f.LocalRegion)[index] >= 0)
                continue; // a span's address is only the receiver of its own members
            _regions.Add(new($"{Short(method.Key)} {(isArg ? "argument" : "local")} {index}", Smt.Const((ulong)slot.Bits / 8, 64), Logical: IsStruct(slot), Fields: IsStruct(slot) ? LayoutOf(slot.Type) : null));
            int region = _regions.Count - 1;
            (isArg ? f.ArgRegion : f.LocalRegion)[index] = region;
            mem = mem.SetItem(region, ZeroMem());
            if (isArg)
                mem = StoreMem(mem, region, Smt.Const(0, 64), args[index], slot.Bits / 8);
        }

        _calls.Push(method.Key);
        var rets = new List<Return>();
        var pending = new SortedDictionary<int, List<State>>();
        var visits = new Dictionary<int, int>();
        void Add(State st)
        {
            if (st.Path.K == false)
                return;
            if (!pending.TryGetValue(st.Pc, out var list))
                pending[st.Pc] = list = new();
            list.Add(st);
        }
        // A copy: starg changes this run's arguments, not the caller's array,
        // which a contract's pass after the body reads again (an Ensures
        // speaks of the arguments as passed, as its callers see them).
        Add(new State { Pc = 0, Path = entry, Args = (Val[])args.Clone(), Locals = locals, Stack = new(), Mem = mem });

        while (pending.Count > 0)
        {
            var (pc, all) = pending.First();
            pending.Remove(pc);
            // Paths split by which object a reference is run one by one;
            // the rest are merged.
            var merged = all.Where(s => !s.Resolved).ToList();
            var states = all.Where(s => s.Resolved).ToList();
            if (merged.Count > 0)
                states.Insert(0, Merge(merged));
            int n = visits[pc] = visits.GetValueOrDefault(pc) + 1;
            foreach (State st in states)
                RunOne(st, pc, n);
        }
        _calls.Pop();
        return rets;

        void RunOne(State st, int pc, int n)
        {
            // A loop bounded by a symbolic value (a span's length under an
            // Assume) unrolls on paths Z3 can rule out: ask now and then.
            // At every instruction, not only at loops' heads: a loop of a
            // few rounds never reaches 16 there, and without the pruning
            // Base64's RoundTrip grows past what Z3 answers.
            if (n % 16 == 0 && !Feasible(st.Path))
                return;
            if (f.Pass is { BlockOnly: true } && pc >= f.BlockEnd)
            {
                // The end of the contract block: the method returns its Result.
                rets.Add(new(st.Path, f.Pass.Result, st.Mem));
                return;
            }
            if (n > Limit)
            {
                _obligations.Add(new(st.Path, Cond.False, $"a loop still runs after {Limit} rounds", Where(method, pc)));
                return;
            }
            // A contract pass skips the parts of the block that speak of the
            // other side of the body: not run at all, so they neither fail
            // nor narrow its paths (a.Balance in an Ensures would drop a
            // null a before the body could fail on it).
            if (f.Pass is not null && SkipContractPart(method, f.Pass, st))
            {
                Add(st);
                return;
            }
            Step(m, f, st, Add, rets);
        }
    }

    Val Zero(Slot l) => l.Kind switch
    {
        's' => Smt.Const(0, l.StackWidth),
        'S' or 't' => new("span", 0, null, Span: new(EmptyRegion(), Smt.Const(0, 64), Smt.Const(0, 32), Math.Max(l.ElemBytes, 1)),
            Null: l.Type == "array" ? Cond.True : null),
        _ => new("null ref", 0, null, Ref: new(EmptyRegion(), Smt.Const(0, 64)), Null: l.Type is null ? null : Cond.True),
    };

    // default(Span<T>) and a null ref point into a region of no bytes.
    int _empty = -1;
    int EmptyRegion()
    {
        if (_empty < 0)
        {
            _regions.Add(new("nothing", Smt.Const(0, 64)));
            _empty = _regions.Count - 1;
        }
        return _empty;
    }

    // ------------------------------------------------------------ objects

    // A field holding an object holds its id. Objects there before the spec
    // ran (inputs, and those reached from them) have ids from 1, those it
    // makes from 2^30: a field's first contents are below that, so they
    // can't be an object made later.
    const ulong NewIds = 1UL << 30;
    Val IdOf(int region) => Smt.Const(_regions[region].PreExisting ? (ulong)region + 1 : NewIds + (ulong)region, 32);

    // An object reference's id (null as 0), or null for what isn't one.
    Val ObjectId(Val v)
    {
        if (v.IsNullLiteral)
            return Smt.Const(0, 32);
        if (v.Obj is not null && v.Ref is null)
            return new(v.Smt, 32, v.K);
        if (v.Ref is not { } at || at.Offset.K != 0)
            return null;
        if (at.Mem == EmptyRegion())
            return Smt.Const(0, 32);
        if (!_regions[at.Mem].IsObject)
            return null;
        Cond isNull = Smt.NullOf(v);
        return isNull.K == false ? IdOf(at.Mem) : _s.Ite(isNull, Smt.Const(0, 32), IdOf(at.Mem));
    }

    // The type a reference was declared as, or null when not known.
    string DeclaredType(Val v)
        => v.Obj is not null && v.Ref is null ? v.Obj.Type
         : v.Ref is { } at && at.Mem != EmptyRegion() && _regions[at.Mem].IsObject ? _regions[at.Mem].Fields?.Type : null;

    int[] ObjectRegions(Val v)
        => v.Obj is not null && v.Ref is null ? v.Obj.Regions
         : v.Ref is { } at && at.Mem != EmptyRegion() && Smt.NullOf(v).K != true ? [at.Mem] : [];

    static Val NullLiteral => new("null", 0, null);

    // A type's name without its namespace or the type it is nested in.
    static string TypeShort(string type) => type[(type.LastIndexOfAny(['.', '/']) + 1)..];

    // Objects of one type not made by the spec that a field can lead to: at
    // most this many; a path that needs another fails ("reaches more").
    public const int PoolLimit = 4;
    readonly Dictionary<string, int> _pooled = new();
    // The memory of an object first met in a field, as it was before the
    // spec ran.
    readonly Dictionary<int, string> _poolMem = new();
    // A field read again from the same memory is the same reference.
    readonly Dictionary<string, Val> _loaded = new();
    // Objects the spec made whose id was stored in memory: the only ones
    // a field can hold (all of them after a call whose memory is anything).
    readonly HashSet<int> _escaped = new();
    bool _escapedAll;

    // An object there before the spec ran, in memory of its own: its fields
    // anything, but a field holding an object holds one of those. Its first
    // memory is every state's until one writes it.
    int MakeObject(string name, string type, bool exact)
    {
        Layout l = LayoutOf(type);
        _regions.Add(new(name, Smt.Const((ulong)l.Size, 64), IsObject: true, Logical: true, Fields: l, Exact: exact, PreExisting: true));
        int region = _regions.Count - 1;
        string fn = _s.FreshMem($"obj{region}_mem");
        _poolMem[region] = fn;
        FirstIds(region, fn);
        _shownObjects.Add(region);
        return region;
    }

    // A pre-existing object's fields that hold objects hold ones there
    // before the spec ran (unless something wrote memory as anything).
    void FirstIds(int region, string fn)
    {
        if (_escapedAll)
            return;
        // In a proof of F# code, a field of an F# type in an F# type (and
        // its bases F#'s too: a C# base's field may be left null) isn't null
        // either (F# can't make it so but with Unchecked.defaultof). C# code
        // can make one with null, so its proofs don't take that.
        Module owner = _code is { IsFSharp: true } && AllFSharp(_regions[region].Fields.Type) ? _code : null;
        foreach (var (_, offset, slot) in _regions[region].Fields.Fields)
            if (slot.Kind == 'o')
            {
                Val id = LoadMem(ImmutableDictionary<int, string>.Empty.SetItem(region, fn), new(region, Smt.Const((ulong)offset, 64)), 4);
                _s.Defs.Append($"(assert (bvult {id.Smt} (_ bv{NewIds} 32)))\n");
                if (owner is not null && NeverNullInFSharp(owner, slot.Type))
                    _s.Defs.Append($"(assert (not (= {id.Smt} (_ bv0 32))))\n");
            }
    }

    // A type and each of its bases (but object) defined in F#.
    bool AllFSharp(string type)
    {
        for (int depth = 0; type is not null && type != "System.Object" && depth < 32; depth++)
        {
            if (!world.Types.TryGetValue(OpenName(type), out var d) || d is not var (dm, dh) || !dm.IsFSharp)
                return false;
            var bt = dm.R.GetTypeDefinition(dh).BaseType;
            type = bt.IsNil ? null : dm.TypeName(bt);
        }
        return type is null || type == "System.Object";
    }

    // Objects shown in a counterexample: inputs' and those reached.
    readonly List<int> _shownObjects = new();

    // A reference read from a field of type `type`: null, an object already
    // modelled that can be one, or one not seen yet (of each type it can
    // be, while there are fewer than PoolLimit of that type).
    // A method's result may also be one of the objects the caller made and
    // passed it (made), which no field holds.
    Val ObjectFrom(Val id, string type, string where, IEnumerable<int> made = null)
    {
        string key = where + " " + type;
        if (_loaded.TryGetValue(key, out Val known))
            return known;
        var madeHere = made?.ToHashSet() ?? [];
        var regions = new List<int>();
        for (int k = 0; k < _regions.Count; k++)
            if (_regions[k].IsObject && (madeHere.Contains(k) || _regions[k].PreExisting || _escapedAll || _escaped.Contains(k)) && CanBe(k, type))
                regions.Add(k);
        string beyond = null;
        var types = ConcreteTypes(type);
        foreach (string t in types ?? [type])
        {
            int n = _pooled.GetValueOrDefault(t);
            if (n >= PoolLimit)
            {
                beyond = $"reaches more {TypeShort(t)} objects than the {PoolLimit} modelled";
                continue;
            }
            _pooled[t] = n + 1;
            regions.Add(MakeObject($"{TypeShort(t)}#{n + 1}", t, types is not null));
        }
        Val v = new(id.Smt, 0, id.K, Null: _s.Compare("=", id, Smt.Const(0, 32)), Obj: new(regions.ToArray(), beyond, type));
        _loaded[key] = v;
        return v;
    }

    // Can this object be one of `type`? One of an open type (its own type
    // or one derived from it) as `type`, derived from its own, can't be
    // laid out here.
    bool CanBe(int region, string type)
    {
        Region r = _regions[region];
        string own = r.Fields.Type;
        if (IsA(own, type) != false)
            return true;
        if (!r.Exact && Related(own, type))
            throw new Unsupported($"a reference of type {type} that may be {r.Name}, of type {own}");
        return false;
    }

    // Is every object of `type` also one of `of`? Null when a type on the
    // way isn't read.
    bool? IsA(string type, string of, int depth = 0)
    {
        if (type == of || of == "System.Object")
            return true;
        if (depth > 32)
            return null;
        // Unknown (a type not read on the way) only if nothing else says yes.
        bool unknown = false;
        for (string t = type; t is not null;)
        {
            if (t == of)
                return true;
            // The same generic type with other arguments (IOut<string> for
            // IOut<object>): variance isn't modelled, so it may be.
            if (of.Contains('<') && OpenName(t) == OpenName(of))
                unknown = true;
            if (!world.Types.TryGetValue(OpenName(t), out var d) || d is not var (dm, dh))
            {
                unknown = true;
                break;
            }
            var td = dm.R.GetTypeDefinition(dh);
            foreach (var ih in td.GetInterfaceImplementations())
            {
                string name = dm.TypeName(dm.R.GetInterfaceImplementation(ih).Interface);
                bool? one = name == of ? true : IsA(name, of, depth + 1);
                if (one == true)
                    return true;
                if (one is null)
                    unknown = true;
            }
            t = td.BaseType.IsNil ? null : dm.TypeName(td.BaseType);
        }
        return unknown ? null : false;
    }

    // The types an object declared as `type` can be, when every one is
    // known: sealed, or a closed hierarchy (only its own assembly can derive
    // from it: not visible outside it, or no constructor it can call), each
    // class of it that isn't abstract. Null for an open one.
    readonly Dictionary<string, List<string>> _concrete = new();
    List<string> ConcreteTypes(string type)
    {
        if (!_concrete.TryGetValue(type, out var list))
            _concrete[type] = list = FindConcreteTypes(type);
        return list;
    }

    List<string> FindConcreteTypes(string type)
    {
        if (!world.Types.TryGetValue(type, out var d) || d is not var (m, h))
            return null;
        var td = m.R.GetTypeDefinition(h);
        if ((td.Attributes & TypeAttributes.Sealed) != 0)
            return [type];
        if (td.GetGenericParameters().Count > 0 || !Closed(m, td) || !FriendsRead(m))
            return null;
        var list = new List<string>();
        // Its own assembly's types, and its friends' ([InternalsVisibleTo]),
        // which FriendsRead found among those read.
        foreach (Module mm in world.Modules)
        foreach (var th in mm.R.TypeDefinitions)
        {
            if (mm == m && th == h)
                continue;
            var t = mm.R.GetTypeDefinition(th);
            if ((t.Attributes & TypeAttributes.Interface) != 0 || t.BaseType.IsNil)
                continue;
            string name = mm.TypeName(th);
            // A struct that implements it is one too, boxed: not laid out
            // as the hierarchy's classes are.
            // Unknown (a base or interface on the way has a name two
            // assemblies read define): it may be one, so the set isn't known.
            // Its own name may be one too (every assembly has the compiler's
            // embedded attributes): it is looked at by its definition.
            bool? isA = IsA(mm, t, type);
            if (isA is null && NamesTwice(mm, t))
                return null;
            if (IsValueType(mm, t))
            {
                if (isA == true)
                    return null;
                continue;
            }
            // A class whose bases leave the assemblies read derives from a
            // type of another assembly, so not from this closed one.
            if (isA != true)
                continue;
            // Each class of it closed too: one another assembly can derive
            // from opens the whole hierarchy.
            if (t.GetGenericParameters().Count > 0 || (t.Attributes & TypeAttributes.Sealed) == 0 && !(Closed(mm, t) && FriendsRead(mm)))
                return null;
            if ((t.Attributes & TypeAttributes.Abstract) == 0)
                list.Add(name);
        }
        if ((td.Attributes & (TypeAttributes.Abstract | TypeAttributes.Interface)) == 0)
            list.Insert(0, type);
        return list;
    }

    // IsA for a type given by its definition.
    bool? IsA(Module m, TypeDefinition t, string of)
    {
        bool unknown = false;
        var names = t.GetInterfaceImplementations().Select(ih => m.TypeName(m.R.GetInterfaceImplementation(ih).Interface)).ToList();
        if (!t.BaseType.IsNil)
            names.Add(m.TypeName(t.BaseType));
        foreach (string n in names)
        {
            bool? one = IsA(n, of);
            if (one == true)
                return true;
            if (one is null)
                unknown = true;
        }
        return unknown ? null : false;
    }

    // Does a base or interface of this type (or of those) have a name that
    // more than one type read has?
    bool NamesTwice(Module m, TypeDefinition t, int depth = 0)
    {
        if (depth > 32)
            return true;
        var names = t.GetInterfaceImplementations().Select(ih => m.TypeName(m.R.GetInterfaceImplementation(ih).Interface)).ToList();
        if (!t.BaseType.IsNil)
            names.Add(m.TypeName(t.BaseType));
        foreach (string n in names)
        {
            string open = n.IndexOf('<') is >= 0 and int lt ? n[..lt] : n;
            if (!world.Types.TryGetValue(open, out var d))
                continue;
            if (d is not var (dm, dh) || NamesTwice(dm, dm.R.GetTypeDefinition(dh), depth + 1))
                return true;
        }
        return false;
    }

    // Are all the assemblies this one shows its internals to
    // ([InternalsVisibleTo]) among those read? One that isn't could derive
    // from its internal types or call its internal constructors.
    readonly Dictionary<Module, bool> _friendsRead = new();
    bool FriendsRead(Module m)
    {
        if (_friendsRead.TryGetValue(m, out bool known))
            return known;
        // A module without a manifest (a netmodule) has no friends of its own.
        bool all = true;
        foreach (var ca in m.R.IsAssembly ? m.R.GetAssemblyDefinition().GetCustomAttributes() : [])
        {
            var a = m.R.GetCustomAttribute(ca);
            string attr = a.Constructor.Kind switch
            {
                HandleKind.MemberReference => m.TypeName(m.R.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent),
                HandleKind.MethodDefinition => m.TypeName(m.R.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType()),
                _ => null,
            };
            if (attr != "System.Runtime.CompilerServices.InternalsVisibleToAttribute")
                continue;
            var blob = m.R.GetBlobReader(a.Value);
            blob.ReadUInt16();  // prolog
            // "Name" or "Name, PublicKey=...": a strong-named friend is that
            // name with that key; one of the name but another key is not it.
            string[] parts = (blob.ReadSerializedString() ?? "").Split(',');
            string friend = parts[0].Trim();
            string key = parts.Skip(1).Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("PublicKey=", StringComparison.OrdinalIgnoreCase))?["PublicKey=".Length..];
            if (!world.Modules.Any(x => x.R.IsAssembly && x.R.GetAssemblyDefinition() is var ad
                    && string.Equals(x.R.GetString(ad.Name), friend, StringComparison.OrdinalIgnoreCase)
                    && (key is null || string.Equals(Convert.ToHexString(x.R.GetBlobBytes(ad.PublicKey)), key, StringComparison.OrdinalIgnoreCase))))
                all = false;
        }
        return _friendsRead[m] = all;
    }

    static bool Closed(Module m, TypeDefinition td)
    {
        // Seen from outside its assembly: it and every type it is nested in
        // public.
        bool visible = true;
        for (var t = td; ; t = m.R.GetTypeDefinition(t.GetDeclaringType()))
        {
            var v = t.Attributes & TypeAttributes.VisibilityMask;
            if (v is not (TypeAttributes.Public or TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem))
                visible = false;
            if (t.GetDeclaringType().IsNil)
                break;
        }
        if (!visible)
            return true;
        if ((td.Attributes & TypeAttributes.Interface) != 0)
            return false;
        foreach (var mh in td.GetMethods())
        {
            var md = m.R.GetMethodDefinition(mh);
            if (m.R.GetString(md.Name) != ".ctor")
                continue;
            var a = md.Attributes & MethodAttributes.MemberAccessMask;
            if (a is MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem)
                return false;
        }
        return true;
    }

    // A constructed generic type's name without its type arguments.
    static string OpenName(string type) => type.IndexOf('<') is >= 0 and int lt ? type[..lt] : type;

    static string MethodName(string key)
        => key[(key.IndexOf("::", StringComparison.Ordinal) + 2)..key.IndexOf('(')];

    // The method a virtual call on an object of exactly `type` runs.
    Callee Override(Callee callee, string type)
    {
        string name = callee.Key[(callee.Key.IndexOf("::", StringComparison.Ordinal) + 2)..callee.Key.IndexOf('(')];
        string declared = callee.Key[..callee.Key.IndexOf("::", StringComparison.Ordinal)];
        // A class's method: its slot, from the class that declares it down
        // to `type`. An override takes it over; a `new virtual` method
        // starts a slot of its own, which the call doesn't reach (nor what
        // overrides that one).
        // A generic base (B<int>) by its open name: one that declares a
        // method of the name may override it with a signature in its type
        // parameters, which a lookup by signature can't match: not known.
        var chain = new List<string>();
        for (string t = type; t is not null;)
        {
            t = OpenName(t);
            chain.Add(t);
            if (t == declared || !world.Types.TryGetValue(t, out var d) || d is not var (dm, dh))
                break;
            var gtd = dm.R.GetTypeDefinition(dh);
            if (gtd.GetGenericParameters().Count > 0 && gtd.GetMethods().Any(mh => dm.R.GetString(dm.R.GetMethodDefinition(mh).Name) == name))
                throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs (a generic base declares {name})");
            var bt = gtd.BaseType;
            t = bt.IsNil ? null : dm.TypeName(bt);
        }
        if (chain[^1] == declared)
        {
            Callee current = callee;
            // Below a `new virtual` method only an explicit .override of
            // the slot (IL can name it; C# can't) still takes it over.
            bool hidden = false;
            for (int i = chain.Count - 2; i >= 0; i--)
            {
                if (!world.Types.TryGetValue(chain[i], out var d) || d is not var (dm, dh))
                    throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs");
                var td = dm.R.GetTypeDefinition(dh);
                Callee next = null;
                // An explicit .override names the slot by the method that
                // filled it: the declared one, or one since (a covariant
                // override names its base's).
                foreach (var ih in td.GetMethodImplementations())
                {
                    var impl = dm.R.GetMethodImplementation(ih);
                    string slot = world.Resolve(dm, impl.MethodDeclaration).Key;
                    if (slot == current.Key || slot == callee.Key)
                        next = world.Resolve(dm, impl.MethodBody) with { MethodArgs = callee.MethodArgs };
                }
                // A slot a .override filled with a method of another name
                // (B.G for A.F): a later override of that name by name may or
                // may not take A.F over too (PreserveBaseOverrides).
                if (next is null && current.Key != callee.Key && MethodName(current.Key) != name
                    && world.ByKey(World.Key(chain[i], MethodName(current.Key), current.Sig)) is { } renamed
                    && (renamed.M.R.GetMethodDefinition(renamed.H).Attributes & MethodAttributes.Virtual) != 0)
                    throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs (a renamed override)");
                // An override by name has the signature of the method it
                // overrides, return type and all.
                if (next is null && !hidden && world.ByKey(World.Key(chain[i], name, current.Sig)) is { } own)
                {
                    var attrs = own.M.R.GetMethodDefinition(own.H).Attributes;
                    if ((attrs & MethodAttributes.Virtual) == 0)
                        continue;
                    if ((attrs & MethodAttributes.NewSlot) != 0)
                    {
                        hidden = true;
                        continue;
                    }
                    next = new(own, own.Key, [], callee.MethodArgs, current.Sig, true);
                }
                if (next is not null)
                    current = next;
            }
            return current;
        }
        // An interface's method: the nearest class (from `type` up) that
        // lists the interface maps it, to its explicit implementation or to
        // its (or a base's) virtual method of that name. A class below that
        // reaches the method through its slot: an override takes it over, a
        // `new virtual` method doesn't, as above.
        for (string t = OpenName(type); t is not null;)
        {
            if (!world.Types.TryGetValue(t, out var d) || d is not var (dm, dh))
                break;
            var td = dm.R.GetTypeDefinition(dh);
            foreach (var ih in td.GetMethodImplementations())
            {
                var impl = dm.R.GetMethodImplementation(ih);
                if (world.Resolve(dm, impl.MethodDeclaration).Key == callee.Key)
                    return Slot(world.Resolve(dm, impl.MethodBody) with { MethodArgs = callee.MethodArgs });
            }
            if (td.GetInterfaceImplementations().Any(ii => dm.TypeName(dm.R.GetInterfaceImplementation(ii).Interface) == declared))
            {
                for (string b = t; b is not null;)
                {
                    if (!world.Types.TryGetValue(b, out var bd) || bd is not var (bm, bh))
                        break;
                    if (bm.R.GetTypeDefinition(bh).GetGenericParameters().Count > 0
                        && bm.R.GetTypeDefinition(bh).GetMethods().Any(mh => bm.R.GetString(bm.R.GetMethodDefinition(mh).Name) == name))
                        throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs (a generic base declares {name})");
                    // A base's own mapping: its explicit implementation first.
                    if (b != t)
                        foreach (var ih in bm.R.GetTypeDefinition(bh).GetMethodImplementations())
                        {
                            var impl = bm.R.GetMethodImplementation(ih);
                            if (world.Resolve(bm, impl.MethodDeclaration).Key == callee.Key)
                                return Slot(world.Resolve(bm, impl.MethodBody) with { MethodArgs = callee.MethodArgs });
                        }
                    // Implicitly, only a public virtual method implements it
                    // (a non-public one hides nothing from the interface).
                    if (world.ByKey(World.Key(b, name, callee.Sig)) is { } own
                        && (own.M.R.GetMethodDefinition(own.H).Attributes & (MethodAttributes.Virtual | MethodAttributes.MemberAccessMask)) == (MethodAttributes.Virtual | MethodAttributes.Public))
                        return Slot(new(own, own.Key, [], callee.MethodArgs, callee.Sig, true));
                    var bb = bm.R.GetTypeDefinition(bh).BaseType;
                    b = bb.IsNil ? null : OpenName(bm.TypeName(bb));
                }
                // None by name: a base's explicit implementation maps it.
            }
            t = td.BaseType.IsNil ? null : OpenName(dm.TypeName(td.BaseType));
        }
        throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs");

        // The method found runs unless a class below overrides its slot.
        Callee Slot(Callee found)
            => found.Def is null ? throw new Unsupported($"which method a virtual call to {Short(callee.Key)} on a {type} runs")
             : found.Key[..found.Key.IndexOf("::", StringComparison.Ordinal)] == type
               || (found.Def.M.R.GetMethodDefinition(found.Def.H).Attributes & MethodAttributes.Final) != 0
                ? found : Override(found, type);
    }

    // A string literal: its UTF-16 code units in memory of their own.
    readonly Dictionary<(Module, int), Val> _strings = new();
    Val StringConstant(Module m, int token)
    {
        if (_strings.TryGetValue((m, token), out Val v))
            return v;
        string text = m.R.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF));
        _regions.Add(new($"\"{(text.Length > 20 ? text[..20] + "..." : text)}\"", Smt.Const((ulong)text.Length * 2, 64)));
        int region = _regions.Count - 1;
        _texts[region] = text;
        string body = "#x00";
        for (int i = text.Length - 1; i >= 0; i--)
        {
            body = $"(ite (= a (_ bv{2 * i} 64)) (_ bv{text[i] & 0xFF} 8) {body})";
            if (text[i] > 0xFF)
                body = $"(ite (= a (_ bv{2 * i + 1} 64)) (_ bv{text[i] >> 8} 8) {body})";
        }
        _constantMem[region] = _s.MemFn(body);
        v = new("string", 0, null, Span: new(region, Smt.Const(0, 64), Smt.Const((ulong)text.Length, 32), 2));
        _strings[(m, token)] = v;
        return v;
    }

    // Memory that never changes (string literals), in every state.
    readonly Dictionary<int, string> _constantMem = new();

    string _zeroMem;
    string ZeroMem() => _zeroMem ??= _s.MemFn("#x00");

    // A region's contents before anything stores to it.
    string Initial(int region) => _constantMem.TryGetValue(region, out string m) || _poolMem.TryGetValue(region, out m) ? m : ZeroMem();

    // The static fields a method may store to: by stsfld, or through their
    // address (ldsflda), unless the next instruction only reads through it
    // (ldind, ldobj, Volatile.Read). "Type::field", as FieldName gives it.
    public static List<string> StoredStatics(Module m, BlobReader il)
    {
        var found = new List<string>();
        while (il.RemainingBytes > 0)
        {
            int op = il.ReadByte();
            if (op == 0xFE)
                op = 0xFE00 | il.ReadByte();
            var code = (ILOpCode)op;
            if (code == ILOpCode.Stsfld)
                found.Add(FieldName(m, il.ReadInt32()));
            else if (code == ILOpCode.Ldsflda)
            {
                string field = FieldName(m, il.ReadInt32());
                if (!OnlyReads(m, il))
                    found.Add(field);
            }
            else if (code == ILOpCode.Switch)
            {
                int targets = (int)il.ReadUInt32();  // before Offset is read: see AddressTaken
                il.Offset += 4 * targets;
            }
            else
                il.Offset += code is ILOpCode.Ldarga_s or ILOpCode.Ldloca_s ? 1 : code is ILOpCode.Ldarga or ILOpCode.Ldloca ? 2 : OperandSize(code);
        }
        return found;
    }

    // Whether the instruction at il only reads through the address before it.
    static bool OnlyReads(Module m, BlobReader il)
    {
        if (il.RemainingBytes == 0)
            return false;
        var code = (ILOpCode)il.ReadByte();
        if (code is >= ILOpCode.Ldind_i1 and <= ILOpCode.Ldind_ref || code == ILOpCode.Ldobj)
            return true;
        if (code != ILOpCode.Call || il.RemainingBytes < 4)
            return false;
        var h = MetadataTokens.EntityHandle(il.ReadInt32());
        if (h.Kind == HandleKind.MethodSpecification)
            h = m.R.GetMethodSpecification((MethodSpecificationHandle)h).Method;
        (string type, string name) = h.Kind switch
        {
            HandleKind.MethodDefinition => (m.TypeName(m.R.GetMethodDefinition((MethodDefinitionHandle)h).GetDeclaringType()),
                m.R.GetString(m.R.GetMethodDefinition((MethodDefinitionHandle)h).Name)),
            HandleKind.MemberReference => (m.TypeName(m.R.GetMemberReference((MemberReferenceHandle)h).Parent),
                m.R.GetString(m.R.GetMemberReference((MemberReferenceHandle)h).Name)),
            _ => ("", ""),
        };
        return type == "System.Threading.Volatile" && name == "Read";
    }

    // "Type::field" for a field token, defined here or referenced.
    public static string FieldName(Module m, int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        if (h.Kind == HandleKind.FieldDefinition)
        {
            var fd = m.R.GetFieldDefinition((FieldDefinitionHandle)h);
            return m.TypeName(fd.GetDeclaringType()) + "::" + m.R.GetString(fd.Name);
        }
        if (h.Kind == HandleKind.MemberReference)
        {
            var mr = m.R.GetMemberReference((MemberReferenceHandle)h);
            return m.TypeName(mr.Parent) + "::" + m.R.GetString(mr.Name);
        }
        return "?";
    }

    // A static field no method stores to: its default value, zero. Its
    // address points into memory of its own, zero too.
    readonly Dictionary<(Module, int), int> _staticRegions = new();
    Slot StaticField(Module m, int token, out string name)
    {
        var h = MetadataTokens.EntityHandle(token);
        if (h.Kind != HandleKind.FieldDefinition)
            throw new Unsupported("a static field of another assembly");
        var fd = m.R.GetFieldDefinition((FieldDefinitionHandle)h);
        name = FieldName(m, token);
        // Its type's static constructor runs at the first read and could
        // throw; it isn't modeled (as in Run).
        var owner = m.R.GetTypeDefinition(fd.GetDeclaringType());
        if (owner.GetMethods().Any(c => m.R.GetString(m.R.GetMethodDefinition(c).Name) == ".cctor"))
            throw new Unsupported("the static constructor of " + m.TypeName(fd.GetDeclaringType()));
        if (world.StoredStatics.Contains(name))
            throw new Unsupported("static field " + name + ", which a method may set");
        // Data the binary carries (a table): not zero.
        if ((fd.Attributes & FieldAttributes.HasFieldRVA) != 0)
            throw new Unsupported("static field " + name + ", which has initial data");
        return SlotOf(fd.DecodeSignature(new TypeText(m), null));
    }

    // ---------------------------------------------------------- contracts

    const string ContractType = "System.Diagnostics.Contracts.Contract::";

    // Whether a method states a contract (calls Contract.Requires, Ensures
    // or EndContractBlock), and the IL offset just after the last such call:
    // its contract block ends there.
    readonly Dictionary<MethodRef, (bool Has, int BlockEnd)> _contracts = new();
    public (bool Has, int BlockEnd) Contracts(MethodRef method)
    {
        if (_contracts.TryGetValue(method, out var known))
            return known;
        var result = (false, 0);
        Module m = method.M;
        var md = m.R.GetMethodDefinition(method.H);
        if (md.RelativeVirtualAddress != 0)
        {
            var il = m.Pe.GetMethodBody(md.RelativeVirtualAddress).GetILReader();
            foreach (var (key, end) in Calls(m, il))
                if (key is not null && key.StartsWith(ContractType, StringComparison.Ordinal)
                    && Short(key)[ContractType.Length..] is "Requires" or "Ensures" or "EndContractBlock")
                    result = (true, end);
        }
        return _contracts[method] = result;
    }

    // The parts of a contract block a pass skips. The block runs once
    // before the body and once after it, and each part of it speaks of one
    // side: a Requires of the memory before (after the body it isn't asked
    // again: `D == 1` may divide by a D the body has since zeroed), an
    // Ensures of the memory after, but for its OldValue operands, which
    // speak of before. The pass before skips each Ensures but those operands
    // (and empties the stack at its end); the pass after skips each Requires,
    // and each operand with its OldValue call, which gives the kept value.
    readonly Dictionary<MethodRef, (List<(int From, int To, bool Clear)> Before, List<(int From, int To, int OldAt)> After, string Problem)> _contractParts = new();
    bool SkipContractPart(MethodRef method, Pass pass, State st)
    {
        var parts = ContractParts(method);
        if (parts.Problem is not null)
            throw new Unsupported(parts.Problem);
        if (!pass.After)
        {
            foreach (var (from, to, clear) in parts.Before)
                if (st.Pc == from)
                {
                    st.Pc = to;
                    if (clear)
                        st.Stack.Clear();
                    return true;
                }
            return false;
        }
        foreach (var (from, to, oldAt) in parts.After)
            if (st.Pc == from)
            {
                st.Pc = to;
                if (oldAt >= 0)
                    st.Stack.Add(pass.Old.TryGetValue(oldAt, out Val old) ? old
                        : throw new Unsupported("Contract.OldValue on a path the first pass didn't take"));
                return true;
            }
        return false;
    }

    (List<(int From, int To, bool Clear)> Before, List<(int From, int To, int OldAt)> After, string Problem) ContractParts(MethodRef method)
    {
        if (_contractParts.TryGetValue(method, out var known))
            return known;
        var before = new List<(int, int, bool)>();
        var after = new List<(int, int, int)>();
        string problem = null;
        Module m = method.M;
        var md = m.R.GetMethodDefinition(method.H);
        int blockEnd = Contracts(method).BlockEnd;
        // The block's instructions: where each starts, its stack effect, the
        // contract member it calls, the branch targets it has.
        var ins = new List<(int Start, int End, int Pops, int Pushes, string Contract, int[] Targets)>();
        var throws = new List<int>();
        if (md.RelativeVirtualAddress != 0)
        {
            var il = m.Pe.GetMethodBody(md.RelativeVirtualAddress).GetILReader();
            while (il.RemainingBytes > 0 && il.Offset < blockEnd)
            {
                int start = il.Offset;
                int op = il.ReadByte();
                if (op == 0xFE)
                    op = 0xFE00 | il.ReadByte();
                var code = (ILOpCode)op;
                int[] targets = [];
                string contract = null;
                var emit = EmitCodes[unchecked((short)op)];
                int pops = Count(emit.StackBehaviourPop.ToString(), "Pop"), pushes = Count(emit.StackBehaviourPush.ToString(), "Push");
                if (code is ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Newobj)
                {
                    var callee = world.Resolve(m, MetadataTokens.EntityHandle(il.ReadInt32()));
                    pops = callee.Sig.ParameterTypes.Length + (callee.HasThis && code != ILOpCode.Newobj ? 1 : 0);
                    pushes = code == ILOpCode.Newobj || callee.Sig.ReturnType != "Void" ? 1 : 0;
                    if (callee.Key.StartsWith(ContractType, StringComparison.Ordinal))
                        contract = Short(callee.Key)[ContractType.Length..];
                    // Prove.Assume is an Assume: on the way in only.
                    else if (callee.Key.StartsWith("Prove::Assume(", StringComparison.Ordinal))
                        contract = "Assume";
                    // A call as a statement (nothing returned, or the value
                    // dropped) is one; a call inside a contract's expression
                    // is taken as reading only, as contract expressions must.
                    else if (!callee.Key.StartsWith("System.Object::.ctor", StringComparison.Ordinal)
                             && !callee.Key.StartsWith("Prove::", StringComparison.Ordinal)
                             // new X(...) as a statement (the object dropped) is
                             // one too: its constructor may write elsewhere.
                             && (code == ILOpCode.Newobj ? NextIsPop(il)
                                 : callee.Sig.ReturnType == "Void" || NextIsPop(il)))
                        problem ??= $"a contract block with a statement that calls {Short(callee.Key)} (IL_{start:x4})";
                }
                else if (code == ILOpCode.Switch)
                {
                    int n = (int)il.ReadUInt32();
                    int baseAt = il.Offset + 4 * n;
                    targets = Enumerable.Range(0, n).Select(_ => baseAt + il.ReadInt32()).ToArray();
                }
                else if (code.IsBranch())
                {
                    int delta = code.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                    targets = [il.Offset + delta];
                }
                else
                    il.Offset += OperandSize(code);
                if (pops < 0 || pushes < 0)
                    problem ??= $"a contract block with {code}, whose stack effect isn't known";
                // A statement among the contract calls runs on one side of the
                // body only (or, skipped, on neither): one that writes memory
                // isn't modeled.
                if (code is ILOpCode.Stfld or ILOpCode.Stsfld or ILOpCode.Stobj or ILOpCode.Initobj or ILOpCode.Cpobj
                    or ILOpCode.Cpblk or ILOpCode.Initblk or ILOpCode.Starg or ILOpCode.Starg_s
                    or >= ILOpCode.Stind_ref and <= ILOpCode.Stind_r8 or ILOpCode.Stind_i
                    or >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_ref or ILOpCode.Stelem)
                    problem ??= $"a contract block with a statement that writes memory ({code} at IL_{start:x4})";
                // A throw, or a value dropped (`_ = 1 / D;`), beside an Ensures
                // is checked below.
                if (code is ILOpCode.Throw or ILOpCode.Rethrow or ILOpCode.Pop)
                    throws.Add(start);
                ins.Add((start, il.Offset, pops, pushes, contract, targets));
            }
        }
        // A local set in one part of the block and read outside it would be
        // read where that part didn't run.
        if (md.RelativeVirtualAddress != 0)
        {
            var reads = new List<(int At, int Local)>();
            var stores = new List<(int At, int Local)>();
            var il = m.Pe.GetMethodBody(md.RelativeVirtualAddress).GetILReader();
            while (il.RemainingBytes > 0)
            {
                int at = il.Offset;
                int op = il.ReadByte();
                if (op == 0xFE)
                    op = 0xFE00 | il.ReadByte();
                var code = (ILOpCode)op;
                int? local = code switch
                {
                    >= ILOpCode.Ldloc_0 and <= ILOpCode.Ldloc_3 => code - ILOpCode.Ldloc_0,
                    >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3 => code - ILOpCode.Stloc_0,
                    ILOpCode.Ldloc_s or ILOpCode.Ldloca_s or ILOpCode.Stloc_s => il.ReadByte(),
                    ILOpCode.Ldloc or ILOpCode.Ldloca or ILOpCode.Stloc => il.ReadUInt16(),
                    _ => null,
                };
                if (local is int l)
                    (code is >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3 or ILOpCode.Stloc_s or ILOpCode.Stloc ? stores : reads).Add((at, l));
                else if (code == ILOpCode.Switch)
                {
                    int count = (int)il.ReadUInt32();
                    int baseAt = il.Offset + 4 * count;
                    for (int k = 0; k < count; k++)
                        BackIntoBlock(at, baseAt + il.ReadInt32());
                }
                else if (code.IsBranch())
                {
                    int delta = code.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                    BackIntoBlock(at, il.Offset + delta);
                }
                else
                    il.Offset += OperandSize(code);
            }
            // The body jumping back into the block would run it again as if
            // on entry, its Requires assumed, not checked.
            void BackIntoBlock(int at, int target)
            {
                if (at >= blockEnd && target < blockEnd)
                    problem ??= $"a branch from the body back into the contract block (IL_{at:x4} to IL_{target:x4})";
            }
            // The parts: each statement, from the end of the one before.
            var bounds = new List<(int From, int To, string Contract)>();
            int at0 = 0;
            foreach (var x in ins)
                if (x.Contract is "Requires" or "Ensures" or "EndContractBlock" or "Assert" or "Assume")
                {
                    bounds.Add((at0, x.End, x.Contract));
                    at0 = x.End;
                }
            foreach (var (at, l) in stores.Where(st => st.At < blockEnd))
            {
                var part = bounds.FirstOrDefault(b => at >= b.From && at < b.To);
                if (reads.Any(rd => rd.Local == l && (rd.At < part.From || rd.At >= part.To)))
                    problem ??= $"a contract block that sets local {l} for code outside its statement (IL_{at:x4})";
                // An Ensures part runs after the body only: a local set in it
                // (`int before = a.Balance;` just before the Ensures, in IL
                // one part) would be set from the memory the body left, not
                // the memory it was meant to keep. Contract.OldValue keeps
                // that one.
                else if (part.Contract == "Ensures")
                    problem ??= $"a contract block that sets local {l} beside an Ensures, where it would be set after the body (IL_{at:x4}): use Contract.OldValue";
            }
        }
        // A branch from one statement of the block into another would be
        // cut when a pass skips one of them: the guard of an Ensures lost,
        // its check skipped.
        {
            var ends = ins.Where(x => x.Contract is "Requires" or "Ensures" or "EndContractBlock" or "Assert" or "Assume")
                .Select(x => x.End).ToList();
            int PartOf(int offset) => ends.Count(e => e <= offset);
            foreach (var x in ins)
                foreach (int t in x.Targets)
                    if (PartOf(t) != PartOf(x.Start))
                        problem ??= $"a contract block with a branch from one statement into another (IL_{x.Start:x4} to IL_{t:x4})";
            // A throw, or a value computed and dropped, beside an Ensures
            // would be skipped on entry, where it speaks (a division by a
            // zero D), and run after the body, where it doesn't.
            var kinds = ins.Where(x => x.Contract is "Requires" or "Ensures" or "EndContractBlock" or "Assert" or "Assume")
                .Select(x => x.Contract).ToList();
            foreach (int at in throws)
                if (PartOf(at) < kinds.Count && kinds[PartOf(at)] == "Ensures")
                    problem ??= $"a contract block with a throw or a dropped value beside an Ensures, run after the body only (IL_{at:x4})";
        }
        // Each statement of the block ends with a call to Contract: the
        // part since the one before is that call's argument.
        int from = 0;
        for (int k = 0; k < ins.Count; k++)
        {
            string c = ins[k].Contract;
            // Requires, Assume and Assert speak of the memory before the body,
            // and so does the if-throw before EndContractBlock (the old way
            // of writing a Requires).
            if (c is "Requires" or "Assume" or "Assert" or "EndContractBlock")
                after.Add((from, ins[k].End, -1));
            if (c is "Ensures")
            {
                // The operands of its OldValue calls, found by their stack
                // effect, back from each call: one value made.
                var operands = new List<(int From, int To, int CallEnd)>();
                for (int j = k - 1; j >= 0 && ins[j].Start >= from; j--)
                {
                    if (ins[j].Contract != "OldValue")
                        continue;
                    int need = 1, s = j - 1;
                    for (; s >= 0 && ins[s].Start >= from; s--)
                    {
                        need += ins[s].Pops - ins[s].Pushes;
                        if (need <= 0)
                            break;
                    }
                    int opFrom = s >= 0 ? ins[s].Start : 0, opTo = ins[j].Start;
                    // A branch into or inside it makes the reading back wrong.
                    if (need != 0 || ins.Any(x => (x.Start >= opFrom && x.Start < opTo && x.Targets.Length > 0)
                                                  || x.Targets.Any(t => t > opFrom && t <= opTo)))
                        problem ??= "a Contract.OldValue of an expression with branches";
                    operands.Add((opFrom, opTo, ins[j].End));
                }
                foreach (var o in operands)
                    after.Add((o.From, o.CallEnd, o.To));
                // The pass before: the statement but its operands (and their
                // OldValue calls, which keep the values).
                int at = from;
                foreach (var o in operands.OrderBy(o => o.From))
                {
                    if (o.From > at)
                        before.Add((at, o.From, false));
                    at = Math.Max(at, o.CallEnd);
                }
                before.Add((at, ins[k].End, true));
            }
            if (c is "Requires" or "Ensures" or "EndContractBlock" or "Assert" or "Assume")
                from = ins[k].End;
        }
        return _contractParts[method] = (before, after, problem);

        // A copy reads ahead: the reader itself stays where it is.
        static bool NextIsPop(BlobReader r) => r.RemainingBytes > 0 && r.ReadByte() == (byte)ILOpCode.Pop;

        static int Count(string behaviour, string word)
            => behaviour.StartsWith("Var", StringComparison.Ordinal) ? -1
               : behaviour.EndsWith('0') ? 0 : behaviour.Split('_').Length;
    }

    static readonly Dictionary<short, System.Reflection.Emit.OpCode> EmitCodes =
        typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(fi => (System.Reflection.Emit.OpCode)fi.GetValue(null)).ToDictionary(o => o.Value);

    // Each call and newobj in a method's IL: the callee's key (null for one
    // the check can't resolve, such as a name two assemblies define), the
    // offset after it.
    IEnumerable<(string Key, int End)> Calls(Module m, BlobReader il)
    {
        il.Offset = 0;
        while (il.RemainingBytes > 0)
        {
            int op = il.ReadByte();
            if (op == 0xFE)
                op = 0xFE00 | il.ReadByte();
            var code = (ILOpCode)op;
            if (code is ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Newobj)
            {
                var token = MetadataTokens.EntityHandle(il.ReadInt32());
                string key;
                try { key = world.Resolve(m, token).Key; }
                catch (Unsupported) { key = null; }
                yield return (key, il.Offset);
                continue;
            }
            if (code == ILOpCode.Switch)
            {
                int targets = (int)il.ReadUInt32();
                il.Offset += 4 * targets;
                continue;
            }
            il.Offset += OperandSize(code);
        }
    }

    // Could a call to this method change memory the caller can see (a
    // static, or bytes through a ref or span)? The IL of the method and of
    // everything it calls is read; anything not read (no IL, a virtual
    // call, a call too deep) counts as yes.
    readonly Dictionary<MethodRef, bool> _writes = new();
    bool WritesMemory(MethodRef method, int depth = 0)
    {
        if (_writes.TryGetValue(method, out bool known))
            return known;
        if (depth > MaxDepth)
            return true;
        // Reached again while working it out (recursion): say yes, and keep
        // no answer worked out from that guess.
        if (!_writing.Add(method))
            return true;
        Module m = method.M;
        var md = m.R.GetMethodDefinition(method.H);
        bool writes = md.RelativeVirtualAddress == 0;
        if (!writes)
        {
            var il = m.Pe.GetMethodBody(md.RelativeVirtualAddress).GetILReader();
            var landings = BranchTargets(il);
            int op = 0, before = 0, opAt = -1;
            while (!writes && il.RemainingBytes > 0)
            {
                // A record's == or != with null as one operand, on every way
                // there (no branch lands between): a null test. `x == null`
                // loads null last; `null == x` first, then a plain load.
                bool plainLoad = op is (>= (int)ILOpCode.Ldarg_0 and <= (int)ILOpCode.Ldloc_3) or (int)ILOpCode.Ldarg_s or (int)ILOpCode.Ldloc_s;
                bool afterNull = !landings.Contains(il.Offset)
                    && (op == (int)ILOpCode.Ldnull || before == (int)ILOpCode.Ldnull && plainLoad && !landings.Contains(opAt));
                before = op;
                opAt = il.Offset;
                op = il.ReadByte();
                if (op == 0xFE)
                    op = 0xFE00 | il.ReadByte();
                var code = (ILOpCode)op;
                switch (code)
                {
                    case ILOpCode.Stsfld or ILOpCode.Ldsflda or ILOpCode.Stobj or ILOpCode.Cpblk or ILOpCode.Initblk
                        or ILOpCode.Stind_i or ILOpCode.Stind_i1 or ILOpCode.Stind_i2 or ILOpCode.Stind_i4
                        or ILOpCode.Stind_i8 or ILOpCode.Stind_r4 or ILOpCode.Stind_r8 or ILOpCode.Stind_ref
                        or ILOpCode.Stelem or ILOpCode.Stelem_i or ILOpCode.Stelem_i1 or ILOpCode.Stelem_i2
                        or ILOpCode.Stelem_i4 or ILOpCode.Stelem_i8 or ILOpCode.Stelem_r4 or ILOpCode.Stelem_r8
                        or ILOpCode.Stelem_ref or ILOpCode.Stfld or ILOpCode.Calli
                        or ILOpCode.Initobj or ILOpCode.Cpobj:
                        writes = true;
                        continue;
                    case ILOpCode.Callvirt:
                    {
                        // C# calls every instance method with callvirt (for
                        // its null check): one no override can replace is
                        // followed like a call, one on a closed hierarchy by
                        // each override; another may run anything.
                        var callee = world.Resolve(m, MetadataTokens.EntityHandle(il.ReadInt32()));
                        writes = callee.Def is null
                            || Targets(callee) is not { } targets || targets.Any(t => WritesMemory(t, depth + 1));
                        continue;
                    }
                    case ILOpCode.Call or ILOpCode.Newobj:
                    {
                        // A constructor writes its new object, which is no
                        // one else's, and maybe statics: followed like a call.
                        var callee = world.Resolve(m, MetadataTokens.EntityHandle(il.ReadInt32()));
                        if (callee.Def is not null && RecordEquality(callee.Def) && (afterNull || !RecordFieldsWrite(callee.Def)))
                            continue;
                        if (callee.Key.StartsWith(ContractType, StringComparison.Ordinal)
                            || callee.Key.StartsWith("System.Diagnostics.Debug::", StringComparison.Ordinal)
                            || callee.Key.StartsWith("Prove::", StringComparison.Ordinal))
                            continue;
                        writes = callee.Def is null || WritesMemory(callee.Def, depth + 1);
                        continue;
                    }
                    case ILOpCode.Switch:
                    {
                        int targets = (int)il.ReadUInt32();
                        il.Offset += 4 * targets;
                        continue;
                    }
                }
                il.Offset += OperandSize(code);
            }
        }
        _writing.Remove(method);
        if (_writing.Count == 0 || writes)
            _writes[method] = writes;
        return writes;
    }
    readonly HashSet<MethodRef> _writing = new();

    // Memory after a call that may have written it: anything, but literals.
    int _havocs;
    ImmutableDictionary<int, string> Havoc(ImmutableDictionary<int, string> mem)
    {
        // Objects first met in a field too; and a field may now hold any
        // object made so far.
        _escapedAll = true;
        foreach (int region in mem.Keys.Union(_poolMem.Keys).ToList())
            if (!_constantMem.ContainsKey(region))
                mem = mem.SetItem(region, _s.FreshMem($"havoc{_havocs++}"));
        return mem;
    }

    // A value for Contract.Result<T>(), or null for a method that returns
    // nothing or something Result can't stand for.
    int _results;
    Val FreshResult(string type, Val[] passed = null)
    {
        if (type != "Void" && TrySlotOf(type) is { Kind: 'r', Type: not null } obj && !type.EndsWith('&') && obj.Type != "array")
        {
            // An object: any the caller can know of, or one it can't (one
            // not seen yet stands for it). Of those the caller made, the
            // ones passed in; one passed in may lead to any it made.
            var made = (passed ?? []).SelectMany(ObjectRegions).Where(k => _regions[k].IsObject && !_regions[k].PreExisting).ToList();
            if (made.Count > 0)
                made.AddRange(Enumerable.Range(0, _regions.Count).Where(k => _regions[k].IsObject && !_regions[k].PreExisting));
            Val id = _s.Fresh($"result{_results++}", 32);
            return ObjectFrom(id, type, id.Smt, made);
        }
        if (type == "Void" || TrySlotOf(type) is not { Kind: 's' } slot)
            return null;
        Val v = _s.Fresh($"result{_results++}", slot.Bits);
        if (Primitive(type) == "Boolean")
            _s.Defs.Append($"(assert (bvule {v.Smt} (_ bv1 8)))\n"); // 0 or 1, as bool inputs
        return _s.Resize(v, slot.StackWidth, slot.Signed);
    }

    // The methods whose contracts a proof took on trust (it called them).
    public readonly HashSet<MethodRef> Relies = new();

    // The text of a string literal the IL pushed (a contract's expression
    // or message), or null.
    readonly Dictionary<int, string> _texts = new();
    string TextOf(Val v) => v.Span is { } sp && _texts.TryGetValue(sp.Mem, out string t) ? t : null;

    // An Assume: taken as true. In a callee's contract block run at a call
    // site it is the caller's to show, as a Requires is: nothing runs it
    // there (Prove.Assume does nothing at run time), so the caller's path
    // mustn't narrow on it unasked.
    void AssumeIn(State st, Cond c, Frame f, string text)
    {
        if (f.Pass?.CallSite is string site && st.Path.K != false && c.K != true && _quiet == 0)
            _obligations.Add(new(st.Path, c, $"breaks the Assume of {Short(f.Method.Key)}" + (text.Length > 0 ? ": " + text : ""), site));
        else if (f.Pass is { CallSite: null, After: false })
            _ruledOut.Add(_s.And(st.Path, _s.Not(c)));
        st.Path = _s.And(st.Path, c);
    }

    // The old way of writing a Requires: `if (bad) throw ...;` before
    // Contract.EndContractBlock. In the method's own proof the throw's path
    // is one its Requires rules out; at a call site it is the caller's
    // failure, reported as any throw.
    bool OldStyleRequires(Frame f, int pc) => f.Pass is { CallSite: null, After: false } && pc < Contracts(f.Method).BlockEnd;

    bool ContractMember(string name, int count, State st, Frame f, int pc)
    {
        var stack = st.Stack;
        Val Pop() { Val v = stack[^1]; stack.RemoveAt(stack.Count - 1); return v; }
        switch (name)
        {
            case "Requires" or "Assert" or "Assume":
            {
                // (condition, message, expression, member, file, line) here,
                // filled in by the compiler; (condition[, message]) on .NET.
                var a = new Val[count];
                for (int i = count - 1; i >= 0; i--) a[i] = Pop();
                string message = count > 1 ? TextOf(a[1]) : null, expression = count > 2 ? TextOf(a[2]) : null;
                Cond c = _s.NonZero(a[0]);
                string text = string.Join(": ", new[] { expression, message }.Where(x => x is not null));
                Pass pass = f.Pass;
                if (name == "Assert")
                    Oblige(st, c, "fails a Contract.Assert" + (text.Length > 0 ? ": " + text : ""), f.Method, pc);
                else if (name == "Assume")
                    AssumeIn(st, c, f, text);
                else if (pass is null)
                    throw new Unsupported("Contract.Requires in " + Short(f.Method.Key) + " outside its contract block");
                else if (pass.After)
                    ;  // met before the body
                else if (pass.CallSite is not null)
                {
                    // Checked where it is called, against what the caller knows.
                    if (st.Path.K != false && c.K != true)
                        if (_quiet == 0)  // not inside a callee's own Ensures, whose proof asks it
                            _obligations.Add(new(st.Path, c, $"breaks the Requires of {Short(f.Method.Key)}" + (text.Length > 0 ? ": " + text : ""), pass.CallSite));
                    // Reported once: the Requires after it may rely on it,
                    // as the callee's own proof does.
                    st.Path = _s.And(st.Path, c);
                }
                else
                {
                    _ruledOut.Add(_s.And(st.Path, _s.Not(c)));
                    st.Path = _s.And(st.Path, c);  // the method's own Requires
                }
                return true;
            }
            case "Ensures":
            {
                string message = count > 1 ? TextOf(Pop()) : null;
                Cond c = _s.NonZero(Pop());
                Pass pass = f.Pass ?? throw new Unsupported("Contract.Ensures in " + Short(f.Method.Key) + " outside its contract block");
                if (!pass.After)
                    return true;  // holds after the body
                if (pass.CallSite is not null)
                    st.Path = _s.And(st.Path, c);  // the caller may rely on it
                else if (st.Path.K != false && c.K != true)
                    _obligations.Add(new(st.Path, c, $"breaks its Ensures{(message is null ? "" : ": " + message)} (IL_{pc:x4})", pass.Where));
                return true;
            }
            case "Result":
                stack.Add(f.Pass?.Result ?? throw new Unsupported("Contract.Result of " + Short(f.Method.Key) + ", of a type it can't stand for"));
                return true;
            case "OldValue":
            {
                Pass pass = f.Pass ?? throw new Unsupported("Contract.OldValue outside a contract block");
                if (!pass.After)
                    pass.Old[pc] = stack[^1];
                else if (pass.Old.TryGetValue(pc, out Val old))
                {
                    stack.RemoveAt(stack.Count - 1);
                    stack.Add(old);
                }
                else
                    throw new Unsupported("Contract.OldValue on a path the first pass didn't take");
                return true;
            }
            case "EndContractBlock":
                return true;
        }
        throw new Unsupported("Contract." + name);
    }

    // The arguments and locals a ldarga or ldloca names.
    static List<(bool IsArg, int Index)> AddressTaken(BlobReader il)
    {
        var found = new List<(bool, int)>();
        il.Offset = 0;
        while (il.RemainingBytes > 0)
        {
            int op = il.ReadByte();
            if (op == 0xFE)
                op = 0xFE00 | il.ReadByte();
            var code = (ILOpCode)op;
            switch (code)
            {
                case ILOpCode.Ldarga_s: found.Add((true, il.ReadByte())); continue;
                case ILOpCode.Ldloca_s: found.Add((false, il.ReadByte())); continue;
                case ILOpCode.Ldarga: found.Add((true, il.ReadUInt16())); continue;
                case ILOpCode.Ldloca: found.Add((false, il.ReadUInt16())); continue;
                case ILOpCode.Switch:
                {
                    // Count first: `Offset += 4 * ReadUInt32()` would read Offset before the read moves it.
                    int targets = (int)il.ReadUInt32();
                    il.Offset += 4 * targets;
                    continue;
                }
            }
            il.Offset += OperandSize(code);
        }
        return found;
    }

    // The offsets branches and switches jump to.
    static HashSet<int> BranchTargets(BlobReader il)
    {
        var targets = new HashSet<int>();
        while (il.RemainingBytes > 0)
        {
            int op = il.ReadByte();
            if (op == 0xFE)
                op = 0xFE00 | il.ReadByte();
            var code = (ILOpCode)op;
            if (code == ILOpCode.Switch)
            {
                int n = (int)il.ReadUInt32();
                int end = il.Offset + 4 * n;
                for (int i = 0; i < n; i++)
                    targets.Add(end + il.ReadInt32());
            }
            else if (code.IsBranch())
            {
                int d = code.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                targets.Add(il.Offset + d);
            }
            else
                il.Offset += OperandSize(code);
        }
        return targets;
    }

    static int OperandSize(ILOpCode code)
    {
        if (code.IsBranch())
            return code.GetBranchOperandSize();
        return code switch
        {
            ILOpCode.Ldarg_s or ILOpCode.Starg_s or ILOpCode.Ldloc_s or ILOpCode.Stloc_s or ILOpCode.Ldc_i4_s
                or ILOpCode.Ldarga_s or ILOpCode.Ldloca_s or ILOpCode.Unaligned => 1,
            ILOpCode.Ldarg or ILOpCode.Starg or ILOpCode.Ldloc or ILOpCode.Stloc or ILOpCode.Ldarga or ILOpCode.Ldloca => 2,
            ILOpCode.Ldc_i8 or ILOpCode.Ldc_r8 => 8,
            ILOpCode.Ldc_i4 or ILOpCode.Ldc_r4 or ILOpCode.Jmp or ILOpCode.Call or ILOpCode.Calli or ILOpCode.Callvirt
                or ILOpCode.Cpobj or ILOpCode.Ldobj or ILOpCode.Ldstr or ILOpCode.Newobj or ILOpCode.Castclass
                or ILOpCode.Isinst or ILOpCode.Unbox or ILOpCode.Ldfld or ILOpCode.Ldflda or ILOpCode.Stfld
                or ILOpCode.Ldsfld or ILOpCode.Ldsflda or ILOpCode.Stsfld or ILOpCode.Stobj or ILOpCode.Box
                or ILOpCode.Newarr or ILOpCode.Ldelema or ILOpCode.Ldelem or ILOpCode.Stelem or ILOpCode.Unbox_any
                or ILOpCode.Refanyval or ILOpCode.Mkrefany or ILOpCode.Ldtoken or ILOpCode.Ldftn
                or ILOpCode.Ldvirtftn or ILOpCode.Initobj or ILOpCode.Constrained or ILOpCode.Sizeof => 4,
            _ => 0,
        };
    }

    // !!0 in a generic method's types, by its type arguments.
    static string Subst(string type, string[] typeArgs)
        => typeArgs.Length == 0 || !type.Contains("!!") ? type
            : System.Text.RegularExpressions.Regex.Replace(type, @"!!(\d+)", mm => typeArgs[int.Parse(mm.Groups[1].Value)]);

    State Merge(List<State> states)
    {
        if (states.Count == 1)
            return states[0];
        State r = states[0].Fork(states[0].Pc, states[0].Path);
        for (int i = 1; i < states.Count; i++)
        {
            State o = states[i];
            if (o.Stack.Count != r.Stack.Count)
                throw new Unsupported("stacks of different heights meet");
            Cond c = o.Path;
            for (int j = 0; j < r.Args.Length; j++) r.Args[j] = _s.Ite(c, o.Args[j], r.Args[j]);
            for (int j = 0; j < r.Locals.Length; j++) r.Locals[j] = _s.Ite(c, o.Locals[j], r.Locals[j]);
            for (int j = 0; j < r.Stack.Count; j++) r.Stack[j] = MergeVal(c, o.Stack[j], r.Stack[j]);
            r.Mem = MergeMem(c, o.Mem, r.Mem);
            r.Path = _s.Or(r.Path, o.Path);
        }
        return r;
    }

    ImmutableDictionary<int, string> MergeMem(Cond c, ImmutableDictionary<int, string> a, ImmutableDictionary<int, string> b)
    {
        // A region only one side has written still has its first contents on
        // the other: a literal's characters, a static field's zero. (A
        // callee's own local, gone with it, can take zero: nothing reads it.)
        var r = b;
        foreach (int region in a.Keys.Union(b.Keys))
        {
            string fa = a.TryGetValue(region, out string x) ? x : Initial(region);
            string fb = b.TryGetValue(region, out string y) ? y : Initial(region);
            if (fa != fb)
                r = r.SetItem(region, c.K is bool k ? (k ? fa : fb) : _s.MemFn($"(ite {c.Smt} ({fa} a) ({fb} a))"));
            else
                r = r.SetItem(region, fa);
        }
        return r;
    }

    // ------------------------------------------------------------ memory

    // Is [offset, offset + bytes) inside the region?
    Cond InBounds(RefV at, int bytes)
    {
        Val size = _regions[at.Mem].Size;
        Val n = Smt.Const((ulong)bytes, 64);
        return _s.And(_s.Compare("bvule", n, size), _s.Compare("bvule", at.Offset, _s.Binary("bvsub", size, n)));
    }

    Val LoadMem(ImmutableDictionary<int, string> mem, RefV at, int bytes)
    {
        string fn = mem.TryGetValue(at.Mem, out string m) ? m : Initial(at.Mem);
        var parts = Enumerable.Range(0, bytes).Reverse()
            .Select(i => $"({fn} {_s.Binary("bvadd", at.Offset, Smt.Const((ulong)i, 64)).Smt})").ToList();
        return _s.Name(parts.Count == 1 ? parts[0] : $"(concat {string.Join(" ", parts)})", 8 * bytes);
    }

    ImmutableDictionary<int, string> StoreMem(ImmutableDictionary<int, string> mem, int region, Val offset, Val v, int bytes)
    {
        string prev = mem.TryGetValue(region, out string m) ? m : Initial(region);
        string body = $"({prev} a)";
        Val bits = _s.Resize(v, Math.Max(v.Width, 8 * bytes), false);
        for (int i = 0; i < bytes; i++)
        {
            Val b = _s.Name($"((_ extract {8 * i + 7} {8 * i}) {bits.Smt})", 8);
            body = $"(ite (= a {_s.Binary("bvadd", offset, Smt.Const((ulong)i, 64)).Smt}) {b.Smt} {body})";
        }
        return mem.SetItem(region, _s.MemFn(body));
    }

    // A load through a ref, checked; the value as the slot keeps it.
    // Into an object's or struct's fields a raw access must be one field, or
    // a whole struct read or written as that struct (ldobj, stobj, initobj
    // of its type): their layout here has no padding, so bytes across fields
    // aren't the target's. `type` is the access's struct, null for a number.
    void OneField(RefV at, int bytes, string type)
    {
        // A struct out of raw memory: read with the layout here, which no
        // target has.
        if (type is not null && !_regions[at.Mem].Logical)
            throw new Unsupported($"a {type} in raw memory, laid out here as no target does");
        Layout l = _regions[at.Mem].Fields;
        if (l is null)
            return;
        if (at.Offset.K is not ulong off || !FieldAt(l, off, bytes, type))
            throw new Unsupported("a raw access into an object's or struct's fields that isn't one field");
    }

    bool FieldAt(Layout l, ulong off, int bytes, string type)
    {
        if (off == 0 && l.IsValueType && type == l.Type)
            return true;
        foreach (var fl in l.Fields)
        {
            int size = fl.Slot.Bits / 8;
            if (IsStruct(fl.Slot))
            {
                if (off >= (ulong)fl.Offset && off < (ulong)(fl.Offset + size))
                    return FieldAt(LayoutOf(fl.Slot.Type), off - (ulong)fl.Offset, bytes, type);
            }
            else if ((ulong)fl.Offset == off && size == bytes && type is null)
                return true;
        }
        return false;
    }

    // Does this layout hold a struct of that type, at any depth?
    bool Holds(Layout l, string type) =>
        l.Fields.Any(fl => IsStruct(fl.Slot) && (fl.Slot.Type == type || Holds(LayoutOf(fl.Slot.Type), type)));

    string StructOf(Slot slot) => IsStruct(slot) ? slot.Type : null;

    Val Load(State st, RefV at, Slot slot, Frame f, int pc)
    {
        int bytes = slot.Bits / 8;
        if (slot.Kind != 's' || bytes <= 0)
            throw new Unsupported("reading something not a number through a ref");
        OneField(at, bytes, StructOf(slot));
        Oblige(st, InBounds(at, bytes), "reads outside its memory", f.Method, pc);
        Val raw = LoadMem(st.Mem, at, bytes);
        return _s.Resize(raw, slot.StackWidth, slot.Signed);
    }

    // `type` is the slot written as, when it says more than its size.
    void Store(State st, RefV at, Val v, int bytes, Frame f, int pc, Slot type = null)
    {
        if (bytes <= 0 || v.Span is not null || v.Ref is not null)
            throw new Unsupported("writing something not a number through a ref");
        OneField(at, bytes, type is null ? null : StructOf(type));
        Oblige(st, InBounds(at, bytes), "writes outside its memory", f.Method, pc);
        st.Mem = StoreMem(st.Mem, at.Mem, at.Offset, v, bytes);
    }

    // Is the path still possible? Asked of Z3 while a loop unrolls.
    bool Feasible(Cond path)
    {
        if (path.K is bool k)
            return k;
        // A minute at most: no answer only keeps the path.
        int seconds = Math.Min(60, int.TryParse(Environment.GetEnvironmentVariable("PROVE_TIMEOUT"), out int t) ? t : 60);
        string tmp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".smt2");
        try
        {
            File.WriteAllText(tmp, $"(set-option :timeout {seconds * 1000})\n{_s.Defs}(assert {path.Smt})\n(check-sat-using (then simplify ackermannize_bv bit-blast sat))\n");
            var psi = new ProcessStartInfo(_z3, [tmp]) { RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!;
            var errors = p.StandardError.ReadToEndAsync();
            string answer = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            _ = errors.Result;
            return answer != "unsat";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            // No answer: the path stays, and the loop limit still ends it.
            return true;
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    Val MergeVal(Cond c, Val a, Val b)
    {
        Val v = _s.Ite(c, a, b);
        if (a.Bool is not null && b.Bool is not null && v != a && v != b)
            v = v with { Bool = _s.NonZero(v with { Bool = null }) };
        return v;
    }

    // A local of a type the check can't model fails only when it is used.
    static bool IsValueType(Module m, TypeDefinition td)
        => !td.BaseType.IsNil && m.TypeName(td.BaseType) is "System.ValueType" or "System.Enum";

    Slot TrySlotOf(string type)
    {
        try { return SlotOf(type); } catch (Unsupported) { return null; }
    }

    // The fields of a struct or class the assemblies define, laid out one
    // after another (a base class's first), without padding: only the
    // prover reads this layout, through ldfld, stfld and ldflda. Fields
    // hold numbers, bools, chars, enums and structs of those.
    readonly Dictionary<string, Layout> _layouts = new();
    Layout LayoutOf(string type)
    {
        if (_layouts.TryGetValue(type, out Layout known))
            return known ?? throw new Unsupported("a struct that holds itself: " + type);
        if (!world.Types.TryGetValue(type, out var def))
            throw new Unsupported("a value of type " + type);
        if (def is not var (m, h))
            throw new Unsupported("type " + type + ", which two assemblies define");
        var td = m.R.GetTypeDefinition(h);
        if (td.GetGenericParameters().Count > 0)
            throw new Unsupported("generic type " + type);
        if ((td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
            throw new Unsupported("explicit layout of " + type);
        string baseType = td.BaseType.IsNil ? null : m.TypeName(td.BaseType);
        bool isValue = baseType == "System.ValueType";
        _layouts[type] = null;
        try { return _layouts[type] = Lay(m, td, type, baseType, isValue); }
        catch (Unsupported) { _layouts.Remove(type); throw; }
    }

    Layout Lay(Module m, TypeDefinition td, string type, string baseType, bool isValue)
    {
        var fields = new List<(string, int, Slot)>();
        int size = 0;
        if (!isValue && baseType is not null and not "System.Object")
        {
            Layout b = LayoutOf(baseType);
            fields.AddRange(b.Fields);
            size = b.Size;
        }
        foreach (var fh in td.GetFields())
        {
            var fd = m.R.GetFieldDefinition(fh);
            if ((fd.Attributes & FieldAttributes.Static) != 0)
                continue;
            string ft = fd.DecodeSignature(new TypeText(m), null);
            Slot slot = SlotOf(ft);
            // A class's field holding an object: its id, 32 bits.
            if (slot.Kind == 'r' && slot.Type is not null && !ft.EndsWith('&') && !isValue)
                slot = new Slot(0, 32, false, 'o') { Type = slot.Type };
            if (slot.Kind is not ('s' or 'o'))
                throw new Unsupported($"field {m.R.GetString(fd.Name)} of {type}, of type {ft}");
            fields.Add((m.R.GetString(fd.Name), size, slot));
            size += slot.Bits / 8;
        }
        return new(type, Math.Max(size, isValue ? 1 : 0), isValue, fields);
    }

    // An input that may be null: when it is, in_<name>_null.
    readonly List<string> _nullInputs = new();
    Cond NullInput(string name)
    {
        _nullInputs.Add(name);
        return _s.FreshBool(name + "_null");
    }

    // Which inputs this run makes one (AliasCase of the ways they can be):
    // for each input its block, -1 for one that can't be another; inputs of
    // a block are one object, one array, or spans over one memory.
    public int AliasCase;
    public int AliasCases { get; private set; } = 1;
    public string AliasNote => _aliases.Count == 0 ? null : string.Join(", ", _aliases);
    readonly List<string> _aliases = new();

    int[] AliasBlocks(Module m, MethodDefinitionHandle h, MethodRef self, Slot[] slots)
    {
        int n = slots.Length;
        var none = Enumerable.Repeat(-1, n).ToArray();
        // Objects of class types, and spans and arrays. Spans and arrays that
        // are only read may be taken as separate: every value one memory
        // could give, two give too. ([SeparateInputs]: the spec's API
        // requires them separate.)
        bool spans = WritesMemory(self) && !m.HasAttribute(h, "SeparateInputsAttribute");
        // A class constructor's object is new: none of its arguments.
        var md = m.R.GetMethodDefinition(h);
        bool newThis = !md.Attributes.HasFlag(MethodAttributes.Static) && m.R.GetString(md.Name) == ".ctor";
        var candidates = Enumerable.Range(0, n).Where(i => !(newThis && i == 0) && (
            slots[i].Kind == 'r' && slots[i].Type is not null && !LayoutOf(slots[i].Type).IsValueType
            || slots[i].Kind == 'S' && spans)).ToList();
        bool CanBeOne(int a, int b)
        {
            Slot x = slots[a], y = slots[b];
            if (x.Kind != y.Kind)
                return false;
            if (x.Kind == 'S')
                // Arrays are one only as the runtime lets one array be seen
                // as the other: the same element type, or integers of one
                // size (int[] and uint[], an enum's and its underlying type's);
                // not bool[] and byte[]. A span can be over anything.
                return x.Type != "array" || y.Type != "array" || ArrayElem(x.Elem) == ArrayElem(y.Elem);
            return x.Type == y.Type || Related(x.Type, y.Type) || Related(y.Type, x.Type);
        }
        // Every way to split the candidates into blocks of inputs that can
        // be one (restricted growth strings), in a fixed order: case 0 is
        // all separate.
        var cases = new List<int[]>();
        var assign = new int[candidates.Count];
        void Split(int k, int blocks)
        {
            if (cases.Count > 64)
                throw new Unsupported("inputs that can be one another in more than 64 ways");
            if (k == candidates.Count)
            {
                var c = (int[])none.Clone();
                for (int t = 0; t < k; t++)
                    c[candidates[t]] = assign[t];
                cases.Add(c);
                return;
            }
            for (int b = 0; b <= blocks; b++)
            {
                bool fits = true;
                for (int t = 0; t < k && fits; t++)
                    if (assign[t] == b && !CanBeOne(candidates[t], candidates[k]))
                        fits = false;
                if (!fits)
                    continue;
                assign[k] = b;
                Split(k + 1, Math.Max(blocks, b + 1));
            }
        }
        Split(0, 0);
        AliasCases = cases.Count;
        return cases[AliasCase];
    }

    // An array element type as the runtime matches arrays: signed and
    // unsigned integers of one size alike, an enum as its underlying type.
    string ArrayElem(string elem)
    {
        if (world.Enums.TryGetValue(elem, out string underlying))
            elem = Primitive(underlying);
        return elem switch { "SByte" => "Byte", "Int16" => "UInt16", "Int32" => "UInt32", "Int64" => "UInt64", "IntPtr" => "UIntPtr", _ => elem };
    }

    // Can a value of type `type` be one of type `of`: the same class, a
    // class derived from it, object, or an interface that a class of the
    // other type implements or could (a type not read: yes).
    bool Related(string type, string of)
    {
        if (of == "System.Object" || !world.Types.TryGetValue(of, out var od) || od is not var (om, oh))
            return true;
        bool ofInterface = (om.R.GetTypeDefinition(oh).Attributes & TypeAttributes.Interface) != 0;
        if (!world.Types.TryGetValue(type, out var td0) || td0 is not var (tm0, th0))
            return true;
        bool typeInterface = (tm0.R.GetTypeDefinition(th0).Attributes & TypeAttributes.Interface) != 0;
        if (ofInterface && typeInterface)
            return true;  // a class can implement both
        // An interface and a class: the class (or one derived from it, if
        // it isn't sealed) implements it.
        if (ofInterface)
            return !IsSealed(type) || Implements(type, of);
        if (typeInterface)
            return !IsSealed(of) || Implements(of, type);
        // Two classes: one derived from the other, either way.
        return Derives(type, of) || Derives(of, type);
    }

    // Is `type` the class `of` or derived from it (a base not read: maybe)?
    bool Derives(string type, string of)
    {
        for (string t = type; t is not null;)
        {
            if (t == of)
                return true;
            if (!world.Types.TryGetValue(t, out var d) || d is not var (dm, dh))
                return true;
            var bt = dm.R.GetTypeDefinition(dh).BaseType;
            t = bt.IsNil ? null : dm.TypeName(bt);
        }
        return false;
    }

    bool IsSealed(string type)
        => world.Types.TryGetValue(type, out var d) && d is var (dm, dh)
           && (dm.R.GetTypeDefinition(dh).Attributes & TypeAttributes.Sealed) != 0;

    // Does this class (or a base) implement the interface, directly or
    // through another interface? A type not read: yes.
    bool Implements(string type, string iface, int depth = 0)
    {
        if (depth > 32)
            return true;
        for (string t = type; t is not null;)
        {
            if (t == iface)
                return true;
            if (!world.Types.TryGetValue(t, out var d) || d is not var (dm, dh))
                return true;
            var td = dm.R.GetTypeDefinition(dh);
            foreach (var ih in td.GetInterfaceImplementations())
            {
                string name = dm.TypeName(dm.R.GetInterfaceImplementation(ih).Interface);
                if (name == iface || name.Contains('<') || Implements(name, iface, depth + 1))
                    return true;
            }
            t = td.BaseType.IsNil ? null : dm.TypeName(td.BaseType);
        }
        return false;
    }

    // A struct (not a number, bool or enum): its bytes are laid out by
    // LayoutOf, with no padding.
    bool IsStruct(Slot slot) => slot.Kind == 's' && slot.Type is not null && slot.Type != "Boolean" && !world.Enums.ContainsKey(slot.Type);

    // F# code can't make null of a type F# defined (a record, union or
    // class) unless it is marked [<AllowNullLiteral>]; arrays and types from
    // C# it can.
    bool NeverNullInFSharp(Module m, string type)
        => m.IsFSharp && world.Types.TryGetValue(type, out var def) && def is var (dm, dh) && dm.IsFSharp
           && !dm.Has(dm.R.GetTypeDefinition(dh).GetCustomAttributes(), "AllowNullLiteralAttribute")
           // A union with UseNullAsTrueValue (Option-like) is null for a case.
           && !dm.Has(dm.R.GetTypeDefinition(dh).GetCustomAttributes(), "CompilationRepresentationAttribute");

    // The field a ldfld, stfld or ldflda names: its layout and place.
    (Layout Of, int Offset, Slot Slot) Field(Module m, int token)
    {
        string full = FieldName(m, token);
        int at = full.LastIndexOf("::", StringComparison.Ordinal);
        Layout l = LayoutOf(full[..at]);
        string name = full[(at + 2)..];
        // The class's own fields come after its bases': searched first, so
        // a field that hides a base's of the same name is its own.
        for (int i = l.Fields.Count - 1; i >= 0; i--)
            if (l.Fields[i].Name == name)
                return (l, l.Fields[i].Offset, l.Fields[i].Slot);
        throw new Unsupported("field " + full);
    }

    Slot SlotOf(string type)
    {
        if (type.EndsWith('&'))
            return new(0, 0, false, 'r');
        if (type is "String" or "System.String")
            return new(0, 0, false, 't', 2);
        // A one-dimensional array of numbers: kept as a span is (an input
        // may be null: its Val carries that).
        if (type.EndsWith("[]", StringComparison.Ordinal) && !type.EndsWith("[][]", StringComparison.Ordinal))
            return new Slot(0, 0, false, 'S', SizeOf(type[..^2])) { Type = "array", Elem = Primitive(type[..^2]) };
        if (type.StartsWith("System.Span`1<", StringComparison.Ordinal) || type.StartsWith("System.ReadOnlySpan`1<", StringComparison.Ordinal))
            return new(0, 0, false, 'S', SizeOf(type[(type.IndexOf('<') + 1)..^1]));
        if (world.Enums.TryGetValue(type, out string underlying))
            return ScalarSlot(Primitive(underlying)) with { Type = type };
        string p = Primitive(type);
        if (p == "Boolean")
            return ScalarSlot(p) with { Type = "Boolean" };
        if (p is "Boolean" or "Byte" or "SByte" or "Char" or "UInt16" or "Int16" or "Int32" or "UInt32" or "Int64"
            or "UInt64" or "IntPtr" or "UIntPtr" || p.EndsWith('*'))
            return ScalarSlot(p);
        // A class: a ref to its object (not laid out here: a class may hold
        // a reference to its own type). A struct: its bytes as one number.
        if (world.Types.TryGetValue(type, out var td) && td is var (tm, th) && !IsValueType(tm, tm.R.GetTypeDefinition(th)))
            return new Slot(0, 0, false, 'r') { Type = type };
        Layout l = LayoutOf(type);
        return l.IsValueType ? new Slot(8 * l.Size, 8 * l.Size, false) { Type = type } : new Slot(0, 0, false, 'r') { Type = type };
    }

    // "System.Int32" (a type token) and "Int32" (a signature) alike.
    static string Primitive(string type)
        => type.StartsWith("System.", StringComparison.Ordinal) && type.IndexOf('.', 7) < 0 && type.IndexOf('`') < 0 ? type[7..] : type;

    int SizeOf(string type) => Primitive(type) switch
    {
        "Boolean" or "Byte" or "SByte" => 1,
        "Char" or "Int16" or "UInt16" => 2,
        "Int32" or "UInt32" or "Single" => 4,
        "Int64" or "UInt64" or "Double" => 8,
        "IntPtr" or "UIntPtr" => nativeWidth / 8,
        var t when t.EndsWith('*') => nativeWidth / 8,
        // Not a struct: its layout here has no padding, so its size isn't
        // the CLR's (an (int, bool) is 8 bytes there, 5 here).
        var t => throw new Unsupported("the size of " + t),
    };

    Slot ScalarSlot(string type) => type switch
    {
        "Boolean" => new(32, 8, false),   // 1 byte in memory, 32 bits on the stack
        "Byte" => new(32, 8, false),
        "SByte" => new(32, 8, true),
        "Char" or "UInt16" => new(32, 16, false),
        "Int16" => new(32, 16, true),
        "Int32" => new(32, 32, true),
        "UInt32" => new(32, 32, false),
        "Int64" => new(64, 64, true),
        "UInt64" => new(64, 64, false),
        "IntPtr" => new(nativeWidth, nativeWidth, true),
        "UIntPtr" => new(nativeWidth, nativeWidth, false),
        _ when type.EndsWith('*') => new(nativeWidth, nativeWidth, false),
        _ => throw new Unsupported("a value of type " + type),
    };

    // A ref's byte offset after arithmetic: addresses are native-width, so on
    // a 32-bit target it wraps at 2^32, as the pointer would.
    Val Wrap(Val offset) => nativeWidth >= 64 ? offset : _s.Resize(_s.Resize(offset, nativeWidth, false), 64, false);

    string Where(MethodRef m, int pc) => $"{Short(m.Key)} IL_{pc:x4}";

    static string Short(string key) => key.IndexOf('(') is >= 0 and int i ? key[..i] : key;

    int _quiet;
    void Oblige(State st, Cond prop, string what, MethodRef m, int pc)
    {
        if (prop.K == true || st.Path.K == false || _quiet > 0)
            return;
        _obligations.Add(new(st.Path, prop, what, Where(m, pc)));
    }

    // Two operands of one width: IL lets int32 meet a native int.
    (Val, Val) Same(Val a, Val b)
    {
        if (a.Width == b.Width) return (a, b);
        int w = Math.Max(a.Width, b.Width);
        return (_s.Resize(a, w, true), _s.Resize(b, w, true));
    }

    void Step(Module m, Frame f, State st, Action<State> add, List<Return> rets)
    {
        MethodRef method = f.Method;
        Slot[] argSlots = f.ArgSlots, locals = f.LocalSlots;
        int pc = st.Pc;
        var r = f.Il;
        r.Offset = pc;
        int op = r.ReadByte();
        if (op == 0xFE)
            op = 0xFE00 | r.ReadByte();
        var code = (ILOpCode)op;
        var stack = st.Stack;
        Val Pop() { Val v = stack[^1]; stack.RemoveAt(stack.Count - 1); return v; }
        void Push(Val v) => stack.Add(v);
        void Next() { st.Pc = r.Offset; add(st); }

        // An instruction that needs to know which object a reference is
        // (its field, its type, the override it calls): with one that is one
        // of several, the path splits first, one per object, and each runs it.
        int needs = code switch
        {
            ILOpCode.Ldfld or ILOpCode.Ldflda or ILOpCode.Isinst or ILOpCode.Castclass or ILOpCode.Unbox_any or ILOpCode.Ldvirtftn => 0,
            ILOpCode.Stfld => 1,
            ILOpCode.Callvirt => CallvirtThis(),
            _ => -1,
        };
        int CallvirtThis()
        {
            var peek = r;
            var c = world.Resolve(m, MetadataTokens.EntityHandle(peek.ReadInt32()));
            return c.HasThis ? c.Sig.ParameterTypes.Length : -1;
        }
        if (needs >= 0 && needs < stack.Count && stack[^(needs + 1)] is { Obj: not null, Ref: null } one)
        {
            Split(st, one, add, method, pc);
            return;
        }
        st.Resolved = false;

        void Branch(Cond c, int target)
        {
            int fall = r.Offset;
            if (c.K == true) { st.Pc = target; add(st); return; }
            if (c.K == false) { st.Pc = fall; add(st); return; }
            add(st.Fork(target, _s.And(st.Path, c)));
            st.Pc = fall;
            st.Path = _s.And(st.Path, _s.Not(c));
            add(st);
        }

        int Target(bool shortForm) => shortForm ? r.ReadSByte() + r.Offset : r.ReadInt32() + r.Offset;

        Val Arith(string op, bool checkDiv, bool signed)
        {
            Val b = Pop(), a = Pop();
            if (a.Ref is not null || b.Ref is not null)
            {
                if (_regions[(a.Ref ?? b.Ref).Mem].Logical || b.Ref is not null && _regions[b.Ref.Mem].Logical)
                    throw new Unsupported("arithmetic on a ref into an object's or struct's fields, laid out here as no target does");
                if (op == "bvadd" && a.Ref is not null && b.Width > 0)
                    return new("ref", 0, null, Ref: new(a.Ref.Mem, Wrap(_s.Binary("bvadd", a.Ref.Offset, _s.Resize(b, 64, true)))));
                if (op == "bvadd" && b.Ref is not null && a.Width > 0)
                    return new("ref", 0, null, Ref: new(b.Ref.Mem, Wrap(_s.Binary("bvadd", b.Ref.Offset, _s.Resize(a, 64, true)))));
                if (op == "bvsub" && a.Ref is not null && b.Width > 0)
                    return new("ref", 0, null, Ref: new(a.Ref.Mem, Wrap(_s.Binary("bvsub", a.Ref.Offset, _s.Resize(b, 64, true)))));
                if (op == "bvsub" && a.Ref is not null && b.Ref is not null && a.Ref.Mem == b.Ref.Mem)
                    return _s.Resize(_s.Binary("bvsub", a.Ref.Offset, b.Ref.Offset), nativeWidth, true);
                throw new Unsupported("arithmetic on refs of " + op);
            }
            (a, b) = Same(a, b);
            if (checkDiv)
            {
                Oblige(st, _s.Not(_s.Compare("=", b, Smt.Const(0, b.Width))), "divides by zero", method, pc);
                if (signed)
                {
                    Cond overflow = _s.And(_s.Compare("=", a, Smt.Const(1UL << (a.Width - 1), a.Width)),
                        _s.Compare("=", b, Smt.Const(ulong.MaxValue, b.Width)));
                    Oblige(st, _s.Not(overflow), "divides MinValue by -1", method, pc);
                }
            }
            return _s.Binary(op, a, b);
        }

        Val Shift(string op)
        {
            Val count = Pop(), a = Pop();
            Oblige(st, _s.Compare("bvult", count, Smt.Const((ulong)a.Width, count.Width)), "shifts by the width or more", method, pc);
            count = _s.Resize(count, a.Width, false);
            return _s.Binary(op, a, count);
        }

        Cond Cmp(string op)
        {
            Val b = Pop(), a = Pop();
            // A reference against null: `x == null` (ceq) or `x != null`
            // (cgt.un, bne.un).
            if (a.IsNullLiteral || b.IsNullLiteral)
            {
                Cond isNull = _s.And(Smt.NullOf(a), Smt.NullOf(b));
                return op switch
                {
                    "=" => isNull,
                    "bvugt" or "bvult" => _s.Not(isNull),
                    _ => throw new Unsupported("comparing a reference with null by " + op),
                };
            }
            if (a.Obj is not null && a.Ref is null || b.Obj is not null && b.Ref is null)
            {
                // A reference that is one of several objects: by id. Of two
                // types no object can be both (classes neither derived from
                // the other, say), only when both are null.
                Val ia = ObjectId(a) ?? throw new Unsupported("comparing an object reference with something else");
                Val ib = ObjectId(b) ?? throw new Unsupported("comparing an object reference with something else");
                if (op != "=")
                    throw new Unsupported("comparing references by " + op);
                if (DeclaredType(a) is string ta && DeclaredType(b) is string tb && ta != tb && !Related(ta, tb) && !Related(tb, ta))
                    return _s.And(_s.Compare("=", ia, Smt.Const(0, 32)), _s.Compare("=", ib, Smt.Const(0, 32)));
                return _s.Compare("=", ia, ib);
            }
            if (a.Ref is not null && b.Ref is not null)
            {
                // Two references: equal when both are null, or neither is and
                // they point at the same place. (cgt.un/clt.un against a null
                // one is `!=`.)
                int empty = EmptyRegion();
                Cond na = a.Ref.Mem == empty ? Cond.True : Smt.NullOf(a), nb = b.Ref.Mem == empty ? Cond.True : Smt.NullOf(b);
                // Into different memory: two objects are different addresses,
                // but other refs can be the same one (a span's end and the
                // next one's start).
                bool Object(RefV r) => r.Mem == empty || _regions[r.Mem].IsObject && r.Offset.K == 0;
                if (a.Ref.Mem != b.Ref.Mem && !(Object(a.Ref) && Object(b.Ref)))
                    throw new Unsupported("comparing refs into different memory (they can be the same address)");
                // Which of two fields comes first is the target's layout's
                // to say (a class's fields may be reordered), not this one's.
                if (op != "=" && a.Ref.Mem == b.Ref.Mem && _regions[a.Ref.Mem].Logical && !(na.K == true || nb.K == true))
                    throw new Unsupported("ordering refs into an object's or struct's fields");
                if (na.K == false && nb.K == false)
                    return a.Ref.Mem == b.Ref.Mem ? _s.Compare(op, a.Ref.Offset, b.Ref.Offset)
                        : op == "=" ? Cond.False : throw new Unsupported("comparing references by " + op);
                Cond same = a.Ref.Mem == b.Ref.Mem ? _s.Compare("=", a.Ref.Offset, b.Ref.Offset) : Cond.False;
                Cond equal = _s.Or(_s.And(na, nb), _s.And(_s.And(_s.Not(na), _s.Not(nb)), same));
                return op switch
                {
                    "=" => equal,
                    "bvugt" or "bvult" when na.K == true || nb.K == true => _s.Not(equal),
                    _ => throw new Unsupported("comparing references by " + op),
                };
            }
            // Arrays and spans are compared by reference only with null
            // (above); a reference that is one of two (Mixed) or one against
            // a number has no SMT to compare.
            if (a.Span is not null || b.Span is not null || a.Ref is not null || b.Ref is not null || a.Smt == "mixed" || b.Smt == "mixed")
                throw new Unsupported("comparing an array, span or a reference that is one of two by " + op);
            (a, b) = Same(a, b);
            return _s.Compare(op, a, b);
        }

        Val LoadSlot(bool isArg, int i)
        {
            int region = (isArg ? f.ArgRegion : f.LocalRegion)[i];
            if (region < 0)
                return isArg ? st.Args[i] : Use(st.Locals[i]);
            Slot slot = isArg ? argSlots[i] : locals[i];
            return _s.Resize(LoadMem(st.Mem, new(region, Smt.Const(0, 64)), slot.Bits / 8), slot.StackWidth, slot.Signed);
        }

        void StoreSlot(bool isArg, int i, Val v)
        {
            Slot slot = isArg ? argSlots[i] : locals[i];
            v = StoreTo(v, slot);
            int region = (isArg ? f.ArgRegion : f.LocalRegion)[i];
            if (region >= 0)
                st.Mem = StoreMem(st.Mem, region, Smt.Const(0, 64), v, slot.Bits / 8);
            else if (isArg)
                st.Args[i] = v;
            else
                st.Locals[i] = v;
        }

        Val AddressOf(bool isArg, int i)
        {
            Slot slot = isArg ? argSlots[i] : locals[i];
            if (slot.Kind == 'S')
                return new("held span", 0, null, Held: new(isArg, i));
            int region = (isArg ? f.ArgRegion : f.LocalRegion)[i];
            if (region < 0)
                throw new Unsupported("the address of a " + (slot.Kind switch { 'r' => "ref or object", 't' => "string", _ => slot.Why ?? "local of this type" }));
            return new("ref", 0, null, Ref: new(region, Smt.Const(0, 64)));
        }

        RefV PopRef()
        {
            Val v = Pop();
            return v.Ref ?? throw new Unsupported("a load or store through something not a ref");
        }

        Slot TypeSlot(int token) => SlotOf(Subst(m.TypeName(MetadataTokens.EntityHandle(token)), f.TypeArgs));

        // A use of an array or object that throws when it is null: that
        // path fails; the rest go on knowing it isn't null. False when it is
        // always null.
        bool NotNull(Val v, string what)
        {
            Cond isNull = Smt.NullOf(v);
            if (v.Ref is { } at && at.Mem == EmptyRegion())
                isNull = Cond.True;
            if (isNull.K == false)
                return true;
            Oblige(st, _s.Not(isNull), what + " of null", method, pc);
            st.Path = _s.And(st.Path, _s.Not(isNull));
            return isNull.K != true;
        }

        // A call's arguments, popped: room for `this` first when skip is 1.
        Val[] PopArgs(Callee callee, string[] methodArgs, int skip)
        {
            var cargs = new Val[skip + callee.Sig.ParameterTypes.Length];
            for (int i = cargs.Length - 1; i >= skip; i--)
                cargs[i] = StoreTo(Pop(), SlotOf(Subst(callee.Sig.ParameterTypes[i - skip], methodArgs)));
            return cargs;
        }

        // Runs a callee (its body, or its contract block when it has one) and
        // joins its returns; false when every path through it fails.
        bool Invoke(Callee callee, Val[] cargs, string[] methodArgs, out Val result)
        {
            List<Return> crets;
            if (Contracts(callee.Def).Has)
            {
                // Its contract, not its body (that is proved on its own): the
                // block before (Requires), the memory it may change, the
                // block after (Ensures).
                Relies.Add(callee.Def);
                // Its proof says nothing of what it allocates unless it is
                // [NoAlloc] too: then that is proved with the rest.
                if (_noAlloc && !callee.Def.M.HasAttribute(callee.Def.H, "NoAllocAttribute"))
                    Allocates(st, $"allocates: calls {Short(callee.Def.Key)}, whose contract doesn't say [NoAlloc]", f, pc);
                // Its proof took `this` as never null; a `call` (not callvirt)
                // doesn't check, so this caller must.
                // Its proof took `this` as a whole object or struct of its
                // own; raw memory read as one (Unsafe.As over a span) may be
                // shorter or laid out otherwise, and its body isn't run here.
                if (callee.HasThis && cargs[0].Ref is { } thisAt && !_regions[thisAt.Mem].Logical)
                    throw new Unsupported($"a call to {Short(callee.Def.Key)} on raw memory, whose proof takes `this` as an object or struct of its own");
                if (callee.HasThis && cargs[0].Null is Cond thisNull && thisNull.K != false)
                    Oblige(st, _s.Not(thisNull), $"calls {Short(callee.Def.Key)} on null, whose proof takes `this` as never null", method, pc);
                // Its proof took F# types' arguments as never null (F# can't
                // make them so): a caller must not pass null either.
                for (int p = 0; p < callee.Sig.ParameterTypes.Length; p++)
                {
                    string pt = Subst(callee.Sig.ParameterTypes[p], methodArgs);
                    Val arg = cargs[p + (callee.HasThis ? 1 : 0)];
                    if (arg.Ref is not null || arg.Obj is not null || arg.Smt == "mixed" || arg.IsNullLiteral)
                        if (NeverNullInFSharp(callee.Def.M, pt))
                            Oblige(st, _s.Not(Smt.NullOf(arg)), $"passes null to {Short(callee.Def.Key)}, whose proof takes {pt} as never null", method, pc);
                }
                // Proved for spans in separate memory: they must be.
                if (callee.Def.M.HasAttribute(callee.Def.H, "SeparateInputsAttribute"))
                {
                    if (cargs.Any(a => a.Smt == "mixed"))
                        throw new Unsupported($"a span passed to {Short(callee.Def.Key)} that is one of two");
                    var spans = cargs.Where(a => a.Span is not null).Select(a => a.Span).ToList();
                    for (int i = 0; i < spans.Count; i++)
                        for (int j = i + 1; j < spans.Count; j++)
                            if (spans[i].Mem == spans[j].Mem)
                            {
                                Val End(SpanV sp) => _s.Binary("bvadd", sp.Start, _s.Binary("bvmul", _s.Resize(sp.Length, 64, false), Smt.Const((ulong)sp.ElemBytes, 64)));
                                Oblige(st, _s.Or(_s.Compare("bvule", End(spans[i]), spans[j].Start), _s.Compare("bvule", End(spans[j]), spans[i].Start)),
                                    $"passes {Short(callee.Def.Key)} spans that share memory", method, pc);
                            }
                }
                string returns = Subst(callee.Sig.ReturnType, methodArgs);
                var pass = new Pass { CallSite = Where(method, pc), Result = FreshResult(returns, cargs) };
                if (pass.Result is null && returns != "Void")
                    throw new Unsupported($"the result of {Short(callee.Def.Key)}, which has a contract, of type {returns}");
                var before = Run(callee.Def, cargs, methodArgs, st.Path, st.Mem, pass);
                if (before.Count == 0)
                {
                    result = null;
                    return false;
                }
                Cond path = before.Aggregate(Cond.False, (c, b) => _s.Or(c, b.Path));
                var mem0 = before.Skip(1).Aggregate(before[0].Mem, (mm, b) => MergeMem(b.Path, b.Mem, mm));
                pass.After = true;
                // The block again, for its Ensures: what fails inside it is
                // the callee's to answer (its own proof checks the block), not
                // this caller's, so it isn't asked here.
                _quiet++;
                try { crets = Run(callee.Def, cargs, methodArgs, path, WritesMemory(callee.Def) ? Havoc(mem0) : mem0, pass); }
                finally { _quiet--; }
            }
            else
            {
                bool fromBlock = InOwnBlock(f, pc);
                if (fromBlock) _inOwnBlock++;
                try { crets = Run(callee.Def, cargs, methodArgs, st.Path, st.Mem); }
                finally { if (fromBlock) _inOwnBlock--; }
            }
            result = null;
            if (crets.Count == 0)
                return false; // every path through it fails, and is reported
            Cond reached = Cond.False;
            ImmutableDictionary<int, string> mem = null;
            foreach (var ret in crets)
            {
                reached = _s.Or(reached, ret.Path);
                result = result is null || ret.Value is null ? ret.Value : MergeVal(ret.Path, ret.Value, result);
                mem = mem is null ? ret.Mem : MergeMem(ret.Path, ret.Mem, mem);
            }
            st.Path = reached;
            st.Mem = mem;
            return true;
        }

        // An array's element: the index (int32, sign-extended, or native
        // int) is checked against its length, as .NET throws.
        RefV Element(Val index, Val array, string does)
        {
            if (!NotNull(array, $"{does} an element"))
                return null;
            SpanV a = array.Span ?? throw new Unsupported($"an element of something not an array");
            Val i = _s.Resize(index, 64, true);
            Oblige(st, _s.Compare("bvult", i, _s.Resize(a.Length, 64, false)), $"{does} an array out of range", method, pc);
            return new(a.Mem, _s.Binary("bvadd", a.Start, _s.Binary("bvmul", i, Smt.Const((ulong)a.ElemBytes, 64))));
        }

        Val Conv(int bits, bool signed, int stackWidth, bool fromUnsigned = false)
        {
            Val v = Pop();
            // Widening extends by the source's signedness: conv.u8 zero-extends an
            // int32, conv.i8 sign-extends it.
            if (bits > v.Width)
                return _s.Resize(v, stackWidth, signed && !fromUnsigned);
            return _s.Narrow(v, bits, signed, stackWidth);
        }

        switch (code)
        {
            case ILOpCode.Nop: case ILOpCode.Volatile: Next(); return;
            case ILOpCode.Ldsfld:
            {
                Slot slot = StaticField(m, r.ReadInt32(), out _);
                Push(slot.Kind == 's' ? Smt.Const(0, slot.StackWidth) : throw new Unsupported("a static field that isn't a number"));
                Next(); return;
            }
            case ILOpCode.Ldsflda:
            {
                int token = r.ReadInt32();
                Slot slot = StaticField(m, token, out string name);
                if (slot.Kind != 's')
                    throw new Unsupported("the address of a static field that isn't a number");
                if (!_staticRegions.TryGetValue((m, token), out int region))
                {
                    _regions.Add(new(name, Smt.Const((ulong)slot.Bits / 8, 64), Logical: IsStruct(slot), Fields: IsStruct(slot) ? LayoutOf(slot.Type) : null));
                    _staticRegions[(m, token)] = region = _regions.Count - 1;
                    _constantMem[region] = ZeroMem();
                }
                Push(new("ref", 0, null, Ref: new(region, Smt.Const(0, 64))));
                Next(); return;
            }
            case ILOpCode.Ldarg_0: case ILOpCode.Ldarg_1: case ILOpCode.Ldarg_2: case ILOpCode.Ldarg_3:
                Push(LoadSlot(true, op - (int)ILOpCode.Ldarg_0)); Next(); return;
            case ILOpCode.Ldarg_s: Push(LoadSlot(true, r.ReadByte())); Next(); return;
            case ILOpCode.Ldarg: Push(LoadSlot(true, r.ReadUInt16())); Next(); return;
            case ILOpCode.Starg_s: StoreSlot(true, r.ReadByte(), Pop()); Next(); return;
            case ILOpCode.Starg: StoreSlot(true, r.ReadUInt16(), Pop()); Next(); return;
            case ILOpCode.Ldloc_0: case ILOpCode.Ldloc_1: case ILOpCode.Ldloc_2: case ILOpCode.Ldloc_3:
                Push(LoadSlot(false, op - (int)ILOpCode.Ldloc_0)); Next(); return;
            case ILOpCode.Ldloc_s: Push(LoadSlot(false, r.ReadByte())); Next(); return;
            case ILOpCode.Ldloc: Push(LoadSlot(false, r.ReadUInt16())); Next(); return;
            case ILOpCode.Stloc_0: case ILOpCode.Stloc_1: case ILOpCode.Stloc_2: case ILOpCode.Stloc_3:
                StoreSlot(false, op - (int)ILOpCode.Stloc_0, Pop()); Next(); return;
            case ILOpCode.Stloc_s: StoreSlot(false, r.ReadByte(), Pop()); Next(); return;
            case ILOpCode.Stloc: StoreSlot(false, r.ReadUInt16(), Pop()); Next(); return;
            case ILOpCode.Ldarga_s: Push(AddressOf(true, r.ReadByte())); Next(); return;
            case ILOpCode.Ldarga: Push(AddressOf(true, r.ReadUInt16())); Next(); return;
            case ILOpCode.Ldloca_s: Push(AddressOf(false, r.ReadByte())); Next(); return;
            case ILOpCode.Ldloca: Push(AddressOf(false, r.ReadUInt16())); Next(); return;
            case ILOpCode.Ldind_i1: Push(Load(st, PopRef(), new(32, 8, true), f, pc)); Next(); return;
            case ILOpCode.Ldind_u1: Push(Load(st, PopRef(), new(32, 8, false), f, pc)); Next(); return;
            case ILOpCode.Ldind_i2: Push(Load(st, PopRef(), new(32, 16, true), f, pc)); Next(); return;
            case ILOpCode.Ldind_u2: Push(Load(st, PopRef(), new(32, 16, false), f, pc)); Next(); return;
            case ILOpCode.Ldind_i4: case ILOpCode.Ldind_u4: Push(Load(st, PopRef(), new(32, 32, true), f, pc)); Next(); return;
            case ILOpCode.Ldind_i8: Push(Load(st, PopRef(), new(64, 64, true), f, pc)); Next(); return;
            case ILOpCode.Ldind_i: Push(Load(st, PopRef(), new(nativeWidth, nativeWidth, true), f, pc)); Next(); return;
            case ILOpCode.Stind_i1: case ILOpCode.Stind_i2: case ILOpCode.Stind_i4: case ILOpCode.Stind_i8: case ILOpCode.Stind_i:
            {
                Val v = Pop();
                RefV at = PopRef();
                int bytes = code switch { ILOpCode.Stind_i1 => 1, ILOpCode.Stind_i2 => 2, ILOpCode.Stind_i4 => 4, ILOpCode.Stind_i8 => 8, _ => nativeWidth / 8 };
                Store(st, at, v, bytes, f, pc);
                Next(); return;
            }
            case ILOpCode.Ldobj: { Slot t = TypeSlot(r.ReadInt32()); Push(Load(st, PopRef(), t, f, pc)); Next(); return; }
            // Arrays: a region and a length, as spans are.
            case ILOpCode.Ldlen:
            {
                Val array = Pop();
                if (!NotNull(array, "reads the length"))
                    return;
                SpanV a = array.Span ?? throw new Unsupported("ldlen of something not an array");
                Push(_s.Resize(a.Length, nativeWidth, false));
                Next(); return;
            }
            case ILOpCode.Newarr:
            {
                Slot e = TypeSlot(r.ReadInt32());
                Val n = Pop();
                if (e.Kind != 's')
                    throw new Unsupported("an array of something not a number");
                if (IsStruct(e))
                    throw new Unsupported("an array of structs, laid out here as no target does");
                // A negative length throws OverflowException; one that doesn't
                // fit 32 bits isn't modeled.
                Oblige(st, _s.Compare("bvsge", n, Smt.Const(0, n.Width)), "makes an array of negative length", method, pc);
                Allocates(st, "allocates: new array", f, pc);
                Val len = _s.Resize(n, 32, true);
                if (n.Width > 32)
                    Oblige(st, _s.Compare("bvsle", n, Smt.Const(int.MaxValue, n.Width)), "makes an array too long", method, pc);
                _regions.Add(new($"new {e.Bits / 8}-byte array at {Where(method, pc)}", _s.Binary("bvmul", _s.Resize(len, 64, false), Smt.Const((ulong)e.Bits / 8, 64))));
                st.Mem = st.Mem.SetItem(_regions.Count - 1, ZeroMem());
                Push(new("array", 0, null, Span: new(_regions.Count - 1, Smt.Const(0, 64), len, e.Bits / 8)));
                Next(); return;
            }
            case ILOpCode.Ldelem_i1: case ILOpCode.Ldelem_u1: case ILOpCode.Ldelem_i2: case ILOpCode.Ldelem_u2:
            case ILOpCode.Ldelem_i4: case ILOpCode.Ldelem_u4: case ILOpCode.Ldelem_i8: case ILOpCode.Ldelem_i:
            case ILOpCode.Ldelem: case ILOpCode.Ldelema:
            {
                Slot e = code switch
                {
                    ILOpCode.Ldelem_i1 => new(32, 8, true), ILOpCode.Ldelem_u1 => new(32, 8, false),
                    ILOpCode.Ldelem_i2 => new(32, 16, true), ILOpCode.Ldelem_u2 => new(32, 16, false),
                    ILOpCode.Ldelem_i4 => new(32, 32, true), ILOpCode.Ldelem_u4 => new(32, 32, false),
                    ILOpCode.Ldelem_i8 => new(64, 64, true), ILOpCode.Ldelem_i => new(nativeWidth, nativeWidth, true),
                    _ => TypeSlot(r.ReadInt32()),
                };
                RefV at = Element(Pop(), Pop(), "reads");
                if (at is null)
                    return;
                Push(code == ILOpCode.Ldelema ? new("ref", 0, null, Ref: at) : Load(st, at, e, f, pc));
                Next(); return;
            }
            case ILOpCode.Stelem_i1: case ILOpCode.Stelem_i2: case ILOpCode.Stelem_i4: case ILOpCode.Stelem_i8:
            case ILOpCode.Stelem_i: case ILOpCode.Stelem:
            {
                int bytes = code switch
                {
                    ILOpCode.Stelem_i1 => 1, ILOpCode.Stelem_i2 => 2, ILOpCode.Stelem_i4 => 4, ILOpCode.Stelem_i8 => 8,
                    ILOpCode.Stelem_i => nativeWidth / 8, _ => TypeSlot(r.ReadInt32()).Bits / 8,
                };
                Val v = Pop();
                RefV at = Element(Pop(), Pop(), "writes");
                if (at is null)
                    return;
                Store(st, at, v, bytes, f, pc);
                Next(); return;
            }
            case ILOpCode.Stobj:
            {
                Slot t = TypeSlot(r.ReadInt32());
                Val v = Pop();
                Store(st, PopRef(), v, t.Bits / 8, f, pc, t);
                Next(); return;
            }
            case ILOpCode.Initobj:
            {
                int token = r.ReadInt32();
                if (stack[^1].Held is HeldV held)
                {
                    // default(Span<T>) into a span local or argument.
                    Pop();
                    Slot spanSlot = held.IsArg ? argSlots[held.Index] : locals[held.Index];
                    StoreSlot(held.IsArg, held.Index, Zero(spanSlot));
                    Next(); return;
                }
                Slot t = TypeSlot(token);
                Store(st, PopRef(), Smt.Const(0, Math.Max(t.Bits, 8)), t.Bits / 8, f, pc, t);
                Next(); return;
            }
            case ILOpCode.Ldc_i4_m1: Push(Smt.Const(ulong.MaxValue, 32)); Next(); return;
            case >= ILOpCode.Ldc_i4_0 and <= ILOpCode.Ldc_i4_8:
                Push(Smt.Const((ulong)(op - (int)ILOpCode.Ldc_i4_0), 32)); Next(); return;
            case ILOpCode.Ldc_i4_s: Push(Smt.Const((ulong)(long)r.ReadSByte(), 32)); Next(); return;
            case ILOpCode.Ldc_i4: Push(Smt.Const((ulong)(long)r.ReadInt32(), 32)); Next(); return;
            case ILOpCode.Ldc_i8: Push(Smt.Const((ulong)r.ReadInt64(), 64)); Next(); return;
            case ILOpCode.Ldstr: Push(StringConstant(m, r.ReadInt32())); Next(); return;
            case ILOpCode.Ldnull: Push(new Val("null", 0, null)); Next(); return;
            case ILOpCode.Dup: Push(stack[^1]); Next(); return;
            case ILOpCode.Pop: Pop(); Next(); return;
            case ILOpCode.Sizeof:
            {
                var t = MetadataTokens.EntityHandle(r.ReadInt32());
                string n = t.Kind == HandleKind.TypeSpecification
                    ? m.R.GetTypeSpecification((TypeSpecificationHandle)t).DecodeSignature(new TypeText(m), null)
                    : m.TypeName(t);
                Push(Smt.Const((ulong)SizeOf(Subst(n, f.TypeArgs)), 32));
                Next(); return;
            }
            case ILOpCode.Add: Push(Arith("bvadd", false, false)); Next(); return;
            case ILOpCode.Sub: Push(Arith("bvsub", false, false)); Next(); return;
            case ILOpCode.Mul: Push(Arith("bvmul", false, false)); Next(); return;
            case ILOpCode.Div: Push(Arith("bvsdiv", true, true)); Next(); return;
            case ILOpCode.Div_un: Push(Arith("bvudiv", true, false)); Next(); return;
            case ILOpCode.Rem: Push(Arith("bvsrem", true, true)); Next(); return;
            case ILOpCode.Rem_un: Push(Arith("bvurem", true, false)); Next(); return;
            case ILOpCode.And: Push(Arith("bvand", false, false)); Next(); return;
            case ILOpCode.Or: Push(Arith("bvor", false, false)); Next(); return;
            case ILOpCode.Xor: Push(Arith("bvxor", false, false)); Next(); return;
            case ILOpCode.Shl: Push(Shift("bvshl")); Next(); return;
            case ILOpCode.Shr: Push(Shift("bvashr")); Next(); return;
            case ILOpCode.Shr_un: Push(Shift("bvlshr")); Next(); return;
            case ILOpCode.Neg: { Val a = Pop(); Push(_s.Binary("bvsub", Smt.Const(0, a.Width), a)); Next(); return; }
            case ILOpCode.Not: { Val a = Pop(); Push(_s.Binary("bvxor", a, Smt.Const(ulong.MaxValue, a.Width))); Next(); return; }
            case ILOpCode.Add_ovf: case ILOpCode.Add_ovf_un: case ILOpCode.Sub_ovf: case ILOpCode.Sub_ovf_un:
            case ILOpCode.Mul_ovf: case ILOpCode.Mul_ovf_un:
            {
                Val b = Pop(), a = Pop();
                (a, b) = Same(a, b);
                bool signed = code is ILOpCode.Add_ovf or ILOpCode.Sub_ovf or ILOpCode.Mul_ovf;
                string kind = code.ToString().StartsWith("Add") ? "add" : code.ToString().StartsWith("Sub") ? "sub" : "mul";
                // Exact result in twice the width, then: does it fit?
                int w = a.Width;
                Val wa = _s.Resize(a, 2 * w, signed), wb = _s.Resize(b, 2 * w, signed);
                Val exact = _s.Binary("bv" + kind, wa, wb);
                Val res = _s.Resize(exact, w, false);
                Oblige(st, _s.Compare("=", _s.Resize(res, 2 * w, signed), exact), "overflows (checked arithmetic)", method, pc);
                Push(res); Next(); return;
            }
            case ILOpCode.Conv_i1: Push(Conv(8, true, 32)); Next(); return;
            case ILOpCode.Conv_u1: Push(Conv(8, false, 32)); Next(); return;
            case ILOpCode.Conv_i2: Push(Conv(16, true, 32)); Next(); return;
            case ILOpCode.Conv_u2: Push(Conv(16, false, 32)); Next(); return;
            case ILOpCode.Conv_i4: Push(Conv(32, true, 32)); Next(); return;
            case ILOpCode.Conv_u4: Push(Conv(32, false, 32)); Next(); return;
            case ILOpCode.Conv_i8: Push(Conv(64, true, 64)); Next(); return;
            case ILOpCode.Conv_u8: Push(Conv(64, false, 64, fromUnsigned: true)); Next(); return;
            case ILOpCode.Conv_i: Push(Conv(nativeWidth, true, nativeWidth)); Next(); return;
            case ILOpCode.Conv_u: Push(Conv(nativeWidth, false, nativeWidth, fromUnsigned: true)); Next(); return;
            case >= ILOpCode.Conv_ovf_i1_un and <= ILOpCode.Conv_ovf_u_un:
            case >= ILOpCode.Conv_ovf_i1 and <= ILOpCode.Conv_ovf_u8:
            case ILOpCode.Conv_ovf_i: case ILOpCode.Conv_ovf_u:
            {
                // conv.ovf.<to>[.un]: fails unless the value, read as signed
                // (or unsigned with .un), is the same number in the target type.
                string name = code.ToString().ToLowerInvariant();
                bool fromSigned = !name.EndsWith("_un");
                string to = name["conv_ovf_".Length..].Replace("_un", "");
                bool toSigned = to[0] == 'i';
                int bits = to.Length == 1 ? nativeWidth : int.Parse(to[1..]) * 8;
                int stackWidth = to.Length == 1 ? nativeWidth : bits == 64 ? 64 : 32;
                Val v = Pop();
                // The target's bits: v cut down, or v extended as the source reads it.
                Val target = bits < v.Width ? _s.Resize(v, bits, false) : _s.Resize(v, bits, fromSigned);
                int wide = Math.Max(v.Width, bits) + 1;
                Val asIs = _s.Resize(v, wide, fromSigned);
                Val asTarget = _s.Resize(target, wide, toSigned);
                Oblige(st, _s.Compare("=", asIs, asTarget), "overflows (checked conversion)", method, pc);
                Push(_s.Resize(target, stackWidth, toSigned));
                Next(); return;
            }
            case ILOpCode.Ceq: Push(_s.FromCond(Cmp("="))); Next(); return;
            case ILOpCode.Cgt: Push(_s.FromCond(Cmp("bvsgt"))); Next(); return;
            case ILOpCode.Cgt_un: Push(_s.FromCond(Cmp("bvugt"))); Next(); return;
            case ILOpCode.Clt: Push(_s.FromCond(Cmp("bvslt"))); Next(); return;
            case ILOpCode.Clt_un: Push(_s.FromCond(Cmp("bvult"))); Next(); return;
            case ILOpCode.Br_s: case ILOpCode.Br: st.Pc = Target(code == ILOpCode.Br_s); add(st); return;
            case ILOpCode.Brtrue_s: case ILOpCode.Brtrue:
            { Val v = Pop(); Branch(_s.NonZero(v), Target(code == ILOpCode.Brtrue_s)); return; }
            case ILOpCode.Brfalse_s: case ILOpCode.Brfalse:
            { Val v = Pop(); Branch(_s.Not(_s.NonZero(v)), Target(code == ILOpCode.Brfalse_s)); return; }
            case ILOpCode.Beq_s: case ILOpCode.Beq: { var c = Cmp("="); Branch(c, Target(code == ILOpCode.Beq_s)); return; }
            case ILOpCode.Bne_un_s: case ILOpCode.Bne_un: { var c = _s.Not(Cmp("=")); Branch(c, Target(code == ILOpCode.Bne_un_s)); return; }
            case ILOpCode.Bge_s: case ILOpCode.Bge: { var c = Cmp("bvsge"); Branch(c, Target(code == ILOpCode.Bge_s)); return; }
            case ILOpCode.Bge_un_s: case ILOpCode.Bge_un: { var c = Cmp("bvuge"); Branch(c, Target(code == ILOpCode.Bge_un_s)); return; }
            case ILOpCode.Bgt_s: case ILOpCode.Bgt: { var c = Cmp("bvsgt"); Branch(c, Target(code == ILOpCode.Bgt_s)); return; }
            case ILOpCode.Bgt_un_s: case ILOpCode.Bgt_un: { var c = Cmp("bvugt"); Branch(c, Target(code == ILOpCode.Bgt_un_s)); return; }
            case ILOpCode.Ble_s: case ILOpCode.Ble: { var c = Cmp("bvsle"); Branch(c, Target(code == ILOpCode.Ble_s)); return; }
            case ILOpCode.Ble_un_s: case ILOpCode.Ble_un: { var c = Cmp("bvule"); Branch(c, Target(code == ILOpCode.Ble_un_s)); return; }
            case ILOpCode.Blt_s: case ILOpCode.Blt: { var c = Cmp("bvslt"); Branch(c, Target(code == ILOpCode.Blt_s)); return; }
            case ILOpCode.Blt_un_s: case ILOpCode.Blt_un: { var c = Cmp("bvult"); Branch(c, Target(code == ILOpCode.Blt_un_s)); return; }
            case ILOpCode.Switch:
            {
                Val v = Pop();
                uint count = r.ReadUInt32();
                var targets = new int[count];
                for (int i = 0; i < count; i++) targets[i] = r.ReadInt32();
                int fall = r.Offset;
                Cond rest = st.Path;
                for (int i = 0; i < count; i++)
                {
                    Cond c = _s.Compare("=", v, Smt.Const((ulong)i, v.Width));
                    add(st.Fork(fall + targets[i], _s.And(rest, c)));
                    rest = _s.And(rest, _s.Not(c));
                }
                st.Pc = fall; st.Path = rest; add(st);
                return;
            }
            case ILOpCode.Ret:
            {
                Val result = stack.Count > 0 ? Pop() : null;
                // The frame's own locals and arguments end here: a ref or
                // span into them would dangle in the caller.
                int into = result?.Ref?.Mem ?? result?.Span?.Mem ?? -1;
                if (into >= 0 && (Array.IndexOf(f.ArgRegion, into) >= 0 || Array.IndexOf(f.LocalRegion, into) >= 0))
                    throw new Unsupported("returning a ref into its own local or argument");
                rets.Add(new(st.Path, result, st.Mem));
                return;
            }
            case ILOpCode.Throw:
                if (!OldStyleRequires(f, pc))
                    Oblige(st, Cond.False, "throws", method, pc);
                else
                    _ruledOut.Add(st.Path);
                return;
            case ILOpCode.Newobj:
            {
                var callee = world.Resolve(m, MetadataTokens.EntityHandle(r.ReadInt32()));
                string key = callee.Key;
                // An exception thrown at once: that path fails whatever its
                // constructor does, so it isn't run.
                var peek = r;
                if (key.Contains("Exception::.ctor") && peek.RemainingBytes > 0 && peek.ReadByte() == (byte)ILOpCode.Throw)
                {
                    int argc = callee.Sig.ParameterTypes.Length;
                    for (int i = 0; i < argc; i++) Pop();
                    Push(new Val("exception", 0, null));
                    Next(); return;
                }
                if (callee.Def is null || callee.TypeArgs.Length > 0)
                    throw new Unsupported("new " + Short(key));
                // A new object (or struct) in memory of its own, zero, made
                // by running its constructor on it.
                string type = key[..key.IndexOf("::", StringComparison.Ordinal)];
                Layout l = LayoutOf(type);
                if (!l.IsValueType)
                    Allocates(st, "allocates: new " + type, f, pc);
                var cargs = PopArgs(callee, [], 1);
                _regions.Add(new($"new {type} at {Where(method, pc)}", Smt.Const((ulong)l.Size, 64), IsObject: !l.IsValueType, Logical: true, Fields: l, Exact: true));
                int region = _regions.Count - 1;
                st.Mem = st.Mem.SetItem(region, ZeroMem());
                cargs[0] = new("object", 0, null, Ref: new(region, Smt.Const(0, 64)));
                if (!Invoke(callee, cargs, [], out _))
                    return;
                Push(l.IsValueType ? LoadMem(st.Mem, new(region, Smt.Const(0, 64)), l.Size) : cargs[0]);
                Next(); return;
            }
            case ILOpCode.Call or ILOpCode.Callvirt:
            {
                var callee = world.Resolve(m, MetadataTokens.EntityHandle(r.ReadInt32()));
                string[] typeArgs = callee.TypeArgs.Select(t => Subst(t, f.TypeArgs)).ToArray();
                string[] methodArgs = callee.MethodArgs.Select(t => Subst(t, f.TypeArgs)).ToArray();
                if (Special(callee, typeArgs, methodArgs, st, f, pc, out bool dies))
                {
                    if (!dies) Next();
                    return;
                }
                string key = callee.Key;
                if (callee.Def is null)
                    throw new Unsupported("a call to " + key + ", not in the assemblies given");
                if (typeArgs.Length > 0)
                    throw new Unsupported("a member of a generic type: " + Short(key));
                // A record's == or != with null: a null test.
                if (code == ILOpCode.Call && callee.Def is not null && RecordEquality(callee.Def)
                    && (stack[^1].IsNullLiteral || stack[^2].IsNullLiteral))
                {
                    Val b = Pop(), a = Pop();
                    Cond isNull = Smt.NullOf(a.IsNullLiteral ? b : a);
                    bool equality = callee.Def.M.R.GetString(callee.Def.M.R.GetMethodDefinition(callee.Def.H).Name) == "op_Equality";
                    Push(_s.FromCond(equality ? isNull : _s.Not(isNull)));
                    Next(); return;
                }
                if (code == ILOpCode.Callvirt && Overridable(callee.Def))
                {
                    // On an object of a known type: the override it has. (On
                    // null: no call, the check below fails.)
                    Val self = stack[^(callee.Sig.ParameterTypes.Length + 1)];
                    if (self.Ref is { } at && at.Mem != EmptyRegion() && _regions[at.Mem] is { IsObject: true, Exact: true } exact)
                        callee = Override(callee, exact.Fields.Type);
                    else if (!self.IsNullLiteral && !(self.Ref is { } e && e.Mem == EmptyRegion()))
                        throw new Unsupported("a virtual call to " + Short(key));
                }
                // A class constructor's proof took its object as new, fields
                // zero; a base or chained call runs it on one that may not be.
                if (code == ILOpCode.Call && callee.Def.Key.Contains("::.ctor(", StringComparison.Ordinal)
                    && Contracts(callee.Def).Has && !LayoutOf(key[..key.IndexOf("::", StringComparison.Ordinal)]).IsValueType)
                    throw new Unsupported($"a call to the constructor {Short(key)}, whose proof takes its object as new");
                var cargs = PopArgs(callee, methodArgs, callee.HasThis ? 1 : 0);
                if (callee.HasThis)
                {
                    Val self = Pop();
                    if (code == ILOpCode.Callvirt && !NotNull(self, "calls " + Short(key)[(Short(key).IndexOf("::") + 2)..]))
                        return;
                    // call (not callvirt) doesn't check: `this` may stay null.
                    cargs[0] = self.Ref is { } at ? new("this", 0, null, Ref: at, Null: code == ILOpCode.Call ? self.Null : null)
                        : self.Obj is not null ? self
                        : throw new Unsupported("a call on something not an object");
                }
                if (!Invoke(callee, cargs, methodArgs, out Val result))
                    return;
                string returns = Subst(callee.Sig.ReturnType, methodArgs);
                if (returns != "Void")
                    Push(StoreTo(result, SlotOf(returns)));
                Next(); return;
            }
            case ILOpCode.Isinst or ILOpCode.Castclass or ILOpCode.Unbox_any:
            {
                string target = Subst(m.TypeName(MetadataTokens.EntityHandle(r.ReadInt32())), f.TypeArgs);
                // unbox.any to a class is castclass (F#'s :?>); to a struct
                // it unboxes, which isn't modelled.
                if (code == ILOpCode.Unbox_any && SlotOf(target) is not { Kind: 'r', Type: not null })
                    throw new Unsupported("unboxing a " + target);
                Val v = Pop();
                if (v.IsNullLiteral || v.Ref is { } none && none.Mem == EmptyRegion())
                {
                    Push(v);  // null is any type
                    Next(); return;
                }
                if (v.Ref is not { } at || !_regions[at.Mem].IsObject)
                    throw new Unsupported($"a type test ({TypeShort(target)}) of something not an object");
                Region of = _regions[at.Mem];
                string own = of.Fields.Type;
                bool? isA = IsA(own, target);
                // One of an open type may be of a type derived from it.
                if (isA is null || isA == false && !of.Exact && Related(own, target))
                    throw new Unsupported($"a type test ({TypeShort(target)}) of {of.Name}, which may be of a type derived from {TypeShort(own)}");
                if (isA == true)
                    Push(v);
                else if (code == ILOpCode.Isinst)
                    Push(NullLiteral);
                else
                {
                    // A failed cast throws, but of null.
                    Cond isNull = Smt.NullOf(v);
                    Oblige(st, isNull, $"casts a {TypeShort(own)} to {TypeShort(target)}", method, pc);
                    if (isNull.K == false)
                        return;
                    st.Path = _s.And(st.Path, isNull);
                    Push(NullLiteral);
                }
                Next(); return;
            }
            case ILOpCode.Ldfld or ILOpCode.Ldflda or ILOpCode.Stfld:
            {
                var (l, offset, slot) = Field(m, r.ReadInt32());
                Val v = code == ILOpCode.Stfld ? StoreTo(Pop(), slot) : null;
                Val o = Pop();
                if ((o.IsNullLiteral || o.Ref is not null) && !NotNull(o, "uses a field"))
                    return;
                if (o.Ref is not { } at)
                {
                    // A struct's value: its field is some of its bits.
                    if (code != ILOpCode.Ldfld || !l.IsValueType || o.Width != 8 * l.Size)
                        throw new Unsupported($"a field of something not an object ({l.Type})");
                    Val bits = _s.Name($"((_ extract {8 * offset + slot.Bits - 1} {8 * offset}) {o.Smt})", slot.Bits);
                    Push(_s.Resize(bits, slot.StackWidth, slot.Signed));
                    Next(); return;
                }
                // A field of raw memory (an array or span read as a struct):
                // its layout here has no padding, the target's has.
                if (!_regions[at.Mem].Logical)
                    throw new Unsupported($"a field of {l.Type} in raw memory, laid out here as no target does");
                var field = new RefV(at.Mem, _s.Binary("bvadd", at.Offset, Smt.Const((ulong)offset, 64)));
                if (slot.Kind == 'o')
                {
                    // A field holding an object: its id.
                    if (code == ILOpCode.Ldflda)
                        throw new Unsupported("the address of a field holding an object");
                    OneField(field, 4, null);
                    if (code == ILOpCode.Ldfld)
                    {
                        Oblige(st, InBounds(field, 4), "reads outside its memory", method, pc);
                        string version = st.Mem.TryGetValue(field.Mem, out string fn) ? fn : Initial(field.Mem);
                        Push(ObjectFrom(LoadMem(st.Mem, field, 4), slot.Type, $"{version} {field.Offset.Smt}"));
                    }
                    else
                    {
                        foreach (int k in ObjectRegions(v))
                            if (!_regions[k].PreExisting)
                                _escaped.Add(k);
                        Store(st, field, ObjectId(v), 4, f, pc);
                    }
                    Next(); return;
                }
                if (code == ILOpCode.Ldflda)
                    Push(new("ref", 0, null, Ref: field));
                else if (code == ILOpCode.Ldfld)
                    Push(Load(st, field, slot, f, pc));
                else
                    Store(st, field, v, slot.Bits / 8, f, pc, slot);
                Next(); return;
            }
            default:
                throw new Unsupported($"IL {code} in {Short(method.Key)}");
        }
    }

    // A reference that is one of several objects: a path for each (that
    // object, each use of the reference in the state too), one for null, and
    // a failure where it can be one not modelled.
    void Split(State st, Val o, Action<State> add, MethodRef method, int pc)
    {
        Val id = new(o.Smt, 32, o.K);
        Cond any = Cond.False;
        void Fork(Cond c, Val with)
        {
            State s = st.Fork(st.Pc, _s.And(st.Path, c));
            Val Swap(Val v) => v is { Obj: not null, Ref: null } && v.Smt == o.Smt ? with : v;
            for (int i = 0; i < s.Stack.Count; i++) s.Stack[i] = Swap(s.Stack[i]);
            for (int i = 0; i < s.Args.Length; i++) s.Args[i] = Swap(s.Args[i]);
            for (int i = 0; i < s.Locals.Length; i++) s.Locals[i] = Swap(s.Locals[i]);
            s.Resolved = true;
            add(s);
        }
        foreach (int k in o.Obj.Regions)
        {
            Cond isK = _s.Compare("=", id, IdOf(k));
            any = _s.Or(any, isK);
            Fork(isK, new(o.Smt, 0, null, Ref: new(k, Smt.Const(0, 64)), Null: Cond.False, Obj: o.Obj));
        }
        Cond isNull = _s.Compare("=", id, Smt.Const(0, 32));
        Fork(isNull, NullLiteral);
        // Past what is modelled: a failure even where the callee's own
        // checks are quiet (its contract run at a call), or that object's
        // paths would just be gone.
        if (o.Obj.Beyond is string why && st.Path.K != false)
            _obligations.Add(new(st.Path, _s.Or(any, isNull), why, Where(method, pc)));
    }

    // The methods a virtual call can run: the one named when nothing can
    // override it, each override on a closed hierarchy; null when an
    // assembly not read could add one.
    List<MethodRef> Targets(Callee callee)
    {
        if (!Overridable(callee.Def))
            return [callee.Def];
        try
        {
            var md = callee.Def.M.R.GetMethodDefinition(callee.Def.H);
            string owner = callee.Def.M.TypeName(md.GetDeclaringType());
            if (ConcreteTypes(owner) is not { } types)
                return null;
            var list = new List<MethodRef>();
            foreach (string t in types)
            {
                // One whose body isn't in the assemblies read may do anything.
                if (Override(callee, t).Def is not { } d)
                    return null;
                if (!list.Contains(d))
                    list.Add(d);
            }
            return list;
        }
        catch (Unsupported) { return null; }
    }

    // C#'s generated == and != of a record class: `o != null` is a null
    // test, and the comparison reads only. Only when every class the record
    // can be (sealed, or each of a closed hierarchy), and each record it
    // derives from, has the Equals and EqualityContract the compiler wrote:
    // `left.Equals(right)` runs the actual class's, which runs its bases',
    // and one written by hand may answer or do anything. (A record struct
    // has neither <Clone>$ nor EqualityContract: not recognized, so its ==
    // runs as written.)
    bool RecordEquality(MethodRef method) => RecordClasses(method) is not null;

    // The record classes (with every base record) whose generated Equals a
    // record's == or != can run; null when it isn't one, or a hand-written
    // or unknown Equals or EqualityContract could run.
    List<(Module M, TypeDefinition T)> RecordClasses(MethodRef method)
    {
        var md = method.M.R.GetMethodDefinition(method.H);
        if (method.M.R.GetString(md.Name) is not ("op_Equality" or "op_Inequality")
            || !method.M.Has(md.GetCustomAttributes(), "CompilerGeneratedAttribute"))
            return null;
        var own = method.M.R.GetTypeDefinition(md.GetDeclaringType());
        if (!own.GetMethods().Any(h => method.M.R.GetString(method.M.R.GetMethodDefinition(h).Name) is "<Clone>$" or "get_EqualityContract"))
            return null;
        string owner = method.M.TypeName(md.GetDeclaringType());
        // Its static constructor runs first and may throw: with one, the
        // call is left as written (Run skips it).
        if (IsValueType(method.M, own) || ConcreteTypes(owner) is not { } classes
            || own.GetMethods().Any(c => method.M.R.GetString(method.M.R.GetMethodDefinition(c).Name) == ".cctor"))
            return null;
        var list = new List<(Module, TypeDefinition)>();
        foreach (string t in classes)
        {
            for (string n = t; n is not null and not "System.Object"; )
            {
                if (!world.Types.TryGetValue(n, out var d) || d is not var (m, h))
                    return null;
                var td = m.R.GetTypeDefinition(h);
                foreach (var mh in td.GetMethods())
                {
                    var e = m.R.GetMethodDefinition(mh);
                    if (m.R.GetString(e.Name) is "Equals" or "get_EqualityContract" && !m.Has(e.GetCustomAttributes(), "CompilerGeneratedAttribute"))
                        return null;
                }
                // An IL .override can fill an Equals or EqualityContract slot
                // with a method of another name: not the compiler's.
                foreach (var ih in td.GetMethodImplementations())
                {
                    var impl = m.R.GetMethodImplementation(ih);
                    if (MethodName(world.Resolve(m, impl.MethodDeclaration).Key) is "Equals" or "get_EqualityContract")
                        return null;
                }
                if (!list.Contains((m, td)))
                    list.Add((m, td));
                n = td.BaseType.IsNil ? null : m.TypeName(td.BaseType);
            }
        }
        return list;
    }

    // Whether comparing two of a record may write memory: its fields compare
    // by EqualityComparer<T>.Default, which for numbers, bools, chars, enums
    // and strings reads only; another type's Equals may do anything.
    bool RecordFieldsWrite(MethodRef method)
    {
        foreach (var (m, td) in RecordClasses(method))
            foreach (var fh in td.GetFields())
            {
                var fd = m.R.GetFieldDefinition(fh);
                if ((fd.Attributes & FieldAttributes.Static) != 0)
                    continue;
                string ft = fd.DecodeSignature(new TypeText(m), null);
                if (ft is "String" or "System.String" || world.Enums.ContainsKey(ft))
                    continue;
                if (TrySlotOf(ft) is { Kind: 's', Type: null or "Boolean" })
                    continue;
                return true;
            }
        return false;
    }

    // Could a virtual call land somewhere else (an override)?
    static bool Overridable(MethodRef method)
    {
        var md = method.M.R.GetMethodDefinition(method.H);
        if ((md.Attributes & MethodAttributes.Virtual) == 0 || (md.Attributes & MethodAttributes.Final) != 0)
            return false;
        var td = method.M.R.GetTypeDefinition(md.GetDeclaringType());
        return (td.Attributes & TypeAttributes.Sealed) == 0;
    }

    static Val Use(Val v) => v.Width < 0 ? throw new Unsupported("a local of type " + v.Smt["unsupported: ".Length..]) : v;

    static int ArgCount(string key)
    {
        string p = key[(key.IndexOf('(') + 1)..key.IndexOf(')')];
        return p.Length == 0 ? 0 : p.Split(',').Length;
    }

    Val StoreTo(Val v, Slot slot, string type = null)
    {
        // null kept in an array or object: memory of no bytes, null always.
        if (v.IsNullLiteral && slot.Type is "array")
            return new("null", 0, null, Span: new(EmptyRegion(), Smt.Const(0, 64), Smt.Const(0, 32), Math.Max(slot.ElemBytes, 1)), Null: Cond.True);
        if (v.IsNullLiteral && slot.Kind == 'r' && slot.Type is not null)
            return new("null", 0, null, Ref: new(EmptyRegion(), Smt.Const(0, 64)), Null: Cond.True);
        if (slot.Kind == 'S')
            return v.Span is not null || v.Smt == "mixed" ? v : throw new Unsupported("a span from something else");
        if (slot.Kind == 'r')
            return v.Ref is not null || v.Obj is not null || v.Smt == "mixed" ? v : throw new Unsupported("a ref from something else");
        if (slot.Kind == 'o')
            return v.IsNullLiteral || ObjectId(v) is not null ? v : throw new Unsupported("an object field set to something not an object");
        if (slot.Kind == 't')
            return v.Span is not null || v.Smt == "mixed" || v.Smt == "null" ? v : throw new Unsupported("a string from something else");
        if (v.Span is not null || v.Ref is not null || v.Held is not null)
            throw new Unsupported("a span or ref kept as a number");
        if (slot.StackWidth < 0)
            throw new Unsupported("a local of type " + slot.Why);
        if (v.Width < 0)
            throw new Unsupported("a local of type " + v.Smt["unsupported: ".Length..]);
        if (v.Width == 0)
            throw new Unsupported("a string or object as a value");
        Val r = _s.Resize(v, slot.StackWidth, slot.Signed);
        return slot.Bits < slot.StackWidth ? _s.Narrow(r, slot.Bits, slot.Signed, slot.StackWidth) : r;
    }

    public int? Bound;

    // Calls handled by name. Returns false for an ordinary call.
    static bool IsNativeAlloc(string name)
        => name is "System.Runtime.InteropServices.NativeMemory::Alloc" or "System.Runtime.InteropServices.NativeMemory::AllocZeroed"
                or "System.Runtime.InteropServices.NativeMemory::AlignedAlloc" or "System.Runtime.InteropServices.NativeMemory::Realloc"
                or "System.Runtime.InteropServices.NativeMemory::AlignedRealloc" or "System.Runtime.InteropServices.Marshal::AllocHGlobal"
            || name.EndsWith("::malloc", StringComparison.Ordinal) || name.EndsWith("::calloc", StringComparison.Ordinal)
            || name.EndsWith("::realloc", StringComparison.Ordinal);

    bool Special(Callee callee, string[] typeArgs, string[] methodArgs, State st, Frame f, int pc, out bool dies)
    {
        string key = callee.Key;
        MethodRef method = f.Method;
        dies = false;
        var stack = st.Stack;
        Val Pop() { Val v = stack[^1]; stack.RemoveAt(stack.Count - 1); return v; }
        if (key.StartsWith("System.Runtime.Intrinsics.", StringComparison.Ordinal))
        {
            if (key.Contains("::get_IsSupported()"))
            {
                stack.Add(Smt.Const(0, 32));
                return true;
            }
            throw new Unsupported("hardware intrinsic " + Short(key));
        }
        if (key.StartsWith("System.Diagnostics.Debug::Assert(", StringComparison.Ordinal))
        {
            for (int i = ArgCount(key); i > 1; i--) Pop();
            Oblige(st, _s.NonZero(Pop()), "fails a Debug.Assert", method, pc);
            return true;
        }
        if (key.StartsWith("System.Environment::FailFast(", StringComparison.Ordinal)
            || key.StartsWith("System.Diagnostics.Debug::Fail(", StringComparison.Ordinal))
        {
            Oblige(st, Cond.False, key.Contains("::Fail(") ? "calls Debug.Fail" : "calls FailFast", method, pc);
            dies = true;
            return true;
        }
        // zerocore's checks fail through ThrowHelpers.Fail: a throw under a
        // Catch.Run, FailFast otherwise. Either way the path ends there.
        if (key.StartsWith("Internal.Runtime.CompilerHelpers.ThrowHelpers::Fail(", StringComparison.Ordinal))
        {
            Oblige(st, Cond.False, "throws", method, pc);
            dies = true;
            return true;
        }
        // Memory from the C heap: in a [NoAlloc] method the path fails
        // there (elsewhere the call is one this check doesn't model).
        if (_noAlloc && IsNativeAlloc(Short(key)))
        {
            Allocates(st, "allocates: calls " + Short(key), f, pc);
            // In the contract block the path may go on to a throw that rules
            // it out: the memory is a number nothing reads through here.
            if (InOwnBlock(f, pc))
            {
                for (int i = ArgCount(key); i > 0; i--) Pop();
                stack.Add(_s.Fresh($"allocated{_results++}", nativeWidth));
                return true;
            }
            dies = true;
            return true;
        }
        if (key == "System.Object::.ctor()Void")
        {
            Pop();
            return true;
        }
        if (key.StartsWith(ContractType, StringComparison.Ordinal))
            return ContractMember(Short(key)[ContractType.Length..], ArgCount(key), st, f, pc);
        if (key == "Prove::Assume(Boolean)Void")
        {
            AssumeIn(st, _s.NonZero(Pop()), f, "");
            return true;
        }
        if (key == "Prove::UpTo(Int32,Int32)Void")
        {
            // A length bound, shown with the result: proved up to it only.
            Val max = Pop(), length = Pop();
            if (max.K is not ulong k)
                throw new Unsupported("Prove.UpTo with a bound that isn't a constant");
            Bound = Math.Min(Bound ?? int.MaxValue, (int)k);  // the weakest claim made
            st.Path = _s.And(st.Path, _s.Compare("bvsle", length, max));
            return true;
        }
        if (key is "System.String::get_Length()Int32" or "System.String::get_Chars(Int32)Char")
        {
            Val index = key.Contains("get_Chars") ? Pop() : null;
            Val str = Pop();
            // callvirt's null check, also of a string met with null.
            Cond isNull = Smt.NullOf(str);
            if (isNull.K != false)
            {
                Oblige(st, _s.Not(isNull), (index is null ? "reads the Length" : "reads a char") + " of null", method, pc);
                if (isNull.K == true)
                {
                    dies = true;
                    return true;
                }
                st.Path = _s.And(st.Path, _s.Not(isNull));
            }
            SpanV text = str.Span ?? throw new Unsupported("a string member on something not a string");
            if (index is null)
                stack.Add(text.Length);
            else
            {
                Oblige(st, _s.Compare("bvult", index, text.Length), "indexes a string out of range", method, pc);
                var at = new RefV(text.Mem, _s.Binary("bvadd", text.Start, _s.Binary("bvmul", _s.Resize(index, 64, false), Smt.Const(2, 64))));
                stack.Add(_s.Resize(LoadMem(st.Mem, at, 2), 32, false));
            }
            return true;
        }
        string name = Short(key)[(key.IndexOf("::", StringComparison.Ordinal) + 2)..];
        if (key.StartsWith("System.Span`1::", StringComparison.Ordinal) || key.StartsWith("System.ReadOnlySpan`1::", StringComparison.Ordinal))
            return SpanMember(callee, name, typeArgs, st, f, pc);
        if (key.StartsWith("System.Runtime.InteropServices.MemoryMarshal::GetReference(", StringComparison.Ordinal))
        {
            Val of = Pop();
            SpanV span = of.Span ?? throw new Unsupported("GetReference of something not a span");
            if (Smt.NullOf(of).K != false)
                throw new Unsupported("GetReference of a span of an array that may be null");
            stack.Add(new("ref", 0, null, Ref: new(span.Mem, span.Start)));
            return true;
        }
        if (key.StartsWith("System.Threading.Volatile::Read(", StringComparison.Ordinal) && callee.Sig.ParameterTypes[0].EndsWith('&'))
        {
            RefV at = Pop().Ref ?? throw new Unsupported("Volatile.Read of something not a ref");
            stack.Add(Load(st, at, SlotOf(callee.Sig.ReturnType == "!!0" ? methodArgs[0] : callee.Sig.ReturnType), f, pc));
            return true;
        }
        if (key.StartsWith("System.Runtime.CompilerServices.Unsafe::", StringComparison.Ordinal))
            return UnsafeMember(callee, name, methodArgs, st, f, pc);
        return false;
    }

    // A span's own members, as .NET defines them: modelled, not read from
    // zerocore's Span<T>.
    bool SpanMember(Callee callee, string name, string[] typeArgs, State st, Frame f, int pc)
    {
        var stack = st.Stack;
        Val Pop() { Val v = stack[^1]; stack.RemoveAt(stack.Count - 1); return v; }
        int elem = SizeOf(typeArgs[0]);
        var args = new Val[callee.Sig.ParameterTypes.Length];
        for (int i = args.Length - 1; i >= 0; i--) args[i] = Pop();
        SpanV span;
        // A span of an array that may be null (see op_Implicit below): its
        // slices are too.
        Cond spanNull = Cond.False;
        if (callee.HasThis)
        {
            Val self = Pop();
            Val of = self.Held is HeldV h ? (h.IsArg ? st.Args[h.Index] : st.Locals[h.Index]) : self;
            span = of.Span;
            spanNull = Smt.NullOf(of);
        }
        else if (args.Length == 1 && args[0].IsNullLiteral)
            span = new(EmptyRegion(), Smt.Const(0, 64), Smt.Const(0, 32), elem);  // (Span<T>)(T[])null
        else
            span = args.Length == 1 ? args[0].Span : null;
        if (span is null)
            throw new Unsupported($"Span member {name} on something not a span");
        Val ElemOffset(Val index) => Wrap(_s.Binary("bvadd", span.Start, _s.Binary("bvmul", _s.Resize(index, 64, false), Smt.Const((ulong)elem, 64))));
        switch (name)
        {
            case "get_Length":
                stack.Add(span.Length);
                return true;
            case "get_IsEmpty":
                stack.Add(_s.FromCond(_s.Compare("=", span.Length, Smt.Const(0, 32))));
                return true;
            case "get_Item":
                Oblige(st, _s.Compare("bvult", args[0], span.Length), "indexes a span out of range", f.Method, pc);
                stack.Add(new("ref", 0, null, Ref: new(span.Mem, ElemOffset(args[0]))));
                return true;
            case "Slice" when args.Length == 1:
                Oblige(st, _s.Compare("bvule", args[0], span.Length), "slices a span out of range", f.Method, pc);
                stack.Add(new("span", 0, null, Span: new(span.Mem, ElemOffset(args[0]), _s.Binary("bvsub", span.Length, args[0]), elem), Null: spanNull.K == false ? null : spanNull));
                return true;
            case "Slice" when args.Length == 2:
            {
                Val end = _s.Binary("bvadd", _s.Resize(args[0], 64, false), _s.Resize(args[1], 64, false));
                Oblige(st, _s.Compare("bvule", end, _s.Resize(span.Length, 64, false)), "slices a span out of range", f.Method, pc);
                stack.Add(new("span", 0, null, Span: new(span.Mem, ElemOffset(args[0]), args[1], elem), Null: spanNull.K == false ? null : spanNull));
                return true;
            }
            case "op_Implicit" when callee.Sig.ParameterTypes[0].StartsWith("System.Span`1", StringComparison.Ordinal):
                stack.Add(args[0]);
                return true;
            case "op_Implicit" when callee.Sig.ParameterTypes[0].EndsWith("[]", StringComparison.Ordinal):
            {
                // A null array makes an empty span. Its memory is still the
                // array's, so the span keeps the null condition: a ref taken
                // from it (GetReference) is refused while it may be null.
                Cond isNull = Smt.NullOf(args[0]);
                stack.Add(isNull.K == false ? args[0] with { Null = null } : new("span", 0, null,
                    Span: new(span.Mem, span.Start, _s.Ite(isNull, Smt.Const(0, 32), span.Length), elem), Null: isNull));
                return true;
            }
        }
        throw new Unsupported("Span member " + name);
    }

    // Unsafe's members: ref arithmetic and unaligned access. Nothing checks
    // them at run time; every load and store through the ref they make is
    // checked here.
    bool UnsafeMember(Callee callee, string name, string[] methodArgs, State st, Frame f, int pc)
    {
        var stack = st.Stack;
        Val Pop() { Val v = stack[^1]; stack.RemoveAt(stack.Count - 1); return v; }
        var types = callee.Sig.ParameterTypes;
        Val Offset(Val v, string type) => _s.Resize(v, 64, type != "UIntPtr" && type != "UInt32");
        RefV RefOf(Val v)
        {
            RefV r = v.Ref ?? throw new Unsupported($"Unsafe.{name} on something not a ref");
            // Into an object's or struct's fields: their offsets here aren't
            // the target's, so arithmetic or another type over them is.
            if (name is not ("AsRef" or "AreSame") && _regions[r.Mem].Logical)
                throw new Unsupported($"Unsafe.{name} on a ref into an object's or struct's fields, laid out here as no target does");
            return r;
        }
        switch (name)
        {
            case "Add" or "Subtract" when types.Length == 2 && types[0].EndsWith('&'):
            {
                Val n = Offset(Pop(), types[1]);
                RefV at = RefOf(Pop());
                Val bytes = _s.Binary("bvmul", n, Smt.Const((ulong)SizeOf(methodArgs[0]), 64));
                stack.Add(new("ref", 0, null, Ref: new(at.Mem, Wrap(_s.Binary(name == "Add" ? "bvadd" : "bvsub", at.Offset, bytes)))));
                return true;
            }
            case "AddByteOffset" or "SubtractByteOffset" when types.Length == 2:
            {
                Val n = Offset(Pop(), types[1]);
                RefV at = RefOf(Pop());
                stack.Add(new("ref", 0, null, Ref: new(at.Mem, Wrap(_s.Binary(name == "AddByteOffset" ? "bvadd" : "bvsub", at.Offset, n)))));
                return true;
            }
            case "As" when types.Length == 1 && types[0].EndsWith('&'):
            case "AsRef" when types.Length == 1 && types[0].EndsWith('&'):
                stack.Add(new("ref", 0, null, Ref: RefOf(Pop())));
                return true;
            case "ReadUnaligned" when types[0] == "Byte&":
                stack.Add(Load(st, RefOf(Pop()), SlotOf(methodArgs[0]), f, pc));
                return true;
            case "WriteUnaligned" when types[0] == "Byte&":
            {
                Val v = Pop();
                Store(st, RefOf(Pop()), v, SizeOf(methodArgs[0]), f, pc, SlotOf(methodArgs[0]));
                return true;
            }
            case "SizeOf":
                stack.Add(Smt.Const((ulong)SizeOf(methodArgs[0]), 32));
                return true;
            case "AreSame":
            {
                RefV b = RefOf(Pop()), a = RefOf(Pop());
                if (a.Mem != b.Mem)
                    throw new Unsupported("Unsafe.AreSame on refs into different memory (they can be the same address)");
                stack.Add(_s.FromCond(_s.Compare("=", a.Offset, b.Offset)));
                return true;
            }
            case "ByteOffset":
            {
                RefV target = RefOf(Pop()), origin = RefOf(Pop());
                if (target.Mem != origin.Mem)
                    throw new Unsupported("Unsafe.ByteOffset between different memory");
                stack.Add(_s.Resize(_s.Binary("bvsub", target.Offset, origin.Offset), nativeWidth, true));
                return true;
            }
        }
        throw new Unsupported("Unsafe." + name);
    }

    // ------------------------------------------------------------ Z3

    // True once Check has found a counterexample, with every question answered.
    public bool Refuted { get; private set; }

    public string Check(string z3)
    {
        if (_obligations.Count == 0)
            return "proved";
        var sb = new StringBuilder();
        // An answer of "unknown" (out of time) fails like a counterexample.
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("PROVE_TIMEOUT"), out int t) ? t : 300;
        sb.Append($"(set-option :produce-models true)\n(set-option :timeout {seconds * 1000})\n");
        sb.Append(_s.Defs);
        // Span arguments: their length and first bytes.
        string inputs = string.Join(" ", _inputs.Select(i => i.Name).Concat(_spanInputs.SelectMany(sp =>
            new[] { sp.Name + "_len" }.Concat(sp.Start is null ? [] : [sp.Start]).Concat(Enumerable.Range(0, 16).Select(k => SpanByte(sp, k)))))
            .Concat(_objectInputs.SelectMany(o => Enumerable.Range(0, o.Layout.Size).Select(k => $"({o.Name}_mem (_ bv{k} 64))")))
            .Concat(_choiceInputs.Select(c => c.Id))
            .Concat(_shownObjects.SelectMany(r => Enumerable.Range(0, _regions[r].Fields.Size).Select(k => $"(obj{r}_mem (_ bv{k} 64))")))
            .Concat(_nullInputs.Select(n => n + "_null")));
        for (int i = 0; i < _obligations.Count; i++)
        {
            var o = _obligations[i];
            sb.Append($"(push)\n(assert (and {o.Path.Smt} (not {o.Prop.Smt})))\n(echo \"#{i}\")\n(check-sat-using (then simplify ackermannize_bv bit-blast sat))\n");
            if (inputs.Length > 0)
                sb.Append($"(get-value ({inputs}))\n");
            sb.Append("(pop)\n");
        }
        string tmp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".smt2");
        File.WriteAllText(tmp, sb.ToString());
        if (Environment.GetEnvironmentVariable("PROVE_KEEP") is { Length: > 0 })
            Console.Error.WriteLine("smt: " + tmp);
        var psi = new ProcessStartInfo(z3, [tmp]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        // Both pipes drain at once: a full stderr pipe would stall z3.
        var errors = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (Environment.GetEnvironmentVariable("PROVE_KEEP") is not { Length: > 0 })
            File.Delete(tmp);

        var problems = new List<string>();
        var answered = new HashSet<int>();
        bool sat = false;
        // A z3 built for Windows ends its lines with \r\n.
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith('#'))
                continue;
            // Anything else starting with # isn't an answer; questions left
            // without one fail the run below.
            if (!int.TryParse(lines[i].AsSpan(1), out int index) || index < 0 || index >= _obligations.Count)
                continue;
            var o = _obligations[index];
            string answer = i + 1 < lines.Length ? lines[i + 1].Trim() : "";
            if (answer is "unsat" or "sat" or "unknown")
                answered.Add(index);
            if (answer == "unsat")
                continue;
            if (answer == "sat")
            {
                sat = true;
                string model = "";
                int j = i + 2;
                while (j < lines.Length && !lines[j].StartsWith('#')) model += lines[j++].Trim() + " ";
                problems.Add($"{o.What} at {o.Where}" + (Describe(model) is { Length: > 0 } shown ? $" when {shown}" : ""));
            }
            else
                problems.Add($"{o.What} at {o.Where}: z3 says {answer}");
        }
        // Every question must have its answer, or z3 stopped partway (killed,
        // out of memory) and the ones it never reached would pass unchecked.
        // z3 exits with 1 even then, for get-value after unsat ("model is not
        // available"), so that is the one error allowed.
        string odd = string.Join("\n", lines.Where(l => l.StartsWith("(error") && !l.Contains("model is not available")));
        if (answered.Count != _obligations.Count || odd.Length > 0)
            return $"z3 failed: {answered.Count} of {_obligations.Count} answered\n{odd}\n{errors.Result}".TrimEnd();
        Refuted = sat;
        return problems.Count == 0 ? "proved" : string.Join("\n       ", problems.Distinct());
    }

    // A field's object in a counterexample, by name (an input, or one met
    // in a field: Link#1); those named are shown after the inputs.
    readonly HashSet<int> _mentioned = new();
    string ObjectName(BigInteger id)
    {
        if (id.IsZero)
            return "null";
        for (int k = 0; k < _regions.Count; k++)
            if (_regions[k].IsObject && IdOf(k).K == (ulong)id)
            {
                _mentioned.Add(k);
                return _regions[k].Name.StartsWith("in_", StringComparison.Ordinal) ? _regions[k].Name[3..] : _regions[k].Name;
            }
        return "an object not modelled";
    }

    // A region's bytes in a model, as one number (little-endian).
    static BigInteger MemValue(string model, string fn, int size)
    {
        BigInteger v = 0;
        for (int k = size - 1; k >= 0; k--)
        {
            var b = System.Text.RegularExpressions.Regex.Match(model, $@"\(\({fn} (?:\(_ bv{k} 64\)|#x{k:x16})\) #x([0-9a-f]+)\)"); // z3 writes the index either way
            v = (v << 8) | (b.Success ? Convert.ToByte(b.Groups[1].Value, 16) : 0);
        }
        return v;
    }

    string Describe(string model)
    {
        _mentioned.Clear();
        // ((v #x80000000) (w #x0000000000000001))
        var parts = new List<string>();
        bool inputs = _inputs.Count + _spanInputs.Count + _objectInputs.Count + _choiceInputs.Count + _nullInputs.Count > 0;
        var nulls = _nullInputs.Where(n => model.Contains($"({n}_null true)", StringComparison.Ordinal)).ToHashSet();
        foreach (string n in nulls)
            parts.Add($"{n[3..]} = null");
        foreach (var (name, slot, bits) in _inputs)
        {
            int at = model.IndexOf("(" + name + " ", StringComparison.Ordinal);
            if (at < 0) continue;
            int start = at + name.Length + 2, end = model.IndexOf(')', start);
            string lit = model[start..end].Trim();
            // z3 writes #x.. or #b..; (_ bvN W) is valid SMT-LIB too. Anything
            // else is shown as z3 wrote it rather than guessed.
            if (Literal(lit) is not BigInteger k) { parts.Add($"{name[3..]} = {lit}"); continue; }
            string shown = slot.Type is null ? $"{(slot.Signed ? Smt.Sx((ulong)k, bits) : (ulong)k)} (0x{(ulong)k:X})" : Shown(k, slot with { Bits = bits });
            parts.Add($"{name[3..]} = {shown}");
        }
        foreach (var (name, layout) in _objectInputs)
        {
            if (nulls.Contains(name))
                continue;
            BigInteger v = 0;
            for (int k = layout.Size - 1; k >= 0; k--)
            {
                var b = System.Text.RegularExpressions.Regex.Match(model, $@"\(\({name}_mem (?:\(_ bv{k} 64\)|#x{k:x16})\) #x([0-9a-f]+)\)"); // z3 writes the index either way
                v = (v << 8) | (b.Success ? Convert.ToByte(b.Groups[1].Value, 16) : 0);
            }
            parts.Add($"{name[3..]} = {Shown(v, new Slot(0, 8 * layout.Size, false) { Type = layout.Type })}");
        }
        // An input of several types: the one it is, and its fields.
        foreach (var (name, id) in _choiceInputs)
        {
            var lit = System.Text.RegularExpressions.Regex.Match(model, $@"\({System.Text.RegularExpressions.Regex.Escape(id)} (#x[0-9a-f]+|#b[01]+)\)");
            if (!lit.Success || Literal(lit.Groups[1].Value) is not BigInteger k)
                continue;
            int region = Enumerable.Range(0, _regions.Count).FirstOrDefault(r => _regions[r].IsObject && IdOf(r).K == (ulong)k, -1);
            if (region < 0)
            {
                parts.Add($"{name[3..]} = null");
                continue;
            }
            Layout l = _regions[region].Fields;
            parts.Add($"{name[3..]} = {TypeShort(l.Type)} {Shown(MemValue(model, $"obj{region}_mem", l.Size), new Slot(0, 8 * l.Size, false) { Type = l.Type })}");
        }
        // Objects met in fields that the fields above name, as they were.
        var described = new HashSet<int>();
        while (_mentioned.FirstOrDefault(k => !described.Contains(k) && _poolMem.ContainsKey(k), -1) is int obj and >= 0)
        {
            described.Add(obj);
            Layout l = _regions[obj].Fields;
            parts.Add($"{_regions[obj].Name} = {Shown(MemValue(model, $"obj{obj}_mem", l.Size), new Slot(0, 8 * l.Size, false) { Type = l.Type })}");
        }
        foreach (var (name, elem, spanMem, spanStart) in _spanInputs)
        {
            if (nulls.Contains(name))
                continue;
            var len = System.Text.RegularExpressions.Regex.Match(model, $@"\({name}_len #x([0-9a-f]+)\)");
            if (!len.Success) continue;
            int n = Convert.ToInt32(len.Groups[1].Value, 16);
            var bytes = new List<string>();
            long total = (long)n * elem;
            for (int k = 0; k < Math.Min(total, 16); k++)
            {
                var b = spanStart is null
                    ? System.Text.RegularExpressions.Regex.Match(model, $@"\(\({spanMem} (?:\(_ bv{k} 64\)|#x{k:x16})\) #x([0-9a-f]+)\)") // z3 writes the index either way
                    : System.Text.RegularExpressions.Regex.Match(model, System.Text.RegularExpressions.Regex.Escape(SpanByte((name, elem, spanMem, spanStart), k)).Replace(@"\ ", @"\s+") + @"\s+#x([0-9a-f]+)\)");
                bytes.Add(b.Success ? b.Groups[1].Value.ToUpperInvariant() : "??");
            }
            string from = "";
            if (spanStart is not null && System.Text.RegularExpressions.Regex.Match(model, $@"\({spanStart} #x([0-9a-f]+)\)") is { Success: true } st)
                from = $" from byte {Convert.ToUInt64(st.Groups[1].Value, 16)} of {spanMem[3..^4]}'s memory";
            parts.Add($"{name[3..]} = {n} items{from} [{string.Join(" ", bytes)}{(total > 16 ? " ..." : "")}]");
        }
        // Nothing shown: a spec without inputs gets no text (Z3's model then
        // names only the prover's own functions); one with inputs of a kind
        // not shown here gets the model as Z3 wrote it.
        return parts.Count > 0 ? string.Join(", ", parts) : inputs ? model.Trim() : "";
    }

    // A span input's k-th byte as SMT: in its own memory, or from its start
    // in memory it shares.
    static string SpanByte((string Name, int ElemBytes, string Mem, string Start) sp, int k)
        => sp.Start is null ? $"({sp.Mem} (_ bv{k} 64))" : $"({sp.Mem} (bvadd {sp.Start} (_ bv{k} 64)))";

    // A field as its code names it: C#'s <Total>k__BackingField and F#'s
    // Total@ are Total.
    static string FieldShown(string name)
        => name.StartsWith('<') && name.IndexOf('>') is > 0 and int end ? name[1..end] : name.TrimEnd('@');

    static BigInteger? Literal(string lit)
    {
        if (lit.StartsWith("#x")) return BigInteger.Parse("0" + lit[2..], System.Globalization.NumberStyles.HexNumber);
        if (lit.StartsWith("#b")) return lit[2..].Aggregate(BigInteger.Zero, (v, c) => (v << 1) | (c - '0'));
        if (lit.StartsWith("(_ bv") && BigInteger.TryParse(lit[5..].Split(' ')[0], out BigInteger k)) return k;
        return null;
    }

    // A value as its type has it: a bool, an enum's name, a struct's or
    // object's fields.
    string Shown(BigInteger v, Slot slot)
    {
        if (slot.Kind == 'o')
            return ObjectName(v);
        if (slot.Type == "Boolean")
            return v.IsZero ? "false" : "true";
        if (slot.Type is { } t && world.EnumNames.TryGetValue(t, out var names))
        {
            // Its constants are kept sign-extended to 64 bits.
            BigInteger sv = slot.Signed && slot.Bits > 0 && v >= BigInteger.One << (slot.Bits - 1) ? v - (BigInteger.One << slot.Bits) : v;
            ulong key = sv.Sign < 0 ? unchecked((ulong)(long)sv) : (ulong)sv;
            return names.TryGetValue(key, out string n) ? $"{n} ({sv})" : sv.ToString();
        }
        if (slot.Type is { } lt && _layouts.TryGetValue(lt, out Layout l) && l is not null)
            return l.Fields.Count == 0 ? "{ }" : "{ " + string.Join(", ", l.Fields.Select(fl =>
                $"{FieldShown(fl.Name)} = {Shown((v >> (8 * fl.Offset)) & ((BigInteger.One << fl.Slot.Bits) - 1), fl.Slot)}")) + " }";
        if (slot.Signed && slot.Bits > 0 && v >= BigInteger.One << (slot.Bits - 1))
            v -= BigInteger.One << slot.Bits;
        return v.ToString();
    }
}
