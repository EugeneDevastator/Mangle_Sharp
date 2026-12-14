# C# API guide

This is a C# 15 port targeting .NET 11. Install the package with:

```powershell
dotnet add package Mangle.Datalog
```

The port keeps the Go package structure as C# namespaces. This page maps the
most common concepts; the XML documentation on the types is the reference.

Protocol buffer interop is packaged separately so the core has no protobuf or
reflection dependency:

```powershell
dotnet add package Mangle.Datalog.Protobuf
```

TOML interop is also optional:

```powershell
dotnet add package Mangle.Datalog.Toml
```

JSON conversion and zstd-compressed fact stores ship in the core package.

C# 15 union types are used for closed alternative sets. For example,
`Interpreter.QueryFacts` returns `List<Ast.QueryFact>`, where
`QueryFact` is `union QueryFact(Atom, TemporalAtom)`:

```csharp
foreach (QueryFact fact in interpreter.QueryFacts(goal))
{
    Console.WriteLine(fact switch
    {
        Atom a => a.DisplayString(),
        TemporalAtom ta => ta.DisplayString(),
    });
}
```

## Parsing

| Go | C# |
|---|---|
| `parse.Unit(reader)` | `Parser.Unit(reader)` |
| `parse.Term(s)` | `Parser.ParseTerm(s)` |
| `parse.Atom(s)` | `Parser.ParseAtom(s)` |
| `parse.BaseTerm(s)` | `Parser.ParseBaseTerm(s)` |
| `parse.Clause(s)` | `Parser.ParseClause(s)` |
| `parse.LiteralOrFormula(s)` | `Parser.ParseLiteralOrFormula(s)` |

`Parser` is `Mangle.Parse.Parser`. The `Parse` prefix avoids clashes with the
`Term`, `Atom`, and `Clause` types.

## AST

Go's structs become C# classes; value types such as `Variable`,
`PredicateSym`, and `FunctionSym` are records/structs.

- `ast.Name(s)`, `ast.String(s)`, `ast.Number(n)`, `ast.Float64(f)`,
  `ast.Time(nanos)`, `ast.Duration(nanos)` → `Constant.Name`, `Constant.String`,
  `Constant.Number`, `Constant.Float64`, `Constant.Time`, `Constant.Duration`.
- `ast.List`, `ast.Pair`, `ast.Map`, `ast.Struct` → `Constant.List`,
  `Constant.Pair`, `Constant.Map`, `Constant.Struct`.
- `ast.Atom{Predicate, Args}` → `new Atom(predicate, args)`.
- `ast.NewAtom(name, args...)` → `Atom.New(name, args...)`.
- `ast.Variable{"X"}` → `new Variable("X")`.

Go's `(value, error)` returns become either the value plus a thrown
`MangleException`, or a `Try...` method for lookups (`TryName`,
`TryStringValue`, and so on).

## Structured-data conversion

JSON is in the core package:

```csharp
using Mangle.Json2Struct;

Constant term = Json2Struct.JsonToStruct("""{"a": 1, "b": [true, "x"]}""");
```

TOML requires the optional adapter package:

```csharp
using Mangle.Toml2Struct;

Constant term = Toml2Struct.TomlToStruct("""
    title = "My App"
    [database]
    host = "localhost"
    """);
```

TOML tables become structs, arrays become lists, and local dates/times are
interpreted as UTC. Keys with characters outside Mangle's name set are
percent-encoded.

## Fact stores

`GetFacts` returns `IEnumerable<Atom>` rather than taking a callback. Errors
are exceptions. `IFactStore`, `IFactStoreWithRemove`, and
`IReadOnlyFactStore` replace the Go interfaces; the concrete stores keep their
Go names (`SimpleInMemoryStore`, `MultiIndexedArrayInMemoryStore`, ...).

Temporal stores return `IEnumerable<TemporalFact>` and take `DateTimeOffset`
for points in time.

## Analysis and evaluation

```csharp
var info = Analyzer.AnalyzeAndCheckBounds(
    [unit], extraPredicates, BoundsCheckingMode.ErrorForBoundsMismatch);

var (strata, predToStratum) = Stratification.Stratify(new StratifiableProgram
{
    EdbPredicates = info.EdbPredicates,
    IdbPredicates = info.IdbPredicates,
    Rules = info.Rules,
});

var store = new SimpleInMemoryStore();
Engine.EvalStratifiedProgramWithStats(info, strata, predToStratum, store);
```

Options are delegates:

```csharp
Engine.EvalProgram(info, store,
    Engine.WithCreatedFactLimit(100_000),
    Engine.WithDeterministicOrder(),
    Engine.WithPremiseReordering());
```

## Provenance

```csharp
var proofs = Provenance.Explain(info, store, Parser.ParseAtom("bar(/a)"), null);
ProofFacts.Print(Console.Out, proofs);
```

For aggregation and transforms, install a `MemoryRecorder` via
`Engine.WithRecorder(recorder)` and use
`MemoryRecorder.BuildFromRecording(recorder, store, goal, options)`.

## Interpreter

`Mangle.Interpreter.Interpreter` provides `Load`, `Define`, `Query`, `Show`,
`Pop`, and `Loop`. Pass a `TextWriter` for output; `ReadLine` can be replaced
for testing or embedding.
