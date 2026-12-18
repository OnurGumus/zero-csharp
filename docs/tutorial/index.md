---
title: Tutorial
index: 0
---

# Tutorial: a quiz

What if a quiz could remember your mistakes without keeping every answer you typed?
Build one in C# or F#. You'll learn when to reuse a buffer, when to make a copy and
when it's safe to free a whole round of work.

**[Start with the first question](print-questions.html)** in your browser. You need
only a little familiarity with functions and loops. For the first four steps, predict
what will happen and press **Run quiz**. From step 2 you can edit the answers, one per
line. The browser runs the compiled C# sample and echoes your input in gold.
Switch the code tabs to see the F# program that produces the same results.

## The path

1. [Print the questions](print-questions.html). How can six different sums line up?
2. [Read the answers](read-answers.html). How can one buffer hold six answers in turn?
3. [Handle bad input](handle-bad-input.html). Should a typo count as a wrong answer?
4. [Keep the mistakes](keep-the-mistakes.html). What should survive the next read?
5. [Play another round](another-round.html). Change the program yourself and check
   that the first round's mistakes disappear.

Then [build on the quiz](projects.html) with a score history, a file and a second target.

## Before you start

To edit the code or tackle step 5, [install the SDK and templates](../get-started/install-with-dotnet.html).
Make one project for all the steps. For F#, use `dotnet new zero -lang F# -o Quiz`
in place of the first command.

```bash
dotnet new zero -o Quiz
cd Quiz
```

The examples on each page show **only what changes**. Under **Run locally**, follow
the link to the complete file for your language. Replace the contents of `Program.cs`
or `Program.fs` with it, then run `dotnet run` and type answers at the prompts.
The commands on the lesson pages use the built executable so you can also feed it
a file of answers.

<details class="lesson">
<summary>Using Windows or building from the repository?</summary>

On Windows the program is `bin\Debug\zero03\Quiz.exe`. `dotnet run` works too, but the first
time it also prints what it restored, which gets in the way when you pipe answers in.

The local examples that read answers use Bash's `printf`. On Windows, run them in Git
Bash, which comes with Git for Windows. PowerShell has no such `printf`, and its pipe re-encodes
text, so step 3's deliberately broken bytes wouldn't arrive as written; there, download
[the answers file](https://raw.githubusercontent.com/OnurGumus/zero-csharp/master/tests/input/Quiz.txt) and let `cmd` pass it through unchanged:

```powershell
Invoke-WebRequest https://raw.githubusercontent.com/OnurGumus/zero-csharp/master/tests/input/Quiz.txt -OutFile answers.txt
cmd /c "bin\Debug\zero03\Quiz.exe < answers.txt"
```

With the [repository](../how-to/platforms/build-from-the-repository.html) instead, the first four steps are samples: `./build.sh
QuizStep1` and `./run.sh QuizStep1`. There every step also runs on WebAssembly and on DOS: add
`--wasm` or `--dos` to both. The F# steps are built by the SDK's tests, which check that each prints
what its C# twin prints.

</details>
