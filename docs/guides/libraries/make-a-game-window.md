---
title: Make a game window
index: 5
---

# Make a game window

A game needs a window to draw in, and it needs to know which keys are pressed. The package
`ZeroCSharp.SDL3` gives a C# program both. It uses [SDL 3](https://libsdl.org), a C library that
many games are built on, which works on Windows, macOS and Linux.

On this page you make a program that opens a window with a square in it, which you move with the
arrow keys. Then you see how its code works, and how to give the program to other people. The
program is a small native one that needs no .NET. If you haven't built one before, start with
[Your first program](../../get-started/install-with-dotnet.html).

## Install SDL

| Your system | What to do |
|---|---|
| Windows x64 | Nothing. SDL's `SDL3.dll` is in the package, and the build copies it next to your program |
| macOS | `brew install sdl3` |
| Debian 13, Ubuntu 25.04, or newer | `sudo apt install libsdl3-dev` |
| Fedora 41 or newer | `sudo dnf install SDL3-devel` |
| Ubuntu 24.04, Debian 12 | They have no package of SDL 3, so [build it from its source](#build-sdl-from-its-source) |

## Make the program

The project template `zerosdl` has the whole program. Install the templates once, make a project
and run it:

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zerosdl -o Game
cd Game
dotnet run
```

A window opens with an orange square. Move it with the arrow keys. Press Escape or close the
window to end the program.

The project file has one line more than an ordinary project, which adds the package:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ZeroCSharp.SDL3" Version="0.29.0" />
  </ItemGroup>
</Project>
```

## How the program works

The program has three parts. It opens the window, then it repeats the same steps for every
picture until the player ends it, and then it closes the window.

### Open the window

<!-- sample: sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs open -->
```csharp
if (!SDL.Init(InitFlags.Video))
    return Fail("SDL_Init failed: ");
Window window = SDL.CreateWindow("Zero C# and SDL 3"u8, 640, 480);
if (window.IsNull)
    return Fail("no window: ");
Renderer renderer = SDL.CreateRenderer(window);
if (renderer.IsNull)
    return Fail("no renderer: ");
SDL.SetRenderVSync(renderer, 1);
```

`SDL.Init` starts SDL. `CreateWindow` opens a window of 640 by 480 pixels. The **renderer** is
SDL's object for drawing in that window.

Each of these can fail, for example when the machine has no display. They don't throw. `Init`
returns `false`, and the window or renderer says `IsNull`. `Fail` is a small method of the
program that prints its text, then the reason from `SDL.GetError()`, and ends the program.

`"..."u8` is text stored as UTF-8 bytes, which is the form that SDL takes. The last line turns on
**vsync**: showing a picture then waits until the display is ready for it. Without it the program
would draw as fast as it could, and the square would move much too fast.

### Read the keyboard

A game draws a new picture many times a second. Each picture is called a frame, and the loop runs
once for each. It starts by asking what the player did:

<!-- sample: sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs loop -->
```csharp
float x = 300, y = 220;
bool running = true;
int frame = 0;
while (running && frame != frames)
{
    while (SDL.PollEvent(out Event e))
    {
        if (e.Type == EventType.Quit)
            running = false;
        if (e.Type == EventType.KeyDown
            && e.Scancode == Scancode.Escape)
            running = false;
    }
    if (SDL.IsKeyDown(Scancode.Left)) x -= 4;
    if (SDL.IsKeyDown(Scancode.Right)) x += 4;
    if (SDL.IsKeyDown(Scancode.Up)) y -= 4;
    if (SDL.IsKeyDown(Scancode.Down)) y += 4;
```

There are two ways to ask, for two purposes:

- **Events** are for things that happen once. SDL keeps a list of them, and `PollEvent` takes the
  next one until the list is empty. Here two events end the program: `Quit`, when the window is
  closed, and Escape going down.
- **`IsKeyDown`** says whether a key is held down now. It is for movement, which goes on as long
  as the player holds the key. Here the square moves 4 pixels in each frame.

`frames` is -1 in normal use, so `frame != frames` stays true. It is for
[tests](#test-it-without-a-display).

### Draw the frame

<!-- sample: sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs draw -->
```csharp
    SDL.SetRenderDrawColor(renderer, 24, 24, 40);
    SDL.RenderClear(renderer);
    SDL.SetRenderDrawColor(renderer, 240, 180, 40);
    SDL.RenderFillRect(renderer, new FRect(x, y, 40, 40));
    SDL.RenderPresent(renderer);
    frame++;
}
```

The first two lines fill the window with dark blue, which also removes the square of the last
frame. The next two draw the square, 40 by 40 pixels, at its new place. All of this happens in
memory. The player sees it when `RenderPresent` shows the finished picture.

### Close the window

After the loop, the program gives back what it took from SDL:

<!-- sample: sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs close -->
```csharp
SDL.DestroyRenderer(renderer);
SDL.DestroyWindow(window);
SDL.Quit();
```

### Show the score without using more memory

The loop creates no objects. `Event` and `FRect` are structs, and so are the window and the
renderer. That matters because nothing collects garbage in this kind of program, so a loop that
makes objects needs more and more memory ([Memory without a GC](../../memory/index.html)).

Text is where this usually goes wrong. Suppose you show the score in the window's title in every
frame. `Encoding.UTF8.GetBytes($"Score {score}")` creates a string and an array each time, 220
bytes. At 60 frames a second, that is about 47 MB in an hour. This method creates nothing. It
needs `using System.Text;`:

```csharp no-sample
static void ShowScore(Window window, int score)
{
    Span<char> text = stackalloc char[32];
    "Score ".CopyTo(text);
    score.TryFormat(text[6..], out int digits);

    Span<byte> title = stackalloc byte[32];
    int size = Encoding.UTF8.GetBytes(text[..(6 + digits)], title);
    SDL.SetWindowTitle(window, title[..size]);
}
```

`stackalloc` makes a small buffer that disappears when the method returns. `TryFormat` writes the
digits into it, and `GetBytes` turns the text into the bytes that SDL takes. In 100 frames that
called it, the program's memory grew by 0 bytes.

## What the package has

Each method is SDL's function of the same name, without the `SDL_` in front. So SDL's own
documentation explains them all.

| Area | Methods and types |
|---|---|
| Start and stop | `Init`, `Quit`, `GetError` |
| Windows | `CreateWindow`, `DestroyWindow`, `SetWindowTitle`; `Window`, `WindowFlags` |
| Drawing | `CreateRenderer`, `DestroyRenderer`, `SetRenderVSync`, `SetRenderDrawColor`, `RenderClear`, `RenderFillRect`, `RenderRect`, `RenderLine`, `RenderPresent`; `Renderer`, `FRect` |
| Keyboard and mouse | `PollEvent`, `IsKeyDown`; `Event` (`Type`, `Scancode`, `Down`, `Repeat`, `X`, `Y`, `Button`), `EventType`, `Scancode` |
| Time | `GetTicks`, `Delay` |

<a id="bindings-for-another-c-library"></a>
<a id="the-imports"></a>
<a id="linking-zerolinklibrary"></a>

SDL can do much more, such as pictures, sound and game controllers. The package doesn't have
those functions yet, but you can declare the ones you need in your own project. [Write bindings
for a C library](call-c-libraries.html#write-bindings-for-a-c-library) shows how, with this package as its example.

<a id="ship-it"></a>

## Give the program to other people

```bash
dotnet publish
```

This makes a Release build in the folder `bin/Release/zero03/publish/`. On Windows, `SDL3.dll` is
in that folder too, so give people the whole folder. On Linux and macOS, everyone who runs the
program needs SDL 3 installed, as you did.

**You can build the Windows program on any system,** and you don't need SDL installed for it,
because the package has the Windows files:

```bash
dotnet publish -p:ZeroTarget=win-x64
```

**For Linux or macOS from another system,** the build needs SDL's library file from that system.
Copy it into a folder, and name the folder in the property `ZeroLibraryPath` ([Build for another
machine](call-c-libraries.html#build-for-another-machine)).

**For Windows on arm64,** the package has no SDL. You would need SDL's own `SDL3.lib` for arm64
in `ZeroLibraryPath`, and its `SDL3.dll` next to the program. Nobody has tried this yet.

<a id="run-it-without-a-display"></a>

## Test it without a display

A test server has no display, so the window can't open there. SDL can pretend to have one. You
choose that with an environment variable, and the template's option `--frames 30` ends the
program after 30 frames:

```bash
SDL_VIDEO_DRIVER=offscreen dotnet run -- --frames 30                          # Linux
SDL_VIDEO_DRIVER=dummy SDL_RENDER_DRIVER=software dotnet run -- --frames 30   # Windows, macOS
```

```text
30 frames, square at 330,220
```

Nobody presses a key in a test, so with `--frames` the program moves the square to the right by 1
pixel per frame. It started at 300, and 330 shows that the loop ran.

These lines are for a shell such as bash. In PowerShell, set the variables first, with
`$env:SDL_VIDEO_DRIVER = "dummy"` and `$env:SDL_RENDER_DRIVER = "software"`. On macOS `offscreen`
doesn't work, because it needs OpenGL, which it can't get there.

<a id="what-to-watch-out-for"></a>
<a id="where-a-library-is-found"></a>

## When the build doesn't find SDL

```text
error ZERO010: The C library 'SDL3' (ZeroLinkLibrary) wasn't found for osx-arm64:
looked for libSDL3.tbd or libSDL3.dylib in /opt/homebrew/lib, /usr/local/lib.
```

Install SDL as shown above. If it is in another folder, name that folder:

```bash
dotnet build -p:ZeroLibraryPath=/path/to/the/folder
```

[Where the build looks for a library](call-c-libraries.html#where-the-build-looks-for-a-library)
lists the folders for every target.

### Build SDL from its source

Ubuntu 24.04 and Debian 12 have no package of SDL 3. Install the packages that [SDL's guide for
Linux](https://wiki.libsdl.org/SDL3/README-linux#build-dependencies) lists for your distribution.
Then get SDL, build it and install it:

```bash
git clone --depth 1 -b release-3.4.20 https://github.com/libsdl-org/SDL
cmake -S SDL -B SDL/build -DCMAKE_BUILD_TYPE=Release
cmake --build SDL/build
sudo cmake --install SDL/build && sudo ldconfig
```

If the second line stops, it says which package is missing. The result goes to `/usr/local/lib`,
where the build looks for it.
