# Installing

## Requirements

- [.NET SDK 11](https://dotnet.microsoft.com/download/dotnet/11.0) or later.
  The project targets `net11.0` and uses C# 15 (union types).
- Java 21 only if you want to regenerate the ANTLR parser.

## Installing from NuGet

```powershell
dotnet add package Mangle.Datalog
```

Optional adapters:

```powershell
dotnet add package Mangle.Datalog.Protobuf
dotnet add package Mangle.Datalog.Toml
```

## Building from source

```powershell
git clone <this repository>
cd mangle_Sharp
dotnet build Mangle.slnx
dotnet test tests/Mangle.Tests/Mangle.Tests.csproj
```

## Using the library

Reference `src/Mangle/Mangle.csproj` from your project. The namespaces mirror
the Go packages:

```csharp
using Mangle.Analysis;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;

var unit = Parser.Unit("""
    edge(/a, /b).
    edge(/b, /c).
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

## Command-line tools

Build and run the tools with `dotnet run`:

```powershell
# Explain why a fact holds.
dotnet run --project src/Mangle.Cli.MgWhy -- -program prog.mg "path(/a, /c)"

# Print a simplecolumn file header.
dotnet run --project src/Mangle.Cli.ScInfo -- facts.sc
```

Both tools support gzip (`.gz`) and zstd (`.zst`/`.zstd`) fact files.

## Regenerating the parser

The ANTLR grammar is reused unchanged from the Go implementation. To
regenerate the C# parser, put `antlr-4.13.1-complete.jar` in `tools/` and run:

```powershell
./tools/generate-parser.ps1
```

```{note}
The Rust implementation from the reference repository is not part of this
port.
```
