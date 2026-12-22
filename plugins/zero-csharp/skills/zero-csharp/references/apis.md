# Finding a Zero API

Paths below start at the zero-csharp repository root. For online guides,
replace `docs/` with `https://onurgumus.github.io/zero-csharp/` and
`.md` with `.html`. In a checkout, follow each `<!-- sample: ... -->`
marker to the full example and its imports. For a specific diagnostic,
search its number in `docs/` and `sdk/ZeroCSharp.Sdk/Sdk/`.

## Porting and libraries

- Start with `docs/from-dotnet/check-compatibility.md` and
  `docs/from-dotnet/what-to-use-instead.md`. A clean checker report
  covers source compatibility. Run the native application on the same
  inputs to compare output, error handling and memory.
- Ordinary `List<T>` and `Dictionary<TKey,TValue>` work. Implement
  `IEquatable<T>` for struct keys. Start Zero queries with `.AsQuery()`.
  Check `docs/how-to/memory/query-data.md` and `docs/concepts/limits.md`
  before assuming .NET LINQ, variance or boxing behavior.
- For optional packages see `docs/how-to/libraries/optional-libraries.md`.
  Keep app and library SDK versions compatible. For C calls, check the
  native ABI and pass blittable data. See `docs/how-to/platforms/call-c-libraries.md`.
  Explain each C# unsafe block with `// SAFETY:` and F# unsafe calls
  with `[<Safety>]`.
- For embedded rules, use `ZeroCSharp.Script` and
  `docs/how-to/libraries/run-zeroscript.md`. For standalone `.zs` files,
  `ZeroScript.Cli` supplies `zeroscript check` and `zeroscript run`.
  See `docs/zeroscript/index.md`.

## Reflection and serialization

For SDK 0.27.0's experimental reflection, set
`<ZeroReflection>Automatic</ZeroReflection>` in the executable and import
`Zero.Reflection`. The SDK supplies the assembly. Query closed reference
types directly, e.g. `Reflect.GetProperties<Order>()`. For dynamic queries
register every exact runtime type via a direct query or `ReflectAttribute`.
Missing candidates may cause ZERO034 at build time or
`NotSupportedException` at runtime. Native reflection also disables loop
specialization. See `docs/how-to/libraries/use-reflection.md`.

For a known shape, consider `docs/how-to/libraries/walk-a-type-without-reflection.md`.
For JSON and XML use the generators described in
`docs/how-to/text/serialize-json.md` and `docs/how-to/text/serialize-xml.md`.

## F# and concurrency

Read `docs/how-to/fsharp/fsharp-features.md` for the supported FSharp.Core
subset. In repeated work, prefer `Console.Write` for direct output or
`Arena.Sprintf` for arena text. Native `printf` calls can allocate every
iteration. Bind a stack-allocated span separately, outside loops and
exception handlers. Never return it from its allocating function.

See `docs/how-to/fsharp/fsharp-async-and-agents.md`,
`docs/how-to/concurrency/use-async-and-await.md`,
`docs/how-to/concurrency/use-fibers.md` and
`docs/how-to/concurrency/use-channels.md` for waits and channels. Check
`docs/how-to/errors/clean-up-after-an-error.md` for cleanup across a throw.
Use `docs/how-to/errors/check-at-build-time.md` for diagnostics and
`docs/how-to/errors/prove-with-contracts.md` for verification.
