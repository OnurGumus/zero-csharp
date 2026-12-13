# ZeroCSharp.Compression

Read and write DEFLATE, gzip, zlib and ZIP data in a zero03 program. Reference
this package at the same version as ZeroCSharp.Sdk and import
`System.IO.Compression`. For a .NET build use the platform types.

To gzip a stream, dispose the compressor before reading the result. Pass
`leaveOpen: true` to keep the output stream open.

    using (var gzip = new GZipStream(output, CompressionLevel.Fastest, true))
        input.CopyTo(gzip);

Use `DeflateStream` for raw DEFLATE and `ZLibStream` for zlib. Read with
`CompressionMode.Decompress` through end of stream to verify checksums.
The encoder uses 16 KiB blocks and fixed Huffman codes or stored bytes.
`SmallestSize` uses the same settings as `Optimal`.

To put a file into a new archive and extract it again, choose a destination
yourself. Treat the entry name as data, never as a trusted file path.

    using (var zip = ZipFile.Open("notes.zip", ZipArchiveMode.Create))
        zip.CreateEntryFromFile("notes.txt", "notes.txt");
    using (var zip = ZipFile.OpenRead("notes.zip"))
        zip.GetEntry("notes.txt").ExtractToFile("copy.txt");

`ZipArchive` also works with streams. Creation needs a writable stream.
Finish one entry before starting the next. Reading needs a seekable stream.
The supported format is single-disk ZIP with UTF-8 names and stored or
deflated entries. ZIP64, encryption and updating an existing archive are
unsupported. Bound decompressed output when reading untrusted data.
