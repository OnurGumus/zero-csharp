---
title: Fix errors ZERO035 and ZERO036
index: 4
---

# Fix errors ZERO035 and ZERO036

A [temporary scope](temporary-scopes.html) is a part of a program whose objects are all freed when it ends.
You open one with `Temporary.Open()`, `Temporary.Run` or, in F#, `temporary { ... }`. The build checks the
code inside, and it stops with one of two errors:

| Error | What it means | What to do |
|---|---|---|
| `ZERO035` | An object could be used after the scope has freed it. This is a mistake in the program | [Keep the object inside the scope](#fix-zero035-an-object-is-used-too-late) |
| `ZERO036` | The build can't follow some of the code, so it can't promise anything. The code may well be correct | [Move that code, or use an object scope](#fix-zero036-the-build-cant-follow-the-code) |

This page is for scopes without `await`. A scope that waits is made with `Temporary.AsyncHandler`, and it
[accepts other code](temporary-async.html#what-a-handler-may-contain).

## Read the message

```text
Program.cs(10,33): error ZERO036: Program.CountFood IL_0010: cannot verify
temporary scope through br.s. Move it outside the scope or use an explicit
arena.
```

- `Program.cs(10,33)` is the line and the column in your file. Start there. In F#, it can be the first line
  of the function or of a longer expression.
- `Program.CountFood` is the method, and `IL_0010` is a position in the compiled method. You don't need the
  position.
- The word after `through` is the first thing that the build couldn't follow. When you have fixed it, the
  build may name the next one.

If the named method isn't the one with the scope, then the scope calls it. The build also looks into the
functions of your own project that a scope calls, and the same rules hold there.

## Fix ZERO036: the build can't follow the code

Find the word after `through` in the table, which is for SDK 0.27.0. A newer build accepts some of this code, such as loops, `if`
and a `Dictionary` ([Use loops, dictionaries and lambdas in a temporary scope](temporary-scopes-newer.html)). Where the last column is empty, the
answer is an **object scope**. It frees the objects in the same way, and the build doesn't check the code
inside. You then have to make sure yourself that nothing uses the objects later. [Use an object
scope](temporary-scopes.html#use-an-object-scope-instead) shows a complete example.

<div class="lang-text" data-lang="csharp">

| Code inside the scope | The message names | What to do |
|---|---|---|
| `for`, `while`, `foreach` over an array | `br.s` | Open the scope inside the loop |
| `foreach` over a `List`, also with the scope inside the loop | `nested exception handlers` | Use SDK 0.29.0 or later, or open the scope in a function of its own and call that from the loop. This loop contains a hidden `try` |
| `a[i]++`, `a[i] += n` | `ldelema` | Write `a[i] = a[i] + 1` or `a[i] = a[i] + n` |
| `new[] { 1, 2, 3 }`, an array written out with three or more fixed numbers | `ldtoken` | Make the array before the scope, or make it empty and set each element |
| `-n`, `(byte)n`, `(double)n` | `neg`, `conv.u1`, `conv.r8` | Write `0 - n`. Do the conversions before or after the scope |
| `text == "Tea"`, `text != "Tea"` | `String.op_Equality`, `String.op_Inequality` | Compare before or after the scope |
| Five or more strings joined with `+` in one expression | `String.Concat` | Join up to four, and add the rest in the next line |
| `if`, `? :`, `??`, and conditions joined with "and" (`&&`) or "or" | `brfalse.s`, `ble.s`, `bgt.s`, `brtrue.s` and similar | Decide before or after the scope |
| `a > b`, `a % b` | `cgt`, `rem` | Take `a` out and do it after the scope |
| A lambda, and LINQ calls that take one | `brtrue.s`, or a name such as `<>c__DisplayClass0_0` | An object scope, but [run the code once before the first scope](temporary-scopes.html#use-an-object-scope-instead) |
| `list[0]`, `Sort()`, `AddRange` and other list methods | `` List`1.get_Item ``, `` List`1.Sort ``, `` List`1.AddRange `` | For `list[0]`, use an array. A newer build lets you return a number that you read this way |
| `new Dictionary<...>()`, `new HashSet<...>()`, `new StringBuilder()`, or a class of your own | `` Dictionary`2..ctor ``, `Dish..ctor`. `.ctor` means the constructor | |
| `$"{n} dishes"` with a number, `n.ToString()` | `box`, `ldarga.s` | |
| `try`, or a second scope inside the first | `nested exception handlers` | Close the first scope before you open the second |
| `items.Add(...)` on a list from outside the scope | `growth of an outer list` | Add to it after the scope |
| `Console.WriteLine` | `Console.WriteLine`, or `InterpolatedHandler..ctor` for `$"..."` | Print after the scope, or use a [newer build](temporary-scopes.html#process-text-inside-a-scope) |
| `File.ReadAllText` and other file calls | the name of the call | [Read into a buffer](../../guides/system/read-and-write-files.html#where-the-strings-and-arrays-live) |
| `Task.Run`, `Fiber.Spawn` | the name of the call | Start the work after the scope has closed |
| A scope directly in an `async` method, or in top-level code that uses `await` | `a nonstandard Dispose` | Put the scope in a function that isn't `async`, and call it |
| `Temporary.Open()` without `using` | `an unpaired Open` | Write `using var scope = Temporary.Open();` |

</div>

<div class="lang-text" data-lang="fsharp">

| Code inside the scope | The message names | What to do |
|---|---|---|
| `for` over a range, `while` | `blt.s`, `br.s` | Open the scope inside the loop |
| `for` over a `ResizeArray`, also with the scope inside the loop | `nested exception handlers` | Use SDK 0.29.0 or later, or open the scope in a function of its own and call that from the loop. This loop contains a hidden `try` |
| `-n`, `byte n`, `float n` | `neg`, `conv.u1`, `conv.r8` | Write `0 - n`. Do the conversions before or after the scope |
| `text = "Tea"` | `String.Equals` | Compare before or after the scope |
| Five or more strings joined with `+` in one expression | `stelem.any`, or `String.Concat` in a newer build | Join up to four, and add the rest in the next line |
| `if`, `match`, and conditions joined with "and" (`&&`) or "or" | `brfalse.s`, `ble.s`, `brtrue.s` and similar | Decide before or after the scope |
| `a > b`, `a % b` | `cgt`, `rem` | Take `a` out and do it after the scope |
| A list: `[ 1; 2; 3 ]`, `[ 1 .. 10 ]`, `ResizeArray [ "Tea" ]` | `` FSharpList`1.get_Empty ``, `OperatorIntrinsics.RangeInt32` | Make an empty `ResizeArray` and call `Add` |
| `List.map` and other list functions | `ListModule.Map` | |
| `Array.map`, `Array.sum` | `br.s`, because they contain a loop | |
| A lambda | the name of your function with a line number, such as `countFood@12` | |
| `items[0]` on a `ResizeArray` | `` List`1.get_Item `` | Use an array of numbers. A newer build lets you return a number that you read this way |
| `Dictionary<_, _>()`, or a class of your own | `` Dictionary`2..ctor ``, `Dish..ctor`. `.ctor` means the constructor | |
| `sprintf`, `printfn`, `string n`, `$"{n} dishes"` | `` PrintfFormat`5..ctor ``, `box` | Print after the scope. SDK 0.29.0 and later accept [`sprintf` and `printfn`](temporary-scopes-newer.html#read-a-line-and-print-the-answer) |
| An array of strings written out with its items | `stelem.any`, the same name as for a long `+` | Make an empty `ResizeArray` and call `Add` |
| Reading one item of an array of strings, `names[0]` | `ldelem.any` | Read it before the scope, and use the value inside. A newer build accepts it |
| `try`, or a second scope inside the first | `nested exception handlers` | Close the first scope before you open the second |
| `items.Add` on a list from outside the scope | `growth of an outer list` | Add to it after the scope |
| `Console.WriteLine` | `Console.WriteLine` | Print after the scope, or use a [newer build](temporary-scopes.html#process-text-inside-a-scope) |
| `File.ReadAllText` and other file calls | the name of the call | [Read into a buffer](../../guides/system/read-and-write-files.html#where-the-strings-and-arrays-live) |
| `Task.Run`, `Fiber.Spawn` | the name of the call | Start the work after the scope has closed |

</div>

<div class="lang-text" data-lang="fsharp">

One `ZERO036` has another text:
`the F# temporary body was not inlined and can allocate a closure before the scope opens`. You see it when
the project sets `Optimize` to false and you use `temporary { ... }`. The compiler then makes an object for
the code in the braces, and that object is made too early. Use `use scope = Temporary.Open()`, or turn
optimization on again.

A loop inside `temporary { ... }` doesn't get as far as this check. The F# compiler itself reports `FS0708`.

</div>

## Fix ZERO035: an object is used too late

`ZERO035` means that an object made in the scope could be used after the scope has closed. There are
three common cases.

**You return the object.** Here the function returns a list, and the caller wants to count its items:

```csharp no-sample
static List<string> CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order;   // the list is freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO035"
let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order   // the list is freed here
```

```text
error ZERO035: ... 'order' may be used after disposal. Use it before
closing the scope.
```

`disposal` is the moment when the scope closes. Read what you need inside the function, and return the
number: `order.Count`. You get the same message when a variable from outside the scope still holds the list
after the scope has closed.

**You store the object somewhere that lives longer**, for example in a static field `last` (in F#, a
`let mutable` at the top level):

```text
error ZERO035: ... 'order' can outlive its temporary scope through field
'last'. Keep it local or copy it to longer-lived storage.
```

Store the number instead of the list.

**You put a new string into a list, with SDK 0.28.0 or earlier.** This one is surprising, because the list is temporary
as well:

```csharp no-sample
var labels = new List<string>();
string label = dish + " x 2";
labels.Add(label);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO035"
let labels = ResizeArray<string>()
let label = dish + " x 2"
labels.Add(label)
```

```text
error ZERO035: ... 'label' can outlive its temporary scope through a list
element. Keep it local or copy it to longer-lived storage.
```

SDK 0.29.0 and later accept this, as long as the list was made in the same scope. A list from outside the scope would
still hold the string after it is freed, so that stays an error.

Earlier versions don't keep track of what is in a list. They accept only items that were made before the
scope, such as `"Soup"` or a string that the caller passed in. In SDK 0.27.0 the same holds for the elements of an
array. Version 0.28.0 accepts new strings in an array that you made in the scope, but not in a list.
If you need a list of new strings there, use an [object scope](temporary-scopes.html#use-an-object-scope-instead).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

Both errors come from `sdk/ZeroCSharp.Bitcode/TemporaryCheck.cs`, which reads the compiled program.
`sdk/test/run.sh temporary` builds `sdk/test/fixtures/cstemporary` and `sdk/test/fixtures/fstemporary` once
for each mistake, and compares the messages.
