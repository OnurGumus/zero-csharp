---
title: Write a program in Sharp
index: 1
---

# Write a program in Sharp

Sharp is a small expression language in the ML family - the family of OCaml,
SML, Haskell and F# - and it is one of the source notations zero compiles. If
you know an ML, the surface will be familiar:

- a program is a sequence of definitions, each ended by a period:
  `double x = multiply x 2.` (`logic` may be written before the name; `cycle`
  marks a recursive definition);
- a definition body is an expression: numbers, text in double quotes, names,
  application by juxtaposition (`double 3`), and `local x = e in e'` for a
  binding;
- `match` picks a branch by pattern:
  `match n, when 0 then 1, otherwise n close.` - `when` starts a branch, `then`
  separates the pattern from the body, `otherwise` is the fallback, and `close`
  ends the match;
- the arithmetic words are ordinary words: `add`, `subtract`, `multiply`,
  `divide`, `equal`, `lessThan`, `greaterThan`, `and`, `or`.

Two things are Sharp's own, not an ML's:

- *Forms.* A Sharp program is a fixed set of forms, not free syntax. A form
  the projection does not know is refused by name, with its file and line - it
  is never reinterpreted as something else.
- *Conditions, not only exceptions.* An ML raises an exception, which unwinds
  to the nearest handler. Sharp names the raising and the recovery separately:
  `condition` (or `signal`) creates the condition, `with-handler` and
  `with-effect` install handlers, and a *restart* (`restart`, `invoke-restart`)
  is a named recovery point a handler can invoke - the handler chooses how to
  continue instead of unwinding past the raise. Records are a form too (`shape`
  declares one). The projection to zero refuses records and the condition
  family today; what it accepts is below.

A complete program:

```text
// Program.logic
logic double x = multiply x 2.
logic main = print (double 21).
```

`print` writes an integer and returns it; a `main` definition with no
parameters runs.

A `.fsproj` with `ZeroCSharp.Sdk` compiles Sharp files (`.holo`, `.logic`,
`.scale`) by projecting them to F# before `fsc` runs
(`sdk/ZeroCSharp.SharpProjector`), so everything on [Write a program in
F#](write-fsharp.html) applies to the projected code: one front end, two source
labels.

Add the file to the project as any other source, in the order it compiles:

```xml
<ItemGroup>
  <Compile Include="Program.logic" />
</ItemGroup>
```

The projection writes `let` and `let rec` definitions, application, `match`
with `when ... then` branches and an `otherwise` fallback, `local ... in`,
the arithmetic words as operators, and `print` as a `printfn` helper. A
definition needs no keyword: `double x = ...` is the same as
`logic double x = ...`.

Each projected file is an F# module named after its source file
(`Program.logic` becomes `module Program`), so a later source reaches its
definitions with `open Program` or a qualified name.

A form the projection cannot map is refused by name with the file and line,
never approximated: conditions and restarts, records, the stack `define`,
`control` and `apply`, `and` groups, and a shape pattern (F# has no function
pattern). The emitted F# is also checked against the subset zero supports, so a
construct zero cannot compile (`%A`, a synchronous `try ... with`, `typeof`,
the partial `System.IO` surface, ...) is refused before `fsc` sees it.