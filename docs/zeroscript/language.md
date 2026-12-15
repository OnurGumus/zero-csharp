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
`while`, `return`, `var`, `let`, `fn`, `int` and `await`.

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
unit. Space is reclaimed at the next start.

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

Standalone rules can only call script functions and use the built-in
array constructor. An application can register extra fields or functions.
The keyword `await` precedes a call to a registered asynchronous function.
The [embedding guide](../how-to/libraries/run-zeroscript.html) covers
permissions, timeouts and how to resume a paused rule.
