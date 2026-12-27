---
title: Write a C64 game
index: 3
---

# Write a C64 game

This page goes through `Paddles`, a complete game for the Commodore 64. It is a paddle-and-ball game:
you play against the computer, and the first to reach 7 points wins. The game exists in
[C#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Paddles.cs) and in
[F#](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Paddles.fs), one file each.

<a id="a-game"></a>

<video controls preload="none" poster="../../img/c64-paddles.jpg" style="width:100%;max-width:720px;border-radius:8px" aria-label="Paddles running in VICE, with its music">
  <source src="../../img/c64-paddles.mp4" type="video/mp4" />
</video>

The video shows the title screen, the computer playing itself, and a point being scored. It was
recorded in VICE with the C64's own sound. The C64's sound chip can play three notes at once: the tune
uses the second and the third voice, and the sound effects the first.

The page is about one problem that every game on this machine has. The game runs 50 times a second,
and a C64 program has no garbage collector: memory that you allocate stays allocated until the
program ends. If each frame allocates only 24 bytes, that is 70 KB a minute, and the machine has less
than that in all. So **the code that runs every frame must not allocate**. The sections below show
the game's main loop and how its types avoid allocating.

## Try it

Copy the file into a project ([Build for the Commodore 64](build-for-c64.html) shows how to make
one) in place of `Program.cs` or `Program.fs`, build it, and open the `.prg` in VICE.

| Key | What it does |
|---|---|
| SPACE | starts a match |
| W and S, or a joystick in port 2 | move your paddle, the left one |
| M | turns the music on or off |
| Q | goes back to BASIC |

If you press nothing on the title screen for ten seconds, the computer plays against itself.

## Say what can happen in a frame

In one frame the ball can fly on, hit a wall, hit a paddle, or leave the field, which gives somebody
a point. The game describes that as a **union**: a type whose value is always one of a few named
cases. A second union says who moves a paddle, a person or the computer.

<!-- sample: samples/Paddles.cs unions -->
```csharp
// Who moves a paddle, and how fast.
readonly record struct Human(int Speed);
readonly record struct Computer(int Speed);
union Controller(Human, Computer);

// What a frame of play led to.
readonly record struct InPlay();
readonly record struct HitWall();
readonly record struct HitPaddle(Side Side);
readonly record struct Scored(Side By);
```

<div class="fs-alt"></div>

<!-- sample: samples/Paddles.fs unions -->
```fsharp no-check reason="a C64 sample: the repository's tests build and run it"
// Who moves a paddle, and how fast.
[<Struct>]
type Controller =
    | Human of humanSpeed: int
    | Computer of computerSpeed: int

// What a frame of play led to. A struct union keeps its case and fields in
// the value itself, so the 50 outcomes a second are never allocated (zero
// mode never frees memory). C# had to write this one out by hand.
[<Struct>]
type Outcome =
    | InPlay
    | HitWall
    | HitPaddle of paddle: Side
    | Scored of by: Side
```

<div class="lang-text" data-lang="csharp">

`Controller` is an ordinary C# `union`. The second union, `Outcome`, has the four cases `InPlay`,
`HitWall`, `HitPaddle` and `Scored`. It isn't declared here because an ordinary `union` would
allocate, and there is one outcome in every frame. [Below](#a-union-that-doesnt-allocate) is how it is
written instead.

</div>

<div class="lang-text" data-lang="fsharp">

`[<Struct>]` matters here. Without it, every `HitPaddle` and `Scored` would be a new object. With it,
the case and its number are stored directly in the variable, so nothing is allocated.

</div>

## The main loop

The loop waits for the next frame, puts the paddles and the ball where they belong, looks at the
keyboard, and then moves the game on by one step. `match.Step` returns the outcome, and the `switch`
decides which sound to play and whether the match is over. This is the C# version:

<!-- sample: samples/Paddles.cs play -->
```csharp
// Plays the match until someone wins (returns true) or a key stops it:
// Q always, any key in a demo (returns false).
static bool Play(ref Match match, Controller left, Controller right, bool demo,
    int maxFrames = int.MaxValue)
{
    Screen.DrawCourt(match.Score);
    int pause = 50;    // a second before each serve
    for (; match.Frames < maxFrames; match.Frames++)
    {
        Screen.NextFrame();
        Screen.Place(match);
        int key = C64.ReadKey();
        if (key == 'm')
            Music.Toggle();
        else if (key == 'q' || (demo && key != 0))
            return false;
        if (pause > 0)
        {
            pause--;
            continue;
        }

        Outcome outcome = match.Step(left, right);
        if (!match.OnField)
            match.Strays++;
        switch (outcome)
        {
            case HitWall:
                Sound.Play(Effect.Wall);
                break;
            case HitPaddle:
                Sound.Play(Effect.Paddle);
                break;
            case Scored(var side):
                match.Score = match.Score.For(side);
                Screen.ShowScore(match.Score);
                Sound.Play(Effect.Point);
                if (match.Score.Winner is not null)
                    return true;
                match.Serve(towards: side.Opposite);
                pause = 50;
                break;
        }
    }
    return true;
}
```

- `pause` holds the ball still for 50 frames, one second, before each serve.
- `C64.ReadKey` doesn't wait, so the game goes on while no key is pressed.
- The paddles and the ball are sprites, so `Screen.Place` only sets three positions
  ([Show a sprite](draw-on-the-c64.html#show-a-sprite)).
- `Match` is a struct, passed with `ref`, so the method changes the caller's match and copies nothing.

The F# version has the same steps in a recursive function, `playOn`. The compiler turns that recursion
into a loop.

## A union that doesn't allocate

<div class="lang-text" data-lang="fsharp">

In F#, `[<Struct>]` on the union is all it takes, as shown above. C# has no such attribute for a
`union`, so the C# version of the game has to write the struct by hand.

</div>

<div class="lang-text" data-lang="csharp">

`union Outcome(InPlay, HitWall, HitPaddle, Scored)` would keep its case in a field of type `object`.
To put a struct such as `HitWall` in an `object` field, .NET has to make an object around it, which is
called boxing. That is the 24 bytes a frame from the start of this page.

`Controller` can stay an ordinary union, because the game makes two of them at the start and never
again. `Outcome` is written out by hand. It is a struct with one field for the case and one for the
side:

<!-- sample: samples/Paddles.cs struct-union -->
```csharp
// Outcome is a union too, written out by hand. `union Outcome(InPlay, ...)`
// would keep its case in a field of type object, so each of the 50 outcomes
// a second would be boxed, and zero mode never frees a box. This one keeps
// the case in its own fields. The compiler takes it for a union all the
// same: `return new HitWall();` goes through a constructor, and a switch
// through TryGetValue, so nothing is allocated.
[Union]
readonly struct Outcome : IUnion
{
    enum Case : byte { None, InPlay, HitWall, HitPaddle, Scored }

    readonly Case _case;
    readonly Side _side;    // HitPaddle's Side, Scored's By

    public Outcome(InPlay value) => _case = Case.InPlay;
    public Outcome(HitWall value) => _case = Case.HitWall;
    public Outcome(HitPaddle value) =>
        (_case, _side) = (Case.HitPaddle, value.Side);
    public Outcome(Scored value) => (_case, _side) = (Case.Scored, value.By);

    public bool HasValue => _case != Case.None;

    public bool TryGetValue(out InPlay value)
    {
        value = new();
        return _case == Case.InPlay;
    }

    public bool TryGetValue(out HitWall value)
    {
        value = new();
        return _case == Case.HitWall;
    }

    public bool TryGetValue(out HitPaddle value)
    {
        value = new(_side);
        return _case == Case.HitPaddle;
    }

    public bool TryGetValue(out Scored value)
    {
        value = new(_side);
        return _case == Case.Scored;
    }


    // What IUnion asks for. It boxes; nothing in the game calls it.
    public object? Value => _case switch
    {
        Case.InPlay => new InPlay(),
        Case.HitWall => new HitWall(),
        Case.HitPaddle => new HitPaddle(_side),
        Case.Scored => new Scored(_side),
        _ => null,
    };
}
```

The rest of the game doesn't notice the difference. The `[Union]` attribute tells the compiler that
this struct is a union, so `return new HitWall();` still works: it calls the constructor that takes a
`HitWall`. A `switch` over an `Outcome` calls the `TryGetValue` methods.

</div>

## Check that playing allocates nothing

It is easy to add an allocation to such a loop later without noticing. So the game tests itself: type
`T` at the title screen, and the computer plays one match against itself. The match is the same every
time. Before and after it, the program reads `GC.GetTotalAllocatedBytes()`, which counts the bytes
allocated so far, and it reports a failure if the number has grown. It also checks that somebody won
and that nothing left the field. The project's tests run the game this way.

You can do the same in your own program with that one call.

See also: [Draw and read keys on the C64](draw-on-the-c64.html), [Fit in 50 KB](fit-in-50-kb.html)
and [Test memory usage](../../memory/checks/test-memory-usage.html).
