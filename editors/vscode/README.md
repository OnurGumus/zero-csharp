# ZeroScript for VS Code

Open a `.zs` file or select **ZeroScript** as the language of an untitled
editor. Type `zsprice`, `zsfn`, `zsquery` or `zssum` and select a snippet. Hover over
`input`, `text`, `array` or `fn` for help.

```text
if (text == "gold") { return input - input / 5; }
return input;
```

Use **ZeroScript: Run Rule with Inputs** in the Command Palette. Enter
`2500` and `gold`. The ZeroScript output channel shows the result `2000`,
fuel spent and heap words used. The play button runs with zero and empty
text. **ZeroScript: Check Rule** only compiles. These commands use the
current buffer, including unsaved edits.

## Requirements

The VSIX contains the standalone CLI. Install a .NET runtime (8, 10 or 11)
on the extension host and make sure `dotnet` is on PATH. Only trusted
workspaces enable compilation and execution. In Restricted Mode you can
still use snippets, highlighting and hover help.

Live checks report the compiler's first error in Problems. Standalone
rules can read `input` and `text`. For rules that need your application's
own fields or callbacks, disable `zeroscript.liveChecks` and check them in
the application. Set `zeroscript.fuel` to change the default 100,000 units
per run. Only run rules you trust locally.

## Build from the repository

With the .NET 11 SDK and Node.js 22 or newer, from the repository root:

```sh
npm --prefix editors/vscode test
npm --prefix editors/vscode run package
code --install-extension bin/packages/zeroscript.vsix
```

To run the editor integration test in a temporary profile after building:

```sh
profile=$(mktemp -d)
code --user-data-dir "$profile/data" --extensions-dir "$profile/extensions" \
    --extensionDevelopmentPath="$PWD/editors/vscode" \
    --extensionTestsPath="$PWD/editors/vscode/test/host.js" \
    --disable-extensions --skip-welcome --skip-release-notes --wait
```
