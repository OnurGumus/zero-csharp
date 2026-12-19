---
title: Speed and math
index: 8
---

# Speed and math

You have a million numbers to process. First work out how to check one
answer by hand. Then look at what each answer depends on.

- **Each position is independent.** [Mix two tracks with SIMD](use-simd.html).
  One CPU instruction can work on four samples at a time. See what the
  loop does with a fifth.
- **Rows and columns matter.** [Work with tensors and matrices](use-tensors.html).
  Apply one delivery to two shops and see how a row lines up with a table.
- **There are enough independent calculations to keep thousands of workers busy.**
  [Run code on the GPU](run-code-on-the-gpu.html) and compare the results
  with the CPU. Time the launch as well as the calculation.
- **You want to see the math in a whole program.** [Run a language model](run-a-language-model.html)
  that continues a story from the words you give it.
