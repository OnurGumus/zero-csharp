---
title: Read settings
index: 4
---

# Read settings from files, variables and arguments

A server has to know which port to use. The usual port can be in a file that ships with the program.
On the machine where it runs, someone may want another port without editing that file. And for one
test run, you may want to type a third port on the command line.

`ZeroCSharp.Configuration` reads all these places and gives you one set of settings. When two places
name the same setting, the one you listed last wins. The classes and methods have the names of .NET's
`Microsoft.Extensions.Configuration`, so if you have used `ConfigurationBuilder` in .NET, this will
look the same.

## Add the package

You need SDK 0.26.0 or later. Add this to your C# or F# project file, inside `<Project>`:

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Configuration" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

`$(ZeroSdkVersion)` is the version of the SDK your project uses. The same line works when you
[build the project as a .NET program](../../platforms/build-for-dotnet.html): there the package
brings Microsoft's own packages, which have the same classes. `AddJsonStream` needs the property `ZeroDotnetTypes=Net`
there, so that the program uses .NET's streams.
[SDK 0.29.0 and older need a condition](optional-libraries.html#one-reference-for-native-and.net).

## Read a port from four places

Make a file called `settings.json` in the folder where you run the program:

```json
{
  "Server": { "Port": 2000, "Name": "demo" }
}
```

In the program, import `System.IO` and `Microsoft.Extensions.Configuration`. Then list the places to
read, with the least important first. `args` is the array of command-line arguments that the program
received.

<!-- sample: sdk/test/fixtures/configuration/Program.cs configuration -->
```csharp no-check reason="Built by the configuration SDK test with the NuGet package"
var settings = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("settings.json")
    .AddJsonFile("local.json", optional: true)
    .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
    .AddCommandLine(args)
    .Build();
int port = settings.GetValue<int>("Server:Port", 8080);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/configurationfs/Program.fs configuration -->
```fsharp no-check reason="Built by the configuration SDK test with the NuGet package"
let settings =
    ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("settings.json")
        .AddJsonFile("local.json", optional = true)
        .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
        .AddCommandLine(args)
        .Build()
let port = settings.GetValue<int>("Server:Port", 8080)
```

What each line does:

- `SetBasePath` says in which folder to look for the files. Here it is the current folder. Without
  this line, the files are looked for beside the program file, in `bin/Debug/zero03/` while you are
  developing.
- `AddJsonFile("settings.json")` reads the file. If it isn't there, the program stops with an error.
- `AddJsonFile("local.json", optional: true)` reads a second file if there is one, and goes on if
  there isn't. Use it for settings that belong to one machine.
- `AddEnvironmentVariables("ZERO_CONFIG_TEST_")` reads the environment variables whose names start
  with this text. Choose a prefix of your own, such as `MYSHOP_`.
- `AddCommandLine(args)` reads the arguments.
- `Build()` reads all of them and returns the settings.

The name of a setting is its path in the JSON, with colons between the parts: `Server:Port` is the
`Port` inside `Server`. `GetValue<int>` finds it and converts it to a number. The `8080` is the
answer when no place has a port at all.

Now run the program in three ways. Only the port changes:

| How you run it | Port | Server name |
|---|---|---|
| `dotnet run` | 2000 | demo |
| with the variable `ZERO_CONFIG_TEST_Server__Port=3000` set | 3000 | demo |
| with that variable, and `dotnet run -- --Server:Port=4000` | 4000 | demo |

In the diagram, a later column wins over the ones before it:

```text
 settings.json       local.json      environment variable         argument
 Server:Port=2000    (no file)       ..._Server__Port=3000        --Server:Port=4000
        │                │                    │                          │
        └────────────────┴──── later wins ────┴──────────────────────────┘
                                                              Server:Port is 4000
```

The server's name is `demo` each time. A later place replaces only the settings it names. Nothing
after `settings.json` mentions `Server:Name`, so the value from the file stays.

## Choose where settings come from

These are the places you can read, and how to write the setting `Server:Port` in each:

| Source | Method | How you write the setting there |
|---|---|---|
| A JSON file | `AddJsonFile("settings.json")` | `{ "Server": { "Port": 2000 } }` |
| A JSON file that may be missing | `AddJsonFile("local.json", optional: true)` | the same |
| Environment variables | `AddEnvironmentVariables("PREFIX_")` | `PREFIX_Server__Port=3000`, with two underscores for each colon |
| Command-line arguments | `AddCommandLine(args)` | `--Server:Port=4000` |
| Pairs written in the program | `AddInMemoryCollection(pairs)` | the key `Server:Port` and its value |
| JSON from a stream | `AddJsonStream(stream)` | the same JSON as in a file, in UTF-8 |

The last two are useful in tests, and on a machine without files. If you pass a stream, keep it open
until `Build()` has read it. `Build()` closes it for you, even when reading fails.

## Read the values

`GetValue` is one way to read a setting. These are the others, on the settings built above:

```csharp no-sample
string name = settings["Server:Name"];               // "demo"
string same = settings.GetSection("server")["name"]; // keys ignore case
int retries = settings.GetValue<int>("Server:Retries", 3);  // 3: not set
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="reads the settings built above"
let name = settings["Server:Name"]                 // "demo"
let same = settings.GetSection("server")["name"]   // keys ignore case
let retries = settings.GetValue<int>("Server:Retries", 3) // 3: not set
```

- **Square brackets** return the setting as text, or `null` if there is no such setting.
- **`GetValue<T>`** converts the text. `T` can be a string, a boolean, an integer, a floating-point
  number, a `decimal`, a `Guid`, a `TimeSpan`, a date or an enum. The second argument is what you get when the setting
  is missing or null.
- **`GetSection`** returns one part of the settings, so that you can leave out its name afterwards.
- **`GetChildren()`** lists what is directly inside a section. The items of a JSON array have the
  numbers 0, 1, 2 and so on as their names, and they come in that order.

Upper and lower case don't matter in the name of a setting.

## Fill a class with settings

Settings that belong together are easier to use as a class of your own. You need SDK 0.30.0 or later. Write a
property for each setting:

<!-- sample: sdk/test/fixtures/optguide/Program.cs class -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
class Mail
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public List<string> To { get; } = new();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs class -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
type Mail() =
    member val Host = "localhost" with get, set
    member val Port = 25 with get, set
    member val To = List<string>() with get
```

`Get` makes one and fills it from a part of the settings:

<!-- sample: sdk/test/fixtures/optguide/Program.cs get -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
Mail mail = settings.GetSection("Mail").Get<Mail>() ?? new Mail();
Console.WriteLine($"{mail.Host}:{mail.Port}, {mail.To.Count} addresses");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs get -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
let mail = settings.GetSection("Mail").Get<Mail>()
printfn "%s:%d, %d addresses" mail.Host mail.Port mail.To.Count
```

With a host, a port and two addresses in the settings, it prints `smtp.shop:2525, 2 addresses`. If the section doesn't
exist, `Get` returns `null`. To fill an object that you already have, call `settings.GetSection("Mail").Bind(mail)`.

- **A property** can have any type that `GetValue` converts to, a date, an enum, a `Uri`, a `CultureInfo`, or a class of
  your own, which is filled the same way. A property that the settings don't mention keeps its value.
- **Lists, sets, arrays and dictionaries** get an item for each setting inside them. The items are added to those that
  are there already, as in .NET.
- **Records** work too. A parameter of the constructor gets the setting with its name.
- **`[ConfigurationKeyName("smtp-host")]`** on a property gives it another name in the settings.
- **A value that can't be converted** is an error, as with `GetValue`. In a list or a dictionary, such an item is left out.
  Pass `options => options.ErrorOnUnknownConfiguration = true` to get an error for those too, and for settings that no
  property has.

The build looks for the classes that your code names in `Get`, `Bind` and `GetValue`, and writes down their properties.
So name each class at least once. `Bind` on a variable of type `object` fills what is in it if your code names that class
somewhere, and stops with an error if not.
This doesn't work in two kinds of projects: those with GPU kernels, where `Get` stops the program with a message, and C#
projects with exports of their own (`[UnmanagedCallersOnly(EntryPoint = "...")]`), which don't build. `GetValue` works in both
for numbers, dates and texts.

To hand such a class to the parts of your program that need it, see
[Give settings to your classes](options.html).

## What goes wrong, and the message you see

| Mistake | What happens |
|---|---|
| A file that isn't optional is missing | `Build()` throws `FileNotFoundException`: `Configuration file not found: ` and the full path. Check the folder in the message against `SetBasePath`. |
| A value can't be converted, such as `eight` for a port | `GetValue` throws `InvalidOperationException`: `Failed to convert configuration value 'eight' at 'Server:Port' to type 'System.Int32'.` You don't get the second argument, because the setting is there and wrong. |
| A section doesn't exist | `GetSection` returns an empty section, with a null value and no children. If the section must be there, call `GetRequiredSection`. It throws `Section 'Nope' not found in configuration.` |
| The JSON in a file is broken | `Build()` fails, also for an optional file. Optional means only that the file may be missing. |

In a zero program, an exception that nobody handles ends the program with its message. For a
command-line tool that is often what you want. To handle it, see
[Recover from errors](../../errors/recover-from-errors.html).

## Keep the settings for as long as you read them

Build the settings once, when the program starts, and keep the result. You don't need the builder
after `Build()` has returned.

A zero program has no garbage collector, so what you create stays in memory until the program ends. Building
the small settings above leaves 28 KB. Once, that is fine. Don't do it for each request.

Reading is different. A setting is found and converted without creating an object, so a function like this can run
as often as you like:

```csharp no-sample
static void PrintServer(IConfigurationRoot settings)
{
    int port = settings.GetValue<int>("Server:Port", 8080);
    Console.WriteLine($"{settings["Server:Name"]}, port {port}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let printServer (settings: IConfigurationRoot) =
    Console.Write(settings["Server:Name"])
    Console.Write(", port ")
    Console.WriteLine(settings.GetValue<int>("Server:Port", 8080))
```

It prints `demo, port 2000`, and 100 calls grew the heap by 0 bytes. `GetSection` and `GetChildren` do create
objects, about 40 bytes for a section and more than 700 for a list of two children. Call them once at the start, and
keep what you need.

If your program doesn't use arenas or scopes, you can skip the rest of this section. An
[object scope](../../reference/glossary.html#object-scope) is a block that frees all the objects made
inside it when it ends. The settings are ordinary objects, so if you build them inside such a block
they are gone after it. Build them outside, or in a scope that stays open until the last read.

Values you hand over from inside a scope are safe. The builder copies pairs and arguments that were
made in another scope when you add them. A value you set later, with `settings["key"] = value`, is
copied next to the settings too.

## Limits and differences from .NET

- **Changes to a file are not noticed.** The files are read once, in `Build()`. There is no automatic
  reload.
- **An object of a derived class** in a property of its base class is filled only if your code also names the derived
  class, in `Get` for example. If not, it is an error.
- **`Version`** properties can't be filled by the configuration binder. In builds after SDK 0.30.0,
  read the setting as a string and pass it to `Version.TryParse`.
- **Environment variables** are read on Linux, macOS, Android and Windows. On other targets that line
  adds nothing.
- **On DOS and UEFI**, the program can't tell a missing file from a file that failed to open for
  another reason. There, an optional file that can't be opened is always skipped.
- **The spelling of a name** in `GetChildren()` comes from the most important place that has it. If
  you add `server:port` and then `SERVER:PORT`, the list shows `SERVER:PORT`.
- **One order differs from .NET 11.** If one section has both `-2147483648` and `2147483647` as names,
  the negative one comes first here, and .NET 11 can return them the other way round. The items of a
  JSON array never have negative numbers, so this doesn't touch ordinary files.
- **In a build for .NET**, `AddJsonStream` accepts .NET's own streams only if the project is built
  with [`ZeroDotnetTypes=Net`](../../reference/glossary.html#zerodotnettypes).

## In the zero-csharp repository

This section is for people with a clone of the repository.

To test a local version, build it with `sdk/pack.sh` and use the folder it writes,
`sdk/feed`, as a NuGet source.

`sdk/test/run.sh configuration` builds and runs the C# and F# examples above. With the .NET
SDK 11 installed it also runs the C# checks against Microsoft's providers.
