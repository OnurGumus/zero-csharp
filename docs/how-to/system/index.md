---
title: Files, processes and time
index: 4
---

# Files, processes and time

Imagine writing a tool that takes a folder of receipts and produces a
daily sales report. Start with a single file, then decide how the tool
should handle a month's worth of data.

- [Read and write files](read-and-write-files.html) shows how to add a
  second line without erasing the first. For a large file, [use a stream](use-streams.html)
  to work on a small part at a time.
- [Work with paths and directories](work-with-paths-and-directories.html)
  to list the receipts and build an output name alongside each one.
- [Work with dates and times](work-with-dates-and-times.html) to group
  receipts by calendar day and measure how long the report took.

## Run it every day

Pass the folder as an [argument or environment variable](use-the-environment.html)
and return an exit code so the caller can tell whether the report succeeded.
If the tool [starts another program](start-programs.html), capture its
output and check its exit code too.

For repeatable test data, [use a seed](use-random-numbers.html) to generate
the same sequence on the next run.
