---
title: Write programs with Codex or Claude Code
index: 13
---

# Write programs with Codex or Claude Code

An assistant wrote a loop that used `Console.ReadLine()` to read a million
lines. The totals were right, but the program needed 274 MB. In native
Zero, the strings [stay on the heap](../concepts/memory.html) even after
the loop drops them. Reusing a buffer with `In.ReadLine` brought that
down to 1.7 MB in the same test with SDK 0.17.0.

The `zero-csharp` skill helps an assistant choose where to allocate, handle a
failure and test a native build. It includes separate guides to lifetimes,
target-specific commands and APIs. The assistant reads each guide as needed.

## Follow tool updates

The `skill` command was added to the [compatibility checker](../from-dotnet/check-compatibility.html)
after 0.27.0. Check `dotnet zero --help` for `skill` before setting up
the loader. If the latest package still lacks the command, use the
[standalone plugin](#use-the-claude-code-marketplace) in Claude Code or
point Codex at the [skill in the repository](https://github.com/OnurGumus/zero-csharp/tree/master/plugins/zero-csharp/skills/zero-csharp).

Install the tool once. If you already have it, use
`dotnet tool update --global ZeroCSharp.Check` instead.

```bash
dotnet tool install --global ZeroCSharp.Check
dotnet zero skill
```

The second command prints the directory containing `SKILL.md`. That path
changes with the version. To follow updates, run the line for each
assistant you use. These commands work in Bash and PowerShell.

```bash
dotnet zero skill install "$HOME/.agents/skills"  # Codex
dotnet zero skill install "$HOME/.claude/skills"  # Claude Code
```

Each command writes a small `zero-csharp/SKILL.md` under the directory
you supplied. It tells the assistant to ask the global tool where the
current skill lives at the start of each Zero task. Running the same
command again leaves an identical file alone. If you have your own
`zero-csharp/SKILL.md`, the installer stops and leaves your file in place.

When a new version arrives, update the tool once for both assistants.

```bash
dotnet tool update --global ZeroCSharp.Check
```

Check `dotnet zero --version` and `dotnet zero skill` to see which version
and directory the tool uses. Start a fresh session and ask the assistant
to use `zero-csharp` to review a loop for native heap growth. The tool
update leaves your project's `ZeroCSharp.Sdk` version unchanged.

## Use the Claude Code marketplace

If you prefer to update through the marketplace, skip the Claude Code
loader above and install the standalone plugin in Claude Code.

```text
/plugin install zero-csharp --marketplace OnurGumus/zero-csharp
```

On a Claude Code older than 2.1.275, add the marketplace first:

```text
/plugin marketplace add OnurGumus/zero-csharp
/plugin install zero-csharp@zero-csharp
```

From a shell, the same is `claude plugin marketplace add OnurGumus/zero-csharp`, then
`claude plugin install zero-csharp@zero-csharp`. In the Claude desktop app,
**Customize > Plugins > Add marketplace** takes the same `OnurGumus/zero-csharp`.

To offer the plugin to everyone who clones your project, put both the marketplace and the plugin
in the project's `.claude/settings.json`. Claude Code asks each of them to install it once they
trust the folder:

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

Claude Code uses the plugin when a project uses `ZeroCSharp.Sdk` or you ask
for a zero-mode program. Use `/zero-csharp:zero-csharp` to start it by name.

The plugin updates independently of the .NET tool. Use
`/plugin marketplace update zero-csharp` or turn on auto-update under
**/plugin > Marketplaces**.
