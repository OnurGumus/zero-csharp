---
title: Libraries and interop
index: 12
---

# Libraries and interop

Two programs need the same calculation. The best place to put it
depends on who will call it and when the rules can change.

- Two zero projects can [share a library](create-a-library.html).
- A program written in another language can [call a native library](build-a-native-library.html)
  you build from C# or F#.
- To change a rule after shipping the program, [run it as a script](run-zeroscript.html).
  You choose what the script can access and how much work it can do.

## Give a service somewhere to keep its data

[Read settings](configuration.html) so one run can override the default
port. [Store records in SQLite or PostgreSQL](databases.html) so they
survive a restart. [Write structured logs](structured-logging.html) so you
can find every event for one order. The [package list](optional-libraries.html)
covers these and other features, including compression and HTTP.

## Choose what the build can do for you

| What do you know ahead of time? | What to try |
|---|---|
| The numbers in a lookup table never change. | [Build the table once](build-tables-at-compile-time.html) and avoid recalculating it on startup. |
| The input file is ready when you build. | [Generate code from the file](generate-code-at-build-time.html) so users needn't install it separately. |
| You always print the same members of a type. | [Generate a walk over those members](walk-a-type-without-reflection.html). |
| The user chooses the columns of a report at run time. | [Use reflection](use-reflection.html) to look up those members by name. |

## Call code written in another language

Start with [printing a message through C](call-c-directly.html).
If you need to supply a routine of your own, [write C or assembly](write-c-and-assembly.html)
and choose which targets use it.
