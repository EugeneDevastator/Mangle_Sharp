using Mangle.Ast;
using Mangle.Functional;
using Xunit;
using P = Mangle.Parse.Parser;
using S = Mangle.Symbols.Symbols;

namespace Mangle.Tests;

/// <summary>Port of mangle_GO/functional/functional_test.go.</summary>
public class FunctionalFullTests
{
    private const long Hour = 3_600_000_000_000L;
    private const long Minute = 60_000_000_000L;
    private const long Second = 1_000_000_000L;
    private const long Millisecond = 1_000_000L;
    private const long Microsecond = 1_000L;

    // ---------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------

    private static Constant FunctionalFullName(string n) => Constant.Name(n);

    private static Constant FunctionalFullPair(Constant a, Constant b) => Constant.Pair(a, b);

    private static Constant FunctionalFullNum(long n) => Constant.Number(n);

    private static Constant FunctionalFullStr(string s) => Constant.String(s);

    private static Constant FunctionalFullEval(BaseTerm expr, Subst? subst = null) =>
        (Constant)Functional.Eval.EvalExpr(expr, subst);

    private static Constant FunctionalFullApply(FunctionSym fn, params BaseTerm[] args) =>
        Functional.Eval.EvalApplyFn(new ApplyFn(fn, args), new ConstSubstMap());

    private static Variable[] FunctionalFullMakeVarList(int n)
    {
        var vars = new Variable[n];
        for (int i = 0; i < n; i++)
        {
            vars[i] = new Variable("X" + i);
        }
        return vars;
    }

    private static BaseTerm[] FunctionalFullMakeVarBaseTerms(int n)
    {
        var vars = new BaseTerm[n];
        for (int i = 0; i < n; i++)
        {
            vars[i] = new Variable("X" + i);
        }
        return vars;
    }

    private static ConstSubstList FunctionalFullMakeConstSubstList(
        IReadOnlyList<Variable> vars, IReadOnlyList<Constant> columns)
    {
        var subst = new ConstSubstList();
        for (int i = 0; i < vars.Count; i++)
        {
            subst.Extend(vars[i], columns[i]);
        }
        return subst;
    }

    private static Atom FunctionalFullEvAtom(string s)
    {
        var term = (Atom)P.ParseTerm(s);
        return Functional.Eval.EvalAtom(term, null);
    }

    private static long FunctionalFullUtcNanos(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        (new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).UtcTicks -
         DateTimeOffset.UnixEpoch.UtcTicks) * 100;

    // ---------------------------------------------------------------------
    // Float arithmetic.
    // ---------------------------------------------------------------------

    [Fact]
    public void EvalFloatPlus()
    {
        (BaseTerm[] Args, Constant Want)[] tests =
        [
            ([], Constant.Float64(0)),
            ([Constant.Float64(1.5)], Constant.Float64(1.5)),
            ([Constant.Float64(1.5), Constant.Float64(2.5)], Constant.Float64(4.0)),
            ([Constant.Number(2), Constant.Float64(3.5)], Constant.Float64(5.5)),
            ([Constant.Float64(2.5), Constant.Number(1)], Constant.Float64(3.5)),
        ];
        foreach ((BaseTerm[] args, Constant want) in tests)
        {
            var expr = new ApplyFn(S.FloatPlus, args);
            Constant got = FunctionalFullEval(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void EvalDurationTimeMinMax()
    {
        Constant durations = Constant.List(
            [Constant.Duration(2 * Hour), Constant.Duration(5 * Hour), Constant.Duration(1 * Hour)]);
        Constant times = Constant.List(
        [
            Constant.Time(FunctionalFullUtcNanos(2022, 11, 24)),
            Constant.Time(FunctionalFullUtcNanos(2022, 11, 25)),
            Constant.Time(FunctionalFullUtcNanos(2022, 11, 26)),
        ]);

        (string Name, FunctionSym Fn, Constant List, Constant Want)[] tests =
        [
            ("max duration", S.DurationMax, durations, Constant.Duration(5 * Hour)),
            ("min duration", S.DurationMin, durations, Constant.Duration(1 * Hour)),
            ("max time", S.TimeMax, times, Constant.Time(FunctionalFullUtcNanos(2022, 11, 26))),
            ("min time", S.TimeMin, times, Constant.Time(FunctionalFullUtcNanos(2022, 11, 24))),
        ];
        foreach ((string _, FunctionSym fn, Constant list, Constant want) in tests)
        {
            var expr = new ApplyFn(fn, [list]);
            Constant got = FunctionalFullApply(fn, list);
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void EvalFloatReducersPropagateNaN()
    {
        Constant list = Constant.List(
            [Constant.Float64(2.0), Constant.Float64(double.NaN), Constant.Float64(5.0), Constant.Float64(1.0)]);

        FunctionSym[] fns = [S.FloatMax, S.FloatMin, S.FloatSum];
        foreach (FunctionSym fn in fns)
        {
            Constant got = FunctionalFullApply(fn, list);
            Assert.True(double.IsNaN(got.Float64Value()));
        }
    }

    [Fact]
    public void EvalSumDuration()
    {
        Constant list = Constant.List(
            [Constant.Duration(2 * Hour), Constant.Duration(5 * Hour), Constant.Duration(1 * Hour)]);
        Constant got = FunctionalFullApply(S.DurationSum, list);
        Assert.Equal(Constant.Duration(8 * Hour), got);
    }

    [Fact]
    public void EvalMinMaxSumMixedTypesFails()
    {
        Constant mixed = Constant.List(
        [
            Constant.Duration(2 * Hour),
            Constant.Number(5),
            Constant.Time(FunctionalFullUtcNanos(2022, 11, 24)),
        ]);
        FunctionSym[] fns = [S.Max, S.Min, S.Sum];
        foreach (FunctionSym fn in fns)
        {
            var expr = new ApplyFn(fn, [mixed]);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    [Fact]
    public void EvalReducerWrongElementTypeFails()
    {
        Constant number = Constant.List([Constant.Number(1), Constant.Number(2)]);
        Constant duration = Constant.List([Constant.Duration(Hour)]);
        Constant tm = Constant.List([Constant.Time(0)]);

        (string Name, FunctionSym Fn, Constant List)[] tests =
        [
            ("fn:min rejects durations", S.Min, duration),
            ("fn:max rejects durations", S.Max, duration),
            ("fn:sum rejects durations", S.Sum, duration),
            ("fn:min rejects time", S.Min, tm),
            ("fn:max rejects time", S.Max, tm),
            ("fn:sum rejects time", S.Sum, tm),
            ("fn:duration:min rejects numbers", S.DurationMin, number),
            ("fn:duration:max rejects numbers", S.DurationMax, number),
            ("fn:duration:sum rejects times", S.DurationSum, tm),
            ("fn:time:max rejects numbers", S.TimeMax, number),
            ("fn:time:min rejects durations", S.TimeMin, duration),
        ];
        foreach ((string _, FunctionSym fn, Constant list) in tests)
        {
            var expr = new ApplyFn(fn, [list]);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    // ---------------------------------------------------------------------
    // List membership and reducers.
    // ---------------------------------------------------------------------

    [Fact]
    public void ListContains()
    {
        (BaseTerm ListTerm, BaseTerm MemberTerm, Constant Want, Subst Subst)[] tests =
        [
            (Constant.List([Constant.Number(10), Constant.Number(11), Constant.Number(2)]),
                Constant.Number(2), Constant.TrueConstant, new ConstSubstMap()),
            (Constant.ListNil, Constant.Number(2), Constant.FalseConstant, new ConstSubstMap()),
            (Constant.List([Constant.Number(10)]), Constant.Number(2), Constant.FalseConstant, new ConstSubstMap()),
            (Constant.List([Constant.Number(10)]), new Variable("X"), Constant.FalseConstant,
                new ConstSubstMap { [new Variable("X")] = Constant.Number(2) }),
            (Constant.List([Constant.Number(2)]), new Variable("X"), Constant.TrueConstant,
                new ConstSubstMap { [new Variable("X")] = Constant.Number(2) }),
            (new Variable("Y"), new Variable("X"), Constant.TrueConstant,
                new ConstSubstMap
                {
                    [new Variable("X")] = Constant.Number(2),
                    [new Variable("Y")] = Constant.List([Constant.Number(2)]),
                }),
        ];
        foreach ((BaseTerm listTerm, BaseTerm memberTerm, Constant want, Subst subst) in tests)
        {
            var term = new ApplyFn(S.ListContains, [listTerm, memberTerm]);
            Constant got = FunctionalFullEval(term, subst);
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void ReducerCollect()
    {
        (Constant[][] Rows, Constant Want)[] tests =
        [
            (
                [[Constant.Number(1)], [Constant.Number(1)], [Constant.Number(3)]],
                Constant.List([Constant.Number(1), Constant.Number(1), Constant.Number(3)])
            ),
            (
                [
                    [Constant.Number(1), Constant.Number(2)],
                    [Constant.Number(1), Constant.Number(2)],
                    [Constant.Number(3), Constant.Number(4)],
                ],
                Constant.List(
                [
                    FunctionalFullPair(Constant.Number(1), Constant.Number(2)),
                    FunctionalFullPair(Constant.Number(1), Constant.Number(2)),
                    FunctionalFullPair(Constant.Number(3), Constant.Number(4)),
                ])
            ),
            (
                [
                    [Constant.Number(1), Constant.Number(2), Constant.Number(7)],
                    [Constant.Number(3), Constant.Number(4), Constant.Number(7)],
                ],
                Constant.List(
                [
                    FunctionalFullPair(Constant.Number(1),
                        FunctionalFullPair(Constant.Number(2), Constant.Number(7))),
                    FunctionalFullPair(Constant.Number(3),
                        FunctionalFullPair(Constant.Number(4), Constant.Number(7))),
                ])
            ),
        ];
        foreach ((Constant[][] rowsData, Constant want) in tests)
        {
            int width = rowsData[0].Length;
            var rows = rowsData
                .Select(row => FunctionalFullMakeConstSubstList(FunctionalFullMakeVarList(width), row))
                .ToList();
            var expr = new ApplyFn(S.Collect, FunctionalFullMakeVarBaseTerms(width));
            Constant got = Functional.Eval.EvalReduceFn(expr, rows);
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void ReducerCollectCountDistinct()
    {
        (Constant[][] Rows, Constant Want)[] tests =
        [
            (
                [[Constant.Number(1)], [Constant.Number(1)], [Constant.Number(3)]],
                Constant.List([Constant.Number(1), Constant.Number(3)])
            ),
            (
                [
                    [Constant.Number(1), Constant.Number(2)],
                    [Constant.Number(1), Constant.Number(2)],
                    [Constant.Number(3), Constant.Number(4)],
                ],
                Constant.List(
                [
                    FunctionalFullPair(Constant.Number(1), Constant.Number(2)),
                    FunctionalFullPair(Constant.Number(3), Constant.Number(4)),
                ])
            ),
            (
                [
                    [Constant.Number(1), Constant.Number(2), Constant.Number(7)],
                    [Constant.Number(3), Constant.Number(4), Constant.Number(7)],
                ],
                Constant.List(
                [
                    FunctionalFullPair(Constant.Number(1),
                        FunctionalFullPair(Constant.Number(2), Constant.Number(7))),
                    FunctionalFullPair(Constant.Number(3),
                        FunctionalFullPair(Constant.Number(4), Constant.Number(7))),
                ])
            ),
        ];
        foreach ((Constant[][] rowsData, Constant want) in tests)
        {
            int width = rowsData[0].Length;
            var rows = rowsData
                .Select(row => FunctionalFullMakeConstSubstList(FunctionalFullMakeVarList(width), row))
                .ToList();

            var expr = new ApplyFn(S.CollectDistinct, FunctionalFullMakeVarBaseTerms(width));
            Constant got = Functional.Eval.EvalReduceFn(expr, rows);
            Assert.Equal(want, got);

            expr = new ApplyFn(S.CountDistinct, FunctionalFullMakeVarBaseTerms(width));
            got = Functional.Eval.EvalReduceFn(expr, rows);
            long expected = want.ListValues().LongCount();
            Assert.Equal(Constant.Number(expected), got);
        }
    }

    [Fact]
    public void ReducerMinMaxSum()
    {
        (Constant[][] Rows, Constant WantMin, Constant WantMax, Constant WantSum, Constant WantAvg)[] tests =
        [
            (
                [[Constant.Number(1)], [Constant.Number(1)], [Constant.Number(3)]],
                Constant.Number(1),
                Constant.Number(3),
                Constant.Number(5),
                Constant.Float64((1.0 + 1.0 + 3.0) / 3.0)
            ),
            (
                [],
                Constant.Number(long.MaxValue),
                Constant.Number(long.MinValue),
                Constant.Number(0),
                Constant.Float64(double.NaN)
            ),
        ];
        foreach ((Constant[][] rowsData, Constant wantMin, Constant wantMax, Constant wantSum, Constant wantAvg) in tests)
        {
            var rows = new List<ConstSubstList>();
            foreach (Constant[] row in rowsData)
            {
                rows.Add(FunctionalFullMakeConstSubstList([new Variable("X")], row));
            }

            Constant gotMax = Functional.Eval.EvalReduceFn(new ApplyFn(S.Max, [new Variable("X")]), rows);
            Assert.Equal(wantMax, gotMax);

            Constant gotMin = Functional.Eval.EvalReduceFn(new ApplyFn(S.Min, [new Variable("X")]), rows);
            Assert.Equal(wantMin, gotMin);

            Constant gotSum = Functional.Eval.EvalReduceFn(new ApplyFn(S.Sum, [new Variable("X")]), rows);
            Assert.Equal(wantSum, gotSum);

            Constant gotAvg = Functional.Eval.EvalReduceFn(new ApplyFn(S.Avg, [new Variable("X")]), rows);
            Assert.Equal(wantAvg, gotAvg);
        }
    }

    [Fact]
    public void ReducerMinMaxSumNegative()
    {
        Constant[][] rowsData =
        [
            [Constant.Number(1)],
            [Constant.Float64(1.0)],
            [Constant.Number(3)],
        ];
        var rows = new List<ConstSubstList>();
        foreach (Constant[] row in rowsData)
        {
            rows.Add(FunctionalFullMakeConstSubstList([new Variable("X")], row));
        }
        Assert.Throws<MangleException>(() =>
            Functional.Eval.EvalReduceFn(new ApplyFn(S.Max, [new Variable("X")]), rows));
        Assert.Throws<MangleException>(() =>
            Functional.Eval.EvalReduceFn(new ApplyFn(S.Min, [new Variable("X")]), rows));
        Assert.Throws<MangleException>(() =>
            Functional.Eval.EvalReduceFn(new ApplyFn(S.Sum, [new Variable("X")]), rows));
    }

    [Fact]
    public void ReducerFloatMinMaxSum()
    {
        (Constant[][] Rows, Constant WantMin, Constant WantMax, Constant WantSum)[] tests =
        [
            (
                [[Constant.Float64(1.0)], [Constant.Float64(1.1)], [Constant.Float64(3.0)]],
                Constant.Float64(1.0),
                Constant.Float64(3.0),
                Constant.Float64(5.1)
            ),
            (
                [],
                Constant.Float64(double.MaxValue),
                Constant.Float64(-1 * double.MaxValue),
                Constant.Float64(0.0)
            ),
        ];
        foreach ((Constant[][] rowsData, Constant wantMin, Constant wantMax, Constant wantSum) in tests)
        {
            var rows = new List<ConstSubstList>();
            foreach (Constant[] row in rowsData)
            {
                rows.Add(FunctionalFullMakeConstSubstList([new Variable("X")], row));
            }

            Constant gotMax = Functional.Eval.EvalReduceFn(new ApplyFn(S.FloatMax, [new Variable("X")]), rows);
            Assert.Equal(wantMax, gotMax);

            Constant gotMin = Functional.Eval.EvalReduceFn(new ApplyFn(S.FloatMin, [new Variable("X")]), rows);
            Assert.Equal(wantMin, gotMin);

            Constant gotSum = Functional.Eval.EvalReduceFn(new ApplyFn(S.FloatSum, [new Variable("X")]), rows);
            Assert.Equal(wantSum, gotSum);
        }
    }

    // ---------------------------------------------------------------------
    // Function evaluation.
    // ---------------------------------------------------------------------

    [Fact]
    public void EvalApplyFn()
    {
        Constant mapWant = Constant.Map(new Dictionary<Constant, Constant>
        {
            [Constant.Number(1)] = Constant.String("v"),
            [Constant.Number(2)] = Constant.String("foo"),
        });
        Constant structWant = Constant.Struct(new Dictionary<Constant, Constant>
        {
            [FunctionalFullName("/field1")] = Constant.String("value"),
            [FunctionalFullName("/field2")] = Constant.Number(32),
        });

        (string Name, ApplyFn Expr, Constant Want)[] tests =
        [
            ("construct a pair",
                new ApplyFn(S.Pair, [Constant.String("hello"), Constant.Number(2)]),
                FunctionalFullPair(Constant.String("hello"), Constant.Number(2))),
            ("construct a tuple, case pair",
                new ApplyFn(S.Tuple, [Constant.String("hello"), Constant.Number(2)]),
                FunctionalFullPair(Constant.String("hello"), Constant.Number(2))),
            ("construct a tuple, case single-element tuple",
                new ApplyFn(S.Tuple, [Constant.String("hello")]),
                Constant.String("hello")),
            ("construct a tuple, case more than two elements",
                new ApplyFn(S.Tuple, [Constant.String("hello"), Constant.Number(2), Constant.Number(32)]),
                FunctionalFullPair(Constant.String("hello"),
                    FunctionalFullPair(Constant.Number(2), Constant.Number(32)))),
            ("construct a list",
                new ApplyFn(S.List, [Constant.String("hello"), Constant.Number(2), Constant.Number(32)]),
                Constant.List([Constant.String("hello"), Constant.Number(2), Constant.Number(32)])),
            ("get element of list",
                new ApplyFn(S.ListGet,
                [
                    Constant.List([Constant.String("hello"), Constant.Number(2), Constant.Number(32)]),
                    Constant.Number(2),
                ]),
                Constant.Number(32)),
            ("min of number list",
                new ApplyFn(S.Min,
                    [Constant.List([Constant.Number(2), Constant.Number(5), Constant.Number(32)])]),
                Constant.Number(2)),
            ("sum of number list",
                new ApplyFn(S.Sum,
                    [Constant.List([Constant.Number(2), Constant.Number(5), Constant.Number(32)])]),
                Constant.Number(39)),
            ("floatmax of float64 list",
                new ApplyFn(S.FloatMax,
                    [Constant.List([Constant.Float64(2.0), Constant.Float64(5.0), Constant.Float64(32.0)])]),
                Constant.Float64(32.0)),
            ("append element to empty list",
                new ApplyFn(S.Append, [Constant.ListNil, Constant.String("hello")]),
                Constant.List([Constant.String("hello")])),
            ("append element to list",
                new ApplyFn(S.Append,
                    [Constant.List([Constant.Number(2), Constant.Number(32)]), Constant.String("hello")]),
                Constant.List([Constant.Number(2), Constant.Number(32), Constant.String("hello")])),
            ("length of empty list",
                new ApplyFn(S.Len, [Constant.ListNil]),
                Constant.Number(0)),
            ("length of list",
                new ApplyFn(S.Len, [Constant.ListCons(Constant.String("hello"), Constant.ListNil)]),
                Constant.Number(1)),
            ("construct a map",
                new ApplyFn(S.Map,
                    [Constant.Number(1), Constant.String("v"), Constant.Number(2), Constant.String("foo")]),
                mapWant),
            ("lookup map",
                new ApplyFn(S.MapGet,
                [
                    new ApplyFn(S.Map,
                        [Constant.Number(1), Constant.String("v"), Constant.Number(2), Constant.String("foo")]),
                    Constant.Number(1),
                ]),
                Constant.String("v")),
            ("lookup map 2",
                new ApplyFn(S.MapGet,
                [
                    new ApplyFn(S.Map,
                        [Constant.Number(1), Constant.String("v"), Constant.Number(2), Constant.String("foo")]),
                    Constant.Number(2),
                ]),
                Constant.String("foo")),
            ("construct a struct",
                new ApplyFn(S.Struct,
                [
                    FunctionalFullName("/field1"), Constant.String("value"),
                    FunctionalFullName("/field2"), Constant.Number(32),
                ]),
                structWant),
            ("field access",
                new ApplyFn(S.StructGet,
                [
                    new ApplyFn(S.Struct,
                    [
                        FunctionalFullName("/field1"), Constant.String("value"),
                        FunctionalFullName("/field2"), Constant.Number(32),
                    ]),
                    FunctionalFullName("/field1"),
                ]),
                Constant.String("value")),
            ("field access 2",
                new ApplyFn(S.StructGet,
                [
                    new ApplyFn(S.Struct,
                    [
                        FunctionalFullName("/field1"), Constant.String("value"),
                        FunctionalFullName("/field2"), Constant.Number(32),
                    ]),
                    FunctionalFullName("/field2"),
                ]),
                Constant.Number(32)),
        ];
        foreach ((string _, ApplyFn expr, Constant want) in tests)
        {
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void EvalApplyFnNegative()
    {
        ApplyFn[] tests =
        [
            new(S.Len, [Constant.Number(23)]),
            new(S.ListGet, [Constant.Number(23), Constant.Number(23)]),
            new(S.Append, [Constant.Number(23), Constant.Number(23)]),
            new(S.ListGet, [Constant.ListNil, Constant.Number(1)]),
            new(S.MapGet,
            [
                new ApplyFn(S.Map,
                    [Constant.Number(1), Constant.String("v"), Constant.Number(2), Constant.String("foo")]),
                Constant.Number(3),
            ]),
            new(S.StructGet,
            [
                new ApplyFn(S.Struct,
                [
                    FunctionalFullName("/field1"), Constant.String("value"),
                    FunctionalFullName("/field2"), Constant.Number(32),
                ]),
                FunctionalFullName("/field3"),
            ]),
        ];
        foreach (ApplyFn expr in tests)
        {
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    [Fact]
    public void RoundTrip()
    {
        Atom[] tests =
        [
            FunctionalFullEvAtom("bar(/abc, 1, 'def')"),
            FunctionalFullEvAtom("bar([/abc],1,/def)"),
            FunctionalFullEvAtom("bar([/abc, /def], 1, /def)"),
            FunctionalFullEvAtom("baz([/abc : 1,  /def : 2], 1, /def)"),
            FunctionalFullEvAtom("baz({/abc : 1,  /def : 2}, 1, /def)"),
        ];
        foreach (Atom test in tests)
        {
            Atom atom = P.ParseAtom(test.ToString());
            atom = Functional.Eval.EvalAtom(atom, null);
            Assert.True(atom.Equals(test), $"({atom}).Equals({test}) = false expected true");
        }
    }

    [Fact]
    public void NumberToString()
    {
        (Constant Want, BaseTerm[] Input)[] tests =
        [
            (Constant.String("123"), [Constant.Number(123)]),
            (Constant.String("-42"), [Constant.Number(-42)]),
        ];
        foreach ((Constant want, BaseTerm[] input) in tests)
        {
            var term = new ApplyFn(S.NumberToString, input);
            Constant got = FunctionalFullEval(term, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void NumberToStringFailure()
    {
        BaseTerm[][] tests =
        [
            [Constant.Float64(3.14)],
            [Constant.String("abc")],
        ];
        foreach (BaseTerm[] input in tests)
        {
            var term = new ApplyFn(S.NumberToString, input);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalExpr(term, new ConstSubstMap()));
        }
    }

    [Fact]
    public void Float64ToString()
    {
        (Constant Want, BaseTerm[] Input)[] tests =
        [
            (Constant.String("123"), [Constant.Float64(123)]),
            (Constant.String("-3.14"), [Constant.Float64(-3.14)]),
            (Constant.String("1000000"), [Constant.Float64(1000000)]),
            (Constant.String("1000001"), [Constant.Float64(1000001)]),
            (Constant.String("0.123456789"), [Constant.Float64(0.123456789)]),
            (Constant.String("0.999999999"), [Constant.Float64(0.999999999)]),
        ];
        foreach ((Constant want, BaseTerm[] input) in tests)
        {
            var term = new ApplyFn(S.Float64ToString, input);
            Constant got = FunctionalFullEval(term, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void Float64ToStringFailure()
    {
        BaseTerm[][] tests =
        [
            [Constant.Number(42)],
            [Constant.String("abc")],
        ];
        foreach (BaseTerm[] input in tests)
        {
            var term = new ApplyFn(S.Float64ToString, input);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalExpr(term, new ConstSubstMap()));
        }
    }

    [Fact]
    public void NameFuns()
    {
        (string Name, ApplyFn Expr, Constant Want)[] tests =
        [
            ("name root single part",
                new ApplyFn(S.NameRoot, [FunctionalFullName("/a")]),
                FunctionalFullName("/a")),
            ("name root",
                new ApplyFn(S.NameRoot, [FunctionalFullName("/a/b/c")]),
                FunctionalFullName("/a")),
            ("name list single part",
                new ApplyFn(S.NameList, [FunctionalFullName("/a")]),
                Constant.List([FunctionalFullName("/a")])),
            ("name list",
                new ApplyFn(S.NameList, [FunctionalFullName("/a/b/c")]),
                Constant.List(
                    [FunctionalFullName("/a"), FunctionalFullName("/b"), FunctionalFullName("/c")])),
            ("name tip",
                new ApplyFn(S.NameTip, [FunctionalFullName("/a/b/c")]),
                FunctionalFullName("/c")),
            ("name tip single part",
                new ApplyFn(S.NameTip, [FunctionalFullName("/c")]),
                FunctionalFullName("/c")),
        ];
        foreach ((string _, ApplyFn expr, Constant want) in tests)
        {
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void NameToString()
    {
        Constant name = FunctionalFullName("/named/constant");
        var term = new ApplyFn(S.NameToString, [name]);
        Constant got = FunctionalFullEval(term, new ConstSubstMap());
        Assert.Equal(Constant.String("/named/constant"), got);
    }

    [Fact]
    public void NameToStringFailure()
    {
        BaseTerm[][] tests =
        [
            [Constant.Float64(3.14)],
            [Constant.String("abc")],
        ];
        foreach (BaseTerm[] input in tests)
        {
            var term = new ApplyFn(S.NameToString, input);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalExpr(term, new ConstSubstMap()));
        }
    }

    [Fact]
    public void StringConcatenate()
    {
        (Constant Want, BaseTerm[] Input)[] tests =
        [
            (Constant.String(""), []),
            (Constant.String("abc"), [Constant.String("abc")]),
            (Constant.String("abc123"), [Constant.String("abc"), Constant.String("123")]),
            (Constant.String("3.14"), [Constant.Float64(3.14)]),
            (Constant.String("42"), [Constant.Number(42)]),
        ];
        foreach ((Constant want, BaseTerm[] input) in tests)
        {
            var term = new ApplyFn(S.StringConcatenate, input);
            Constant got = FunctionalFullEval(term, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void StringReplace()
    {
        (string Provided, string Old, string New, long Count, Constant Want)[] tests =
        [
            ("borked", "o", "0", 1, Constant.String("b0rked")),
            ("aaa", "a", "b", 2, Constant.String("bba")),
            ("aaa", "a", "b", -1, Constant.String("bbb")),
            ("/a/b/c", "/", "", -1, Constant.String("abc")),
        ];
        foreach ((string provided, string old, string @new, long count, Constant want) in tests)
        {
            var term = new ApplyFn(S.StringReplace,
            [
                Constant.String(provided),
                Constant.String(old),
                Constant.String(@new),
                Constant.Number(count),
            ]);
            Constant got = FunctionalFullEval(term, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void StringConcatenateForNameConstant()
    {
        Constant name = FunctionalFullName("/named/constant");
        var term = new ApplyFn(S.StringConcatenate, [name]);
        Constant got = FunctionalFullEval(term, new ConstSubstMap());
        Assert.Equal(Constant.String("/named/constant"), got);
    }

    [Fact]
    public void StringConcatenateFailure()
    {
        BaseTerm[][] tests =
        [
            [Constant.ListNil],
            [Constant.String("abc"), Constant.ListNil],
        ];
        foreach (BaseTerm[] input in tests)
        {
            var term = new ApplyFn(S.StringConcatenate, input);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalExpr(term, new ConstSubstMap()));
        }
    }

    [Fact]
    public void Sqrt()
    {
        (Constant Arg, Constant Want)[] tests =
        [
            (Constant.Number(0), Constant.Float64(0)),
            (Constant.Number(4), Constant.Float64(2)),
            (Constant.Number(9), Constant.Float64(3)),
            (Constant.Float64(2.25), Constant.Float64(1.5)),
        ];
        foreach ((Constant arg, Constant want) in tests)
        {
            var term = new ApplyFn(S.Sqrt, [arg]);
            Constant got = FunctionalFullEval(term, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void SqrtNegative()
    {
        var term = new ApplyFn(S.Sqrt, [Constant.Number(-1)]);
        Constant got = FunctionalFullEval(term, new ConstSubstMap());
        Assert.True(double.IsNaN(got.Float64Value()));
    }

    // ---------------------------------------------------------------------
    // collect_to_map.
    // ---------------------------------------------------------------------

    [Fact]
    public void ReducerCollectToMap()
    {
        (string Name, Constant[][] Rows)[] tests =
        [
            (
                "simple key-value pairs",
                [
                    [FunctionalFullName("/key1"), Constant.Number(1)],
                    [FunctionalFullName("/key2"), Constant.Number(2)],
                    [FunctionalFullName("/key3"), Constant.Number(3)],
                ]
            ),
            (
                "duplicate keys (should use first occurrence)",
                [
                    [FunctionalFullName("/key1"), Constant.Number(1)],
                    [FunctionalFullName("/key2"), Constant.Number(2)],
                    [FunctionalFullName("/key1"), Constant.Number(10)],
                ]
            ),
            ("empty input", []),
        ];

        foreach ((string _, Constant[][] rowsData) in tests)
        {
            var rows = new List<ConstSubstList>();
            foreach (Constant[] row in rowsData)
            {
                if (row.Length > 0)
                {
                    rows.Add(FunctionalFullMakeConstSubstList(FunctionalFullMakeVarList(row.Length), row));
                }
            }

            BaseTerm[] args = [new Variable("X0"), new Variable("X1")];
            var expr = new ApplyFn(S.CollectToMap, args);
            Constant got = Functional.Eval.EvalReduceFn(expr, rows);

            Assert.Equal(ConstantType.MapShape, got.Type);

            if (rowsData.Length == 0)
            {
                Assert.True(got.IsMapNil);
                continue;
            }

            var expectedKeys = new Dictionary<Constant, Constant>();
            foreach (Constant[] row in rowsData)
            {
                if (!expectedKeys.ContainsKey(row[0]))
                {
                    expectedKeys[row[0]] = row[1];
                }
            }

            var actualEntries = new Dictionary<Constant, Constant>();
            foreach (KeyValuePair<Constant, Constant> kv in got.MapValues())
            {
                actualEntries[kv.Key] = kv.Value;
            }

            Assert.Equal(expectedKeys.Count, actualEntries.Count);
            foreach (KeyValuePair<Constant, Constant> kv in expectedKeys)
            {
                Assert.True(actualEntries.TryGetValue(kv.Key, out Constant? actualVal), $"Missing key {kv.Key}");
                Assert.Equal(kv.Value, actualVal);
            }
        }
    }

    [Fact]
    public void CollectToMapIntegration()
    {
        Constant[] keyVals =
        [
            FunctionalFullName("/key1"), Constant.Number(100),
            FunctionalFullName("/key2"), Constant.Number(200),
            FunctionalFullName("/key3"), Constant.Number(300),
        ];

        var mapExpr = new ApplyFn(S.Map,
            [keyVals[0], keyVals[1], keyVals[2], keyVals[3], keyVals[4], keyVals[5]]);

        Constant result = Functional.Eval.EvalApplyFn(mapExpr, new ConstSubstMap());
        Assert.Equal(ConstantType.MapShape, result.Type);

        var lookup1 = new ApplyFn(S.MapGet, [result, keyVals[0]]);
        Constant val1 = Functional.Eval.EvalApplyFn(lookup1, new ConstSubstMap());
        Assert.Equal(keyVals[1], val1);
    }

    [Fact]
    public void ReducerCollectToMapErrors()
    {
        (string Name, BaseTerm[] Args, string ExpectedErr)[] tests =
        [
            (
                "wrong number of arguments - too few",
                [new Variable("X0")],
                "collect_to_map requires exactly 2 arguments (key, value), got 1"
            ),
            (
                "wrong number of arguments - too many",
                [new Variable("X0"), new Variable("X1"), new Variable("X2")],
                "collect_to_map requires exactly 2 arguments (key, value), got 3"
            ),
        ];

        foreach ((string _, BaseTerm[] args, string expectedErr) in tests)
        {
            var expr = new ApplyFn(S.CollectToMap, args);
            var rows = new List<ConstSubstList>();
            MangleException err = Assert.Throws<MangleException>(() =>
                Functional.Eval.EvalReduceFn(expr, rows));
            Assert.Equal(expectedErr, err.Message);
        }
    }

    // ---------------------------------------------------------------------
    // Time functions.
    // ---------------------------------------------------------------------

    [Fact]
    public void TimeNow()
    {
        var expr = new ApplyFn(S.TimeNow, Array.Empty<BaseTerm>());
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(ConstantType.TimeType, got.Type);
        Assert.True(got.TimeValue() > 0);
    }

    [Fact]
    public void TimeAdd()
    {
        long baseNanos = 1705314600000000000L;
        long hourNanos = 3600000000000L;

        var expr = new ApplyFn(S.TimeAdd, [Constant.Time(baseNanos), Constant.Duration(hourNanos)]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Time(baseNanos + hourNanos), got);
    }

    [Fact]
    public void TimeSub()
    {
        long t1 = 1705318200000000000L;
        long t2 = 1705314600000000000L;

        var expr = new ApplyFn(S.TimeSub, [Constant.Time(t1), Constant.Time(t2)]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Duration(t1 - t2), got);
    }

    [Fact]
    public void TimeFormat()
    {
        long nanos = 1705314600123456789L;

        (string Precision, string Want)[] tests =
        [
            ("/second", "2024-01-15T10:30:00Z"),
            ("/millisecond", "2024-01-15T10:30:00.123Z"),
            ("/microsecond", "2024-01-15T10:30:00.123456Z"),
        ];

        foreach ((string precision, string want) in tests)
        {
            var expr = new ApplyFn(S.TimeFormat, [Constant.Time(nanos), FunctionalFullName(precision)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.String(want), got);
        }
    }

    [Fact]
    public void TimeFormatNanosecond()
    {
        long nanos = 1705314600123456789L;

        var expr = new ApplyFn(S.TimeFormat,
            [Constant.Time(nanos), FunctionalFullName("/nanosecond")]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.String("2024-01-15T10:30:00.123456789Z"), got);
    }

    [Fact]
    public void TimeFormatCivil()
    {
        long nanos = 1705314600000000000L;

        (string Tz, string Precision, string Want)[] tests =
        [
            ("America/Los_Angeles", "/hour", "2024-01-15T02-08:00"),
            ("America/Los_Angeles", "/second", "2024-01-15T02:30:00-08:00"),
            ("Europe/Berlin", "/hour", "2024-01-15T11+01:00"),
            ("Europe/Berlin", "/second", "2024-01-15T11:30:00+01:00"),
            ("UTC", "/second", "2024-01-15T10:30:00Z"),
        ];

        foreach ((string tz, string precision, string want) in tests)
        {
            var expr = new ApplyFn(S.TimeFormatCivil,
                [Constant.Time(nanos), Constant.String(tz), FunctionalFullName(precision)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.String(want), got);
        }
    }

    [Fact]
    public void TimeFormatInvalid()
    {
        long nanos = 1705314600000000000L;
        var expr = new ApplyFn(S.TimeFormat,
            [Constant.Time(nanos), FunctionalFullName("/invalid")]);
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
    }

    [Fact]
    public void TimeParse()
    {
        (string TimeString, long WantNanos)[] tests =
        [
            ("2024-01-15T10:30:00Z", 1705314600000000000L),
            ("2024-01-15T10:30:00+02:00", 1705307400000000000L),
        ];
        foreach ((string timeString, long wantNanos) in tests)
        {
            var expr = new ApplyFn(S.TimeParseRFC3339, [Constant.String(timeString)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Time(wantNanos), got);
        }
    }

    [Fact]
    public void TimeParseCivil()
    {
        (string TimeString, string Tz, long WantNanos)[] tests =
        [
            ("2024-01-15T10:30:00", "UTC", 1705314600000000000L),
            ("2024-01-15T10:30:00", "America/Los_Angeles", 1705343400000000000L),
            ("2024-01-15T10:30:00", "Europe/Berlin", 1705311000000000000L),
            ("2024-01-15T10:30:00.123456789", "UTC", 1705314600123456789L),
        ];
        foreach ((string timeString, string tz, long wantNanos) in tests)
        {
            var expr = new ApplyFn(S.TimeParseCivil, [Constant.String(timeString), Constant.String(tz)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Time(wantNanos), got);
        }
    }

    [Fact]
    public void TimeParseCivilNegative()
    {
        (string TimeString, string Tz)[] tests =
        [
            ("2024-01-15T10:30:00Z", "America/Los_Angeles"),
            ("2024-01-15T10:30:00+02:00", "Europe/Berlin"),
            ("invalid", "UTC"),
            ("2024-01-15T10:30:00", "Unknown/Timezone"),
        ];
        foreach ((string timeString, string tz) in tests)
        {
            var expr = new ApplyFn(S.TimeParseCivil, [Constant.String(timeString), Constant.String(tz)]);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    [Fact]
    public void TimeComponents()
    {
        long nanos = 1705314645000000000L;

        (string Name, FunctionSym Fn, Constant Want)[] tests =
        [
            ("year", S.TimeYear, Constant.Number(2024)),
            ("month", S.TimeMonth, Constant.Number(1)),
            ("day", S.TimeDay, Constant.Number(15)),
            ("hour", S.TimeHour, Constant.Number(10)),
            ("minute", S.TimeMinute, Constant.Number(30)),
            ("second", S.TimeSecond, Constant.Number(45)),
        ];
        foreach ((string _, FunctionSym fn, Constant want) in tests)
        {
            var expr = new ApplyFn(fn, [Constant.Time(nanos)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void TimeUnixNanos()
    {
        long nanos = 1705314600000000000L;

        var expr = new ApplyFn(S.TimeToUnixNanos, [Constant.Time(nanos)]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Number(nanos), got);

        expr = new ApplyFn(S.TimeFromUnixNanos, [Constant.Number(nanos)]);
        got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Time(nanos), got);
    }

    [Fact]
    public void TimeTrunc()
    {
        long nanos = 1705314645123456789L;

        (string Unit, long WantNanos)[] tests =
        [
            ("/day", 1705276800000000000L),
            ("/hour", 1705312800000000000L),
            ("/minute", 1705314600000000000L),
            ("/second", 1705314645000000000L),
            ("/millisecond", 1705314645123000000L),
            ("/microsecond", 1705314645123456000L),
            ("/nanosecond", 1705314645123456789L),
        ];
        foreach ((string unit, long wantNanos) in tests)
        {
            var expr = new ApplyFn(S.TimeTrunc, [Constant.Time(nanos), FunctionalFullName(unit)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Time(wantNanos), got);
        }
    }

    [Fact]
    public void TimeTruncInvalid()
    {
        long nanos = 1705314600000000000L;
        var expr = new ApplyFn(S.TimeTrunc,
            [Constant.Time(nanos), FunctionalFullName("/year")]);
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
    }

    [Fact]
    public void TimeTruncCivil()
    {
        (string Name, long Nanos, string Unit, string Tz, long WantNanos)[] tests =
        [
            ("week_utc", 1705579200000000000L, "/week", "UTC", 1705276800000000000L),
            ("week_sunday_night_utc", 1705881599000000000L, "/week", "UTC", 1705276800000000000L),
            ("month_utc", 1705314645000000000L, "/month", "UTC", 1704067200000000000L),
            ("year_utc", 1718447445000000000L, "/year", "UTC", 1704067200000000000L),
            ("day_la_crosses_date", 1705284000000000000L, "/day", "America/Los_Angeles", 1705219200000000000L),
            ("day_la_dst", 1710086400000000000L, "/day", "America/Los_Angeles", 1710057600000000000L),
        ];
        foreach ((string _, long nanos, string unit, string tz, long wantNanos) in tests)
        {
            var expr = new ApplyFn(S.TimeTruncCivil,
                [Constant.Time(nanos), Constant.String(tz), FunctionalFullName(unit)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Time(wantNanos), got);
        }
    }

    [Fact]
    public void TimeTruncCivilInvalid()
    {
        long nanos = 1705314600000000000L;

        (string Name, string Unit, string Tz)[] tests =
        [
            ("unknown_unit", "/fortnight", "UTC"),
            ("fixed_unit_not_allowed", "/hour", "UTC"),
            ("unknown_timezone", "/day", "Mars/Olympus_Mons"),
        ];
        foreach ((string _, string unit, string tz) in tests)
        {
            var expr = new ApplyFn(S.TimeTruncCivil,
                [Constant.Time(nanos), Constant.String(tz), FunctionalFullName(unit)]);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    [Fact]
    public void TimeAddCivil()
    {
        (string Name, long Nanos, string Tz, long N, string Unit, long WantNanos)[] tests =
        [
            ("day_utc", 1705314645000000000L, "UTC", 1, "/day", 1705401045000000000L),
            ("day_la_spring_forward", 1710014400000000000L, "America/Los_Angeles", 1, "/day", 1710097200000000000L),
            ("day_la_fall_back", 1730574000000000000L, "America/Los_Angeles", 1, "/day", 1730664000000000000L),
            ("week_la_across_dst", 1709913600000000000L, "America/Los_Angeles", 1, "/week", 1710514800000000000L),
            ("month_negative_la", 1710518400000000000L, "America/Los_Angeles", -2, "/month", 1705338000000000000L),
            ("zero_units", 1705314645000000000L, "America/Los_Angeles", 0, "/day", 1705314645000000000L),
        ];
        foreach ((string _, long nanos, string tz, long n, string unit, long wantNanos) in tests)
        {
            var expr = new ApplyFn(S.TimeAddCivil,
            [
                Constant.Time(nanos),
                Constant.String(tz),
                Constant.Number(n),
                FunctionalFullName(unit),
            ]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Time(wantNanos), got);
        }
    }

    [Fact]
    public void TimeAddCivilMonthEndNormalized()
    {
        // 2024-01-31 06:00 UTC + 1 month. Go's AddDate normalizes Feb 31 to Mar 2
        // (2024 is a leap year); DateTime.AddMonths instead clamps to Feb 29.
        var expr = new ApplyFn(S.TimeAddCivil,
        [
            Constant.Time(1706680800000000000L),
            Constant.String("UTC"),
            Constant.Number(1),
            FunctionalFullName("/month"),
        ]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Time(1709359200000000000L), got);
    }

    [Fact]
    public void TimeAddCivilYearLeapDay()
    {
        // Leap day 2024-02-29 12:00 UTC + 1 year. Go's AddDate normalizes to
        // 2025-03-01 12:00 UTC; DateTime.AddYears instead clamps to 2025-02-28.
        var expr = new ApplyFn(S.TimeAddCivil,
        [
            Constant.Time(1709208000000000000L),
            Constant.String("UTC"),
            Constant.Number(1),
            FunctionalFullName("/year"),
        ]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Time(1740830400000000000L), got);
    }

    [Fact]
    public void TimeAddCivilInvalid()
    {
        long nanos = 1705314600000000000L;

        (string Name, string Tz, string Unit)[] tests =
        [
            ("unknown_unit", "UTC", "/fortnight"),
            ("fixed_unit_not_allowed", "UTC", "/hour"),
            ("unknown_timezone", "Mars/Olympus_Mons", "/day"),
        ];
        foreach ((string _, string tz, string unit) in tests)
        {
            var expr = new ApplyFn(S.TimeAddCivil,
            [
                Constant.Time(nanos),
                Constant.String(tz),
                Constant.Number(1),
                FunctionalFullName(unit),
            ]);
            Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
        }
    }

    [Fact]
    public void TimeWeekdayCivil()
    {
        (string Name, long Nanos, string Tz, long Want)[] tests =
        [
            ("monday_utc", 1705320000000000000L, "UTC", 1),
            ("sunday_utc", 1705838400000000000L, "UTC", 7),
            ("crosses_date_into_sunday_la", 1705284000000000000L, "America/Los_Angeles", 7),
            ("crosses_date_monday_utc", 1705284000000000000L, "UTC", 1),
        ];
        foreach ((string _, long nanos, string tz, long want) in tests)
        {
            var expr = new ApplyFn(S.TimeWeekdayCivil, [Constant.Time(nanos), Constant.String(tz)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(Constant.Number(want), got);
        }
    }

    [Fact]
    public void TimeWeekdayCivilInvalid()
    {
        var expr = new ApplyFn(S.TimeWeekdayCivil,
            [Constant.Time(1705320000000000000L), Constant.String("Mars/Olympus_Mons")]);
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
    }

    // ---------------------------------------------------------------------
    // Duration functions.
    // ---------------------------------------------------------------------

    [Fact]
    public void DurationAdd()
    {
        long d1 = 3600000000000L;
        long d2 = 1800000000000L;

        var expr = new ApplyFn(S.DurationAdd, [Constant.Duration(d1), Constant.Duration(d2)]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Duration(d1 + d2), got);
    }

    [Fact]
    public void DurationMult()
    {
        long d = 3600000000000L;

        var expr = new ApplyFn(S.DurationMult, [Constant.Duration(d), Constant.Number(3)]);
        Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
        Assert.Equal(Constant.Duration(d * 3), got);
    }

    [Fact]
    public void DurationComponents()
    {
        long nanos = 9045000000000L;

        (string Name, FunctionSym Fn, Constant Want)[] tests =
        [
            ("hours", S.DurationHours, Constant.Float64(2.5125)),
            ("minutes", S.DurationMinutes, Constant.Float64(150.75)),
            ("seconds", S.DurationSeconds, Constant.Float64(9045)),
            ("nanos", S.DurationNanos, Constant.Number(nanos)),
        ];
        foreach ((string _, FunctionSym fn, Constant want) in tests)
        {
            var expr = new ApplyFn(fn, [Constant.Duration(nanos)]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void DurationFromUnits()
    {
        (string Name, FunctionSym Fn, BaseTerm Arg, Constant Want)[] tests =
        [
            ("from_nanos", S.DurationFromNanos, Constant.Number(1000000000), Constant.Duration(1000000000)),
            ("from_seconds", S.DurationFromSeconds, Constant.Number(60), Constant.Duration(60000000000L)),
            ("from_minutes", S.DurationFromMinutes, Constant.Number(5), Constant.Duration(300000000000L)),
            ("from_hours", S.DurationFromHours, Constant.Number(2), Constant.Duration(7200000000000L)),
        ];
        foreach ((string _, FunctionSym fn, BaseTerm arg, Constant want) in tests)
        {
            var expr = new ApplyFn(fn, [arg]);
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void DurationParse()
    {
        (string Name, string Input, Constant Want, bool WantErr)[] tests =
        [
            // Basic single-unit durations.
            ("hours", "2h", Constant.Duration(2 * Hour), false),
            ("minutes", "30m", Constant.Duration(30 * Minute), false),
            ("seconds", "45s", Constant.Duration(45 * Second), false),
            ("milliseconds", "500ms", Constant.Duration(500 * Millisecond), false),
            ("microseconds_us", "100us", Constant.Duration(100 * Microsecond), false),
            ("microseconds_µs", "100µs", Constant.Duration(100 * Microsecond), false),
            ("nanoseconds", "1000ns", Constant.Duration(1000), false),

            // Combined durations (Go-style).
            ("hours_minutes", "1h30m", Constant.Duration(Hour + 30 * Minute), false),
            ("hours_minutes_seconds", "2h45m30s",
                Constant.Duration(2 * Hour + 45 * Minute + 30 * Second), false),
            ("minutes_seconds", "5m30s", Constant.Duration(5 * Minute + 30 * Second), false),

            // Decimal values.
            ("decimal_hours", "1.5h", Constant.Duration((long)(1.5 * Hour)), false),
            ("decimal_seconds", "2.5s", Constant.Duration((long)(2.5 * Second)), false),

            // Negative durations.
            ("negative_hours", "-2h", Constant.Duration(-2 * Hour), false),
            ("negative_combined", "-1h30m", Constant.Duration(-Hour - 30 * Minute), false),

            // Zero.
            ("zero", "0s", Constant.Duration(0), false),

            // Error cases.
            ("invalid_format", "abc", Constant.Duration(0), true),
            ("empty_string", "", Constant.Duration(0), true),
        ];

        foreach ((string _, string input, Constant want, bool wantErr) in tests)
        {
            var expr = new ApplyFn(S.DurationParse, [Constant.String(input)]);
            if (wantErr)
            {
                Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
                continue;
            }
            Constant got = Functional.Eval.EvalApplyFn(expr, new ConstSubstMap());
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void DurationParseDayUnit()
    {
        // Go's time.ParseDuration does not accept a "d" (day) unit.
        var expr = new ApplyFn(S.DurationParse, [Constant.String("5d")]);
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(expr, new ConstSubstMap()));
    }
}
