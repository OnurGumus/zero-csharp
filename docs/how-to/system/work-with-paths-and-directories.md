---
title: Work with paths and directories
index: 2
---

# Work with paths and directories

A file picker shows `today.txt`, but opening the file requires
`logs/2026/today.txt`. To save a backup beside the original, you need
the folder, the name without its extension and a new ending, `.bak`.

```text
logs/2026/today.txt   ->   logs/2026  +  today  +  .bak
                           logs/2026/today.bak
```

`Path` works on the text alone. It can split the path before the file
even exists. To find out what's actually in the folder, use `Directory`.
[Directory support varies by target](read-and-write-files.html#on-each-target).
The examples come from `samples/Paths.cs` and `samples/Directories.cs`.

## The parts of a path

With a string path, `GetFileName`, `GetFileNameWithoutExtension`, `GetExtension` and
`GetDirectoryName` return strings. With a `ReadOnlySpan<char>` they return slices of the input
and allocate nothing.

<!-- sample: samples/Paths.cs parts -->
```csharp
// The parts of a path are slices of it: nothing is allocated.
ReadOnlySpan<char> path = "logs/2026/today.txt";
ReadOnlySpan<char> name = Path.GetFileName(path);      // today.txt
ReadOnlySpan<char> stem =
    Path.GetFileNameWithoutExtension(path);             // today
ReadOnlySpan<char> extension = Path.GetExtension(path); // .txt
ReadOnlySpan<char> folder = Path.GetDirectoryName(path); // logs/2026
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs parts -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A string path gives string results.
let parts (path: string) =
    let name: string = Path.GetFileName(path)
    let stem = Path.GetFileNameWithoutExtension(path)
    let extension = Path.GetExtension(path)
    let folder = Path.GetDirectoryName(path)
    name = "today.txt" && stem = "today"
    && extension = ".txt" && folder = Path.Combine("logs", "2026")
```

They follow .NET's `Path`: `GetExtension("archive.tar.gz")` is `.gz`, a name that starts with a dot
(`.profile`) is all extension, and `GetDirectoryName` of a name on its own is empty. `IsPathRooted` says
whether a path starts from a root rather than the current directory, and `GetPathRoot` returns that root.
For a root like `/`, `GetDirectoryName(string)` returns null. The span overload returns an empty span.

`/` separates names everywhere. On Windows, DOS and UEFI `\` does too, and a root can also be a drive
(`C:\`, or `C:` for that drive's current directory) or a share (`\\server\share\`). On Linux and macOS
`\` is an ordinary character in a name. `Path.Separator` is the one the system writes, and
`Path.IsSeparator` tells you whether a character separates names.

## Join and tidy paths

`Combine` joins paths with the system's separator and returns a new string:

<!-- sample: samples/Paths.cs combine -->
```csharp
// Combine puts the system's separator between two paths, unless the
// first ends with one; a rooted second path replaces the first.
string log = Path.Combine("logs", "today.txt"); // logs/today.txt
string other = Path.Combine("logs", "/tmp/x");   // /tmp/x
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs combine -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Combine puts the system's separator between two paths, unless the first
// ends with one; a rooted second path replaces the first.
let log = Path.Combine("logs", "today.txt") // logs/today.txt
let other = Path.Combine("logs", "/tmp/x")   // /tmp/x
```

`Join` keeps both paths even if the second is rooted. For example, `Path.Join("a", "/b")` is
`a/b`, while `Path.Combine("a", "/b")` is `/b`. Both take two or three parts. `TryCombine`
writes into a span and returns false if the result doesn't fit. `ChangeExtension("a/b.txt", ".md")`
swaps the extension. Pass null to remove it or an empty string to leave a final dot.

`Normalize` tidies a path from its text alone:

<!-- sample: samples/Paths.cs normalize -->
```csharp
// Normalize tidies a path from its text: "." goes, ".." takes the name
// before it away, and separators become the system's.
string tidy = Path.Normalize("logs/./old/../today.txt"); // logs/today.txt
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs normalize -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Normalize tidies a path from its text: "." goes, ".." takes the name
// before it away, and separators become the system's.
let tidy = Path.Normalize("logs/./old/../today.txt") // logs/today.txt
```

A relative path keeps any `..` it can't take away (`../..`), a rooted one stops at its root, and a path
that ends up empty is `.`. Normalize doesn't look at the disk, so it doesn't know about symbolic links:
`link/..` may not be where the system would go. `TryNormalize` writes into a span. `GetFullPath`
combines a relative path with the current directory and normalizes the result. It needs the current
directory, so it works where directories do. `GetRelativePath("logs", "logs/today.txt")` gives
`today.txt`, and `GetRelativePath` returns `.` when both paths name the same place.
`GetTempPath()` returns the temporary directory with a trailing separator. On Unix it uses
`TMPDIR` or falls back to `/tmp/`. Check that the directory is accessible on restricted targets.

## Create and delete directories

`Directory.CreateDirectory` makes any missing parents and returns a `DirectoryInfo`.
Its `Name` is the last part, `FullName` is the absolute path, and `Parent` gives the directory above it.

<!-- sample: samples/Directories.cs create -->
```csharp
// Missing parent directories are created too.
DirectoryInfo logs = Directory.CreateDirectory("dirs.tmp/logs/2026");
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs create -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Missing parent directories are created too.
let logs = Directory.CreateDirectory("dirs.tmp/logs/2026")
```

Creating an existing directory succeeds. A file in its place causes an `IOException`.
`Directory.Exists` is true only for directories and `File.Exists` only for files.
`Directory.Delete` expects an empty directory unless you ask it to delete the contents too.

<!-- sample: samples/Directories.cs delete -->
```csharp
// Delete with recursive: true deletes everything inside first.
Directory.Delete("dirs.tmp", recursive: true);
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs delete -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Delete with recursive = true deletes everything inside first.
Directory.Delete("dirs.tmp", recursive = true)
```

Recursive deletion removes symbolic links without following them. `Directory.Move` moves or
renames a directory within one file system. If the new name is taken it throws an `IOException`.
For error codes, pass a span. For example, `Directory.Delete(path.AsSpan())` returns
`FileError.NotEmpty` for a nonempty directory. `CreateDirectory`, `Move` and `SetCurrentDirectory`
also have span overloads.

## List a directory

`Directory.GetFiles` and `GetDirectories` return arrays of paths. `EnumerateFiles` and
`EnumerateDirectories` let you read them one at a time. Each path includes the directory you
passed in. For example, listing `logs` can give `logs/today.txt`. Pass an absolute path to get
absolute results. These calls list one level. A missing directory throws `DirectoryNotFoundException`.

Suppose you just need to know how many files there are and whether
`snö☃.txt` is among them. `Directory.Enumerate` reuses one name buffer.
The native SDK can't verify `GetFiles` or `GetDirectories` inside
[`Temporary.Open()`](read-and-write-files.html#list-a-directory).

Run this scan before the deletion example above. The sample creates
`dirs.tmp/notes.txt`, `dirs.tmp/snö☃.txt` and `dirs.tmp/logs/` first.
Expect two files, one folder and `sawSnow` equal to `true`. The scan skips
`.` and `..`. Its result is independent of directory order.

<!-- sample: samples/Directories.cs enumerate -->
```csharp
// Enumerate lists a directory for foreach: each entry's name (a span,
// good until the next entry) and kind, without "." and "..".
int files = 0, folders = 0;
bool sawSnow = false;
DirectoryEntries entries = Directory.Enumerate("dirs.tmp");
foreach (DirectoryEntry entry in entries)
{
    if (entry.IsDirectory)
        folders++;
    else if (entry.IsFile)
        files++;
    sawSnow |= entry.Name.SequenceEqual("snö☃.txt".AsSpan());
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs enumerate -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Enumerate lists a directory for a for loop: each entry's name (a span,
// good until the next entry) and kind, without "." and "..".
let mutable files = 0
let mutable folders = 0
let mutable sawSnow = false
for entry in Directory.Enumerate("dirs.tmp") do
    if entry.IsDirectory then folders <- folders + 1
    elif entry.IsFile then files <- files + 1
    sawSnow <- sawSnow || entry.Name.SequenceEqual("snö☃.txt".AsSpan())
```

Each entry's `Name` is a span over a buffer the listing reuses, so it's good until the next entry. Copy
it (`Str.ToArenaString`, or `Path.Combine` with the directory) if you need it later. `IsDirectory`,
`IsFile` and `IsSymbolicLink` say what kind of entry it is. A symbolic link to a directory counts as a
link, not a directory.

The listing holds the directory open, and `foreach` closes it at the end. If the directory can't be
read, `Error` says why (`NotFound`, `NotADirectory`, `AccessDenied`) and there are no entries. If you
call `Enumerate` without looping over the result, call `Dispose` on it yourself.

## The current directory

`Directory.GetCurrentDirectory` returns the current directory as an absolute path, and
`SetCurrentDirectory` changes it. Relative paths start from there. Under wasmtime, a WebAssembly
program starts in `/`, and `./run.sh --wasm` grants it the directory you run it from.

## On each target

Paths work everywhere. Directories, and the `FileError` forms of `File`'s functions, work on Linux,
macOS, Windows, Android, WebAssembly and the Commander X16. Elsewhere a program that uses them still
builds, and the span overloads report failure through `FileError`. The list of targets, and what differs on each, is in
[Read and write files](read-and-write-files.html#on-each-target).

See also: [Read and write files](read-and-write-files.html), and the
[`Path`](../../reference/path.html) and [`Directory`](../../reference/directory.html) reference.
