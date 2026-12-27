---
title: Keep the mistakes
index: 5
---

# Step 4: keep the mistakes

So far the quiz checks an answer, prints "right" or "no", and forgets it. In this step it
also remembers every wrong answer, and lists them all when the quiz ends:

```text
1 of 3 right
Mistakes:
  38 + 8 = 46, not 0
  12 + 5 = 17, not 9
```

Try it first. The box below already holds three answers: `0`, `5` and `9`. Press **Run quiz**
and look for the two lines under **Mistakes**. Then change `9` to `17`, which is the right
answer to the third question, and run it again.

<div class="wasm-runner not-prose" data-wasm-runner="../../wasm/" data-exercise="Quiz" data-stdin="0&#10;5&#10;9&#10;">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>What you should see</summary>

The first run lists two mistakes, the first and the third question. The second run lists only
the first one, `38 + 8 = 46, not 0`, because the third answer is now right.

</details>

## Why the answers are lost now

The quiz reads every answer into the same buffer, a fixed space for 32 characters. We chose
that in [step 2](read-answers.html#reuse-one-buffer) so that the program doesn't use more
memory with every question. The price is that each new answer is written over the one before:

```text
 the player types     the buffer holds
 0                    0
 5                    5        the 0 is gone
 9                    9        the 5 is gone
```

When the quiz ends, only the last answer is left. To print a list of mistakes, we have to
save each wrong answer somewhere else before we read the next one.

What exactly should we save? One line of the report, such as `38 + 8 = 46, not 0`, needs
three numbers: the two in the question and the player's answer. We can work out the `46`
again by adding. So we save three numbers per mistake, and turn them into text only when we
print them. That way we don't have to keep any text at all.

## Make a place for the mistakes

First describe one mistake: a small type with three numbers in it. Then make an array of six
of them. The quiz has six questions, and each one can go wrong at most once, so six places
are always enough.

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

The type is a **struct**, and that matters here. An array of structs holds the numbers
themselves, side by side in one piece of memory. If `Mistake` were a class, the array would
hold only references, and every wrong answer would create one more object. Nothing frees such
an object in zero mode until the program ends. With a struct we create one array at the start,
and saving a mistake creates nothing.

## Put the quiz in a function

In [step 5](another-round.html) two players take turns, so we want to be able to run the whole
quiz twice. Move the code that asks the questions into a function, called `Play` in C# and
`play` in F#. It starts like this:

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs start -->
```csharp
static int Play()
{
    s_seed = 2026;
    int wrong = 0;
    // Each answer is read into this; nothing is allocated per question.
    Span<char> buffer = stackalloc char[32];
    int right = 0, asked = 0;
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs start -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let play () =
    seed <- 2026u
    let mutable wrong = 0
```

The program calls this function once when it starts. Step 5 shows that code, because there it
calls it twice.

Two lines are new:

- Setting the seed back to `2026` makes the number generator start again from the same place,
  so every player gets the same questions.
- `wrong` counts the mistakes so far. It also says where the next mistake goes. With no
  mistakes it is 0, and the first mistake goes into place 0. Then it is 1, and the second goes
  into place 1.

<div class="lang-text" data-lang="csharp">

After these lines comes the loop from step 3, unchanged except for the part shown next.

</div>

<div class="lang-text" data-lang="fsharp">

The F# buffer stays where it was in step 3, outside the function.

</div>

## Save a wrong answer

<div class="lang-text" data-lang="csharp">

Find the `else` in step 3 that prints `no, it's ...`. It runs exactly when the player gives a
wrong number, so this is the place to save it. Three things happen now: print the message, copy
the three numbers into the next free place, and add one to `wrong`.

</div>

<div class="lang-text" data-lang="fsharp">

In step 3, `ask` told the quiz only *that* an answer was wrong. To save the mistake, the quiz
also needs to know *what* the player answered. So the `Wrong` case now carries a number:

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs outcome -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
type Outcome =
    | Right
    | Wrong of answer: int64
    | Skipped
    | EndOfInput
```

At the end of `ask`, put the player's number in it. The only change is `Wrong value` where
step 3 had `Wrong`:

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs wrong -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
else
    printfn "no, it's %d" (a + b)
    Wrong value
```

Now add a function inside `play` that saves one mistake. It copies the three numbers into the
next free place and adds one to `wrong`:

</div>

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

Last, call it. The loop that asks the questions is the one from step 3. In its `Wrong` case,
take the number out, save the mistake, and go on to the next question:

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs loop -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let rec quiz i right asked =
    if i > Questions then
        right, asked
    else
        let a = next 50
        let b = next 50
        match ask i a b with
        | EndOfInput -> right, asked
        | Right -> quiz (i + 1) (right + 1) (asked + 1)
        | Wrong answer ->
            remember a b answer
            quiz (i + 1) right (asked + 1)
        | Skipped -> quiz (i + 1) right (asked + 1)
```

</div>

Here is what the program holds after each of the three answers. The second answer is right, so
it changes the buffer but not the saved mistakes:

```text
 answer   buffer   saved mistakes               wrong
 0        0        (38, 8, 0)                     1
 5        5        (38, 8, 0)                     1
 9        9        (38, 8, 0)  (12, 5, 9)         2
```

The first mistake is still there after two more reads, because we copied its numbers out of
reach of the buffer.

## Print the report

When the questions are over, print the score and then the mistakes. Always make this loop stop
at `wrong`, not at the end of the array. The places after `wrong` were never filled in, so
they would print as `0 + 0 = 0, not 0`.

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

The last line gives the score back to the code that called the function. This step doesn't use
it yet; step 5 does.

<details class="lesson">
<summary>Question: the second player makes no mistakes. Will they see the first player's?</summary>

No. The array still holds the first player's numbers, but `wrong` starts at 0 again each time
the function is called. The report prints only the first `wrong` places, which is none of them.
If the second player does make a mistake, it is written over the first player's.

</details>

<a id="run-locally"></a>

## Run it on your machine

The complete program is one file, in [C#](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/test/fixtures/temporarydocs/Quiz.cs)
or [F#](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/test/fixtures/temporarydocs/Quiz.fs).
Copy it into `Program.cs` or `Program.fs` in your [Quiz project](index.html#before-you-start).
It already contains the code for step 5 too. That code does nothing while `Players` is 1, so
leave `Players` as it is for now.

Then run it, and answer `0`, `5` and `9`. After the third answer, end the input: press Ctrl-D on
Linux or macOS, or Ctrl-Z and then Enter on Windows.

```bash
dotnet run
```

```text
6 questions. An empty answer skips one.
Q1: 38 + 8 = 0
no, it's 46
Q2: 5 + 0 = 5
right
Q3: 12 + 5 = 9
no, it's 17
Q4: 2 + 43 = 
(end of input)
1 of 3 right
Mistakes:
  38 + 8 = 46, not 0
  12 + 5 = 17, not 9
```

## What you learned

- A buffer you reuse holds only the latest value. Copy out what you need before the next read.
- Save the smallest thing that is enough: here three numbers, not a line of text.
- When you know the most you can ever need, one array made at the start is enough.

Next, [play another round](another-round.html): two players, two reports, and a table that the
program needs only for a moment.
