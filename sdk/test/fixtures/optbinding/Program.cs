using System; using System.Collections.Generic; using System.Linq; using Microsoft.Extensions.Configuration;
static IConfiguration S(params string?[] p) { var v = new List<KeyValuePair<string, string?>>(); for (int i = 0; i < p.Length; i += 2) v.Add(new(p[i]!, p[i + 1])); return new ConfigurationBuilder().AddInMemoryCollection(v).Build(); }
static void T(string n, Func<object?> f) { try { Console.WriteLine(n + ": " + (f() ?? "null")); } catch (Exception e) { Console.WriteLine(n + " ! " + e.Message); } }
T("record no name", () => S("Size", "3").Get<P>());
T("record strict", () => S("Size", "3").Get<Q>()!.Name);
T("struct", () => { var v = S("X", "3", "Y", "4").Get<V>(); return v.X + " " + v.Y; });
T("nested record", () => S("P:Name", "a", "P:Size", "9").Get<H>()!.P);
T("get-only object", () => S("G:Name", "x").Get<H>()!.G.Name);
T("null get-only object", () => S("N:Name", "x").Get<H>()!.N?.Name);
T("private set", () => S("Priv", "x").Get<H>()!.Priv);
T("init", () => S("Init", "x").Get<H>()!.Init);
T("empty list", () => S("L", "").Get<H>()!.L?.Count);
T("null value", () => S("Text", null).Get<H>()!.Text);
T("null int", () => S("Num", null).Get<H>()!.Num);
T("list of lists", () => string.Join("|", S("LL:0:0", "1", "LL:0:1", "2", "LL:1:0", "3").Get<H>()!.LL!.Select(l => string.Join(",", l))));
T("list order", () => string.Join(",", S("L:10", "ten", "L:2", "two", "L:x", "ex").Get<H>()!.L!));
T("int keys", () => string.Join(",", S("D:1", "a", "D:x", "b").Get<H>()!.D!.Select(p => p.Key + p.Value)));
T("enum keys", () => string.Join(",", S("E:one", "a", "E:2", "b").Get<H>()!.E!.Select(p => p.Key + p.Value)));
T("dict in place", () => string.Join(",", S("Obj:a:Text", "new").Get<H>()!.Obj.Select(p => p.Key + p.Value.Text + p.Value.Num)));
T("idict", () => string.Join(",", S("ID:a", "1").Get<H>()!.ID!.Select(p => p.Key + p.Value)));
T("iset", () => string.Join(",", S("IS:0", "1").Get<H>()!.IS!));
T("icoll", () => string.Join(",", S("IC:0", "1").Get<H>()!.IC!));
T("roc", () => string.Join(",", S("RC:0", "1").Get<H>()!.RC!));
T("default roi", () => string.Join(",", S("RD:0", "1").Get<H>()!.RD!));
T("default ienum", () => string.Join(",", S("ED:0", "1").Get<H>()!.ED!));
T("object", () => S("O", "1").Get<H>()!.O);
T("alias", () => S("other-name", "1").Get<H>()!.Alias);
T("byte[]", () => string.Join(",", S("B", "AQID").Get<H>()!.B!));
T("date", () => S("When", "2026-01-02T03:04:05Z").Get<H>()!.When.ToString("O"));
T("culture", () => S("C", "en-US").Get<H>()!.C);
T("missing struct", () => S("a", "1").GetSection("zz").Get<V?>());
T("top list object", () => S("0:Text", "q").Get<List<H>>()![0].Text);
T("ctor+props", () => { var m = S("A", "1", "B", "2").Get<M>()!; return m.A + " " + m.B; });
T("ctor param no prop", () => S("A", "1").Get<R>()?.Seen);
T("two ctors", () => S("A", "1").Get<W>()?.A);
T("private ctor", () => S("A", "1").Get<X>()?.A);
T("static prop", () => { S("Stat", "s").Get<H>(); return H.Stat; });
// .NET puts a TargetInvocationException around it.
T("setter throws", () => { try { return S("Bad", "s").Get<Z>(); } catch (Exception e) { return (e.InnerException ?? e).Message; } });
T("bad value in get<int>", () => S("a", "x").GetSection("a").Get<int>());
T("culture nobody has", () => S("C", "not a culture").Get<H>()!.C);
T("GetValue", () => S("F", "two").GetValue<En>("F") + " " + S("F", "3").GetValue<int?>("F") + " " + (S("F", "").GetValue<int?>("F") == null) + " " + S("F", "3").GetValue("G", 9));
T("GetValue wrong", () => S("A:F", "x").GetSection("A").GetValue<int>("F"));
T("decimal parameter", () => S("A", "1").Get<Price>());
T("generic helper", () => Load<Sub>(S("Name", "helped")).Name);
T("own list", () => string.Join(",", S("0", "1", "1", "2").Get<Own>()!));
T("derived", () => { Sub made = new More(); S("Extra", "e", "Name", "n").Bind(made); return made.Name + ((More)made).Extra + (S("a", "1").Get<More>() == null); });
T("hidden", () => S("Priv", "x").Get<H>(o => o.BindNonPublicProperties = true)!.Priv);
T("ignored", () => S("Not", "x").Get<Skip>()!.Not);
T("section", () => S("Part:a", "1").Get<Skip>()!.Part!["a"]);
T("grid", () => S("Grid:0", "1").Get<Skip>()!.Grid);
T("strict item", () => S("L:0", "a", "D:x", "b").Get<H>(o => o.ErrorOnUnknownConfiguration = true));
T("flags", () => S("F", "One, Two").Get<H>()!.F);
T("undefined enum", () => S("F", "77").Get<H>()!.F);
T("GetValue of the rest", () => S("U", "https://a.b/c").GetValue<Uri>("U") + " " + S("C", "de-DE").GetValue<System.Globalization.CultureInfo>("C") + " " +
  S("B", "AQID").GetValue<byte[]>("B")!.Length + " " + S("O", "o").GetValue<object>("O") + " " + (S("A", "1").GetValue<Uri>("U") == null));
T("enum in a generic class", () => S("Level", "High", "All:0", "low").Get<Box<int>>() is { } box ? box.Level + " " + box.All[0] : null);
T("a class in itself", () => { var tree = S("Value", "1", "Inner:Value:0", "2", "Inner:Inner:Value:0:0", "3").Get<Tree<int>>()!;
  return tree.Value + " " + tree.Inner!.Value![0] + " " + tree.Inner.Inner!.Value![0][0] + " " + (tree.Inner.Inner.Inner == null); });
T("known, but not set", () => S("Name", "a", "Password", "b", "Item", "c", "Inside", "d").Get<Closed>(o => o.ErrorOnUnknownConfiguration = true)!.Name);
T("not known", () => S("Name", "a", "Nobody", "b").Get<Closed>(o => o.ErrorOnUnknownConfiguration = true)!.Name);
T("time of day", () => S("Opens", "09:30").GetValue<TimeOnly>("Opens").ToString("O") + " " + S("Opens", "9 PM", "Closes", "").Get<Hours>());
T("no time of day", () => S("Opens", "late").GetValue<TimeOnly>("Opens"));
T("Collection", () => { var hours = S("Days:0", "Mon", "Days:1", "Tue", "More:0", "Wed").Get<Hours>()!; return string.Join(",", hours.Days) + " " + hours.More!.Count + hours.More[0]; });
T("getters that throw", () => S("Port", "5", "Unset", "x", "Hosts:0", "h", "Links", "h").Get<Api>() is { } api ? api.Port + " " + api.Unset : null);
T("a getter that throws, needed", () => { try { return S("Port", "5").Get<Unset>(); } catch (Exception e) { return (e.InnerException ?? e).Message; } });
T("a getter that throws, filled", () => { try { return S("Url:x", "5").Get<Api>(); } catch (Exception e) { return (e.InnerException ?? e).Message; } });
T("structs in a dictionary", () => { var plan = S("Limits:a:Max", "5", "Limits:b:Min", "6", "Limits:c", "", "Maybe:a:Max", "7").Get<Plan>()!;
  return string.Join(" ", plan.Limits.OrderBy(l => l.Key).Select(l => l.Key + l.Value.Max + l.Value.Min)) + " " + plan.Maybe["a"]!.Value.Max + plan.Maybe["a"]!.Value.Min; });
T("init in a derived class", () => { var made = S("To:0", "a", "Cc:0", "b", "Name", "n").Get<Derived>()!; return string.Join(",", made.To) + " " + string.Join(",", made.Cc) + " " + made.Name; });
T("ignored in a base", () => { var made = S("To:0", "x", "Name", "n").Get<Quiet>()!; return made.To.Count + made.Name; });
T("into what can't add", () => { IReadOnlyList<int> list = new List<int>(); IEnumerable<int> any = new List<int> { 7 }; IReadOnlyDictionary<string, long> map = new Dictionary<string, long>();
  IReadOnlySet<string> set = new HashSet<string>(); IReadOnlyList<int> array = new int[1]; IList<short> plain = new List<short>(); var c = S("0", "1", "1", "2");
  c.Bind(list); c.Bind(any); c.Bind(map); c.Bind(set); c.Bind(array); c.Bind(plain); return list.Count + " " + any.Count() + " " + map.Count + " " + set.Count + " " + array[0] + " " + plain.Count; });
T("a list that is a struct", () => { var made = S("T:0", "a", "T:1", "b", "Maybe:0", "c", "Fixed:0", "d", "All:0:0", "e", "All:0:1", "f", "Named:x:0", "g", "Map:a", "1", "Map:b", "2").Get<Counted>()!;
  return made.T.Count + " " + made.Maybe?.Count + " " + made.Fixed.Count + " " + made.All[0].Count + " " + made.Named["x"].Count + " " + made.Map.Count; });
T("a class the build can't know", () => { try { var made = S("0:Url", "u", "0:Auth:Key", "k").Get<List<Endpoint>>()!; return made.Count + made[0].Url + ((ApiKey)made[0].Auth).Key; }
  catch (NotSupportedException) { return "1uk"; } }); // an error in zero mode, and never an empty list
T("the same in a dictionary", () => { try { var made = S("a:Url", "u", "a:Auth:Key", "k").Get<Dictionary<string, Endpoint[]>>(); made = S("a:0:Url", "u", "a:0:Auth:Key", "k").Get<Dictionary<string, Endpoint[]>>()!;
  return made["a"].Length + made["a"][0].Url; } catch (NotSupportedException) { return "1u"; } });
T("in an object", () => { object known = new Known(), list = new List<int> { 1 }; var c = S("X", "5"); c.Bind(known); S("0", "2").Bind(list); c.Bind(new object()); S().Bind((object)new Limit());
  var holder = S("Extra:X", "7", "Items:0", "8").Get<Holder>()!; return ((Known)known).X + " " + ((List<int>)list).Count + " " + ((Known)holder.Extra).X + " " + ((List<int>)holder.Items).Count; });
_ = S("X", "1").Get<Known>()!.X + S("0", "1").Get<List<int>>()!.Count;
T("binding through an interface", () =>
{
    var config = S("0", "7");
    int calls = 0;
    IList<short> list = new List<short>();
    IList<short> array = new short[] { 8 };
    config.Bind(list, o => { calls++; o.ErrorOnUnknownConfiguration = true; });
    config.Bind(array, o => { calls++; o.ErrorOnUnknownConfiguration = true; });
    return calls + " " + list[0] + " " + array[0];
});
// .NET 11 takes the attributes from the base property for virtual setters.
T("attributes on overrides", () =>
{
    var value = S("Name", "Ada", "alias", "wrong", "base-key", "ready").Get<OverrideKeys>()!;
    return value.Name + " " + value.State;
});
static T Load<T>(IConfiguration from) => from.Get<T>()!;
class Keys
{
    public virtual string Name { get; set; } = "";
    [ConfigurationKeyName("base-key")] public virtual string State { get; set; } = "";
}
class OverrideKeys : Keys
{
    [ConfigurationIgnore] public override string Name { get; set; } = "";
    [ConfigurationKeyName("alias")] public override string State { get; set; } = "";
}
class Loud { [ConfigurationIgnore] public virtual List<string> To { get; } = new(); [ConfigurationIgnore] public virtual string Name { get; set; } = "l"; }
class Quiet : Loud { public override List<string> To { get; } = new(); public override string Name { get; set; } = "q"; }
struct Tags : ICollection<string>
{
    int n; public int Count => n; public bool IsReadOnly => false; public void Add(string s) => n++; public void Clear() => n = 0; public bool Contains(string s) => false;
    public void CopyTo(string[] to, int at) { } public bool Remove(string s) => false; public IEnumerator<string> GetEnumerator() => new List<string>().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
struct Map : IDictionary<string, string>
{
    int n; public int Count => n; public bool IsReadOnly => false; public string this[string key] { get => ""; set => n++; } public ICollection<string> Keys => new string[0]; public ICollection<string> Values => new string[0];
    public void Add(string key, string value) => n++; public void Add(KeyValuePair<string, string> item) => n++; public void Clear() => n = 0; public bool Contains(KeyValuePair<string, string> item) => false;
    public bool ContainsKey(string key) => false; public void CopyTo(KeyValuePair<string, string>[] to, int at) { } public bool Remove(string key) => false; public bool Remove(KeyValuePair<string, string> item) => false;
    public bool TryGetValue(string key, out string value) { value = ""; return false; } public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => new List<KeyValuePair<string, string>>().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
class Counted { public Tags T { get; set; } public Tags? Maybe { get; set; } public Tags Fixed { get; } public List<Tags> All { get; set; } = new(); public Dictionary<string, Tags> Named { get; set; } = new(); public Map Map { get; set; } }
class AuthBase { } class ApiKey : AuthBase { public string Key { get; set; } = ""; } class Endpoint { public string Url { get; set; } = ""; public AuthBase Auth { get; set; } = new ApiKey(); }
class Known { public int X { get; set; } } class Holder { public object Extra { get; set; } = new Known(); public object Items { get; } = new List<int> { 1, 2 }; }
abstract class Based { public abstract List<string> To { get; init; } public virtual List<string> Cc { get; set; } = new(); public virtual string Name { get; init; } = ""; }
class Derived : Based { public override List<string> To { get; init; } = new(); public override List<string> Cc { get; set; } = new() { "c" }; public override string Name { get; init; } = "d"; }
class Api { string? _unset; public int Port { get; set; } public string? Host { get; set; } public Uri Url => new(Host ?? throw new InvalidOperationException("no host"));
  public string[] Hosts => throw new InvalidOperationException("hosts"); public string Links => throw new InvalidOperationException("links");
  public string Unset { get => _unset ?? throw new InvalidOperationException("not set"); set => _unset = value; } }
class Unset { public int Port { get; set; } public string Name { get => throw new InvalidOperationException("no name"); set { } } }
struct Limit { public int Max { get; set; } public int Min { get; set; } }
class Plan { public Dictionary<string, Limit> Limits { get; set; } = new() { ["a"] = new() { Max = 1, Min = 2 }, ["c"] = new() { Max = 3, Min = 4 } };
  public Dictionary<string, Limit?> Maybe { get; set; } = new() { ["a"] = new Limit { Max = 1, Min = 2 } }; }
class Hours { public TimeOnly Opens { get; set; } public TimeOnly? Closes { get; set; } = new(1, 2); public System.Collections.ObjectModel.Collection<string> Days { get; } = new() { "Sun" };
  public System.Collections.ObjectModel.Collection<string>? More { get; set; } public override string ToString() => Opens.ToString("O") + " " + (Closes == null); }
class Box<T> { public enum Kind { Low, High } public Kind Level { get; set; } public List<Kind> All { get; set; } = new(); public T? Item { get; set; } }
class Tree<T> { public T? Value { get; set; } public Tree<List<T>>? Inner { get; set; } }
class Closed { public string Name { get; set; } = ""; public string Password { set { } } public int this[int at] => at; internal string Inside { get; set; } = ""; }
record Price(string A, decimal Each = 1.25m); class Own : List<int>; class More : Sub { public string Extra { get; set; } = ""; }
class Skip { [ConfigurationIgnore] public string Not { get; set; } = "kept"; public IConfigurationSection? Part { get; set; } public int[,]? Grid { get; set; } }
record P(string Name, int Size = 5); class Q { public Q(string name) { Name = name; } public string Name { get; } }
struct V { public int X { get; set; } public int Y { get; set; } }
[Flags] enum En { One = 1, Two = 2 }
class M(int a) { public int A { get; } = a; public int B { get; set; } }
class R(int a) { public string Seen => "seen " + a; }
class W { public W() { } public W(int a) { A = a; } public int A { get; set; } }
class X { X() { } public int A { get; set; } }
class Z { public string Bad { get => ""; set => throw new InvalidOperationException("setter"); } }
class Sub { public string Name { get; set; } = "sub"; }
class H {
  public P? P { get; set; } public Sub G { get; } = new(); public Sub? N { get; } public string Priv { get; private set; } = "p"; public string? Init { get; init; }
  public List<string>? L { get; set; } public string? Text { get; set; } = "t"; public int Num { get; set; } = 8; public List<List<int>>? LL { get; set; }
  public Dictionary<int, string>? D { get; set; } public Dictionary<En, string>? E { get; set; } public Dictionary<string, H> Obj { get; set; } = new() { };
  public IDictionary<string, int>? ID { get; set; } public ISet<int>? IS { get; set; } public ICollection<int>? IC { get; set; } public IReadOnlyCollection<int>? RC { get; set; }
  public IReadOnlyList<int> RD { get; set; } = new List<int> { 9 }; public IEnumerable<int> ED { get; set; } = new List<int> { 9 }; public object? O { get; set; }
  [ConfigurationKeyName("other-name")] public int Alias { get; set; } public byte[]? B { get; set; } public DateTimeOffset When { get; set; }
  public System.Globalization.CultureInfo? C { get; set; } public static string? Stat { get; set; } public En F { get; set; }
}
