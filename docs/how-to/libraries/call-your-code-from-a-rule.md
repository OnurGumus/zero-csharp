---
title: Give a rule access to your data
index: 19
---

# Give a ZeroScript rule access to your data

A ZeroScript rule normally sees one number, called `input`, and one string, called `text`.
[Let a script change your program's rules](run-zeroscript.html) shows how to run such a rule. Often that is not
enough. A discount rule may need the lines of the order, or the price of another product.

There are two ways to give a rule more. You can let it **read fields** of an object, or let it **call
functions** of your program. In both cases you name exactly what the rule may use, and it can't reach anything
else.

The examples use the package `ZeroCSharp.Script` 0.27.0 in a zero program, or in a .NET 11 program. For an
ordinary .NET 8 or 10 program there is `ZeroScript` 0.1.0-preview.9. It doesn't have `TryAddArray`, `Bind` and
queries such as `Where` and `Sum`, which came later.

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Script" Version="0.27.0" />
</ItemGroup>
```

## Let a rule read the fields of an object

Suppose the shop has an order with a total, a customer tier and the price of each line, in cents. This rule takes
500 cents off for gold customers. Others pay only for the lines above 1,000 cents:

```text
if (order.tier == "gold") { return order.total - 500; }
return order.lines.Where(cents => cents > 1000).Sum();
```

The program says which fields exist, and how to get each from an `Order`:

```csharp no-sample
using System;
using ZeroScript;

const uint readOrder = 1;
var fields = new ScriptInput<Order>("order");
fields.TryAddInt("total", readOrder, o => o.Total);
fields.TryAddString("tier", readOrder, o => o.Tier);
fields.TryAddArray("lines", readOrder, o => o.Lines);

const string rule = """
    if (order.tier == "gold") { return order.total - 500; }
    return order.lines.Where(cents => cents > 1000).Sum();
    """;
var vm = new ScriptEngine(fields);
var order = new Order(2500, "silver", new[] { 1800, 700 });
if (vm.Compile(rule) == ScriptStatus.Ready &&
    vm.StartWith(order, permissions: readOrder) == ScriptStatus.Running &&
    vm.Run() == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);

sealed record Order(int Total, string Tier, int[] Lines);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open ZeroScript

type Order = { Total: int; Tier: string; Lines: int[] }

let readOrder = 1u
let fields = ScriptInput<Order>("order")
fields.TryAddInt("total", readOrder, fun o -> o.Total) |> ignore
fields.TryAddString("tier", readOrder, fun o -> o.Tier) |> ignore
fields.TryAddArray("lines", readOrder, fun o -> o.Lines) |> ignore

let rule = """
if (order.tier == "gold") { return order.total - 500; }
return order.lines.Where(cents => cents > 1000).Sum();
"""
let vm = ScriptEngine(fields)
let order = { Total = 2500; Tier = "silver"; Lines = [| 1800; 700 |] }
if vm.Compile(rule.AsSpan()) = ScriptStatus.Ready
   && vm.StartWith(order, permissions = readOrder) = ScriptStatus.Running
   && vm.Run() = ScriptStatus.Completed then
    printfn "%d" vm.Value
```

```text
1800
```

- **`ScriptInput<Order>("order")`** is the list of fields. `order` is the name that the rule uses.
- **`TryAddInt`, `TryAddBool`, `TryAddString` and `TryAddArray`** each add one field. The last argument is a small
  function that reads it. An array must be an `int[]`.
- **`readOrder`** is a permission, a number that says who may read the field.
  [Decide what each run may use](#decide-what-each-run-may-use) explains it.
- **`StartWith`** starts the rule with a certain order. It copies the fields that the rule uses, so the rule can't
  change your order, and later changes to the order don't affect the rule.

A rule that uses a field you didn't add, such as `order.note`, doesn't compile.

### Run the rule for many orders

Create the fields and the engine once, compile the rule once, and then run it for each order in a function like
this. A zero program has no garbage collector, and an engine takes about 18 KB that stays until the program
ends. `StartWith` and `Run` create no objects, so this function can run a million times:

```csharp no-sample
static int PriceOf(ScriptEngine vm, Order order)
{
    const uint readOrder = 1;
    if (vm.StartWith(order, permissions: readOrder)
            != ScriptStatus.Running ||
        vm.Run() != ScriptStatus.Completed)
        return order.Total;   // the rule failed: the full price
    return vm.Value;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let priceOf (vm: ScriptEngine) (order: Order) =
    if vm.StartWith(order, permissions = readOrder) = ScriptStatus.Running
       && vm.Run() = ScriptStatus.Completed then
        vm.Value
    else
        order.Total   // the rule failed: the full price
```

An engine runs one rule at a time, so give each thread an engine of its own.

<a id="call-a-function-from-a-rule"></a>

## Let a rule call a function

This rule asks for the price of the product whose number is in `input`, and multiplies it by three:

```text
return price(input) * 3;
```

The program adds a function called `price` to a `ScriptHost`, and gives that to the engine. In this example
product 7 costs 1,400 cents and all others cost nothing:

```csharp no-sample
using System;
using ZeroScript;

const uint readPrices = 1;
var host = new ScriptHost();
host.TryAdd("price", readPrices, 5, id => id == 7 ? 1400 : 0);

var vm = new ScriptEngine(host);
if (vm.Compile("return price(input) * 3;") == ScriptStatus.Ready &&
    vm.Start(input: 7, permissions: readPrices) == ScriptStatus.Running &&
    vm.Run() == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open ZeroScript

let readPrices = 1u
let host = ScriptHost()
let price = Func<int, int>(fun id -> if id = 7 then 1400 else 0)
host.TryAdd("price", readPrices, 5, price) |> ignore

let vm = ScriptEngine(host)
let rule = "return price(input) * 3;"
if vm.Compile(rule.AsSpan()) = ScriptStatus.Ready
   && vm.Start(input = 7, permissions = readPrices) = ScriptStatus.Running
   && vm.Run() = ScriptStatus.Completed then
    printfn "%d" vm.Value
```

```text
4200
```

The third argument of `TryAdd`, 5, is the price of a call in **fuel**, the budget of the rule. A slow function
should cost more, so that a rule can't call it too often.

A function can take up to two integers and returns an integer. For one that returns true or false, use
`TryAddPredicate`, with one integer argument.

`TryAdd` returns `false` if it can't add the function, for example because the name is used already or isn't a
valid name. Check that in a real program. Add everything before you make the engine, because after that the list
can't be changed. A list can hold 16 functions, and an engine can have both fields and functions:
`new ScriptEngine(fields, host)`.

Here too, create the host and the engine once. Calling `Start` and `Run` again and again, with calls to `price` in
the rule, creates no objects. What your own function creates is up to you.

## Decide what each run may use

A **permission** is a bit in a number: 1, 2, 4, 8 and so on. You choose what each bit means. Every field and
function has the bits that it requires, and `Start` or `StartWith` gets the bits that this run may use. So
you can use one list of functions for all rules, and still allow a certain rule only some of them:

```text
 price      requires  1      Start(permissions: 1)       a rule may call price
 setPrice   requires  2      Start(permissions: 1 | 2)   a rule may call both
```

If you leave out `permissions`, the rule may use none of them. In that case, or if a bit is missing, `Start`
returns `PermissionDenied` and nothing of the rule runs. It checks the whole text of the rule, also parts that
would never be reached.

After `Compile`, `RequiredPermissions` tells you which bits the rule needs. Compare them with what you want to
allow. Don't simply pass them on to `Start`, because then the rule would decide by itself what it may do.

<a id="wait-for-an-async-function"></a>

## Let a rule wait for an async function

A price may come from a database or a web service, and that takes time. For this, add an async function with
`TryAddAsync`. In the rule, `await` must stand before the call:

```text
return await price(input);
```

In this example, waiting for 10 milliseconds takes the place of a real lookup. `Quote(21)` returns 42:

<!-- sample: samples/ScriptAsync.cs quote -->
```csharp no-check reason="Run by the ScriptAsync sample on native targets and .NET"
static async Task<int> Quote(int item)
{
    static async Task<int> Lookup(int id, CancellationToken token)
    {
        await Task.Delay(10, token);
        return id * 2;
    }

    const uint readPrices = 1;
    var host = new ScriptHost();
    if (!host.TryAddAsync("price", readPrices, 5, Lookup)) return -1;
    var vm = new ScriptEngine(host);
    if (vm.Compile("return await price(input);") != ScriptStatus.Ready)
        return -1;
    if (vm.Start(input: item, fuel: 7, permissions: readPrices)
        != ScriptStatus.Running) return -1;

    var status = await vm.RunAsync(timeoutMilliseconds: 1000,
                                   maxAsyncCalls: 1);
    return status == ScriptStatus.Completed ? vm.Value : -1;
}
```

<div class="fs-alt"></div>

<!-- sample: dotnet/ZeroCSharp.Script/Price.fsx quote -->
```fsharp no-check reason="Run with dotnet fsi against the .NET 11 library"
let quote (item: int) = task {
    let lookup = Func<int, CancellationToken, Task<int>>(fun id token -> task {
        do! Task.Delay(10, token)
        return id * 2
    })

    let readPrices = 1u
    let host = ScriptHost()
    if not (host.TryAddAsync("price", readPrices, 5, lookup)) then return -1
    else
        let vm = ScriptEngine(host)
        let rule = "return await price(input);"
        if vm.Compile(rule.AsSpan()) <> ScriptStatus.Ready then return -1
        elif vm.Start(input = item, fuel = 7, permissions = readPrices)
             <> ScriptStatus.Running then return -1
        else
            let! status = vm.RunAsync(timeoutMilliseconds = 1000,
                                      maxAsyncCalls = 1)
            return if status = ScriptStatus.Completed then vm.Value else -1
}
```

It needs `using System.Threading;` and `using System.Threading.Tasks;` as well (`open` in F#). To keep it short, the
example returns -1 for every failure. In your program, look at the status to tell them apart.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Quote` makes a new host and a new engine each time, about 20 KB in all. Create
them once and call only `Start` and `RunAsync` for each item. About 1.4 KB for each call is then left, for the tasks.
An [object scope](../../concepts/glossary.html#object-scope) can't free that, because it must not stay open across an
`await`. If you can get the price before the rule starts, do that and use a function without `await`, as in
[the section above](#call-a-function-from-a-rule).

</div>

The difference from the last section is `RunAsync`. Only this method can start an async function. `Run` stops in
front of the call and returns `AwaitingHost`. `RunAsync` has two limits of its own:

| Limit | Default | If it is reached |
|---|---|---|
| `timeoutMilliseconds` | 5,000 | `TimedOut`. It covers the whole run, with all its waiting. |
| `maxAsyncCalls` | 16 | `AsyncCallLimitExceeded`. 0 forbids async calls. |

You can also pass a `CancellationToken`. The rule makes one call at a time.

The example gives the rule exactly the fuel it needs, 7 units: one to read `input`, five for the call and one to
return. With 6, the lookup would still happen, but the rule would then stop with `FuelExhausted` before it
could return.

## Let a rule use an object of yours

If several functions belong to one object, such as an HTTP client, bind them to it. `Bind` takes the name for the
rule and the object. Each function then gets the object as its first argument:

```csharp no-sample
var api = host.Bind("api", client);
api.TryAddAsync("price", readPrices, 10, async (http, id, token) =>
    int.Parse(await http.GetStringAsync($"price/{id}", token)));
```

The rule calls it as `api.price(id)`, also inside a query:

```text
return order.lines.Sum(id => await api.price(id));
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Bind` and `TryAddAsync` belong at the start of the program, once. But each call of
`api.price` makes the address, the answer and its text. If many orders have the same products, keep the prices in
[a cache](cache-values.html), so that most calls make no request.

</div>

The rule can use only the functions that you added. It can't choose another address or change the client. The
[HttpClient example](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md#bind-a-typed-host-object)
in the repository is a complete program, with checks on the number and the size of the answer.

## What the limits don't cover

The engine limits the rule. It doesn't limit your functions:

- **Fuel pays for a call, and not for the work in it.** A function that costs five units can still run for an
  hour. Keep your functions short, and check their arguments.
- **A finished call is not undone.** If a rule calls a function that saves something, and then fails, the change
  stays.
- **A timeout ends the waiting, and not the work.** An async function that ignores its `CancellationToken` goes on
  in the background.
- **An exception from your function reaches your code**, as in .NET. [Catch it](../errors/recover-from-errors.html)
  around `Run`. The engine can run the next rule after that. If an async function's task fails, the status is
  `HostError`.
- **Keep everything alive while the engine uses it.** In a zero program, don't make the host, the fields or their
  functions inside a [scope](../../concepts/glossary.html#object-scope) that ends before the engine is finished.
  The same is true for async work that was cut off by a timeout.
