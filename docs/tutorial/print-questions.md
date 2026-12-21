---
title: Print the questions
index: 1
---

# Step 1: print the questions

The quiz asks the player to add two numbers. In this first step the program doesn't ask anything yet.
It makes six sums and prints them with their answers, so that we can see they are right:

```text
6 questions:
Q1: 38 +  8 =  46
Q2:  5 +  0 =   5
Q3: 12 +  5 =  17
Q4:  2 + 43 =  45
Q5: 27 +  8 =  35
Q6: 38 + 36 =  74
```

Press **Run quiz** to run it here. Then run it a second time and compare the questions.

<div class="wasm-runner not-prose" data-wasm-runner="../wasm/" data-exercise="QuizStep1">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>What you should see</summary>

Both runs print the same six questions, starting with `38 + 8`. The next section shows why.

</details>

## Make the same questions every time

A quiz normally asks random questions. For this tutorial it is easier if every run asks the same ones.
Then the answers are always `46`, `5`, `17`, `45`, `35` and `74`, and you can compare your output with
the output on these pages.

So the program makes its own numbers with a small formula. It keeps one number, called the **seed**.
Each call to `Next` (`next` in F#) computes a new seed from the old one and turns it into a number
from 0 up to, but not including, `limit`. The seed always starts at 2026, so the numbers that follow
are always the same:

<!-- sample: samples/QuizStep1.cs numbers -->
```csharp
const int Questions = 6;

static uint s_seed = 2026;

// The same questions every run, so a file of answers fits them.
static int Next(int limit)
{
    s_seed = s_seed * 1103515245 + 12345;
    return (int)((s_seed >> 16) % (uint)limit);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep1.fs numbers -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
[<Literal>]
let Questions = 6

let mutable seed = 2026u

// The same questions every run, so a file of answers fits them.
let next limit =
    seed <- seed * 1103515245u + 12345u
    int ((seed >>> 16) % uint limit)
```

You don't need to understand the formula. `1103515245` and `12345` are fixed numbers that make the
results look random. The multiplication quickly gets too big for a `uint`. That is fine: the extra
high digits are dropped and the program goes on, as in ordinary .NET code.

## Print them in columns

Now ask for two numbers per question and print them. `Next(50)` gives a number from 0 to 49:

<!-- sample: samples/QuizStep1.cs main -->
```csharp
public static int Main()
{
    Console.WriteLine($"{Questions} questions:");
    for (int i = 1; i <= Questions; i++)
    {
        int a = Next(50), b = Next(50);
        // Each hole is formatted straight into the output buffer: no string is
        // built. {a,2} pads to two characters, so the columns line up.
        Console.WriteLine($"Q{i}: {a,2} + {b,2} = {a + b,3}");
    }
    return 0;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep1.fs main -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
printfn "%d questions:" Questions
for i in 1 .. Questions do
    let a = next 50
    let b = next 50
    // %2d pads to two characters, so the columns line up.
    printfn "Q%d: %2d + %2d = %3d" i a b (a + b)
```

<div class="lang-text" data-lang="csharp">

Both pieces go inside the program's class. The code is the same as you would write on .NET. The `2` in
`{a,2}` means "use at least two characters", so `8` is printed with a space before it and the plus
signs line up. `{a + b,3}` uses at least three characters.

</div>

<div class="lang-text" data-lang="fsharp">

The code is the same as you would write on .NET. `%2d` means "a whole number that uses at least two
characters", so `8` is printed with a space before it and the plus signs line up. `%3d` uses at least
three characters.

</div>

<a id="format-the-lines"></a>

## What printing costs in memory

The code looks like .NET code, but it does less work underneath, and this is the first place where the
missing garbage collector matters.

<div class="lang-text" data-lang="csharp">

On .NET, `$"Q{i}: ..."` can create a new string object for every line, and the garbage collector
removes those strings later. In zero mode nothing removes them, so a program that prints for hours
would fill the memory. For this reason `Console.WriteLine` here doesn't build a string at all. It
writes each part of the line directly into a fixed output buffer, a piece of memory that it uses again
for the next line. Printing with `Console.WriteLine($"...")` therefore leaves nothing behind, however
many lines you print.

This works for numbers, `bool`, `char` and strings, with a width such as `{x,5}` or `{x,-5}`, and with a
format such as `{x:D4}` or `{price:F2}`. [Format text](../how-to/text/format-text.html) lists them all.

</div>

<div class="lang-text" data-lang="fsharp">

On .NET, `printfn` creates a new string for every line, and the garbage collector removes it later. In
zero mode nothing removes such a string, so `printfn` builds the line in temporary memory and gives
that memory back before it returns. A little still stays behind: the F# compiler creates some small
objects at the place where you call `printfn`. For this step that is 1.4 KB in total. Building each line
as an ordinary string would leave 13 KB.

For a program that prints a few lines and ends, 1.4 KB doesn't matter. For a program that prints for
hours it adds up. There, print the parts one at a time with `Console.Write`, which writes directly into
a fixed output buffer and leaves nothing behind:

```fsharp no-sample no-check reason="a fragment: one line of the loop, written another way"
Console.Write "Q"
Console.Write i
Console.WriteLine ": "
```

[Format text](../how-to/text/format-text.html) shows more ways to print from F#.

</div>

<a id="run-locally"></a>

## Run it on your machine

The complete program is one file, in [C#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep1.cs)
or [F#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep1.fs). Copy it into
`Program.cs` or `Program.fs` in your [Quiz project](index.html#before-you-start), then run it:

```bash
dotnet run
```

You should see the seven lines from the top of this page.

Now make a change of your own. Ask for only two questions:

```csharp no-sample
const int Questions = 2;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="two lines of QuizStep1.fs, changed for the exercise"
[<Literal>]
let Questions = 2
```

Run it again. It prints the first two sums from before, `38 + 8` and `5 + 0`, because the seed still
starts at 2026. Change `Questions` back to `6` before the next step.

## What you learned

- Ordinary code that computes and prints works in zero mode as it does on .NET.
- Nothing removes unused objects, so it matters whether a line of code creates one.
- `Console.WriteLine($"...")` in C# prints without creating a string.

Next, [read the answers](read-answers.html): the quiz asks each question and waits for the player.
