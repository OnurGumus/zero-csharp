# ZeroScript CLI

Run a rule on .NET 8, 10 or 11. Each program has a fresh execution
budget and can read the integer `input` and the string `text`.

Install the tool from NuGet.

```sh
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.8
zeroscript eval 'return input * 2;' --input 21
```

Save this as `price.zs`.

```text
if (text == "gold") { return input - input / 5; }
return input;
```

```sh
zeroscript check price.zs --json
zeroscript run price.zs --input 2500 --text gold
echo 'return text.length;' | zeroscript run - --text hello
zeroscript repl --fuel 500
```

The price rule returns `2000`. The REPL takes one complete program per
line. Bindings do not carry over. Type `:quit` or send EOF to exit.
The default fuel budget is 100,000 units.

`check` compiles and verifies without executing. It prints `Ready` on
success. Add `--json` to `check` or `run` for one JSON object on stdout.
The object includes `status` and `diagnostics`. The first compiler error
has a code, message, zero-based UTF-16 offset and one-based line and column.
A run that compiles also reports `value`, `fuelUsed` and `heapWordsUsed`.

Exit codes are 0 for success, 1 for a script error and 2 for a usage or
file error. Plain errors and usage or file errors go to stderr. The
interpreter runs in process. Use an isolated worker for untrusted source.
