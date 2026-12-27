---
title: State and prove contracts
index: 1
---

# State and prove contracts

A test runs a method with the inputs you thought of. A mistake that needs an input nobody thought of
stays in the program. In this guide you write down what a method promises, and a tool searches **all**
possible inputs for one that breaks the promise.

The written promise is called a **contract**. It is one or two ordinary lines of C# or F# at the top of
the method. The tool is called **DotNetProve**. It is free, you install it from NuGet, and it doesn't
run your program.

## A mistake that a test misses

This method returns the number halfway between two numbers. Make a
[Zero project](../../get-started/install-with-dotnet.html) named `Average` and replace its program with
this one:

```csharp no-sample
using System;
using System.Diagnostics.Contracts;

Console.WriteLine(Numbers.Average(4, 8));

static class Numbers
{
    // The number halfway between low and high.
    public static int Average(int low, int high)
    {
        Contract.Requires(0 <= low && low <= high);
        Contract.Ensures(Contract.Result<int>() >= low
            && Contract.Result<int>() <= high);
        return (low + high) / 2;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System.Diagnostics.Contracts

/// The number halfway between low and high.
let average (low: int) (high: int) =
    Contract.Requires(0 <= low && low <= high)
    Contract.Ensures(Contract.Result<int>() >= low
                     && Contract.Result<int>() <= high)
    (low + high) / 2

printfn "%d" (average 4 8)
```

`dotnet run` prints the right answer:

```text
6
```

The two `Contract` lines are the contract. `Contract` is a class that .NET has too, in
`System.Diagnostics.Contracts`:

- `Contract.Requires` says what must be true **before** the method runs. Whoever calls the method has to
  make sure of it. Here `low` can't be negative, and it can't be above `high`.
- `Contract.Ensures` says what is true **after** the method has run. The method has to make sure of it.
  `Contract.Result<int>()` stands for the value that the method returns. Here the result lies between
  `low` and `high`.

Both lines look obviously true, and the program gives the right answer. Now let the tool check them.

<a id="set-up-a-project"></a>

## Install the tool

You need the .NET 10 SDK or later. Run these two commands in the folder of the project:

```bash
dotnet new tool-manifest
dotnet tool install DotNetProve --version 0.1.13
```

The first command makes a small file, `dotnet-tools.json`, that lists the tools of this project. The
second adds DotNetProve to it. Keep the file with your source code. On another computer,
`dotnet tool restore` then installs the same version.

The package has versions for Windows, macOS and Linux, on x64 and Arm64.

## Keep the contracts in the compiled program

The tool reads the compiled program, the `.dll` file. The compiler normally leaves contracts out of that
file, so that they cost your program nothing. It keeps them only when the symbol `CONTRACTS_FULL` is
defined.

So the project needs a second way to build, only for the tool. Add this to the `.csproj` or `.fsproj`
file, before `</Project>`:

<div class="lang-text" data-lang="csharp">

```xml
<!-- dotnet build -c Proof keeps the contracts, for DotNetProve. -->
<PropertyGroup Condition="'$(Configuration)' == 'Proof'">
  <DefineConstants>$(DefineConstants);CONTRACTS_FULL</DefineConstants>
  <Optimize>true</Optimize>
</PropertyGroup>
```

</div>

<div class="lang-text" data-lang="fsharp">

```xml
<!-- dotnet build -c Proof keeps the contracts, for DotNetProve. -->
<PropertyGroup Condition="'$(Configuration)' == 'Proof'">
  <DefineConstants>$(DefineConstants);CONTRACTS_FULL;DEBUG</DefineConstants>
  <Optimize>true</Optimize>
</PropertyGroup>
```

This manual F# configuration uses `DEBUG` to keep `Contract.Assert` and
`Contract.Assume`. It also selects every `#if DEBUG` branch. Use
[`ZeroProve`](#prove-on-every-build) to check the Release branches with
those assertions in place.

</div>

`Proof` is a name of our own, next to the usual `Debug` and `Release`. Those two stay as they were.

<a id="find-a-bug-a-test-misses"></a>

## Run the tool

Build that version, and give the result to the tool:

```bash
dotnet build -c Proof
dotnet prove bin/Proof/zero03/Average.dll
```

```text
note: Average.dll targets no framework it names; proving against 10.0.13's CoreLib
FAIL Average (nint 64): breaks its Ensures (IL_003c) at Numbers::Average when low = 25751 (0x6497), high = 2147474024 (0x7FFFDA68) [698 ms]
```

The tool found two inputs for which the promise is false. The important parts of the line are:

| Part | Meaning |
|---|---|
| `FAIL Average` | the method that was checked |
| `breaks its Ensures` | the rule that is broken |
| `when low = 25751, high = 2147474024` | inputs that break it. This is called a **counterexample** |

Put these numbers into the program and you see the mistake:

```csharp no-sample
Console.WriteLine(Numbers.Average(25751, 2147474024));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
printfn "%d" (average 25751 2147474024)
```

```text
-1073733760
```

The average of two positive numbers is negative. The sum `low + high` is larger than 2,147,483,647, the
largest number that an `int` can hold. C# and F# don't stop there. The sum continues from the
smallest negative number.

The other details in the output are less important for now. `nint 64` means that the method was checked as
it runs on a 64-bit computer. `IL_003c` is a position in the compiled code. The `note` says that the tool
used .NET's own basic library in place of the SDK's; [below](#check-with-one-command) you tell it which
one to use.

## Correct the method

Take the distance between the two numbers, and add half of it to the lower one. This never goes above
`high`:

```csharp no-sample
return low + (high - low) / 2;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
low + (high - low) / 2
```

Build and check again:

```bash
dotnet build -c Proof
dotnet prove bin/Proof/zero03/Average.dll
```

```text
note: Average.dll targets no framework it names; proving against 10.0.13's CoreLib
ok   Average (nint 64): proved [263 ms]
```

`proved` means that no pair of numbers allowed by the `Requires` breaks the `Ensures`. A test could not
show this. There are more than two billion billion such pairs.

## How this is possible

The tool doesn't try the pairs one after the other. It turns the compiled method into a set of equations,
and adds one more: "the promise is false". Then it asks a **solver**, a program that finds values which
satisfy equations, for a solution. A solution is an input that breaks the promise. When the solver shows
that there is no solution, the promise holds for every input. The solver is called Z3 and comes with the
package.

This has a consequence for how you use it. A proof is about what you wrote down, and nothing else. If the
`Ensures` said only that the result isn't negative, a method that always returns 0 would be proved too. So
keep your tests: they run the whole program, and a proof covers one method.

<a id="which-methods-are-checked"></a>

## Know which methods are checked

The tool checks only methods that have a contract, and methods with one of the marks from the
[other pages](#read-next). It says nothing about the rest. This method breaks the
`Requires` of `Average`, because 8 is above 4:

```csharp no-sample
public static int Plain() => Average(8, 4);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let plain () = average 8 4
```

`Plain` has no contract, so it doesn't appear in the output, and the run succeeds. If you want the
calls in a method checked, give that method a contract too.
[Write contracts](write-contracts.html#requires-what-the-caller-must-make-true) shows what the tool says
then.

## Prove on every build

With the SDK built from this checkout, install DotNetProve with
`dotnet tool install --global DotNetProve` or restore it from your project's
tool manifest with `dotnet tool restore`. Add this to the project file.

```xml
<PropertyGroup>
  <ZeroProve>true</ZeroProve>
</PropertyGroup>
```

Run `dotnet build`. The SDK compiles a second copy with `CONTRACTS_FULL` under
`obj/prove/`. Only that copy contains the calls to the contract methods.
A failed proof reports a build error at the source line. An unchanged build
reuses the last successful check.

The proof uses the same conditional branches as the program. Native C#
proofs include bflat's symbols. F# proofs keep assertions without turning
on `DEBUG` in Release. For each project reference the SDK supplies a copy
with contracts, so the caller must satisfy the referenced method's
preconditions. Enable `ZeroProve` in the referenced project to check its
implementation as well.

With `ZeroTargets`, the SDK runs `dotnet prove` once per native target, using
that target's zerocore and native integer width. When targets share a
library DLL, every proof uses the compilation symbols of that DLL. A
library built explicitly with `-p:ZeroTarget=uefi-x64` uses `UEFI` in both
the shipped DLL and its proof.

WebAssembly, C64, X16 and
the microcontrollers use 32 bits. The other native targets use 64 bits.
The SDK skips `ZeroTarget=dotnet` because it uses the .NET runtime.

## Check with one command

The two commands above are enough for a small method. For a real project you want three more things: the
SDK's own library in the place of .NET's, a check for 32-bit computers as well, and errors that your editor
can show at the right line. Add this **target**, a named step of the build, to the project file:

<div class="lang-text" data-lang="csharp">

```xml
<!-- dotnet build -c Proof -t:Prove builds, then runs DotNetProve. -->
<Target Name="Prove" DependsOnTargets="Build">
  <PropertyGroup>
    <ProveArgs>--no-neighbours --widths 32,64 --report msbuild</ProveArgs>
    <ProveArgs>$(ProveArgs) --corelib "$(ZeroRefDir)System.Private.CoreLib.dll"</ProveArgs>
    <ProveArgs>$(ProveArgs) --ref "$(ZeroRefDir)BflatLib.dll"</ProveArgs>
  </PropertyGroup>
  <Exec Command="dotnet prove $(ProveArgs) &quot;@(IntermediateAssembly)&quot;" />
</Target>
```

</div>

<div class="lang-text" data-lang="fsharp">

```xml
<!-- dotnet build -c Proof -t:Prove builds, then runs DotNetProve. -->
<Target Name="Prove" DependsOnTargets="Build">
  <PropertyGroup>
    <ProveArgs>--no-neighbours --widths 32,64 --report msbuild</ProveArgs>
    <ProveArgs>$(ProveArgs) --corelib "$(ZeroRefDir)fsharp/System.Runtime.dll"</ProveArgs>
    <ProveArgs>$(ProveArgs) --ref "$(ZeroRefDir)fsharp/FSharp.Core.dll"</ProveArgs>
    <ProveArgs>$(ProveArgs) --ref "$(ZeroRefDir)BflatLib.dll"</ProveArgs>
  </PropertyGroup>
  <Exec Command="dotnet prove $(ProveArgs) &quot;@(IntermediateAssembly)&quot;" />
</Target>
```

</div>

`$(ZeroRefDir)` is the folder with the SDK's libraries; the SDK sets it. `@(IntermediateAssembly)` is
the DLL in the `obj` folder. The file with the line numbers is next to that one, and not next to the copy
in `bin`.

Now one command builds and checks:

```bash
dotnet build -c Proof -t:Prove
```

With the corrected method, the output contains:

```text
ok   Average (nint 32): proved [710 ms]
ok   Average (nint 64): proved [706 ms]
```

The first line is for 32-bit computers such as a small microcontroller board, the second for 64-bit ones.
With the first version of the method, the build fails and names the line. (The real message starts with the
full path of the file.)

```text
Program.cs(12,9): error PROVE001: Average (nint 64): breaks its Ensures (IL_003c) at Numbers::Average when low = 25751 (0x6497), high = 2147474024 (0x7FFFDA68)
```

A failed check makes the command fail, so you can also run it in CI, after `dotnet tool restore`.

### Change what the tool does

These are the options you need most often. Add them to `ProveArgs`, or to a `dotnet prove` command:

| Option | What it does |
|---|---|
| `--only Name` | checks one method and the contracts it depends on |
| `--timeout 20` | gives up on a question after 20 seconds. The default is 300. |
| `--widths 32,64` | checks for 32-bit and 64-bit computers. The default is the kind of computer you run it on. |
| `--report msbuild` | also prints each problem as a build error |
| `--corelib file.dll` | the basic library that your program was compiled against |
| `--ref file.dll` | one more library that your code calls, for example `bin/Proof/zero03/ZeroCSharp.Http.dll` for an [optional package](../../guides/packages/optional-libraries.html) |
| `--no-neighbours` | reads only the files you name, not every DLL in the same folder |

For a program that [runs on .NET](../../platforms/build-for-dotnet.html), the DLL is in
`bin/Proof/net11.0`. The SDK's library is compiled into it, so name the method you want with `--only`.
Otherwise the tool also checks the library, and that takes long.

## Read a counterexample

The values after `when` are written like this:

| Value | Written as |
|---|---|
| a number | `x = -2147483648 (0x80000000)`, in decimal and in hexadecimal |
| an array or span | its length and its first bytes, `s = 3 items [00 7F 00]` |
| a string | `name = "" (0 chars)` |
| an object | its fields, `this = { Balance = 519, Limit = 262144 }` |
| an object inside another | its type and a number, `Link#1 = { Value = 0, Next = null }` |

The numbers are often strange, because the solver takes the first solution it finds. Ask what is special
about them. Is the sum too large? Is one of them negative, zero or odd?

A line that says `skipped:` is not a proof. The tool met something it doesn't understand, and the method
is unchecked. [Understand what the prover says](prover-messages.html) lists the messages and the limits.

<a id="the-kinds-of-contract"></a>
<a id="contracts-across-calls"></a>
<a id="the-contract-calls"></a>
<a id="what-a-contract-does-when-the-program-runs"></a>
<a id="specs-prove-a-property-for-every-input"></a>
<a id="check-row-lifetimes"></a>
<a id="check-row-lifetimes-with-noescape"></a>
<a id="check-for-exceptions-with-nothrow"></a>
<a id="what-it-can-and-cant-prove"></a>
<a id="prove-the-optional-libraries-size-checks"></a>

## Read next

- [Write contracts](write-contracts.html): what a caller must do, what an object always keeps true, and
  how to prove a method with a loop.
- [Prove a property](prove-more.html#prove-a-property): compare a fast method with a simple one, for every input.
- [Prove which exceptions can escape](prove-more.html#prove-which-exceptions-can-escape): `[NoThrow]`, `[Throws]` and
  `[MustThrow]`.
- [Prove that nothing outlives its scope](prove-more.html#prove-that-nothing-outlives-its-scope): `[NoEscape]`, for code
  that frees memory after each database row or each request.
- [Check ownership and borrowing](check-ownership.html): find two parts of a program that
  change the same list.
- [Understand what the prover says](prover-messages.html): look up a message or a limit.
- [What is proved about the SDK's libraries](library-proofs.html): the checks that the SDK's own code
  has passed.

For checks that run in every build without another tool, see
[Let the build check your code](../check-at-build-time.html). The project that
`dotnet new` makes from the [TodoMvc](../../platforms/web/todomvc.html) template has a script, `prove.sh`, that runs
DotNetProve for its client and its server.
