# Finding a Zero API

Paths below start at the zero-csharp repository root. For online guides,
replace `docs/` with `https://onurgumus.github.io/zero-csharp/` and
`.md` with `.html`. In a checkout, follow each `<!-- sample: ... -->`
marker to the full example and its imports. For a specific diagnostic,
search its number in `docs/` and `sdk/ZeroCSharp.Sdk/Sdk/`.

Older tags keep the guides in other folders of `docs/`. Find one by its file
name, for example `git ls-files 'docs/**/query-data.md'`. If the name
isn't there either, search `docs/` for the topic.

## Porting and libraries

- Start with `docs/from-dotnet/check-compatibility.md` and
  `docs/from-dotnet/what-to-use-instead.md`. A clean checker report
  covers source compatibility. Run the native application on the same
  inputs to compare output, error handling and memory.
- Ordinary `List<T>` and `Dictionary<TKey,TValue>` work. Implement
  `IEquatable<T>` for struct keys. Start Zero queries with `.AsQuery()`.
  Check `docs/memory/collections/query-data.md` and `docs/from-dotnet/limits.md`
  before assuming .NET LINQ, variance or boxing behavior.
- For optional packages see `docs/guides/packages/optional-libraries.md`.
  Keep app and library SDK versions compatible. For C calls, check the
  native ABI and pass blittable data. See `docs/guides/libraries/call-c-libraries.md`.
  Explain each C# unsafe block with `// SAFETY:` and F# unsafe calls
  with `[<Safety>]`.
- For embedded rules, use `ZeroCSharp.Script` and
  `docs/guides/zeroscript/run-zeroscript.md`. For standalone `.zs` files,
  `ZeroScript.Cli` supplies `zeroscript check` and `zeroscript run`.
  See `docs/guides/zeroscript/command-line.md`.

## Reflection and serialization

For SDK 0.27.0's experimental reflection, set
`<ZeroReflection>Automatic</ZeroReflection>` in the executable and import
`Zero.Reflection`. The SDK supplies the assembly. Query closed reference
types directly, e.g. `Reflect.GetProperties<Order>()`. For dynamic queries
register every exact runtime type via a direct query or `ReflectAttribute`.
Missing candidates may cause ZERO034 at build time or
`NotSupportedException` at runtime. Native reflection also disables loop
specialization. See `docs/guides/generated-code/use-reflection.md`.

For a known shape, consider `docs/guides/generated-code/walk-a-type-without-reflection.md`.
For JSON and XML use the generators described in
`docs/guides/formats/serialize-json.md` and `docs/guides/formats/serialize-xml.md`.

## F# and concurrency

Read `docs/fsharp/fsharp-features.md` for the supported FSharp.Core
subset. In repeated work, prefer `Console.Write` for direct output or
`Arena.Sprintf` for arena text. Native `printf` calls can allocate every
iteration. Bind a stack-allocated span separately, outside loops and
exception handlers. Never return it from its allocating function.

See `docs/fsharp/fsharp-async-and-agents.md`,
`docs/guides/concurrency/use-async-and-await.md`,
`docs/guides/concurrency/use-fibers.md` and
`docs/guides/concurrency/use-channels.md` for waits and channels. Check
`docs/errors/clean-up-after-an-error.md` for cleanup across a throw.
Use `docs/errors/check-at-build-time.md` for diagnostics and
`docs/errors/prove/prove-with-contracts.md` for verification.
