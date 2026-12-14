using System.Reflection;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Symbols;
using Mangle.UnionFind;
using Xunit;
using B = Mangle.Builtin.Builtin;
using E = Mangle.Functional.Eval;
using P = Mangle.Parse.Parser;
using Sym = Mangle.Symbols.Symbols;
using T = Mangle.Symbols.TypeExprs;

namespace Mangle.Tests;

/// <summary>
/// Ports of the Go tests in builtin/builtin_test.go, builtin/temporal_test.go,
/// unionfind/unionfind_test.go and unionfind/unifytypeexpr_test.go.
/// </summary>
public class BuiltinUnionFindTests
{
    private static Constant BuiltinUFNum(long n) => Constant.Number(n);
    private static Constant BuiltinUFStr(string s) => Constant.String(s);
    private static Constant BuiltinUFName(string s) => Constant.Name(s);

    private static Variable BuiltinUFVar(string s) => new(s);

    private static Atom BuiltinUFAtom(string pred, params BaseTerm[] args) =>
        new(new PredicateSym(pred, args.Length), args);

    private static BaseTerm BuiltinUFTerm(string s) => P.ParseBaseTerm(s);

    private static Atom BuiltinUFParseAtom(string s) => P.ParseAtom(s);

    private static Constant BuiltinUFEval(BaseTerm expr) => (Constant)E.EvalExpr(expr, null);

    private static Atom BuiltinUFEvalAtom(string s) => E.EvalAtom(P.ParseAtom(s), null);

    private static MangleUnionFind BuiltinUFExtend(MangleUnionFind u, BaseTerm left, BaseTerm right) =>
        MangleUnionFind.UnifyTermsExtend([left], [right], u);

    private static long BuiltinUFJan(int day) =>
        new DateTimeOffset(2024, 1, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;

    private static Constant BuiltinUFInterval(long startNano, long endNano) =>
        Constant.Pair(BuiltinUFNum(startNano), BuiltinUFNum(endNano));

    private static MangleUnionFind BuiltinUFUnionFindFromMap(Dictionary<Variable, BaseTerm> baseMap)
    {
        var vars = new List<BaseTerm>();
        var terms = new List<BaseTerm>();
        foreach ((Variable v, BaseTerm c) in baseMap)
        {
            vars.Add(v);
            terms.Add(c);
        }
        return MangleUnionFind.UnifyTerms(vars, terms);
    }

    private static bool BuiltinUFMapsEqual(
        Dictionary<Variable, Constant> got, Dictionary<Variable, Constant> want)
    {
        if (got.Count != want.Count)
        {
            return false;
        }
        foreach ((Variable k, Constant v) in want)
        {
            if (!got.TryGetValue(k, out Constant? g) || !g.Equals(v))
            {
                return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------------
    // builtin_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void Abs()
    {
        MethodInfo? abs = typeof(B).GetMethod("Abs", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(abs);
        Assert.Equal(1L, (long)abs.Invoke(null, new object[] { -1L })!);
        Assert.Equal(1L, (long)abs.Invoke(null, new object[] { 1L })!);
        Assert.Equal(long.MaxValue, (long)abs.Invoke(null, new object[] { long.MinValue })!);
    }

    [Fact]
    public void LessThan()
    {
        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (BuiltinUFNum(1), BuiltinUFNum(2), true),
            (BuiltinUFNum(1), BuiltinUFNum(1), false),
            (BuiltinUFNum(2), BuiltinUFNum(1), false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":lt", left, right);
            DecideResult got = B.Decide(atom, emptySubst);
            // Unlike Go, the C# library signals failure with an empty Substs list.
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void LessThanError()
    {
        Atom atom = BuiltinUFAtom(":lt", BuiltinUFStr("hello"), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));

        Atom invalid = BuiltinUFAtom(":lt", BuiltinUFNum(2), BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(invalid, MangleUnionFind.New()));
    }

    [Fact]
    public void LessThanOrEqual()
    {
        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (BuiltinUFNum(1), BuiltinUFNum(2), true),
            (BuiltinUFNum(1), BuiltinUFNum(1), true),
            (BuiltinUFNum(2), BuiltinUFNum(1), false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":le", left, right);
            DecideResult got = B.Decide(atom, emptySubst);
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void LessThanOrEqualError()
    {
        Atom atom = BuiltinUFAtom(":le", BuiltinUFStr("hello"), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));

        Atom invalid = BuiltinUFAtom(":le", BuiltinUFNum(2), BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(invalid, MangleUnionFind.New()));
    }

    [Fact]
    public void GreaterThan()
    {
        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (BuiltinUFNum(2), BuiltinUFNum(1), true),
            (BuiltinUFNum(1), BuiltinUFNum(1), false),
            (BuiltinUFNum(1), BuiltinUFNum(2), false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":gt", left, right);
            DecideResult got = B.Decide(atom, emptySubst);
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void GreaterThanError()
    {
        Atom atom = BuiltinUFAtom(":gt", BuiltinUFStr("hello"), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));

        Atom invalid = BuiltinUFAtom(":gt", BuiltinUFNum(2), BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(invalid, MangleUnionFind.New()));
    }

    [Fact]
    public void GreaterThanOrEqual()
    {
        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (BuiltinUFNum(2), BuiltinUFNum(1), true),
            (BuiltinUFNum(1), BuiltinUFNum(1), true),
            (BuiltinUFNum(1), BuiltinUFNum(2), false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":ge", left, right);
            DecideResult got = B.Decide(atom, emptySubst);
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void GreaterThanOrEqualError()
    {
        Atom atom = BuiltinUFAtom(":ge", BuiltinUFStr("hello"), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));

        Atom invalid = BuiltinUFAtom(":ge", BuiltinUFNum(2), BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(invalid, MangleUnionFind.New()));
    }

    [Fact]
    public void WithinDistance()
    {
        (BaseTerm Left, BaseTerm Right, BaseTerm Distance, bool Want)[] tests =
        [
            (BuiltinUFNum(10), BuiltinUFNum(11), BuiltinUFNum(2), true),
            (BuiltinUFNum(10), BuiltinUFNum(12), BuiltinUFNum(2), false),
            (BuiltinUFNum(10), BuiltinUFNum(9), BuiltinUFNum(2), true),
        ];
        foreach ((BaseTerm left, BaseTerm right, BaseTerm distance, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":within_distance", left, right, distance);
            DecideResult got = B.Decide(atom, emptySubst);
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void WithinDistanceError()
    {
        Atom atom = BuiltinUFAtom(":within_distance", BuiltinUFStr("hello"), BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));

        Atom invalid = BuiltinUFAtom(":within_distance", BuiltinUFNum(2), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(invalid, MangleUnionFind.New()));
    }

    [Fact]
    public void MatchPrefix()
    {
        (BaseTerm Scrutinee, BaseTerm Pattern, bool Want)[] tests =
        [
            (BuiltinUFName("/foo/bar"), BuiltinUFName("/foo"), true),
            (BuiltinUFName("/foo"), BuiltinUFName("/foo"), false),
            (BuiltinUFName("/foo/bar"), BuiltinUFName("/bar"), false),
            (BuiltinUFStr("foo/bar"), BuiltinUFName("/foo"), false),
        ];
        foreach ((BaseTerm scrutinee, BaseTerm pattern, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":match_prefix", scrutinee, pattern);
            DecideResult got = B.Decide(atom, null);
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void StartsWith()
    {
        (BaseTerm Scrutinee, BaseTerm Pattern, bool Want)[] tests =
        [
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("foo"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("foo"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("food"), false),
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("bar"), false),
            (BuiltinUFStr("foo"), BuiltinUFStr(""), true),
        ];
        foreach ((BaseTerm scrutinee, BaseTerm pattern, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":string:starts_with", scrutinee, pattern);
            DecideResult got = B.Decide(atom, null);
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void EndsWith()
    {
        (BaseTerm Scrutinee, BaseTerm Pattern, bool Want)[] tests =
        [
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("bar"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("foo"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("dfoo"), false),
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("foo"), false),
            (BuiltinUFStr("foo"), BuiltinUFStr(""), true),
        ];
        foreach ((BaseTerm scrutinee, BaseTerm pattern, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":string:ends_with", scrutinee, pattern);
            DecideResult got = B.Decide(atom, null);
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void Contains()
    {
        (BaseTerm Scrutinee, BaseTerm Pattern, bool Want)[] tests =
        [
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("bar"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("foo"), true),
            (BuiltinUFStr("foo"), BuiltinUFStr("dfoo"), false),
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("foo"), true),
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("oo"), true),
            (BuiltinUFStr("foo/bar"), BuiltinUFStr("ob"), false),
            (BuiltinUFStr("foo"), BuiltinUFStr(""), true),
        ];
        foreach ((BaseTerm scrutinee, BaseTerm pattern, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":string:contains", scrutinee, pattern);
            DecideResult got = B.Decide(atom, null);
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void Filter()
    {
        (BaseTerm Cond, bool Want)[] tests =
        [
            (Constant.TrueConstant, true),
            (Constant.FalseConstant, false),
            (new ApplyFn(Sym.ListContains, [Constant.ListNil, BuiltinUFNum(23)]), false),
            (new ApplyFn(Sym.ListContains, [Constant.List([BuiltinUFNum(23)]), BuiltinUFNum(23)]), true),
        ];
        foreach ((BaseTerm cond, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":filter", cond);
            DecideResult got = B.Decide(atom, null);
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void MatchPair()
    {
        Constant pair = Constant.Pair(BuiltinUFNum(1), BuiltinUFNum(2));

        MangleUnionFind wildcardSubst = MangleUnionFind.New();
        Atom wildcardAtom = BuiltinUFAtom(":match_pair", pair, BuiltinUFVar("_"), BuiltinUFVar("_"));
        DecideResult wildcardGot = B.Decide(wildcardAtom, wildcardSubst);
        Assert.True(wildcardGot.Ok);

        MangleUnionFind subst = BuiltinUFExtend(
            BuiltinUFExtend(MangleUnionFind.New(), BuiltinUFVar("X"), BuiltinUFNum(1)),
            BuiltinUFVar("Y"), BuiltinUFNum(2));
        Atom atom = BuiltinUFAtom(":match_pair", pair, BuiltinUFVar("X"), BuiltinUFVar("Y"));
        DecideResult got = B.Decide(atom, subst);
        Assert.True(got.Ok);
        Assert.Equal(BuiltinUFNum(1), subst.Get(BuiltinUFVar("X")));
        Assert.Equal(BuiltinUFNum(2), subst.Get(BuiltinUFVar("Y")));
    }

    [Fact]
    public void MatchCons()
    {
        Constant one = Constant.List([BuiltinUFNum(1)]);
        (BaseTerm Scrutinee, Variable Fst, Variable Snd, bool Want)[] tests =
        [
            (one, BuiltinUFVar("_"), BuiltinUFVar("_"), true),
            (one, BuiltinUFVar("X"), BuiltinUFVar("Y"), true),
            (BuiltinUFNum(1), BuiltinUFVar("_"), BuiltinUFVar("_"), false),
            (Constant.ListNil, BuiltinUFVar("_"), BuiltinUFVar("_"), false),
        ];
        foreach ((BaseTerm scrutinee, Variable fst, Variable snd, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":match_cons", scrutinee, fst, snd);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void MatchEntry()
    {
        Constant map = BuiltinUFEval(new ApplyFn(Sym.Map,
        [
            BuiltinUFNum(3), BuiltinUFStr("three"),
            BuiltinUFNum(4), BuiltinUFStr("four"),
        ]));

        MangleUnionFind wildcardSubst = MangleUnionFind.New();
        Atom wildcardAtom = BuiltinUFAtom(":match_entry", map, BuiltinUFNum(3), BuiltinUFVar("_"));
        DecideResult wildcardGot = B.Decide(wildcardAtom, wildcardSubst);
        Assert.True(wildcardGot.Ok);

        MangleUnionFind subst = BuiltinUFExtend(MangleUnionFind.New(), BuiltinUFVar("X"), BuiltinUFStr("three"));
        Atom atom = BuiltinUFAtom(":match_entry", map, BuiltinUFNum(3), BuiltinUFVar("X"));
        DecideResult got = B.Decide(atom, subst);
        Assert.True(got.Ok);
        Assert.Equal(BuiltinUFStr("three"), subst.Get(BuiltinUFVar("X")));
    }

    [Fact]
    public void MatchField()
    {
        Constant strct = BuiltinUFEval(new ApplyFn(Sym.Struct,
        [
            BuiltinUFName("/foo"), BuiltinUFNum(3),
            BuiltinUFName("/bar"), BuiltinUFStr("three"),
        ]));

        MangleUnionFind wildcardSubst = MangleUnionFind.New();
        Atom wildcardAtom = BuiltinUFAtom(":match_field", strct, BuiltinUFName("/foo"), BuiltinUFVar("_"));
        DecideResult wildcardGot = B.Decide(wildcardAtom, wildcardSubst);
        Assert.True(wildcardGot.Ok);

        MangleUnionFind subst = BuiltinUFExtend(MangleUnionFind.New(), BuiltinUFVar("X"), BuiltinUFStr("three"));
        Atom atom = BuiltinUFAtom(":match_field", strct, BuiltinUFName("/bar"), BuiltinUFVar("X"));
        DecideResult got = B.Decide(atom, subst);
        Assert.True(got.Ok);
        Assert.Equal(BuiltinUFStr("three"), subst.Get(BuiltinUFVar("X")));
    }

    [Fact]
    public void MatchConsNegative()
    {
        MangleUnionFind subst = MangleUnionFind.New();
        Atom atom = BuiltinUFAtom(":match_cons", Constant.ListNil, BuiltinUFVar("X"), BuiltinUFVar("Y"));
        DecideResult got = B.Decide(atom, subst);
        Assert.False(got.Ok);
        Assert.Empty(got.Substs);
    }

    [Fact]
    public void TypeCheck()
    {
        Atom declared = BuiltinUFAtom(
            "foo", BuiltinUFVar("SomeNum"), BuiltinUFVar("SomeStr"), BuiltinUFVar("SomeName"));
        Decl fooDecl = Decl.New(declared, null,
        [
            BoundDecl.New(
                Constant.NumberBound,
                T.NewStructType(BuiltinUFName("/bar"), T.NewListType(Constant.StringBound)),
                Constant.NameBound),
        ]);
        var decls = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("foo", 3)] = fooDecl,
        };
        var checker = new TypeChecker(decls);

        Atom okFact = BuiltinUFEvalAtom("foo(12, {/bar: ['aaa']}, /bar)");
        checker.CheckTypeBounds(okFact);

        Atom badFact = BuiltinUFEvalAtom("foo('aaa', {/bar: ['b12']}, /bar)");
        Assert.Throws<MangleException>(() => checker.CheckTypeBounds(badFact));
    }

    [Fact]
    public void CheckTypeExpressionStructured()
    {
        var tests = new (BaseTerm Tpe, Constant[] Good, Constant[] Bad)[]
        {
            (
                T.NewMapType(Constant.NumberBound, Constant.StringBound),
                [
                    BuiltinUFEval(new ApplyFn(Sym.Map,
                    [
                        BuiltinUFNum(3), BuiltinUFStr("three"),
                        BuiltinUFNum(4), BuiltinUFStr("four"),
                    ])),
                ],
                [
                    BuiltinUFEval(new ApplyFn(Sym.Map,
                    [
                        BuiltinUFStr("three"), BuiltinUFNum(3),
                        BuiltinUFStr("four"), BuiltinUFNum(4),
                    ])),
                ]
            ),
            (
                T.NewStructType(
                    BuiltinUFName("/foo"), Constant.NumberBound,
                    BuiltinUFName("/bar"), Constant.StringBound,
                    BuiltinUFName("/baz"), T.NewListType(Constant.NumberBound)),
                [
                    BuiltinUFEval(new ApplyFn(Sym.Struct,
                    [
                        BuiltinUFName("/foo"), BuiltinUFNum(3),
                        BuiltinUFName("/bar"), BuiltinUFStr("three"),
                        BuiltinUFName("/baz"), new ApplyFn(Sym.List, [BuiltinUFNum(23)]),
                    ])),
                ],
                [
                    BuiltinUFEval(new ApplyFn(Sym.Struct,
                    [
                        BuiltinUFName("/foo"), BuiltinUFNum(3),
                    ])),
                ]
            ),
        };
        foreach ((BaseTerm tpe, Constant[] good, Constant[] bad) in tests)
        {
            Sym.TypeHandle h = Sym.NewBoundHandle(tpe);
            foreach (Constant c in good)
            {
                Assert.True(h.HasType(c), $"HasType({c}) = false, want true for {tpe}");
            }
            foreach (Constant c in bad)
            {
                Assert.False(h.HasType(c), $"HasType({c}) = true, want false for {tpe}");
            }
        }
    }

    [Fact]
    public void TimeLessThan()
    {
        Constant t1 = Constant.Time(1705314600000000000); // earlier
        Constant t2 = Constant.Time(1705314601000000000); // 1 second later

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (t1, t2, true),  // earlier < later
            (t2, t1, false), // later < earlier
            (t1, t1, false), // same time
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            MangleUnionFind emptySubst = MangleUnionFind.New();
            Atom atom = BuiltinUFAtom(":time:lt", left, right);
            DecideResult got = B.Decide(atom, emptySubst);
            Assert.Equal(want, got.Ok);
            if (want)
            {
                Assert.Single(got.Substs);
                Assert.Same(emptySubst, got.Substs[0]);
            }
            else
            {
                Assert.Empty(got.Substs);
            }
        }
    }

    [Fact]
    public void TimeLessThanOrEqual()
    {
        Constant t1 = Constant.Time(1705314600000000000);
        Constant t2 = Constant.Time(1705314601000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (t1, t2, true),
            (t2, t1, false),
            (t1, t1, true),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":time:le", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void TimeGreaterThan()
    {
        Constant t1 = Constant.Time(1705314600000000000);
        Constant t2 = Constant.Time(1705314601000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (t2, t1, true),
            (t1, t2, false),
            (t1, t1, false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":time:gt", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void TimeGreaterThanOrEqual()
    {
        Constant t1 = Constant.Time(1705314600000000000);
        Constant t2 = Constant.Time(1705314601000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (t2, t1, true),
            (t1, t2, false),
            (t1, t1, true),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":time:ge", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void TimeComparisonError()
    {
        Atom atom = BuiltinUFAtom(
            ":time:lt", Constant.Time(1705314600000000000), BuiltinUFNum(1705314601000000000));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));
    }

    [Fact]
    public void DurationLessThan()
    {
        Constant d1 = Constant.Duration(3600000000000); // 1 hour
        Constant d2 = Constant.Duration(7200000000000); // 2 hours

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (d1, d2, true),
            (d2, d1, false),
            (d1, d1, false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":duration:lt", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void DurationLessThanOrEqual()
    {
        Constant d1 = Constant.Duration(3600000000000);
        Constant d2 = Constant.Duration(7200000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (d1, d2, true),
            (d2, d1, false),
            (d1, d1, true),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":duration:le", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void DurationGreaterThan()
    {
        Constant d1 = Constant.Duration(3600000000000);
        Constant d2 = Constant.Duration(7200000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (d2, d1, true),
            (d1, d2, false),
            (d1, d1, false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":duration:gt", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void DurationGreaterThanOrEqual()
    {
        Constant d1 = Constant.Duration(3600000000000);
        Constant d2 = Constant.Duration(7200000000000);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (d2, d1, true),
            (d1, d2, false),
            (d1, d1, true),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":duration:ge", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void DurationComparisonError()
    {
        Atom atom = BuiltinUFAtom(
            ":duration:lt", Constant.Duration(3600000000000), BuiltinUFNum(7200000000000));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));
    }

    [Fact]
    public void FloatLessThan()
    {
        Constant f1 = Constant.Float64(1.5);
        Constant f2 = Constant.Float64(2.5);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (f1, f2, true),
            (f2, f1, false),
            (f1, f1, false),
            (Constant.Float64(double.NaN), f1, false), // NaN < x is false
            (f1, Constant.Float64(double.NaN), false), // x < NaN is false
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":float:lt", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void FloatLessThanOrEqual()
    {
        Constant f1 = Constant.Float64(1.5);
        Constant f2 = Constant.Float64(2.5);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (f1, f2, true),
            (f2, f1, false),
            (f1, f1, true),
            (Constant.Float64(double.NaN), f1, false), // NaN <= x is false
            (f1, Constant.Float64(double.NaN), false), // x <= NaN is false
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":float:le", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void FloatGreaterThan()
    {
        Constant f1 = Constant.Float64(1.5);
        Constant f2 = Constant.Float64(2.5);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (f2, f1, true),
            (f1, f2, false),
            (f1, f1, false),
            (Constant.Float64(double.NaN), f1, false), // NaN > x is false
            (f1, Constant.Float64(double.NaN), false), // x > NaN is false
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":float:gt", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void FloatGreaterThanOrEqual()
    {
        Constant f1 = Constant.Float64(1.5);
        Constant f2 = Constant.Float64(2.5);

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (f2, f1, true),
            (f1, f2, false),
            (f1, f1, true),
            (Constant.Float64(double.NaN), f1, false), // NaN >= x is false
            (f1, Constant.Float64(double.NaN), false), // x >= NaN is false
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Atom atom = BuiltinUFAtom(":float:ge", left, right);
            DecideResult got = B.Decide(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void FloatComparisonRejectsNumber()
    {
        // :float:* require /float64; a /number must not be silently coerced.
        Atom atom = BuiltinUFAtom(":float:lt", Constant.Float64(1.5), BuiltinUFNum(2));
        Assert.Throws<MangleException>(() => B.Decide(atom, MangleUnionFind.New()));
    }

    [Fact]
    public void Expand()
    {
        var tests = new (Atom Atom, MangleUnionFind Subst, bool WantBool, List<Dictionary<Variable, Constant>>? WantSubst)[]
        {
            (
                BuiltinUFEvalAtom(":list:member(X, [1,2,3])"),
                MangleUnionFind.New(),
                true,
                [
                    new() { [BuiltinUFVar("X")] = BuiltinUFNum(1) },
                    new() { [BuiltinUFVar("X")] = BuiltinUFNum(2) },
                    new() { [BuiltinUFVar("X")] = BuiltinUFNum(3) },
                ]
            ),
            (
                BuiltinUFEvalAtom(":list:member(2, [1,2,3])"),
                MangleUnionFind.New(),
                true,
                null
            ),
            (
                BuiltinUFEvalAtom(":list:member(4, [1,2,3])"),
                MangleUnionFind.New(),
                false,
                null
            ),
            (
                BuiltinUFEvalAtom(":list:member(X, [1,2,3])"),
                BuiltinUFExtend(MangleUnionFind.New(), BuiltinUFVar("X"), BuiltinUFNum(2)),
                true,
                [
                    new() { [BuiltinUFVar("X")] = BuiltinUFNum(2) },
                ]
            ),
            (
                BuiltinUFEvalAtom(":list:member(2, [1,2,3])"),
                BuiltinUFExtend(MangleUnionFind.New(), BuiltinUFVar("X"), BuiltinUFStr("hello")),
                true,
                [
                    new() { [BuiltinUFVar("X")] = BuiltinUFStr("hello") },
                ]
            ),
        };
        foreach ((Atom atom, MangleUnionFind subst, bool wantBool, List<Dictionary<Variable, Constant>>? wantSubst) in tests)
        {
            DecideResult got = B.Decide(atom, subst);
            Assert.Equal(wantBool, got.Ok);
            if (wantSubst is not null)
            {
                Assert.Equal(wantSubst.Count, got.Substs.Count);
                foreach (MangleUnionFind gotSubst in got.Substs)
                {
                    bool found = false;
                    foreach (Dictionary<Variable, Constant> wantMap in wantSubst)
                    {
                        var gotMap = new Dictionary<Variable, Constant>();
                        foreach (Variable v in wantMap.Keys)
                        {
                            gotMap[v] = (Constant)gotSubst.Get(v)!;
                        }
                        if (BuiltinUFMapsEqual(gotMap, wantMap))
                        {
                            found = true;
                        }
                    }
                    Assert.True(found, $"Decide({atom}) produced unexpected substitution {gotSubst}");
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // temporal_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void IntervalBefore()
    {
        long jan1 = BuiltinUFJan(1);
        long jan5 = BuiltinUFJan(5);
        long jan10 = BuiltinUFJan(10);
        long jan15 = BuiltinUFJan(15);

        (string Name, Constant T1, Constant T2, bool Want)[] tests =
        [
            ("before", BuiltinUFInterval(jan1, jan5), BuiltinUFInterval(jan10, jan15), true),
            ("after", BuiltinUFInterval(jan10, jan15), BuiltinUFInterval(jan1, jan5), false),
            ("overlapping", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan5, jan15), false),
            ("meets", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan10, jan15), false),
        ];
        foreach ((string name, Constant t1, Constant t2, bool want) in tests)
        {
            Atom atom = new(Sym.IntervalBefore, [t1, t2]);
            DecideResult got = B.DecideTemporalPredicate(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void IntervalOverlaps()
    {
        long jan1 = BuiltinUFJan(1);
        long jan5 = BuiltinUFJan(5);
        long jan10 = BuiltinUFJan(10);
        long jan15 = BuiltinUFJan(15);
        long jan20 = BuiltinUFJan(20);

        (string Name, Constant T1, Constant T2, bool Want)[] tests =
        [
            ("overlapping", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan5, jan15), true),
            ("disjoint", BuiltinUFInterval(jan1, jan5), BuiltinUFInterval(jan10, jan15), false),
            ("contained", BuiltinUFInterval(jan1, jan20), BuiltinUFInterval(jan5, jan15), true),
            ("same", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan1, jan10), true),
        ];
        foreach ((string name, Constant t1, Constant t2, bool want) in tests)
        {
            Atom atom = new(Sym.IntervalOverlaps, [t1, t2]);
            DecideResult got = B.DecideTemporalPredicate(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void IntervalDuring()
    {
        long jan1 = BuiltinUFJan(1);
        long jan5 = BuiltinUFJan(5);
        long jan10 = BuiltinUFJan(10);
        long jan15 = BuiltinUFJan(15);
        long jan20 = BuiltinUFJan(20);

        (string Name, Constant T1, Constant T2, bool Want)[] tests =
        [
            ("t1_during_t2", BuiltinUFInterval(jan5, jan15), BuiltinUFInterval(jan1, jan20), true),
            ("t1_not_during_t2", BuiltinUFInterval(jan1, jan20), BuiltinUFInterval(jan5, jan15), false),
            ("same", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan1, jan10), true),
            ("partial_overlap", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan5, jan15), false),
        ];
        foreach ((string name, Constant t1, Constant t2, bool want) in tests)
        {
            Atom atom = new(Sym.IntervalDuring, [t1, t2]);
            DecideResult got = B.DecideTemporalPredicate(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void IntervalMeets()
    {
        long jan1 = BuiltinUFJan(1);
        long jan10 = BuiltinUFJan(10);
        long jan15 = BuiltinUFJan(15);

        (string Name, Constant T1, Constant T2, bool Want)[] tests =
        [
            ("meets", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan10, jan15), true),
            ("gap", BuiltinUFInterval(jan1, jan10 - 1), BuiltinUFInterval(jan10, jan15), false),
        ];
        foreach ((string name, Constant t1, Constant t2, bool want) in tests)
        {
            Atom atom = new(Sym.IntervalMeets, [t1, t2]);
            DecideResult got = B.DecideTemporalPredicate(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void IntervalEquals()
    {
        long jan1 = BuiltinUFJan(1);
        long jan10 = BuiltinUFJan(10);
        long jan15 = BuiltinUFJan(15);

        (string Name, Constant T1, Constant T2, bool Want)[] tests =
        [
            ("equal", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan1, jan10), true),
            ("not_equal", BuiltinUFInterval(jan1, jan10), BuiltinUFInterval(jan1, jan15), false),
        ];
        foreach ((string name, Constant t1, Constant t2, bool want) in tests)
        {
            Atom atom = new(Sym.IntervalEquals, [t1, t2]);
            DecideResult got = B.DecideTemporalPredicate(atom, MangleUnionFind.New());
            Assert.Equal(want, got.Ok);
        }
    }

    [Fact]
    public void IsTemporalPredicate()
    {
        (PredicateSym Pred, bool Want)[] tests =
        [
            (Sym.IntervalBefore, true),
            (Sym.IntervalAfter, true),
            (Sym.IntervalMeets, true),
            (Sym.IntervalOverlaps, true),
            (Sym.IntervalDuring, true),
            (Sym.IntervalContains, true),
            (Sym.IntervalStarts, true),
            (Sym.IntervalFinishes, true),
            (Sym.IntervalEquals, true),
            (Sym.Lt, false),
            (Sym.Filter, false),
        ];
        foreach ((PredicateSym pred, bool want) in tests)
        {
            Assert.Equal(want, B.IsTemporalPredicate(pred));
        }
    }

    // ------------------------------------------------------------------
    // unionfind_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void UnifyPositive()
    {
        var tests = new (string Name, BaseTerm[] Left, BaseTerm[] Right, Dictionary<Variable, BaseTerm> Want)[]
        {
            ("empty", [], [], new Dictionary<Variable, BaseTerm>()),
            (
                "basic",
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("/bar")],
                new Dictionary<Variable, BaseTerm> { [BuiltinUFVar("X")] = BuiltinUFTerm("/bar") }
            ),
            (
                "basic wildcard",
                [BuiltinUFTerm("_")],
                [BuiltinUFTerm("/bar")],
                new Dictionary<Variable, BaseTerm>()
            ),
            (
                "two vars",
                [BuiltinUFTerm("X"), BuiltinUFTerm("Y")],
                [BuiltinUFTerm("Y"), BuiltinUFTerm("/bar")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/bar"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("/bar"),
                }
            ),
            (
                "two vars wildcard",
                [BuiltinUFTerm("_"), BuiltinUFTerm("_")],
                [BuiltinUFTerm("Y"), BuiltinUFTerm("/bar")],
                new Dictionary<Variable, BaseTerm>()
            ),
        };
        foreach ((string name, BaseTerm[] left, BaseTerm[] right, Dictionary<Variable, BaseTerm> want) in tests)
        {
            MangleUnionFind uf = MangleUnionFind.UnifyTerms(left, right);
            foreach ((Variable key, BaseTerm val) in want)
            {
                BaseTerm? res = uf.Get(key);
                Assert.NotNull(res);
                Assert.True(res!.Equals(val),
                    $"{name}: UnifyTerms({string.Join(",", left.Select(l => l.ToString()))}, " +
                    $"{string.Join(",", right.Select(r => r.ToString()))}) want {key} -> {val}, got {res}");
            }
        }
    }

    [Fact]
    public void UnifyNegative()
    {
        (string Name, BaseTerm[] Left, BaseTerm[] Right)[] tests =
        [
            (
                "inconsistent 1",
                [BuiltinUFTerm("X"), BuiltinUFTerm("X")],
                [BuiltinUFTerm("/bar"), BuiltinUFTerm("/baz")]
            ),
            (
                "inconsistent 2",
                [BuiltinUFTerm("X"), BuiltinUFTerm("X"), BuiltinUFTerm("Y")],
                [BuiltinUFTerm("Y"), BuiltinUFTerm("/baz"), BuiltinUFTerm("/bar")]
            ),
        ];
        foreach ((string name, BaseTerm[] left, BaseTerm[] right) in tests)
        {
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTerms(left, right));
        }
    }

    [Fact]
    public void UnifyExtendPositive()
    {
        var tests = new (string Name, Dictionary<Variable, BaseTerm> Base, BaseTerm[] Left, BaseTerm[] Right, Dictionary<Variable, BaseTerm> Want)[]
        {
            (
                "unify X = Y extending empty subst",
                new Dictionary<Variable, BaseTerm>(),
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("Y")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("Y"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("Y"),
                }
            ),
            (
                "unify X = Y where X is already bound",
                new Dictionary<Variable, BaseTerm> { [BuiltinUFVar("X")] = BuiltinUFTerm("/c") },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("Y")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("/c"),
                }
            ),
            (
                "unify X = Y where both X and Y were bound",
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("X"),
                },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("Y")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("/c"),
                }
            ),
            (
                "unify X = Y where both X and Y were unified before",
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("Z"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("Z"),
                },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("/c")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Z")] = BuiltinUFTerm("/c"),
                }
            ),
            (
                "unify X = Y where both X and Y were bound before",
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("Z"),
                },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("Y")],
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("Z")] = BuiltinUFTerm("/c"),
                }
            ),
        };
        foreach ((string name, Dictionary<Variable, BaseTerm> baseMap, BaseTerm[] left, BaseTerm[] right, Dictionary<Variable, BaseTerm> want) in tests)
        {
            MangleUnionFind baseUf = BuiltinUFUnionFindFromMap(baseMap);
            MangleUnionFind uf = MangleUnionFind.UnifyTermsExtend(left, right, baseUf);
            foreach ((Variable v, BaseTerm c) in want)
            {
                Assert.True(uf.Get(v)!.Equals(c),
                    $"{name}: want {v} -> {c}, got {uf.Get(v)}");
            }
        }
    }

    [Fact]
    public void UnifyExtendNegative()
    {
        var tests = new (string Name, Dictionary<Variable, BaseTerm> Base, BaseTerm[] Left, BaseTerm[] Right)[]
        {
            (
                "unify fails, one exists",
                new Dictionary<Variable, BaseTerm> { [BuiltinUFVar("X")] = BuiltinUFTerm("/c1") },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("/c2")]
            ),
            (
                "unify fails two exist",
                new Dictionary<Variable, BaseTerm>
                {
                    [BuiltinUFVar("X")] = BuiltinUFTerm("/c1"),
                    [BuiltinUFVar("Y")] = BuiltinUFTerm("/c2"),
                },
                [BuiltinUFTerm("X")],
                [BuiltinUFTerm("Y")]
            ),
        };
        foreach ((string name, Dictionary<Variable, BaseTerm> baseMap, BaseTerm[] left, BaseTerm[] right) in tests)
        {
            MangleUnionFind baseUf = BuiltinUFUnionFindFromMap(baseMap);
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTermsExtend(left, right, baseUf));
        }
    }

    // ------------------------------------------------------------------
    // unifytypeexpr_test.go
    // ------------------------------------------------------------------

    private static readonly ApplyFn BuiltinUFListNum = T.NewListType(Constant.NumberBound);
    private static readonly ApplyFn BuiltinUFListStr = T.NewListType(Constant.StringBound);
    private static readonly ApplyFn BuiltinUFListFloat = T.NewListType(Constant.Float64Bound);
    private static readonly ApplyFn BuiltinUFNumOrFloat =
        T.NewUnionType(Constant.NumberBound, Constant.Float64Bound);
    private static readonly ApplyFn BuiltinUFNumOrStr =
        T.NewUnionType(Constant.NumberBound, Constant.StringBound);
    private static readonly ApplyFn BuiltinUFFloatOrNum =
        T.NewUnionType(Constant.Float64Bound, Constant.NumberBound);
    private static readonly Variable BuiltinUFTypeVarX = new("X");

    [Fact]
    public void UnifyTypeExprMismatchingConstants()
    {
        // Mismatching constants must not unify.
        (BaseTerm Left, BaseTerm Right)[] pairs =
        [
            (Constant.NumberBound, Constant.DurationBound),
            (BuiltinUFListNum, T.NewListType(Constant.DurationBound)),
            (
                T.NewMapType(Constant.NumberBound, Constant.StringBound),
                T.NewMapType(Constant.StringBound, Constant.StringBound)
            ),
            (
                T.NewTupleType(Constant.NumberBound, Constant.StringBound),
                T.NewTupleType(Constant.NumberBound, Constant.NumberBound)
            ),
            (
                T.NewStructType(Constant.NameBound, Constant.NumberBound),
                T.NewStructType(Constant.NameBound, Constant.StringBound)
            ),
        ];
        foreach ((BaseTerm left, BaseTerm right) in pairs)
        {
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr([left], [right]));
        }
        // Matching constants do unify.
        MangleUnionFind.UnifyTypeExpr([BuiltinUFListNum], [BuiltinUFListNum]);
    }

    [Fact]
    public void UnifyTypeExprArityMismatch()
    {
        // Type constructor applications with a different number of arguments
        // must fail with an error, not panic.
        (BaseTerm Left, BaseTerm Right)[] pairs =
        [
            (T.NewListType(Constant.NumberBound), new ApplyFn(Sym.ListType, [])),
            (
                T.NewTupleType(Constant.NumberBound, Constant.StringBound),
                T.NewTupleType(Constant.NumberBound)
            ),
            (
                T.NewStructType(Constant.NameBound, Constant.NumberBound),
                T.NewStructType(
                    Constant.NameBound, Constant.NumberBound, Constant.NameBound, Constant.StringBound)
            ),
        ];
        foreach ((BaseTerm left, BaseTerm right) in pairs)
        {
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr([left], [right]));
        }
    }

    [Fact]
    public void UnifyTypeExprVariables()
    {
        // Type variables bind to the other side, inside constructor applications...
        Dictionary<Variable, BaseTerm> subst = MangleUnionFind.UnifyTypeExpr(
            [T.NewListType(BuiltinUFTypeVarX)], [BuiltinUFListNum]);
        Assert.True(subst.TryGetValue(BuiltinUFTypeVarX, out BaseTerm? got1));
        Assert.Equal(Constant.NumberBound, got1);

        // ... and wholesale to type constructor applications, including unions.
        subst = MangleUnionFind.UnifyTypeExpr(
            [T.NewListType(BuiltinUFNumOrFloat)], [T.NewListType(BuiltinUFTypeVarX)]);
        Assert.True(subst.TryGetValue(BuiltinUFTypeVarX, out BaseTerm? got2));
        Assert.Equal(BuiltinUFNumOrFloat, got2);

        // Conflicting bindings fail.
        Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr(
            [T.NewListType(BuiltinUFTypeVarX), T.NewListType(BuiltinUFTypeVarX)],
            [BuiltinUFListNum, BuiltinUFListStr]));
    }

    [Fact]
    public void UnifyTypeExprUnionMembership()
    {
        // An actual type unifies with a declared union if it unifies with
        // one of its alternatives, in any position.
        (BaseTerm Left, BaseTerm Right)[] good =
        [
            (Constant.NumberBound, BuiltinUFNumOrFloat),
            (Constant.Float64Bound, BuiltinUFNumOrFloat),
            (BuiltinUFListNum, T.NewListType(BuiltinUFNumOrFloat)),
            (BuiltinUFListFloat, T.NewListType(BuiltinUFNumOrFloat)),
        ];
        foreach ((BaseTerm left, BaseTerm right) in good)
        {
            MangleUnionFind.UnifyTypeExpr([left], [right]);
        }
        // Non-members do not.
        (BaseTerm Left, BaseTerm Right)[] bad =
        [
            (Constant.DurationBound, BuiltinUFNumOrFloat),
            (BuiltinUFListStr, T.NewListType(BuiltinUFNumOrFloat)),
        ];
        foreach ((BaseTerm left, BaseTerm right) in bad)
        {
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr([left], [right]));
        }
    }

    [Fact]
    public void UnifyTypeExprUnionSubset()
    {
        // An actual union unifies with a declared type only if all of its
        // alternatives do.
        (BaseTerm Left, BaseTerm Right)[] good =
        [
            (BuiltinUFNumOrFloat, BuiltinUFFloatOrNum), // order does not matter
            (BuiltinUFNumOrFloat, Constant.AnyBound),
        ];
        foreach ((BaseTerm left, BaseTerm right) in good)
        {
            MangleUnionFind.UnifyTypeExpr([left], [right]);
        }

        (BaseTerm Left, BaseTerm Right)[] bad =
        [
            (BuiltinUFNumOrFloat, Constant.Float64Bound), // /number is not a /float64
            (BuiltinUFNumOrFloat, BuiltinUFNumOrStr),     // /float64 is not a member
            (BuiltinUFNumOrFloat, T.NewListType(BuiltinUFNumOrFloat)),
        ];
        foreach ((BaseTerm left, BaseTerm right) in bad)
        {
            Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr([left], [right]));
        }
    }

    [Fact]
    public void UnifyTypeExprWildcardBounds()
    {
        // The /any bound is the top of the type lattice and /bot the bottom;
        // neither conflicts with any other type, in any position.
        (BaseTerm Left, BaseTerm Right)[] pairs =
        [
            (Constant.AnyBound, Constant.NumberBound),
            (Constant.NumberBound, Constant.AnyBound),
            (Constant.BotBound, Constant.NumberBound),
            (BuiltinUFListNum, T.NewListType(Constant.AnyBound)),
            (BuiltinUFNumOrFloat, Constant.AnyBound),
            (T.NewListType(Constant.BotBound), BuiltinUFListNum), // empty list
        ];
        foreach ((BaseTerm left, BaseTerm right) in pairs)
        {
            MangleUnionFind.UnifyTypeExpr([left], [right]);
        }
        // Variables still bind to wildcard bounds.
        Dictionary<Variable, BaseTerm> subst = MangleUnionFind.UnifyTypeExpr(
            [T.NewListType(BuiltinUFTypeVarX)], [T.NewListType(Constant.AnyBound)]);
        Assert.True(subst.TryGetValue(BuiltinUFTypeVarX, out BaseTerm? got));
        Assert.Equal(Constant.AnyBound, got);
    }

    [Fact]
    public void UnifyTypeExprWildcardBindingThenConstraint()
    {
        // A type variable that first unifies with a wildcard (here: the /bot
        // element type of the empty list) must remain compatible with later,
        // concrete constraints.
        Dictionary<Variable, BaseTerm> subst = MangleUnionFind.UnifyTypeExpr(
            [T.NewListType(Constant.BotBound), Constant.NumberBound],
            [T.NewListType(BuiltinUFTypeVarX), BuiltinUFTypeVarX]);

        // The variable may end up bound to the wildcard; either way the
        // unification must succeed without conflict.
        subst.TryGetValue(BuiltinUFTypeVarX, out BaseTerm? got);
        Assert.True(got is null ||
                    got.Equals(Constant.BotBound) ||
                    got.Equals(Constant.NumberBound) ||
                    got.Equals(BuiltinUFTypeVarX),
            $"subst[{BuiltinUFTypeVarX}] = {got}, want {Constant.BotBound}, " +
            $"{Constant.NumberBound} or {BuiltinUFTypeVarX}");
    }

    [Fact]
    public void UnifyTypeExprUnionBacktracking()
    {
        // A failed alternative must not leave state behind.
        Dictionary<Variable, BaseTerm> subst = MangleUnionFind.UnifyTypeExpr(
            [Constant.Float64Bound, T.NewListType(BuiltinUFTypeVarX)],
            [BuiltinUFNumOrFloat, BuiltinUFListNum]);
        Assert.True(subst.TryGetValue(BuiltinUFTypeVarX, out BaseTerm? got));
        Assert.Equal(Constant.NumberBound, got);
        Assert.Single(subst);

        // If no alternative matches, the state must be restored as well.
        Assert.Throws<MangleException>(() => MangleUnionFind.UnifyTypeExpr(
            [Constant.DurationBound, T.NewListType(BuiltinUFTypeVarX)],
            [BuiltinUFNumOrFloat, BuiltinUFListNum]));
    }

    [Fact]
    public void UnifyTypeExprEmptyUnion()
    {
        ApplyFn empty = T.NewUnionType();
        Assert.Throws<MangleException>(() =>
            MangleUnionFind.UnifyTypeExpr([Constant.NumberBound], [empty]));
    }
}
