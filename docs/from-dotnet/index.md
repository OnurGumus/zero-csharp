---
title: From .NET
index: 0
---

# From .NET

You know C# or F# on .NET, and you want to run your code in [zero mode](../get-started/zero-mode.html): as one
small file that needs no .NET. Much of your code will compile without a change. The work is in a few places
where zero mode behaves differently. This page shows what those places are, and then which page helps with
each part of the job.

If you haven't built a zero program yet, start with
[Your first program](../get-started/install-with-dotnet.html).

## What is different

The .NET runtime is a part of .NET that works in the background while your program runs. In zero mode it
isn't there, and you notice this in four ways.

### Unused objects stay in memory

There is no garbage collector. An object that you make with `new`, a string that you make with `+`, and a list
that LINQ makes for you normally stay in memory until the program ends.

A program that does its work once and then ends usually needs no change. A server, or a loop that runs all
day, does. The simplest tool is a **temporary scope**. It marks the work inside a loop as temporary, so that
the next pass can use the same memory again. Here `copy` is temporary, and `length` is kept:

```csharp no-sample
for (int i = 0; i < copies; i++)
{
    string heading = headings[i % 2];
    using var scope = Temporary.Open();
    string copy = heading + report;
    length += copy.Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the loop of samples/FirstPort.fs, without its measurements"
for i in 0 .. copies - 1 do
    let heading = headings[i % 2]
    use scope = Temporary.Open()
    let copy = heading + text
    length <- length + copy.Length
```

<a id="a-catch-block-doesnt-run"></a>

### Errors work, with a few exceptions

`try`, `catch`, `finally` and `using` do what they do on .NET. The build refuses a few forms, such as a `when`
condition on a C# `catch`, and [says what to change](../errors/recover-from-errors.html#what-the-build-refuses).

**This needs an SDK newer than 0.27.0.** In 0.27.0 and earlier, `try` and `catch` compile, but a `throw` prints the
message and ends the program. There, use [`Catch.Run`](../errors/without-catch-blocks.html).

The exception and what the failed work made stay in memory, like all objects. In a loop,
[free them in a scope](../errors/recover-from-errors.html#free-the-memory-of-each-try).

#### Retry a file read without keeping each exception

Open a temporary scope **before** calling `Catch.Run`. That way, even if the read fails, control
returns to code that can close the scope. This example needs a build newer than SDK 0.27.0
and uses `System` and `System.IO`.

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.cs show -->
```csharp
enum ReadStatus { Shown, Missing, Failed }

static Exception? PrintFile(string path) => Catch.Run(() =>
{
    using var file = File.OpenRead(path);
    using var reader = new StreamReader(file);
    Console.WriteLine(reader.ReadToEnd());
});

static ReadStatus ShowFile(string path)
{
    using var scope = Temporary.Open();
    var error = PrintFile(path);
    if (error == null) return ReadStatus.Shown;
    if (error is FileNotFoundException) return ReadStatus.Missing;
    return ReadStatus.Failed;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.fs show -->
```fsharp no-check reason="the temporary_recovery SDK test builds and runs it"
type ReadStatus = Shown = 0 | Missing = 1 | Failed = 2

let showFile (path: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use file = File.OpenRead(path)
        use reader = new StreamReader(file)
        Console.WriteLine(reader.ReadToEnd())))
    match error with
    | null -> ReadStatus.Shown
    | :? FileNotFoundException -> ReadStatus.Missing
    | _ -> ReadStatus.Failed
```

Call `ShowFile("notes.txt")` in C# or `showFile "notes.txt"` in F#. If the file exists and
the read succeeds, you see its contents and get `Shown`. For `Missing`, you can print
“no such file” and continue. Treat `Failed` separately so other errors don't go unnoticed.

Only the status leaves the scope. The scope reclaims the text, the callback and any exception.
In C#, the helper takes the path as an argument so the compiler creates the callback after the
scope opens. To report the error in detail,
[print its message inside the scope](../errors/recover-from-errors.html#print-the-original-message).

### Most of reflection is missing

Code that looks at types while the program runs, such as `GetProperties()` or `Activator.CreateInstance`,
doesn't compile. This also affects libraries that work this way inside, such as many serializers. The usual replacement is code that is generated during the build.
`JsonSerializer`, for example, works with a generated context, and
[dependency injection](../guides/packages/dependency-injection.html) finds the constructors at build time.

### Packages for .NET don't work

A NuGet package that was made for .NET needs the .NET runtime, so a zero project refuses it. You can use
packages that were made for zero mode, C libraries, or source code that you add to your own project.

## Which page to read

**To learn how a port works**

- [Your first port](first-port.html) takes a small word counter from .NET to zero mode, and shows
  each of the changes above in real code. Read this first.

**To move your own program**

- [Check compatibility](check-compatibility.html) shows a tool that reads your project and lists what won't
  compile and what needs a closer look. It doesn't change your project.
- [Port a .NET program](port-a-dotnet-program.html) goes through a port in five steps, from the project file to
  testing the native program, and explains the usual build errors.
- [Move a large application in parts](port-in-parts.html) shows how to move one part at a time while the
  application still runs on .NET.

**To look something up**

- [What works as in .NET](what-works.html) goes through records, unions, casts and other parts that work as you
  know them.
- [What to use instead](what-to-use-instead.html) lists the .NET types you know, and says for each one whether it
  is the same here or what replaces it.
- [What behaves differently](what-behaves-differently.html) lists code that compiles but gives a different result.
- [Limits](limits.html) has the complete list of what zero mode can't do.

You don't have to choose between .NET and zero mode for ever. The same project can also be
[built for .NET](../platforms/build-for-dotnet.html), where you have .NET's debugger and can compare the
results of both builds.
