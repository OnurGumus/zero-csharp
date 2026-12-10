---
title: Speed and math
index: 8
---

# Speed and math

- [Use SIMD](use-simd.html): `Vector128` and `Vector256` (no `Vector<T>`) on every target, hardware
  intrinsics without run-time CPU detection, the `-m` flags, and the ready-made kernels in
  `lib/Kernels.cs`.
- [Work with tensors and matrices](use-tensors.html): `Tensor<T>` and `TensorSpan<T>` as in .NET,
  broadcasting, views that share memory, matrix products, and freeing the temporaries.
- [Run code on the GPU](run-code-on-the-gpu.html): C# kernels compiled at build time, where .NET has
  ILGPU or ComputeSharp: an Apple Silicon Mac's GPU through Metal (or an NVIDIA GPU through CUDA),
  threadgroup memory and barriers, 2D grids, atomics, and when a launch is worth it.
- [Run a language model](run-a-language-model.html): a small Llama-style model, compiled into the
  program, telling stories on every target, DOS and UEFI included.
