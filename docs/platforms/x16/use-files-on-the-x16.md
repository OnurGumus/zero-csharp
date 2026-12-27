---
title: Use files on the X16
index: 5
---

# Use files on the X16

A program for the Commander X16 can read and write files on the SD card, for example to save a high
score or to load a level. You use the same `File` and `Directory` classes as on other targets. This
page shows the usual calls, how to list a folder, and what the X16's disk does differently.

## Write and read a file

```csharp no-sample
File.TryWriteAllText("notes.txt", "hello\n");
File.TryAppendAllText("notes.txt", "more\n");
ShowFile("notes.txt");

static void ShowFile(string path)
{
    Arena arena = Arena.Create(1024);
    if (File.TryReadAllText(arena, path, out string text))
        Console.Write(text);
    else
        Console.WriteLine("Can't read the file.");
    unsafe { arena.Destroy(); } // SAFETY: text isn't used after this.
}
```

```text
hello
more
```

`TryWriteAllText` makes the file, or replaces it, and `TryAppendAllText` adds a line. `TryReadAllText` makes the string in an
[arena](../../reference/glossary.html#arena), a block of memory that you can free all at once. For bytes there are
`TryWriteAllBytes` and the calls in [Read and write files](../../guides/system/read-and-write-files.html).

**Free the text when you have used it.** The X16 has little memory, and nothing frees it for you. Without `arena.Destroy()`,
every call of `ShowFile` would keep 1 KB or more of the heap. With it, 100 calls in the emulator left nothing behind.
The two writing calls create no objects.

**Use the calls that start with `Try`.** They return `false` when something goes wrong. `WriteAllText`,
`AppendAllText`, `WriteAllBytes` and the `ReadAll...` calls throw an exception, as .NET's do, and on
the X16 an exception ends the program. For a `FileStream`, use `FileStream.TryOpen`. It returns
`false` if the open failed and gives you the reason in an `out FileError` argument.

Where is the disk? In the emulator, it is the folder on your PC that you give with `-fsroot`. On a real
X16 it is the SD card.

## Names, folders and drives

- **Names** can be long and can have spaces, up to about 70 characters with the folder. Capital and
  small letters find the same file. A comma, `*` or `?` isn't allowed, because the X16's disk system
  gives them a meaning.
- **Folders:** `"folder/name"` starts from the current folder and `"/folder/name"` from the root.
  `Directory.SetCurrentDirectory` changes the current folder.
- **Another drive:** a path can start with `#`, a number and a colon, such as `"#9:data.bin"`. The
  number, 8 to 30, is a drive on the serial bus, the X16's port for old Commodore disk drives. Without
  it you get the drive that the program was loaded from. That is 8 for the SD card.

If a drive isn't there, the call fails, and **all the files that your program has open are closed**. The
X16's system can't open anything else until that is done.

The disk system's own way of writing a path works too: `//folder/:name` is from the root and
`/folder/:name` is from the current folder. It is better to use plain paths
([below](#in-the-emulator-and-on-a-card) says why).

<a id="folders"></a>

## List a folder

```csharp no-sample
Span<char> name = stackalloc char[80];
if (Disk.OpenDirectory())  // the current folder; or OpenDirectory("levels")
{
    while (Disk.Next())
    {
        int length = Disk.CopyName(name);       // and Disk.Size, Disk.IsFolder
        Out.Line(name[..length]);
    }
}
Disk.Command("md:levels");  // make a folder; "cd:..", "rd:levels", "r:new=old"
```

`Disk` is a class for the X16 only. `OpenDirectory` reads the folder, and each call of `Next` moves to
the next file or folder in it. `CopyName` copies the name into your buffer, and `stackalloc`
makes a buffer that disappears when the method returns. So you can list folders as often as you like, and no memory is
lost. `Out.Line` writes a line ([Out](../../reference/glossary.html#out-and-in)). `OpenDirectory`
returns `false` for a folder or a drive that isn't there.

`Disk.Command` sends a command to the drive: `md:` makes a folder, `rd:` removes one, `cd:` goes to one
and `r:new=old` renames a file.

`OpenDirectory` reads the whole folder at once into one [bank](build-for-cx16.html#the-memory), the
last one. A program that uses it has one bank less for its own data. There is a reason: the X16's disk
system can't use other files while a folder is being read. It would end the list early, return nonsense
or hang. Because the list is complete before your loop starts, the loop may open, write and delete
files. A bank holds about 250 entries, and `Disk.IsComplete` is `false` if there were more.

`Directory.Enumerate` is the portable way to do the same. It keeps the entries on the heap, the memory
that ordinary objects come from, until the loop ends.

## The other file calls

Most of `File`, `Directory`, `Path` and `FileStream` works as on the other targets:

```csharp no-sample
File.GetInfo("a.txt", out FileStatus info);  // length, date, folder or not
File.Move("a.txt".AsSpan(), "levels/a.txt", overwrite: true);
Directory.CreateDirectory("levels/deep".AsSpan());
foreach (DirectoryEntry entry in Directory.Enumerate("levels")) { }
```

- **Asynchronous calls** such as `ReadAllTextAsync` need threads. A program that uses them doesn't
  build for the X16.
- **`File.Delete(path.AsSpan())`** returns `false` for a file that isn't there.
- **Code size:** these calls bring much code into the program, so leave out what you don't need. Your
  program will probably keep [code in banks](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16). If you only want to load a file
  into memory, [`Banks.Load`](use-banked-ram-on-the-x16.html#loading-a-file-into-the-banks) is much
  smaller.

## Save a level many times

If the whole save fits in one buffer, use `File.TryWriteAllBytes`. It creates no
objects. If you write the save in parts, a `FileStream` lets you write a few
bytes at a time. Its default buffer takes 4 KB. Even with a smaller buffer,
closing the file leaves the stream and buffer on the heap.

With a native SDK build newer than 0.27.0, open a [temporary scope](../../memory/temporary/temporary-scopes.html)
for each save. This example writes the level number with a 64-byte buffer.
Import `System.IO` and `System.Runtime.CompilerServices`.

<!-- sample: sdk/test/fixtures/temporaryx16/Program.cs save -->
```csharp
static bool Save(byte level)
{
    using var scope = Temporary.Open();
    return WriteLevel(level);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static bool WriteLevel(byte level)
{
    if (!FileStream.TryOpen("round.bin", FileMode.Create, FileAccess.Write,
            out var save, out _, 64)) return false;
    save.WriteByte(level);
    save.Dispose();
    return true;
}
```

`TryOpen` creates the file or replaces its contents. If the drive cannot open
it, `Save` returns `false`. On success, `Dispose` flushes the buffer and closes
the file. The scope then reclaims the objects. If a write itself fails, the
exception still ends the program.

Keep `WriteLevel` separate. `NoInlining` lets the linker move it into a
[code bank](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16). The single function was too large for
the X16's fixed RAM in this test. In the emulator, 100 saves after the first
one used no additional heap space.

## What is slow, and what the limits are

- **Four files** can be open at once.
- **A path** can be at most 127 bytes long.
- **`File.Exists` and `File.GetInfo` read the folder's list,** because the drive has no command that
  asks about one file. In a large folder that takes time.
- **Moving about in a file.** The disk system can't jump in a file that is open only for reading.
  `Seek` forward reads up to the place, and `Seek` backward opens the file again. `Length` reads the
  whole file through twice. A `FileStream` opened with `FileAccess.ReadWrite` can move anywhere at no
  cost.
- **A file open for writing or appending** can only go on from where it is. `File.OpenAppend` adds to a
  file, for which it reads the folder's list to find the end, and `File.Create` replaces one.
- **Bytes stay as they are.** Every file is read and written byte for byte, with no change to line
  endings.

On a drive on the serial bus, a few things are different. The library was made for them, but **nothing
here was tried with one**:

- Reading and writing in the same file isn't possible.
- Sizes are counted in blocks of 254 bytes, so `Disk.Size` is the size or a little more. After you
  append to a file, its `Position` and `Length` are only about right.

## In the emulator, and on a card

With `-fsroot`, the emulator answers the disk commands itself, from a folder on your PC. It is less
strict than a real card, and it handles folders differently:

- The list of a named folder shows the root instead. So `Directory.Enumerate("levels")` and
  `Disk.OpenDirectory("levels")` don't work there.
- `Directory.Delete(path.AsSpan(), recursive: true)` fails with `NotFound`.
- It doesn't understand a folder in the form `/folder/:name`. A command such as `s/folder/:name`, which
  deletes a file, then deletes the file of that name in the root, and **that is a file on your
  computer**. The library always sends plain paths. In `Disk.Command`, do the same and write
  `s:folder/name`.

To test folders, let the emulator use an image of an SD card in place of a folder. Its release has an
empty one.

## How it works

The library calls the file routines of the KERNAL, the X16's operating system. The C library that comes
with the 6502 compiler has its own, but they are made for old Commodore drives. They can't open a file
on the SD card for reading, and they allow only 16 characters in a name. Reading and writing in the
same file uses a mode of the X16's disk system (CMDR-DOS), `,M`, together with its position command.

See also: [Read and write files](../../guides/system/read-and-write-files.html) and [Keep data in banked
RAM](use-banked-ram-on-the-x16.html#keep-data-in-the-x16s-banked-ram).
