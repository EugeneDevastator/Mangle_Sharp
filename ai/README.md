# AI documentation

This directory is for **coding agents**, not for the NuGet package.

It contains a small, frozen consumer guide for using `Mangle.Datalog` in another
project. Nothing here is compiled, packed, or shipped in any NuGet package. The
package contents, dependencies, and version are unaffected by this directory.

The snapshot describes:

- `Mangle.Datalog` / `Mangle.Datalog.Toml` / `Mangle.Datalog.Protobuf` `1.0.0`
- `net11.0`
- C# 15

## Files

- [`manifest.json`](manifest.json) — machine-readable capability index, package
  list, entry points, and pitfalls.
- [`skills/mangle-datalog/SKILL.md`](skills/mangle-datalog/SKILL.md) — the
  consumer skill for OpenCode and other agents.

The repository root also has [`llms.txt`](../llms.txt), a short discovery index.

## Using the skill

In this repository, `opencode.json` points OpenCode at `./ai/skills`, so the
skill is discovered with the ID `mangle-datalog`.

To use it from another project, either:

1. Copy `skills/mangle-datalog` into that project's `.opencode/skills/`, or
2. Copy it into the global OpenCode skills directory
   (`~/.config/opencode/skills/`), or
3. Add this repository's `ai/skills` directory to the `skills` array in that
   project's OpenCode config.

```jsonc
{
  "$schema": "https://opencode.ai/config.json",
  "skills": ["C:/OpenCode-Drive/SharedF/Mangle/mangle_Sharp/ai/skills"]
}
```

## Frozen snapshot

This documentation is intentionally frozen at `1.0.0`. If NuGet.org shows a
newer package version, verify the API and requirements against that version
before relying on these notes.
