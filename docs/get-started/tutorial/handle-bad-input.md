---
title: Handle bad input
index: 4
---

# Step 3: handle bad input

In [step 2](read-answers.html), typing `seven` counted as a wrong answer. That isn't fair to the player:
it was a typing mistake, not a wrong sum. In this step the quiz asks the same question again when the
answer isn't a number. An empty line now skips the question.

The box below holds the same three answers as in step 2: `46`, `seven` and `5`. Press **Run quiz** and
compare the score. Then delete the word `seven`, so that the line is empty, and run it again.

<div class="wasm-runner not-prose" data-wasm-runner="../../wasm/" data-exercise="QuizStep3" data-stdin="46&#10;seven&#10;5&#10;">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>What you should see</summary>

In the first run, `seven` isn't a number, so the quiz asks question 2 again. The next line, `5`, answers
it correctly. The score is **2 of 2**.

In the second run, the empty line skips question 2. A skipped question still counts as asked. The `5` is
then the answer to question 3, where it is wrong. The score is **1 of 3**.

</details>

<a id="decide-when-to-advance"></a>

## Decide what each answer means

After reading a line, the quiz has to choose between asking again and going on to the next question:

| The player gives | The quiz |
|---|---|
| no more input (Ctrl-D, or the file ended) | stops |
| a line longer than 32 characters | asks the same question again |
| something that isn't a number | asks the same question again |
| an empty line | prints `skipped` and goes on |
| a number | prints `right` or `no, it's ...` and goes on |

<div class="lang-text" data-lang="csharp">

In step 2, each question was asked exactly once. Now it can be asked several times, so its code goes into
a loop of its own, inside the `for` loop:

</div>

<div class="lang-text" data-lang="fsharp">

In step 2, `ask` read one line and `check` compared it. Now `ask` does both. It returns only when it has
a result that the quiz can count, and the new type `Outcome` lists the four possible results. The
function `check` is gone:

</div>

<!-- sample: samples/QuizStep3.cs loop -->
```csharp
while (true)
{
    Console.Write($"Q{i}: {a} + {b} = ");
    int length = In.ReadLine(buffer);
    if (length < 0)
    {
        Console.WriteLine();
        Console.WriteLine("(end of input)");
        asked--;
        goto Done;
    }
    // A line longer than the buffer returns its full length; the
    // buffer holds only its start, so ask again.
    if (length > buffer.Length)
    {
        Console.Write($"that's {length} characters; ");
        Console.WriteLine($"answers are at most {buffer.Length}");
        continue;
    }

    ReadOnlySpan<char> answer = buffer.Slice(0, length).Trim();
    if (answer.Length == 0)
    {
        Console.WriteLine("skipped");
        break;
    }
    if (!long.TryParse(answer, out long value))
    {
        Console.WriteLine($"\"{answer}\" isn't a number");
        continue;
    }

    if (value == a + b)
    {
        right++;
        Console.WriteLine("right");
    }
    else
    {
        Console.WriteLine($"no, it's {a + b}");
    }
    break;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep3.fs loop -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
type Outcome =
    | Right
    | Wrong
    | Skipped
    | EndOfInput

// Asks until the answer is a number, empty, or the input ends.
let rec ask i a b =
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        EndOfInput
    // A line longer than the buffer returns its full length; the buffer
    // holds only its start, so ask again.
    elif length > buffer.Length then
        printf "that's %d characters; " length
        printfn "answers are at most %d" buffer.Length
        ask i a b
    else
        let answer = ReadOnlySpan<char>(buffer, 0, length).Trim()
        let mutable value = 0L
        if answer.Length = 0 then
            printfn "skipped"
            Skipped
        elif not (Int64.TryParse(answer, &value)) then
            printfn "\"%s\" isn't a number" (answer.ToString())
            ask i a b
        elif value = int64 (a + b) then
            printfn "right"
            Right
        else
            printfn "no, it's %d" (a + b)
            Wrong
```

<div class="lang-text" data-lang="csharp">

Three words decide what happens next:

- `continue` starts the `while` loop again, so the same question is printed once more.
- `break` leaves the `while` loop, and the `for` loop goes on to the next question.
- `goto Done` leaves both loops at once, when there is no more input. The label `Done:` stands before the
  line that prints the score. C# has no other short way to leave two loops together.

`asked` is now increased before the `while` loop, so that a question counts once even if it is printed
three times. That is why the end-of-input case takes one away again: the player never answered that
question.

</div>

<div class="lang-text" data-lang="fsharp">

To ask again, `ask` calls itself with the same question. In every other case it returns an `Outcome`, and
the loop in `quiz` decides what to count:

<!-- sample: samples/QuizStep3.fs quiz -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let rec quiz i right asked =
    if i > Questions then
        right, asked
    else
        let a = next 50
        let b = next 50
        match ask i a b with
        | EndOfInput -> right, asked
        | Right -> quiz (i + 1) (right + 1) (asked + 1)
        | Wrong | Skipped -> quiz (i + 1) right (asked + 1)
```

</div>

The next three sections look at the new cases.

### The line is too long

The buffer holds 32 characters. If the player types 40, `In.ReadLine` puts the first 32 in the buffer and
returns 40, the full length of the line. It throws the other 8 characters away, so they don't appear as
the answer to the next question.

That is why the program compares `length` with `buffer.Length`. If `length` is larger, the buffer holds
only the start of what the player typed. Using that part would be a mistake: the start of a long number
is a different number, and it could even be right by accident.

### The line is empty

`Trim()` leaves out spaces at both ends. If nothing remains, the player pressed Enter without an answer,
and the quiz goes on.

An empty line is not the same as the end of the input. For an empty line, `In.ReadLine` returns `0`. At
the end of the input it returns `-1`.

### The answer isn't a number

`long.TryParse` in C# and `Int64.TryParse` in F# return `false`. The message shows the player what they typed.

<div class="lang-text" data-lang="csharp">

The message contains `{answer}`, which is a span. `Console.WriteLine` copies the characters from the input
buffer directly to the output buffer, so this creates no string either.

</div>

<div class="lang-text" data-lang="fsharp">

`printfn` can't print a span, so the message uses `answer.ToString()`. That creates a new string, and in
zero mode it stays in memory until the program ends. For a few typing mistakes this doesn't matter. In a
program that must leave nothing behind, print the span itself with `Console.Write`.

</div>

<a id="try-a-line-that-wont-fit"></a>

## Try a line that is too long

Replace the answers in the box at the top of the page with these two lines, and run it:

```text
1234567890123456789012345678901234567890
46
```

The first line has 40 characters. The quiz prints this:

```text
6 questions. An empty answer skips one.
Q1: 38 + 8 = that's 40 characters; answers are at most 32
Q1: 38 + 8 = right
Q2: 5 + 0 = 
(end of input)
1 of 1 right
```

The end of the long line didn't become an answer. The second read starts with the second line, `46`.

<a id="run-locally"></a>

## Run it on your machine

The complete program is one file, in [C#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep3.cs)
or [F#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep3.fs). Copy it into
`Program.cs` or `Program.fs` in your [Quiz project](index.html#before-you-start), then run it:

```bash
dotnet run
```

Answer `46`, `seven` and `5`, press Enter once more without typing anything, and then end the input
(Ctrl-D, or Ctrl-Z and Enter on Windows):

```text
6 questions. An empty answer skips one.
Q1: 38 + 8 = 46
right
Q2: 5 + 0 = seven
"seven" isn't a number
Q2: 5 + 0 = 5
right
Q3: 12 + 5 = 
skipped
Q4: 2 + 43 = 
(end of input)
2 of 3 right
```

## Try unusual input

A player can also paste text that you didn't expect: an emoji, or bytes that aren't text at all. The quiz
should survive that. This command sends nine lines of such input to the program that `dotnet run` built.
It works in Bash, and on Windows in Git Bash, which comes with Git for Windows:

```bash
printf 'abc\n  46 \n\xc3\xa9\xf0\x9f\x98\x80\n\xff\xc3(\n7\n1234567890123456789012345678901234567890\n17\r\n\n35' \
  | bin/Debug/zero03/Quiz
```

PowerShell has no `printf`. There, download the same input as
[an answers file](index.html#before-you-start).

```text
6 questions. An empty answer skips one.
Q1: 38 + 8 = "abc" isn't a number
Q1: 38 + 8 = right
Q2: 5 + 0 = "é😀" isn't a number
Q2: 5 + 0 = "��(" isn't a number
Q2: 5 + 0 = no, it's 5
Q3: 12 + 5 = that's 40 characters; answers are at most 32
Q3: 12 + 5 = right
Q4: 2 + 43 = skipped
Q5: 27 + 8 = right
Q6: 38 + 36 = 
(end of input)
3 of 5 right
```

Look at the second line for question 2. `In.ReadLine` expects UTF-8, the usual way to store text as bytes.
Bytes that aren't valid UTF-8 become `�`, the character that .NET also uses for this. The program never
sees a broken character, and it treats the line like any other text that isn't a number.

## What you learned

- `In.ReadLine` tells you about a line that didn't fit: the length it returns is larger than the buffer.
- `-1` means that there is no more input, and `0` means an empty line.
- `TryParse` returns `false` for text that isn't a number, so no exception is needed.

Next, [keep the mistakes](keep-the-mistakes.html): the quiz remembers every wrong answer and lists them
all at the end.
