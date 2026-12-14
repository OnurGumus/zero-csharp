# Write a program in Sharp

Sharp is the notation of Prose: a small ML-style surface over the same core F#
compiles. A `.fsproj` with `ZeroCSharp.Sdk` compiles Sharp files (`.holo`,
`.logic`, `.scale`) by projecting them to F# before `fsc` runs
(`sdk/ZeroCSharp.SharpProjector`), so everything on [Write a program in
F#](write-fsharp.html) applies to the projected code, and the two are one front
end with two source labels.

```fsharp
// Program.logic
logic double x = multiply x 2.
logic main = print (double 21).
```

Add the file to the project as any other source, in the order it compiles:

```xml
<ItemGroup>
  <Compile Include="Program.logic" />
</ItemGroup>
```

The projection writes `let` and `let rec` definitions, application, `match`
with `when ... then` branches and an `otherwise` fallback, `local ... in`,
the arithmetic words (`add`, `subtract`, `multiply`, `divide`, `equal`,
`lessThan`, `greaterThan`, `and`, `or`) as operators, and `print` as a
`printfn` helper. A definition needs no keyword: `double x = ...` is the same
as `logic double x = ...`.

A form the projection cannot map is refused by name with the file and line,
never approximated: conditions and restarts, records, the stack `define`,
`control` and `apply`, `and` groups, and a shape pattern (F# has no function
pattern). The emitted F# is also checked against the subset zero supports, so a
construct zero cannot compile (`%A`, a synchronous `try ... with`, `typeof`,
the partial `System.IO` surface, ...) is refused before `fsc` sees it.
