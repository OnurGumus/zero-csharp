---
title: Libraries and interop
index: 12
---

# Libraries and interop

This section is about code that isn't in your own program: libraries that you use, libraries that you make, and
functions written in C. It also has the ways to let the build write code for you.

An ordinary .NET package from NuGet doesn't work in a zero program, because it needs .NET's own library. The first
group below shows what there is instead.

## Use a library

These packages are made for zero programs. You add them to the project file, like any NuGet package.

| What you want to do | Guide |
|---|---|
| See which packages exist, such as HTTP, compression and caching | [Optional libraries](optional-libraries.html) |
| Make a gzip or ZIP file, or read one | [Compress data](compress-data.html) |
| Keep a result in memory for some time, so that you don't compute it again | [Cache values](cache-values.html) |
| Read settings from a file, the environment and the command line | [Read settings](configuration.html) |
| Let a container create your objects and close them | [Use dependency injection](dependency-injection.html) |
| Write a log that you can search by field | [Write structured logs](structured-logging.html) |
| Store records in a database and read them back | [Use SQLite or PostgreSQL](databases.html) |
| Go through a long query result without using more and more memory | [Read many database rows](read-many-database-rows.html) |
| Fetch a web page or call a web service | [Send HTTP requests](../network/use-httpclient.html) |

## Make a library

| Who will use your code | Guide |
|---|---|
| Other zero programs, from a project or a NuGet package | [Create a library](create-a-library.html) |
| Other zero programs, and you want to know what to do differently than in .NET | [Design a library for zero programs](design-a-library.html) |
| A .NET application, or a program in C or another language | [Build a native library](build-a-native-library.html) |

## Call C

| What you want to call | Guide |
|---|---|
| A function of the system's C library. Start here if you have never called C before. | [Call a C function](call-c-directly.html) |
| Another C library that is installed on your machine | [Call C libraries](../platforms/call-c-libraries.html) |
| C or assembly that you write yourself | [Add C or assembly to a project](write-c-and-assembly.html) |

## Let the build do work for you

What the build has done, the program doesn't have to do when it runs.

| What you want to do | Guide |
|---|---|
| Put a table of computed numbers into the program | [Build tables at compile time](build-tables-at-compile-time.html) |
| Turn a data file into code, so that you don't have to ship the file | [Generate code from a file](generate-code-at-build-time.html) |
| Print everything in an object, or compare objects by a hash | [Print or hash an object](walk-a-type-without-reflection.html) |
| Do something of your own with every field of an object | [Write your own visitor](write-a-shape-visitor.html) |
| Find a property by a name that you learn only when the program runs | [Use reflection](use-reflection.html) |

## Change rules without a new version

| What you want to do | Guide |
|---|---|
| Keep a rule, such as a discount, as text outside the program, and run it safely | [Let a script change your program's rules](run-zeroscript.html) |
| Let such a rule read your objects and call your functions | [Give a rule access to your data](call-your-code-from-a-rule.html) |
