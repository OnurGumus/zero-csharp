# Zero C# WASM Previews

Enable `zeroWasm.previews` in the VS Code workspace and debug a C# page with
Chrome and the WebAssembly DWARF Debugging extension. **WASM Values** appears
in Run and Debug for frames with primitive arrays or spans. It shows up to
256 UTF-16 code units or 64 numbers. Expand a row for individual elements.

Build the page with `ZeroWasmDebug=true` using the SDK in this repository.

## Install locally

From the repository root, run the following with Node 24 and VS Code on PATH.

```sh
cd sdk/vscode-wasm
node --test preview.test.js
mkdir -p ../feed
npx --yes @vscode/vsce@4.1.0 package --no-dependencies --allow-missing-repository --out ../feed/zero-wasm-previews.vsix
code --install-extension ../feed/zero-wasm-previews.vsix
```

For a workspace other than TodoMVC, set `"zeroWasm.previews": true` in
`.vscode/settings.json`. The extension reads the selected Chrome frame's
locals and parameters via the debug adapter. It reads the length of each
supported variable and a bounded prefix of the underlying data. A span's
first element is located with the DWARF evaluator. No code is injected into
the page and no runtime helpers are needed. Unsupported types retain their
normal Variables display.
