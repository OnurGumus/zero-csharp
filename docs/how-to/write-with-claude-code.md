---
title: Write programs with Claude Code
index: 13
---

# Write programs with Claude Code

An AI assistant that knows .NET writes zero-mode code the way it writes .NET code, and much of
that compiles and gives the right output while doing something else here. In a test, an
assistant without guidance read input with `Console.ReadLine()` in a loop. The program built and
printed the right totals, but it needed 274 MB for a million lines, because nothing frees those
strings. The same task written with `In.ReadLine` into a buffer needed 1.7 MB. Those numbers come
from a single measurement with SDK 0.17.0, not a sample that CI checks, but the cause is the one
[Memory](../concepts/memory.html) describes: what `new` makes is never freed.

This repository is a [Claude Code](https://claude.com/claude-code) plugin marketplace with one
plugin, `zero-csharp`. Its skill holds the rules the compiler doesn't catch and the commands for
each target, and maps each topic to the page of these docs and the sample to read before writing
code. It reads them from a shallow copy of the repository, which it keeps in
`~/.cache/zero-csharp` and refreshes once a day. Install it in Claude Code:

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

Claude Code uses the skill by itself when a project uses `ZeroCSharp.Sdk` or you ask for a
zero-mode program, and `/zero-csharp:zero-csharp` starts it by name. It needs `git` to fetch the
docs. On Windows its fetch script needs Git Bash or WSL; without them Claude runs `git clone`
itself, or reads this site.

New versions of the plugin come with the marketplace: `/plugin marketplace update zero-csharp`
fetches them, or turn on auto-update for the marketplace under **/plugin > Marketplaces**. The
docs it reads are refreshed by the skill itself, without updating anything.
