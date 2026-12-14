# Mangle.Datalog.Protobuf (preview)

Optional protocol buffer interoperability for `Mangle.Datalog`.

```csharp
using Google.Protobuf.WellKnownTypes;
using Mangle.Proto2Struct;

var s = new Struct();
s.Fields["name"] = Value.ForString("x");
var mangleStruct = Proto2Struct.ProtoToStruct(s);
```

This package converts `Google.Protobuf.IMessage` values to Mangle struct
constants using protobuf reflection. It is deliberately separate from the core
`Mangle.Datalog` package: the core package has no protobuf dependency and no
reflection-based code paths, which keeps it straightforward for Native AOT.

If you use this adapter with Native AOT, publish your application with the
message types it converts statically referenced. Reflection-based descriptor
metadata must survive trimming; check trim warnings for your own generated
message types.
