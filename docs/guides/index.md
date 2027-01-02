---
title: Guides
index: 0
---

# Guides

Each guide shows how to do one thing, with a small program that you can run. The classes and methods have the names
you know from .NET, so most of your code can stay as it is. Each page says what is different.

This page lists all of them by topic. If you are new here, make [your first program](../get-started/install-with-dotnet.html)
first. Most guides also expect that you know how [memory](../memory/index.html) works without a garbage collector.

[Text](#text) · [JSON, XML and binary data](#json-xml-and-binary-data) ·
[Files, processes and time](#files-processes-and-time) · [Network and security](#network-and-security) ·
[Async, fibers and threads](#async-fibers-and-threads) · [Packages](#packages) ·
[Make libraries and call C](#make-libraries-and-call-c) · [Reflection and generated code](#reflection-and-generated-code) ·
[Speed, math and the GPU](#speed-math-and-the-gpu) · [ZeroScript](#zeroscript) ·
[LeetCode 75](leetcode-75.html)

## Text

| What you want to do | Guide |
|---|---|
| Know which string operations take memory, and how to avoid keeping strings | [Strings without a GC](text/strings.html). Start here |
| Use a line of text after the next one is read | [Keep a string](text/keep-a-string.html) |
| Put a text together from parts | [Build a string](text/build-strings.html) |
| Split a line and read its parts without new strings | [Read text without making strings](text/read-text-with-spans.html) |
| Get a line that a person types, or react to a single key | [Read input from the user](text/read-input.html) |
| Get a number from `"1,234.50"`, or round one | [Turn text into numbers, and round them](text/parse-numbers.html) |
| Show two decimals, line up columns, or write an error to stderr | [Format text](text/format-text.html) |
| Find a date or another pattern in a longer text, and replace it | [Match text with regular expressions](text/match-patterns.html) |
| Compare names without looking at case, or turn text into bytes | [Compare text, change its case and encode it](text/compare-text.html) |
| Write `1.234,50` for a German reader, or sort `ö` where a reader expects it | [Format and sort for a language](text/use-cultures-and-sort-text.html) |

## JSON, XML and binary data

First decide what your program does with the data. The answer leads to the same kind of page for both formats:

| What you want to do | JSON | XML |
|---|---|---|
| Save an object of your own class and load it again. Start here if you aren't sure | [Turn objects into JSON and back](formats/serialize-json.html) | [Turn objects into XML and back](formats/serialize-xml.html) |
| Look up or change some values in a document that has no matching class | [Use JSON documents](formats/use-json-documents.html) | [Use XML documents](formats/use-xml-documents.html) |
| Write or read each piece yourself, with the least memory | [Read and write JSON piece by piece](formats/read-and-write-json.html) | [Read and write XML piece by piece](formats/read-and-write-xml.html) |

In F#, use [Thoth.Json](../fsharp/fsharp-json.html) to turn your types into JSON and back. For single bits, and for the
bytes of a binary file or a network message, see [Bits and binary formats](formats/bits-and-bytes.html).

## Files, processes and time

| What you want to do | Guide |
|---|---|
| Save text or bytes to a file and read them back; copy, move or delete a file | [Read and write files](system/read-and-write-files.html) |
| Read a file that is too big for memory, or let other tasks run while the disk works | [Read large files, and use files with async](system/read-large-files.html) |
| Change a few bytes in the middle of a file, or accept any source of bytes | [Use streams](system/use-streams.html) |
| Split and join file paths; create, list and delete directories | [Work with paths and directories](system/work-with-paths-and-directories.html) |
| Find out what the user typed after the program's name, and return an exit code | [Read arguments, environment variables and exit](system/use-the-environment.html) |
| Run another program, read what it prints, and stop it if it takes too long | [Start programs](system/start-programs.html) |
| Calculate with dates, print them, or measure how long something takes | [Work with dates and times](system/work-with-dates-and-times.html) |
| Roll dice, shuffle a list, or get the same numbers on every run | [Use random numbers](system/use-random-numbers.html) |

## Network and security

**Write a web server**

| What you want to do | Guide |
|---|---|
| Answer requests with text or JSON, and set the server's limits | [Serve an HTTP API](network/serve-http.html). Start here |
| Remember a visitor, run code around every request, and let users sign in | [Use cookies, middleware and sign-in](network/protect-routes.html) |
| Send a large answer in pieces, or push updates to a browser | [Stream answers, uploads and server-sent events](network/stream-http-bodies.html) |
| Exchange messages in both directions, as in a chat | [Use WebSockets on a server and in a client](network/use-websockets.html) |

**Get something from a web server**

| What you want to do | Guide |
|---|---|
| Fetch a page, read JSON, or send data | [Send HTTP requests](network/use-httpclient.html). Start here |
| Keep cookies, follow redirects, or ask for compressed answers | [Change how HttpClient works](network/configure-httpclient.html) |
| Save a large answer with little memory | [Download a large file](network/download-large-files.html) |
| Print each piece of news when the server sends it | [Read server-sent events](network/read-server-sent-events.html) |
| Do the same from code that runs in a web page | [Use HttpClient on a web page](../platforms/web/use-httpclient-on-a-web-page.html) |

**Use another protocol, and protect data**

| What you want to do | Guide |
|---|---|
| Send bytes between two programs with TCP or UDP | [Use network sockets](network/use-the-network.html) |
| Set timeouts, and keep a server running when a connection breaks | [Handle network errors](network/handle-network-errors.html) |
| Encrypt a connection, and check who the server is | [Connect with TLS (HTTPS)](network/use-https.html) |
| Compute a hash, make a random key, encrypt data or check a signature | [Use cryptography](network/use-cryptography.html) |

## Async, fibers and threads

| What you want to do | Guide |
|---|---|
| Find out which of the three you need | [Choose between async, fibers and threads](concurrency/overview.html). Start here |
| Start two operations, wait for both, and handle an error in one of them | [Use async and await](concurrency/use-async-and-await.html) |
| Run an async loop for days without its memory growing | [Keep an async loop from using more memory](concurrency/async-memory.html) |
| Stop waiting for something that takes too long | [Cancel work and set timeouts](concurrency/cancel-work-and-set-timeouts.html) |
| Do something every second, or once after a delay | [Run code on a timer](concurrency/use-timers.html) |
| Let one part of the program produce values and another part use them | [Pass values between tasks or fibers](concurrency/use-channels.html) |
| Write several plain loops that take turns on one thread | [Use fibers](concurrency/use-fibers.html) |
| Finish a large calculation sooner, or keep running during one slow call | [Use several threads](concurrency/use-threads.html) |
| Stop two threads or two tasks from spoiling each other's updates | [Protect shared data](concurrency/protect-shared-data.html) |
| Give each request or thread its own copy of a value | [Keep a value per request or per thread](concurrency/keep-a-value-per-request.html) |

## Packages

An ordinary .NET package from NuGet doesn't work in a zero program, because it needs .NET's own library. These packages
are made for zero programs. You add them to the project file, like any NuGet package.

| What you want to do | Guide |
|---|---|
| See which packages exist | [Optional libraries](packages/optional-libraries.html). Start here |
| Store records in a database and read them back | [Use SQLite or PostgreSQL](packages/databases.html) |
| Let a container create your objects and close them | [Use dependency injection](packages/dependency-injection.html) |
| Read settings from a file, the environment and the command line | [Read settings](packages/configuration.html) |
| Give settings to the classes that need them, with `IOptions` | [Give settings to your classes](packages/options.html) |
| Log what each class does, with `ILogger` | [Log messages](packages/log-messages.html) |
| Write a log that you can search by field | [Write structured logs](packages/structured-logging.html) |
| Keep a result for some time, so that you don't compute it again | [Cache values](packages/cache-values.html) |
| Make a gzip or ZIP file, or read one | [Compress data](packages/compress-data.html) |

## Make libraries and call C

| What you want to do | Guide |
|---|---|
| Share code between zero programs, as a project or a package | [Create a library](libraries/create-a-library.html) |
| Let a .NET application, or a program in C, use your code | [Build a native library](libraries/build-a-native-library.html) |
| Call a function of the system or of a C library, and wrap a whole library | [Call C functions and libraries](libraries/call-c-libraries.html) |
| Put C or assembly that you write yourself into the project | [Add C or assembly to a project](libraries/write-c-and-assembly.html) |
| Open a window, draw in it and read the keyboard | [Make a game window](libraries/make-a-game-window.html) |

## Reflection and generated code

Most of .NET's reflection isn't here. What the build has done, the program doesn't have to do when it runs.

| What you want to do | Guide |
|---|---|
| Find a property by a name that you learn only when the program runs | [Use reflection](generated-code/use-reflection.html) |
| Print or hash everything in an object, or do something of your own with every field | [Print or hash an object](generated-code/walk-a-type-without-reflection.html) |
| Put a table of computed numbers into the program | [Build tables at compile time](generated-code/build-tables-at-compile-time.html) |
| Turn a data file into code, so that you don't have to ship the file | [Generate code from a file](generated-code/generate-code-at-build-time.html) |

## Speed, math and the GPU

Before you change anything, measure in a Release build (`dotnet run -c Release`). A Debug build isn't optimized, so its
times say nothing about the finished program.

The processor and the graphics card can both do several calculations at once. The difference is how many, and what it
costs to start:

- **SIMD** instructions do 2 to 8 calculations in one step, on an ordinary processor core. Starting costs nothing.
  Use them for loops over arrays.
- **Several cores** each run a part of the loop. See [Use several threads](concurrency/use-threads.html).
- **A GPU** does thousands at the same time, but starting it takes a fraction of a millisecond. Use it for large
  problems where each element needs much calculation.

| What you want to do | Guide |
|---|---|
| Use `Vector3`, `Matrix4x4` and `Complex`, or do one operation on a whole array | [Vectors, matrices and tensor math](speed/vectors-and-tensors.html) |
| Add tables of numbers or multiply matrices without writing loops | [Work with tensors and matrices](speed/use-tensors.html) |
| Do four or eight numbers at once in a loop | [Make loops faster with SIMD](speed/use-simd.html) |
| Run a C# method on the GPU of a Mac, or build it for an NVIDIA GPU | [Run code on the GPU](speed/run-code-on-the-gpu.html) |
| Add up or count where GPU threads need each other's results | [Let GPU threads work together](speed/gpu-threads-together.html) |
| Build a small language model that writes stories, and read how it works | [Run a language model](speed/run-a-language-model.html) |

## ZeroScript

ZeroScript is a small language for rules that change more often than the program that uses them, such as a shop's
discounts.

| What you want to do | Guide |
|---|---|
| Keep a rule as text outside the program, and run it safely | [Let a script change your program's rules](zeroscript/run-zeroscript.html). Start here |
| Let such a rule read your objects and call your functions | [Give a rule access to your data](zeroscript/call-your-code-from-a-rule.html) |
| Try a rule without making a project | [Run ZeroScript from the command line](zeroscript/command-line.html) |
| Write rules with colors and error messages | [Edit rules in VS Code](zeroscript/vscode.html) |
| Look up a word of the language | [ZeroScript language reference](zeroscript/language.html) |

## Algorithms and data structures

[LeetCode 75](leetcode-75.html) has 75 C# solutions grouped by topic. Open a problem to see
the code and follow links to its tests and proof.
