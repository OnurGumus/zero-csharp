---
title: Read keys one at a time
index: 3
---

# Read keys one at a time

A menu should react when the user presses `q`, without waiting for Enter. `Console.ReadLine` can't
do that, because it returns only after Enter. `Console.ReadKey` returns as soon as a key is pressed.
It works as in .NET, and it works on every target.

This loop prints what it learns about each key, until the user presses `q`:

<!-- sample: samples/Keys.cs readkey -->
```csharp
while (true)
{
    ConsoleKeyInfo key = Console.ReadKey(intercept: true);
    if (key.KeyChar == 'q')
        break;
    Console.WriteLine($"key {(int)key.Key,3} char {(int)key.KeyChar,4} "
        + $"shift {Has(key, ConsoleModifiers.Shift)} "
        + $"alt {Has(key, ConsoleModifiers.Alt)} "
        + $"ctrl {Has(key, ConsoleModifiers.Control)}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Keys.fs readkey -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let rec readKeys () =
    let key = Console.ReadKey(true)
    if key.KeyChar <> 'q' then
        printfn "key %3d char %4d shift %d alt %d ctrl %d"
            (int key.Key) (int key.KeyChar)
            (has key ConsoleModifiers.Shift) (has key ConsoleModifiers.Alt)
            (has key ConsoleModifiers.Control)
        readKeys ()
readKeys ()
```

`Has` (`has` in F#) is a small function in the sample. It returns 1 if Shift, Alt or Control was
held down with the key, by looking at `key.Modifiers`. Press Shift+Z, the Up arrow and F1, and the
loop prints:

```text
key  90 char   90 shift 1 alt 0 ctrl 0
key  38 char    0 shift 0 alt 0 ctrl 0
key 112 char    0 shift 0 alt 0 ctrl 0
```

A key has two parts, and you need both:

- `KeyChar` is the character, for keys that have one. Use it for letters and digits. Here it is 90,
  the code of `Z`.
- `Key` is a `ConsoleKey` value, which names the key itself. Use it for keys without a character,
  such as `ConsoleKey.UpArrow` or `ConsoleKey.F1`. Their `KeyChar` is 0.

`intercept: true` means that the key isn't shown on the screen. Without it, the character appears as
the user types it.

The arrows, Home, End, Page Up, Page Down, Insert, Delete and F1 to F12 all have their `ConsoleKey`.

## Check for a key without waiting

A game can't stop at every frame to wait for a key. `Console.KeyAvailable` is true when a key is
already there. Call `ReadKey` only then, and it returns at once.

## When the input isn't a keyboard

If the input comes from a file or from another program, `ReadKey` returns its characters one by one.
Terminals send an arrow key as a few characters that start with the Escape character, such as
`ESC [ A` for the Up arrow. `ReadKey` recognizes these in a file too and returns the arrow key.

This is different on .NET. There, `ReadKey` and `KeyAvailable` throw an `InvalidOperationException` as soon
as the input isn't a keyboard.

When that input ends, `ReadKey` has no key to return. It throws `InvalidOperationException`, which
ends the program, unless you catch it, with the message `Console.ReadKey: the end of input`.

## What each target can report

| Target | Where `ReadKey` gets the key | Shift, Alt, Control |
|---|---|---|
| Linux, macOS, in a terminal | the terminal, which stops waiting for Enter during the call | yes |
| Windows | the console's key events | yes |
| DOS | the console's key events | yes |
| UEFI | the firmware's keyboard | no |
| Commodore 64 | the keyboard buffer of its built-in system, the KERNAL | no |
| WebAssembly, microcontrollers | no terminal: always the next character of the input | only if the input contains a terminal's codes for them |
| any target, input from a file or a program | the next character of the input | only if the input contains a terminal's codes for them |

On DOS, reading from a real keyboard hasn't been tested. The tests feed it input from a file, which
works as on any target.

See also: [Read input from the user](read-input.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The example is in `samples/Keys.cs` and `samples/Keys.fs`. `test.sh` gives it its keys from
  `tests/input/Keys.txt`.
