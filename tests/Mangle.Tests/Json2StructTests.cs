using Mangle.Ast;
using Xunit;
using JsonConv = Mangle.Json2Struct.Json2Struct;

namespace Mangle.Tests;

public class Json2StructTests
{
    [Fact]
    public void ConvertsObject()
    {
        Constant c = JsonConv.JsonToStruct("""
            {"a": 1, "b": "s", "c": true, "d": [1, 2], "e": {"x": false}}
            """);
        Assert.Equal(ConstantType.StructShape, c.Type);
        Dictionary<string, Constant> fields = c.StructValues()
            .ToDictionary(kv => kv.Key.Symbol, kv => kv.Value);

        Assert.Equal(Constant.Float64(1), fields["/a"]);
        Assert.Equal(Constant.String("s"), fields["/b"]);
        Assert.Equal(Constant.TrueConstant, fields["/c"]);
        Assert.Equal(Constant.List([Constant.Float64(1), Constant.Float64(2)]), fields["/d"]);
        Assert.Equal(Constant.FalseConstant, fields["/e"].StructValues().Single().Value);
    }

    [Fact]
    public void EmptyObject()
    {
        Constant c = JsonConv.JsonToStruct("{}");
        Assert.True(c.IsStructNil);
    }

    [Fact]
    public void RejectsInvalidJson()
    {
        Assert.Throws<MangleException>(() => JsonConv.JsonToStruct("{"));
        Assert.Throws<MangleException>(() => JsonConv.JsonToStruct("[1, 2]"));
        Assert.Throws<MangleException>(() => JsonConv.JsonToStruct("{\"a\": null}"));
    }
}
