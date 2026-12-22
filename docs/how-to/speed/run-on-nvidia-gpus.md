---
title: Run on NVIDIA GPUs
index: 8
---

# Run on NVIDIA GPUs

The kernels from [Run code on the GPU](run-code-on-the-gpu.html) can also be built for a Linux machine with an NVIDIA GPU. You change one property, and the C# stays the same. The program then uses CUDA, NVIDIA's system for running code on its GPUs.

**This is not tested on real hardware.** The compiled kernels are checked with NVIDIA's own tool, but no kernel has yet run on an NVIDIA GPU. If you have one and try it, a report is welcome.

## Change the project

```xml
<PropertyGroup>
  <ZeroGpu>Cuda</ZeroGpu>
  <ZeroTarget>linux-x64</ZeroTarget>   <!-- or linux-arm64 -->
</PropertyGroup>
```

## Install what the build needs

- **Clang 18 or later, with support for NVIDIA.** Clang is a C compiler, and here it makes the GPU code. The one in Linux distributions has that support (on Ubuntu 24.04: `apt install clang`). So do LLVM's own builds and Homebrew's `llvm`. Apple's Clang doesn't.
  The build looks for `clang`, for `clang-22` down to `clang-18`, and for Homebrew's. To choose one yourself, set `<ZeroCudaClang>`.
- **Docker, if you build on a Mac.** As for Apple's GPUs, one compiler runs in a container. The first build downloads it.

You need nothing from NVIDIA to build.

## Run it

The program looks for NVIDIA's driver (`libcuda.so.1`) when it starts. So the same file runs on any Linux machine that has the driver. On a machine without it, `Gpu.Open()` returns `false` and says why.

Buffers are shared between the CPU and the GPU, as on a Mac, so the code that fills and reads them doesn't change.

## Older and newer GPUs

The build makes PTX, a general form of GPU code. The driver compiles that for the GPU it finds. It works for the architecture `sm_70`, from 2017, and later ones. To ask for another, set `<ZeroCudaArch>`.

If `ptxas`, a tool from the CUDA toolkit, is on your `PATH`, the build uses it to check the PTX.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

```bash
./build.sh --cuda-ptx Gpu  # the kernels as PTX, checked by ptxas
./build.sh --cuda Gpu      # bin/cuda/Gpu, for Linux with an NVIDIA GPU
```

CI builds `--cuda` and checks the PTX with `ptxas`. No CI machine has an NVIDIA GPU.

CUDA starts threads only in whole groups. Metal doesn't start threads outside the grid, so for CUDA each kernel begins with a check that ends them. Buffers are CUDA managed memory.
