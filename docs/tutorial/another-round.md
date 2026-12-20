---
title: Play another round
index: 5
---

# Step 5: play another round

Two players answer the same two questions. We want a separate report for
each and one final number. **How many players got every question right?**

Start with the [complete step 4 program](keep-the-mistakes.html#run-locally)
in your local project. Set `Questions` to 2 and `Players` to 2. The code
below is already in the file. Predict what it prints before you run it.

## Give both players a turn

Each call starts the same sequence of questions with fresh counters.
Only the score comes back. The helper `PerfectScores` (`perfectScores` in F#)
is defined in the next section. The second player can overwrite the first
player's mistakes because the first report is already printed.

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs play -->
```csharp
public static void Main()
{
    int first = Play();
    if (Players == 2)
    {
        int second = Play();
        int perfect = PerfectScores(first, second);
        Console.WriteLine($"Perfect scores: {perfect}");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs play -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let first = play ()
if Players = 2 then
    let second = play ()
    let perfect = perfectScores first second
    printfn "Perfect scores: %d" perfect
```

## Give the calculation a temporary scope

Suppose we want a table showing how many players scored zero, one or two.
We need it just long enough to look up one number. Create it inside
`PerfectScores` (`perfectScores` in F#) and open a temporary scope
**before** allocating the array.

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.cs score -->
```csharp
static int PerfectScores(int first, int second)
{
    using var scope = Temporary.Open();
    var counts = new int[Questions + 1];
    counts[first] = counts[first] + 1;
    counts[second] = counts[second] + 1;
    return counts[Questions];
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Quiz.fs score -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
let perfectScores first second =
    use scope = Temporary.Open()
    let counts = Array.zeroCreate<int> (Questions + 1)
    counts[first] <- counts[first] + 1
    counts[second] <- counts[second] + 1
    counts[Questions]
```

Each score is an index from zero through `Questions`, so we need
`Questions + 1` slots. With two questions and scores of 1 and 2,
the table changes like this.

```text
                       score 0    score 1    score 2
Open and allocate          0          0          0
First player scores 1      0          1          0
Second player scores 2     0          1          1
Read the last slot                               1  -> return 1
Close the scope        all three slots can be reused
```

The function returns a number. On the way out, `using` or `use` closes
the scope. Zero reclaims the array before the caller prints the number.
The native SDK checks that the array doesn't escape. Returning the array
itself would leave the caller looking at storage Zero can already reuse.

The scope covers just the score table. Reading input, branching on
answers and printing reports stay outside. Putting the whole game in
the scope would hit `ZERO036` because the checker can't verify all those
operations. [See what the SDK checks](../how-to/memory/temporary-scopes.html#when-the-sdk-refuses-a-scope).

## Test both reports

Run `dotnet run`. Enter `0`, `5`, `46` and `5`, one per line.
The first player gets one wrong. The second gets both right.

```text
2 questions. An empty answer skips one.
Q1: 38 + 8 = no, it's 46
Q2: 5 + 0 = right
1 of 2 right
Mistakes:
  38 + 8 = 46, not 0
2 questions. An empty answer skips one.
Q1: 38 + 8 = right
Q2: 5 + 0 = right
2 of 2 right
Perfect scores: 1
```

- Different questions in round two? Check that each call starts the seed at 2026.
- A repeated mistake? Check that `wrong` starts at zero on **each** call.
- A perfect count of zero? Check that the lookup uses slot 2.

**Try a tie.** Enter `46`, `5`, `46`, `5`. Both players increment
the same slot. You should see `Perfect scores: 2` and no mistakes.
Then try two imperfect rounds. The final number should be zero.

Next, [keep a history](projects.html) of scores after the temporary table is gone.
