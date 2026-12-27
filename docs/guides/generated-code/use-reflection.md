---
title: Use reflection
index: 1
---

# Use reflection in a zero program

Suppose a user types the name of a column, and your program should print that column of an order. You
know the type `Order` when you write the program, but you don't know which of its properties will be
asked for. Finding a property by its name while the program runs is called **reflection**.

A zero program doesn't contain the names of your properties, so .NET's own calls, such as
`typeof(Order).GetProperties()`, don't work. The SDK has a replacement, `Zero.Reflection`. You turn it on in
the project file, and the build adds the names and the code for just the types you ask about. You
can then read and set properties, call methods and constructors, and make the cases of an F# union.

You need SDK 0.27.0 or later. This feature is **experimental**, which means that it may still change.

If you always print or hash the same fields, you don't need reflection.
[Print or hash an object](walk-a-type-without-reflection.html) is simpler.

<a id="read-a-property-by-name"></a>

## Read a property by its name

Turn reflection on in the program's `.csproj` or `.fsproj`, inside `<Project>`. There is no package to
add:

```xml
<PropertyGroup>
  <ZeroReflection>Automatic</ZeroReflection>
</PropertyGroup>
```

This program prints the column that you name on the command line, or `Total` if you name none:

```csharp no-sample
using System;
using Zero.Reflection;

var order = new Order(42, "gold");
string column = args.Length > 0 ? args[0] : "Total";
foreach (var property in Reflect.GetProperties<Order>())
    if (property.Name == column)
        Console.WriteLine(column + " = " + property.GetValue(order));

sealed record Order(int Total, string Tier);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
module Program

open Zero.Reflection

type Order = { Total: int; Tier: string }

[<EntryPoint>]
let main args =
    let order = { Total = 42; Tier = "gold" }
    let column = if args.Length > 0 then args[0] else "Total"
    for property in Reflect.GetProperties<Order>() do
        if property.Name = column then
            printfn "%s = %O" column (property.GetValue order)
    0
```

```bash
dotnet run             # Total = 42
dotnet run -- Tier     # Tier = gold
dotnet run -- Color    # prints nothing: there is no such property
```

`Reflect.GetProperties<Order>()` returns one description for each property of `Order`. It has the property's
name in `Name` and its type in `PropertyType`. `GetValue` reads the property from the object you give it.

<a id="read-properties-many-times"></a>

### Read properties many times

Each call to `GetProperties` makes a new array of property descriptions. Reading an `int`
also puts the number in an object. If you print one column for every order, open a
[temporary scope](../../memory/temporary/temporary-scopes.html) for each call. It frees the array,
the descriptions, the boxed number and the text you made for printing.

**The temporary examples on this page need a newer build than SDK 0.27.0.** Keep
`ZeroReflection` set to `Automatic` and use the same `Order` as above. In F#, add
`open System` for `Temporary` and `Console`.

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.cs column -->
```csharp
static void PrintColumn(Order order, string column)
{
    using var scope = Temporary.Open();
    foreach (var property in Reflect.GetProperties<Order>())
    {
        if (property.Name != column) continue;
        Console.Write(column + " = ");
        Console.WriteLine(property.GetValue(order));
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.fs column -->
```fsharp no-check reason="the temporary_reflection SDK test builds and runs it"
let printColumn (order: Order) (column: string) =
    use scope = Temporary.Open()
    for property in Reflect.GetProperties<Order>() do
        if property.Name = column then
            Console.Write(column + " = ")
            Console.WriteLine(property.GetValue order)
```

For the order above, passing `"Tier"` prints `Tier = gold`. Passing `"Color"` prints
nothing. The caller can keep using the order. After warm-up, 100 calls left the heap
the same size.

The SDK checks each getter the lookup can call. Use a sealed type in your program
that derives directly from `object`, has no static constructor and whose getters
just read `int` or `string` fields, like `Order` above.

Get the array inside the scope and read it directly. A cached array can hold
other getters, so the SDK refuses it with `ZERO036`. If you need to cache the array,
use an [object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html) only after checking
that the getters and the caller keep no references to temporary objects.

## Use the value as its real type

`GetValue` can return a number, a string or anything else, so its result has the type `object`. To compute
with it, check the type first and then convert it:

<!-- sample: sdk/test/fixtures/csreflect/Program.cs read-total -->
```csharp no-check reason="Built by the SDK reflection test"
var order = new Order(42, "gold");
int total = 0;
foreach (var property in Reflect.GetProperties<Order>())
    if (property.Name == "Total" && property.PropertyType == typeof(int))
        total = (int)property.GetValue(order);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsreflect/Program.fs read-total -->
```fsharp no-check reason="Built by the SDK reflection test"
let order = { Total = 42; Tier = "gold" }
let fields = Reflect.GetProperties<Order>()
let mutable total = 0
for property in fields do
    if property.Name = "Total" && property.PropertyType = typeof<int> then
        total <- unbox<int> (property.GetValue order)
```

`total` is 42 at the end. If there were no `int` property called `Total`, it would still be 0. If 0 can also be
a real answer in your program, use a second variable that says whether you found the property.

To repeat the lookup, check the value itself inside the scope and return just the
number. The caller gets 42 even after the scope frees the object that held it.

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.cs total -->
```csharp
static int ReadTotal(Order order)
{
    using var scope = Temporary.Open();
    int total = 0;
    foreach (var property in Reflect.GetProperties<Order>())
        if (property.Name == "Total" && property.GetValue(order) is int n)
            total = n;
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.fs total -->
```fsharp no-check reason="the temporary_reflection SDK test builds and runs it"
let readTotal (order: Order) =
    use scope = Temporary.Open()
    let mutable total = 0
    for property in Reflect.GetProperties<Order>() do
        if property.Name = "Total" then
            match property.GetValue order with
            | :? int as n -> total <- n
            | _ -> ()
    total
```

## Set a property, call a method, make an object

There is one call for each kind of thing you can ask about:

| Call | What it lists | What you can do with an item |
|---|---|---|
| `Reflect.GetProperties<T>()` | public properties that can be read | `GetValue(obj)`, and `SetValue(obj, value)` if `CanWrite` is true |
| `Reflect.GetMethods<T>()` | public methods declared on the type, also static ones | `Invoke(obj, arguments)`, with null as the object for a static method |
| `Reflect.GetConstructors<T>()` | public constructors of a class that isn't abstract | `Invoke(arguments)` makes an object |
| `Reflect.GetUnionCases<T>()` | the cases of a public F# union (a class, not a struct), in the order of their tags | `Create(fields)` makes that case; `Name`, `Tag` and the field types describe it |
| `Reflect.GetTypeInfo<T>()` | one description of the type | read its type, its short name, its base type and its interfaces |

If you only need the new order for a calculation, call its constructor inside
the scope. Passing `7` and `"silver"` gives you 7. The scope frees the constructor
descriptions, the argument array and the new order. Returning the order itself
would leave the caller pointing at freed memory, so the SDK refuses that.

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.cs make -->
```csharp
static int MakeOrder(int total, string tier)
{
    using var scope = Temporary.Open();
    var constructor = Reflect.GetConstructors<Order>()[0];
    var made = (Order)constructor.Invoke(total, tier);
    return made.Total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.fs make -->
```fsharp no-check reason="the temporary_reflection SDK test builds and runs it"
let makeOrder (total: int) (tier: string) =
    use scope = Temporary.Open()
    let constructor = Reflect.GetConstructors<Order>()[0]
    let made = constructor.Invoke(box total, box tier) :?> Order
    made.Total
```

This works for a constructor like the one on `Order` that just initializes fields
from `int` and `string` arguments. Setters and reflected method calls still need to
stay outside the temporary scope.

Things to know about these calls:

- **Give the arguments in order and with exactly the right types.** An `int` is not converted to a `long`. A
  null argument means the default value of the parameter's type.
- **If a method has several versions,** choose one by its `ParameterCount` and `GetParameterType(i)`.
- **A method without a result** returns null.
- **`CanWrite` is false** for a property whose setter is private or `init`. So it is false for the properties
  of a record.
- **Properties with an index** (`this[int i]`) are not listed.

## Ask about a type you only know at run time

Sometimes you have an `object` and want to print all its properties. Ask for the
descriptions using the object's type. For the order above, this prints `Total = 42`
and `Tier = gold` on separate lines.

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.cs all -->
```csharp
static void PrintAll(object item)
{
    using var scope = Temporary.Open();
    foreach (var property in Reflect.GetProperties(item.GetType()))
    {
        Console.Write(property.Name + " = ");
        Console.WriteLine(property.GetValue(item));
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryreflection/Program.fs all -->
```fsharp no-check reason="the temporary_reflection SDK test builds and runs it"
let printAll (item: obj) =
    use scope = Temporary.Open()
    for property in Reflect.GetProperties(item.GetType()) do
        Console.Write(property.Name + " = ")
        Console.WriteLine(property.GetValue item)
```

With `Automatic`, keep a call to `Reflect.GetProperties<Order>()` elsewhere in
the program or register `Order` as shown below. The SDK checks **every** getter
that the run-time lookup could reach. One unchecked getter on another registered
type can cause `ZERO036` even if you only pass orders.

The project setting and any attributes decide which types the lookup can find.

| `ZeroReflection` | Types that are added |
|---|---|
| `None` (the default) | None. `Zero.Reflection` isn't available at all. |
| `Automatic` | The types you name in a call, as in `GetProperties<Order>()` or `GetProperties(typeof(Order))`, and the types you register with an attribute |
| `Full` | Those, plus all classes and interfaces in your program that aren't generic, plus the generic classes that the program makes objects of, such as `Box<int>` |

With `Automatic`, register each type that may arrive in `item`. In C#, write this after the `using` lines, once
for each type:

```csharp no-sample
[assembly: ReflectAttribute(typeof(Invoice))]
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<assembly: ReflectAttribute(typeof<Invoice>)>]
do ()
```

Register derived classes as well. The type of the object must match exactly, and a registered base
class doesn't count for the classes derived from it. (If you do ask about a base class or an interface and call
one of its methods, the object's own version of the method runs, as usual.)

`Full` is easier but can make the program larger. It covers only types of your program itself. Types from a
library still need the attribute. In all cases the build adds only the kinds of members that you ask for: if
you never call `GetMethods`, no methods are added.

## When it doesn't work

**The build stops with `ZERO034`.** Usually a call with a type known at run time has no registered types:

```text
reflect : error ZERO034: GetProperties(Type) needs a closed query,
ReflectAttribute or ZeroReflection=Full
```

A "closed query" is a call that names a real type, such as `GetProperties<Order>()`. Name a type in a call,
register one, or use `Full`.

The same error code comes in two other cases. In a generic method, `Reflect.GetProperties<T>()` gives
`use a direct call to GetProperties with a closed type`, because `T` is not a real type yet. And a property
that returns a span is refused, because a span can't be put in an `object`.

**The compiler says that a type "must be a reference type" (`CS0452`).** You asked about a struct. Only
classes and interfaces work.

**The program stops with `Register this type with ReflectAttribute.`** This is a `NotSupportedException`. Some
types are registered, but not the one you passed. Register it and build again.

**It works in a [.NET build](../../platforms/build-for-dotnet.html) but not in the zero program.** The .NET build
uses .NET's own reflection, which knows all types. Always test the zero program too.

**The build says that the name `Zero` could not be found.** `ZeroReflection` isn't set in the project file.

**A method isn't in the list.** These are left out: generic methods; methods inherited from `object`; methods with
special names, such as operators; methods that only native code can call; methods with a variable argument list;
and methods with pointers, `ref` parameters or spans. For a method that implements an interface explicitly, ask
about the interface.

## Limits

- Make the calls to `Reflect` in the program itself, not in a library. They can ask about public types of the
  zero libraries that the program uses.
- Signed assemblies, GPU projects, and C# programs for the desktop that export named native functions can't use
  it.
- With reflection on, the SDK leaves out one of its optimizations of loops.
- The descriptions, argument arrays and boxed values are ordinary objects. In a
  [temporary scope](#read-properties-many-times), use them before the scope closes.

<a id="run-the-examples-from-source"></a>

## In the zero-csharp repository

The [C# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/csreflect) and the
[F# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/fsreflect) that test this
feature are in the repository, and so is the
[source of `Zero.Reflection`](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/ZeroCSharp.Reflection).
Add `temporary_reflection` after `reflection` in the commands below to run the
[C# and F# temporary examples](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/temporaryreflection)
and check that unsafe uses fail to build.

Follow [Build from the repository](../../platforms/build-from-the-repository.html) to build the bflat fork next to
zero-csharp. Run the commands below from the zero-csharp root. Packing the SDK needs
Docker for trimming Linux compilers, the .NET SDK 10.0.400 or newer and Clang.
Install the .NET 11 SDK too for the comparison with .NET 11.

`ZERO_HOSTS` selects the compilers to package. The default tries to package all four,
including the macOS compiler, which the initial bflat build leaves out.

On **Linux**, install binutils for both x64 and ARM64. The SDK builds native objects
for both. On Debian or Ubuntu, add `binutils-aarch64-linux-gnu` on x64 or
`binutils-x86-64-linux-gnu` on ARM64. Run the line for your machine.

```bash
ZERO_HOSTS=linux-x64 sdk/test/run.sh reflection     # Linux x64
ZERO_HOSTS=linux-arm64 sdk/test/run.sh reflection   # Linux ARM64
```

On **Apple Silicon**, you can run just the Linux tests in Docker with the Linux
layout from the installation guide.

```bash
ZERO_HOSTS=linux-arm64 sdk/test/linux.sh reflection
```

To run the tests **natively on macOS**, install Xcode's command line tools and the
.NET 10 SDK. If you have neither `../bflat/layouts/osx-arm64/bflat` nor a pretrimmed
`sdk/trimmed/osx-arm64/bflat`, build the macOS compiler from the Linux ARM64 layout.
The fork's script needs access to the same GitHub Packages feed used during installation.
It accepts `GITHUB_TOKEN` and can store it in clear text in the local NuGet configuration
when adding the feed. Use an already configured feed if available.

```bash
../bflat/tools/build-macos-layout.sh \
    ../bflat/layouts/linux-glibc-arm64 ../bflat/layouts/osx-arm64
```

Pack Linux ARM64 first. The macOS trimming step uses its file list.

```bash
ZERO_HOSTS="linux-arm64 osx-arm64" sdk/test/run.sh reflection
```
