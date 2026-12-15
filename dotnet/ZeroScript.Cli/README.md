# ZeroScript CLI

Run a rule on .NET 8, 10 or 11. Each program has a fresh execution
budget and can read the integer `input` and the string `text`.

Install the tool from NuGet.

```sh
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.9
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
zeroscript run price.zs --sandbox --input 2500 --text gold --json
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

Use `run --sandbox` to compile and execute in a separate Wasmtime process.
The tool ships the WASM interpreter and downloads a SHA-256-checked
Wasmtime on first use. Later runs use the cached runtime. The guest gets
no directories, environment variables or sockets. Wasmtime limits the
module to 16 MiB linear memory, 100 million Wasm fuel units and two seconds
of execution. The CLI reads the source before these limits start.

Exit codes are 0 for success, 1 for a script error and 2 for a usage,
file or sandbox failure. Read stderr for exit code 2 even with `--json`.
Sandbox failures never fall back to the in-process interpreter.
