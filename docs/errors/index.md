---
title: Errors and checks
index: 0
---

# Errors and checks

These pages help with three things: a program that has to go on after something fails, a program that
does something wrong, and mistakes that you want to find before the program runs.

In a native Zero program, `try`, `catch` and `finally` work as in .NET. This needs an SDK newer than 0.27.0.
Start with [Recover from errors](recover-from-errors.html): it shows what is caught, what the build refuses, and how
to free the memory of a failed try, which .NET's garbage collector would do for you.

## Go on after a failure

| What you want to do | Guide |
|---|---|
| Report a missing file or a dropped connection, and continue | [Recover from errors](recover-from-errors.html). Start here |
| Close files, release locks and give memory back after a failure | [Clean up after an error](clean-up-after-an-error.html) |
| Do the same in `async` methods, fibers, other threads and interrupt handlers | [Catch errors in async code, fibers and threads](catch-errors-in-async-code.html) |
| Go on after a `null` in somebody else's code, or refuse one request that needs too much memory | [Survive null references and running out of memory](catch-null-references.html) |
| Handle errors in a native library, with an older SDK, or without the SDK | [When catch blocks don't run](without-catch-blocks.html) |

## Find out what went wrong

| What you want to do | Guide |
|---|---|
| Stop on a line in VS Code and look at the variables, or find the method where a program crashed | [Debug a program](debug-a-program.html) |
| Find code that uses memory after it was freed. A value that changes by itself is a typical sign | [Catch arena mistakes](../memory/checks/catch-arena-mistakes.html) |
| Find the meaning of a number such as `ZERO025` | [Look up a ZERO message](../reference/zero-messages.html) |

## Find mistakes while you build

| What you want to do | Guide |
|---|---|
| Know what the SDK warns about, such as a list that two threads use at once, and make a warning an error | [Let the build check your code](check-at-build-time.html) |

## Prove your code

A test tries some inputs. The prover, DotNetProve, looks for any input that breaks a promise you wrote down.

| What you want to do | Guide |
|---|---|
| Install the tool, and let it find a mistake that a test misses | [State and prove contracts](prove/prove-with-contracts.html). Start here |
| Write conditions for callers, results, objects and loops | [Write contracts](prove/write-contracts.html) |
| Show that a fast method is right, that a method never throws, or that nothing keeps freed memory | [Prove results, exceptions and lifetimes](prove/prove-more.html) |
| Say which part of a program may use or change an object | [Check ownership and borrowing](prove/check-ownership.html) |
| Look up a message of the prover | [Understand what the prover says](prove/prover-messages.html) |
| See what is proved about the library itself | [What is proved about the SDK's libraries](prove/library-proofs.html) |
| Compare tests and proofs for 75 C# algorithms | [LeetCode 75](../guides/leetcode-75.html) |
