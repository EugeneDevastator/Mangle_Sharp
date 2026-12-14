# AI documentation

This directory is for **coding agents**, not for the NuGet package.

It contains a small, versioned consumer guide for using `Mangle.Datalog` in another
project. Nothing here is compiled, packed, or shipped in any NuGet package. The
package contents, dependencies, and version are unaffected by this directory.

The snapshot describes:

- `Mangle.Datalog` / `Mangle.Datalog.Toml` / `Mangle.Datalog.Protobuf` `1.0.0`
- `net11.0`
- C# 15

## Learning Mangle

If you or an agent need background before using the API:

1. [Mangle documentation](https://mangle.readthedocs.io/en/latest/)
2. [Examples](https://codeberg.org/TauCeti/mangle-go/src/branch/main/examples)
3. [Getting to know Datalog](https://mangle.readthedocs.io/en/latest/datalog.html)

Local copies of the docs and examples are in `readthedocs/` and `examples/`.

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

## Versioned snapshot

This documentation is a versioned snapshot for `1.0.0`, not a freeze on the
repository. It can be corrected or improved in later commits. When the package
API or requirements change, update the manifest and skill together. If
NuGet.org shows a newer package version, verify the API and requirements against
that version before relying on these notes.
