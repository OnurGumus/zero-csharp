---
title: Use reflection in zero mode
index: 40
---

# Use reflection in zero mode

Suppose a report names the columns to show. You know the rows are orders when you build
the program, but you only learn which properties to read when someone opens the report.
With `Zero.Reflection` you can look up a property by name and read its value. You can also
call a method or constructor, or create an F# union case.

The SDK finds your calls to `Reflect` at build time and generates code for the types and
members you ask for. At run time the program chooses among those members. The usual
.NET calls such as `typeof(Order).GetProperties()` remain unavailable in zero mode.

**Experimental.** The [`ZeroCSharp.Reflection` project](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/ZeroCSharp.Reflection)
was added after the SDK 0.26.0 release. Use an SDK build that includes it. The SDK
supplies `Zero.Reflection.dll` when you enable it. No separate NuGet package is needed.

## Read a property by name

In the executable's `.csproj` or `.fsproj`, add this property group inside `Project`.

```xml
<PropertyGroup>
  <ZeroReflection>Automatic</ZeroReflection>
</PropertyGroup>
```

Add `using Zero.Reflection;` in C# or `open Zero.Reflection` in F#. Here is the row type.

<!-- sample: sdk/test/fixtures/csreflect/Program.cs order -->
```csharp no-check reason="Built by the SDK reflection test"
sealed record Order(int Total, string Tier);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsreflect/Program.fs order -->
```fsharp no-check reason="Built by the SDK reflection test"
type Order = { Total: int; Tier: string }
```

Inside the entry point, find the column called `Total`. Each property descriptor tells
you the name and type before you call its getter. `GetValue` returns an object, so check
the type before unboxing it.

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

Here `total` ends up as `42`. You can replace `"Total"` with the name from the report.
If no integer property matches, the loop leaves `total` at its initial value of `0`.
Track whether you found a match if zero is a valid total.

The complete [C# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/csreflect)
and [F# program](https://github.com/OnurGumus/zero-csharp/tree/master/sdk/test/fixtures/fsreflect)
are SDK tests. See [Run the examples from source](#run-the-examples-from-source)
to build the local SDK and try both.

## Choose which types to include

A direct call like `Reflect.GetProperties<Order>()` always describes `Order`. To inspect
the actual class of a value, call `Reflect.GetProperties(order.GetType())`. The SDK
needs a set of types to choose from for that call.

The `ZeroReflection` setting controls that set.

- **None** (default) leaves out the API and the build step.
- **Automatic** includes types named in direct calls such as `Reflect.GetProperties<Order>()`
  or `Reflect.GetProperties(typeof(Order))`, plus types registered with `ReflectAttribute`.
- **Full** adds eligible non-generic classes and interfaces declared in the executable
  and closed generic application classes constructed directly in its compiled code.

For example, if `Invoice` comes from a library and you only query it through a variable
of type `Type`, put `[assembly: ReflectAttribute(typeof(Invoice))]` in the C# executable,
after the imports and before the type declarations. Register each possible derived
type too. A run-time lookup matches the exact type. A call through a base class or
interface still uses the receiver's override or implementation.

`Full` can make the program larger. It still generates only the requested kinds of
members. Register external types and other closed generic types explicitly.

## Inspect or call a member

- `Reflect.GetTypeInfo<T>()` gives the type, simple name, base type and implemented interfaces.
- `Reflect.GetProperties<T>()` lists public instance getters without index parameters.
  Check `CanWrite` before `SetValue`. Private and init-only setters are excluded.
- `Reflect.GetMethods<T>()` lists public instance methods and public static methods
  declared on the type. Use `Invoke(instance, args)`, passing null for a static method.
- `Reflect.GetConstructors<T>()` lists public instance constructors of concrete classes.
  Use `Invoke(args)` to create an instance.
- `Reflect.GetUnionCases<T>()` lists public F# reference union cases in tag order.
  Inspect `Name`, `Tag` and the field types, then call `Create(fields)`.

The first four queries also accept a `Type`. To select an overload, check `Name`,
`DeclaringType`, `ParameterCount` and `GetParameterType(i)`. Pass arguments in order
with the exact types. Zero mode casts and unboxes them without numeric widening.
A null argument supplies the parameter type's default value. A void method returns null.

Descriptors, argument arrays and boxed values allocate in the current
[object scope](../../concepts/glossary.html#object-scope). Keep them and the objects
you call alive while you use them. For a fixed walk over a value, such as hashing
each field, consider [generated shapes](walk-a-type-without-reflection.html).

## When a query fails

- **ZERO034 at build time.** A run-time query may have no candidate types. Register
  a type or name it in a direct query. Also check for an open type parameter such as
  `T` in a generic helper, or a property that returns a span. Use a closed reference
  type such as `Box<int>` and properties whose values can travel as objects.
- **`NotSupportedException` at run time.** The SDK found some candidates but missed
  the exact type you passed. Register that type and rebuild. Test on a zero target
  even if the [.NET 11 build](../platforms/build-for-dotnet.html) passes. It uses
  .NET reflection and can see additional types.
- **A method is missing.** Generic methods, methods inherited from `object`, special
  names, unmanaged-only methods, variable argument lists and signatures involving
  pointers, by-reference or byref-like values are excluded. For an explicit interface
  implementation, query the interface itself.

Make the `Reflect` calls in the executable. The SDK can inspect public types from
referenced zero libraries. Signed assemblies, GPU projects and desktop C# programs
with named native exports are unsupported. Enabling reflection also disables the
SDK's native loop specialization pass.

## Run the examples from source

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
