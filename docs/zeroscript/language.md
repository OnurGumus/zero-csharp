---
title: Language reference
index: 1
---

# ZeroScript language reference

This page lists everything you can write in a ZeroScript rule. To follow along, run the examples with the
[command-line tool](index.html), or paste them in the
[box in your browser](../how-to/libraries/run-zeroscript.html). In the box, `input` is always 0 and `text` is empty.

Three parts of the language are newer than the published command-line tool, preview.9: `scope` blocks, array
queries, and `.length` of an array. They work in a program with `ZeroCSharp.Script` 0.26.0 or later, in the browser, and in a command-line tool
that you [build from source](index.html#build-from-source). The text below says so again.

## A complete rule

```text
fn discount(price: int) -> int {
    return price / 5;
}
var total = input;
if (text == "gold") {
    total = total - discount(total);
}
return total;
```

With `--input 2500 --text gold` the result is `2000`.

A rule has two parts. First come its functions, if it has any. Then come the statements that are run, from top to
bottom. The rule must end with a `return` of an integer or a string, outside any block.

- Every statement ends with `;`.
- The braces `{ }` after `if`, `else` and `while` are required, also around a single statement.
- There are no comments, and a rule can't import other files.

## The inputs

Each rule gets two values from outside. `input` is an integer and `text` is a string. If nobody sets them, they are 0
and empty. You can read them but not change them.

A program that runs the rule can add fields and functions of its own. See
[Rules inside a program](#rules-inside-a-program).

## Variables

`let` gives a name to a value that doesn't change. `var` makes a variable that you can change:

```text
let rate = 5;
var total = input;
total = total - total / rate;
return total;
```

A variable keeps its type. If it started as a number, you can't put a string in it. A variable made inside a block
`{ }` exists only in that block.

A name starts with a letter from A to Z, in upper or lower case, or with `_`. After that it can also have digits.
Upper and lower case are different, so `Total` and `total` are two names. These names are taken: `input`, `text`,
`true`, `false`, `array`, `if`, `else`, `while`, `return`, `var`, `let`, `fn`, `int`, `await`, `scope` and `yield`.

## Types

| Type | Example | Notes |
|---|---|---|
| Integer | `input * 2` | A whole number of 32 bits with a sign, like C#'s `int`. You can write numbers from 0 to 2147483647. For a negative one, put `-` in front. There are no fractions. |
| Boolean | `input >= 0` | `true` or `false`. The condition of `if` and `while` must be one. |
| String | `"Hello " + text` | In double quotes, with at most 256 characters (UTF-16 units). |
| Array | `array(3)` | A fixed number of integers. They are all 0 at first. |
| Record | `{ amount: input, paid: input > 0 }` | A few named values together. |

One type is never changed into another by itself. For example, `if (input)` is a `TypeError`. Write
`if (input != 0)`.

## Operators

From the strongest to the weakest. Use parentheses when you need another order.

| Operators | Meaning |
|---|---|
| `!`, `-` in front of a value | not, and the negative of a number |
| `*`, `/`, `%` | multiply, divide, remainder |
| `+`, `-` | add and subtract; `+` also joins two strings |
| `<`, `<=`, `>`, `>=` | compare two integers |
| `==`, `!=` | equal and not equal, for two integers, two booleans or two strings |

There is no "and" or "or" operator. Put one `if` inside another instead.

- **Dividing** cuts off the fraction: `-7 / 2` is `-3`, and `-7 % 2` is `-1`.
- **Dividing by zero** stops the rule with `ArithmeticError`. So does dividing the smallest integer, -2147483648,
  by -1.
- **A number that gets too large** continues at the other end, as in C#: `2147483647 + 1` is `-2147483648`.

## Strings

`text.length` is the number of characters. `text[0]` is the first one, as a number: for `Ann` it is 65, the code of
`A`. If there is no character at that place, the rule stops with `IndexOutOfRange`.

Both count in UTF-16 units, as .NET does, so an emoji counts as two. Two strings are equal only if all their characters
are the same, so `"Gold"` and `"gold"` are different.

Inside the quotes you can write `\"`, `\\`, `\n` (new line), `\r` and `\t` (tab).

## Decide and repeat

`if` with an optional `else` runs one of two blocks. `while` repeats a block for as long as its condition is true.
This rule adds three numbers, starting with `input`. With `--input 4` it adds 4, 5 and 6 and returns `15`:

```text
var values = array(3);
var total = 0;
var i = 0;
while (i < 3) {
    values[i] = input + i;
    total = total + values[i];
    i = i + 1;
}
return total;
```

## Arrays

`array(3)` makes an array with the places 0, 1 and 2. Reading or writing any other place stops the rule with
`IndexOutOfRange`. `values.length` is the number of places (not in preview.9 of the command-line tool).

To change the numbers in an array, make it with `var`. With `let` you can only read them.

If you assign an array to a second variable, both names mean the same array. After `let b = a;`, a change to `a[0]`
is also visible in `b[0]`.

Arrays and strings use the rule's memory, which has 1,024 words of 32 bits. Each array takes one word for each number
and one more. Each string takes one word for each character and one more. This memory isn't given back while the rule
runs. If it is full, the rule stops with `MemoryLimitExceeded`.

## Records

A record keeps a few values under names. It can hold integers, booleans and strings. After it is made, it can't be
changed, so it is always made with `let`:

```text
let order = { total: input, tier: text };
var label = "unpaid";
if (order.total > 0) {
    if (order.tier == "gold") { label = "priority"; }
    else { label = "paid"; }
}
return label;
```

You can't put a record inside another one, give it to a function, or return it.

## Functions

A function takes up to four integers and returns an integer. Its parameters can't be changed. It must be written before
the main part of the rule, and it can call itself and the functions above it. With `--input 5`, this rule returns
`120`:

```text
fn factorial(n: int) -> int {
    if (n <= 1) { return 1; }
    return n * factorial(n - 1);
}
return factorial(input);
```

Like the rule itself, a function must end with a `return` outside any block. If functions call each other more than 16
levels deep, the rule stops with `CallDepthExceeded`.

<a id="query-integer-arrays"></a>

## Query integer arrays

This needs `ZeroCSharp.Script` 0.26.0 or later, or a [tool built from source](index.html#build-from-source).

Instead of writing a loop, you can filter an array and compute a result from it in one expression. The names are those
of LINQ in C#. With `input` set to 20, this rule returns 42:

```text
var values = array(3);
values[0] = input;
values[1] = 1;
return values.Where(x => x > 0).Select(x => x * 2).Sum();
```

Read it from left to right. Take the numbers in `values`, keep those above 0, double each, and add them up. You start
with an array in a variable, or with an array field that the program added. Then you may use `Where` and `Select`, as
often as you like, and you end with one of the last four:

| Operation | Result |
|---|---|
| `Where(x => x > 0)` | Keeps the numbers for which the condition is true |
| `Select(x => x * 2)` | Replaces each number with a new one |
| `Sum()` or `Sum(x => x * 2)` | The sum. For an empty array it is 0. |
| `Count()` or `Count(x => x > 0)` | How many there are, or how many match |
| `Any()` or `Any(x => x > 0)` | Whether there is one, or one that matches. It stops at the first. |
| `All(x => x > 0)` | Whether all match. It stops at the first that doesn't. For an empty array it is true. |

The part `x => x > 0` is a small function that is used for each number. It can use the other variables and functions of
the rule. Its name, here `x`, must not be the name of another variable, and it can't contain another query.

A query must stand alone. It can be the whole value of a variable, the whole value of a `return` that gives an integer,
or the whole condition of an `if` or `while`. To compute with the result, put it in a variable first:

```text
let a = array(3);
let total = a.Sum();
if (a.Any(x => x < 0)) { return -1; }
return total + input;
```

A query makes no extra arrays. It costs fuel for each number, also for those that are filtered out.

<a id="reuse-temporary-storage"></a>

## Free memory inside a loop

This needs `ZeroCSharp.Script` 0.26.0 or later, or a [tool built from source](index.html#build-from-source).

A rule's memory isn't given back while it runs, so a loop that makes an array each time soon stops with
`MemoryLimitExceeded`. Put the work in a `scope` block. At its end, everything that was made inside it is freed:

```text
var i = 0;
while (i < 1000) {
    scope {
        var scratch = array(10);
        scratch[0] = i + 1;
        i = scratch[0];
    }
}
return i;
```

The loop makes 1,000 arrays but never uses more than 11 words, because each array takes the place of the one before. The
result is 1000.

### Keep one result of a scope

To take something out of a scope, use the scope as the value of a variable, and end it with `yield`. This rule makes an
array with three sales, keeps a short summary with the number of sales and their sum, and frees the rest. It returns 42:

```text
let summary = scope {
    var sales = array(3);
    sales[0] = 10;
    sales[1] = 12;
    sales[2] = 20;
    let total = sales.Sum();
    var row = array(2);
    row[0] = sales.length;
    row[1] = total;
    yield row;
};
return summary[1];
```

```text
 inside the scope    [ sales: 1 + 3 words ][ row: 1 + 2 words ]     7 words
 after the scope     [ row: 1 + 2 words   ]                         3 words
```

You can `yield` an integer, a boolean, a string or an array.

### Rules for scopes

- Inside a scope you can change numbers, booleans and the places of arrays that were made outside. You can't put
  another array or string into a variable from outside, because it might be freed at the end. Use `yield` for that.
- A scope that is the value of a variable has exactly one `yield`, as its last statement. A scope that stands alone has
  none.
- There can be no `return` inside a scope.
- The data in the scope and the result must fit in memory together, until the scope ends.
- If you give a variable a new array later, the old one isn't freed.

Scopes can stand inside each other. Each `yield` takes its value one level out. In this rule the inner scope gives the
string to the outer one, which returns only its length. The result is 5, and no memory is in use at the end:

```text
let size = scope {
    let name = scope {
        let scratch = array(10);
        yield "Alice";
    };
    yield name.length;
};
return size;
```

## Limits

| What | At most |
|---|---|
| Length of a rule | 4,096 characters (UTF-16 units) |
| Words and signs in it (tokens) | 2,048, unless the program that runs it changes this |
| Instructions after compiling | 512 |
| Functions | 16 |
| Calls inside each other | 16 |
| Blocks inside each other, with `if`, `while` and `scope` | 16 |
| Values kept while an expression is computed | 64 |
| Memory for arrays and strings | 1,024 words |

A rule that is too large for the compiler gives `CompileLimitExceeded`. Each function, and the main part, also has a
limited number of places for variables: 32. A query uses three of them and a scope uses one.

Programs for very small machines can use a compact version, with much lower limits, for example 4 blocks inside each other.

<a id="embedded-rules"></a>

## Rules inside a program

A C# or F# program that runs a rule can add fields, such as `order.total`, and functions, such as `price(7)`. If a
function has to wait for something, the program adds it as an async function, and the rule must write `await` in front of
the call:

```text
return await price(input);
```

[Give a rule access to your data](../how-to/libraries/call-your-code-from-a-rule.html) shows the program's side.
