---
title: Run code on the GPU
index: 4
---

# Run code on the GPU

A graphics card, or **GPU**, can run thousands of small calculations at the same time. That is good for a problem where
every result can be calculated on its own, such as the pixels of an image or the elements of a large array.

On this page you write such a calculation as a C# method, run it on the GPU of an Apple Silicon Mac, and check the
results on the CPU. You don't have to learn a separate GPU language: the build compiles the same C# file for both.

The Metal target is experimental. It produces a format of Apple's that isn't documented, so a new version of Xcode can break the build.
You can also run the same kernels on [NVIDIA GPUs with CUDA](#run-on-nvidia-gpus).

## How a GPU works

A CPU has a few fast cores. An ordinary loop runs on one of them, one element after the other. A GPU has very many slow
cores, and you use it the other way round. You write the code for **one** element, and the GPU runs that code many times at once,
each time for another element:

```text
 CPU: one thread, a loop             GPU: a million threads, no loop

 for i = 0, 1, 2, ... n - 1          thread 0:  y[0] = a * x[0] + y[0]
     y[i] = a * x[i] + y[i]          thread 1:  y[1] = a * x[1] + y[1]
                                     thread 2:  y[2] = a * x[2] + y[2]
                                     ...        all in any order
```

Three words come up again and again:

- A **kernel** is the method that the GPU runs.
- A **thread** is one run of the kernel. It asks for its number, and works on the element with that number. GPU threads are much
  lighter than the threads of an operating system, so a million of them is normal.
- A **buffer** is an array that both the CPU and the GPU can use.

## Install the tools

You need an Apple Silicon Mac with:

- **The .NET SDK and the zero templates** ([Your first program](../../get-started/install-with-dotnet.html)).
- **Xcode**, from the App Store, and its Metal Toolchain. Metal is Apple's system for GPU programs. Xcode downloads the toolchain
  separately, about 840 MB:

  ```bash
  xcodebuild -downloadComponent MetalToolchain
  ```

- **Docker**, running. Docker Desktop works, and so do free alternatives such as Colima or Podman. One of the compilers exists only for
  Linux, so the build runs it in a container. The first build downloads it.

## Make and run the program

```bash
dotnet new zerogpu -o Kernels
cd Kernels
dotnet run
```

The program runs two kernels on the GPU. After each, it checks the results on the CPU:

```text
GPU: Apple M2 Max
Saxpy: 1048576 elements, 43 us on the GPU, 0 wrong
Sum:   4718580 (the CPU says 4718580), 85 us on the GPU
```

"us" means microseconds, millionths of a second. The project is an ordinary zero project with one more property, `ZeroGpu`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroGpu>Metal</ZeroGpu>
  </PropertyGroup>
</Project>
```

## Write a kernel

The first kernel multiplies every number in `x` by `a` and adds it to `y`. This calculation has a traditional name, "saxpy", for "single-precision a
times x plus y":

<!-- sample: sdk/ZeroCSharp.Templates/content/zerogpu/Program.cs saxpy -->
```csharp
// y = a * x + y for the first n elements; threads past n do nothing.
[RuntimeExport("Saxpy")]
static unsafe void Saxpy(float* x, float* y, float a, int n)
{
    uint i = Gpu.ThreadId();
    if (i < (uint)n)
        unsafe { y[i] = a * x[i] + y[i]; } // SAFETY: i < n
}
```

- **`[RuntimeExport("Saxpy")]`** marks a static method as a kernel. The program starts it by that name. The attribute is in `System.Runtime`.
- **The pointers** `x` and `y` are buffers. The other parameters, `a` and `n`, are single values, the same for every thread.
- **`Gpu.ThreadId()`** gives the number of this thread. It decides which element the thread works on.
- **`if (i < (uint)n)`** protects the end of the buffer. The number of threads is chosen by the code that starts the kernel, and it may be larger than
  the number of elements. The extra threads then do nothing.
- **The `unsafe` block** is needed because the GPU doesn't check array bounds. The `SAFETY` comment says why the access stays inside
  ([unsafe and SAFETY comments](../../reference/glossary.html#unsafe-and-safety-comments)).

## Start it from the CPU

This part of `Main` fills two buffers, runs the kernel, and compares every result with what the CPU calculates:

<!-- sample: sdk/ZeroCSharp.Templates/content/zerogpu/Program.cs run -->
```csharp
var x = GpuBuffer<float>.Allocate(N);
var y = GpuBuffer<float>.Allocate(N);
for (int i = 0; i < N; i++) { x.Span[i] = i % 100; y.Span[i] = 1; }
double ms = Gpu.Run("Saxpy", N, x, y, 2f, N);
int wrong = 0;
for (int i = 0; i < N; i++)
    if (y.Span[i] != 2f * (i % 100) + 1) wrong++;
long us = (long)(ms * 1000);
Console.WriteLine($"Saxpy: {N} elements, {us} us on the GPU, {wrong} wrong");
```

- **`GpuBuffer<float>.Allocate(N)`** makes a buffer for `N` floats. On Apple Silicon the CPU and the GPU use the same memory, so nothing has to be
  copied between them.
- **`x.Span`** is the buffer for the CPU's code. You read and write it like an array.
- **`Gpu.Run("Saxpy", N, x, y, 2f, N)`** starts `N` threads, and waits until all of them are done. The arguments after the thread count go to the
  kernel's parameters, in the same order. For a pointer you pass the buffer, and for a value an `int`, `uint`, `long` or `float`.
- **The result** of `Gpu.Run` is the time the GPU needed, in milliseconds.

Before the first launch, the program calls `Gpu.Open()`, which finds the GPU. It returns `false` if there is none. `Gpu.DeviceName` gives the name that was printed
above. When you no longer need a buffer, `x.Free()` gives its memory back.

If the kernel's name is wrong, or the GPU refuses the launch, the program stops with a message.

## Is it faster?

Not always. Starting a kernel and waiting for it costs time, about 0.3 milliseconds on an M2 Max, however little the kernel does. For adding two arrays of a million
floats we measured:

| | Time |
|---|---|
| The calculation on the GPU | about 35 microseconds |
| The whole `Gpu.Run`, with starting and waiting | 250 to 700 microseconds |
| An ordinary loop on one CPU core | about 600 microseconds |

So for simple work there is no clear winner. The GPU wins when each element needs a lot of calculation, as in
[a matrix multiplication](gpu-threads-together.html#2d-grids-a-tiled-matrix-multiply).

## What a kernel can do

A kernel can use integers and `float`, loops and `if`, its buffers, and these calls:

| Call | What it gives |
|---|---|
| `Gpu.ThreadId()` | The number of this thread |
| `Gpu.ThreadX()`, `ThreadY()` | Its column and row, when you start the threads as a grid |
| `Gpu.GridWidth()`, `GridHeight()` | The size of that grid |
| `Gpu.LocalId()`, `GroupId()`, `Shared()`, `Barrier()` and the atomics | For threads that work together ([next page](gpu-threads-together.html)) |

There is no .NET library on the GPU, so much is not possible:

- **No `double`.** Metal has no 64-bit floating-point numbers. Use `float`.
- **No strings, no objects, and no `new`.**
- **No calls to other methods**, unless the compiler can copy the method into the kernel. It does that with small ones.
- **No `stackalloc`**, and no local variables whose address you take. The build says "uses the stack (alloca)".
- **Only pointers and numbers as parameters.** Structs aren't possible.

If a kernel does something else, the build stops and names it. Here the kernel `Scale` calls the method `Twice`:

```text
ll2air: Kernels_App_Program__Scale: calls @Kernels_App_Program__Twice, which can't run on the GPU
```

The names are made of the project, the class and the method.

## Find a bug in a kernel

You can't print from a kernel or stop in it with a debugger. But it is an ordinary C# method, so you can call it on the CPU, for one thread after the other.
`Gpu.SetThreadId(i)` sets the number that `Gpu.ThreadId()` returns in the next call:

```csharp no-sample
for (uint i = 0; i < N; i++)
{
    Gpu.SetThreadId(i);
    unsafe { Kernels.Add(a.Pointer, b.Pointer, cpu.Pointer); }
}
```

`a.Pointer` is the address of a buffer, which is what the kernel takes.

This works for kernels whose threads don't need each other. For the kernels on the next page, calculate the result a second time with an ordinary loop and compare, as the
template does.

## Limits

- **Choose names that C doesn't have.** The program exports each kernel under its name. If a C function has the same one, such as `write` or `exp`, they clash.
- **A buffer can have up to 2 GB.**

<a id="nvidia-gpus-cuda"></a>

## Run on NVIDIA GPUs

To run the same C# kernels on an NVIDIA GPU, set `ZeroGpu` to `Cuda` and choose the Linux target for your CPU.

We tested the `zerogpu` template with ZeroCSharp.Sdk 0.28.0 on Linux x64 with an NVIDIA A40.
All 1,048,576 results from `Saxpy` matched the CPU, and both versions of `Sum` returned 4,718,580.
The SDK also builds for Linux ARM64. We haven't run that target on NVIDIA hardware.

### Change the project

```xml
<PropertyGroup>
  <ZeroGpu>Cuda</ZeroGpu>
  <ZeroTarget>linux-x64</ZeroTarget>   <!-- or linux-arm64 -->
</PropertyGroup>
```

### Install what the build needs

- **Clang 18 or later, with support for NVIDIA.** Clang is a C compiler, and here it makes the GPU code. The one in Linux distributions has that support (on Ubuntu 24.04: `apt install clang`). So do LLVM's own builds and Homebrew's `llvm`. Apple's Clang doesn't.
  The build looks for `clang`, for `clang-22` down to `clang-18`, and for Homebrew's. To choose one yourself, set `<ZeroCudaClang>`.
- **Docker, if you build on a Mac.** As for Apple's GPUs, one compiler runs in a container. The first build downloads it.

You need nothing from NVIDIA to build.

### Run it

The program looks for NVIDIA's driver (`libcuda.so.1`) when it starts. So the same file runs on any Linux machine that has the driver. On a machine without it, `Gpu.Open()` returns `false` and says why.

Buffers are shared between the CPU and the GPU, as on a Mac, so the code that fills and reads them doesn't change.

### Older and newer GPUs

The build makes PTX, a general form of GPU code. The driver compiles that for the GPU it finds. It works for the architecture `sm_70`, from 2017, and later ones. To ask for another, set `<ZeroCudaArch>`.

If `ptxas`, a tool from the CUDA toolkit, is on your `PATH`, the build uses it to check the PTX.

<a id="threadgroups-shared-memory-and-barriers"></a>
<a id="2d-grids-a-tiled-matrix-multiply"></a>
<a id="matrices-as-tensors"></a>
<a id="atomics"></a>

## See also

- [Let GPU threads work together](gpu-threads-together.html): add up an array, multiply matrices or count things, where
  threads need each other's results.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

### Test the Metal samples

```bash
./build.sh --gpu Gpu       # bin/gpu/Gpu
./run.sh --gpu Gpu
./test.sh --gpu
./test.sh --gpu-air        # any machine: the kernels up to AIR, no Metal
```

AIR is the undocumented format that Apple's Metal compiler reads. A script turns the kernels into it. CI has no Mac with Metal, so it runs only `--gpu-air`. That finds a
change that the script doesn't understand, but no error after that step. Run `./test.sh --gpu` on a Mac before you merge a change to zerocore, `lib/` or the
compiler.

`samples/Gpu.cs` has eleven kernels, each checked against the CPU and timed against a C# loop. [Targets](../../platforms/targets.html#the-gpu-metal) explains how the
build works. The kernels are first compiled for a 32-bit target, which is why a buffer is limited to 2 GB.

### Test the CUDA samples

CI builds the Linux programs and checks their PTX with `ptxas`. The runners have no NVIDIA GPU.
To check only the PTX locally, run `./build.sh --cuda-ptx Gpu`. To run all three samples,
use a Linux host with the NVIDIA driver and compare the results with the CPU.

```bash
./build.sh --cuda Gpu GpuJson GpuGrep
./bin/cuda/Gpu
./bin/cuda/GpuJson
./bin/cuda/GpuGrep
```

All three passed on an NVIDIA A40 with driver 595.112.13 on Linux x64.
`GpuJson` checks the string state at every input byte. It covers one stage of JSON parsing.
`GpuGrep` checks fixed-length ID matches, including two hits on one line.

CUDA starts threads only in whole groups. Metal doesn't start threads outside the grid, so for CUDA each kernel begins with a check that ends them. Buffers are CUDA managed memory.
