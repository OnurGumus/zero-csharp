---
name: zero-csharp
description: Write, port, build and debug C# or F# programs using ZeroCSharp.Sdk, zero03, ZeroTarget, dotnet zero or bflat zero mode without a .NET runtime or GC.
---

# Zero C# and F#

At the start of each Zero task, run `"$HOME/.dotnet/tools/dotnet-zero" skill`
(PowerShell on Windows uses `& "$HOME\.dotnet\tools\dotnet-zero.exe" skill`).
Read `SKILL.md` in the directory it prints. Resolve references relative to
that directory. Look up the path again after a tool update.

If the global command is missing, use `dotnet zero skill` from a trusted
tool installation. If neither works, explain that this loader needs a
version of `ZeroCSharp.Check` with the `skill` command and use the
[Zero documentation](https://onurgumus.github.io/zero-csharp/).
