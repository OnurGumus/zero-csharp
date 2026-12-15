---
title: Play another round
index: 5
---

# Step 5: play another round

A second player wants a turn. Give both players the same two questions in a single
run. Each player should see only their own mistakes. Can you do it with one arena?

Start with the complete [C# program](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Quiz.cs)
or [F# program](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Quiz.fs)
from [step 4](keep-the-mistakes.html). You'll edit it in your
[local Quiz project](index.html#before-you-start). Running the browser example twice
would start two independent programs, so it couldn't catch a mistake carried over
from the first player.

## Decide what survives

Change `Questions` to 2. Before writing the loop or calling a function twice, decide
where to create the list. Can both players use the same list if you reset its arena
between turns?

<details class="lesson">
<summary>Trace the lifetime of the list</summary>

```text
program       create arena ---------------------------------- exit
player 1            [list and one string]  print
arena                                             reset
player 2                                               [list] print
```

`Reset()` keeps the arena available for reuse. It invalidates **everything allocated
in it**, including the first list's storage. Even an empty list from the first
round is unsafe to use. Create the next list after the reset.

</details>

## Make the change

1. Create the arena once, before either player starts.
2. Move the work for one player into a function. Start the generator at 2026 each
   time, create a fresh list, play the questions and print that player's report.
3. Call the function, reset the arena after the function returns and call it again.
   Let the program exit after the second report, as in step 4.

Try it before opening the hints. A reset is an unsafe operation. The reason it's
safe here is that the report has finished and no reference to the list or its
strings leaves the function.

<details class="lesson">
<summary>C# hints</summary>

Leave `Arena keep = Arena.Create(4096);` in `Main`. Move the rest of `Main`,
from `RefList<string> mistakes` through `return 0;`, into a new method
`static int Play(Arena keep)`. Put `s_seed = 2026;` at the start of that method.
Keep the `Done:` label with its loop.

Finish `Main` with these three lines, in order.

1. `if (Play(keep) != 0) return 1;`
2. `unsafe { keep.Reset(); } // SAFETY: no list or string escaped Play.`
3. `return Play(keep);`

Only the exit code comes back. The stack buffer belongs to each call of `Play`.

</details>

<details class="lesson">
<summary>F# hints</summary>

Keep `let keep = Arena.Create(4096un)` at the top level. Below it, define
`let play () =`. Start its body with `seed <- 2026u`, then indent everything from
`let mistakes` through the last line of the file into that function. This puts
`remember` and `quiz` where they can see the new list. The original input array
can stay at the top level because it holds characters and lives outside the arena.

Back at the top level, put `[<Safety "no list or string escaped play">]` on the
line immediately above `let reset () = keep.Reset()`. Finish the file with
`play ()`, `reset ()` and `play ()` on separate lines.

This reset frees the list and its strings. F# can also allocate outside the arena,
for example when formatting output. For a game that runs indefinitely, see
[free F# values with a scope](../how-to/fsharp/write-fsharp.html#free-f-values-with-an-arena-scope).

</details>

## Test both reports

Run `dotnet run`. Type these four lines, pressing Enter after each one.

```text
0
5
46
5
```

The first player gets one wrong. The second gets both right.

```text
1 of 2 right
Mistakes:
  38 + 8 = 46, not 0
2 questions. An empty answer skips one.
Q1: 38 + 8 = right
Q2: 5 + 0 = right
2 of 2 right
```

At a terminal you also see the answers you type. Check the **last line**. There
should be no second list of mistakes.

- Different questions in round two? Reset the seed inside the function.
- A score of `3 of 4`? Start both counters at zero inside the function.
- A repeated mistake? Check where you create the list. Clearing its count alone
  would still leave its old strings occupying the arena.

**Try the reverse.** Enter `46`, `5`, `46`, `0`. Only the second report should
list a mistake, for `5 + 0`. This catches a program that simply hides the second report.

Next, [keep a score history](projects.html) that survives the reset.
