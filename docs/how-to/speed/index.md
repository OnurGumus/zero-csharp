---
title: Speed and math
index: 8
---

# Speed and math

Your program calculates with a lot of numbers, and you want it to be faster, or you want to write the math without writing every loop. These guides show the tools the library has for that.

Before you change anything, measure in a Release build (`dotnet run -c Release`). A Debug build isn't optimized, so its times say nothing about the finished program.

## Which tool fits?

The processor and the graphics card can both do several calculations at once. The difference is how many, and what it costs to start:

- **SIMD** instructions do 2 to 8 calculations in one step, on an ordinary processor core. Starting costs nothing. Use them for loops over arrays.
- **Several cores** each run a part of the loop. See [Run a loop on every processor](../concurrency/run-in-parallel.html).
- **A GPU** does thousands at the same time, but starting it takes a fraction of a millisecond. Use it for large problems where each element needs much calculation.

## Calculate with arrays and tables

| What you want to do | Guide |
|---|---|
| Add tables, multiply matrices, or do one operation on a whole array, without writing loops | [Work with tensors and matrices](use-tensors.html) |
| Calculate dot products, softmax and other functions of neural networks | [Use the math kernels](use-math-kernels.html) |

## Make a loop faster

| What you want to do | Guide |
|---|---|
| Rewrite a loop so that it does four or eight numbers at once | [Use SIMD](use-simd.html) |
| Use an instruction that only some processors have | [Use CPU-specific instructions](use-cpu-instructions.html) |
| Speed up a simulation that compares every pair of a few objects | [Vectorize a loop over a few objects](vectorize-loops.html) |

## Use the graphics card

| What you want to do | Guide |
|---|---|
| Write a C# method and run it on the GPU of a Mac | [Run code on the GPU](run-code-on-the-gpu.html) |
| Add up, multiply matrices or count, where GPU threads need each other's results | [Let GPU threads work together](gpu-threads-together.html) |
| Build the same code for an NVIDIA GPU | [Run on NVIDIA GPUs](run-on-nvidia-gpus.html) |

## See it in a whole program

| What you want to do | Guide |
|---|---|
| Build a small language model that writes stories, and read how it works | [Run a language model](run-a-language-model.html) |
