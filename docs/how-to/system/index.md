---
title: Files, processes and time
index: 4
---

# Files, processes and time

- [Read and write files](read-and-write-files.html): .NET's whole-file calls, an open file read and
  written piece by piece, copying and moving, and what differs on each target.
- [Work with paths and directories](work-with-paths-and-directories.html): the parts of a path,
  `Path.Combine` and `Normalize`; creating, listing and deleting directories, and the names that
  differ from .NET's.
- [Use streams](use-streams.html): `Stream`, `MemoryStream` and `FileStream`, as in .NET, with
  buffers of a size you choose, from an arena.
- [Start programs](start-programs.html): `Process.Run`, `RunAndCaptureText` and `Process`, as in
  .NET 11: arguments, standard streams, timeouts, signals and pipes between programs.
- [Read arguments, environment variables and exit](use-the-environment.html): `args`,
  `Environment.GetEnvironmentVariable`, `Environment.Exit` from anywhere, and what to use for the
  members that aren't here.
- [Work with dates and times](work-with-dates-and-times.html): `DateTime`, `DateTimeOffset`,
  `DateOnly`, `TimeOnly`, `TimeSpan` and time zones, as in .NET; reading ISO 8601 dates, `Stopwatch`,
  and `Clock` for small targets.
- [Use random numbers](use-random-numbers.html): `Random` with .NET's methods, as a struct passed by
  `ref`, giving the same numbers on every target.
