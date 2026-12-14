using Mangle.Ast;
using Xunit;
using TomlConverter = Mangle.Toml2Struct.Toml2Struct;

namespace Mangle.Tests;

public class Toml2StructTests
{
    private static Dictionary<string, Constant> Fields(Constant c) =>
        c.StructValues().ToDictionary(kv => kv.Key.Symbol, kv => kv.Value);

    [Fact]
    public void ConvertsScalarsAndContainers()
    {
        Constant root = TomlConverter.TomlToStruct("""
            title = "My App"
            enabled = true
            port = 8080
            ratio = 1.5
            when = 1979-05-27T07:32:00Z
            local = 1979-05-27
            arr = [1, 2, 3]
            inline = { x = 1, y = "two" }

            [database]
            host = "localhost"
            port = 5432

            [[servers]]
            host = "a"

            [[servers]]
            host = "b"
            """);

        Dictionary<string, Constant> f = Fields(root);
        Assert.Equal(Constant.String("My App"), f["/title"]);
        Assert.Equal(Constant.TrueConstant, f["/enabled"]);
        Assert.Equal(Constant.Number(8080), f["/port"]);
        Assert.Equal(Constant.Float64(1.5), f["/ratio"]);
        Assert.Equal(ExpectedNanos(1979, 5, 27, 7, 32, 0), f["/when"].TimeValue());
        Assert.Equal(ExpectedNanos(1979, 5, 27, 0, 0, 0), f["/local"].TimeValue());
        Assert.Equal(
            Constant.List([Constant.Number(1), Constant.Number(2), Constant.Number(3)]),
            f["/arr"]);
        Assert.Equal(Constant.Number(1), Fields(f["/inline"])["/x"]);
        Assert.Equal(Constant.String("two"), Fields(f["/inline"])["/y"]);
        Assert.Equal(Constant.String("localhost"), Fields(f["/database"])["/host"]);
        Assert.Equal(Constant.Number(5432), Fields(f["/database"])["/port"]);

        List<Constant> servers = f["/servers"].ListValues().ToList();
        Assert.Equal(2, servers.Count);
        Assert.Equal(Constant.String("a"), Fields(servers[0])["/host"]);
        Assert.Equal(Constant.String("b"), Fields(servers[1])["/host"]);
    }

    [Fact]
    public void EncodesArbitraryKeys()
    {
        Dictionary<string, Constant> f = Fields(TomlConverter.TomlToStruct("""
            "a b" = 1
            "x/y" = 2
            "" = 3
            """));
        Assert.Equal(Constant.Number(1), f["/a%20b"]);
        Assert.Equal(Constant.Number(2), f["/x%2Fy"]);
        Assert.Equal(Constant.Number(3), f["/%00"]);
    }

    [Fact]
    public void ConvertsLocalTimesAsUtc()
    {
        Dictionary<string, Constant> f = Fields(TomlConverter.TomlToStruct("""
            local-datetime = 1979-05-27T07:32:00
            local-date = 1979-05-27
            local-time = 07:32:00
            offset-datetime = 1979-05-27T07:32:00+02:00
            """));

        Assert.Equal(ExpectedNanos(1979, 5, 27, 7, 32, 0), f["/local-datetime"].TimeValue());
        Assert.Equal(ExpectedNanos(1979, 5, 27, 0, 0, 0), f["/local-date"].TimeValue());
        Assert.Equal(new TimeSpan(7, 32, 0).Ticks * 100, f["/local-time"].TimeValue());
        Assert.Equal(ExpectedNanos(1979, 5, 27, 5, 32, 0), f["/offset-datetime"].TimeValue());
    }

    [Fact]
    public void ConvertsEmptyDocumentToEmptyStruct()
    {
        Constant root = TomlConverter.TomlToStruct("");
        Assert.True(root.IsStructNil);
    }

    [Fact]
    public void RejectsInvalidToml()
    {
        Assert.Throws<MangleException>(() => TomlConverter.TomlToStruct("a = "));
        Assert.Throws<MangleException>(() => TomlConverter.TomlToStruct("[a]\n[a]\n"));
        Assert.Throws<MangleException>(() => TomlConverter.TomlToStruct("a = 1\na = 2\n"));
    }

    private static long ExpectedNanos(int year, int month, int day, int hour, int minute, int second) =>
        (new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).UtcTicks -
         DateTimeOffset.UnixEpoch.UtcTicks) * 100;
}
