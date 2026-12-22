---
title: Run ZeroScript from the command line
index: 0
---

# Run ZeroScript from the command line

ZeroScript is a small programming language for rules that change more often than the program that uses them,
such as a shop's discounts. Normally a C# or F# program runs these rules
([Let a script change your program's rules](../how-to/libraries/run-zeroscript.html) shows how). But while you
write a rule, you want to try it quickly, without making a project first.

The command-line tool `zeroscript` does that. This page installs it, checks a rule, and runs it with
different inputs. You can also [write rules in VS Code](vscode.html). All the words of the language are in the
[language reference](language.html).

<a id="install-the-preview"></a>

## Install the tool

You need a .NET SDK, and nothing else. The tool runs on .NET 8, 10 or 11.

```sh
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.9
zeroscript eval 'return 6 * 7;'
```

The second command runs one line of ZeroScript, and prints `42`. If you installed an earlier version before,
write `update` in place of `install`.

## Check a rule, then run it

Save this as `price.zs`. It takes a price in cents, and gives gold customers a fifth off. The discount is
rounded down to a whole cent.

```text
if (text == "gold") {
    return input - input / 5;
}
return input;
```

`input` and `text` are the two values that every rule gets: a number and a string. You set them on the command
line:

```sh
zeroscript check price.zs
zeroscript run price.zs --input 2500 --text gold
zeroscript run price.zs --input 2500 --text silver
```

```text
Ready
2000
2500
```

`check` looks for mistakes in the text and doesn't run the rule. `run` checks it and runs it. If you leave out
`--input` it is 0, and if you leave out `--text` it is empty.

If you forget a semicolon after `input / 5`, both commands print where they noticed it, and stop:

```text
SyntaxError at line 3, column 1
```

The position is the first thing that doesn't fit, here the `}` after the missing semicolon.

## Try things line by line

`zeroscript repl` waits for you to type. Each line you enter is a whole program, so it needs a `return`, and it
doesn't remember variables from the line before. `:quit` ends it.

```sh
zeroscript repl --input 21
```

```text
return input * 2;
42
:quit
```

You can also send a rule from another command. Write `-` in place of the file name:

```sh
echo 'return input * 2;' | zeroscript run - --input 21
```

## Stop a rule that runs too long

A rule can have a loop that never ends. So each run has a budget, called **fuel**. Every step costs one unit
or more, and the rule is stopped when nothing is left:

```sh
zeroscript eval 'while (true) {} return 0;' --fuel 10
```

```text
FuelExhausted
```

Without `--fuel`, the budget is 100,000 units. `check` can't find this kind of problem, nor a division by
zero, because it doesn't run the rule.

## Use the result in a script

With `--json`, `check` and `run` write one line of JSON, which another program can read:

```sh
echo 'return input * 2;' | zeroscript run - --input 21 --json
```

```json
{"status":"Completed","value":42,"fuelUsed":4,"heapWordsUsed":0,"diagnostics":[]}
```

`status` is `Completed` when the rule finished, and only then does `value` mean something. `heapWordsUsed` is
the memory that the rule used for arrays and strings, in units of 32 bits. You get the fuel and the memory also
when a rule stopped too early.

For `check`, the status of a correct rule is `Ready`. If the rule has a mistake, `diagnostics` holds the first
one:

```json
{"status":"SyntaxError","diagnostics":[{"code":"SyntaxError","message":"Check the syntax and names here. Standalone rules have no host functions.","offset":51,"line":3,"column":1}]}
```

`line` and `column` count from 1, as editors do. `offset` counts from 0, in UTF-16 units, as positions in a
.NET string do.

The exit code tells a shell script what happened:

| Exit code | Meaning |
|---|---|
| 0 | The rule is correct, or it finished. |
| 1 | The rule has a mistake, or it stopped with an error. The message is on standard error, or with `--json` in the JSON on standard output. |
| 2 | The command itself failed: a wrong option, a file that can't be read, or a problem with the sandbox. The message is on standard error, with `--json` too. |

## Run in the sandbox

A rule can't open files or use the network. But the tool that reads and runs it is an ordinary program, and
if it had a bug, a rule written by an attacker might use it. If you run rules that you don't trust, add
`--sandbox`:

```sh
zeroscript run price.zs --sandbox --input 2500 --text gold
```

The result is the same, 2000. The work now happens in a second process, in which a program can do almost nothing.
The rule is compiled and run there by a WebAssembly version of ZeroScript. That is a form of machine code that
runs inside a controlled environment, here a program called Wasmtime. It has no access to your folders,
environment variables or network.

The first time you use `--sandbox`, the tool downloads Wasmtime and checks that the file is the right one. After
that it works without a network connection. It keeps the file in a cache folder. To choose the folder, set the
environment variable `ZERO_TOOLS_CACHE`. The sandbox works on Linux, macOS and Windows, on x64 and Arm64.

Besides the rule's own fuel, the sandbox has fixed limits: 16 MiB of memory, two seconds of running, and 100
million steps of WebAssembly. The download, and the time in which the tool reads the rule, don't count.

If the rule uses up its own fuel, you see `FuelExhausted` and the exit code is 1, as without a sandbox. If the
sandbox itself fails or stops the work, the exit code is 2. The tool never runs the rule outside the sandbox
instead.

`--sandbox` works with `run`, and also with `--json` and with a rule from standard input. When you send the
rule through a pipe, the other program must close the pipe, or the tool keeps waiting.

<a id="build-from-source"></a>

## Build the tool from source

The newest parts of the language aren't in the preview yet. To use them from the command line, build the tool from a
clone of the [zero-csharp repository](https://github.com/OnurGumus/zero-csharp). You need the .NET 11 SDK, and on
a Mac also Docker. The first build downloads more tools.

```sh
dotnet pack dotnet/ZeroScript.Cli -c Release -o bin/packages
dotnet tool install ZeroScript.Cli --version 0.1.0-preview.9 --source ./bin/packages --tool-path bin/cli
echo 'return 6 * 7;' | bin/cli/zeroscript run - --sandbox
```

This puts the tool in `bin/cli`, so start it as `bin/cli/zeroscript`. The version number is the same as that of the
published preview.
