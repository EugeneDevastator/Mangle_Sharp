# Mangle.Datalog.Toml (preview)

Optional TOML interoperability for `Mangle.Datalog`.

```csharp
using Mangle.Toml2Struct;

const string toml = """
    title = "My App"
    enabled = true
    ports = [8000, 8001, 8002]

    [database]
    host = "localhost"
    port = 5432
    """;

var mangleStruct = Toml2Struct.TomlToStruct(toml);
```

The parser is [Tommy](https://github.com/dezhidki/Tommy), a pure managed TOML
1.0 implementation with its own reflection-free document tree. It has no native
dependencies and is safe for Native AOT and trimming. `Mangle.Datalog` itself
has no TOML dependency.

## Mapping

| TOML | Mangle |
|---|---|
| table | struct |
| array | list |
| array of tables | list of structs |
| string | string constant |
| integer | number (int64) |
| float | float64 |
| boolean | `/true` or `/false` |
| offset date-time | time constant (UTC instant) |
| local date-time, local date | time constant (interpreted as UTC) |
| local time | time constant (time of day on 1970-01-01 UTC) |

Table keys become name constants. Keys containing characters outside Mangle's
constant set are percent-encoded, for example `a b` becomes `/a%20b`; an empty
key becomes `/%00`. This is a one-way mapping from TOML to Mangle.

## Dates and times

Local TOML date/time values have no timezone. They are interpreted as UTC so the
result is deterministic across machines. A local time without a date is mapped
to that time of day on 1970-01-01 UTC, because a bare time is not an instant.

.NET `DateTime`/`DateTimeOffset` has 100 ns resolution, so TOML fractional
seconds are limited to seven digits (Tommy rejects more). Timestamps outside the
range representable by a Mangle `time` constant (int64 nanoseconds) are rejected
with a `MangleException`.

## Native AOT

Tommy uses no reflection and no native code. The adapter is marked
`IsAotCompatible`; it was verified with a Native AOT publish that parses TOML
and builds Mangle constants.
