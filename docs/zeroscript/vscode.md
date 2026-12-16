---
title: Edit rules in VS Code
index: 2
---

# Edit rules in VS Code

The extension highlights `.zs` files and checks the current editor
buffer, including unsaved changes. It ships with the standalone interpreter.
For checking and running, install a .NET runtime (8, 10 or 11) and make
`dotnet` available on PATH where the extension runs.

## Install the preview

If you have `zeroscript.vsix`, open **Extensions** in VS Code, choose
**Install from VSIX…** from the **…** menu and select the file.
To build it from this repository with .NET SDK 11 and Node.js 22 or newer,
run these commands from the repository root.

```sh
npm --prefix editors/vscode run package
code --install-extension bin/packages/zeroscript.vsix
```

## Test a price rule

1. Open a new file named `price.zs`. If the status bar shows a different
   language for `.zs`, select **ZeroScript** as the language mode.
2. Type `zsprice` and choose the snippet from the suggestions. Press Tab to
   move through the fields. Keep the defaults.
3. Open the Command Palette and choose **ZeroScript: Run Rule with Inputs**.
   Enter `2500` and then `gold`. The **ZeroScript** output channel shows
   `2000`, the fuel spent and the number of heap words used.
4. Remove the final semicolon. The first compiler error appears in
   **Problems**. Restore the semicolon to clear the error.

The play button runs with `input` set to zero and `text` empty.
**ZeroScript: Check Rule** compiles without running. The snippets
`zsfn` and `zssum` insert a function and a loop. In a source build,
`zsquery` inserts an [array query](language.html#query-integer-arrays).
Hover over `Where`, `Select` or `Sum` for a reminder of its meaning.

## Settings and limits

- `zeroscript.fuel` sets the budget for each run. It defaults to 100,000.
- `zeroscript.liveChecks` controls automatic checks. Turn it off when
  editing rules that rely on fields or functions registered by your
  application. The standalone compiler cannot see those registrations.

In Restricted Mode the extension provides highlighting, snippets and
hover help. Checking and running require a trusted workspace. Use the
[standalone CLI](index.html) to run the same checks in a terminal or CI.
