---
title: Compress data
index: 2
---

# Compress data

A log file with many similar lines can become a hundred times smaller when you compress it. This page shows how to
compress a file with gzip and unpack it again, and how to make and read ZIP files. The classes are the ones from .NET's
`System.IO.Compression`.

## Add the package

You need SDK 0.23.0 or later. Add this to your project file, inside `<Project>`:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Compression" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

[Optional libraries](optional-libraries.html#add-a-package) explains the two parts with `$`. If you build your project as
a .NET program too, nothing else is needed there, because .NET has these classes.

## Compress one file

This program writes a log file with 1000 equal lines, compresses it to `log.txt.gz`, and prints both sizes:

```csharp no-sample
using System;
using System.IO;
using System.IO.Compression;

using (var log = new StreamWriter(File.Create("log.txt")) { NewLine = "\n" })
    for (int i = 0; i < 1000; i++)
        log.WriteLine("A line that is repeated many times.");

Pack("log.txt", "log.txt.gz");
Console.WriteLine($"{new FileInfo("log.txt").Length} bytes");
Console.WriteLine($"{new FileInfo("log.txt.gz").Length} bytes");

static void Pack(string source, string target)
{
    using var input = File.OpenRead(source);
    using var output = File.Create(target);
    using var gzip = new GZipStream(output, CompressionMode.Compress);
    input.CopyTo(gzip);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO
open System.IO.Compression

let pack (source: string) (target: string) =
    use input = File.OpenRead(source)
    use output = File.Create(target)
    use gzip = new GZipStream(output, CompressionMode.Compress)
    input.CopyTo(gzip)

let writeLog () =
    use log = new StreamWriter(File.Create("log.txt"), NewLine = "\n")
    for _ in 1 .. 1000 do
        log.WriteLine("A line that is repeated many times.")

writeLog ()
pack "log.txt" "log.txt.gz"
printfn "%d bytes" (FileInfo("log.txt").Length)
printfn "%d bytes" (FileInfo("log.txt.gz").Length)
```

```text
36000 bytes
516 bytes
```

A [stream](../system/use-streams.html) is an object that you read bytes from or write bytes to, such as an open file. A
`GZipStream` is put around another stream, here the output file. Whatever you write into the `GZipStream` arrives in the
file in compressed form. `CopyTo` reads the input in pieces and writes each one, so
this also works for a file that is larger than the memory.

**Don't forget `using` in C# or `use` in F#.** The end of the compressed data is written only when the `GZipStream` is
closed. Without that, the file is cut off and nobody can unpack it.

Real data has fewer repetitions, so it doesn't shrink this much. Data that is compressed already, such as a JPEG picture,
doesn't get smaller at all.

### Compress many files

`using` closes the files, but it doesn't free the memory of the streams. A native Zero program has no garbage collector,
so this memory stays in use until the program ends. Each call of `Pack` leaves 61 KB, mostly buffers. For one file that
doesn't matter. A program that compresses a log every minute needs almost 90 MB more each day.

So call `Pack` in an **object scope**. While the scope is open, new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that you make once. When it closes, they are all freed, and the
next file uses the same memory:

```csharp no-sample
Arena work = Arena.Create(64 * 1024);   // made once
foreach (string log in new[] { "monday.txt", "tuesday.txt" })
    PackAndFree(work, log);

static void PackAndFree(Arena work, string source)
{
    Arena.ObjectScope scope;
    // SAFETY: Pack returns nothing and keeps nothing.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Pack(source, source + ".gz");
}   // the new name, the streams and their buffers are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "pack returns nothing and keeps nothing">]
let packAndFree (work: Arena) (source: string) =
    arena work {
        pack source (source + ".gz")
    }   // the new name, the streams and their buffers are freed here

let work = Arena.Create(64un * 1024un)   // made once
for log in [ "monday.txt"; "tuesday.txt" ] do
    packAndFree work log
```

We called it 100 times, and the heap grew 0 bytes. A [temporary scope](../memory/temporary-scopes.html) would be
simpler, but the SDK can't check these streams in it and stops with `ZERO036`.

Calls that use the same arena must run one after another. Give each thread, and each task or fiber that can wait in the
middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

If compressing can fail and the program should go on, put the [`Catch.Run`](../errors/recover-from-errors.html) inside the
scope. An exception that leaves the scope also leaves its objects in the arena.

## Unpack it again

Now the `GZipStream` goes around the input, with `CompressionMode.Decompress`, and you read from it:

```csharp no-sample
static void Unpack(string source, string target)
{
    using var input = File.OpenRead(source);
    using var gzip = new GZipStream(input, CompressionMode.Decompress);
    using var output = File.Create(target);
    gzip.CopyTo(output);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let unpack (source: string) (target: string) =
    use input = File.OpenRead(source)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    use output = File.Create(target)
    gzip.CopyTo(output)
```

`Unpack("log.txt.gz", "back.txt")` gives a file with the same contents as `log.txt`.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each call leaves 45 KB. Call it in an
[object scope](#compress-many-files), as with `Pack`.

</div>

Always read to the end, as `CopyTo` does. A gzip file ends with a checksum, a number that is computed from the data. Only at
the end can the stream compare it and tell you that the file is damaged.

## Compress data in memory

Use a `MemoryStream` in place of the file. You need one more argument, `leaveOpen: true`. Without it, closing the
`GZipStream` also closes the `MemoryStream`, and you couldn't read the result from it:

```csharp no-sample
byte[] data = File.ReadAllBytes("log.txt");
var packed = new MemoryStream();
using (var gzip = new GZipStream(
    packed, CompressionMode.Compress, leaveOpen: true))
    gzip.Write(data);
Console.WriteLine($"{packed.Length} bytes packed");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let data = File.ReadAllBytes("log.txt")
let packed = new MemoryStream()
do
    use gzip = new GZipStream(packed, CompressionMode.Compress, true)
    gzip.Write(data, 0, data.Length)
printfn "%d bytes packed" packed.Length
```

```text
516 bytes packed
```

`packed.ToArray()` gives you the bytes. To unpack from the same `MemoryStream`, set `packed.Position = 0` first, because
the position is at the end after writing.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The contents of the file, the `MemoryStream` and its buffer all stay. Do this in a
function with an [object scope](#compress-many-files), and use the packed bytes there, for example to send them.

</div>

## Limit the size when the data comes from someone else

A compressed file of a few kilobytes can unpack to gigabytes. If a stranger sends you such a file, `CopyTo` would fill
your memory or your disk. So decide how much you accept, and stop there. This function returns nothing if the content is
too large:

```csharp no-sample
// Returns the content, or null if it is larger than limit bytes.
static byte[] TryUnpack(string path, int limit)
{
    using var input = File.OpenRead(path);
    using var gzip = new GZipStream(input, CompressionMode.Decompress);
    var room = new byte[limit + 1];
    int count = gzip.ReadAtLeast(room, room.Length,
        throwOnEndOfStream: false);
    return count > limit ? null : room.AsSpan(0, count).ToArray();
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
// Returns the content, or None if it is larger than limit bytes.
let tryUnpack (path: string) (limit: int) =
    use input = File.OpenRead(path)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    let room: byte[] = Array.zeroCreate (limit + 1)
    let count = gzip.ReadAtLeast(Span<byte>(room), room.Length, false)
    if count > limit then None else Some(Array.sub room 0 count)
```

The array has room for one byte more than the limit. `ReadAtLeast` fills it, or stops earlier at the end of the data. If
even the extra byte was filled, there was too much. With `log.txt.gz` from above, a limit of 1000 gives `null` or `None`,
and a limit of 100,000 gives all 36,000 bytes.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each call makes an array of the size of the limit, and a second one for the result.
Call it in an [object scope](#compress-many-files) and use the content there, before the scope closes.

</div>

<a id="compression-and-zip-files"></a>

## Put several files in a ZIP file

gzip compresses one stream of bytes, and knows nothing about files. A ZIP file holds several files, each with a name.
This program creates one with two entries, and then lists what is in it:

```csharp no-sample
using System;
using System.IO;
using System.IO.Compression;

File.WriteAllText("b.txt", "second");
using (var zip = ZipFile.Open("notes.zip", ZipArchiveMode.Create))
{
    zip.CreateEntryFromFile("b.txt", "old/b.txt");
    using var writer =
        new StreamWriter(zip.CreateEntry("c.txt").Open());
    writer.WriteLine("made in memory");
}

using (var zip = ZipFile.OpenRead("notes.zip"))
{
    foreach (ZipArchiveEntry entry in zip.Entries)
        Console.WriteLine($"{entry.FullName}: {entry.Length} bytes");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO
open System.IO.Compression

let makeZip () =
    use zip = ZipFile.Open("notes.zip", ZipArchiveMode.Create)
    zip.CreateEntryFromFile("b.txt", "old/b.txt") |> ignore
    use writer = new StreamWriter(zip.CreateEntry("c.txt").Open())
    writer.WriteLine("made in memory")

let listZip () =
    use zip = ZipFile.OpenRead("notes.zip")
    for entry in zip.Entries do
        printfn "%s: %d bytes" entry.FullName entry.Length

File.WriteAllText("b.txt", "second")
makeZip ()
listZip ()
```

```text
old/b.txt: 6 bytes
c.txt: 15 bytes
```

- `CreateEntryFromFile` takes the name of the file on your disk, and then the name that it gets in the ZIP file. A `/` in
  that name makes a folder.
- `CreateEntry` makes an empty entry, and `Open` gives you a stream to write its contents. Finish one entry before you
  start the next.
- Closing the archive writes its list of entries. So `using` or `use` is needed here too.

**`ZipArchiveMode.Create` doesn't replace an existing file.** If you run the program twice, the second run stops with an
`IOException`: `The file '/home/ann/notes.zip' already exists.` Delete the old file first with
`File.Delete("notes.zip")`, which does nothing if there is none.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Making a ZIP file and reading it leaves about 100 KB. Do both in a function with an
[object scope](#compress-many-files).

</div>

### Take one file out of a ZIP file

<!-- sample: sdk/test/fixtures/optional/Program.cs archive -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using (var file = ZipFile.Open("test.zip", ZipArchiveMode.Create))
    file.CreateEntryFromFile("item.txt", "item");
using (var file = ZipFile.OpenRead("test.zip"))
    file.GetEntry("item").ExtractToFile("copy.txt");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs archive -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
do
    use file = ZipFile.Open("test.zip", ZipArchiveMode.Create)
    file.CreateEntryFromFile("item.txt", "item") |> ignore
do
    use file = ZipFile.OpenRead("test.zip")
    file.GetEntry("item").ExtractToFile("copy.txt")
```

This puts an existing file, `item.txt`, into a new archive under the name `item`. Then it takes the entry out again as
`copy.txt`, with the same contents.
As above, use an [object scope](#compress-many-files) if you do this for many archives.

`GetEntry` returns `null` if there is no entry with that name. `ExtractToFile` doesn't replace an existing file. To
allow that, write `ExtractToFile("copy.txt", overwrite: true)`; in F#, `overwrite = true`.

**Choose the name of the new file yourself**, as this example does. The names in a ZIP file come from the person who made it. A
name such as `../../settings.txt` could make your program write outside the folder that you wanted.

There are no methods that pack or unpack a whole folder at once. `ZipFile.CreateFromDirectory` and
`ZipFile.ExtractToDirectory` are missing. Go through the files or the entries in a loop.

## When something goes wrong

These problems throw an exception. In a native Zero program a `catch` block never runs, so use
[`Catch.Run`](../errors/recover-from-errors.html) to handle them.

| Message | What it means |
|---|---|
| `The file '…' already exists.` | the ZIP file to create, or the file to extract to, is there already |
| `Invalid or unsupported ZIP archive.` | this isn't a ZIP file, it is damaged, or it uses a feature that isn't supported |
| `Invalid compression header or checksum.` | this isn't gzip data, or it was changed |
| `Invalid DEFLATE data.` | the data is damaged, or the end is missing |

The last three are of the type `InvalidDataException`.

## What is supported

- **Formats for one stream:** gzip (`GZipStream`), zlib (`ZLibStream`) and raw DEFLATE (`DeflateStream`). All three use the
  same compression and differ only in the few bytes around it. Brotli isn't supported.
- **`CompressionLevel`:** `Fastest`, `Optimal`, `NoCompression` and `SmallestSize`. `SmallestSize` gives the same
  result as `Optimal`.
- **ZIP:** archives in one file, with names in UTF-8, and entries that are compressed with DEFLATE or not at all.
- **Not in ZIP:** changing an existing archive (`ZipArchiveMode.Update` throws `NotSupportedException`), encryption, and
  ZIP64, the format for archives or files over 4 GB.
- **`ZipArchive` with a stream of your own:** to create an archive, any stream that you can write to is enough. To read one, the
  stream must be able to move its position, as a `FileStream` or a `MemoryStream` can.

The package also works in a [WASI](../../concepts/glossary.html#wasi) program, which can use only the folders that it
was given.

See also: [Use streams](../system/use-streams.html) and [Copy, move and delete
files](../system/copy-move-and-delete-files.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Compression/`, and
`sdk/test/run.sh optional_libraries` tests it. The size checks for writing ZIP files are
[proved](../errors/library-proofs.html#prove-the-optional-libraries-size-checks) with DotNetProve.
