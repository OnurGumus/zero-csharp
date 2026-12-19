---
title: Errors and checks
index: 7
---

# Errors and checks

A program fails on the third file in a folder. Start by asking whether
the program should be able to carry on.

- **The file disappeared.** [Recover from errors](recover-from-errors.html)
  shows how to report one failed copy and continue with the next file.
- **The program used an invalid reference.** [Debug a program](debug-a-program.html)
  shows where it stopped. If you host other people's code, check
  [which faults can be caught](catch-null-references.html) on your target.
- **The third file contains data from the first.** Check whether one part
  of the program [reused a list that another part still needed](../memory/check-ownership.html).
  If it used freed memory, turn on [arena checks](../memory/catch-arena-mistakes.html).

## Catch the mistake earlier

[Let the build check your code](check-at-build-time.html) explains why a cache
can work at startup and fail when it first runs during a request. The SDK
can warn about the assignment that makes this possible.

[State and prove contracts](prove-with-contracts.html) shows how to find an
input your tests missed. A deposit of 50 works on an empty account. Should
it still work when there's only room for 20?
