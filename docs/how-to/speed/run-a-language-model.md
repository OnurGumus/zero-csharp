---
title: Run a language model
index: 4
---

# Run a language model

You give the program the start of a story, and it writes the rest, one word at a time. The
model is stories260K: about 260,000 parameters, trained on children's stories. It is compiled
into the program, so the program needs no files and no network. The same program runs on
Linux, macOS, Windows, a Raspberry Pi Pico 2, DOS on a 386, UEFI and
[in your browser](../../get-started/browser.html).

## Make the program

A template makes a project with the model and the program in it:

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zerollama -o Story
cd Story
dotnet run -c Release
```

```text
Once upon a time, there was a little girl named Lily. She loved to play outside in the park. One day, she saw a big, red ball. She wanted to play with it, but it was too high.
L
```

That is 64 tokens (pieces of words) in all, counting "Once upon a time" and a start token that
isn't printed. It stops at 64 even in the middle of a word, which is the `L` at the end. By
default the program always picks the likeliest next token, so it tells this same story every run,
on every machine.

The program takes these options after `--`:

| Option | Does | Default |
|---|---|---|
| `-n 200` | how many tokens to make, the prompt's included | 64 |
| `-i "The dragon"` | the start of the story | `"Once upon a time"` |
| `-t 0.8` | pick words by chance; higher is more surprising | 0, the likeliest word (0.8 with `-c`) |
| `-p 0.9` | with `-t`, pick only among the likeliest words | 0.9 |
| `-s 7` | the random seed for `-t`, so a story can be repeated | 42 |
| `-c` | take turns telling a story with it | |
| `-e` | with `-c`, print each line read, for turns from a file | |
| `-v` | print the token ids too | |

```bash
dotnet run -c Release -- -t 0.8 -s 7 -i "The dragon"
dotnet build -p:ZeroTarget=win-x64      # the same program for Windows
```

`dotnet run` without `-c Release` builds Debug, which isn't optimized and tells stories at
about half the speed. The project's `.vscode` folder debugs it in VS Code
([Debug a program](../errors/debug-a-program.html)).
[Install with dotnet](../../get-started/install-with-dotnet.html) covers the SDK itself.

## What is in the project

The project file references one package, `ZeroCSharp.Stories260K`, which holds the model as
two byte arrays, `Stories260K.Model` and `Stories260K.Tokenizer`. The program is about
1.1 MB, and 1 MB of that is the model. The code that runs the model, `Llama` and
`LlamaSampler`, is in the SDK's library.

The model is in the format of Andrej Karpathy's llama2.c: a model file and a tokenizer file.
To use another model of that format, pass its bytes to `Llama.Create` in place of
`Stories260K.Model` and `Stories260K.Tokenizer`.

## Load the model

`Llama.Create` takes the model and the tokenizer as byte spans and reads them where they
are. The weights are never copied. What the model works in while it runs comes from an
[arena](../../concepts/glossary.html#arena), a block of memory the program takes pieces
from and frees all at once:

<!-- sample: samples/Llama.cs create -->
```csharp
Arena arena = Arena.Create(64 * 1024, "llama", throwOnOutOfMemory: true);
// Room for the tokens this run makes: -n of them, or all the model
// allows when taking turns.
int positions = turns ? 0 : steps;
Llama llama = Llama.Create(
    Stories260K.Model, Stories260K.Tokenizer, arena, positions);
```

The last argument is how many positions (tokens) the run will use; 0 means all the model
allows, 512 for this one. The spans can be anything that stays in place while the model is
used. Here they are byte arrays compiled into the program; a file read into an arena works
the same way.

`llama.IsCreated` is false when the model or the tokenizer is malformed.

### How much memory

```text
 the program (1.1 MB)              the arena
 +---------------------+           +---------------------------------+
 | model bytes, 1 MB   | <- read   | activations | key/value cache   |
 | tokenizer bytes     |   in      |             | grows with the    |
 | code                |   place   |             | positions         |
 +---------------------+           +---------------------------------+
```

The key/value cache is the model's memory of the tokens so far, and it is most of the arena:

| Positions | Key/value cache |
|---|---|
| 512, all the model allows | 655 KB |
| 64 | 82 KB |

Asking for only the positions a run needs is what lets the program run on a Raspberry Pi
Pico 2, which has 520 KB of RAM.

## Generate text

Each step runs the model on one token at one position, and gets a score (a logit) for every
token in the vocabulary. While the prompt lasts, the next token is the prompt's. After that,
the sampler picks one. `Decode` turns a token back into its UTF-8 bytes:

<!-- sample: samples/Llama.cs generate -->
```csharp
int token = promptIds[0]; // BOS
for (int position = 0; position + 1 < steps; position++)
{
    unsafe
    {
        // SAFETY: Forward's logits are read before the next call.
        float* logits = llama.Forward(token, position);
        int next = position + 1 < promptCount
            ? promptIds[position + 1]           // still reading the prompt
            : sampler.Sample(logits, llama.VocabSize);
        if (next == 1)
            break; // BOS: the story is over
        Out.WriteUtf8(llama.Decode(token, next));
        if (verbose)
            Console.Write($"[{next}]");
        token = next;
    }
}
Console.WriteLine();
```

Generating allocates nothing: `Forward` works in the buffers `Create` took from the arena,
and `Decode` points into the tokenizer. `Forward` returns a pointer into those buffers, so the
scores must be read before the next call. `Out.WriteUtf8` writes bytes to standard output
([Out and In](../../concepts/glossary.html#out-and-in)).

## Choose how words are picked

`LlamaSampler.Create(vocabSize, temperature, topP, seed, arena)` makes the sampler.

- **Greedy** (`-t 0`, the default): always the likeliest token. The same prompt gives the
  same story every run, on every target.
- **Temperature** (`-t 0.8`): divide the scores by the temperature and pick by chance. Lower
  is safer, higher more surprising.
- **Top p** (`-p 0.9`): with a temperature, pick only among the likeliest tokens whose
  probabilities add up to p, so the unlikely tail never comes up.

`-s` seeds the random numbers, so a sampled story can be repeated.

## Take turns telling a story

With `-c`, you and the model take turns: each line you type joins the story, and the model
adds a sentence or two. An empty line lets it go on by itself; end of input (Ctrl-D) stops.
Without `-t`, words are picked by chance with a temperature of 0.8, since the greedy choice
makes the model repeat itself.

```text
> Tom found a tiny robot in the garden.
 He was very fast and could not pick it up. He wanted to make a big, soft, store, but it was not bad.
> The robot said hello.

Tom was surprised.
```

It isn't a chat. The model was trained only to continue children's stories, so a question
becomes the start of one.

The turns work because the key/value cache keeps every token of the story so far, so each
turn runs only the new tokens. The program encodes your line and feeds its tokens to
`Forward` one at a time, ignoring the scores. Then it is the model's turn: each `Forward`
gives the scores for the next token, the sampler picks one, and `Decode` prints it, until two
sentences have ended or 48 tokens have come out:

<!-- sample: samples/Llama.cs turns -->
```csharp
for (int i = 1; i < count; i++)
{
    // SAFETY: the logits aren't used.
    unsafe { llama.Forward(token, position++); }
    token = ids[i];
}

// The model's turn.
int sentences = 0;
for (int produced = 0; produced < 48 && sentences < 2; produced++)
{
    int next;
    unsafe
    {
        // SAFETY: the logits are sampled before the next Forward.
        float* logits = llama.Forward(token, position++);
        next = sampler.Sample(logits, llama.VocabSize);
    }
    if (next == 1)
    {
        Console.WriteLine();
        Console.WriteLine("(The end. A new story begins.)");
        position = 0;
        token = 1;
        break;
    }
    ReadOnlySpan<byte> piece = llama.Decode(token, next);
    Out.WriteUtf8(piece);
    byte last = piece.Length > 0 ? piece[piece.Length - 1] : (byte)0;
    if (last == '.' || last == '!' || last == '?' || last == '\n')
        sentences++;
    token = next;
}
```

When the story reaches the 512 tokens the model can remember, or the model ends it, a new
story begins.

## Where it runs

It runs on every target but the C64 and the Uno R4.

| Machine | |
|---|---|
| Linux, macOS, Windows, Android, iOS | yes |
| WebAssembly | yes, [in your browser](../../get-started/browser.html) too |
| UEFI | yes |
| Raspberry Pi Pico 2 | yes, with fewer positions (see [How much memory](#how-much-memory)) |
| DOS | yes, on a 386 too: 64 tokens in a few seconds of an emulated 386 |
| Commodore 64 | a program of its own runs the same model from a RAM Expansion Unit ([Build for the C64](../retro/build-for-c64.html#a-language-model)) |
| Arduino Uno R4 | no |

## How it works

The forward pass is llama2.c's: per layer, RMS normalization, attention with rotary position
encoding and grouped key/value heads, then a SwiGLU feed-forward block. The matrix-vector
products, `RmsNorm`, `Softmax` and `Silu` are the library's ready-made kernels
([Use the ready-made kernels](use-simd.html#use-the-ready-made-kernels)), which use SIMD
where the build's instruction set allows
([Name an instruction set in the project](use-simd.html#name-an-instruction-set-in-the-project)).
The tokenizer turns text into tokens the same way as llama2.c: a piece per character,
falling back to bytes, then merging the best-scoring adjacent pair until none is left.

The model's greedy story was checked token for token against an independent Python
implementation of the same algorithm.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The engine is `lib/Llama.cs`, the kernels `lib/Kernels.cs`, and the program
`samples/Llama.cs`, which is also the template's `Program.cs`. `build.sh` compiles
`models/stories260K.bin` and `models/tok512.bin` into the program as byte literals, and
builds the sample with SIMD turned on, like Simd and Kernels.

```bash
./build.sh Llama
./run.sh Llama                              # "Once upon a time", the likeliest word each time
./run.sh Llama -t 0.8 -s 7 -i "The dragon"  # a different start, words picked by chance
./run.sh Llama -c                           # take turns telling a story with it
```

`test.sh` checks the greedy story, which is the same on every target.
