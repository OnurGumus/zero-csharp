---
title: Build on the quiz
index: 6
---

# Build on the quiz

You can now discard a player's mistakes safely. What if you want to remember the
score? Start with the [two-round quiz](another-round.html). Each project adds
one feature and a way to tell whether it works. Use your local project for these.

## 1. Keep a score history

Record the number of correct answers for each player. After both turns, print
the two scores in order. Keep the number of questions fixed at two for now.

**First decide** which value needs to cross the round boundary. Do you need to
keep a reference to anything in the round's arena?

<details class="lesson">
<summary>Hint and a test case</summary>

Return the score as an integer. In C#, reserve a negative result for a failure
to create the list and keep `Main`'s exit code separate from the score. In F#,
make `right` the final expression of `play`.

Two local integers are enough for two players. For a variable number, use
[an arena list of integers](../how-to/memory/choose-a-collection.html#create-it-in-an-arena)
in a separate arena that survives every round. Copy each score into it by value.

Enter `0`, `5`, `46`, `5`. The history should show `1` then `2`. Swap the pairs
and it should show `2` then `1`. The mistakes still belong to one player only.

</details>

## 2. Keep scores between runs

Give the quiz a personal best. In a fresh working directory, use a new file called
`quiz-best.txt` to store a single number. Use [whole-file reads and writes](../how-to/system/read-and-write-files.html#a-whole-file-at-once)
and the [number parsing](read-answers.html#check-the-answer) you used for an answer.
On the first run, start at zero. If an existing file can't be read or contains an
invalid score, report the problem and leave the file alone.

<details class="lesson">
<summary>Check the file lifetime and failure cases</summary>

Parse the file contents while their arena is alive. The resulting integer can
survive a reset. Check that it falls between zero and two. Write a new best only
when the score increases, and check that the write succeeded.

Play a perfect round, close the program and run it again. A lower score should
leave the best at 2. Replace the file's contents with `oops` and try again.
You should see an error and still find `oops` in the file.

</details>

## 3. Build for a second machine

Keep the source unchanged. From the Quiz project, build both versions.

```bash
dotnet build -p:ZeroTarget=linux-x64
dotnet build -p:ZeroTarget=win-x64
```

Check for `bin/Debug/zero03/linux-x64/Quiz` and `bin/Debug/zero03/win-x64/Quiz.exe`.
Each binary needs a compatible machine to run. If you have both, use fresh working
directories and repeat the same four answers. Compare the two scores and the
contents of the files. [Build for several targets](../how-to/platforms/build-for-several-targets.html)
shows how to make both in one build.

## Choose a harder problem

- **Concurrency.** On a desktop, [pass values through channels](../how-to/concurrency/use-fibers.html#pass-values-through-channels).
  Send one integer score after each round, then close the channel. A receiving
  fiber should print the total and finish. For scores 1 and 2, expect 3.
  Why would sending the list of mistakes instead make the reset unsafe?
- **Data structures.** [Find a route on a changing map](../how-to/memory/road-map.html).
  Remove one town while the others stay in memory, and see how a handle lets the
  program recognize a road that leads nowhere.
