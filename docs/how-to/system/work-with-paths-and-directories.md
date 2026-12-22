---
title: Work with paths and directories
index: 2
---

# Work with paths and directories

This page shows how to take a file path apart and build a new one with `Path`, and how to create,
list and delete directories with `Directory`. Both classes work as they do in .NET.

`Path` only works on text. It never looks at the disk, so the file doesn't have to exist.
`Directory` works on the real directories.

## Build the name of a backup file

Say you want to save a copy of `logs/2026/today.txt` next to it, as `today.bak`. One call gives you
the new path:

```csharp no-sample
string original = "logs/2026/today.txt";
string backup = Path.ChangeExtension(original, ".bak");
Console.WriteLine(backup);
```

```text
logs/2026/today.bak
```

In both languages, start the file with `using System.IO;` or `open System.IO`.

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

<div class="lang-text" data-lang="csharp">

The path in this example is a `ReadOnlySpan<char>`: a view of text that already exists. The results
are views of parts of that same text, so no new strings are made. If you pass a `string`, you get
strings back.

</div>

A few cases that are easy to get wrong. They are the same in .NET:

| Call | Result |
|---|---|
| `GetExtension("archive.tar.gz")` | `.gz`, only the last part |
| `GetExtension(".profile")` | `.profile`. A name that starts with its only dot is all extension |
| `GetDirectoryName("today.txt")` | an empty string, because there is no directory in it |
| `GetDirectoryName("/")` | `null` for a string, an empty span for a span |

## Join and tidy paths

Use `Path.Combine` to put a name after a directory. It adds the separator (`/` or `\`) that the
system uses:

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

Look at the second line. `/tmp/x` is a **rooted** path: it starts at the top of the disk, not in the
current directory. `Combine` then ignores the first part. If the second part comes from a user, that
may not be what you want. `Path.Join` keeps both parts: `Path.Join("a", "/b")` is `a/b`.

`Combine` and `Join` accept two or three parts.

`Normalize` cleans up a path that contains `.` (this directory) or `..` (the directory above):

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

`Directory.CreateDirectory` creates a directory, and any directories above it that are missing:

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

It returns a `DirectoryInfo`. Its `Name` is `2026`, its `FullName` is the absolute path and its
`Parent` is the directory above. If the directory exists already, that is fine and nothing changes.

`Directory.Delete` normally deletes only an empty directory. Ask for `recursive` to delete the
contents as well:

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

If there is a symbolic link inside, the link is deleted and the place it points to is left alone.

`Directory.Move(from, to)` renames a directory, or moves it to another place on the same file
system. `Directory.Exists` is true only for a directory, and `File.Exists` only for a file.

## List a directory

`Directory.GetFiles` returns the files in a directory, and `GetDirectories` the directories in it:

```csharp no-sample
foreach (string file in Directory.GetFiles("logs"))
    Console.WriteLine(file);
```

With two files in `logs`, this prints, for example:

```text
logs/two.txt
logs/one.txt
```

Three things to know about the result:

- Each path starts with what you passed in, here `logs`. Pass an absolute path to get absolute
  paths.
- The order is whatever the system gives. Sort the array if the order matters.
- Only this directory is listed, not the directories inside it.

`GetFiles` creates an array and a string for every file. `EnumerateFiles` and `EnumerateDirectories`
create no array and give you one path at a time.

### List a large directory without creating strings

A native Zero program has no garbage collector, so the strings from `GetFiles` normally stay in
memory until the program ends. That matters if you list a directory again and again, or if it holds
very many files. `Directory.Enumerate` reads one entry at a time and reuses the same memory for each
name.

This example counts files and directories, and looks for a file called `snö☃.txt`. The sample
created `dirs.tmp` with two files and one directory in it:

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

At the end, `files` is 2, `folders` is 1 and `sawSnow` is `true`.

`entry.Name` is only valid until the loop goes to the next entry, because the next name is written
over it. To keep a name, make a string from it. `Path.Combine("dirs.tmp", entry.Name)` in C# gives
the whole path as a new string. `Str.ToArenaString` puts the string in an
[arena](../../concepts/glossary.html#arena), a block of memory that you free yourself.

`IsFile`, `IsDirectory` and `IsSymbolicLink` tell you what an entry is. A symbolic link to a
directory counts as a link, not as a directory.

`foreach` (or `for` in F#) closes the directory at the end. If you call `Enumerate` without looping
over the result, call `Dispose` on it yourself.

You can't use `GetFiles` or `GetDirectories` inside a
[temporary scope](../../concepts/glossary.html#temporary-scope) (`Temporary.Open()`), because the
SDK can't check these calls. See
[Read and write files](read-and-write-files.html#list-a-directory).

## When something goes wrong

The methods that take a string throw, as in .NET. In a native Zero program a throw ends the program,
unless [`Catch.Run`](../errors/recover-from-errors.html) waits for it. `Catch.Run` is this
library's replacement for `try`/`catch`: it runs your code and returns the exception, or `null`.

| Mistake | Exception |
|---|---|
| listing a directory that doesn't exist | `DirectoryNotFoundException`: `Could not find a part of the path '...'.` |
| deleting a directory that isn't empty, without `recursive` | `IOException`: `Directory not empty : '...'` |
| creating a directory where a file has that name | `IOException`: `The file '...' already exists.` |
| moving a directory to a name that is taken | `IOException`: `The file '...' already exists.` |

If you expect a failure, you can also get it as a value. Pass the path as a span, and `Delete`,
`CreateDirectory`, `Move` and `SetCurrentDirectory` return a `FileError` and don't throw:

```csharp no-sample
FileError error = Directory.Delete("logs".AsSpan());
if (error == FileError.NotEmpty)
    Console.WriteLine("logs still has files in it");
```

`Directory.Enumerate` doesn't throw either. If it can't read the directory, the loop runs zero times
and the `Error` property of what it returned says why: `NotFound`, `NotADirectory` or
`AccessDenied`.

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
[`Path`](../../reference/path.html) and [`Directory`](../../reference/directory.html) references.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects. The examples come
from `samples/Paths.cs`, `samples/Directories.cs` and `samples/Files.fs`. `./run.sh --wasm` gives
the program access to the directory you run it from.
