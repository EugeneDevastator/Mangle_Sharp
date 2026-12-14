# Mangle for .NET

A C# 15 port of [Mangle](https://codeberg.org/TauCeti/mangle-go), Google's Datalog
extension for deductive database programming. The reference implementation is
the Go repository in `../mangle_GO`.

## Install

```powershell
dotnet add package Mangle.Datalog
```

The package targets .NET 11 and is published as **Mangle.Datalog** on NuGet.org.

Optional protocol buffer interop is a separate package, so the core library has
no protobuf or reflection dependency:

```powershell
dotnet add package Mangle.Datalog.Protobuf
```

Optional TOML interop is also a separate package:

```powershell
dotnet add package Mangle.Datalog.Toml
```

JSON conversion and zstd compression support are part of the core package;
they need no additional dependencies beyond the base class library and the
managed zstd port.

## Language and framework

The project targets **.NET 11** (`net11.0`) with **C# 15** (`LangVersion=15`,
the default for `net11.0`). It uses C# 15 union types where the domain has a
closed set of alternatives — for example `Ast.QueryFact` is a union of `Atom`
and `TemporalAtom`, so switches over interpreter results are exhaustive. The
AST itself remains a sealed class hierarchy because its terms carry behavior
(substitution, hashing, structural equality) that union declarations cannot
express.

The SDK version is pinned in `global.json` (11.0.100, roll-forward to the
latest feature band).

## Layout

```
src/Mangle/
  Ast/          Terms, constants, declarations, temporal types, serde, hashing
  Symbols/      Built-in symbols, type expressions, declaration desugaring
  Parse/        Mangle AST visitor over the generated ANTLR parser
  Interpreter/  Interactive interpreter (define, load, query, pop)
  Parse/Gen/    Generated ANTLR C# parser (do not edit)
  Packages/     Package extraction and identifier rewriting
  Factstore/    In-memory fact stores, temporal store, interval tree
  Analysis/     Validation, declarations, rewriting, stratification, temporal checks
  Functional/   Built-in function and reducer evaluation
  Builtin/      Built-in predicates, pattern matching, runtime type checker
  UnionFind/    Unification (terms and type expressions)
  Rewrite/      Stratum rewriting for transforms
  Engine/       Semi-naive and naive bottom-up evaluation, top-down queries,
                premise reordering
  Json2Struct/  JSON to Mangle struct conversion
  Provenance/   Proof DAGs, derivation recorder, print/emit helpers
src/Mangle.Protobuf/  Protocol buffer interop (separate NuGet package)
src/Mangle.Toml/      TOML interop (separate NuGet package)
src/Mangle.Cli.Mg/      mg interactive shell
src/Mangle.Cli.ScInfo/  scinfo console tool
src/Mangle.Cli.MgWhy/   mgwhy console tool
tests/Mangle.Tests/
examples/
docs/
readthedocs/
```

The port keeps one library assembly and mirrors the Go packages as C#
namespaces. Types are named after their Go counterparts, with idiomatic C#
adjustments: errors are exceptions (`MangleException`), multi-return functions
return tuples/records, and streaming callbacks are `IEnumerable<T>`.

## Status

Ported and covered by tests:

- AST (constants, structured constants, terms, clauses, declarations, temporal
  bounds/intervals, escaping, FNV-64 hashing compatible with Go).
- Symbol tables, type expressions, type conformance, and declaration desugaring.
- Parser: ANTLR grammar reused unchanged; C# target generated from `grammar/Mangle.g4`.
- Packages and identifier rewriting.
- Fact stores: simple, indexed, multi-indexed, merged, teeing, concurrent;
  temporal store with an AVL interval tree and coalescing.
- Analysis: declaration checks, wildcard replacement, rule checks (safety,
  modes, transforms, function arity), equality elimination, premise delaying,
  stratification, temporal recursion warnings, runtime bounded type inference
  and bounds conformance checking.
- Functional evaluation: arithmetic, strings, names, lists/maps/structs,
  time/duration functions, reducers (`collect`, `count`, `sum`, `min`, `max`,
  `avg`, `collect_to_map`, ...).
- Built-ins: comparisons, string matching, `:match_*`, `:list:member`,
  interval predicates, runtime type checker.
- Union-find and type-expression unification.
- Engine: semi-naive evaluation with delta rules, naive evaluation, let/do
  transforms, aggregation, negation, equality/inequality, external predicate
  callbacks, fact limits, temporal evaluation, opt-in premise reordering with
  reported premise orders.
- Interpreter: interactive define/load/query/pop with checkpoints.
- SimpleColumn: read/write of the columnar fact file format, raw, gzip, and zstd.
- JSON to Mangle struct conversion.
- TOML to Mangle struct conversion in the optional `Mangle.Datalog.Toml` package.
- Protocol buffer conversion in the optional `Mangle.Datalog.Protobuf` package.
- Provenance: post-hoc proof search, engine-recorded proofs (including
  let/do transforms and aggregation), stable content-addressed proof IDs,
  proof printing, and emission of the provenance fact schema.
- Console tools `mg` (interactive shell), `scinfo`, and `mgwhy`, including
  gzip and zstd fact files.
- Documentation (`docs/`, `readthedocs/`) and all `.mg` examples from the
  reference repository, plus an example smoke-test suite.

All non-test Go sources have a C# counterpart, and every upstream Go test file
has been ported to xUnit. The suite currently runs **761 tests, 0 failed,
0 skipped**, including the JSON and TOML adapter tests.

Not ported:

- Go benchmarks (`BenchmarkJoin`, temporal/premise benchmarks). They are
  benchmarks rather than tests and would need a separate BenchmarkDotNet
  harness.
- The Rust port directory from the reference repository.

## Fidelity notes

- Hash values, constant formatting, duration formatting, and escaped string
  output match the Go implementation; the upstream hash and formatting tests
  pass against the same expected values.
- The core port uses `ZstdSharp.Port` for zstd. The core and the JSON/TOML
  adapters have no reflection-based code paths; protocol buffer reflection
  lives only in `Mangle.Datalog.Protobuf`.
- .NET strings cannot hold invalid UTF-8, so Go's "invalid UTF-8" error maps to
  rejecting unpaired UTF-16 surrogates in `Serde.Escape`/`Unescape`.
- Byte-string literals store one byte per Latin-1 character, preserving the Go
  representation while allowing the parser to UTF-8 encode non-ASCII source
  characters exactly as Go does.
- `flow_checking.mg` is not analyzed successfully by the reference analyzer
  either (equality elimination makes a `:match_field` output an already-bound
  variable); it is excluded from the example smoke test for that reason.

## Examples

The language examples from the reference repository are in `examples/` and
are copied into the test output; `ExamplesTests` evaluates them, including the
temporal graph and event-sequence programs.

## Build and test

```powershell
dotnet build Mangle.slnx
dotnet test tests/Mangle.Tests/Mangle.Tests.csproj
```

## Packaging and release automation

```powershell
dotnet pack src/Mangle/Mangle.csproj -c Release -o artifacts
dotnet pack src/Mangle.Protobuf/Mangle.Protobuf.csproj -c Release -o artifacts
dotnet pack src/Mangle.Toml/Mangle.Toml.csproj -c Release -o artifacts
```

This produces `Mangle.Datalog.<version>.nupkg`,
`Mangle.Datalog.Protobuf.<version>.nupkg`, and
`Mangle.Datalog.Toml.<version>.nupkg`, each with a symbol package
(`.snupkg`), README, license, and XML docs. The core package declares
Antlr4.Runtime.Standard and ZstdSharp.Port; the protobuf package additionally
declares Google.Protobuf; the TOML package declares Tommy. Both adapters depend
on `Mangle.Datalog`.

GitHub Actions workflows:

- `.github/workflows/ci.yml` — restore, build, test, and pack on every push
  and pull request.
- `.github/workflows/publish.yml` — publishes to NuGet.org on a `v*` tag (for
  example `v1.0.1`) or via manual dispatch with a version. It also attaches the
  packages to a GitHub release. Publishing uses NuGet.org trusted publishing
  (OIDC), so configure a trusted publishing policy for this repository with
  workflow file `publish.yml` and environment `production`, and add the
  repository secret **`NUGET_USER`** containing your nuget.org profile name
  (not your email address).

## Regenerating the parser

Requirements: Java 21. The script downloads
`tools/antlr-4.13.1-complete.jar` if it is missing:

```powershell
./tools/generate-parser.ps1
```

The script regenerates `src/Mangle/Parse/Gen` and adds the C# namespace prefix
that the ANTLR C# target does not emit for this grammar.

## License

Ported code is derived from the Apache-2.0 licensed Mangle project; see
`LICENSE`.
