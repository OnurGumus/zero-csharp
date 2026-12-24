---
title: Read many database rows
index: 7
---

# Read many database rows without using more and more memory

In a .NET program you can call `reader.GetString(0)` a million times and forget about the strings,
because the garbage collector frees them. A zero program has no garbage collector. Each string stays
in memory until the program ends, so a long query, or a server that runs a query for every request,
uses more and more memory.

This page shows two ways to read all the rows and keep the memory the same. They work with SQLite and
with PostgreSQL. To connect to a database and run a query, see
[Use SQLite or PostgreSQL](databases.html).

| Your loop needs | Use |
|---|---|
| to look at the characters of a text, and not a `string` object | [one buffer for all rows](#read-into-one-buffer) |
| a real `string`, for example to pass to other code | [one arena, emptied after each row](#free-the-strings-after-each-row) |
| only numbers and booleans | nothing special: see [Numbers need no memory](#numbers-need-no-memory) |

If your program already frees everything after each request, with a
[temporary scope](../memory/temporary-scopes.html) or an
[object scope](../../concepts/glossary.html#object-scope) around the whole request, the strings of a
short query are freed with the rest. Then you need neither of these.

<a id="reuse-a-buffer"></a>

## Read into one buffer

A **buffer** is a block of memory that you make once and fill again for every row. Two methods copy a
column into it instead of making a new object:

| Method | Reads | SQLite columns | PostgreSQL columns |
|---|---|---|---|
| `TryCopyUtf8` | text, as UTF-8 bytes | `TEXT` | `text`, `varchar`, `char` and `name` |
| `TryCopyBytes` | binary data | `BLOB` | `bytea`, in the server's default format (hex) |

They are additions of this library. .NET's `DbDataReader` doesn't have them.

This example counts the names that start with a small `o`. The first column of the query holds the
name, and no name is longer than 256 bytes:

<!-- sample: sdk/test/fixtures/database/Program.cs copy-utf8 -->
```csharp no-check reason="Built by the database SDK test"
Span<byte> buffer = stackalloc byte[256];
int matches = 0;
while (reader.Read())
{
    if (reader.IsDBNull(0)) continue;
    if (!reader.TryCopyUtf8(0, buffer, out int size))
        throw new InvalidOperationException("Name exceeds 256 bytes.");
    if (size > 0 && buffer[0] == (byte)'o') matches++;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/databasefs/Program.fs copy-utf8 -->
```fsharp no-check reason="Built by the database SDK test"
let countMatches (reader: DbDataReader) =
    let buffer = Array.zeroCreate<byte> 256
    let mutable matches = 0
    while reader.Read() do
        if not (reader.IsDBNull(0)) then
            let mutable size = 0
            if not (reader.TryCopyUtf8(0, Span<byte>(buffer), &size)) then
                failwith "Name exceeds 256 bytes."
            if size > 0 && buffer.[0] = byte 'o' then
                matches <- matches + 1
    matches
```

<div class="lang-text" data-lang="csharp">

`stackalloc byte[256]` makes room for 256 bytes in the method's own memory, which is given back when
the method returns. It stands before the loop, so there is one buffer for all rows.

</div>

<div class="lang-text" data-lang="fsharp">

`Array.zeroCreate<byte> 256` makes one array of 256 bytes. It stands before the loop, so there is one
buffer for all rows.

</div>

`TryCopyUtf8` puts the bytes of the name in the buffer and their number in `size`. Read only the first
`size` bytes, because what comes after them is left over from an earlier, longer name. The bytes
are UTF-8, in which every plain English letter is one byte, so comparing the first byte with `o` is
correct.

What can happen in a call:

| Case | Result |
|---|---|
| The value fits | `true`. The bytes stay in the buffer until you write over them, also after the next `Read()` or `Close()`. |
| The buffer is too small | `false`. The buffer is unchanged and `size` is the size you need. You can call it again for the same row with a larger buffer. |
| The value is empty | `true`, with a `size` of zero |
| The column is null, or has another type | The call throws `InvalidCastException`. This is why the loop asks `IsDBNull` first. |

<a id="reuse-one-arena-for-consecutive-scopes"></a>

## Free the strings after each row

If you need a real `string`, let it be made in an **arena**. An arena is a block of memory that gives
out pieces from front to back, and can take them all back at once. An **object scope** is a block of
code whose new objects come from an arena. When the block ends, those objects are gone and the arena
is empty again.

So make one arena before the loop, and open an object scope in it for each row:

<!-- sample: sdk/test/fixtures/database/Program.cs row-scopes -->
```csharp no-check reason="Built by the database SDK test"
Arena rows = Arena.Create(4096);
int characters = 0;
while (reader.Read())
{
    Arena.ObjectScope row;
    // SAFETY: only a count escapes.
    unsafe { row = rows.OpenObjectScope(); }
    using (row)
    {
        string name = reader.GetString(0);
        characters += name.Length;
    }
}
unsafe { rows.Destroy(); } // SAFETY: all row scopes have closed.
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/databasefs/Program.fs row-scopes -->
```fsharp no-check reason="Built by the database SDK test"
[<Safety "Only a count leaves each row scope.">]
let countCharacters (reader: DbDataReader) =
    let rows = Arena.Create(4096un)
    let mutable characters = 0
    while reader.Read() do
        use _ = rows.OpenObjectScope()
        let name = reader.GetString(0)
        characters <- characters + name.Length
    rows.Destroy()
    characters
```

The example adds up the lengths of all names. The string is needed only until its length has been
added. Look at how each row's string goes into the same place in the arena:

```text
 row 1    arena: [ "one"             ]     scope opens, string is made
          arena: [                   ]     scope ends, arena is empty
 row 2    arena: [ "two"             ]     same place again
          arena: [                   ]
 ...
 after the loop, Destroy() gives the arena's memory back to the system
```

The reader itself was made before the loop, outside the scope, so it stays valid from row to row.

<div class="lang-text" data-lang="csharp">

`OpenObjectScope` is in an `unsafe` block. It means that you promise something the compiler can't
check: nothing keeps a reference to the string after the scope has ended. Here only a number leaves
the block, so the promise holds.

</div>

<div class="lang-text" data-lang="fsharp">

The attribute `[<Safety "...">]` says why the code is right. You promise something the compiler can't
check: nothing keeps a reference to the string after the scope has ended. Here only a number leaves
the loop's body, so the promise holds.

</div>

It would be broken if you put the string in a list that was made outside, or passed it to work that is
still running when the row is done. The next row would then write over the string.
To keep one of the strings, [copy it out of the arena](../memory/keep-a-string.html).

A build newer than SDK 0.27.0 can check [a temporary scope around the whole query](databases.html#read-a-column-that-can-be-null).
Here the reader lives across many scopes, one per row. The SDK can't check a call to
`GetString` on that older reader, so this example uses an arena.

To have the lifetimes in such a method checked, give it the arena and the reader as parameters and
mark it with `[NoEscape]`. [Check row lifetimes](../errors/prove-nothing-outlives-a-scope.html#check-row-lifetimes-with-noescape)
shows this with the DotNetProve tool.

## Numbers need no memory

`GetInt32`, `GetInt64`, `GetDouble` and `GetBoolean` return the value directly and make no object. Use
them for numbers and booleans.

`GetValue` and `ExecuteScalar` return an `object`, so they make one for each value. That is fine for a
single value, but not in a long loop.

## What still takes memory

- Opening a connection, running a command and making a reader allocate a few objects each time. Do
  these outside the loop over the rows.
- PostgreSQL loads the whole result of a query into memory before you read the first row. If a query
  can return very many rows, add a `LIMIT` to it and read the rows in parts. SQLite reads row by
  row. Closing the reader frees the database's own copy of the result.

[Memory without a GC](../../concepts/memory.html) explains arenas and scopes from the beginning.
