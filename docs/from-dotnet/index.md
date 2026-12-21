---
title: From .NET
index: 0
---

# From .NET

Start with one job your program already does. Run it on .NET and save
the output. Then build the same code with Zero and compare the results.
If you have a project ready, [check its compatibility](check-compatibility.html)
to find missing APIs and dependencies first.

## Try a word counter

[Your first port](first-port.html) comes with complete C# and F# programs.
Both read a file, count words and print the three most common ones. The
dictionary and sorting code work unchanged. Here's the first report.

```text
8 different words in notes.tmp
  the    5
  on     2
  sat    2
```

If the program prints one report and exits, you can stop here. Now
suppose it sends a personalized copy to each of 1,000 readers.

## What changes in a loop?

Each copy starts with a heading such as `For Ann`. The program adds the
length of each finished copy to a running total. Once it has counted
those characters, it can discard that copy. On native Zero, assigning
the next copy to the same variable leaves the previous string on the heap.

The sample runs the loop twice. In the second loop, it opens a
[temporary scope](../how-to/memory/temporary-scopes.html) just before
joining the heading and the report. The original report and the total
stay outside the scope. Compare the two lines it prints on native Zero.

```text
1000 reports: the heap grew every round
1000 reports in a scope: the heap grew 0
```

Both loops count 72,000 characters. The second still makes 1,000 strings.
It can reuse each string's storage on the next iteration.
[See where to put `Temporary.Open()` and how to measure the difference](first-port.html#step-2-free-each-round).

## What happens if the file is missing?

On .NET you might catch `FileNotFoundException`. In native Zero a throw
skips ordinary `catch` and synchronous F# `try/with` handlers. The sample
uses [`Catch.Run`](first-port.html#step-3-recover-with-catch.run) to handle the
missing file and report which path failed.

```text
no report: missing.tmp isn't there
```

## Port your own project

- [Port a .NET program](port-a-dotnet-program.html) one component at a
  time while keeping the .NET build working.
- [Find replacements for familiar APIs](what-to-use-instead.html),
  including options for serialization and reflection.
- [Build for .NET](../how-to/platforms/build-for-dotnet.html) to use
  the debugger and compare results with your native build.
