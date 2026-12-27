---
title: Play another round
index: 6
---

# Step 5: play another round

In this last step two players take turns in the same program. Each one answers two questions and gets a
report. At the end the program prints how many players got every question right:

```text
2 questions. An empty answer skips one.
Q1: 38 + 8 = 0
no, it's 46
Q2: 5 + 0 = 5
right
1 of 2 right
Mistakes:
  38 + 8 = 46, not 0
2 questions. An empty answer skips one.
Q1: 38 + 8 = 46
right
Q2: 5 + 0 = 5
right
2 of 2 right
Perfect scores: 1
```

To count the perfect scores, the program makes a small array that it needs for only a moment. You will
see how to give that memory back straight away, while the program is still running.

## Change two numbers

The browser box can't change the program, so this step runs on your machine. Start with the
[complete program from step 4](keep-the-mistakes.html#run-locally) in your Quiz project. It already
contains everything this page explains. Near the top of the file, change `Questions` to 2 and `Players`
to 2:

```csharp no-sample
const int Questions = 2;
static readonly int Players = 2;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="three lines of Quiz.fs, changed for this step"
[<Literal>]
let Questions = 2
let Players = 2
```

Then run it. Answer `0`, `5`, `46` and `5`, and compare with the output above:

```bash
dotnet run
```

## Give both players a turn

In step 4 we put the whole quiz into the function `Play` (`play` in F#), which returns the number of
right answers. Two turns are therefore two calls:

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

Both players get the same questions, because the function sets the seed back to 2026 each time. Both
start without mistakes, because it sets `wrong` back to 0.

There is still only one `mistakes` array. The second player's mistakes are written over the first
player's. That is fine, because the first report has already been printed. After a turn the program keeps
only one number, the score.

## Count the perfect scores

With two players, a simple comparison would be enough. We use a table instead, because it also works for
fifty players, and because it is a good example of memory that is needed for only a moment.

The table has one place for each possible score. With two questions, the possible scores are 0, 1 and 2,
so it needs three places, which is `Questions + 1`. For each player, add one to the place of that
player's score. The last place then says how many players got everything right:

```text
                              score 0    score 1    score 2
 make the table                  0          0          0
 the first player has 1          0          1          0
 the second player has 2         0          1          1   <- the answer
```

As soon as we have read that last number, the table is useless. On .NET the garbage collector would
remove it at some later time. In zero mode, an array you make with `new` normally stays until the program
ends. For one small table that doesn't matter, but if the quiz ran all day, there would be one more
useless table after every pair of players.

A **temporary scope** solves this. It marks a part of the program, and says: everything created from here
to the end of this part is temporary. When that part ends, its memory can be used again. Open the scope
first, then make the table:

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

- `Temporary.Open()` starts the scope. From here on, new objects go into temporary memory. Objects that
  were created before this line are not affected.
- `using var` in C# and `use` in F# end the scope automatically when the function returns.
- The function returns `counts[Questions]`. That is a number, not the table, so the caller gets its own
  copy of it. The number is still there after the table is gone.

## What the build doesn't allow

What happens if the function returns the table itself instead of a number? The caller would then use an
array whose memory may already hold something else. That kind of mistake is hard to find in a running
program, so the build looks for it and stops:

<div class="lang-text" data-lang="csharp">

```text
error ZERO035: Program.PerfectScores IL_0029: 'counts' may be used after
disposal. Use it before closing the scope.
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
error ZERO035: Program.perfectScores IL_002f: 'counts' may be used after
disposal. Use it before closing the scope.
```

</div>

The fix is to do what our function does: read what you need inside the scope, and return only that.

There is a second message you may meet. If you open one scope around both turns, the build stops with `ZERO036`:

<div class="lang-text" data-lang="csharp">

```text
error ZERO036: Program.Play IL_000f: cannot verify temporary scope through
localloc. Move it outside the scope or use an explicit arena.
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
error ZERO036: Program.play IL_000b: cannot verify temporary scope through
FSharpRef`1..ctor. Move it outside the scope or use an explicit arena.
```

</div>

This doesn't mean that the code is wrong. It means that the build can't check everything the quiz does while the scope
is open. The message names the first thing it couldn't check.
<span class="lang-text" data-lang="csharp">Here that is the `stackalloc` in `Play`, which the message calls `localloc`.</span>
<span class="lang-text" data-lang="fsharp">Here that is a `let mutable` variable in `play`, which the F# compiler turned into a small object.</span>
So keep a temporary scope small: put only the work inside that creates the temporary objects.
[When the SDK refuses a scope](../../memory/temporary/temporary-scopes.html#when-the-sdk-refuses-a-scope) lists
what can go inside.

## Try other scores

- Answer `46`, `5`, `46`, `5`. Both players have 2 right answers, so both add one to the same place. The
  last line is `Perfect scores: 2`, and there are no mistakes in the reports.
- Answer `0`, `5`, `0`, `5`. Nobody has a perfect score, so the last line is `Perfect scores: 0`.

If you wrote the code yourself and the output is different:

| What you see | What to check |
|---|---|
| The second player gets other questions | The function must set the seed back to 2026 every time it is called. |
| The second report shows the first player's mistakes | The function must set `wrong` back to 0 every time it is called. |
| `Perfect scores: 0` although a player had everything right | The function must return the last place of the table, `counts[Questions]`. |

## What you learned

The quiz now handles its memory in three ways, and most zero programs use the same three:

| Data | How long it is needed | What the quiz does |
|---|---|---|
| An answer | until the next question | reads every answer into the same buffer |
| The mistakes | until the report is printed | makes one array at the start and uses it again for the next player |
| The score table | during one calculation | makes it inside a temporary scope |

Next, [build on the quiz](projects.html): three small projects to try on your own.
