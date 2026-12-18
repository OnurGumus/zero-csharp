---
title: Build from the repository
index: 9
---

# Build from the repository

Most programs need only the .NET SDK: [Your first program](../../get-started/install-with-dotnet.html) sets it
up. This page sets up a clone of [the repository](../../concepts/glossary.html#the-repository) to
build programs with its own scripts. You need it only to build for DOS or RISC-V, or to work
on zero-csharp itself.

The setup has four steps:

```text
 1. clone the repository      the library, the samples, the scripts
 2. build the bflat fork      the compiler, in ../bflat next to it
 3. install the prerequisites Docker on macOS, binutils on Linux
 4. ./setup.sh, then Hello    checks it all and builds a first program
```

The compiler is only a compiler. The libraries your programs use are compiled from source in
the repository.

## 1. Clone the repository

```bash
git clone https://github.com/OnurGumus/zero-csharp.git
cd zero-csharp
```

## 2. Build the bflat fork

The programs need [OnurGumus/bflat](https://github.com/OnurGumus/bflat), branch `master`, a
fork of the [bflat](../../concepts/glossary.html#bflat) compiler. Upstream bflat won't do:
[How the fork differs](#how-the-fork-differs) says why.

The fork has no release to download yet, so you build it:

1. Make a GitHub token with **only** the `read:packages` scope. bflat's packages live on
   GitHub Packages, which needs it.
2. Save the token in `~/.config/bflat/packages-token`.
3. Build in an x64 .NET 10 container, next to the repository:

```bash
git clone https://github.com/OnurGumus/bflat.git ../bflat
cd ../bflat
docker run --rm --platform linux/amd64 -v "$PWD:/src" -w /src \
  -v ~/.config/bflat/packages-token:/run/token:ro \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c \
  'BFLAT_PACKAGES_TOKEN=$(cat /run/token) dotnet build src/bflat/bflat.csproj -t:BuildLayouts -c Release'
```

The token file is mounted read-only, so the token never appears on a command line. The build
takes about 15 minutes under emulation and produces:

```text
../bflat/layouts/
  linux-glibc-x64/     linux-glibc-arm64/
  windows-x64/         windows-arm64/
```

`build.sh` looks for the compiler in `../bflat/layouts/linux-glibc-<arch>`. If you put the
fork elsewhere, set `BFLAT_DIR`.

## 3. Install the prerequisites

| Building on | You need |
|---|---|
| macOS | Docker. bflat is a Linux program, so it runs in a Linux container of your Mac's own architecture (native on Apple Silicon), and so do the programs it builds. `./build.sh --mac`, which builds programs that run on the Mac itself, also needs Xcode or its command line tools. |
| Linux | an assembler (`as`, from binutils) for zerocore's assembly routines: `sudo apt install binutils`. bflat's linker needs nothing else. |
| Windows | not supported yet: `setup.ps1` and `build.ps1` exist but are untested. Build Windows programs from Linux or macOS with `./build.sh --win` (see [Targets](../../concepts/targets.html)), which also needs clang (Xcode's on macOS). |

## 4. Check the setup and build Hello

Let `setup.sh` check the prerequisites. On macOS it also builds the container image:

```bash
./setup.sh
```

Then, from the repository root:

```bash
./build.sh Hello
./run.sh Hello
```

```text
Hello from zero-mode!
```

Check for that line before adding a sample of your own.

Next, [build the quiz](../../tutorial/index.html) using the samples in the repository.

## Targets that need more tools

Some targets need tools of their own, which `setup.sh` downloads:

| Target | Command | Page |
|---|---|---|
| WebAssembly | `./setup.sh --wasm` | [WebAssembly](../web/build-for-webassembly.html) |
| DOS | `./setup.sh --dos` | [DOS](../retro/build-for-dos.html) |
| Commodore 64 | `./setup.sh --c64` | [Build for the Commodore 64](../retro/build-for-c64.html) |
| microcontrollers | `./setup.sh --arm` | [Build for microcontrollers](build-for-microcontrollers.html) |

The other targets are in [Targets](../../concepts/targets.html).

## Adding a program of your own

In a project of your own, any `.cs` file next to the `.csproj` is part of the program, as in
.NET. In the repository, `build.sh` and `test.sh` build and test the samples they list by
name. A new sample goes in both lists, with the output it should print in
`tests/expected/<Sample>.txt`.
[CONTRIBUTING.md](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md#tests)
says how the tests check it.

## Details

### How the fork differs

The fork differs from upstream bflat in the ways the repository depends on:

- It compiles C# 15 and can turn on the updated memory safety rules.
- It binds SIMD intrinsics.
- It treats instruction sets beyond the baseline as available only when they're given with
  `-m`.

### Old layouts

Layouts built before the fork switched to LLVM 20's lld, on 2026-11-21, need
`libtinfo.so.5` on Linux. Rebuild them instead.
