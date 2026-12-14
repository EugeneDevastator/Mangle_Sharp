using Google.Protobuf.WellKnownTypes;
using Mangle.Ast;
using Xunit;
using ProtoConv = Mangle.Proto2Struct.Proto2Struct;

namespace Mangle.Tests;

public class Proto2StructTests
{
    [Fact]
    public void ConvertsScalarMessage()
    {
        var ts = new Timestamp { Seconds = 5, Nanos = 6 };
        Constant c = ProtoConv.ProtoToStruct(ts);
        Dictionary<string, Constant> fields = c.StructValues()
            .ToDictionary(kv => kv.Key.Symbol, kv => kv.Value);
        Assert.Equal(Constant.Number(5), fields["/seconds"]);
        Assert.Equal(Constant.Number(6), fields["/nanos"]);
    }

    [Fact]
    public void EmptyMessageIsEmptyStruct()
    {
        Constant c = ProtoConv.ProtoToStruct(new Timestamp());
        Assert.True(c.IsStructNil);
    }

    [Fact]
    public void ConvertsMapOfMessages()
    {
        var s = new Struct();
        s.Fields["name"] = Value.ForString("x");
        s.Fields["num"] = Value.ForNumber(2);
        s.Fields["flag"] = Value.ForBool(true);
        s.Fields["list"] = Value.ForList(Value.ForNumber(1), Value.ForNumber(2));

        Constant c = ProtoConv.ProtoToStruct(s);
        Constant mapConst = c.StructValues().Single(kv => kv.Key.Symbol == "/fields").Value;
        Dictionary<string, Constant> fields = mapConst.MapValues()
            .ToDictionary(kv => ((Constant)kv.Key).StringValue(), kv => kv.Value);

        Assert.Equal(4, fields.Count);
        Assert.Equal(Constant.String("x"),
            fields["name"].StructValues().Single(kv => kv.Key.Symbol == "/string_value").Value);
        Assert.Equal(Constant.Float64(2),
            fields["num"].StructValues().Single(kv => kv.Key.Symbol == "/number_value").Value);
        Assert.Equal(Constant.TrueConstant,
            fields["flag"].StructValues().Single(kv => kv.Key.Symbol == "/bool_value").Value);

        Constant list = fields["list"].StructValues().Single(kv => kv.Key.Symbol == "/list_value").Value;
        Constant values = list.StructValues().Single(kv => kv.Key.Symbol == "/values").Value;
        Assert.Equal(2, values.ListValues().Count());
    }

    [Fact]
    public void ConvertsEnumValues()
    {
        Constant c = ProtoConv.ProtoToStruct(Value.ForNull());
        Constant nullValue = c.StructValues().Single(kv => kv.Key.Symbol == "/null_value").Value;
        Assert.Equal(ConstantType.NameType, nullValue.Type);
        Assert.Equal("/NullValue/NULL_VALUE", nullValue.Symbol);
    }
}
