---
title: Build on the quiz
index: 7
---

# Build on the quiz

Here are three small projects that extend the [two-player quiz](another-round.html) from step 5. Each one
says what to build and how to check it, and has a solution you can open when you want it. Use your own
Quiz project, with `Questions` and `Players` both set to 2.

## 1. Print both scores at the end

The two reports are far apart on the screen. After the line `Perfect scores: ...`, print both scores
together, first player first:

```text
Perfect scores: 1
Scores: 1, 2
```

Before you write it, think about what the program has to keep until the end. Is it the mistakes, the score
table, or something smaller?

To check it, answer `0`, `5`, `46`, `5`. The last line should be `Scores: 1, 2`. Then answer `46`, `5`, `0`,
`5`, and it should be `Scores: 2, 1`.

<details class="lesson">
<summary>Solution</summary>

Only the two numbers. They are already in `first` and `second`, so add one line after the line that prints
the perfect scores:

```csharp no-sample
Console.WriteLine($"Scores: {first}, {second}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="one line added to Quiz.fs in an exercise"
printfn "Scores: %d, %d" first second
```

For more than two players, make an array with one place per player before the first turn, and store each
score in it.

</details>

## 2. Remember the best score

Everything the quiz knows is lost when the program ends. Save the best score in a file, `quiz-best.txt`, so
that the next run can compare with it:

- When the program starts, read the file. If there is no file yet, the best score is 0.
- When the program ends, write the higher of the two scores, but only if it is better than the best score
  so far. Print `New best: 2`.
- If the file holds something that isn't a score, say so and don't change the file. It may be somebody
  else's file.

To check it, play a perfect round and look in the file: it holds `2`. Play a worse round, and it still holds
`2`. Then write `oops` into the file and play once more. You should see a message, and the file should still
hold `oops`.

<details class="lesson">
<summary>Solution</summary>

Add two functions. The first reads the file and returns `-1` if it doesn't hold a score. The second writes
a new best score:

```csharp no-sample
const string BestFile = "quiz-best.txt";

// 0 when there is no file yet, -1 when it doesn't hold a score.
static int ReadBest()
{
    if (!File.Exists(BestFile))
        return 0;
    string text = File.ReadAllText(BestFile);
    if (int.TryParse(text, out int best)
        && best >= 0 && best <= Questions)
        return best;
    Console.WriteLine($"{BestFile} doesn't hold a score");
    return -1;
}

static void SaveBest(int best, int score)
{
    if (best < 0 || score <= best)
        return;
    if (File.TryWriteAllText(BestFile, score.ToString()))
        Console.WriteLine($"New best: {score}");
    else
        Console.WriteLine($"couldn't write {BestFile}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="two functions added to Quiz.fs in an exercise"
let BestFile = "quiz-best.txt"

// 0 when there is no file yet, -1 when it doesn't hold a score.
let readBest () =
    if not (File.Exists BestFile) then
        0
    else
        match Int32.TryParse(File.ReadAllText BestFile) with
        | true, best when best >= 0 && best <= Questions -> best
        | _ ->
            printfn "%s doesn't hold a score" BestFile
            -1

let saveBest best score =
    if best >= 0 && score > best then
        if File.TryWriteAllText(BestFile, string score) then
            printfn "New best: %d" score
        else
            printfn "couldn't write %s" BestFile
```

Call the first before the first turn, and the second after both turns:

```csharp no-sample
int best = ReadBest();
int first = Play();
if (Players == 2)
{
    int second = Play();
    int perfect = PerfectScores(first, second);
    Console.WriteLine($"Perfect scores: {perfect}");
    SaveBest(best, Math.Max(first, second));
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the end of Quiz.fs, changed in an exercise"
let best = readBest ()
let first = play ()
if Players = 2 then
    let second = play ()
    let perfect = perfectScores first second
    printfn "Perfect scores: %d" perfect
    saveBest best (max first second)
```

`File.ReadAllText` creates a string that stays in memory until the program ends. The program reads the file
only once, so there is nothing to improve here.

`TryWriteAllText` returns `false` when it can't write the file, for example because the folder is read-only.
`ReadAllText` has no such result: if the file exists but can't be read, it throws, and the program stops with
a message. [Recover from errors](../../errors/recover-from-errors.html) shows how a program can go on
after that.

</details>

## 3. Build the quiz for another computer

You don't need a Windows computer to make a Windows program, or a Linux computer to make a Linux program.
Without changing the code, build the quiz for both:

```bash
dotnet build -p:ZeroTarget=linux-x64
dotnet build -p:ZeroTarget=win-x64
```

To check it, look for these two files. Each one needs a computer of its own kind to run on:

```text
bin/Debug/zero03/linux-x64/Quiz
bin/Debug/zero03/win-x64/Quiz.exe
```

If you have such a computer, copy the file there and play a round. Nothing else has to be installed on it.
[Build for several targets](../../platforms/build-for-another-target.html#build-for-several-targets) shows how to make both with
one command.

## Where to go next

You now know the basics. These pages continue from here:

- [Reclaim temporary objects in a loop](../../memory/temporary/temporary-scopes.html) has more on temporary
  scopes: how to keep a string that was made inside one, and what the build can check.
- [Pass values between tasks or fibers](../../guides/concurrency/use-channels.html) shows how two parts of a
  program run in turns and send each other values, for example the scores of a running quiz.
- [Find a route on a changing map](../../memory/collections/road-map.html) is a larger example. Its data is added
  and removed one piece at a time while the program runs.
- [From .NET](../../from-dotnet/index.html) helps you move a program you already have.
