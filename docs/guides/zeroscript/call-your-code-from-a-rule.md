---
title: Give a rule access to your data
index: 2
---

# Give a ZeroScript rule access to your data

A ZeroScript rule normally sees one number, called `input`, and one string, called `text`.
[Let a script change your program's rules](run-zeroscript.html) shows how to run such a rule. Often that is not
enough. A discount rule may need the lines of the order, or the price of another product.

There are two ways to give a rule more. You can let it **read fields** of an object, or let it **call
functions** of your program. In both cases you name exactly what the rule may use, and it can't reach anything
else.

The examples use `ZeroCSharp.Script` 0.29.1 in a zero program or a .NET 11 program. The
[async handler](#reclaim-each-lookup-in-a-loop) and the
[temporary HTTP lookup](#free-the-response-after-each-price-lookup) need a native build with SDK 0.28.0 or
later. For an ordinary .NET 8 or 10 program there is `ZeroScript` 0.1.0-preview.9.
It doesn't have `TryAddArray`, `Bind` and
queries such as `Where` and `Sum`, which came later.

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Script" Version="0.29.1" />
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

Compile the rule once and reuse the engine for one price at a time. Here a 10 ms delay
stands in for the lookup. The example doubles the item number and returns -1 if the number
is negative or the price would overflow. Import `System.Threading` and `System.Threading.Tasks`.

<!-- sample: sdk/test/fixtures/temporaryscript/Program.cs async-price -->
```csharp
const uint ReadPrices = 1;

static async Task<int> Lookup(int id, CancellationToken token)
{
    if (id < 0 || id > int.MaxValue / 2) return -1;
    await Task.Delay(10, token);
    return id * 2;
}

static ScriptEngine PreparePrices(
    Func<int, CancellationToken, Task<int>> lookup)
{
    var host = new ScriptHost();
    if (!host.TryAddAsync("price", ReadPrices, 5, lookup))
        throw new Exception("Could not register price");
    var vm = new ScriptEngine(host);
    if (vm.Compile("return await price(input);") != ScriptStatus.Ready)
        throw new Exception("Invalid rule");
    return vm;
}

static async Task<int> QuoteAsync(ScriptEngine vm, int item)
{
    if (vm.Start(item, fuel: 7, permissions: ReadPrices)
        != ScriptStatus.Running) return -1;
    var status = await vm.RunAsync(timeoutMilliseconds: 1000,
                                   maxAsyncCalls: 1);
    return status == ScriptStatus.Completed ? vm.Value : -1;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryscript/Program.fs async-price -->
```fsharp no-check reason="the temporary_script SDK test builds and runs it"
let readPrices = 1u

let lookup (id: int) (token: CancellationToken) = task {
    if id < 0 || id > Int32.MaxValue / 2 then return -1
    else
        do! Task.Delay(10, token)
        return id * 2
}

let preparePrices (lookup: int -> CancellationToken -> Task<int>) =
    let host = ScriptHost()
    let call = Func<int, CancellationToken, Task<int>>(lookup)
    if not (host.TryAddAsync("price", readPrices, 5, call)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return await price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let quoteAsync (vm: ScriptEngine) (item: int) = task {
    if vm.Start(item, fuel = 7, permissions = readPrices)
       <> ScriptStatus.Running then return -1
    else
        let! status = vm.RunAsync(timeoutMilliseconds = 1000,
                                  maxAsyncCalls = 1)
        return if status = ScriptStatus.Completed then vm.Value else -1
}
```

In C#, create the engine with `var vm = PreparePrices(Lookup);` and call
`await QuoteAsync(vm, 21)`. In an F# task, use `let vm = preparePrices lookup` and
`let! price = quoteAsync vm 21`. Both give 42. Wait for each call to finish before starting
the next one on that engine. The example returns -1 if a run fails. Check the status
in your program if you need to distinguish a timeout from other failures.

<div class="leak-note">

⚠️ **Async tasks still take memory on every call in a native Zero program.**
Reusing the engine saves about 18 KiB of setup per additional call. On an Arm64 Mac,
20 more calls used an average of about 1.4 KiB each in C# and 2.3 KiB in F#.

A timeout ends the wait. A lookup that ignores cancellation can still be running when
`RunAsync` returns, so a temporary scope around the call could free memory the lookup
still uses. For a loop, [wait for each lookup and reclaim its memory](#reclaim-each-lookup-in-a-loop).
If you need a deadline, [keep the lookup alive until it finishes](#keep-the-deadline).
For synchronous HTTP, [open a temporary scope inside the lookup](#free-the-response-after-each-price-lookup).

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

### Reclaim each lookup in a loop

If the rule can wait until the lookup finishes, register a regular function
with `TryAdd`. The rule calls `price(input)`. Inside the function,
[`Temporary.AsyncHandler`](../../memory/temporary/temporary-async.html) keeps the lookup's
objects alive across the delay and reclaims them before returning the price.

For both examples below, use a native SDK build newer than 0.27.0 with the
matching `ZeroCSharp.Script` package. The experimental handler needs
[fibers](../concurrency/use-fibers.html). Keep it on the thread that created
it. Use `ReadPrices` (`readPrices` in F#) from the example above. In F#, the
guard uses subtraction because the handler check rejects division.

<!-- sample: sdk/test/fixtures/temporaryscript/Program.cs joined-price -->
```csharp
static async Task<int> LoadPrice(int id)
{
    if (id < 0 || id > int.MaxValue / 2) return -1;
    await Temporary.Delay(10);
    return id * 2;
}

static ScriptEngine PrepareJoined(Temporary.AsyncHandler prices)
{
    var host = new ScriptHost();
    if (!host.TryAdd("price", ReadPrices, 5,
                     id => prices.RunAsync(id).Result))
        throw new Exception("Could not register price");
    var vm = new ScriptEngine(host);
    if (vm.Compile("return price(input);") != ScriptStatus.Ready)
        throw new Exception("Invalid rule");
    return vm;
}

static int JoinedQuote(ScriptEngine vm, int item)
{
    if (vm.Start(item, fuel: 7, permissions: ReadPrices)
        != ScriptStatus.Running) return -1;
    return vm.Run() == ScriptStatus.Completed ? vm.Value : -1;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryscript/Program.fs joined-price -->
```fsharp no-check reason="the temporary_script SDK test builds and runs it"
let loadPrice (id: int) = task {
    if id < 0 || id > Int32.MaxValue - id then return -1
    else
        do! Temporary.Delay(10)
        return id * 2
}

let prepareJoined (prices: Temporary.AsyncHandler) =
    let host = ScriptHost()
    let call = Func<int, int>(fun id -> prices.RunAsync(id).Result)
    if not (host.TryAdd("price", readPrices, 5, call)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let joinedQuote (vm: ScriptEngine) (item: int) =
    if vm.Start(item, fuel = 7, permissions = readPrices)
       = ScriptStatus.Running && vm.Run() = ScriptStatus.Completed then
        vm.Value
    else -1
```

In C#, create `var prices = new Temporary.AsyncHandler(LoadPrice);` and
`var vm = PrepareJoined(prices);` once. Then call `JoinedQuote(vm, 21)`.
In F#, use `let prices = Temporary.AsyncHandler(fun id -> loadPrice id)`,
`let vm = prepareJoined prices` and `joinedQuote vm 21`. Both return 42.

On native Zero, `.Result` lets other fibers run while it waits. It consumes the
result once, so the next call can reuse the handler. After warm-up, 100 quotes
added no bytes to the lasting heap in either language. The rule still checks
permission and fuel, but it has **no deadline**. A lookup that never finishes
holds up the rule.

### Keep the deadline

If the rule must return on time, keep `PreparePrices` and `QuoteAsync` from
the async example. Give this engine its own handler. Each call to
`AsTask()` copies the result into a task that can outlive the lookup.
The next call can use the handler once that task finishes.

<!-- sample: sdk/test/fixtures/temporaryscript/Program.cs timed-price -->
```csharp
static Func<int, CancellationToken, Task<int>> TimedLookup(
    Temporary.AsyncHandler prices)
{
    var busy = Task.FromResult(-1);
    var pending = busy;
    return (id, token) =>
    {
        if (!pending.IsCompleted) return busy;
        pending = prices.RunAsync(id, token).AsTask();
        return pending;
    };
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryscript/Program.fs timed-price -->
```fsharp no-check reason="the temporary_script SDK test builds and runs it"
let timedLookup (prices: Temporary.AsyncHandler) =
    let busy = Task.FromResult(-1)
    let mutable pending = busy
    fun id token ->
        if not pending.IsCompleted then busy
        else
            pending <- prices.RunAsync(id, token).AsTask()
            pending
```

Create `prices` as above. In C#, use `var vm = PreparePrices(TimedLookup(prices));`
and `await QuoteAsync(vm, 21)`. In F#, use `let vm = preparePrices (timedLookup prices)`
and `let! price = quoteAsync vm 21`.

If the deadline expires during `Temporary.Delay`, `RunAsync` returns
`TimedOut` and the delay keeps running. A second rule run during that wait
returns `Completed` with a price of -1. The helper returns -1 in both cases.
When the delay ends, the handler frees the lookup's temporary objects and
discards the canceled result. The engine and `AsTask()` still allocate on
each lookup.

## Let a rule use an object of yours

If several functions belong to one object, such as an HTTP client, bind them to it.
`Bind` takes the name for the rule and the object. Each function gets the object
as its first argument. The rule can use only the functions you register.

For example, a rule can ask for the price of each product in an order:

```text
return order.lines.Sum(id => await api.price(id));
```

The [.NET example](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md#bind-a-typed-host-object)
shows how to bind the client and register an async function with `TryAddAsync`.
In a native Zero program each request also allocates an address, a response and
its text. A [cache](../packages/cache-values.html) can cut down the number of requests for
products you see often.

### Free the response after each price lookup

When the caller can wait for a price, use a synchronous function. The client
and the engine live across calls. The address, request, response and text all
live inside [the temporary scope](../../memory/temporary/temporary-scopes.html).

This example needs a native SDK build newer than 0.27.0. Use the matching
`ZeroCSharp.Script` and [`ZeroCSharp.Http`](../network/use-httpclient.html#add-the-package)
packages. Import `System`, `System.Net.Http` and `ZeroScript`.

Give `Price` an absolute URL ending in `/price/`. The service returns a price
in cents as plain text. Zero is a valid price. A failed request, missing product
or invalid price returns -1.

<!-- sample: sdk/test/fixtures/temporaryscript/Program.cs lookup -->
```csharp
static int Price(HttpClient client, string url, int id)
{
    if (id <= 0) return -1;
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(
        HttpMethod.Get, url + id.ToString());
    if (!client.TrySend(request, out var reply, out _) ||
        !reply.IsSuccessStatusCode) return -1;
    string text = reply.Content.ReadAsString();
    return int.TryParse(text, out int cents) && cents >= 0 ? cents : -1;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryscript/Program.fs lookup -->
```fsharp no-check reason="the temporary_script SDK test builds and runs it"
let price (client: HttpClient) (url: string) (id: int) =
    if id <= 0 then -1
    else
        use scope = Temporary.Open()
        use request =
            new HttpRequestMessage(HttpMethod.Get, url + id.ToString())
        match client.TrySend(request) with
        | true, reply, _ when reply.IsSuccessStatusCode ->
            let text = reply.Content.ReadAsString()
            let mutable cents = 0
            if Int32.TryParse(text, &cents) && cents >= 0 then cents else -1
        | _ -> -1
```

Register the function with `TryAdd` and run the rule with `Run`. The rule
needs permission 1 and twelve units of fuel, ten for the call and one each to
read the input and return the result.

<!-- sample: sdk/test/fixtures/temporaryscript/Program.cs bind -->
```csharp
static ScriptEngine Prepare(HttpClient client, string url)
{
    var host = new ScriptHost();
    var api = host.Bind("api", client);
    if (!api.TryAdd("price", 1, 10, (http, id) => Price(http, url, id)))
        throw new Exception("Could not register price");
    var vm = new ScriptEngine(host);
    if (vm.Compile("return api.price(input);") != ScriptStatus.Ready)
        throw new Exception("Invalid rule");
    return vm;
}

static int Quote(ScriptEngine vm, int item)
{
    if (vm.Start(item, fuel: 12, permissions: 1) != ScriptStatus.Running ||
        vm.Run() != ScriptStatus.Completed) return -1;
    return vm.Value;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryscript/Program.fs bind -->
```fsharp no-check reason="the temporary_script SDK test builds and runs it"
let prepare (client: HttpClient) (url: string) =
    let host = ScriptHost()
    let api = host.Bind("api", client)
    if not (api.TryAdd("price", 1u, 10, fun http id -> price http url id)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return api.price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let quote (vm: ScriptEngine) (item: int) =
    if vm.Start(item, fuel = 12, permissions = 1u) = ScriptStatus.Running
       && vm.Run() = ScriptStatus.Completed then vm.Value
    else -1
```

Create one [HTTP client](../network/configure-httpclient.html) before the loop.
Set its `Timeout` and `MaxResponseContentBufferSize` to suit your service.
The test uses two seconds and 32 bytes. `Run` waits for the callback to return.
The timeout on `RunAsync` does not apply here.

Call `Prepare` once, then call `Quote` for each product. If `/price/21` sends
`42`, the rule returns 42. The scope has already reclaimed the response by the
time the rule sees that number. Check for -1 before adding a price to a total.

## What the limits don't cover

The engine limits the rule. It doesn't limit your functions:

- **Fuel pays for a call, and not for the work in it.** A function that costs five units can still run for an
  hour. Keep your functions short, and check their arguments.
- **A finished call is not undone.** If a rule calls a function that saves something, and then fails, the change
  stays.
- **A timeout ends the waiting, and not the work.** An async function that ignores its `CancellationToken` goes on
  in the background.
- **An exception from your function reaches your code**, as in .NET. [Catch it](../../errors/recover-from-errors.html)
  around `Run`. The engine can run the next rule after that. If an async function's task fails, the status is
  `HostError`.
- **Keep everything alive while the engine uses it.** In a zero program, don't make the host, the fields or their
  functions inside a [scope](../../reference/glossary.html#object-scope) that ends before the engine is finished.
  The same is true for async work that was cut off by a timeout.
