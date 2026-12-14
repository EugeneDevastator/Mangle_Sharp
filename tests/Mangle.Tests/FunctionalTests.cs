using Mangle.Ast;
using Mangle.Functional;
using Mangle.Symbols;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class FunctionalTests
{
    private static Constant Eval(string expr, Subst? subst = null) =>
        (Constant)Functional.Eval.EvalExpr(P.ParseBaseTerm(expr), subst);

    private static Constant Num(long n) => Constant.Number(n);
    private static Constant Str(string s) => Constant.String(s);
    private static Constant Name(string s) => Constant.Name(s);

    [Fact]
    public void Arithmetic()
    {
        Assert.Equal(Num(7), Eval("fn:plus(3, 4)"));
        Assert.Equal(Num(-1), Eval("fn:minus(3, 4)"));
        Assert.Equal(Num(12), Eval("fn:mult(3, 4)"));
        Assert.Equal(Num(2), Eval("fn:div(9, 4)"));
        Assert.Equal(Num(1), Eval("fn:mod(7, 3)"));
        Assert.Equal(Num(-7), Eval("fn:minus(7)"));
        Assert.Equal(Constant.Float64(1.5), Eval("fn:float:div(3, 2)"));
        Assert.Equal(Constant.Float64(6.0), Eval("fn:float:mult(2, 3)"));
        Assert.Equal(Constant.Float64(5.0), Eval("fn:float:plus(2, 3)"));
        Assert.Equal(Constant.Float64(3.0), Eval("fn:sqrt(9)"));
        Assert.Throws<MangleException>(() => Eval("fn:div(1, 0)"));
    }

    [Fact]
    public void ListFunctions()
    {
        Assert.Equal(Constant.List([Num(1), Num(2), Num(3)]), Eval("fn:list:append([1, 2], 3)"));
        Assert.Equal(Num(3), Eval("fn:list:len([1, 2, 3])"));
        Assert.Equal(Num(2), Eval("fn:list:get([1, 2, 3], 1)"));
        Assert.Equal(Constant.TrueConstant, Eval("fn:list:contains([1, 2, 3], 2)"));
        Assert.Equal(Constant.FalseConstant, Eval("fn:list:contains([1, 2, 3], 4)"));
        Assert.Equal(Constant.ListCons(Num(0), Constant.List([Num(1)])), Eval("fn:list:cons(0, [1])"));
        Assert.Equal(Constant.Pair(Num(1), Num(2)), Eval("fn:pair(1, 2)"));
        Assert.Equal(Constant.List([Num(1), Num(2)]), Eval("fn:list(1, 2)"));
    }

    [Fact]
    public void MapAndStructFunctions()
    {
        Constant map = Eval("fn:map(/a, 1, /b, 2)");
        Assert.Equal(map, Constant.Map(new Dictionary<Constant, Constant>
        {
            [Name("/a")] = Num(1),
            [Name("/b")] = Num(2),
        }));
        Assert.Equal(Num(2), Eval("fn:map:get(fn:map(/a, 1, /b, 2), /b)"));

        Constant strct = Eval("fn:struct(/a, 1, /b, 2)");
        Assert.Equal(Num(1), Functional.Eval.EvalExpr(new ApplyFn(Symbols.Symbols.StructGet, [strct, Name("/a")]), null));
        Assert.Throws<MangleException>(() =>
            Functional.Eval.EvalExpr(new ApplyFn(Symbols.Symbols.MapGet, [map, Name("/zzz")]), null));
    }

    [Fact]
    public void NameFunctions()
    {
        Assert.Equal(Name("/foo"), Eval("fn:name:root(/foo/bar/baz)"));
        Assert.Equal(Name("/baz"), Eval("fn:name:tip(/foo/bar/baz)"));
        Assert.Equal(Constant.List([Name("/foo"), Name("/bar"), Name("/baz")]), Eval("fn:name:list(/foo/bar/baz)"));
        Assert.Equal(Str("/foo/bar"), Eval("fn:name:to_string(/foo/bar)"));
    }

    [Fact]
    public void StringFunctions()
    {
        Assert.Equal(Str("abc"), Eval("fn:string:concat(\"a\", \"b\", \"c\")"));
        Assert.Equal(Str("/abc123"), Eval("fn:string:concat(/abc, 123)"));
        Assert.Equal(Str("xyxyx"), Eval("fn:string:replace(\"xxx\", \"x\", \"xy\", 2)"));
        Assert.Equal(Str("aa"), Eval("fn:string:replace(\"aaa\", \"a\", \"\", 1)"));
    }

    [Fact]
    public void DurationFunctions()
    {
        Assert.Equal(Constant.Duration(90L * 60 * 1_000_000_000), Eval("fn:duration:parse(\"1h30m\")"));
        Assert.Equal(Constant.Float64(1.5), Eval("fn:duration:hours(fn:duration:parse(\"1h30m\"))"));
        Assert.Equal(Constant.Float64(90), Eval("fn:duration:minutes(fn:duration:parse(\"1h30m\"))"));
        Assert.Equal(Num(90L * 60 * 1_000_000_000), Eval("fn:duration:nanos(fn:duration:parse(\"1h30m\"))"));
        Assert.Equal(Constant.Duration(3_600_000_000_000), Eval("fn:duration:from_hours(1)"));
        Assert.Equal(Constant.Duration(90_000_000_000), Eval("fn:duration:from_minutes(1.5)"));
        Assert.Equal(Constant.Duration(1_500_000_000), Eval("fn:duration:from_seconds(1.5)"));
        Assert.Equal(Constant.Duration(5_400_000_000_000), Eval("fn:duration:add(fn:duration:parse(\"1h\"), fn:duration:parse(\"30m\"))"));
        Assert.Equal(Constant.Duration(7_200_000_000_000), Eval("fn:duration:mult(fn:duration:parse(\"1h\"), 2)"));
    }

    [Fact]
    public void TimeFunctions()
    {
        Constant t = Eval("fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\")");
        Assert.Equal(1705314600L * 1_000_000_000L, t.TimeValue());
        Assert.Equal(Num(2024), Eval("fn:time:year(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Num(1), Eval("fn:time:month(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Num(15), Eval("fn:time:day(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Num(10), Eval("fn:time:hour(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Num(30), Eval("fn:time:minute(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Num(0), Eval("fn:time:second(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Str("2024-01-15"), Eval("fn:time:format(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"), /day)"));
        Assert.Equal(Str("2024-01-15T10:30:00Z"), Eval("fn:time:format(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"), /second)"));
        Assert.Equal(Str("2024-01-15T10:30:00Z"), Eval("fn:time:format(fn:time:parse_rfc3339(\"2024-01-15T10:30:00.000Z\"), /nanosecond)"));
        Assert.Equal(Num(1705314600L * 1_000_000_000L), Eval("fn:time:to_unix_nanos(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
        Assert.Equal(Constant.Time(123), Eval("fn:time:from_unix_nanos(123)"));
        Assert.Equal(Constant.Time(1705314600L * 1_000_000_000L + 123_000_000L),
            Eval("fn:time:add(fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"), fn:duration:parse(\"123ms\"))"));
        Assert.Equal(Constant.Duration(60L * 1_000_000_000L),
            Eval("fn:time:sub(fn:time:parse_rfc3339(\"2024-01-15T10:31:00Z\"), fn:time:parse_rfc3339(\"2024-01-15T10:30:00Z\"))"));
    }

    [Fact]
    public void TimeTruncation()
    {
        Assert.Equal(1705314600L * 1_000_000_000L,
            Eval("fn:time:trunc(fn:time:parse_rfc3339(\"2024-01-15T10:30:45Z\"), /minute)").TimeValue());
        Assert.Equal(1705276800L * 1_000_000_000L,
            Eval("fn:time:trunc(fn:time:parse_rfc3339(\"2024-01-15T10:30:45Z\"), /day)").TimeValue());
        Assert.Equal(1705276800L * 1_000_000_000L,
            Eval("fn:time:trunc_civil(fn:time:parse_rfc3339(\"2024-01-15T10:30:45Z\"), \"UTC\", /day)").TimeValue());
    }

    [Fact]
    public void CollectReducers()
    {
        ConstSubstList MakeRow(params long[] values)
        {
            var row = new ConstSubstList();
            for (int i = 0; i < values.Length; i++)
            {
                row.Extend(new Variable("X" + i), Num(values[i]));
            }
            return row;
        }

        var rows = new List<ConstSubstList> { MakeRow(1), MakeRow(1), MakeRow(3) };
        Assert.Equal(Constant.List([Num(1), Num(1), Num(3)]),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.Collect, [new Variable("X0")]), rows));
        Assert.Equal(Constant.List([Num(1), Num(3)]),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.CollectDistinct, [new Variable("X0")]), rows));
        Assert.Equal(Num(2),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.CountDistinct, [new Variable("X0")]), rows));
        Assert.Equal(Num(3),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.Count, []), rows));
        Assert.Equal(Num(5), Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.Sum, [new Variable("X0")]), rows));
        Assert.Equal(Num(3),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.Max, [new Variable("X0")]), rows));
        Assert.Equal(Num(1),
            Functional.Eval.EvalReduceFn(new ApplyFn(Symbols.Symbols.Min, [new Variable("X0")]), rows));
    }

    [Fact]
    public void CollectToMap()
    {
        var rows = new List<ConstSubstList>
        {
            new ConstSubstList().Extend(new Variable("K"), Name("/a")).Extend(new Variable("V"), Num(1)),
            new ConstSubstList().Extend(new Variable("K"), Name("/b")).Extend(new Variable("V"), Num(2)),
            new ConstSubstList().Extend(new Variable("K"), Name("/a")).Extend(new Variable("V"), Num(3)),
        };
        Constant result = Functional.Eval.EvalReduceFn(
            new ApplyFn(Symbols.Symbols.CollectToMap, [new Variable("K"), new Variable("V")]), rows);
        Assert.Equal(Constant.Map(new Dictionary<Constant, Constant>
        {
            [Name("/a")] = Num(1),
            [Name("/b")] = Num(2),
        }), result);
    }

    [Fact]
    public void EvalAtomAndSubstitution()
    {
        var subst = new ConstSubstMap { [new Variable("X")] = Num(2) };
        Assert.Equal(Num(5), Eval("fn:plus(X, 3)", subst));

        Atom a = P.ParseAtom("foo([1, 2], X)");
        Atom evaluated = Functional.Eval.EvalAtom(a, subst);
        Assert.Equal(new Atom(new PredicateSym("foo", 2),
            [Constant.List([Num(1), Num(2)]), Num(2)]), evaluated);
    }
}
