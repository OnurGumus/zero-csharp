---
title: Tutorial
index: 0
---

# Tutorial: a quiz

In this tutorial you write a small quiz game in C# or F#. It asks six sums, checks your answers,
and prints a report at the end:

```text
1 of 3 right
Mistakes:
  38 + 8 = 46, not 0
  12 + 5 = 17, not 9
```

It is a program you could write in an hour on .NET. The point is to learn what is different in
[zero mode](../concepts/zero-mode.html), where C# and F# run without the .NET runtime. The main
difference is memory. There is no garbage collector, so an object you create with `new` normally
stays in memory until the program ends. A program that runs for a long time therefore has to decide
which data it reuses, which data it keeps, and which data it throws away. The quiz needs all three.

You need to know functions, loops and arrays. You don't need to know anything about memory
management; each page explains the words it uses.

## The steps

1. [Print the questions](print-questions.html). Make six sums and print them in straight columns.
2. [Read the answers](read-answers.html). Read what the player types without making a new string for
   every answer.
3. [Handle bad input](handle-bad-input.html). Ask again after a typing mistake, and let the player
   skip a question.
4. [Keep the mistakes](keep-the-mistakes.html). Save each wrong answer and list them all at the end.
5. [Play another round](another-round.html). Let two players take turns, and use some memory for
   only a moment.

After that, [Build on the quiz](projects.html) has three small projects to try on your own, with
solutions.

## How to follow along

**In the browser.** Steps 1 to 4 each have a box that runs that step's finished program. Press **Run
quiz** to run it. From step 2 on, you can change the answers in the box, one per line. The box runs
the C# program. The F# program prints the same lines.

**On your machine.** This is the better way to learn, because you can change the code. Step 5 and the
projects work only this way. The next section makes the project.

The code tabs on each page switch between C# and F#.

## Before you start

You need the .NET SDK 10.0.400 or newer and the project templates. If you followed
[Your first program](../get-started/install-with-dotnet.html), you already have both. If not, that
page shows how to check the SDK, and this command installs the templates:

```bash
dotnet new install ZeroCSharp.Templates
```

Now make one project, called `Quiz`. You will use it for every step:

```bash
dotnet new zero -o Quiz
cd Quiz
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new zero -lang F# -o Quiz
cd Quiz
```

Open `Quiz.csproj` or `Quiz.fsproj` and check the version in its `<Project Sdk="ZeroCSharp.Sdk/...">`
line. The tutorial needs 0.27.0 or later.

Each step shows and explains the parts of the program that are new, and links to the complete file
for that step. To run a step, replace everything in `Program.cs` or `Program.fs` with the complete
file, then type:

```bash
dotnet run
```

The quiz asks its questions in the terminal. Type an answer and press Enter. To stop early, end the
input: press Ctrl-D on Linux or macOS, or Ctrl-Z and then Enter on Windows. The quiz then prints the
score so far.

<details class="lesson">
<summary>Give the quiz its answers from a file</summary>

When you change the program often, typing the same answers again gets slow. You can put the answers in
a file instead, one per line, and send the file to the program that `dotnet run` built. It is
`bin/Debug/zero03/Quiz`, or `bin\Debug\zero03\Quiz.exe` on Windows. Use the program itself here and
not `dotnet run`, because the first `dotnet run` also prints what it restored.

```bash
bin/Debug/zero03/Quiz < answers.txt
```

In PowerShell, `<` doesn't work, and a pipe can change the bytes of the text. Let `cmd` do it:

```powershell
cmd /c "bin\Debug\zero03\Quiz.exe < answers.txt"
```

[Step 3](handle-bad-input.html#try-unusual-input) uses a file of unusual answers, to check that the
quiz survives them. You can download it here:

```powershell
Invoke-WebRequest https://raw.githubusercontent.com/OnurGumus/zero-csharp/master/tests/input/Quiz.txt -OutFile answers.txt
```

</details>

Start with [step 1, print the questions](print-questions.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

With a clone of the [repository](../how-to/platforms/build-from-the-repository.html), the first four
steps are samples: `./build.sh QuizStep1` and `./run.sh QuizStep1`, up to `QuizStep3`, then `Quiz`.
Every one of them also runs on WebAssembly and on DOS: add `--wasm` or `--dos` to both commands. The
SDK's tests check both languages. The program of steps 4 and 5 is in
`sdk/test/fixtures/temporarydocs/`. It uses the same input and output as the repository's `Quiz`
sample, and adds the score calculation of step 5.
