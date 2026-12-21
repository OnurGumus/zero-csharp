---
title: Build from the repository
index: 12
---

# Build from the repository

Most people don't need this page. To write programs, use the NuGet package, as [Your first
program](../../get-started/install-with-dotnet.html) shows. It needs only the .NET SDK.

You need a copy of the project's source code, [the
repository](../../concepts/glossary.html#the-repository), in two cases:

- You want to build a program for DOS or RISC-V, which the NuGet package can't do.
- You want to change the library or run its samples and tests.

This page sets up the repository on Linux or macOS. At the end, one of its samples, `Hello`,
builds and runs. There are four steps:

```text
 1. clone the repository      the library, the samples, the scripts
 2. build the compiler        a version of bflat, in ../bflat next to it
 3. install what it needs     Docker on macOS, binutils on Linux
 4. ./setup.sh, then Hello    checks it all and builds a first program
```

The second step takes about 15 minutes, most of it waiting, and needs Docker and a GitHub
account.

## 1. Clone the repository

```bash
git clone https://github.com/OnurGumus/zero-csharp.git
cd zero-csharp
```

## 2. Build the compiler

The compiler is [bflat](../../concepts/glossary.html#bflat), in a changed version of this
project's own: [OnurGumus/bflat](https://github.com/OnurGumus/bflat), branch `master`. The
original bflat can't build the library ([why](#how-the-fork-differs)). There is no download of
the changed version yet, so you build it once.

**Make a token.** The build downloads packages from GitHub Packages, which asks who you are. Make
a GitHub personal access token with **only** the permission `read:packages`, and save it in the
file `~/.config/bflat/packages-token`.

**Build it** in a container, in a folder next to the repository:

```bash
git clone https://github.com/OnurGumus/bflat.git ../bflat
cd ../bflat
docker run --rm --platform linux/amd64 -v "$PWD:/src" -w /src \
  -v ~/.config/bflat/packages-token:/run/token:ro \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c \
  'BFLAT_PACKAGES_TOKEN=$(cat /run/token) dotnet build src/bflat/bflat.csproj -t:BuildLayouts -c Release'
```

The command gives the container your token as a file that it can only read, so the token itself
doesn't appear in the command line. The build makes the compiler for each system it runs on:

```text
../bflat/layouts/
  linux-glibc-x64/     linux-glibc-arm64/
  windows-x64/         windows-arm64/
```

The repository's scripts look for it in `../bflat/layouts/linux-glibc-<arch>`. If you put it
somewhere else, set the environment variable `BFLAT_DIR` to that folder.

## 3. Install what the scripts need

| You build on | What to install |
|---|---|
| macOS | Docker. The compiler is a Linux program, so the scripts run it in a Linux container. The programs it builds are Linux programs too, and run there. To build programs for the Mac itself, with `./build.sh --mac`, you also need Xcode or its command line tools |
| Linux | An assembler, which is in the package binutils: `sudo apt install binutils` |
| Windows | Not supported yet. `setup.ps1` and `build.ps1` exist but haven't been tested. You can build Windows programs on Linux or macOS with `./build.sh --win`, which also needs clang (on macOS, Xcode's) |

## 4. Check the setup and build Hello

Go back to the repository's folder. `setup.sh` checks that everything is there. On macOS it also
builds the container image:

```bash
cd ../zero-csharp
./setup.sh
```

Then build and run the sample:

```bash
./build.sh Hello
./run.sh Hello
```

```text
Hello from zero-mode!
```

If you see this line, everything works.

## Build for DOS, RISC-V and other machines

Some targets need more tools. `setup.sh` downloads them:

| Target | Command | Page |
|---|---|---|
| DOS | `./setup.sh --dos` | [Build for DOS](../retro/build-for-dos.html) |
| RISC-V | `./setup.sh --riscv` | [Build for microcontrollers](build-for-microcontrollers.html#risc-v) |
| other microcontrollers | `./setup.sh --arm` | [Build for microcontrollers](build-for-microcontrollers.html) |
| WebAssembly | `./setup.sh --wasm` | [Build for WebAssembly](../web/build-for-webassembly.html) |
| Commodore 64 | `./setup.sh --c64` | [Build for the Commodore 64](../retro/build-for-c64.html) |
| Commander X16 | `./setup.sh --cx16` | [Build for the Commander X16](../retro/build-for-cx16.html) |

[Targets](../../concepts/targets.html) lists the others.

## Add a program of your own

The scripts build the programs that they list by name. So a new program needs more than a new
file:

1. Put the source in `samples/`, for example `samples/MyProgram.cs`.
2. Add its name to the lists of samples in both `build.sh` and `test.sh`.
3. Put the text that it should print in `tests/expected/MyProgram.txt`. The tests compare its
   output with that file.

[CONTRIBUTING.md](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md#tests)
says more about the tests.

## Details

### How the fork differs

A fork is a copy of a project that is developed separately. This one differs from the original
bflat in what the repository needs:

- It compiles C# 15, and can turn on C#'s updated memory safety rules.
- It connects .NET's SIMD methods, which calculate several numbers at once, to the processor's
  instructions.
- It uses newer processor instructions only when you name them with the option `-m`.

### If you built the compiler before 2026-11-21

Compilers built before that date need the file `libtinfo.so.5` on Linux, which newer
distributions don't have. Pull the latest version and build it again.
