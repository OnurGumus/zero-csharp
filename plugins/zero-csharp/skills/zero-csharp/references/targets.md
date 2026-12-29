# Building and running Zero projects

Use `dotnet build -p:ZeroTarget=NAME`. An explicit native target gets
`bin/Debug/zero03/NAME/`. Omitting the target builds for the host in
`bin/Debug/zero03/`. Build hosts are Linux x64 or arm64, Windows x64
and Apple Silicon Macs. See `docs/platforms/build-for-another-target.md`.

| ZeroTarget | What to run or inspect |
| --- | --- |
| `linux-x64`, `linux-arm64` | Linux executable using glibc |
| `linux-musl-x64`, `linux-musl-arm64` | Static executable for Alpine, scratch or glibc Linux, available in 0.27.0 |
| `win-x64`, `win-arm64` | Windows executable for the selected architecture |
| `osx-arm64` | Apple Silicon executable |
| `iossimulator-arm64` | Console app via `dotnet run` on a Mac with Xcode and a simulator |
| `android-arm64` | Console app via `dotnet run` and adb |
| `uefi-x64`, `uefi-arm64` | Boot the `.efi` with QEMU and OVMF |
| `wasm` | WASI module via wasmtime or browser module with `ZeroWasmModule=page` |
| `c64`, `cx16` | Open the `.prg` in VICE or x16emu respectively |
| `pico2`, `r4` | `dotnet run` uses QEMU. Pico 2 also produces a board-ready `.uf2` |
| `dotnet` | Linux, macOS or Windows (x64, arm64) with .NET SDK 11.0.100 or later. Run `dotnet bin/Debug/net11.0/App.dll` |

List several targets in `<ZeroTargets>linux-musl-x64;win-arm64;wasm</ZeroTargets>`.
Build once, then run or publish one target at a time. Give each publish
its own destination to prevent later builds from replacing earlier outputs.

```bash
dotnet publish -p:ZeroTarget=win-arm64 -o publish/win-arm64
dotnet publish -p:ZeroTarget=linux-musl-x64 -o publish/linux-musl-x64
```

For platform-specific paths in shared code, prefer compile-time feature tests
such as `Mos6502.IsSupported`. Native targets share one IL compilation.
`ZERO` identifies a Zero SDK project and `ZERO_DOTNET` its .NET build.
Use `ZeroDotnetTypes=Net` when sharing .NET's Task, Stream or Socket with
ordinary libraries. Check scheduling and GC behavior on both builds.
See `docs/platforms/build-for-dotnet.md`.

## Templates and special targets

- Use `dotnet new zerolib` for a library, `zeropico` for boards, `zerosdl`
  for an SDL window, `zerollama` for a language model and `zerogpu` for
  GPU kernels. `ZeroGpu=Metal` requires Xcode on Apple Silicon.
  `ZeroGpu=Cuda` targets Linux x64 and ARM64. The template passed on an
  NVIDIA A40 on Linux x64. Run the program on the target GPU to check it.
- `dotnet new zerotodo -o Shopping` creates a WebAssembly client and native
  server sharing rules. Add `-lang 'F#'` for F#. Follow
  `docs/platforms/web/todomvc.md` for the separate client and server builds.
- SDK 0.22.0 and later can build `wasm`. Run a WASI app with
  `dotnet run -p:ZeroTarget=wasm`. For a page, serve the generated files
  over HTTP and exercise the browser callbacks. See
  `docs/platforms/web/build-for-webassembly.md`. A WASI run cannot test the DOM.
- The first WebAssembly, 6502 or microcontroller build downloads extra tools.
  On macOS start Docker first. Linux arm64 lacks the llvm-mos builds for
  C64 and X16. DOS and RISC-V use the repository scripts, e.g.
  `./build.sh --dos Casts` or `./build.sh --riscv`.

## Fitting a program on the C64

Read `docs/platforms/c64/fit-in-50-kb.md` before selecting data structures.
The program, heap and stack share about 50 KB. Measure a Release build.
Inspect the `.prg.elf` with llvm-mos `llvm-nm` for `__heap_start` and
the routines the test should exercise. For a link overflow inspect
`obj/**/bitcode/mos/link.log`.

Prefer fixed buffers with known limits. Growing an arena dictionary leaves
its old tables in the arena. Use `Console.Write` or `Console.WriteLine`
interpolation handlers where available. Falling back to `String.Format`
can pull in tens of kilobytes. Run increasing inputs in VICE and report
the observed capacity. A line containing just the left arrow ends input.
For F# large tables, check ZERO024 and isolate constant arrays in a file
with no other initialization.
