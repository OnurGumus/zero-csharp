---
title: Errors and checks
index: 7
---

# Errors and checks

These pages help with three things: a program that has to go on after something fails, a program that
does something wrong, and mistakes that you want to find before the program runs.

In a native Zero program, `try`, `catch` and `finally` work as in .NET. This needs an SDK newer than 0.27.0.
Start with [Recover from errors](recover-from-errors.html): it shows what is caught, what the build refuses, and how
to free the memory of a failed try, which .NET's garbage collector would do for you.

## Go on after a failure

- [Recover from errors](recover-from-errors.html): report a missing file or a dropped connection, and
  continue. Start here.
- [Clean up after an error](clean-up-after-an-error.html): close files and connections and release locks
  after a failure, with `using` and `finally`.
- [Catch errors in async code](catch-errors-in-async-code.html): do the same in `async` methods, fibers,
  other threads and interrupt handlers.
- [Free memory after an error](free-memory-after-an-error.html): try again and again without using more
  memory each time.
- [Survive running out of memory](handle-out-of-memory.html): refuse one request that is too big and
  serve the next.
- [Catch null references](catch-null-references.html): go on after a mistake in somebody else's code, on
  the targets where that is possible.

- [When catch blocks don't run](without-catch-blocks.html): handle errors with `Catch.Run` in a native
  library, with an older SDK, or without the SDK.

## Find out what went wrong

- [Debug a program](debug-a-program.html): stop on a line in VS Code and look at the variables.
- [Find where a program stopped](find-where-a-program-stopped.html): turn the numbers that a crash prints
  into the names of methods.
- [Catch arena mistakes](../memory/catch-arena-mistakes.html): find code that uses memory after it was
  freed. A value that changes by itself is a typical sign.

## Find mistakes while you build

- [Let the build check your code](check-at-build-time.html): what the SDK warns about, and how to hide a
  warning or make it an error.
- [Look up a ZERO message](zero-messages.html): find the meaning of a number such as `ZERO025`.
- [Check interrupt handlers](check-interrupt-handlers.html): find code that must not run in a handler
  (`ZERO027`).
- [Check memory shared by threads](check-memory-shared-by-threads.html): find a list or an arena that two
  threads use at once (`ZERO028`).
- [State and prove contracts](prove-with-contracts.html): write down what a method promises, and let a
  tool look for an input that breaks the promise. Start here if you want to use the prover DotNetProve.
- [Write contracts](write-contracts.html): conditions for callers, results, objects and loops.
- [Prove a property](prove-a-property.html): check that a fast method gives the same answers as a simple one.
- [Prove which exceptions can escape](prove-which-exceptions-escape.html): show that a method never throws.
- [Prove that nothing outlives its scope](prove-nothing-outlives-a-scope.html): show that no reference to freed
  memory is kept.
- [Understand what the prover says](prover-messages.html): look up a message.
- [What is proved about the SDK's libraries](library-proofs.html): the proofs that come with the project.
