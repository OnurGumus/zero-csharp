---
title: Errors and checks
index: 7
---

# Errors and checks

- [Recover from errors](recover-from-errors.html): `Catch.Run` where .NET has `try`/`catch`: it
  gets back what a `throw` threw, and closes the files and sockets left open, instead of the
  program ending.
- [Catch null references and faults](catch-null-references.html): a null dereference or a division
  by zero comes back to `Catch.Run` as .NET's exception, and where it can't.
- [Debug a program](debug-a-program.html): breakpoints and variables in VS Code with CodeLLDB or on
  the command line, the checks Debug builds turn on, crash traces, and profiling.
- [Let the build check your code](check-at-build-time.html): the SDK's warnings for a static filled
  on first use (ZERO025), a handler that allocates or waits (ZERO027) and an arena shared between
  threads (ZERO028).
- [State and prove contracts](prove-with-contracts.html): `System.Diagnostics.Contracts` as in .NET,
  and the repository's Z3 prover, which looks for an input that breaks them.
- [Check ownership and borrowing](../memory/check-ownership.html) to catch a read through
  an alias after moving a buffer.
