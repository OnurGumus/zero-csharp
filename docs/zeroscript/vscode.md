---
title: Edit rules in VS Code
index: 2
---

# Edit rules in VS Code

The ZeroScript extension for Visual Studio Code colors `.zs` files, shows mistakes while you type, and runs a rule
with inputs that you choose. This page installs it and tries it on a small rule.

[Run ZeroScript from the command line](index.html) explains what ZeroScript is and what a rule looks like.

<a id="install-the-preview"></a>

## Install the extension

To check and run rules, the extension uses .NET. Install a .NET runtime, version 8, 10 or 11, and make sure that the
command `dotnet` works in a terminal. The ZeroScript tool itself is inside the extension.

The extension is a file called `zeroscript.vsix`. If you have the file, open **Extensions** in VS Code, open the
**…** menu, choose **Install from VSIX…** and select it.

If you don't have it, build it from a clone of the
[zero-csharp repository](https://github.com/OnurGumus/zero-csharp). You need the .NET 11 SDK and Node.js 22 or
newer. Run these commands in the root of the repository:

```sh
npm --prefix editors/vscode run package
code --install-extension bin/packages/zeroscript.vsix
```

<a id="test-a-price-rule"></a>

## Write and run a rule

1. Make a new file called `price.zs` and open it. The status bar at the bottom should say **ZeroScript**. If it says
   something else, click on it and choose **ZeroScript**.
2. Type `zsprice` and choose the suggestion with that name. It inserts a rule that gives gold customers a fifth off.
   With Tab you can go through the parts you may want to change. Leave them as they are.
3. Open the Command Palette (Ctrl+Shift+P, or Cmd+Shift+P on a Mac) and choose **ZeroScript: Run Rule with Inputs**.
   Type `2500` for the number and then `gold` for the text. The **ZeroScript** output shows the result `2000`, and how
   much fuel and memory the run used. Fuel is the budget that stops a rule which never ends.
4. Delete the last semicolon. The mistake appears under **Problems**. Put the semicolon back, and it goes away.

You don't have to save the file first. The extension always uses the text that is in the editor.

## More commands

- **The play button** runs the rule with the number 0 and an empty text.
- **ZeroScript: Check Rule** looks for mistakes and doesn't run the rule.
- **`zsfn` and `zssum`** insert a function and a loop, in the same way as `zsprice`.
- **`zsquery`** inserts a [query over an array](language.html#query-integer-arrays). It needs an extension that you built
  from the repository.
- **Point at a word** such as `input`, `text` or `array` to see what it means.

## Settings

| Setting | What it does |
|---|---|
| `zeroscript.fuel` | The budget for each run. It is 100,000 units if you don't change it. |
| `zeroscript.liveChecks` | Whether mistakes are shown while you type. |

Turn `zeroscript.liveChecks` off when a rule uses fields or functions that
[your own program adds](../how-to/libraries/call-your-code-from-a-rule.html). The extension doesn't know your program,
so it would mark them as mistakes.

## If checking or running does nothing

VS Code opens folders it doesn't know in **Restricted Mode**. Then the extension only colors the text, inserts
snippets and shows help. To check and run rules, tell VS Code that you trust the folder.

The [command-line tool](index.html) does the same checks in a terminal, and in an automatic build.
