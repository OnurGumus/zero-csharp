---
title: Write programs with Codex or Claude Code
index: 13
---

# Write programs with Codex or Claude Code

AI assistants know .NET well, and that can lead them wrong here. For example, an assistant wrote a loop that
read a million lines with `Console.ReadLine()`. In .NET that is normal. In a zero program, nothing frees the
strings, so [each line stays in memory](../concepts/memory.html), and the program needed 274 MB. With
`In.ReadLine`, which reads every line into the same buffer, it needed 1.7 MB. (Both were measured with SDK
0.17.0.)

The `zero-csharp` skill teaches an assistant such differences. A **skill** is a folder with instructions that the
assistant reads when a task needs them. This one covers memory, errors, the commands for each target, and the
library.

There are two ways to install it. Choose one for each assistant:

| You use | Install it with |
|---|---|
| Claude Code | [the plugin marketplace](#use-the-claude-code-marketplace) |
| Codex, or both assistants | [the `dotnet zero` tool](#follow-tool-updates), when your version has the `skill` command |

<a id="use-the-claude-code-marketplace"></a>

## Install the plugin in Claude Code

Type this in Claude Code:

```text
/plugin install zero-csharp --marketplace OnurGumus/zero-csharp
```

If your Claude Code is older than 2.1.275, use two commands instead:

```text
/plugin marketplace add OnurGumus/zero-csharp
/plugin install zero-csharp@zero-csharp
```

You can do the same from a terminal:

```bash
claude plugin marketplace add OnurGumus/zero-csharp
claude plugin install zero-csharp@zero-csharp
```

In the Claude desktop app, open **Customize > Plugins > Add marketplace** and enter `OnurGumus/zero-csharp`.

Claude Code now uses the skill by itself when a project uses `ZeroCSharp.Sdk`, or when you ask for a zero program. To
start it yourself, type `/zero-csharp:zero-csharp`.

To get a newer version of the plugin later, run `/plugin marketplace update zero-csharp`, or turn on automatic updates
under **/plugin > Marketplaces**.

### Offer the plugin to your whole team

Put this in the file `.claude/settings.json` in your project. When someone opens the project in Claude Code and says
that they trust the folder, Claude Code asks whether to install the plugin:

```json
{
  "extraKnownMarketplaces": {
    "zero-csharp": {
      "source": { "source": "github", "repo": "OnurGumus/zero-csharp" }
    }
  },
  "enabledPlugins": { "zero-csharp@zero-csharp": true }
}
```

<a id="follow-tool-updates"></a>

## Install it with the dotnet tool

The skill is also part of `dotnet zero`, the tool that
[checks whether a .NET project can be ported](../from-dotnet/check-compatibility.html). The advantage is that one update
serves both assistants.

This needs a version of the tool newer than 0.27.0. Install the tool, and look for `skill` in its help:

```bash
dotnet tool install --global ZeroCSharp.Check
dotnet zero --help
```

If you have the tool already, run `dotnet tool update --global ZeroCSharp.Check` instead of the first line. If the help
doesn't mention `skill`, a newer version isn't published yet. Then use the plugin above for Claude Code, and for Codex the
[skill's folder in the repository](https://github.com/OnurGumus/zero-csharp/tree/master/plugins/zero-csharp/skills/zero-csharp).

If it does, run the line for each assistant you use. The commands work in Bash and in PowerShell:

```bash
dotnet zero skill install "$HOME/.agents/skills"  # Codex
dotnet zero skill install "$HOME/.claude/skills"  # Claude Code
```

Each line writes one small file, `zero-csharp/SKILL.md`, in that folder. It doesn't contain the instructions. It tells the
assistant to ask `dotnet zero` where they are, so the assistant always reads the ones that belong to your version of the
tool. If there is already a file of your own with this name, the command stops and doesn't change it. You can run the
command again without harm.

Now start a new session. As a test, ask the assistant to use `zero-csharp` and check a loop in your program for memory
that keeps growing.

To update the skill for both assistants, update the tool:

```bash
dotnet tool update --global ZeroCSharp.Check
```

`dotnet zero --version` shows the version you have, and `dotnet zero skill` the folder with the instructions. The update
doesn't change the version of `ZeroCSharp.Sdk` in your projects.

If you use this way for Claude Code, you don't need the plugin.
