<p align="center">
  <img src="icon128.png" width="96" height="96" alt="Mangle for .NET" />
</p>

# Mangle for .NET

[![CI](https://github.com/EugeneDevastator/Mangle_Sharp/actions/workflows/ci.yml/badge.svg)](https://github.com/EugeneDevastator/Mangle_Sharp/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Mangle.Datalog.svg)](https://www.nuget.org/packages/Mangle.Datalog)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

A C# 15 / .NET 11 port of [Mangle](https://codeberg.org/TauCeti/mangle-go),
a Datalog extension originally released by Google.

Mangle combines Datalog rules with structured constants, type bounds,
aggregation, temporal reasoning, and provenance. This repository contains the
.NET library, the `mg`/`scinfo`/`mgwhy` console tools, the ported Go test suite,
and the original language examples.

- Repository: https://github.com/EugeneDevastator/Mangle_Sharp
- Issues: https://github.com/EugeneDevastator/Mangle_Sharp/issues
- NuGet: https://www.nuget.org/packages/Mangle.Datalog
- Releases: https://github.com/EugeneDevastator/Mangle_Sharp/releases

## Packages

| Package | Description |
|---|---|
| [`Mangle.Datalog`](https://www.nuget.org/packages/Mangle.Datalog) | Core parser, analyzer, fact stores, engine, provenance, JSON, and zstd support |
| [`Mangle.Datalog.Toml`](https://www.nuget.org/packages/Mangle.Datalog.Toml) | Optional TOML-to-struct adapter |
| [`Mangle.Datalog.Protobuf`](https://www.nuget.org/packages/Mangle.Datalog.Protobuf) | Optional protocol-buffer-to-struct adapter |

```powershell
dotnet add package Mangle.Datalog
```

JSON and zstd support are included in the core package. The TOML and protobuf
adapters are separate so the core stays free of protobuf reflection.

## AI / agent documentation

The [`ai/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/ai)
directory contains a small, versioned consumer guide for coding agents. It is not
compiled, packed, or shipped in any NuGet package.

- [Agent skill](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/ai/skills/mangle-datalog/SKILL.md)
- [Capability manifest](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/ai/manifest.json)
- [`llms.txt`](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/llms.txt)

## Learn Datalog and Mangle

Datalog is a declarative logic-programming language for deductive databases:
you state facts and rules, and the engine derives new facts. Mangle extends
Datalog with structured values, type bounds and inference, aggregation,
function calls, temporal reasoning, and provenance.

- [Mangle documentation](https://mangle.readthedocs.io/en/latest/)
- [Getting to know Datalog](https://mangle.readthedocs.io/en/latest/datalog.html)
- [Basic types and syntax](https://mangle.readthedocs.io/en/latest/basictypes.html)
- [Constructed types: lists, maps, structs](https://mangle.readthedocs.io/en/latest/constructedtypes.html)
- [Type expressions](https://mangle.readthedocs.io/en/latest/typeexpressions.html)
- [Declarations and bounds](https://mangle.readthedocs.io/en/latest/declarations.html)
- [Aggregation](https://mangle.readthedocs.io/en/latest/aggregation.html)
- [Temporal reasoning](https://mangle.readthedocs.io/en/latest/temporal.html)
- [Provenance](https://mangle.readthedocs.io/en/latest/provenance.html)
- [Upstream Go examples](https://codeberg.org/TauCeti/mangle-go/src/branch/main/examples)
- [Google Mangle repository](https://github.com/google/mangle)

The repository carries local copies of the upstream language docs and examples:
[`readthedocs/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/readthedocs)
and [`examples/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/examples).

## Quick start

```csharp
using Mangle.Analysis;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;

var unit = Parser.Unit("""
    edge(/a, /b).
    edge(/b, /c).
    edge(/c, /d).
    path(X, Y) :- edge(X, Y).
    path(X, Z) :- edge(X, Y), path(Y, Z).
    """);

var info = Analyzer.AnalyzeOneUnit(unit);
var store = new SimpleInMemoryStore();
Engine.EvalProgram(info, store);

foreach (var fact in store.GetFacts(Parser.ParseAtom("path(/a, X)")))
{
    Console.WriteLine(fact);
}
```

See [`readthedocs/csharp-api.md`](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/readthedocs/csharp-api.md) for the API map
and [`examples/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/examples) for the language examples.

## Requirements

- [.NET SDK 11](https://dotnet.microsoft.com/download/dotnet/11.0) or later.
- Java 21 only if you want to regenerate the ANTLR parser.

The library targets `net11.0`, uses C# 15 union types where the domain is a
closed set of alternatives, and has no native runtime dependencies.

## Build from source

```powershell
git clone https://github.com/EugeneDevastator/Mangle_Sharp.git
cd Mangle_Sharp
dotnet build Mangle.slnx
dotnet test tests/Mangle.Tests/Mangle.Tests.csproj
```

The SDK version is pinned in `global.json` (11.0.100, roll-forward to the latest
feature band).

Run the interactive shell:

```powershell
dotnet run --project src/Mangle.Cli.Mg
```

## Repository layout

```
src/Mangle/
  Ast/          Terms, constants, declarations, temporal types, serde, hashing
  Symbols/      Built-in symbols, type expressions, declaration desugaring
  Parse/        Mangle AST visitor over the generated ANTLR parser
  Parse/Gen/    Generated ANTLR C# parser (do not edit)
  Interpreter/  Interactive interpreter (define, load, query, pop)
  Packages/     Package extraction and identifier rewriting
  Factstore/    In-memory fact stores, temporal store, interval tree
  Analysis/     Validation, declarations, rewriting, stratification, temporal checks
  Functional/   Built-in function and reducer evaluation
  Builtin/      Built-in predicates, pattern matching, runtime type checker
  UnionFind/    Unification (terms and type expressions)
  Rewrite/      Stratum rewriting for transforms
  Engine/       Semi-naive and naive evaluation, top-down queries, premise ordering
  Json2Struct/  JSON to Mangle struct conversion
  Provenance/   Proof DAGs, derivation recorder, print/emit helpers
src/Mangle.Protobuf/  Protocol buffer adapter (separate NuGet package)
src/Mangle.Toml/      TOML adapter (separate NuGet package)
src/Mangle.Cli.Mg/       mg interactive shell
src/Mangle.Cli.ScInfo/   scinfo console tool
src/Mangle.Cli.MgWhy/    mgwhy console tool
tests/Mangle.Tests/
examples/
docs/
readthedocs/
```

The port mirrors the Go packages as C# namespaces. Errors are exceptions
(`MangleException`), multiple return values become tuples/records, and
streaming callbacks become `IEnumerable<T>`.

## Status

Ported and covered by tests:

- AST: constants, structured constants, terms, clauses, declarations, temporal
  bounds/intervals, escaping, and FNV-64 hashing compatible with Go.
- Symbol tables, type expressions, type conformance, and declaration desugaring.
- Parser: the upstream ANTLR grammar reused unchanged.
- Packages and identifier rewriting.
- Fact stores: simple, indexed, multi-indexed, merged, teeing, concurrent;
  temporal store with an AVL interval tree and coalescing.
- Analysis: declaration checks, wildcard replacement, rule checks, equality
  elimination, premise delaying, stratification, temporal recursion warnings,
  runtime bounded type inference, and bounds conformance.
- Functional evaluation: arithmetic, strings, names, lists/maps/structs,
  time/duration functions, and reducers such as `collect`, `count`, `sum`,
  `min`, `max`, `avg`, and `collect_to_map`.
- Built-ins: comparisons, string matching, `:match_*`, `:list:member`,
  interval predicates, and the runtime type checker.
- Union-find and type-expression unification.
- Engine: semi-naive evaluation with delta rules, naive evaluation, let/do
  transforms, aggregation, negation, equality/inequality, external predicate
  callbacks, fact limits, temporal evaluation, and opt-in premise reordering.
- Interpreter: define/load/query/pop with checkpoints.
- SimpleColumn: raw, gzip, and zstd fact files.
- JSON and TOML to Mangle struct conversion.
- Protocol buffer conversion in the optional adapter.
- Provenance: post-hoc proof search, engine-recorded proofs, stable
  content-addressed proof IDs, proof printing, and the provenance fact schema.
- Console tools `mg`, `scinfo`, and `mgwhy`.

All non-test Go sources have a C# counterpart, and every upstream Go test file
has been ported to xUnit. The suite currently runs **761 tests, 0 failed,
0 skipped**, including the JSON and TOML adapter tests.

Not ported:

- Go benchmarks (`BenchmarkJoin`, temporal/premise benchmarks). These are
  benchmarks rather than tests and would need a separate BenchmarkDotNet
  harness.
- The Rust port directory from the upstream repository.

## Native AOT

The core library and the JSON/TOML adapters are reflection-free and have been
verified with Native AOT. The only reflection-based code path is the optional
`Mangle.Datalog.Protobuf` adapter; if you use it with Native AOT, keep the
protobuf message types statically referenced and check trim warnings for your
own descriptors.

## Packaging and release automation

```powershell
dotnet pack src/Mangle/Mangle.csproj -c Release -o artifacts
dotnet pack src/Mangle.Protobuf/Mangle.Protobuf.csproj -c Release -o artifacts
dotnet pack src/Mangle.Toml/Mangle.Toml.csproj -c Release -o artifacts
```

This produces `Mangle.Datalog.<version>.nupkg`,
`Mangle.Datalog.Protobuf.<version>.nupkg`, and
`Mangle.Datalog.Toml.<version>.nupkg`, each with a symbol package
(`.snupkg`), README, license, third-party notices, and XML docs.

GitHub Actions workflows:

- [`ci.yml`](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/.github/workflows/ci.yml) restores, builds, tests, and packs on
  every push and pull request.
- [`publish.yml`](https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/.github/workflows/publish.yml) publishes to NuGet.org on a
  `v*` tag or via manual dispatch and creates a GitHub release. Publishing uses
  NuGet.org trusted publishing (OIDC), with workflow file `publish.yml` and
  environment `production`; the repository secret `NUGET_USER` holds the
  NuGet.org profile name.

## Regenerating the parser

Requirements: Java 21. The script downloads
`tools/antlr-4.13.1-complete.jar` if it is missing:

```powershell
./tools/generate-parser.ps1
```

The script regenerates `src/Mangle/Parse/Gen` and adds the C# namespace prefix
that the ANTLR C# target does not emit for this grammar.

## Upstream and license

The reference implementation is
[`TauCeti/mangle-go`](https://codeberg.org/TauCeti/mangle-go). Ported code is
derived from the Apache-2.0 licensed Mangle project; see [`LICENSE`](LICENSE).
Third-party dependency notices are in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
