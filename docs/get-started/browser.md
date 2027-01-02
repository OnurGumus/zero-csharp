---
title: Try the samples in your browser
index: 4
---

# Try the samples in your browser

You can run real zero programs on this page without installing anything. They are the same programs that the
project's own tests check, built for WebAssembly, a format that every modern browser can run. Most of them
are a few dozen kilobytes. The story model is 1.1 MB, because the numbers it learned are inside the program.

## Pick a sample and run it

Press one of the buttons. The sample runs at once. The page shows the command, what the program printed, and
the program's source code. To run it again in another way, change the text after the program's name (its
arguments), or open **Standard input** and change what the program reads, then press **Run**.

If you don't know where to begin, try **Quiz**. It asks the same questions as the [tutorial](tutorial/index.html).
Here it saves each mistake as a string. The tutorial saves the numbers and formats them at the end.

Choose **LeetCode 75** to run all 75 problems. The source pane shows the test runner.
Open the [LeetCode 75 guide](../guides/leetcode-75.html) to read each solution and find its proof.

<div data-wasm-runner="../wasm/" class="not-prose wasm-runner">
  <div class="runner-picks" role="group" aria-label="Samples">
    <button type="button" data-sample="Llama" data-args="-n 200 -t 0.8 -s 7 -i &quot;The dragon&quot;" data-note="A language model of 260,000 parameters telling a story. Its weights are compiled into the 1.1 MB module. Change the length (-n), the seed (-s) or the start (-i).">Story model</button>
    <button type="button" data-sample="Llama" data-args="-c -s 3" data-stdin="Tom found a tiny robot in the garden.&#10;The robot said hello.&#10;&#10;Then they went home.&#10;" data-note="The same model taking turns: each line of standard input joins the story, and the model continues it. An empty line lets it go on by itself.">Take turns</button>
    <button type="button" data-sample="Quiz" data-stdin="46&#10;seven&#10;5&#10;17&#10;44&#10;&#10;74&#10;" data-note="The tutorial's quiz, answered from standard input: one line per question, and an empty line skips one.">Quiz</button>
    <button type="button" data-sample="WordGroups" data-args="tea coffee tea milk coffee tea" data-note="Group words with System.Linq and show the ones that appear more than once. Try adding milk.">Queries</button>
    <button type="button" data-sample="Records" data-note="Records, anonymous types and the ToString they generate.">Records</button>
    <button type="button" data-sample="Core" data-note="Math, Interlocked, extension members and C# 15 unions.">C# 15</button>
    <button type="button" data-sample="LineSums" data-args="12,8,5 3,oops,4 9,2" data-note="Give each sum as a comma-separated argument. Try fixing oops. Each sum gets a temporary StringBuilder.">Strings</button>
    <button type="button" data-sample="OrderQueue" data-args="2 1 2 3" data-note="Queue tickets 1 to 3 in any order. Repeats count once. Each order gets a temporary list and dictionary.">Collections</button>
    <button type="button" data-sample="LeetCode75" data-note="Run all 75 C# solutions with fixed inputs. A failure prints the problem number.">LeetCode 75</button>
    <button type="button" data-sample="Casts" data-note="Casts, is, as and type patterns.">Casts</button>
    <button type="button" data-sample="CountPrimes" data-args="10000 4" data-note="Count primes with Parallel.For, one part of the range per pass. Change the limit or the number of parts. WebAssembly in a page has one thread, so the loop runs on it.">Threads</button>
    <button type="button" data-sample="SmallTemporary" data-args="temporary-order" data-note="Closing the outer scope first stops the program. Clear the argument to run 1,000 rounds in the right order.">Guards</button>
    <button type="button" data-sample="Tiny" data-note="The smallest program.">Tiny</button>
  </div>
  <p data-sample-note></p>
  <div class="runner-panes">
    <div class="runner-term">
      <label class="term-command"><span aria-hidden="true">$ wasmtime <span data-module-name></span></span>
        <span class="visually-hidden">Arguments</span><input type="text" spellcheck="false"></label>
      <output aria-live="polite"></output>
      <p class="term-status" data-status></p>
      <details class="term-input">
        <summary>Standard input</summary>
        <textarea rows="4" spellcheck="false" aria-label="Standard input"></textarea>
      </details>
      <button type="button" data-run>Run</button>
    </div>
    <figure class="runner-source">
      <figcaption data-source-name>samples/</figcaption>
      <pre><code class="language-csharp" data-source></code></pre>
    </figure>
  </div>
</div>

In **Strings**, `Temporary.Open()` gives each sum its own [temporary scope](../memory/temporary/temporary-scopes.html).
The program releases the builder and strings after printing each result, even when a number is invalid.
In **Collections**, the queue and set last for the whole run. Each order gets a fresh list and dictionary.

The repository builds these examples directly with bflat, where opening a scope requires `unsafe`.
The Zero SDK defines `ZERO`, so it skips that keyword and checks the scope at build time.

<a id="what-the-page-does"></a>

## What works differently here

A program on this page runs inside the browser, so some things that it could do on your computer are missing:

- **No files or folders.** `File.Exists` returns `false`, and opening a file fails. Samples that write
  files don't run here.
- **No environment variables.**
- **One thread.** `Parallel.For` still works, but it runs its passes one after another.

The page gives the program its arguments and its input, and shows its output, its error messages and its exit
code. The functions a WebAssembly program calls for this are a standard named WASI. The page implements the
part that these samples need in one small script, `docs/content/run-wasm.js` in the repository. The samples run
the same way in wasmtime, a program that runs WebAssembly outside a browser.

To build your own program for WebAssembly, see
[Build for WebAssembly](../platforms/web/build-for-webassembly.html). To build one for your own computer, start with
[Your first program](install-with-dotnet.html).
