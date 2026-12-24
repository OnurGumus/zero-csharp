---
title: Copy, move and delete files
index: 2
---

# Copy, move and delete files

This page shows how to copy, rename and delete a file, and how to find out its size and the time of its last
change. The calls have the same names as in .NET. At the end you will also see how to learn why a call failed
without an exception.

## Copy a file, then rename the copy

This program makes a folder `work` with one file in it. It copies the file, and then renames the copy:

```csharp no-sample
using System;
using System.IO;

Directory.CreateDirectory("work");
File.WriteAllText("work/notes.txt", "notes\n");

File.Copy("work/notes.txt", "work/copy.txt", overwrite: true);
File.Move("work/copy.txt", "work/old.txt", overwrite: true);

Console.WriteLine(File.Exists("work/copy.txt"));
Console.WriteLine(File.Exists("work/old.txt"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO

Directory.CreateDirectory("work") |> ignore
File.WriteAllText("work/notes.txt", "notes\n")

File.Copy("work/notes.txt", "work/copy.txt", overwrite = true)
File.Move("work/copy.txt", "work/old.txt", overwrite = true)

Console.WriteLine(File.Exists("work/copy.txt"))
Console.WriteLine(File.Exists("work/old.txt"))
```

```text
False
True
```

`Copy` leaves the first file where it is. `Move` gives a file a new name, a new folder, or both, so `copy.txt` is
gone afterwards.

**Without `overwrite`, neither call replaces a file.** If the target is already there, they throw an
`IOException`, for example `The file '/home/ann/work/copy.txt' already exists.` This protects you from losing a file
by accident. The program above passes `overwrite`, so that you can run it twice.

The new folder must exist already. `Copy` and `Move` don't create it. If you move a file to another disk, the
library copies it and then deletes the first one.

<a id="build-the-paths"></a>

### Build the paths inside the loop

If you process many folders, building three paths for each folder leaves
three strings in memory. Make them in a
[temporary scope](../memory/temporary-scopes-newer.html) so they go away
after each call. The files stay on disk.

This and the other temporary examples on this page need a newer build
than SDK 0.27.0. Use `System` and `System.IO`.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs archive -->
```csharp
static void CopyAndRename(string folder)
{
    using var scope = Temporary.Open();
    string copy = folder + "/copy.txt";
    File.Copy(folder + "/notes.txt", copy, overwrite: true);
    File.Move(copy, folder + "/old.txt", overwrite: true);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs archive -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let copyAndRename (folder: string) =
    use scope = Temporary.Open()
    let copy = folder + "/copy.txt"
    File.Copy(folder + "/notes.txt", copy, overwrite = true)
    File.Move(copy, folder + "/old.txt", overwrite = true)
```

Call `CopyAndRename("work")` in C# or `copyAndRename "work"` in F# after
creating the folder and writing `notes.txt`. Both calls replace existing
files. Leave out `overwrite` if you want an existing destination to stop
the operation. For a failure you expect, you can
[ask for a `FileError`](#when-something-goes-wrong) or
[catch the error inside the scope](../errors/recover-from-errors.html#free-the-memory-of-each-try).

## Delete a file

```csharp no-sample
File.Delete("work/old.txt");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
File.Delete("work/old.txt")
```

If you already have the path, pass it directly. If you build it for each
folder, put the new string in the same kind of scope as before.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs delete -->
```csharp
static void RemoveOld(string folder)
{
    using var scope = Temporary.Open();
    File.Delete(folder + "/old.txt");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs delete -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let removeOld (folder: string) =
    use scope = Temporary.Open()
    File.Delete(folder + "/old.txt")
```

If the file isn't there, nothing happens, so you don't have to check first. If the *folder* isn't there, you get a
`DirectoryNotFoundException`. `File.Delete` can't delete a directory. Use
[`Directory.Delete`](work-with-paths-and-directories.html#create-and-delete-directories) for that.

## Find out a file's size and date

Make a `FileInfo` with the name of the file, and read its properties:

```csharp no-sample
var info = new FileInfo("work/notes.txt");
Console.WriteLine($"{info.Name}: {info.Length} bytes");
Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let info = FileInfo("work/notes.txt")
printfn "%s: %d bytes" info.Name info.Length
printfn "%s" (info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"))
```

```text
notes.txt: 6 bytes
2026-12-22 06:42
```

**A `FileInfo` caches the file status.** Reading `Name` only uses the path.
The first read of `Exists`, `Length` or the last write time asks the system
for the status. If you read a length of 6 and then append five bytes,
`info.Length` still gives 6. Call `info.Refresh()` and it gives 11.

The same applies after a move. If `info.Exists` was true before the move,
it stays true until you refresh it. `File.Exists` checks the path anew
each time.

For a file that isn't there, `Exists` is `false` and `Length` throws a `FileNotFoundException`.
`LastWriteTimeUtc` doesn't throw. It returns the first day of 1601, as in .NET, so check `Exists` before you use the
date.

<a id="free-the-details"></a>

### Print details for many files

Each `FileInfo` holds the file name and its full path. Formatting the
date creates another string. Print the strings inside the scope and
return the length, which is just a number.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs info -->
```csharp
static long ShowInfo(string path)
{
    using var scope = Temporary.Open();
    var info = new FileInfo(path);
    if (!info.Exists) return -1;
    Console.WriteLine($"{info.Name}: {info.Length} bytes");
    Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"));
    return info.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs info -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let showInfo (path: string) =
    use scope = Temporary.Open()
    let info = FileInfo(path)
    if not info.Exists then -1L
    else
        Console.Write(info.Name)
        Console.Write(": ")
        Console.Write(info.Length)
        Console.WriteLine(" bytes")
        Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"))
        info.Length
```

For `work/notes.txt`, this prints the same two lines as above and returns
6. For a missing file it prints nothing and returns -1. The SDK checks
that the `FileInfo`, its `Name` and `FullName`, and the formatted date
stay inside the scope. Create the `FileInfo` there too.

<div class="lang-text" data-lang="fsharp">

Use `Console.Write` and `Console.WriteLine` here. The checker still
refuses the format object that `printfn` creates.

</div>

If you just need the size and the time as numbers,
[`File.GetInfo`](#back-up-a-file-again-and-again) needs no temporary scope.

<a id="when-something-goes-wrong"></a>

## Find out why a call failed

In a native Zero program, an exception ends the program unless [`Catch.Run`](../errors/recover-from-errors.html)
waits for it. `Catch.Run` runs your code and returns the exception as a value. If you expect a failure, you can
avoid the exception: a second version of these calls returns a `FileError`.

You choose this version by passing the first path as a **span**, which is a view of text that already exists. That is
what `AsSpan()` makes. In this example the folder `backup` doesn't exist:

```csharp no-sample
FileError error =
    File.Copy("work/notes.txt".AsSpan(), "backup/notes.txt");
if (error == FileError.None)
    Console.WriteLine("copied");
else if (error == FileError.NotFound)
    Console.WriteLine("no such file or folder");
else
    Console.WriteLine("not copied");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
match File.Copy("work/notes.txt".AsSpan(), "backup/notes.txt") with
| FileError.None -> Console.WriteLine("copied")
| FileError.NotFound -> Console.WriteLine("no such file or folder")
| _ -> Console.WriteLine("not copied")
```

```text
no such file or folder
```

These are the possible values:

| `FileError` | Meaning |
|---|---|
| `None` | it worked |
| `NotFound` | the file, or a folder on the way, isn't there |
| `AccessDenied` | the program may not do this, or the disk is read-only |
| `AlreadyExists` | something with the new name is there, and you didn't pass `overwrite` |
| `IsADirectory` | the name belongs to a directory, and the call needs a file |
| `NotADirectory` | a directory was expected, and the path, or a part of it, is a file |
| `NotEmpty` | the directory still has something in it (only when you delete one) |
| `InvalidPath` | the path is empty, too long, or not a valid name on this system |
| `NoSpace` | the disk is full |
| `OutOfMemory` | the program has no memory left to open the file, and nothing was changed |
| `Other` | any other reason |

Compare the value with these names, as in the example. If you print it, you get a number.

Each call that throws has a version that doesn't:

| Throws an exception | Returns the reason |
|---|---|
| `File.Copy(from, to)` | `File.Copy(from.AsSpan(), to)` |
| `File.Move(from, to)` | `File.Move(from.AsSpan(), to)` |
| `File.Delete(path)` | `File.Remove(path)` |
| `new FileInfo(path).Length` | `File.GetInfo(path, out FileStatus status)` |

`File.GetInfo` fills in `status.Length`, `status.IsDirectory` and `status.LastWriteUnixMilliseconds`, the time of
the last change in milliseconds since 1970. It creates no object.

`File.Remove` returns `NotFound` for a file that isn't there. `File.Delete` treats that as a success.
`File.Delete(path.AsSpan())` returns only `true` or `false`, and it is `false` for a missing file.

## Back up a file again and again

When the caller already has both paths, pass them straight to the file
operations. The span overloads return the reason for failure without
creating an exception.

This function copies a file and returns its size, or -1 if that didn't work:

```csharp no-sample
static long Backup(string path, string copy)
{
    if (File.GetInfo(path, out FileStatus status) != FileError.None)
        return -1;
    FileError error =
        File.Copy(path.AsSpan(), copy, overwrite: true);
    return error == FileError.None ? status.Length : -1;
}

Console.WriteLine(Backup("work/notes.txt", "work/notes.bak"));
Console.WriteLine(Backup("work/missing.txt", "work/missing.bak"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let backup (path: string) (copy: string) =
    let mutable status = FileStatus()
    if File.GetInfo(path, &status) <> FileError.None then
        -1L
    else
        match File.Copy(path.AsSpan(), copy, overwrite = true) with
        | FileError.None -> status.Length
        | _ -> -1L

Console.WriteLine(backup "work/notes.txt" "work/notes.bak")
Console.WriteLine(backup "work/missing.txt" "work/missing.bak")
```

```text
6
-1
```

With paths supplied by the caller, 100 calls left 0 bytes behind.
On a Mac with a newer build than SDK 0.27.0, successful calls to
`File.Copy`, `File.Move` and `File.Delete` with existing short strings
also left the heap unchanged. Use a temporary scope when the loop
[builds new paths](#build-the-paths) or [prints file details](#free-the-details).
After warm-up, 100 rounds of those examples left the heap unchanged on
macOS and Linux ARM64.

## Where this works

Copying, moving, `FileInfo` and `FileError` work on Linux, macOS, Windows, Android, WebAssembly and the Commander X16.
On DOS, UEFI and microcontrollers a program that uses them builds, but the calls fail. The table in
[Where files work](read-and-write-files.html#on-each-target) lists every system.

See also: [Read and write files](read-and-write-files.html) and
[Work with paths and directories](work-with-paths-and-directories.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `lib/File.cs` and
`lib/FileSystemInfo.cs`. `samples/Directories.cs` and `samples/Files.fs` test these calls.
`sdk/test/run.sh temporary_file_operations` runs the temporary examples
with optimization on and off, including overwrite failures and a check
that `Refresh()` notices a move.
