---
title: Language reference
index: 1
---

# Language reference

A ZeroScript program contains optional integer functions followed by
statements. Finish the main program with a top-level `return` of an integer
or a string. Finish each function with a top-level integer return.
Statements end with `;`. Blocks require braces.

## Names and values

Identifiers start with an ASCII letter or underscore. Later characters
may also be decimal digits. Names are case-sensitive. Use `let` for a
read-only binding and `var` for a mutable binding. Assignment preserves
the type. A block's bindings are local to that block. The language has
no imports or comments.

| Value | Example | Rules |
|---|---|---|
| Integer | `input * 2` | Signed 32-bit. Decimal literals range from 0 to 2147483647. |
| Boolean | `input >= 0` | Conditions require `true` or `false`. |
| String | `"Hello " + text` | Double quotes. Up to 256 UTF-16 units per string. |
| Array | `array(3)` | Zeroed integers with zero-based indexing. |
| Record | `{ amount: input, paid: input > 0 }` | Immutable named fields, declared with `let`. |

The read-only inputs `input` and `text` are an integer and a string.
The other reserved names are `true`, `false`, `array`, `if`, `else`,
`while`, `return`, `var`, `let`, `fn`, `int`, `await`, `scope` and `yield`.

## Expressions

Use parentheses for grouping. After calls, indexing and member access,
operators bind in the following order, strongest first.

| Operators | Meaning |
|---|---|
| `!`, unary `-` | Boolean negation and integer negation |
| `*`, `/`, `%` | Integer multiplication, division and remainder |
| `+`, `-` | Integer addition and subtraction, or string concatenation with `+` |
| `<`, `<=`, `>`, `>=` | Integer comparisons |
| `==`, `!=` | Equality and inequality of two integers, booleans or strings of the same type |

Integer arithmetic wraps at 32 bits. Division truncates toward zero.
Division and remainder report `ArithmeticError` for a zero divisor or
the minimum integer divided by −1. There are no implicit conversions.

Strings compare ordinally. Escape sequences are `\"`, `\\`, `\n`, `\r`
and `\t`. The expression `text.length` counts UTF-16 units. The expression
`text[0]` returns the first unit as a number and fails with
`IndexOutOfRange` for empty input.

## Branches, arrays and loops

This rule sums three consecutive numbers starting at `input`.
With `--input 4` it returns `15`.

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

Assignment shares array storage. A write requires a mutable binding.
A negative index or an index past the last element stops execution with
`IndexOutOfRange`. Arrays and strings share a 1,024-word heap per run.
Each allocation uses a header word plus one word per element or UTF-16
unit. Space lasts until the next start unless an explicit scope releases it.

## Reuse temporary storage

In a [source build](index.html#build-from-source), wrap temporary work in
`scope { ... }` to reuse the same heap space on each iteration. This loop
runs 1,000 times using just 11 heap words. It returns 1,000.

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

To keep one result, use a scope as the entire initializer of a `let` or
`var`, or as the right side of an assignment to a variable. Finish it with
one top-level `yield`. This example keeps a summary of three sales and
releases the original array. The total is 42.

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

You can yield an integer, boolean, string or integer array. An array from
outside keeps its identity. A new array or string survives in the enclosing
scope. All the temporary data and the result must fit together before exit.
Here the heap peaks at seven words and drops to three. Assigning another
array to a variable later does not free the previous array.

Inside a scope you can update outer numbers, booleans and array elements.
Rebinding an outer array or string is a type error. Use `yield` to take
the result out instead. A standalone scope has no `yield`. Neither form
allows `return` inside it. Each scope uses one hidden local slot.

Scopes can nest. Each `yield` keeps its result for one more level. Here
the inner scope keeps the string for the outer scope, which reads its
length and releases the string. The result is 5 and the heap is empty.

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

The limit is 16 nested blocks (four in compact mode), including `if` and
`while` blocks. The local slot limit still applies.

## Query integer arrays

In a [source build](index.html#build-from-source), use a LINQ-style query
to filter and transform values in one pass. With `input` set to 20 this
returns 42. These operations are newer than preview.9.

```text
var values = array(3);
values[0] = input;
values[1] = 1;
return values.Where(x => x > 0).Select(x => x * 2).Sum();
```

Start with a named integer array or an array field from the host.
Use zero or more `Where` and `Select` calls and finish with one of the
last four operations below. Use `values.length` for the original size.

| Operation | Result |
|---|---|
| `Where(x => x > 0)` | Keep items for which the condition is true. |
| `Select(x => x * 2)` | Map each current item to an integer. |
| `Sum()` or `Sum(x => x * 2)` | Add integers, wrapping at 32 bits. Empty input gives zero. |
| `Count()` or `Count(x => x > 0)` | Count all remaining items or only matches. |
| `Any()` or `Any(x => x > 0)` | Stop at the first match. Empty input gives false. |
| `All(x => x > 0)` | Stop at the first failure. Empty input gives true. |

A lambda has one integer parameter and an expression body. It can read
outer bindings and call available functions. Its parameter cannot shadow
another binding. Lambdas cannot escape the query or contain another query.

Use the query as the entire initializer of a variable, the right side of
a variable assignment, an integer return value or a boolean condition in
`if` or `while`. To use the result in arithmetic, bind it first.

```text
let a = array(3);
let total = a.Sum();
if (a.Any(x => x < 0)) { return -1; }
return total + input;
```

Each query compiles to one loop and uses three local slots. The loop
spends fuel even on rejected items. It creates no intermediate arrays.
Ordinary costs and limits apply to the lambda body, including allocations
and host calls. A host can pause between instructions with `Step(1)`.

## Records

A record groups integer, boolean and string fields. Fields have unique
names. Records cannot be nested, passed to a function or returned.

```text
let order = { total: input, tier: text };
var label = "unpaid";
if (order.total > 0) {
    if (order.tier == "gold") { label = "priority"; }
    else { label = "paid"; }
}
return label;
```

## Functions

A function accepts zero to four read-only integer arguments. It can
call itself or an earlier function. The main program counts as depth
zero. This rule returns `120` for `--input 5`.

```text
fn factorial(n: int) -> int {
    if (n <= 1) { return 1; }
    return n * factorial(n - 1);
}
return factorial(input);
```

A standard engine allows 16 functions, 16 active calls and 64 shared
operand slots. The compiler accepts up to 4,096 UTF-16 source units,
2,048 tokens by default and 512 instructions. Exceeding a compiler
limit returns `CompileLimitExceeded`.

## Embedded rules

Standalone rules have script functions, arrays and queries. An embedding
application can register fields, functions and named host methods.
The keyword `await` precedes a call to a registered asynchronous function.
The [embedding guide](../how-to/libraries/run-zeroscript.html) covers
permissions, timeouts and how to resume a paused rule.
