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

The streams and buffers in the first example take about 61 KB. Closing the files
leaves those objects in memory. At one log per minute, that adds up to almost
90 MB a day.

**The examples below need a build newer than SDK 0.27.0.** Replace `Pack` above
with this version. It opens a [temporary scope](../memory/temporary-scopes.html)
before creating either file stream.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs pack -->
```csharp
static void Pack(string source, string target)
{
    using var scope = Temporary.Open();
    using var input = File.OpenRead(source);
    using var output = File.Create(target);
    using var gzip = new GZipStream(output, CompressionMode.Compress);
    input.CopyTo(gzip);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs pack -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let pack (source: string) (target: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use output = File.Create(target)
    use gzip = new GZipStream(output, CompressionMode.Compress)
    input.CopyTo(gzip)
```

The declarations close in reverse order. First gzip writes the last bytes, then
the files close, then the scope frees the streams and buffers. The caller keeps
the two paths and can reuse them for the next call.

The SDK checks both ends of `CopyTo`. Pass paths to the function and open the
streams inside it. A stream supplied by the caller could keep a reference to a
temporary buffer, so the SDK refuses it with `ZERO036`.

## Unpack it again

Put the `GZipStream` around the input file and select `CompressionMode.Decompress`.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs unpack -->
```csharp
static void Unpack(string source, string target)
{
    using var scope = Temporary.Open();
    using var input = File.OpenRead(source);
    using var gzip = new GZipStream(input, CompressionMode.Decompress);
    using var output = File.Create(target);
    gzip.CopyTo(output);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs unpack -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let unpack (source: string) (target: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    use output = File.Create(target)
    gzip.CopyTo(output)
```

Calling `Unpack("log.txt.gz", "back.txt")` restores all 36,000 bytes. The
[SDK test](#in-the-zero-csharp-repository) repeats the file round trip 100 times
after warming up. The number of bytes in use stays the same.

Read to the end, as `CopyTo` does. A gzip file ends with a checksum computed from
the data. Only at the end can the stream compare it and report damaged data.

## Compress data in memory

To find out how small a byte array gets, write into a `MemoryStream` and
return its length. The caller owns the input array. The scope owns the compressed
bytes.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs memory -->
```csharp
static long PackedLength(byte[] data)
{
    using var scope = Temporary.Open();
    using var packed = new MemoryStream();
    using (var gzip = new GZipStream(
        packed, CompressionMode.Compress, leaveOpen: true))
        gzip.Write(data, 0, data.Length);
    return packed.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs memory -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let packedLength (data: byte[]) =
    use scope = Temporary.Open()
    use packed = new MemoryStream()
    do
        use gzip = new GZipStream(packed, CompressionMode.Compress, true)
        gzip.Write(data, 0, data.Length)
    packed.Length
```

The inner `using` block (`do` with `use` in F#) finishes the gzip data before
you measure it. The last argument, `leaveOpen`, keeps the memory stream open.
For the bytes of `log.txt` above the result is 516.

To use the compressed bytes, read them inside the scope. For example, set
`packed.Position` to zero before reading the stream back. A result from
`packed.ToArray()` made inside the scope would also be temporary.

## Limit the size when the data comes from someone else

A few kilobytes can unpack to gigabytes. Choose a limit before you start reading.
Give the function a reusable byte array with room for **one extra byte**. For
example, a 1,001-byte array accepts at most 1,000 bytes.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs limit -->
```csharp
static int TryUnpack(string path, byte[] room)
{
    using var scope = Temporary.Open();
    using var input = File.OpenRead(path);
    using var gzip = new GZipStream(input, CompressionMode.Decompress);
    int count = gzip.ReadAtLeast(new Span<byte>(room), room.Length,
        throwOnEndOfStream: false);
    return count == room.Length ? -1 : count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs limit -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let tryUnpack (path: string) (room: byte[]) =
    use scope = Temporary.Open()
    use input = File.OpenRead(path)
    use gzip = new GZipStream(input, CompressionMode.Decompress)
    let count = gzip.ReadAtLeast(Span<byte>(room), room.Length, false)
    if count = room.Length then -1 else count
```

`ReadAtLeast` stops when the array is full or the stream ends. If the extra byte
was filled, the function returns `-1`. Ignore the contents of the array in that
case. An oversized input can be rejected before its checksum is read.

Otherwise the return value is the number of valid bytes, starting at index zero.
The array belongs to the caller, so you can read those bytes after the scope
closes. With `log.txt.gz`, 36,001 bytes of room gives a count of 36,000. With
36,000 bytes of room the result is `-1`.

<a id="compression-and-zip-files"></a>

## Put several files in a ZIP file

A ZIP file holds several files, each with a name. First write the text
`second` into `b.txt` with `File.WriteAllText`. Call this function with
`"notes.zip"` to add the file and a second entry made in memory.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs zip -->
```csharp
static void MakeZip(string path)
{
    using var scope = Temporary.Open();
    using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
    zip.CreateEntryFromFile("b.txt", "old/b.txt");
    using var writer =
        new StreamWriter(zip.CreateEntry("c.txt").Open());
    writer.Write("made in memory\n");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs zip -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let makeZip (path: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.Open(path, ZipArchiveMode.Create)
    zip.CreateEntryFromFile("b.txt", "old/b.txt") |> ignore
    use writer = new StreamWriter(zip.CreateEntry("c.txt").Open())
    writer.Write("made in memory\n")
```

- `CreateEntryFromFile` takes the path on disk and then the name inside the
  archive. The slash in `old/b.txt` puts the entry in a folder.
- `CreateEntry` makes an empty entry. `Open` gives you a stream for its contents.
  Close the writer before starting another entry.
- Closing the archive writes its directory. Only then does the temporary scope
  free the entries and their buffers.

**Choose a new archive path each time.** `ZipArchiveMode.Create` throws an
`IOException` if the file already exists.

Now pass `"notes.zip"` to this function. It reads the directory and prints each
name and uncompressed size while the archive is still open.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs list -->
```csharp
static void ListZip(string path)
{
    using var scope = Temporary.Open();
    using var zip = ZipFile.OpenRead(path);
    var entries = zip.Entries;
    for (int i = 0; i < entries.Count; i++)
    {
        var entry = entries[i];
        Console.Write(entry.FullName);
        Console.Write(": ");
        Console.Write(entry.Length);
        Console.WriteLine(" bytes");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs list -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let listZip (path: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead(path)
    let entries = zip.Entries
    for i in 0 .. entries.Count - 1 do
        let entry = entries[i]
        Console.Write(entry.FullName)
        Console.Write(": ")
        Console.Write(entry.Length)
        Console.WriteLine(" bytes")
```

```text
old/b.txt: 6 bytes
c.txt: 15 bytes
```

The list, entries and names are temporary. You can return a number such as the
entry count from a scope like this.

### Take one file out of a ZIP file

Pass the archive path, the name inside it and a destination path. For example,
`Extract("notes.zip", "old/b.txt", "copy.txt")` writes `second` into `copy.txt`.

<!-- sample: sdk/test/fixtures/temporarycompression/Program.cs extract -->
```csharp
static bool Extract(string path, string name, string target)
{
    using var scope = Temporary.Open();
    using var zip = ZipFile.OpenRead(path);
    var entry = zip.GetEntry(name);
    if (entry == null) return false;
    entry.ExtractToFile(target);
    return true;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycompression/Program.fs extract -->
```fsharp no-check reason="the temporary_compression SDK test builds and runs it"
let extract (path: string) (name: string) (target: string) =
    use scope = Temporary.Open()
    use zip = ZipFile.OpenRead(path)
    let entry = zip.GetEntry(name)
    match entry with
    | null -> false
    | _ ->
        entry.ExtractToFile(target)
        true
```

`GetEntry` returns `null` for a missing name, so the function returns `false`
without writing anything. If the destination already exists, `ExtractToFile`
throws. To allow replacement, pass `overwrite: true` in C# or `overwrite = true`
in F#.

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
`sdk/test/run.sh optional_libraries` tests it. Run `sdk/test/run.sh temporary_compression`
for the scoped C# and F# examples, size limits and lifetime checks.
The size checks for writing ZIP files are
[proved](../errors/library-proofs.html#prove-the-optional-libraries-size-checks) with DotNetProve.
