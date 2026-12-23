---
title: Use reflection
index: 17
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

### Read properties many times

The program above does its work once. If yours prints a column for every order, think about memory: a zero program has
no garbage collector, and printing one column leaves more than 300 bytes. The list of properties is new in each call of
`GetProperties`, `GetValue` puts the number in an object, and `+` makes a string.

Two changes fix that. Get the list once and keep it. And open an **object scope** for the rest: while it is open, new
objects go into an [arena](../../concepts/glossary.html#arena), a block of memory that you make once, and they are all
freed when it closes:

```csharp no-sample
static void PrintColumn(Arena work, Property[] columns, Order order,
                        string column)
{
    Arena.ObjectScope scope;
    // SAFETY: the value and the text are only printed.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        foreach (var property in columns)
            if (property.Name == column)
                Console.WriteLine(
                    column + " = " + property.GetValue(order));
    }   // the value and the text are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "the value and the text are only printed">]
let printColumn (work: Arena) (columns: Property[]) (order: Order)
                (column: string) =
    arena work {
        for property in columns do
            if property.Name = column then
                printfn "%s = %O" column (property.GetValue order)
    }   // the value and the text are freed here
```

Call it like this:

```csharp no-sample
var columns = Reflect.GetProperties<Order>();   // made once
Arena work = Arena.Create(4096);                // made once
PrintColumn(work, columns, new Order(42, "gold"), "Tier");
PrintColumn(work, columns, new Order(7, "silver"), "Total");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let columns = Reflect.GetProperties<Order>()   // made once
let work = Arena.Create(4096un)                // made once
printColumn work columns { Total = 42; Tier = "gold" } "Tier"
printColumn work columns { Total = 7; Tier = "silver" } "Total"
```

```text
Tier = gold
Total = 7
```

After 100 calls the heap had grown 0 bytes. A [temporary scope](../memory/temporary-scopes.html) would be simpler, but the
SDK can't check `GetValue` in it and stops with `ZERO036`. Calls that use the same arena must run one after another.
Give each thread, and each task or fiber that can wait in the middle,
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each round leaves about 260 bytes. Get the list of properties once, and read the value
in a function with an [object scope](#read-properties-many-times). Return the `int`.

</div>

## Set a property, call a method, make an object

There is one call for each kind of thing you can ask about:

| Call | What it lists | What you can do with an item |
|---|---|---|
| `Reflect.GetProperties<T>()` | public properties that can be read | `GetValue(obj)`, and `SetValue(obj, value)` if `CanWrite` is true |
| `Reflect.GetMethods<T>()` | public methods declared on the type, also static ones | `Invoke(obj, arguments)`, with null as the object for a static method |
| `Reflect.GetConstructors<T>()` | public constructors of a class that isn't abstract | `Invoke(arguments)` makes an object |
| `Reflect.GetUnionCases<T>()` | the cases of a public F# union (a class, not a struct), in the order of their tags | `Create(fields)` makes that case; `Name`, `Tag` and the field types describe it |
| `Reflect.GetTypeInfo<T>()` | one description of the type | read its type, its short name, its base type and its interfaces |

For example, this makes an order through its constructor:

```csharp no-sample
var constructor = Reflect.GetConstructors<Order>()[0];
var made = (Order)constructor.Invoke(7, "silver");
Console.WriteLine(made.Total);   // 7
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let constructor = Reflect.GetConstructors<Order>()[0]
let made = constructor.Invoke(box 7, box "silver") :?> Order
printfn "%d" made.Total // 7
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Keep the constructor in a variable instead of asking for it each time. If you need the new
object only for a moment, make it inside an [object scope](#read-properties-many-times).

</div>

Things to know about these calls:

- **Give the arguments in order and with exactly the right types.** An `int` is not converted to a `long`. A
  null argument means the default value of the parameter's type.
- **If a method has several versions,** choose one by its `ParameterCount` and `GetParameterType(i)`.
- **A method without a result** returns null.
- **`CanWrite` is false** for a property whose setter is private or `init`. So it is false for the properties
  of a record.
- **Properties with an index** (`this[int i]`) are not listed.

## Ask about a type you only know at run time

A call such as `Reflect.GetProperties<Order>()` names the type, so the build knows what to add. Sometimes the
type is known only when the program runs, for example when you have an `object` and want the properties of
whatever it is:

```csharp no-sample
static void PrintAll(object item)
{
    foreach (var property in Reflect.GetProperties(item.GetType()))
        Console.WriteLine(property.Name + " = " + property.GetValue(item));
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let printAll (item: obj) =
    for property in Reflect.GetProperties(item.GetType()) do
        printfn "%s = %O" property.Name (property.GetValue item)
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Call `PrintAll` in an [object scope](#read-properties-many-times). It frees
the list of properties, the values and the strings.

</div>

Now the build can't know which types to add. The setting in the project file and an attribute decide it:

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

**It works in a [.NET build](../platforms/build-for-dotnet.html) but not in the zero program.** The .NET build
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
- The descriptions, the argument arrays and the values returned as `object` are ordinary objects. If you make them
  inside an [object scope](../../concepts/glossary.html#object-scope), a block that frees its objects at the end,
  don't use them after it.

<a id="run-the-examples-from-source"></a>

## In the zero-csharp repository

The [C# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/csreflect) and the
[F# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/fsreflect) that test this
feature are in the repository, and so is the
[source of `Zero.Reflection`](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/ZeroCSharp.Reflection).
The rest of this section is for people who want to run these tests.

Follow [Build from the repository](../platforms/build-from-the-repository.html) to build the bflat fork next to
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
