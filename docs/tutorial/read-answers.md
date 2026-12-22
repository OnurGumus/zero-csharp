---
title: Read the answers
index: 2
---

# Step 2: read the answers

Now the quiz asks. It prints a question, waits for the player to type an answer, and says whether the
answer is right. At the end it prints a score, such as `1 of 3 right`.

The box below holds three answers, one per line: `46`, `seven` and `5`. Press **Run quiz**. Then change
`seven` to `5` and run it again.

<div class="wasm-runner not-prose" data-wasm-runner="../wasm/" data-exercise="QuizStep2" data-stdin="46&#10;seven&#10;5&#10;">Run the complete sample locally below if JavaScript is unavailable.</div>

<details class="lesson">
<summary>What you should see</summary>

The first run gives **1 of 3**. The word `seven` is used as the answer to question 2, and it is wrong. The
last line, `5`, is then the answer to question 3, where `17` was expected.

The second run gives **2 of 3**. In both runs the quiz prints question 4, finds no more answers, and
stops. Question 4 isn't counted.

</details>

## Reuse one buffer

On .NET you would read an answer with `Console.ReadLine()`. It returns a new string every time. That
works in zero mode too, but nothing removes the string afterwards, so a program that runs for a long
time would grow with every line it reads.

The quiz needs each answer only until it has checked it. So it makes one place for an answer, with room
for 32 characters, and reads every answer into that same place. Such a place is called a **buffer**:

<!-- sample: samples/QuizStep2.cs buffer -->
```csharp
// Each answer is read into this; nothing is allocated per question.
Span<char> buffer = stackalloc char[32];
int right = 0, asked = 0;
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each answer is read into this, made once: nothing is allocated per
// question. A span can't be a module-level value, so the array is.
let buffer: char[] = Array.zeroCreate 32
```

<div class="lang-text" data-lang="csharp">

There are two new things in the line that makes the buffer:

- `stackalloc char[32]` makes room for 32 characters on the **stack**. The stack is the memory where a
  method keeps its local variables. It is given back automatically when the method returns, so nothing
  is left behind.
- `Span<char>` is the type of the variable. A **span** points at characters that are stored somewhere
  else, and knows how many there are. You can read and write `buffer[0]`, `buffer[1]` and so on, as with
  an array.

The other line starts two counters: `right` for correct answers and `asked` for questions that got an
answer.

</div>

<div class="lang-text" data-lang="fsharp">

This is an ordinary array, made once when the program starts. It stays in memory until the program
ends, but there is only one of it, however many answers the player gives.

The comment mentions a **span**. That is a value that points at characters stored somewhere else. F#
doesn't allow one at the top level of a file, so the program keeps the array there and makes a span from
it when it needs one. You will see that in the next piece of code.

</div>

## Ask and wait

For each question, print it, then read one line into the buffer:

<!-- sample: samples/QuizStep2.cs ask -->
```csharp
// Console.Write shows the prompt at once, before the program
// waits for the answer.
Console.Write($"Q{i}: {a} + {b} = ");
int length = In.ReadLine(buffer);
if (length < 0)
{
    Console.WriteLine();
    Console.WriteLine("(end of input)");
    break;
}
asked++;
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs ask -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The answer to one question, or None at the end of the input.
let ask i a b =
    // printf shows the prompt at once, before the program waits.
    printf "Q%d: %d + %d = " i a b
    let length = In.ReadLine(Span<char>(buffer))
    if length < 0 then
        printfn ""
        printfn "(end of input)"
        None
    else
        Some(min length buffer.Length)
```

<div class="lang-text" data-lang="csharp">

This goes inside the `for` loop from step 1, in place of the line that printed the sum.

</div>

`Console.Write` and `printf` print the question without ending the line, so the player types on the
same line. As on .NET, the text is visible at once, before the program starts to wait.

`In.ReadLine` reads the answer. `In` is a class in zero mode's own library for reading input. You give
it the buffer, and it does two things: it writes the typed characters into the buffer, and it returns
how many characters the line had. The Enter key itself isn't counted.

<div class="lang-text" data-lang="fsharp">

`In.ReadLine` wants a `Span<char>`, not an array. `Span<char>(buffer)` makes a span that points at our
array and knows that it has 32 places. It doesn't copy the array.

</div>

When there is no more input, `In.ReadLine` returns `-1`. This happens when the player presses Ctrl-D
(Ctrl-Z and Enter on Windows), or when the answers come from a file and the file ends. The quiz then
stops asking.

## Check the answer

The buffer always has 32 places, but the answer `46` fills only two of them. First take just the part
that was typed, then turn it into a number and compare:

<!-- sample: samples/QuizStep2.cs check -->
```csharp
ReadOnlySpan<char> answer = buffer.Slice(0, Math.Min(length, buffer.Length));
if (Str.TryParse(answer.Trim(), out long value) && value == a + b)
{
    right++;
    Console.WriteLine("right");
}
else
{
    Console.WriteLine($"no, it's {a + b}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs check -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Whether the answer in the buffer is a + b. Says which, as it checks.
let check length a b =
    let answer = ReadOnlySpan<char>(buffer, 0, length)
    let mutable value = 0L
    if Str.TryParse(answer.Trim(), &value) && value = int64 (a + b) then
        printfn "right"
        true
    else
        printfn "no, it's %d" (a + b)
        false

let rec quiz i right asked =
    if i > Questions then
        right, asked
    else
        let a = next 50
        let b = next 50
        match ask i a b with
        | None -> right, asked
        | Some length ->
            let gained = if check length a b then 1 else 0
            quiz (i + 1) (right + gained) (asked + 1)
```

<div class="lang-text" data-lang="csharp">

- `buffer.Slice(0, ...)` gives a shorter span: it starts at the beginning of the buffer and covers only
  the characters that were typed. It copies nothing.
- `Math.Min` protects against a line that is longer than the buffer. `In.ReadLine` returns the full
  length of the line, for example 40, but the buffer holds only the first 32 characters. Asking for 40
  of 32 characters would be an error. Step 3 handles long lines better.
- `answer.Trim()` leaves out spaces at both ends, again without copying.
- `Str.TryParse` reads a number from the characters. It returns `false` if they aren't a number, so
  `seven` ends in the `else` part. `Str` is another class from zero mode's own library.

</div>

<div class="lang-text" data-lang="fsharp">

In `check`:

- `ReadOnlySpan<char>(buffer, 0, length)` is a span that covers only the characters that were typed. It
  copies nothing. `ask` already made sure that `length` isn't more than the buffer holds, with
  `min length buffer.Length`: for a line of 40 characters, `In.ReadLine` returns 40, but the buffer
  holds only the first 32. Step 3 handles long lines better.
- `answer.Trim()` leaves out spaces at both ends, again without copying.
- `Str.TryParse` reads a number from the characters and puts it in `value`. It returns `false` if they
  aren't a number, so `seven` ends in the `else` part. `Str` is another class from zero mode's own
  library. It has several versions of `TryParse` that differ only in the type of `value`, so you have to
  pass `&value` yourself. F#'s usual `let ok, value = ...` form can't choose between them.

`quiz` is the loop. F# has no `break` to leave a `for` loop early, so the function calls itself for the
next question and passes the two counts along. It stops when the questions or the answers run out.

</div>

When the loop is over, print the score:

<!-- sample: samples/QuizStep2.cs score -->
```csharp
Console.WriteLine($"{right} of {asked} right");
```

<div class="fs-alt"></div>

<!-- sample: samples/QuizStep2.fs score -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let right, asked = quiz 1 0 0
printfn "%d of %d right" right asked
```

<a id="what-does-a-span-remember"></a>

## A span is not a copy

There is one thing to be careful about when you reuse a buffer. `answer` doesn't contain the characters
`46`. It only points at the first two places of the buffer. When the next answer is read, those places
change:

```text
                         buffer[0]   buffer[1]
 after reading 46            4           6
 after reading 17            1           7
                             ^-----------^
                             answer points here both times
```

If you still had the old `answer` after the second read, it would show `17`. In this step that isn't a
problem, because the quiz has finished with an answer before it reads the next one. It becomes a problem
in [step 4](keep-the-mistakes.html), where the quiz has to remember wrong answers until the end.

<a id="run-locally"></a>

## Run it on your machine

The complete program is one file, in [C#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep2.cs)
or [F#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/QuizStep2.fs). Copy it into
`Program.cs` or `Program.fs` in your [Quiz project](index.html#before-you-start), then run it:

```bash
dotnet run
```

Answer `46`, `5`, `seventeen` and `45`. Then end the input: press Ctrl-D on Linux or macOS, or Ctrl-Z
and then Enter on Windows.

```text
Q1: 38 + 8 = 46
right
Q2: 5 + 0 = 5
right
Q3: 12 + 5 = seventeen
no, it's 17
Q4: 2 + 43 = 45
right
Q5: 27 + 8 = 
(end of input)
3 of 4 right
```

If the answers come from a file, nobody types them, so they don't appear on the screen. Each result then
follows its question on the same line: `Q1: 38 + 8 = right`.

## What you learned

- `In.ReadLine` reads into a buffer that you made, so reading many lines doesn't use more memory.
- A span points at characters stored somewhere else. Making one, shortening it or trimming it copies
  nothing.
- When the buffer is used again, every span that points at it shows the new content.

Next, [handle bad input](handle-bad-input.html): a typing mistake such as `seven` shouldn't count as a
wrong answer.
