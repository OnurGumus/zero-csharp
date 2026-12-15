---
title: Run ZeroScript on its own
index: 0
---

# Run ZeroScript on its own

A shop wants to change a discount without rebuilding its application.
Write the rule in a `.zs` file and test it with different prices and
customer tiers. You can do this from a terminal without creating a C#
project. You can also [try a rule in your browser](../how-to/libraries/run-zeroscript.html)
or [edit a rule in VS Code](vscode.html).

## Install the preview

Install the .NET tool from NuGet using a .NET SDK. You do not need
the Zero C# SDK, bflat or Docker.

```sh
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.8
zeroscript eval 'return 6 * 7;'
```

If you already have a global installation, replace `install` with `update`.
To build from a checkout, see the [source instructions](#build-from-source).

You should see `42`. The packaged tool includes builds for .NET 8, 10
and 11. The runtime for the selected build must be installed.

## Check a rule, then run it

Save this program as `price.zs`. The price is a nonnegative number of
cents. The discount rounds down to a whole cent.

```text
if (text == "gold") {
    return input - input / 5;
}
return input;
```

```sh
zeroscript check price.zs
zeroscript run price.zs --input 2500 --text gold
zeroscript run price.zs --input 2500 --text silver
```

The first command prints `Ready`. It compiles and verifies the rule
without running it. The other two print `2000` and `2500`. The same file
handles both cases. By default `input` is zero and `text` is empty.

## Try one line at a time

Start `zeroscript repl --input 21`, enter `return input * 2;` and press
Enter. Each line is a fresh program. Variables from previous lines are
gone. Type `:quit` to exit. To send a complete program over a pipe, use
`-` for the filename and close standard input when done.

```sh
echo 'return input * 2;' | zeroscript check -
echo 'return input * 2;' | zeroscript run - --input 21 --json
```

## Read results in another program

`check` and `run` accept `--json`. Each writes one object to standard output.
The previous run produces the following result.

```json
{"status":"Completed","value":42,"fuelUsed":4,"heapWordsUsed":0,"diagnostics":[]}
```

A successful check has status `Ready` and an empty `diagnostics` array.
A failed compilation reports the first error. The diagnostic has a
`code`, a `message`, a zero-based UTF-16 `offset` and one-based `line`
and `column`. A run that compiled reports fuel and heap usage even when
execution stopped early. Read `value` only when the status is `Completed`.

| Exit code | Meaning |
|---|---|
| 0 | The rule passed the check or finished running. |
| 1 | Compilation or execution failed. Plain errors go to stderr. With `--json`, read stdout. |
| 2 | The command or filename needs fixing. Read stderr even with `--json`. |

## Limit a run

Try `zeroscript eval 'while (true) {} return 0;' --fuel 10`.
The interpreter stops with `FuelExhausted` after spending ten units.
The default budget is 100,000. Fuel counts interpreter work. A script
that passes a check can still run out of fuel or divide by zero.

The CLI runs in its own .NET process with no registered host callbacks.
For untrusted source, [isolate compilation and execution](../how-to/libraries/run-zeroscript.html#try-a-rule-in-the-sandbox).
See the [language reference](language.html) for supported operations and
[embed a rule](../how-to/libraries/run-zeroscript.html#use-a-rule-in-a.net-application)
to supply application data and functions.

## Build from source

From the repository root with the .NET 11 SDK, pack and install to a
local directory. Run `bin/cli/zeroscript` in place of `zeroscript` above.

```sh
dotnet pack dotnet/ZeroScript.Cli -c Release -o bin/packages
dotnet tool install ZeroScript.Cli --version 0.1.0-preview.8 --source ./bin/packages --tool-path bin/cli
bin/cli/zeroscript eval 'return 6 * 7;'
```
