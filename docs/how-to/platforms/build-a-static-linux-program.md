---
title: Build a static Linux program
index: 3
---

# Build a static Linux program

A Linux program normally uses the C library that is installed on the machine. Most distributions
have glibc. Alpine Linux has another one, called musl, and an empty container has none, so a
program built for `linux-x64` doesn't start in either.

A **static** program carries its C library inside. This page builds one, and puts it in a
container image that holds nothing else.

## Build it

Use the target `linux-musl-x64`, or `linux-musl-arm64` for a machine with an arm64 processor. It
works for C# and F# projects, and on every machine the SDK builds on, so also on Windows or a
Mac:

```bash
dotnet build -c Release -p:ZeroTarget=linux-musl-x64
```

For a project named `Hello`, the program is `bin/Release/zero03/linux-musl-x64/Hello`. This one
file runs on Alpine, in an empty container, and on distributions with glibc.

## Put it in an empty container

`FROM scratch` starts a container image with no files at all. Save this as `Dockerfile` in the
project's folder:

```dockerfile
FROM scratch
COPY bin/Release/zero03/linux-musl-x64/Hello /Hello
ENTRYPOINT ["/Hello"]
```

Then build the image and run it:

```bash
docker build -t hello .
docker run --rm hello
```

The image has only your program, so copy in any other file that the program reads. For example, a
program that uses HTTPS needs a file with CA certificates, which it uses to check who it talks
to.

## Use a C library

A static program can't load a library when it starts. So every C library that you link with
[`ZeroLinkLibrary`](call-c-libraries.html) has to be a static one: a file that ends in `.a`,
built for musl. Give the file's path, or put the folder that holds `lib<name>.a` in
`ZeroLibraryPath`. With another kind of file, the build stops with this error:

```text
error ZERO010: linux-musl-x64 requires a static .a archive for ZeroLinkLibrary '...'.
```

## Use your own build of musl

The SDK brings musl 1.2.5. To use another build of it, set `ZeroMuslDir` to a folder with the
four files `crt1.o`, `crti.o`, `libc.a` and `crtn.o`, made for the processor you build for. A
relative path starts at the project's folder.

A project that builds for both processors needs a folder for each, which you can choose by the
target's name:

```xml
<PropertyGroup>
  <ZeroTargets>linux-musl-x64;linux-musl-arm64</ZeroTargets>
  <ZeroMuslDir>vendor/$(ZeroTarget)/lib</ZeroMuslDir>
</PropertyGroup>
```

A few functions that the compiler itself needs still come from the SDK. They are from LLVM's
compiler-rt.

## Limits

- **Programs only.** A native library (`NativeLib=Shared`) can't be built for these targets, and
  a program can't load a library while it runs.
- **On x64, a crash message doesn't say where the program was**, because musl has no `backtrace`
  function. On arm64 it does.
- **On arm64, Linux must use memory pages of 4 KB.** Some systems are set up with 16 KB or 64 KB
  pages, and the program doesn't start there.

## Licenses

musl and compiler-rt become part of your program, so their license notices belong with it. The
SDK package has them in `musl-COPYRIGHT.txt` and `compiler-rt-LICENSE.txt`. Include both when you
give the program to other people.
