---
title: F#
index: 1
---

# F#

You can write a zero program entirely in F#. You use the F# compiler you already have and an ordinary `.fsproj`, and get
one native file that needs no .NET on the machine where it runs.

Start with the first page. It makes a program, runs it, and shows the three things that differ from F# on .NET.

## Start

| What you want to do | Page |
|---|---|
| Make a project and run your first native F# program | [Write a program in F#](write-fsharp.html) |
| Check whether the F# you already have will compile, and what to use for the parts that are missing | [Which F# features work](fsharp-features.html) |
| Learn by building something small, step by step | [The quiz, in F#](../../tutorial/print-questions.html?lang=fsharp) |

## Keep memory under control

A program that ends soon needs none of these. They are for programs that run for a long time.

| What you want to do | Page |
|---|---|
| Free the lists, closures and strings that each round of a loop makes | [Free memory in F#](fsharp-memory.html) |
| Sort a copy or collect a few values without leaving anything in memory | [Use scratch memory in F#](fsharp-scratch-memory.html) |
| Run an agent for days without its memory growing | [Keep an agent's memory from growing](fsharp-long-running-agents.html) |
| Answer warning ZERO007, and write down why a call is correct | [Mark unsafe calls in F#](fsharp-safety.html) |

## Do a task

| What you want to do | Page |
|---|---|
| Wait for several replies at once, write a task, or pass messages to an agent | [F# async, tasks and agents](fsharp-async-and-agents.html) |
| Turn JSON into records and records into JSON | [Read and write JSON in F#](fsharp-json.html) |
| Use a C# or F# library, a package or a type provider | [Use libraries in F#](fsharp-libraries.html) |
| Let a C program call your F#, or call C from F# | [Use F# with C code](fsharp-native-code.html) |
| Fit an F# program into the 50 KB of a Commodore 64 | [Write F# for the Commodore 64](fsharp-on-the-c64.html) |

Most other task guides have F# tabs next to the C#. Choose F# once, on any page, and the site remembers it.
