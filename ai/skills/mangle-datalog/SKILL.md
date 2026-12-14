---
name: Mangle Datalog
description: Use when adding Mangle Datalog to a C#/.NET project, writing Mangle rules, evaluating a logic program, querying derived facts, using the interactive interpreter, or converting JSON/TOML/protobuf data to Mangle struct constants. Covers the NuGet packages, required .NET 11 target, entry points, and pitfalls.
license: Apache-2.0
compatibility: net11.0
---

# Mangle Datalog

Consumer guide for `Mangle.Datalog` 1.0.0. This is a library for
Datalog-style deductive queries in C# on .NET 11.

Read the machine-readable index at
<https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/ai/manifest.json>
for package names, capability IDs, and entry points.

## Use this skill when

- Adding Mangle to an existing C#/.NET project.
- Writing or evaluating Mangle rules and queries.
- Modeling graph reachability, derivations, temporal facts, or provenance.
- Converting JSON/TOML/protobuf data into Mangle struct constants.

Do not use this skill for projects that target .NET 10 or earlier. The package
only targets `net11.0`.

## Requirements

- .NET SDK 11 or later.
- Target framework `net11.0`.
- C# 15 if the consuming project writes C# source against the API.
- No native runtime dependency is required.

## Install

```powershell
dotnet add package Mangle.Datalog
```

Optional adapters:

```powershell
dotnet add package Mangle.Datalog.Toml
dotnet add package Mangle.Datalog.Protobuf
```

JSON and zstd support are already in the core package.

## Minimal evaluation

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

Expected output:

```text
path(/a,/b)
path(/a,/c)
path(/a,/d)
```

## Learn Mangle

Datalog is a declarative language: facts plus rules derive new facts. Mangle
adds structured constants, type bounds, aggregation, function calls, temporal
reasoning, and provenance.

Start with:

- [Mangle documentation](https://mangle.readthedocs.io/en/latest/)
- [Getting to know Datalog](https://mangle.readthedocs.io/en/latest/datalog.html)
- [Basic types and syntax](https://mangle.readthedocs.io/en/latest/basictypes.html)
- [Constructed types](https://mangle.readthedocs.io/en/latest/constructedtypes.html)
- [Declarations and bounds](https://mangle.readthedocs.io/en/latest/declarations.html)
- [Aggregation](https://mangle.readthedocs.io/en/latest/aggregation.html)
- [Temporal reasoning](https://mangle.readthedocs.io/en/latest/temporal.html)
- [Provenance](https://mangle.readthedocs.io/en/latest/provenance.html)
- [Upstream Go examples](https://codeberg.org/TauCeti/mangle-go/src/branch/main/examples)
- [Google Mangle repository](https://github.com/google/mangle)

The repository also contains local copies in
[`readthedocs/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/readthedocs)
and
[`examples/`](https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/examples).

## Common entry points

| Task | API |
|---|---|
| Parse a program | `Mangle.Parse.Parser.Unit(string)` |
| Parse a goal | `Mangle.Parse.Parser.ParseAtom(string)` |
| Analyze a program | `Mangle.Analysis.Analyzer.AnalyzeOneUnit(unit)` |
| Evaluate | `Mangle.Engine.Engine.EvalProgram(info, store)` |
| Query facts | `store.GetFacts(atom)` |
| JSON to struct | `Mangle.Json2Struct.Json2Struct.JsonToStruct(json)` |
| TOML to struct | `Mangle.Toml2Struct.Toml2Struct.TomlToStruct(toml)` |
| Protobuf to struct | `Mangle.Proto2Struct.Proto2Struct.ProtoToStruct(message)` |
| Interactive shell | `Mangle.Interpreter.Interpreter` |
| Columnar fact files | `Mangle.Factstore.SimpleColumnStore` |

Use aliases when a namespace and type share a name:

```csharp
using TomlConverter = Mangle.Toml2Struct.Toml2Struct;
using ProtoConverter = Mangle.Proto2Struct.Proto2Struct;
```

## Adapters

JSON is in the core package:

```csharp
using Mangle.Json2Struct;

var json = Json2Struct.JsonToStruct("""{"a": 1, "b": [true, "x"]}""");
```

TOML:

```csharp
using TomlConverter = Mangle.Toml2Struct.Toml2Struct;

var toml = TomlConverter.TomlToStruct("""
    title = "My App"
    [database]
    host = "localhost"
    """);
```

Protobuf:

```csharp
using Google.Protobuf.WellKnownTypes;
using ProtoConverter = Mangle.Proto2Struct.Proto2Struct;

var message = new Struct();
message.Fields["name"] = Value.ForString("demo");
var protobuf = ProtoConverter.ProtoToStruct(message);
```

## Pitfalls

- The package targets `net11.0`; a .NET 10 project cannot consume it.
- `Mangle.Toml2Struct` is both a namespace and a type. Alias it.
- Protobuf is the only reflection-based adapter. For Native AOT, keep message
  types statically referenced and check trim warnings for your own descriptors.
- JSON numbers become Mangle `float64` constants.
- TOML local date-time/date values are interpreted as UTC. A bare local time
  maps to 1970-01-01 UTC.
- JSON and zstd are in `Mangle.Datalog`; TOML and protobuf are separate.
- zstd uses `ZstdSharp.Port`, a managed implementation; no native libzstd is
  required.

## More documentation

- AI index: <https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/ai/README.md>
- Capability manifest: <https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/ai/manifest.json>
- C# API guide: <https://github.com/EugeneDevastator/Mangle_Sharp/blob/master/readthedocs/csharp-api.md>
- Examples: <https://github.com/EugeneDevastator/Mangle_Sharp/tree/master/examples>
- NuGet: <https://www.nuget.org/packages/Mangle.Datalog>
