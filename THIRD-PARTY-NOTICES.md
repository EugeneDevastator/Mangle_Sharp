# Third-party notices

This repository is a C# port of the Go Mangle implementation
(`codeberg.org/TauCeti/mangle-go`, Apache-2.0). The port and its packages are
distributed under Apache-2.0 (see `LICENSE`).

Runtime dependencies and their licenses:

| Dependency | License | Commercial use | Project |
|---|---|---|---|
| ANTLR 4 C# runtime (`Antlr4.Runtime.Standard`) | BSD-3-Clause | Yes | https://github.com/antlr/antlr4 |
| ZstdSharp.Port (managed zstd) | MIT | Yes | https://github.com/oleg-st/ZstdSharp |
| Google.Protobuf (optional, `Mangle.Datalog.Protobuf`) | BSD-3-Clause | Yes | https://github.com/protocolbuffers/protobuf |
| Tommy (optional, `Mangle.Datalog.Toml`) | MIT | Yes | https://github.com/dezhidki/Tommy |
| .NET runtime and base class library | MIT | Yes | https://github.com/dotnet/runtime |

All licenses are permissive and compatible with commercial use and with the
Apache-2.0 license of this project. They require preservation of copyright and
license notices when redistributing the dependencies; the corresponding
license files are included in each dependency's NuGet package.

The zstd format and reference implementation are BSD-3-Clause
(https://github.com/facebook/zstd); ZstdSharp.Port is an independent managed
port under MIT.

No dependency uses a copyleft license that would require source disclosure of
applications using `Mangle.Datalog`.
