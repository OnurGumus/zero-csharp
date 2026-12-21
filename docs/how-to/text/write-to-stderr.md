---
title: Write errors to stderr
index: 7
---

# Write errors to stderr

Your program prints results, and sometimes it also has to say that something went wrong. If you write
both with `Console.WriteLine`, a user who runs `tool > results.txt` gets the warnings inside the
results file and sees nothing on the screen.

That is why every program has two outputs. **Standard output** is for the results, and
`Console.WriteLine` writes to it. **Standard error**, or stderr, is for messages about how the work
went. `Console.Error` writes to it. The `>` in the command above sends only standard output to the
file, so what you write to `Console.Error` still appears on the screen:

<!-- sample: samples/SmallConsoleError.cs error -->
```csharp
// The program's output goes to standard output; messages about
// how it went, to standard error, which a pipe or a > leaves on
// the terminal.
Console.WriteLine("out 0: the results");
Console.Error.Write("err 0: lines skipped: ");
Console.Error.WriteLine(skipped);
```

<div class="fs-alt"></div>

<!-- sample: samples/SmallConsoleError.fs error -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The program's output goes to standard output; messages about
// how it went, to standard error, which a pipe or a > leaves on
// the terminal.
printfn "out 0: the results"
eprintfn "err 0: lines skipped: %d" skipped
```

Run it without `>`, and both lines appear on the screen, in the order the program wrote them:

```text
out 0: the results
err 0: lines skipped: 2
```

Run it with `> results.txt`, and the screen shows only the second line. The first is in the file.

## Write the parts one at a time

`Console.Error.Write` takes the same values as `Console.Write`. The example writes the text and the
number in two calls, and there is a reason for that. `Console.WriteLine($"...")` creates no string,
but `Console.Error.WriteLine($"...")` does. In
[zero mode](../../concepts/glossary.html#zero-mode) there is no garbage collector, so by default the
string stays in memory until the program ends. One message doesn't matter. In a program that runs for
a long time and reports many errors, write the parts separately.

## The order of the two outputs

`Console.Error` shows its text at once. If you use the library's faster `Out.Write`, which collects
text before it sends it, `Console.Error` first sends what `Out` still holds. So the lines stay in
order on a screen:

```text
 Out.Write("a\n")    Out's buffer: "a\n"        terminal:
 Console.Error       Out's buffer written ───►  a
   .WriteLine("b")   then "b\n" to stderr ───►  b
```

## Related calls

- `Console.SetError(writer)` sends `Console.Error` to a `TextWriter` of your choice.
- `Console.Out` is a `TextWriter` for standard output, for code that wants one as an argument.
- `Console.OpenStandardError()` gives a `Stream`, for bytes.

DOS and the Commodore 64 have only one output. There `Console.Error` writes to the screen, as
`Console.WriteLine` does.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The example is `samples/SmallConsoleError.cs` and `samples/SmallConsoleError.fs`.
