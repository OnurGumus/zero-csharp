---
title: Run a language model
index: 6
---

# Run a language model

A language model is a program that continues a text. You give it the beginning of a story, and it writes the rest, one word at a time. On this page you build such a program in C# and see how it works.

The model is stories260K. It is very small: about 260,000 parameters, where the models behind chat services have billions. It was trained only on children's stories. In return, it is just 1 MB, and is compiled into the program. So the program needs no files and no network, and runs on Linux, macOS, Windows, a Raspberry Pi Pico 2 and even DOS on a 386. You can also [try it in your browser](../../get-started/browser.html).

## Tell a story

A template makes a project with the program and the model in it:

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

`-c Release` matters here. Without it, `dotnet run` makes a Debug build, which isn't optimized and is about half as fast.

Why does the story end with a single `L`? The program stops after 64 tokens. A **token** is a piece of a word, and the 64 ran out in the middle of one. "Once upon a time" and a start token that isn't printed are counted too.

You get the same story every time, on every machine, because the program always takes the most likely next token. For a different story, let it choose by chance, and give it another beginning:

```bash
dotnet run -c Release -- -t 0.8 -s 7 -i "The dragon"
```

Everything after `--` goes to the program. These are its options:

| Option | What it does | Without it |
|---|---|---|
| `-n 200` | How many tokens to make, including the beginning | 64 |
| `-i "The dragon"` | The beginning of the story | `"Once upon a time"` |
| `-t 0.8` | Choose tokens by chance. A higher number gives more surprising stories | 0, always the most likely (0.8 with `-c`) |
| `-p 0.9` | With `-t`: choose only among the most likely tokens | 0.9 |
| `-s 7` | The seed for the random numbers. The same seed gives the same story | 42 |
| `-c` | Take turns with the program | |
| `-e` | With `-c`: print each line that was read, for input from a file | |
| `-v` | Print the number of each token after its text | |

To build the program for another system, name the [target](../../reference/glossary.html#target), for example `dotnet build -p:ZeroTarget=win-x64`.

## Take turns

With `-c`, you write a line, the program continues the story, and then it is your turn again:

```bash
dotnet run -c Release -- -c
```

```text
Tell a story together: type a line, and the model continues it.
An empty line lets it go on by itself; end of input stops.
> Tom found a tiny robot in the garden.
 He liked to go on adventures with his mom. Every day, he would play a game with his dolls, running, jump,
> The robot said hello.

Tom was scared and started to cry.
```

To stop, end the input: press Ctrl-D, or on Windows Ctrl-Z and Enter.

Don't expect answers to questions. The model has only learned to continue stories, so a question becomes the beginning of one.

## How a model writes text

The program works in a loop, with one token per round:

```text
 token so far -> the model -> a score for each of the 512 tokens it knows
                                        |
                                        v
                              the sampler picks one
                                        |
          the picked token is printed, and goes in at the next round
```

The rest of the page follows this loop through the code. Three types of the library do the work: `Llama` is the model, `LlamaSampler` picks tokens, and an [arena](../../reference/glossary.html#arena) holds the memory they need. An arena is a block of memory that a program takes pieces from, and frees in one step.

### Load the model

The project refers to a package, `ZeroCSharp.Stories260K`, that contains the model as two arrays of bytes. `Llama.Create` takes both:

<!-- sample: samples/Llama.cs create -->
```csharp
Arena arena = Arena.Create(64 * 1024, "llama", throwOnOutOfMemory: true);
// Room for the tokens this run makes: -n of them, or all the model
// allows when taking turns.
int positions = turns ? 0 : steps;
Llama llama = Llama.Create(
    Stories260K.Model, Stories260K.Tokenizer, arena, positions);
```

The model's numbers aren't copied. The program reads them where they are, inside its own file. Only what changes while the model runs is in the arena. `llama.IsCreated` is `false` if the bytes aren't a valid model.

The last argument, `positions`, is how many tokens the run will use. 0 means as many as the model allows, which is 512. It decides how much memory the program needs, because the model keeps notes about every token so far:

| Positions | Memory for the notes |
|---|---|
| 512 | 655 KB |
| 64 | 82 KB |

These notes are called the key/value cache. So ask only for what you need. That is how the program fits on a Raspberry Pi Pico 2, which has 520 KB of memory.

### Make one token after the other

`Forward` runs the model for one token. The result is a score for each token the model knows, a higher one for a more likely token. In models these scores are called logits:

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

- As long as the beginning isn't used up, the next token comes from there, and the scores are ignored. The model still has to see those tokens.
- After that, `sampler.Sample` picks the next token from the scores.
- `llama.Decode` turns a token into text, as UTF-8 bytes, and `Out.WriteUtf8` prints them.
- Token 1 is the start of a story. The comment calls it BOS, "beginning of sequence". When the model picks it, this story is over.

`Forward` returns a pointer to its own memory and uses the same memory in the next call. So the scores must be read before the next `Forward`, which is what the `SAFETY` comment says. The loop makes no new objects, however long the story gets.

### Choose the next token

`LlamaSampler.Create(vocabSize, temperature, topP, seed, arena)` makes the sampler. Two numbers control it:

- **Temperature** (`-t`). At 0, it takes the token with the highest score. Above 0, it picks by chance, and likely tokens come up more often. The higher the number, the better the chances of the unlikely ones.
- **Top p** (`-p`). Even unlikely tokens come up sometimes, and one odd word can spoil a story. With 0.9, the sampler takes the most likely tokens until their probabilities add up to 0.9, and picks only among those.

### Continue after your line

When you take turns, the model still has its notes about the whole story, so the program only has to feed it your new line. The first loop below does that and ignores the scores. The second loop lets the model write until it has ended two sentences or made 48 tokens:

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

When the story reaches 512 tokens, or the model ends it, a new one begins.

## Use another model

The code works with any model in the format of [llama2.c](https://github.com/karpathy/llama2.c), a small project by Andrej Karpathy. Such a model is two files: the model and its tokenizer, which is the list of tokens. Pass their bytes to `Llama.Create` in place of `Stories260K.Model` and `Stories260K.Tokenizer`. They can also come from files that you read into an arena. They only have to stay in memory as long as you use the model.

## Where it runs

| Machine | Does it run? |
|---|---|
| Linux, macOS, Windows, Android, iOS, UEFI | Yes |
| WebAssembly | Yes, also [in your browser](../../get-started/browser.html) |
| Raspberry Pi Pico 2 | Yes, with fewer positions |
| DOS | Yes. An emulated 386 makes 64 tokens in a few seconds |
| Commodore 64 | Not this program. Another one runs the same model, with a memory expansion ([Build for the C64](../../platforms/c64/build-for-c64.html)) |
| Arduino Uno R4 | No |

## What is inside `Forward`

You don't need this to use the model. It is for readers who know how such models work.

The calculation is the one of llama2.c. Each layer has RMS normalization, attention with rotary position encoding and grouped key/value heads, and a SwiGLU feed-forward block. Nearly all the time goes into matrix-vector products, softmax and similar functions. They are the library's [math kernels](use-simd.html#use-the-math-kernels), which calculate several numbers at once on processors that can. On x64 you [turn on](use-simd.html#name-an-instruction-set-in-the-project) the fast versions in the project.

The tokenizer starts with one token per character, or per byte if there is no token for the character. Then it joins the neighbours with the best score, again and again, until nothing can be joined.

The story that the program tells without options was compared token by token with the result of a separate implementation in Python.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The engine is `lib/Llama.cs`, and the program `samples/Llama.cs`, which is also the template's `Program.cs`. `build.sh` compiles `models/stories260K.bin` and `models/tok512.bin` into the program, and builds the sample with SIMD turned on.

```bash
./build.sh Llama
./run.sh Llama                              # "Once upon a time", always the same story
./run.sh Llama -t 0.8 -s 7 -i "The dragon"  # words picked by chance
./run.sh Llama -c                           # take turns
```

`test.sh` checks the story without options, which is the same on every target.
