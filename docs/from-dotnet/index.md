---
title: From .NET
index: 0
---

# From .NET

You know C# or F# on .NET, and you want to run your code in [zero mode](../concepts/zero-mode.html): as one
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

### A catch block doesn't run

`try` and `catch` compile, but when something throws, the program prints the message and stops. To go on
after an error, run the code with `Catch.Run`. It returns the exception, or `null` if there was none:

```csharp no-sample
Exception e = Catch.Run(static () =>
{
    Console.WriteLine(File.ReadAllText("missing.txt"));
});
if (e is FileNotFoundException)
    Console.WriteLine("no such file");
else if (e != null)
    throw e;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
match Catch.Run(fun () ->
    Console.WriteLine(File.ReadAllText "missing.txt")) with
| null -> ()
| :? FileNotFoundException -> printfn "no such file"
| error -> raise error
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The text of the file stays in memory, and so does the exception when the file is
missing. In a loop, free them as in [Free a whole report](first-port.html#free-a-whole-report). <span class="lang-text" data-lang="csharp">Then
don't write the lambda as `static () => ...`, or without a variable from outside: the compiler makes such a lambda
only once and keeps it, but the scope frees it, and the next round crashes. Give the function the file name as a
parameter, and use it in the lambda.</span>

</div>

### Most of reflection is missing

Code that looks at types while the program runs, such as `GetProperties()` or `Activator.CreateInstance`,
doesn't compile. This also affects libraries that work this way inside, such as many serializers. The usual replacement is code that is generated during the build.
`JsonSerializer`, for example, works with a generated context, and
[dependency injection](../how-to/libraries/dependency-injection.html) finds the constructors at build time.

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

- [What to use instead](what-to-use-instead.html) lists the .NET types you know, and says for each one whether it
  is the same here or what replaces it.
- [What behaves differently](what-behaves-differently.html) lists code that compiles but gives a different result.
- [Limits](../concepts/limits.html) has the complete list of what zero mode can't do.

You don't have to choose between .NET and zero mode for ever. The same project can also be
[built for .NET](../how-to/platforms/build-for-dotnet.html), where you have .NET's debugger and can compare the
results of both builds.
