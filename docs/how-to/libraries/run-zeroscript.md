---
title: Let a script change your program's rules
index: 18
---

# Let a script change your program's rules

A shop gives some customers a discount, and wants to change the rule often. If the rule is C# code, every
change means a new version of the program. A number in a settings file can be changed easily, but it
can't say "gold customers get a fifth off".

**ZeroScript** is a small programming language for such rules. The rule is a piece of text, so you can keep it
in a file or a database. Your program reads the text, compiles it while it runs, gives it some inputs and
gets a result back. This is the shop's rule. The price is in cents:

```text
if (text == "gold") {
    return input - input / 5;
}
return input;
```

A rule can see only the values that you give it, and it can't open files or use the network. It also has a limited budget, so a rule that never ends is stopped.

You can try it here. Your browser runs the real ZeroScript compiler. The price is 2,500 cents and the customer
is `gold`, so the result is 2000. Change `"gold"` in the first line to `"silver"` and run it again: now it is
2500.

<div class="wasm-runner not-prose" data-wasm-runner="../../wasm/" data-exercise="ZeroScriptRunner" data-stdin="let tier = &quot;gold&quot;;&#10;let cents = 2500;&#10;if (tier == &quot;gold&quot;) { return cents - cents / 5; }&#10;return cents;">Use the command-line tool below if JavaScript is unavailable.</div>

Then try `while (true) {} return 0;`. The rule would run for ever, so it is stopped, and you see
`FuelExhausted`. The box gives each rule 100,000 units of work. Here `input` is 0 and `text` is empty.

<a id="use-a-rule-in-a.net-application"></a>

## Run a rule from your program

First add a package. There are two, with the same interpreter in them. Use only one of them in a program:

| Your program | Package | Version |
|---|---|---|
| an ordinary .NET 8, 10 or 11 program | `ZeroScript` | `0.1.0-preview.9` |
| a [zero program](../../concepts/glossary.html#zero-mode), or a program built both as a zero and as a .NET 11 program | `ZeroCSharp.Script` | the same as your `ZeroCSharp.Sdk`, 0.25.0 or later |

In an ordinary .NET program, add it with this command:

```bash
dotnet add package ZeroScript --version 0.1.0-preview.9
```

`dotnet add package` doesn't work in a zero project. There, write the reference in the project file:

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Script" Version="0.27.0" />
</ItemGroup>
```

The code is the same for both. It needs the namespaces `System` and `ZeroScript`:

<!-- sample: dotnet/Script.Consumer/Program.cs discount -->
```csharp no-check reason="Compiled and run against the NuGet package on .NET 8, 10 and 11"
var vm = new ScriptEngine();
const string rule = """
    if (text == "gold") { return input - input / 5; }
    return input;
    """;
if (vm.Compile(rule) != ScriptStatus.Ready ||
    vm.Start(input: 2500, text: "gold", fuel: 100) != ScriptStatus.Running ||
    vm.Run() != ScriptStatus.Completed)
    throw new InvalidOperationException(vm.Status.ToString());

Console.WriteLine(vm.Value); // 2000
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run with dotnet fsi and ZeroScript 0.1.0-preview.9"
let rule = """
if (text == "gold") { return input - input / 5; }
return input;
"""
let vm = ScriptEngine()
let mutable status = vm.Compile(rule.AsSpan())
if status = ScriptStatus.Ready then
    status <- vm.Start(input = 2500, text = "gold", fuel = 100)
if status = ScriptStatus.Running then
    status <- vm.Run()
if status = ScriptStatus.Completed then printfn "%d" vm.Value // 2000
else failwith (status.ToString())
```

It prints `2000`. There are three steps, and each returns a `ScriptStatus` that says whether it worked:

| Step | Status when it worked | What it does |
|---|---|---|
| `Compile(rule)` | `Ready` | Reads the text and checks it. |
| `Start(...)` | `Running` | Sets the inputs and the budget. The rule sees the inputs as `input`, a number, and `text`, a string. |
| `Run()` | `Completed` | Runs the rule to its end. After that, the result is in `Value`. |

Compile a rule once, and call `Start` and `Run` again for each customer. That saves work, because compiling is
needed only when the text changes. `Compile` always throws away the rule that was there before, also when the new
one has a mistake.

So make the engine at the start of the program, and pass it to the function that works out a price:

```csharp no-sample
static int PriceFor(ScriptEngine vm, int cents, string tier)
{
    if (vm.Start(input: cents, text: tier, fuel: 100)
            != ScriptStatus.Running ||
        vm.Run() != ScriptStatus.Completed)
        return cents;   // the rule failed: the full price
    return vm.Value;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let priceFor (vm: ScriptEngine) (cents: int) (tier: string) =
    if vm.Start(input = cents, text = tier, fuel = 100)
       = ScriptStatus.Running
       && vm.Run() = ScriptStatus.Completed then
        vm.Value
    else
        cents   // the rule failed: the full price
```

In a zero program this matters for memory too. There is no garbage collector, so a new engine for each customer would
leave about 18 KB each time. `Start` and `Run` create no objects: 100 calls of this function grew the heap by 0 bytes.

In the first example any problem throws an exception. The function looks at the status instead, and uses the full
price when the rule fails.

## Find out what went wrong

| Status | What it means |
|---|---|
| `SyntaxError`, `TypeError` | The text isn't a correct rule. After `Compile`, `ErrorOffset` is the position of the mistake in the text, counted from zero. |
| `FuelExhausted` | The rule used its whole budget. |
| `ArithmeticError` | It divided by zero. |
| `IndexOutOfRange` | It read past the end of an array or a string. |
| `MemoryLimitExceeded` | It made more arrays and strings than its memory allows. |
| `PermissionDenied` | It uses a function or a value that you didn't allow in `Start`. |

In a zero program, `status.ToString()` gives the number of the status and not its name, because zero programs don't
contain the names of enum values. Compare with `ScriptStatus.FuelExhausted` and so on instead.

## Return a text

A rule can return a string instead of a number, such as `return "blocked";`. Check `HasTextValue` after the
run. If it is true, read `TextValue`, and otherwise `Value`. `TextValue` points into the engine's own memory,
so make a copy if you need the text after the next `Compile` or `Start`.

## Set a budget for the rule

Every step of a rule costs a unit of **fuel**. You choose how many units a run gets. This is what stops an endless
loop, and it works the same on a slow and on a fast computer. These are the limits you can set in `Start`:

| Limit | Default | What it covers |
|---|---|---|
| `fuel` | 100,000 | Steps, copying of inputs, clearing of arrays, and the price of calls to your functions |
| `heapWords` | 1,024 | Memory for arrays and strings. A word is 32 bits. Each array or string takes one word more than its length. |
| `stackSlots` | 64 | Values that are kept while an expression is computed |
| `callDepth` | 16 | How deep the rule's own functions may call each other. 0 forbids calls. |

To run a rule in small parts, call `Step(n)` instead of `Run()`. It uses at most `n` more units and then
returns, so that your program can do something else in between.

An engine runs one rule at a time. To run several at once, make one engine for each, and limit how many you
start.

## Try rules without writing a program

There is a command-line tool, which is handy while you write a rule:

```bash
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.9
zeroscript eval 'return 6 * 7;'      # 42
```

[Run ZeroScript from the command line](../../zeroscript/index.html) has the rest, and
[Edit rules in VS Code](../../zeroscript/vscode.html) shows the editor.

## What a rule can and can't do

The language has numbers without a fraction, booleans, strings, arrays of numbers, `if`, `while` and
functions. It has no fractions, no imports and no comments. All of it is in the
[language reference](../../zeroscript/language.html).

| A rule can | A rule can't |
|---|---|
| read `input`, `text`, and the values you register | read anything else in your program |
| call functions that you register and allow | open files, use the network, or start threads |
| make arrays and strings, up to its limit | use more than its fuel, memory or call depth |

## Run rules that you don't trust

The limits protect you from mistakes in a rule. If strangers can send you rules, be more careful, because the
compiler and the interpreter run inside your process. Run both in a separate process that has its own limits.
The command-line tool can do this with
[`--sandbox`](../../zeroscript/index.html#run-in-the-sandbox). That works for rules that use only
`input` and `text`.

## Next

[Give a rule access to your data](call-your-code-from-a-rule.html) shows how a rule can read the fields of an
object and call functions in your program, such as a price lookup.

The [language and API guide](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md) in the
repository has every detail of the API, also a compact mode for very small machines.
