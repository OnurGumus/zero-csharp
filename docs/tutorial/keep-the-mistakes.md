---
title: Keep the mistakes
index: 4
---

# Step 4: keep the mistakes

The quiz now prints a report. Try `0`, `5` and `9` for the first three sums.
Which two lines should appear under **Mistakes**? Change the last answer to
`17` and run it again. Should the first mistake change?

<div class="wasm-runner not-prose" data-wasm-runner="../wasm/" data-exercise="Quiz" data-stdin="0&#10;5&#10;9&#10;">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>Check your prediction</summary>

Both `38 + 8 = 46, not 0` and `12 + 5 = 17, not 9` appear in the first report.
Correcting the third answer removes only the second line. The first line still
contains `0`, even though the quiz has reused the input buffer twice.

</details>

## Choose a lifetime

Each read overwrites the last answer. The report needs the two numbers in
the question and the player's answer. All three are already numbers, so
save them together as a value and format the line when you print it.

Can we put the mistakes in a [temporary scope](../how-to/memory/temporary-scopes.html)
that ends after each answer? That would lose the first mistake before we
print the report. Keep the mistakes outside that calculation. In step 5
we'll use `Temporary.Open()` for a table we can discard immediately.

## Make room for six mistakes

A player can get at most one answer wrong per question. Create one array
with that many slots. Both languages store the three numbers directly in
each slot.

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs keep -->
```csharp
struct Mistake
{
    public int A, B;
    public long Answer;
}

static readonly Mistake[] mistakes = new Mistake[Questions];
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs keep -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
[<Struct>]
type Mistake = { A: int; B: int; Answer: int64 }

let mistakes = Array.zeroCreate<Mistake> Questions
```

## Record a wrong answer

Move one player's quiz into a function called `Play` in C# or `play` in F#.
Set the seed back to 2026 and start a counter named `wrong` at zero
inside the function. It tells us both how many mistakes we have and
where to write the next one.

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs record -->
```csharp
else
{
    Console.WriteLine($"no, it's {a + b}");
    mistakes[wrong] = new Mistake
    {
        A = a, B = b, Answer = value
    };
    wrong++;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs record -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let remember a b answer =
    mistakes[wrong] <- { A = a; B = b; Answer = answer }
    wrong <- wrong + 1
```

<div class="lang-text" data-lang="fsharp">

Change the `Wrong` case to `Wrong of answer: int64`. Return `Wrong value`
from `ask`. In the quiz loop, match `Wrong answer` and call
`remember a b answer` before asking the next question. A skip still
advances the question without recording a mistake.

</div>

```text
Answer    Input buffer     Saved mistakes             wrong
0         [0]              [(38, 8, 0)]                   1
5         [5]              [(38, 8, 0)]                   1
9         [9]              [(38, 8, 0), (12, 5, 9)]       2
```

## Print the report

Read only the first `wrong` slots. Format each line from its saved
numbers. Return the score so that the caller can use it in the next step.

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs report -->
```csharp
Console.WriteLine($"{right} of {asked} right");
if (wrong > 0)
    Console.WriteLine("Mistakes:");
for (int i = 0; i < wrong; i++)
{
    Mistake m = mistakes[i];
    Console.Write($"  {m.A} + {m.B} = {m.A + m.B}");
    Console.WriteLine($", not {m.Answer}");
}
return right;
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs report -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
printfn "%d of %d right" right asked
if wrong > 0 then printfn "Mistakes:"
for i in 0 .. wrong - 1 do
    let m = mistakes[i]
    printfn "  %d + %d = %d, not %d" m.A m.B (m.A + m.B) m.Answer
right
```

<details class="lesson">
<summary>What happens if the next player gets everything right?</summary>

The next call starts with `wrong` equal to zero. Even if the array still
contains old numbers, the report reads no slots. The first new mistake
will overwrite slot zero.

</details>

<details class="lesson" id="run-locally">
<summary>Run locally with the complete C# or F# program</summary>

Use the [Quiz project](index.html#before-you-start) for this step.

Copy the complete [C# file](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/test/fixtures/temporarydocs/Quiz.cs)
or [F# file](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/test/fixtures/temporarydocs/Quiz.fs)
into `Program.cs` or `Program.fs`. Leave `Players` at 1. The file includes
the two-player calculation for the next step. Build and try step 3's answers.

```bash
dotnet build
printf 'abc\n  46 \n\xc3\xa9\xf0\x9f\x98\x80\n\xff\xc3(\n7\n1234567890123456789012345678901234567890\n17\r\n\n35' \
  | bin/Debug/zero03/Quiz
```

In PowerShell, use the answers file instead ([Before you start](index.html#before-you-start)).

The output ends with the list:

```text
3 of 5 right
Mistakes:
  5 + 0 = 5, not 7
```

</details>

## Play again

[Play another round](another-round.html) in the same process and use
a temporary scope to count perfect scores.
