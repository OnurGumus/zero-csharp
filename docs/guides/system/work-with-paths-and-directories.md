---
title: Work with paths and directories
index: 4
---

# Work with paths and directories

This page shows how to take a file path apart and build a new one with `Path`, and how to create,
list and delete directories with `Directory`. Both classes work as they do in .NET.

`Path` only works on text. It never looks at the disk, so the file doesn't have to exist.
`Directory` works on the real directories.

## Build the name of a backup file

Suppose you want to save a backup next to a log file. Join the folder and file
name, remove redundant path segments, then replace the extension with `.bak`.
Import `System` and `System.IO`.

SDK 0.30.0 rejects these `Path.Combine`, `Normalize` and `ChangeExtension`
calls inside [`Temporary.Open()`](../../memory/temporary/temporary-scopes.html)
with `ZERO036`. Use an [object scope](../../reference/glossary.html#object-scope)
instead. The [caller](#run-the-examples) owns the arena. Print both paths
before the scope frees the strings.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs paths -->
```csharp
static void ShowPaths(Arena work, string folder, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: all three strings are printed or used here.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string path = Path.Combine(folder, name);
        string clean = Path.Normalize(path);
        Console.WriteLine(clean);
        Console.WriteLine(Path.ChangeExtension(clean, ".bak"));
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs paths -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "All three strings are printed or used here">]
let showPaths (work: Arena) (folder: string) (name: string) =
    use scope = work.OpenObjectScope()
    let path = Path.Combine(folder, name)
    let clean = Path.Normalize(path)
    Console.WriteLine(clean)
    Console.WriteLine(Path.ChangeExtension(clean, ".bak"))
```

With `logs/./old/..` and `today.txt` this prints `logs/today.txt` and
`logs/today.bak` on Linux and macOS.

Pass `null` instead of `".bak"` to remove the extension. An empty string removes the letters but
keeps the dot: `b.txt` becomes `b.`.

## The parts of a path

A path has a directory, a name and an extension:

```text
 logs/2026/today.txt
 ---------             GetDirectoryName
           ---------   GetFileName
           -----       GetFileNameWithoutExtension
                ----   GetExtension
```

Pass a `ReadOnlySpan<char>` to get views into the original path. There's no
new string to free. For `logs/today.txt` this prints `today.txt`, `today`,
`.txt` and `logs` on separate lines. The string overloads return strings.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs parts -->
```csharp
static void PrintParts(ReadOnlySpan<char> path)
{
    Console.Out.WriteLine(Path.GetFileName(path));
    Console.Out.WriteLine(Path.GetFileNameWithoutExtension(path));
    Console.Out.WriteLine(Path.GetExtension(path));
    Console.Out.WriteLine(Path.GetDirectoryName(path));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs parts -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let printParts (path: ReadOnlySpan<char>) =
    Console.Out.WriteLine(Path.GetFileName(path))
    Console.Out.WriteLine(Path.GetFileNameWithoutExtension(path))
    Console.Out.WriteLine(Path.GetExtension(path))
    Console.Out.WriteLine(Path.GetDirectoryName(path))
```

A few cases that are easy to get wrong. They are the same in .NET:

| Call | Result |
|---|---|
| `GetExtension("archive.tar.gz")` | `.gz`, only the last part |
| `GetExtension(".profile")` | `.profile`. A name that starts with its only dot is all extension |
| `GetDirectoryName("today.txt")` | an empty string, because there is no directory in it |
| `GetDirectoryName("/")` | `null` for a string, an empty span for a span |

## Join and tidy paths

`Path.Combine` adds the system's separator between the parts when needed.
For example, `/tmp/x` is a **rooted** path: it starts at the top of the disk, not in the
current directory. `Combine` then ignores the first part. If the second part comes from a user, that
may not be what you want. `Path.Join` keeps both parts: `Path.Join("a", "/b")` is `a/b`.

`Combine` and `Join` accept two or three parts.

`Normalize` removes `.` (this directory) and resolves `..` (the directory
above). In the backup example, `old/..` cancels out.

`Normalize` works on the text only. If `link` is a symbolic link, a file that points to another
place on the disk, then `link/..` can be a different directory from the one `Normalize` gives.
When there is nothing left to remove, a relative path keeps its `..` (`../..` stays `../..`) and a
rooted path stops at the top (`/../a` becomes `/a`). A path that becomes empty is `.`.

Two more calls work with the current directory, where relative paths start:

- `GetFullPath("today.txt")` puts the current directory in front and normalizes the result.
- `GetRelativePath("logs", "logs/today.txt")` does the opposite and gives `today.txt`. If both paths
  are the same place, it gives `.`.

<a id="the-temporary-directory"></a>

For temporary files, `Path.GetTempPath()` gives the system's temporary directory, with a separator
at the end. On Linux and macOS it is the value of the `TMPDIR` variable, or `/tmp/` without one. It
doesn't check that you can write there.

## Create and delete directories

Call `Directory.CreateDirectory` with `logs/2026` to make both directories
if they are missing. The SDK can't check this call in `Temporary.Open()`
(`ZERO036`), so keep the result and its name in an object scope.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs create -->
```csharp
static void MakeFolder(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: the DirectoryInfo and its name stay in the scope.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        DirectoryInfo folder = Directory.CreateDirectory(path);
        Console.WriteLine(folder.Name);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs create -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "The DirectoryInfo and its name stay in the scope">]
let makeFolder (work: Arena) (path: string) =
    use scope = work.OpenObjectScope()
    let folder = Directory.CreateDirectory(path)
    Console.WriteLine(folder.Name)
```

It returns a `DirectoryInfo`. Its `Name` is `2026`, its `FullName` is the absolute path and its
`Parent` is the directory above. If the directory exists already, that is fine and nothing changes.

To remove an empty directory, pass a span to `Directory.Delete`. The result
is a `FileError` value. No object scope is needed. For example, trying to
remove `logs` while it still contains `2026` returns `FileError.NotEmpty`.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs delete -->
```csharp
static FileError RemoveEmpty(string path)
{
    return Directory.Delete(path.AsSpan());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs delete -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let removeEmpty (path: string) =
    Directory.Delete(path.AsSpan())
```

Only request recursive deletion if you also want to delete the contents.
A symbolic link inside the directory is removed without deleting its target.

`Directory.Move(from, to)` renames a directory, or moves it to another place on the same file
system. `Directory.Exists` is true only for a directory, and `File.Exists` only for a file.

## List a directory

`Directory.GetFiles` returns file paths and `GetDirectories` returns directory
paths. The SDK can't check either call in `Temporary.Open()` (`ZERO036`).
Use an object scope to release the array and strings after printing each
file name. Only the number of files leaves the scope.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs list -->
```csharp
static int ListFiles(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only the count leaves the scope.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        string[] files = Directory.GetFiles(path);
        foreach (string file in files)
            Console.WriteLine(Path.GetFileName(file));
        return files.Length;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs list -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "Only the count leaves the scope">]
let listFiles (work: Arena) (path: string) =
    use scope = work.OpenObjectScope()
    let files = Directory.GetFiles(path)
    for file in files do
        Console.WriteLine(Path.GetFileName(file))
    files.Length
```

Three things to know about the result:

- Each path starts with what you passed in, such as `logs/2026`. Pass an absolute path to get absolute
  paths.
- The order is whatever the system gives. Sort the array if the order matters.
- Only this directory is listed, not the directories inside it.

`GetFiles` creates an array and a string for every file. `EnumerateFiles` and `EnumerateDirectories`
create no array and give you one path at a time.

### Run the examples

Put the functions above in one file and add this caller. Each call finishes
before the next one uses the arena. The `finally` block releases the arena
even if a file operation fails. In a fresh working directory the last two
lines are `2026` and `0` because the new folder is empty.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs run -->
```csharp
static void Run()
{
    Arena work = Arena.Create(4096);
    try
    {
        ShowPaths(work, "logs/./old/..", "today.txt");
        PrintParts("logs/today.txt");
        MakeFolder(work, "logs/2026");
        Console.WriteLine(ListFiles(work, "logs/2026"));
    }
    finally
    {
        // SAFETY: all calls using the arena have finished.
        unsafe { work.Destroy(); }
    }
}

Run();
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs run -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "All calls using the arena finish before it is destroyed">]
let run () =
    let work = Arena.Create(4096un)
    try
        showPaths work "logs/./old/.." "today.txt"
        printParts ("logs/today.txt".AsSpan())
        makeFolder work "logs/2026"
        Console.WriteLine(listFiles work "logs/2026")
    finally
        work.Destroy()

run ()
```

### List a large directory without creating strings

`Directory.Enumerate` reuses one buffer for the names. This function counts
regular files, skipping directories and links. Check `Error` on the same
enumerator that called `MoveNext` so a read error halfway through returns
`-1` instead of a partial count.

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.cs enumerate -->
```csharp
static int CountFiles(string path)
{
    int count = 0;
    DirectoryEntries entries = Directory.Enumerate(path);
    try
    {
        while (entries.MoveNext())
            if (entries.Current.IsFile) count++;
        return entries.Error == FileError.None ? count : -1;
    }
    finally
    {
        entries.Dispose();
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Folders.fs enumerate -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let countFiles (path: string) =
    let mutable count = 0
    let mutable entries = Directory.Enumerate(path)
    try
        while entries.MoveNext() do
            if entries.Current.IsFile then count <- count + 1
        if entries.Error = FileError.None then count else -1
    finally
        entries.Dispose()
```

`entries.Current.Name` is only valid until the next `MoveNext` because the
next name overwrites it. To keep a name, make a string from it.
`Path.Combine(path, entries.Current.Name)` in C# gives
the whole path as a new string. `Str.ToArenaString` puts the string in an
[arena](../../reference/glossary.html#arena), a block of memory that you free yourself.

`IsFile`, `IsDirectory` and `IsSymbolicLink` tell you what an entry is. A symbolic link to a
directory counts as a link, not as a directory.

When you call `MoveNext` yourself, close the directory in `finally`.
A `foreach` loop (`for` in F#) takes ownership of the enumerator and
closes it for you.

## When something goes wrong

The string overloads of `GetFiles`, `Delete`, `CreateDirectory` and `Move` throw on failure. [Catch the exception](../../errors/recover-from-errors.html)
if your program should go on. If nothing catches it, the program ends.

| Mistake | Exception |
|---|---|
| listing a directory that doesn't exist | `DirectoryNotFoundException`: `Could not find a part of the path '...'.` |
| deleting a directory that isn't empty, without `recursive` | `IOException`: `Directory not empty : '...'` |
| creating a directory where a file has that name | `IOException`: `The file '...' already exists.` |
| moving a directory to a name that is taken | `IOException`: `The file '...' already exists.` |

To handle expected failures as values, use the span overloads of `Delete`,
`CreateDirectory`, `Move` and `SetCurrentDirectory`. They return a `FileError`,
as in `RemoveEmpty` above. `Directory.Enumerate` reports failures such as
`NotFound`, `NotADirectory` or `AccessDenied` through `Error`.

## The current directory

Relative paths start from the current directory. `Directory.GetCurrentDirectory` returns it as an
absolute path, and `SetCurrentDirectory` changes it for the whole program. A WebAssembly program
under wasmtime starts in `/`.

## Differences between systems

**Separators.** `/` works everywhere. On Windows, DOS and UEFI, `\` is a separator too. On Linux and
macOS, `\` is an ordinary character that can be part of a name. `Path.Separator` is the separator
that the system writes, and `Path.IsSeparator(c)` checks a character.

**Roots.** `IsPathRooted` tells you whether a path has a root, and `GetPathRoot` returns it. On
Linux and macOS the root is `/`. On Windows, DOS and UEFI it can also be a drive (`C:\`), a drive's
current directory (`C:`) or a network share (`\\server\share\`).

**Where directories work.** `Path` works everywhere. `Directory` works on Linux, macOS, Windows,
Android, WebAssembly and the Commander X16. On other systems a program that uses it still builds,
and the methods that take a span return an error. The table in
[Read and write files](read-and-write-files.html#on-each-target) lists every system.

## Without creating strings

`TryCombine` and `TryNormalize` write their result into a span that you give them, and return
`false` if it doesn't fit. Use them in a loop that builds many paths.

See also: [Read and write files](read-and-write-files.html), and the
[`Path`](../../reference/library/path.html) and [`Directory`](../../reference/library/directory.html) references.

## In the zero-csharp repository

Run `sdk/test/run.sh temporary_docs` to test `Folders.cs` and `Folders.fs`
in `sdk/test/fixtures/temporarydocs/`. For the repository samples,
`./run.sh --wasm` gives the program access to the directory you run it from.
