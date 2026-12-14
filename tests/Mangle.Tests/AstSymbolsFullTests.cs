using System.Buffers.Binary;
using Mangle.Ast;
using Mangle.Symbols;
using Xunit;
using Sym = Mangle.Symbols.Symbols;

namespace Mangle.Tests;

/// <summary>
/// Port of the Go tests in ast/ast_test.go, ast/temporal_test.go,
/// symbols/symbols_test.go, symbols/decldesugar_test.go and
/// symbols/nametrie_test.go.
/// </summary>
public class AstSymbolsFullTests
{
    private static Constant AstSymName(string s) => Constant.Name(s);

    private static Constant AstSymPair(Constant fst, Constant snd) => Constant.Pair(fst, snd);

    private static readonly Constant AstSymFooName = AstSymName("/foo");
    private static readonly Constant AstSymFooNameSame = AstSymName("/foo");
    private static readonly Constant AstSymBarName = AstSymName("/bar");
    private static readonly Constant AstSymBarString = Constant.String("bar");
    private static readonly Constant AstSymBazString = Constant.String("baz");
    private const long AstSymNum = -123;
    private static readonly Constant AstSymNumConstant = Constant.Number(AstSymNum);
    private const double AstSymFloatNum = 3.1415;
    private static readonly Constant AstSymFloatNumConstant = Constant.Float64(AstSymFloatNum);
    private static readonly Constant AstSymFooBarPair = AstSymPair(AstSymFooName, AstSymBarString);
    private static readonly Constant AstSymBarFooPair = AstSymPair(AstSymBarString, AstSymFooName);
    private static readonly Constant AstSymFooFooPair = AstSymPair(AstSymFooName, AstSymFooName);
    private static readonly Constant AstSymFooBarList = Constant.List([AstSymFooName, AstSymBarString]);
    private static readonly Constant AstSymBarFooList = Constant.List([AstSymBarString, AstSymFooName]);
    private static readonly Constant AstSymFooFooList = Constant.List([AstSymFooName, AstSymFooName]);
    private static readonly Constant AstSymFooPair = Constant.Pair(AstSymFooName, Constant.ListNil);
    private static readonly Constant AstSymFooList = Constant.List([AstSymFooName]);
    private static readonly Constant AstSymFooBarMap = Constant.Map(new Dictionary<Constant, Constant>
    {
        [AstSymFooName] = AstSymBarString,
    });
    private static readonly Constant AstSymFooBarStruct = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [AstSymFooName] = AstSymBarString,
    });
    private static readonly Constant AstSymMapExample = Constant.Map(new Dictionary<Constant, Constant>
    {
        [AstSymBarString] = AstSymFooName,
        [AstSymBazString] = AstSymBarName,
    });
    private static readonly Constant AstSymMapExampleSame = Constant.Map(new Dictionary<Constant, Constant>
    {
        [AstSymBazString] = AstSymBarName,
        [AstSymBarString] = AstSymFooNameSame,
    });
    private static readonly Constant AstSymMapExampleOther = Constant.Map(new Dictionary<Constant, Constant>
    {
        [AstSymBazString] = AstSymBarName,
    });
    private static readonly Constant AstSymStructExample = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [AstSymFooName] = AstSymFooName,
        [AstSymBarName] = AstSymNumConstant,
    });
    private static readonly Constant AstSymStructExampleSame = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [AstSymFooNameSame] = AstSymFooNameSame,
        [AstSymBarName] = AstSymNumConstant,
    });
    private static readonly Constant AstSymStructExampleOther = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [AstSymBarName] = AstSymNumConstant,
    });

    private static Decl AstSymMakeDecl(
        Atom atom,
        IReadOnlyList<Atom>? descr,
        IReadOnlyList<BoundDecl> bounds,
        InclusionConstraint? incl) => Decl.New(atom, descr, bounds, incl);

    private static Decl AstSymMakeSyntheticDecl(Atom atom) => Decl.NewSynthetic(atom);

    private static DateTimeOffset AstSymUtc(
        int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    private static TemporalBound AstSymAt(DateTimeOffset t) => Mangle.Ast.TemporalBound.FromTimestamp(t);

    // ---------------------------------------------------------------------
    // ast/ast_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void SelfEquals()
    {
        Term[] tests =
        [
            new Variable("X"),
            AstSymName("/foo"),
            Constant.String("foo"),
            Constant.Number(-123),
            AstSymFloatNumConstant,
            AstSymFooBarPair,
            AstSymFooBarList,
            Atom.New("foo", new Variable("X")),
            new Eq(new Variable("X"), new Variable("Y")),
            new Ineq(new Variable("X"), new Variable("Y")),
            new ApplyFn(new FunctionSym("fn:list", -1), [Constant.Number(1), AstSymName("/foo")]),
            AstSymMapExample,
            AstSymStructExample,
        ];
        foreach (Term testcase in tests)
        {
            Assert.True(testcase.Equals(testcase), $"({testcase}).Equals itself");
        }
    }

    [Fact]
    public void EqualsStructured()
    {
        (Constant Left, Constant Right, bool Want)[] tests =
        [
            (AstSymFooPair, AstSymFooList, false),
            (AstSymFooFooPair, AstSymFooFooList, false),
            (AstSymFooPair, AstSymFooName, false),
            (AstSymFooBarPair, AstSymFooBarMap, false),
            (AstSymFooBarStruct, AstSymFooBarMap, false),
            (AstSymFooBarList, AstSymFooBarStruct, false),
            (AstSymFooBarPair, AstSymFooBarPair, true),
            (AstSymFooBarPair, AstSymBarFooPair, false),
            (AstSymFooBarList, AstSymBarFooList, false),
            (AstSymFooBarList, AstSymFooBarList, true),
            (AstSymMapExample, AstSymMapExampleSame, true),
            (AstSymMapExample, AstSymMapExampleOther, false),
            (AstSymMapExample, Constant.MapNil, false),
            (Constant.MapNil, AstSymMapExample, false),
            (Constant.MapNil, Constant.MapNil, true),
            (AstSymStructExample, AstSymStructExampleSame, true),
            (AstSymStructExample, AstSymStructExampleOther, false),
            (AstSymStructExample, Constant.StructNil, false),
            (Constant.StructNil, AstSymStructExample, false),
        ];
        foreach ((Constant left, Constant right, bool want) in tests)
        {
            Assert.Equal(want, left.Equals(right));
            if (want)
            {
                Assert.Equal(left.Hash(), right.Hash());
            }
            else
            {
                Assert.NotEqual(left.Hash(), right.Hash());
            }
        }
    }

    [Fact]
    public void EqualsSlice()
    {
        (Constant[] Left, Constant[] Right, bool Want)[] tests =
        [
            ([AstSymFooName], [], false),
            ([AstSymFooName, AstSymFooName], [AstSymFooName, AstSymFooName], true),
            ([AstSymFooName, AstSymFooName], [AstSymFooName], false),
            ([AstSymFooFooPair, AstSymFooFooList], [AstSymFooFooPair, AstSymFooFooList], true),
        ];
        foreach ((Constant[] left, Constant[] right, bool want) in tests)
        {
            Assert.Equal(want, Constant.EqualsConstants(left, right));
        }
    }

    [Fact]
    public void SortIndexInto()
    {
        Constant[] keys = [AstSymFooName, AstSymBarString, AstSymFooBarPair];
        int[] index = Constant.SortedIndices(keys);
        Assert.Equal([2, 1, 0], index);
    }

    [Fact]
    public void EqualsNegative()
    {
        (Term Left, Term Right)[] tests =
        [
            (AstSymFooBarPair, AstSymFooBarList),
            (AstSymFooBarPair, AstSymBarFooPair),
            (AstSymFooBarPair, AstSymFooFooPair),
            (AstSymFooBarList, AstSymFooBarPair),
            (AstSymFooBarList, AstSymBarFooList),
            (AstSymFooBarList, AstSymFooFooList),
            (AstSymFooBarList, Constant.ListNil),
            (AstSymFloatNumConstant, AstSymNumConstant),
            (Constant.ListNil, AstSymFooBarList),
            (new Variable("X"), new Variable("Y")),
            (AstSymName("/foo"), AstSymName("/bar")),
            (AstSymName("/foo"), Constant.String("foo")),
            (Atom.New("foo", new Variable("X")), Atom.New("foo", new Variable("Y"))),
            (new Eq(new Variable("X"), new Variable("Y")), new Eq(new Variable("Y"), new Variable("X"))),
            (new Ineq(new Variable("X"), new Variable("Y")), new Ineq(new Variable("Y"), new Variable("X"))),
        ];
        foreach ((Term left, Term right) in tests)
        {
            Assert.False(left.Equals(right), $"({left}).Equals({right})");
        }
    }

    [Fact]
    public void Hash()
    {
        (Constant Constant, ulong Want)[] tests =
        [
            (AstSymFooName, AstHash.Fnv64("/foo")),
            (AstSymBarString, AstHash.Fnv64("bar")),
            (Constant.Number(AstSymNum), unchecked((ulong)AstSymNum)),
            (AstSymFloatNumConstant, unchecked((ulong)BitConverter.DoubleToInt64Bits(AstSymFloatNum))),
            (AstSymFooBarPair, unchecked((ulong)AstHash.FuzzyPairHash(AstSymFooName, AstSymBarString, ConstantType.PairShape))),
            (Constant.List([AstSymFooName]), unchecked((ulong)AstHash.FuzzyPairHash(AstSymFooName, Constant.ListNil, ConstantType.ListShape))),
            (Constant.MapCons(AstSymFooName, AstSymBarString, Constant.MapNil), unchecked((ulong)AstHash.FuzzyPairHash(AstSymFooBarPair, Constant.MapNil, ConstantType.MapShape))),
            (Constant.StructCons(AstSymFooName, AstSymBarString, Constant.StructNil), unchecked((ulong)AstHash.FuzzyPairHash(AstSymFooBarPair, Constant.StructNil, ConstantType.StructShape))),
        ];
        foreach ((Constant c, ulong want) in tests)
        {
            Assert.Equal(want, c.Hash());
        }
    }

    [Fact]
    public void AtomHash()
    {
        Atom a = Atom.New("bar", Constant.String("foo"));
        ulong h = AstHash.Fnv64("bar");
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, ((Constant)a.Args[0]).Hash());
        foreach (byte x in b)
        {
            h *= 1099511628211UL;
            h ^= x;
        }
        Assert.Equal(h, a.Hash());
    }

    [Fact]
    public void String()
    {
        (string Name, Term Term, string Want)[] tests =
        [
            ("name constant", AstSymName("/foo"), "/foo"),
            ("number constant", Constant.Number(52), "52"),
            ("float constant", Constant.Float64(52.34), "52.34"),
            ("pair constant", AstSymFooBarPair, "fn:pair(/foo, \"bar\")"),
            ("list constant", AstSymFooBarList, "[/foo, \"bar\"]"),
            ("variable", new Variable("X"), "X"),
            ("atom", Atom.New("bar", new Variable("X")), "bar(X)"),
            ("moreargs", Atom.New("bar", new Variable("X"), new Variable("Y"), AstSymName("/foo")), "bar(X,Y,/foo)"),
            ("negated atom", NegAtom.New("bar", new Variable("X")), "!bar(X)"),
            ("equality", new Eq(AstSymName("/bar"), new Variable("X")), "/bar = X"),
            ("equality 2", new Eq(new Variable("Y"), new Variable("X")), "Y = X"),
            ("inequality", new Ineq(new Variable("Y"), new Variable("X")), "Y != X"),
        ];
        foreach ((string name, Term term, string want) in tests)
        {
            Assert.Equal(want, term.ToString());
        }
    }

    [Fact]
    public void Name()
    {
        (string Str, bool Ok)[] tests =
        [
            ("/bar", true),
            ("/bar/baz", true),
            ("/", false),
            ("/bar/", false),
            ("//bar/", false),
        ];
        foreach ((string str, bool ok) in tests)
        {
            bool constructed = Constant.TryName(str, out Constant? c);
            Assert.Equal(ok, constructed);
            if (constructed)
            {
                Assert.Equal(str, c!.NameValue());
            }
        }
    }

    [Fact]
    public void StringConstant()
    {
        (Constant Constant, string Want)[] tests =
        [
            (Constant.String("Lean down your ear upon the earth and listen."),
                "Lean down your ear upon the earth and listen."),
            (Constant.String("hello world \" \\\\ \""), "hello world \" \\\\ \""),
        ];
        foreach ((Constant c, string want) in tests)
        {
            Assert.Equal(want, c.StringValue());
        }
    }

    [Fact]
    public void NumberConstant()
    {
        Constant c = Constant.Number(-42);
        Assert.Equal(-42, c.NumberValue());
    }

    [Fact]
    public void PairConstant()
    {
        Constant num = Constant.Number(-200);
        Constant str = Constant.String("bar");
        Constant c = Constant.Pair(num, str);
        (Constant first, Constant second) = c.PairValue();
        Assert.True(first.Equals(num));
        Assert.True(second.Equals(str));
    }

    [Fact]
    public void ListConstant()
    {
        Constant[] elems = [Constant.Number(-42), Constant.String("foo")];
        Constant c = Constant.List(elems);
        List<Constant> output = c.ListValues().ToList();
        Assert.True(Constant.EqualsConstants(output, elems));
    }

    [Fact]
    public void BasicData()
    {
        string[] names = ["tuple", "map"];
        Subst[] substs =
        [
            new ConstSubstList(
            [
                new ConstSubstPair(new Variable("X"), AstSymName("/bar")),
                new ConstSubstPair(new Variable("Y"), AstSymName("/baz")),
            ]),
            new ConstSubstMap
            {
                [new Variable("X")] = AstSymName("/bar"),
                [new Variable("Y")] = AstSymName("/baz"),
            },
        ];
        foreach (Subst subst in substs)
        {
            Assert.True(subst.Get(new Variable("X"))!.Equals(AstSymName("/bar")));
            Assert.True(subst.Get(new Variable("Y"))!.Equals(AstSymName("/baz")));
        }
        Assert.Equal(2, names.Length);
    }

    [Fact]
    public void AddVars()
    {
        (Term Term, string[] Want)[] tests =
        [
            (new Variable("X"), ["X"]),
            (new Variable("_"), ["_"]),
            (Atom.New("foo", new Variable("X")), ["X"]),
            (new Eq(new Variable("Y"), new ApplyFn(new FunctionSym("fn:foo", 1), [new Variable("X")])),
                ["X", "Y"]),
        ];
        foreach ((Term term, string[] want) in tests)
        {
            var vars = new HashSet<Variable>();
            AstTerms.AddVars(term, vars);
            Assert.Equal(want.Length, vars.Count);
            foreach (string v in want)
            {
                Assert.Contains(new Variable(v), vars);
            }
        }
    }

    [Fact]
    public void ReplaceWildcards()
    {
        (Clause Clause, int WantNumVars)[] tests =
        [
            (Clause.New(
                Atom.New("foo", new Variable("X")),
                [
                    Atom.New("baz", new Variable("X"), new Variable("_")),
                    Atom.New("bar", new Variable("_"), new Variable("X")),
                ]), 3),
        ];
        foreach ((Clause clause, int wantNumVars) in tests)
        {
            Clause got = clause.ReplaceWildcards();
            var vars = new HashSet<Variable>();
            AstTerms.AddVarsFromClause(got, vars);
            Assert.DoesNotContain(new Variable("_"), vars);
            Assert.Equal(wantNumVars, vars.Count);
        }
    }

    [Fact]
    public void DeclPackage()
    {
        (string Predicate, string Want)[] tests =
        [
            ("bar", ""),
            ("foo.bar", "foo"),
            ("foo.baz.bar", "foo.baz"),
        ];
        foreach ((string predicate, string want) in tests)
        {
            Decl decl = AstSymMakeSyntheticDecl(Atom.NewQuery(new PredicateSym(predicate, 1)));
            Assert.Equal(want, decl.PackageID());
            Assert.True(decl.IsSynthetic());
        }
    }

    [Fact]
    public void DeclPackageDecl()
    {
        foreach (string test in new[] { "foo", "foo.bar", "foo.baz.bar" })
        {
            var decl = new Decl(
                Atom.New("Package"),
                [Atom.New("name", Constant.String(test))],
                []);
            Assert.Equal(test, decl.PackageID());
        }
    }

    [Fact]
    public void DeclVisible()
    {
        (string Desc, Decl Decl, bool Want)[] tests =
        [
            ("Private atom, predicate is not visible.",
                AstSymMakeDecl(Atom.New("foo.bar"), [Atom.New("private")], [], null), false),
            ("Public atom, predicate is visible.",
                AstSymMakeDecl(Atom.New("foo.bar"), [Atom.New("public")], [], null), true),
            ("No atom, predicate is visible",
                AstSymMakeDecl(Atom.New("foo.bar"), null, [], null), true),
        ];
        foreach ((string desc, Decl decl, bool want) in tests)
        {
            Assert.Equal(want, decl.Visible());
        }
    }

    [Fact]
    public void ModeCheck()
    {
        var mode = new Mode([ArgMode.Input, ArgMode.Output, ArgMode.InputOutput]);
        (Atom Goal, HashSet<Variable>? Bound, bool Want)[] tests =
        [
            (Atom.New("foo", new Variable("X"), Constant.Number(2), Constant.Number(3)), null, false),
            (Atom.New("foo", Constant.Number(2), new Variable("X"), Constant.Number(3)), null, true),
            (Atom.New("foo", new Variable("X"), Constant.Number(2), Constant.Number(3)), [new Variable("X")], false),
            (Atom.New("foo", new Variable("X"), new Variable("Y"), Constant.Number(3)), [new Variable("X")], true),
            (Atom.New("foo", new Variable("X"), new Variable("Y"), new Variable("Z")), [new Variable("X")], true),
        ];
        foreach ((Atom goal, HashSet<Variable>? bound, bool want) in tests)
        {
            bool ok = true;
            try
            {
                mode.Check(goal, bound);
            }
            catch (MangleException)
            {
                ok = false;
            }
            Assert.Equal(want, ok);
        }
    }

    [Fact]
    public void TimeConstant()
    {
        Assert.Equal(0, Constant.Time(0).TimeValue());

        long nanos = 1705315800L * 1_000_000_000L;
        Assert.Equal(nanos, Constant.Time(nanos).TimeValue());

        const long negNanos = -1_000_000_000L;
        Assert.Equal(negNanos, Constant.Time(negNanos).TimeValue());
    }

    [Fact]
    public void TimeConstantEquality()
    {
        Constant t1 = Constant.Time(1705315800000000000);
        Constant t2 = Constant.Time(1705315800000000000);
        Constant t3 = Constant.Time(1705315801000000000);

        Assert.True(t1.Equals(t2));
        Assert.False(t1.Equals(t3));

        Constant n = Constant.Number(1705315800000000000);
        Assert.False(t1.Equals(n));
    }

    [Fact]
    public void TimeConstantString()
    {
        Assert.Equal("fn:time:parse_rfc3339(\"1970-01-01T00:00:00Z\")", Constant.Time(0).ToString());

        long nanos = 1705314600123456789L;
        Assert.Equal("fn:time:parse_rfc3339(\"2024-01-15T10:30:00.123456789Z\")", Constant.Time(nanos).ToString());
    }

    [Fact]
    public void TimeValueError()
    {
        Assert.Throws<MangleException>(() => Constant.Number(42).TimeValue());
        Assert.Throws<MangleException>(() => Constant.String("2024-01-15T10:30:00Z").TimeValue());
    }

    [Fact]
    public void DurationConstant()
    {
        Assert.Equal(0, Constant.Duration(0).DurationValue());

        long hourNanos = 3600L * 1_000_000_000L;
        Assert.Equal(hourNanos, Constant.Duration(hourNanos).DurationValue());

        Assert.Equal(-1_000_000_000L, Constant.Duration(-1_000_000_000L).DurationValue());
    }

    [Fact]
    public void DurationConstantEquality()
    {
        Constant d1 = Constant.Duration(3600000000000);
        Constant d2 = Constant.Duration(3600000000000);
        Constant d3 = Constant.Duration(7200000000000);

        Assert.True(d1.Equals(d2));
        Assert.False(d1.Equals(d3));

        Constant n = Constant.Number(3600000000000);
        Assert.False(d1.Equals(n));

        Constant ts = Constant.Time(3600000000000);
        Assert.False(d1.Equals(ts));
    }

    [Fact]
    public void DurationConstantString()
    {
        (long Nanos, string Want)[] tests =
        [
            (0, "fn:duration:parse(\"0s\")"),
            (1_000_000_000, "fn:duration:parse(\"1s\")"),
            (60_000_000_000, "fn:duration:parse(\"1m0s\")"),
            (3_600_000_000_000, "fn:duration:parse(\"1h0m0s\")"),
            (5_400_000_000_000, "fn:duration:parse(\"1h30m0s\")"),
            (-1_000_000_000, "fn:duration:parse(\"-1s\")"),
            (1_500_000, "fn:duration:parse(\"1.5ms\")"),
            (1_500, "fn:duration:parse(\"1.5\u00b5s\")"),
            (150, "fn:duration:parse(\"150ns\")"),
        ];
        foreach ((long nanos, string want) in tests)
        {
            Assert.Equal(want, Constant.Duration(nanos).ToString());
        }
    }

    [Fact]
    public void DurationValueError()
    {
        Assert.Throws<MangleException>(() => Constant.Number(42).DurationValue());
        Assert.Throws<MangleException>(() => Constant.Time(1705315800000000000).DurationValue());
    }

    [Fact]
    public void TimeDurationHash()
    {
        Constant t1 = Constant.Time(1705314600000000000);
        Constant t2 = Constant.Time(1705314600000000000);
        Assert.Equal(t1.Hash(), t2.Hash());

        Constant d1 = Constant.Duration(3600000000000);
        Constant d2 = Constant.Duration(3600000000000);
        Assert.Equal(d1.Hash(), d2.Hash());

        Constant t3 = Constant.Time(1705314601000000000);
        Assert.NotEqual(t1.Hash(), t3.Hash());

        Constant d3 = Constant.Duration(7200000000000);
        Assert.NotEqual(d1.Hash(), d3.Hash());
    }

    // ---------------------------------------------------------------------
    // ast/temporal_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void TemporalBound()
    {
        (string Name, TemporalBound Bound, string WantStr, TemporalBoundType WantType)[] tests =
        [
            ("timestamp bound", AstSymAt(AstSymUtc(2024, 3, 15, 10, 30)), "2024-03-15T10:30:00Z",
                TemporalBoundType.TimestampBound),
            ("variable bound", Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T")), "T",
                TemporalBoundType.VariableBound),
            ("negative infinity", Mangle.Ast.TemporalBound.NegativeInfinity(), "_",
                TemporalBoundType.NegativeInfinityBound),
            ("positive infinity", Mangle.Ast.TemporalBound.PositiveInfinity(), "_",
                TemporalBoundType.PositiveInfinityBound),
        ];

        foreach ((string name, TemporalBound bound, string wantStr, TemporalBoundType wantType) in tests)
        {
            Assert.Equal(wantStr, bound.ToString());
            Assert.Equal(wantType, bound.Type);
        }
    }

    [Fact]
    public void TemporalBoundEquals()
    {
        DateTimeOffset t1 = AstSymUtc(2024, 3, 15, 10, 30);
        DateTimeOffset t2 = AstSymUtc(2024, 3, 15, 10, 30);
        DateTimeOffset t3 = AstSymUtc(2024, 3, 16, 10, 30);

        (string Name, TemporalBound A, TemporalBound B, bool Want)[] tests =
        [
            ("same timestamp", AstSymAt(t1), AstSymAt(t2), true),
            ("different timestamps", AstSymAt(t1), AstSymAt(t3), false),
            ("same variable", Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T")),
                Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T")), true),
            ("different variables", Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T1")),
                Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T2")), false),
            ("both negative infinity", Mangle.Ast.TemporalBound.NegativeInfinity(),
                Mangle.Ast.TemporalBound.NegativeInfinity(), true),
            ("both positive infinity", Mangle.Ast.TemporalBound.PositiveInfinity(),
                Mangle.Ast.TemporalBound.PositiveInfinity(), true),
            ("negative vs positive infinity", Mangle.Ast.TemporalBound.NegativeInfinity(),
                Mangle.Ast.TemporalBound.PositiveInfinity(), false),
            ("timestamp vs variable", AstSymAt(t1), Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T")),
                false),
        ];

        foreach ((string name, TemporalBound a, TemporalBound b, bool want) in tests)
        {
            Assert.Equal(want, a.Equals(b));
        }
    }

    [Fact]
    public void Interval()
    {
        DateTimeOffset t1 = AstSymUtc(2020, 1, 1);
        DateTimeOffset t2 = AstSymUtc(2023, 6, 15);

        (string Name, Interval Interval, string WantStr, bool IsEternal, bool IsPoint)[] tests =
        [
            ("concrete interval", Mangle.Ast.Interval.New(AstSymAt(t1), AstSymAt(t2)),
                "@[2020-01-01T00:00:00Z, 2023-06-15T00:00:00Z]", false, false),
            ("eternal interval", Mangle.Ast.Interval.Eternal(), "", true, false),
            ("point interval", Mangle.Ast.Interval.NewPoint(t1), "@[2020-01-01T00:00:00Z]", false, true),
            ("half-open interval (unbounded end)",
                Mangle.Ast.Interval.New(AstSymAt(t1), Mangle.Ast.TemporalBound.PositiveInfinity()),
                "@[2020-01-01T00:00:00Z, _]", false, false),
            ("interval with variable",
                Mangle.Ast.Interval.New(AstSymAt(t1), Mangle.Ast.TemporalBound.NewVariableBound(new Variable("T"))),
                "@[2020-01-01T00:00:00Z, T]", false, false),
        ];

        foreach ((string name, Interval interval, string wantStr, bool isEternal, bool isPoint) in tests)
        {
            Assert.Equal(wantStr, interval.ToString());
            Assert.Equal(isEternal, interval.IsEternal);
            Assert.Equal(isPoint, interval.IsPoint);
        }
    }

    [Fact]
    public void IntervalContains()
    {
        DateTimeOffset start = AstSymUtc(2020, 1, 1);
        DateTimeOffset end = AstSymUtc(2023, 6, 15);
        Interval interval = Mangle.Ast.Interval.New(AstSymAt(start), AstSymAt(end));

        (string Name, DateTimeOffset T, bool Want)[] tests =
        [
            ("time within interval", AstSymUtc(2021, 6, 1), true),
            ("time at start", start, true),
            ("time at end", end, true),
            ("time before interval", AstSymUtc(2019, 1, 1), false),
            ("time after interval", AstSymUtc(2024, 1, 1), false),
        ];

        foreach ((string name, DateTimeOffset t, bool want) in tests)
        {
            Assert.Equal(want, interval.Contains(t));
        }
    }

    [Fact]
    public void IntervalContainsWithUnbounded()
    {
        DateTimeOffset start = AstSymUtc(2020, 1, 1);

        Interval openEnd = Mangle.Ast.Interval.New(AstSymAt(start), Mangle.Ast.TemporalBound.PositiveInfinity());
        Interval openStart = Mangle.Ast.Interval.New(Mangle.Ast.TemporalBound.NegativeInfinity(), AstSymAt(start));
        Interval eternal = Mangle.Ast.Interval.Eternal();

        DateTimeOffset testTime = AstSymUtc(2025, 1, 1);
        DateTimeOffset pastTime = AstSymUtc(2015, 1, 1);

        Assert.True(openEnd.Contains(testTime), "Open-end interval should contain future time");
        Assert.False(openEnd.Contains(pastTime), "Open-end interval should not contain time before start");

        Assert.False(openStart.Contains(testTime), "Open-start interval should not contain time after end");
        Assert.True(openStart.Contains(pastTime), "Open-start interval should contain past time");

        Assert.True(eternal.Contains(testTime) && eternal.Contains(pastTime),
            "Eternal interval should contain all times");
    }

    [Fact]
    public void IntervalOverlaps()
    {
        Interval a = Mangle.Ast.Interval.New(
            AstSymAt(AstSymUtc(2020, 1, 1)),
            AstSymAt(AstSymUtc(2022, 12, 31)));

        (string Name, Interval B, bool Want)[] tests =
        [
            ("overlapping interval",
                Mangle.Ast.Interval.New(AstSymAt(AstSymUtc(2021, 1, 1)), AstSymAt(AstSymUtc(2023, 12, 31))),
                true),
            ("contained interval",
                Mangle.Ast.Interval.New(AstSymAt(AstSymUtc(2021, 1, 1)), AstSymAt(AstSymUtc(2021, 12, 31))),
                true),
            ("before interval",
                Mangle.Ast.Interval.New(AstSymAt(AstSymUtc(2018, 1, 1)), AstSymAt(AstSymUtc(2019, 12, 31))),
                false),
            ("after interval",
                Mangle.Ast.Interval.New(AstSymAt(AstSymUtc(2024, 1, 1)), AstSymAt(AstSymUtc(2025, 12, 31))),
                false),
            ("touching at end",
                Mangle.Ast.Interval.New(AstSymAt(AstSymUtc(2022, 12, 31)), AstSymAt(AstSymUtc(2023, 12, 31))),
                true),
        ];

        foreach ((string name, Interval b, bool want) in tests)
        {
            Assert.Equal(want, a.Overlaps(b));
        }
    }

    [Fact]
    public void TemporalAtom()
    {
        Constant alice = AstSymName("/alice");
        Constant engineering = AstSymName("/engineering");
        Atom atom = Atom.New("team_member", alice, engineering);

        DateTimeOffset start = AstSymUtc(2020, 1, 1);
        DateTimeOffset end = AstSymUtc(2023, 6, 15);
        Interval interval = Mangle.Ast.Interval.New(AstSymAt(start), AstSymAt(end));

        (string Name, TemporalAtom Ta, string WantStr)[] tests =
        [
            ("atom without temporal annotation", new TemporalAtom(atom, null),
                "team_member(/alice,/engineering)"),
            ("atom with temporal annotation", new TemporalAtom(atom, interval),
                "team_member(/alice,/engineering)@[2020-01-01T00:00:00Z, 2023-06-15T00:00:00Z]"),
        ];

        foreach ((string name, TemporalAtom ta, string wantStr) in tests)
        {
            Assert.Equal(wantStr, ta.ToString());
        }
    }

    [Fact]
    public void TemporalOperator()
    {
        Interval interval = Mangle.Ast.Interval.New(
            AstSymAt(AstSymUtc(2024, 1, 1)),
            AstSymAt(AstSymUtc(2024, 1, 8)));

        (string Name, TemporalOperator Op, string WantStr)[] tests =
        [
            ("diamond minus", new TemporalOperator(TemporalOperatorType.DiamondMinus, interval),
                "<-[2024-01-01T00:00:00Z, 2024-01-08T00:00:00Z]"),
            ("box minus", new TemporalOperator(TemporalOperatorType.BoxMinus, interval),
                "[-[2024-01-01T00:00:00Z, 2024-01-08T00:00:00Z]"),
        ];

        foreach ((string name, TemporalOperator op, string wantStr) in tests)
        {
            Assert.Equal(wantStr, op.ToString());
        }
    }

    [Fact]
    public void DateHelpers()
    {
        Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
        try
        {
            // Date uses default timezone.
            DateTimeOffset d = Timezones.Date(2024, 1, 15);
            Assert.Equal(TimeSpan.Zero, d.Offset);
            Assert.Equal(2024, d.Year);
            Assert.Equal(1, d.Month);
            Assert.Equal(15, d.Day);
            Assert.Equal(0, d.Hour);
            Assert.Equal(0, d.Minute);
            Assert.Equal(0, d.Second);

            // DateTime uses default timezone.
            DateTimeOffset dt = Timezones.DateTime(2024, 1, 15, 10, 30);
            Assert.Equal(10, dt.Hour);
            Assert.Equal(30, dt.Minute);

            // DateTimeSec uses default timezone.
            DateTimeOffset dts = Timezones.DateTimeSec(2024, 1, 15, 10, 30, 45);
            Assert.Equal(45, dts.Second);

            // SetTimezone with string changes behavior.
            try
            {
                Timezones.SetTimezone("America/New_York");
                DateTimeOffset ny = Timezones.Date(2024, 1, 15);
                Assert.Equal(TimeSpan.FromHours(-5), ny.Offset);

                Timezones.SetTimezone("UTC");
                Assert.Equal(TimeSpan.Zero, Timezones.Date(2024, 1, 15).Offset);
            }
            catch (TimeZoneNotFoundException)
            {
                // Could not load America/New_York timezone.
            }

            // SetTimezone with abbreviations.
            try
            {
                Timezones.SetTimezone("PST");
                TimeZoneInfo la = Timezones.ParseTimezone("America/Los_Angeles");
                Assert.Equal(la.BaseUtcOffset, Timezones.GetDefaultTimezone().BaseUtcOffset);
                Assert.Equal(TimeSpan.FromHours(-8), Timezones.Date(2024, 1, 15).Offset);
            }
            catch (TimeZoneNotFoundException)
            {
                // Could not load PST timezone.
            }
            finally
            {
                Timezones.SetTimezone("UTC");
            }

            // SetTimezone with Local.
            Timezones.SetTimezone("Local");
            Assert.Equal(TimeZoneInfo.Local.Id, Timezones.GetDefaultTimezone().Id);
            Timezones.SetTimezone("UTC");

            // DateIn with string timezone.
            Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
            DateTimeOffset inNy = Timezones.DateIn(2024, 1, 15, "America/New_York");
            Assert.Equal(TimeSpan.FromHours(-5), inNy.Offset);

            // Default should still be UTC.
            Assert.Equal(TimeSpan.Zero, Timezones.Date(2024, 1, 15).Offset);

            // DateIn with abbreviation.
            DateTimeOffset inPst = Timezones.DateIn(2024, 1, 15, "PST");
            Assert.Equal(TimeSpan.FromHours(-8), inPst.Offset);

            // GetDefaultTimezone returns current setting.
            Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
            Assert.Equal(TimeZoneInfo.Utc.Id, Timezones.GetDefaultTimezone().Id);

            // SetDefaultTimezone with null defaults to UTC.
            Timezones.SetDefaultTimezone(null);
            Assert.Equal(TimeZoneInfo.Utc.Id, Timezones.GetDefaultTimezone().Id);

            // MustSetTimezone throws on invalid.
            Assert.Throws<MangleException>(() => Timezones.MustSetTimezone("Invalid/Timezone"));
            Timezones.SetTimezone("UTC");
        }
        finally
        {
            Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
        }
    }

    [Fact]
    public void DateInterval()
    {
        Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
        try
        {
            Interval interval = TemporalHelpers.DateInterval(2023, 1, 1, 2024, 12, 31);

            DateTimeOffset startTime = interval.Start.Time().ToUniversalTime();
            DateTimeOffset endTime = interval.End.Time().ToUniversalTime();

            Assert.Equal(2023, startTime.Year);
            Assert.Equal(1, startTime.Month);
            Assert.Equal(1, startTime.Day);
            Assert.Equal(2024, endTime.Year);
            Assert.Equal(12, endTime.Month);
            Assert.Equal(31, endTime.Day);
        }
        finally
        {
            Timezones.SetDefaultTimezone(TimeZoneInfo.Utc);
        }
    }

    [Fact]
    public void TimeInterval()
    {
        DateTimeOffset start = AstSymUtc(2024, 1, 1, 10, 0);
        DateTimeOffset end = AstSymUtc(2024, 1, 1, 18, 0);

        Interval interval = TemporalHelpers.TimeInterval(start, end);

        Assert.Equal(start, interval.Start.Time());
        Assert.Equal(end, interval.End.Time());
    }

    // ---------------------------------------------------------------------
    // symbols/symbols_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void HasType()
    {
        Constant fooName = AstSymName("/foo");
        Constant fooBarName = AstSymName("/foo/bar");

        (BaseTerm Tpe, Constant[] Good, Constant[] Bad)[] tests =
        [
            (Constant.AnyBound, [Constant.String("foo"), Constant.Number(23), Constant.ListNil], []),
            (Constant.NameBound, [Constant.NameBound, fooName],
                [Constant.String("foo"), Constant.Number(23), Constant.ListNil]),
            (fooName, [fooBarName], [fooName, Constant.Number(23), Constant.ListNil]),
            (Constant.NumberBound, [Constant.Number(23)],
                [Constant.String("foo"), Constant.AnyBound, Constant.ListNil]),
            (Constant.StringBound, [Constant.String("foo")],
                [Constant.Number(23), Constant.AnyBound, Constant.ListNil]),
            (TypeExprs.NewListType(Constant.NumberBound),
                [Constant.ListNil, Constant.List([Constant.Number(2), Constant.Number(2)])],
                [
                    Constant.Number(23),
                    Constant.AnyBound,
                    Constant.List([Constant.String("foo")]),
                    Constant.List([Constant.Number(2), Constant.String("foo")]),
                ]),
            (TypeExprs.NewPairType(Constant.Float64Bound, Constant.StringBound),
                [AstSymPair(Constant.Float64(2.2), Constant.String("foo"))],
                [Constant.Number(2), AstSymPair(Constant.String("foo"), Constant.Number(2))]),
            (TypeExprs.NewTupleType(Constant.NumberBound, Constant.StringBound,
                    TypeExprs.NewListType(Constant.NumberBound)),
                [AstSymPair(Constant.Number(2), AstSymPair(Constant.String("foo"), Constant.ListNil))],
                [Constant.Number(2), AstSymPair(Constant.String("foo"), Constant.Number(2))]),
            (TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound,
                    TypeExprs.NewListType(Constant.NumberBound)),
                [
                    Constant.Number(2),
                    Constant.String("foo"),
                    Constant.ListNil,
                    Constant.List([Constant.Number(2), Constant.Number(2)]),
                ],
                [Constant.AnyBound, Constant.List([Constant.String("foo")])]),
            (TypeExprs.NewSingletonType(Constant.TrueConstant), [Constant.TrueConstant],
                [Constant.FalseConstant]),
            (TypeExprs.NewUnionType(
                    TypeExprs.NewSingletonType(Constant.TrueConstant),
                    TypeExprs.NewSingletonType(Constant.FalseConstant)),
                [Constant.TrueConstant, Constant.FalseConstant],
                [Constant.AnyBound]),
        ];
        foreach ((BaseTerm tpe, Constant[] good, Constant[] bad) in tests)
        {
            Sym.TypeHandle h = Sym.NewSetHandle(tpe);
            foreach (Constant c in good)
            {
                Assert.True(h.HasType(c), $"NewTypeHandle({tpe}).HasType({c})=false want true");
            }
            foreach (Constant c in bad)
            {
                Assert.False(h.HasType(c), $"NewTypeHandle({tpe}).HasType({c})=true want false");
            }
        }
    }

    [Fact]
    public void WellformedBound()
    {
        BaseTerm[] tests =
        [
            TypeExprs.NewFunType(
                TypeExprs.NewPairType(new Variable("X"), new Variable("Y")),
                new Variable("X"), new Variable("Y")),
        ];
        foreach (BaseTerm tpe in tests)
        {
            Assert.NotNull(Sym.NewBoundHandle(tpe));
        }
    }

    [Fact]
    public void WellformedType()
    {
        (BaseTerm Tpe, Dictionary<Variable, BaseTerm> Vars)[] tests =
        [
            (TypeExprs.NewFunType(
                    TypeExprs.NewPairType(new Variable("X"), new Variable("Y")),
                    new Variable("X"), new Variable("Y")),
                new Dictionary<Variable, BaseTerm>
                {
                    [new Variable("X")] = Constant.NumberBound,
                    [new Variable("Y")] = Constant.NumberBound,
                }),
        ];
        foreach ((BaseTerm tpe, Dictionary<Variable, BaseTerm> vars) in tests)
        {
            Assert.NotNull(Sym.NewTypeHandle(vars, tpe));
        }
    }

    [Fact]
    public void WellformedTypeNegative()
    {
        (BaseTerm Tpe, Dictionary<Variable, BaseTerm>? Vars)[] tests =
        [
            (TypeExprs.NewFunType(
                TypeExprs.NewPairType(new Variable("X"), new Variable("Y")),
                new Variable("X"), new Variable("Y")), null),
            (TypeExprs.NewFunType(
                    TypeExprs.NewPairType(new Variable("X"), new Variable("Y")),
                    new Variable("X"), new Variable("Y")),
                new Dictionary<Variable, BaseTerm>
                {
                    // Missing "X".
                    [new Variable("Y")] = Constant.NumberBound,
                }),
        ];
        // Note: mirrors the Go reference test, which (despite its name) expects
        // no error here: function-type checking builds its own variable context
        // from the domain variables.
        foreach ((BaseTerm tpe, Dictionary<Variable, BaseTerm>? vars) in tests)
        {
            Assert.NotNull(Sym.NewTypeHandle(vars, tpe));
        }
    }

    [Fact]
    public void SetExpressionNegative()
    {
        BaseTerm[] tests =
        [
            new ApplyFn(Sym.MapType, [AstSymName("/foo")]),
            new ApplyFn(Sym.MapType, [Constant.Number(2), AstSymName("/foo")]),
            new ApplyFn(Sym.StructType, [AstSymName("/foo")]),
            new ApplyFn(Sym.StructType, [Constant.Number(2), AstSymName("/foo")]),
        ];
        foreach (BaseTerm test in tests)
        {
            Assert.Throws<MangleException>(() => Sym.NewSetHandle(test));
        }
    }

    [Fact]
    public void RelTypeExprFromDecl()
    {
        BaseTerm relTypeExpr = TypeExprs.RelTypeExprFromDecl(new Decl(
            Atom.New("foo", new Variable("X"), new Variable("Y")),
            [],
            [
                new BoundDecl([Constant.StringBound, Constant.NumberBound]),
                new BoundDecl([Constant.NumberBound, Constant.StringBound]),
            ]));

        BaseTerm want = TypeExprs.NewUnionType(
            TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
            TypeExprs.NewRelType(Constant.NumberBound, Constant.StringBound));
        Assert.True(relTypeExpr.Equals(want), $"{relTypeExpr}.Equals({want})=false want true");
    }

    [Fact]
    public void RelTypeMethods()
    {
        (BaseTerm[] Alternatives, BaseTerm Want)[] tests =
        [
            (new BaseTerm[] { TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound) },
                TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound)),
            (new BaseTerm[]
                {
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound),
                },
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound))),
        ];
        foreach ((BaseTerm[] alternatives, BaseTerm want) in tests)
        {
            BaseTerm got = TypeExprs.RelTypeFromAlternatives(alternatives);
            Assert.True(got.Equals(want), $"RelTypeFromAlternatives={got} want {want}");

            IReadOnlyList<BaseTerm> alts = TypeExprs.RelTypeAlternatives(got);
            Assert.Equal(alternatives.Length, alts.Count);
            for (int i = 0; i < alternatives.Length; i++)
            {
                Assert.True(alternatives[i].Equals(alts[i]),
                    $"RelTypeAlternatives[ {i} ]={alts[i]} want {alternatives[i]}");
            }
        }
    }

    [Fact]
    public void SetConforms()
    {
        Constant foo = AstSymName("/foo");
        Constant bar = AstSymName("/bar");

        (BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (Constant.NameBound, Constant.AnyBound, true),
            (Constant.BotBound, Constant.AnyBound, true),
            (Constant.AnyBound, Constant.BotBound, false),
            (Constant.NameBound, Constant.NameBound, true),
            (foo, foo, true),
            (foo, Constant.NameBound, true),
            (AstSymName("/true"),
                TypeExprs.NewUnionType(AstSymName("/true"), AstSymName("/false")), true),
            (Constant.NameBound, foo, false),
            // Singleton conformance.
            (TypeExprs.NewSingletonType(foo), Constant.NameBound, true),
            (TypeExprs.NewSingletonType(Constant.TrueConstant), Constant.NameBound, true),
            (TypeExprs.NewSingletonType(Constant.Number(42)), Constant.NumberBound, true),
            (TypeExprs.NewSingletonType(Constant.String("hi")), Constant.StringBound, true),
            (TypeExprs.NewSingletonType(Constant.Number(42)), Constant.StringBound, false),
            (TypeExprs.NewUnionType(AstSymName("/true"), AstSymName("/false")),
                AstSymName("/true"), false),
            (TypeExprs.NewListType(Constant.BotBound), TypeExprs.NewListType(Constant.NumberBound), true),
            (TypeExprs.NewMapType(Constant.AnyBound, Constant.NumberBound),
                TypeExprs.NewMapType(Constant.StringBound, Constant.NumberBound), true),
            (TypeExprs.NewMapType(Constant.NumberBound, Constant.AnyBound),
                TypeExprs.NewMapType(Constant.StringBound, Constant.AnyBound), false),
            (TypeExprs.NewStructType(foo, Constant.AnyBound, bar, Constant.NumberBound),
                TypeExprs.NewStructType(foo, Constant.AnyBound), true),
            (TypeExprs.NewStructType(foo, Constant.AnyBound,
                    TypeExprs.NewOpt(bar, Constant.NumberBound)),
                TypeExprs.NewStructType(foo, Constant.AnyBound, bar, Constant.NumberBound), false),
            (TypeExprs.NewStructType(foo, Constant.AnyBound, bar, Constant.NumberBound),
                TypeExprs.NewStructType(foo, Constant.AnyBound,
                    TypeExprs.NewOpt(bar, Constant.NumberBound)), true),
            (TypeExprs.NewStructType(foo, Constant.AnyBound, bar, Constant.NumberBound),
                TypeExprs.NewStructType(), true),
            (TypeExprs.NewStructType(), TypeExprs.NewStructType(), true),
            (TypeExprs.NewStructType(),
                TypeExprs.NewStructType(TypeExprs.NewOpt(bar, Constant.NumberBound)), true),
            (TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound), true),
            (TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound), false),
            (TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewRelType(Constant.AnyBound, Constant.NumberBound), true),
            (TypeExprs.NewRelType(Constant.StringBound, TypeExprs.NewListType(Constant.BotBound)),
                TypeExprs.NewRelType(Constant.StringBound, TypeExprs.NewListType(Constant.StringBound)), true),
            (TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)), true),
            (TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)),
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)), true),
            (TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)),
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.AnyBound, Constant.StringBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)), false),
        ];
        foreach ((BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Assert.Equal(want, Sym.SetConforms(null, left, right));
        }
    }

    [Fact]
    public void TypeConforms()
    {
        var ctx = new Dictionary<Variable, BaseTerm>
        {
            [new Variable("X")] = TypeExprs.NewListType(Constant.NumberBound),
        };

        (Dictionary<Variable, BaseTerm> Ctx, BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            (ctx,
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.StringBound, Constant.NumberBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)),
                TypeExprs.NewUnionType(
                    TypeExprs.NewRelType(Constant.AnyBound, Constant.StringBound),
                    TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound)),
                false),
            (ctx,
                TypeExprs.NewFunType(Constant.NumberBound, new Variable("X")),
                TypeExprs.NewFunType(Constant.NumberBound, TypeExprs.NewListType(Constant.NumberBound)),
                true),
            (ctx,
                TypeExprs.NewFunType(Constant.NumberBound, TypeExprs.NewListType(Constant.NumberBound)),
                TypeExprs.NewFunType(Constant.NumberBound, new Variable("X")),
                true),
            (ctx,
                TypeExprs.NewFunType(new Variable("X"), Constant.AnyBound),
                TypeExprs.NewFunType(Constant.AnyBound, TypeExprs.NewListType(Constant.NumberBound)),
                true),
        ];
        foreach ((Dictionary<Variable, BaseTerm> c, BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Assert.Equal(want, Sym.TypeConforms(c, left, right));
        }
    }

    [Fact]
    public void Access()
    {
        BaseTerm tpe = TypeExprs.NewListType(Constant.AnyBound);
        Assert.True(TypeExprs.IsListTypeExpression(tpe), $"IsListTypeExpression({tpe})=false want true");

        BaseTerm arg = TypeExprs.ListTypeArg(tpe);
        Assert.True(arg.Equals(Constant.AnyBound), $"ListTypeArg({tpe})={arg} want {Constant.AnyBound}");

        tpe = TypeExprs.NewMapType(Constant.StringBound, Constant.NumberBound);
        Assert.True(TypeExprs.IsMapTypeExpression(tpe), $"IsMapTypeExpression({tpe})=false want true");

        (BaseTerm key, BaseTerm val) = TypeExprs.MapTypeArgs(tpe);
        Assert.True(key.Equals(Constant.StringBound));
        Assert.True(val.Equals(Constant.NumberBound));

        tpe = TypeExprs.NewStructType(AstSymName("/foo"), Constant.StringBound,
            TypeExprs.NewOpt(AstSymName("/bar"), Constant.NumberBound));
        Assert.True(TypeExprs.IsStructTypeExpression(tpe), $"IsStructTypeExpression({tpe})=false want true");

        IReadOnlyList<BaseTerm> requiredArgs = TypeExprs.StructTypeRequiredArgs(tpe);
        Assert.Equal(2, requiredArgs.Count);
        Assert.True(requiredArgs[0].Equals(AstSymName("/foo")));
        Assert.True(requiredArgs[1].Equals(Constant.StringBound));

        IReadOnlyList<BaseTerm> optArgs = TypeExprs.StructTypeOptionalArgs(tpe);
        Assert.Single(optArgs);
        Assert.True(optArgs[0].Equals(
            TypeExprs.NewOpt(AstSymName("/bar"), Constant.NumberBound)));

        BaseTerm fooTpe = TypeExprs.StructTypeField(tpe, AstSymName("/foo"));
        Assert.True(fooTpe.Equals(Constant.StringBound));

        BaseTerm barTpe = TypeExprs.StructTypeField(tpe, AstSymName("/bar"));
        Assert.True(barTpe.Equals(Constant.NumberBound));
    }

    [Fact]
    public void TaggedUnionWellformed()
    {
        ApplyFn tpe = TypeExprs.NewTaggedUnionType(AstSymName("/kind"),
            AstSymName("/move"),
            TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound,
                AstSymName("/y"), Constant.NumberBound),
            AstSymName("/quit"), TypeExprs.NewStructType(),
            AstSymName("/write"), TypeExprs.NewStructType(AstSymName("/content"), Constant.StringBound));
        Sym.WellformedType(null, tpe);
    }

    [Fact]
    public void TaggedUnionWellformedNegative()
    {
        (string Desc, BaseTerm Tpe)[] tests =
        [
            ("too few args", new ApplyFn(Sym.TaggedUnionType, [AstSymName("/kind")])),
            ("even number of args",
                new ApplyFn(Sym.TaggedUnionType, [AstSymName("/kind"), AstSymName("/a")])),
            ("tag field not a name",
                new ApplyFn(Sym.TaggedUnionType,
                    [Constant.Number(1), AstSymName("/a"), TypeExprs.NewStructType()])),
            ("variant tag not a name",
                new ApplyFn(Sym.TaggedUnionType,
                    [AstSymName("/kind"), Constant.Number(1), TypeExprs.NewStructType()])),
            ("variant type not a struct",
                new ApplyFn(Sym.TaggedUnionType,
                    [AstSymName("/kind"), AstSymName("/a"), Constant.NumberBound])),
            ("duplicate variant tags",
                TypeExprs.NewTaggedUnionType(AstSymName("/kind"),
                    AstSymName("/a"), TypeExprs.NewStructType(),
                    AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound))),
            ("tag field appears in variant struct",
                TypeExprs.NewTaggedUnionType(AstSymName("/kind"),
                    AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/kind"), Constant.StringBound))),
        ];
        foreach ((string desc, BaseTerm tpe) in tests)
        {
            Assert.Throws<MangleException>(() => Sym.WellformedType(null, tpe));
        }
    }

    [Fact]
    public void TaggedUnionHasType()
    {
        Constant kindName = AstSymName("/kind");
        Constant moveName = AstSymName("/move");
        Constant quitName = AstSymName("/quit");
        Constant xName = AstSymName("/x");
        Constant yName = AstSymName("/y");

        ApplyFn tpe = TypeExprs.NewTaggedUnionType(kindName,
            moveName, TypeExprs.NewStructType(xName, Constant.NumberBound, yName, Constant.NumberBound),
            quitName, TypeExprs.NewStructType());

        Sym.TypeHandle h = Sym.NewSetHandle(tpe);

        // Good: a "move" struct with tag field and variant fields.
        Constant moveStruct = Constant.Struct(new Dictionary<Constant, Constant>
        {
            [kindName] = moveName,
            [xName] = Constant.Number(10),
            [yName] = Constant.Number(20),
        });
        Assert.True(h.HasType(moveStruct), $"HasType({moveStruct}) for move struct = false, want true");

        // Good: a "quit" struct with just the tag field.
        Constant quitStruct = Constant.Struct(new Dictionary<Constant, Constant>
        {
            [kindName] = quitName,
        });
        Assert.True(h.HasType(quitStruct), $"HasType({quitStruct}) for quit struct = false, want true");

        // Bad: wrong tag value.
        Constant badTag = AstSymName("/unknown");
        Constant badStruct = Constant.Struct(new Dictionary<Constant, Constant>
        {
            [kindName] = badTag,
        });
        Assert.False(h.HasType(badStruct), $"HasType({badStruct}) for bad tag struct = true, want false");

        // Bad: plain number.
        Assert.False(h.HasType(Constant.Number(42)), "HasType(42) = true, want false");
    }

    [Fact]
    public void TaggedUnionSetConforms()
    {
        Constant kindName = AstSymName("/kind");

        ApplyFn tuFull = TypeExprs.NewTaggedUnionType(kindName,
            AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound),
            AstSymName("/b"), TypeExprs.NewStructType(AstSymName("/y"), Constant.StringBound));

        ApplyFn tuSub = TypeExprs.NewTaggedUnionType(kindName,
            AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound));

        ApplyFn expandedFull = TypeExprs.NewUnionType(
            TypeExprs.NewStructType(kindName, TypeExprs.NewSingletonType(AstSymName("/a")),
                AstSymName("/x"), Constant.NumberBound),
            TypeExprs.NewStructType(kindName, TypeExprs.NewSingletonType(AstSymName("/b")),
                AstSymName("/y"), Constant.StringBound));

        (string Desc, BaseTerm Left, BaseTerm Right, bool Want)[] tests =
        [
            ("tagged union conforms to itself", tuFull, tuFull, true),
            ("subset conforms to superset", tuSub, tuFull, true),
            ("superset does not conform to subset", tuFull, tuSub, false),
            ("tagged union conforms to equivalent union-of-structs", tuFull, expandedFull, true),
            ("equivalent union-of-structs conforms to tagged union", expandedFull, tuFull, true),
            ("tagged union conforms to /any", tuFull, Constant.AnyBound, true),
            ("inferred struct conforms to tagged union",
                TypeExprs.NewStructType(kindName, Constant.NameBound,
                    AstSymName("/x"), Constant.NumberBound),
                tuFull, true),
        ];
        foreach ((string desc, BaseTerm left, BaseTerm right, bool want) in tests)
        {
            Assert.Equal(want, Sym.SetConforms(null, left, right));
        }
    }

    [Fact]
    public void TaggedUnionExpand()
    {
        Constant kindName = AstSymName("/kind");
        ApplyFn tpe = TypeExprs.NewTaggedUnionType(kindName,
            AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound),
            AstSymName("/b"), TypeExprs.NewStructType(AstSymName("/y"), Constant.StringBound));

        ApplyFn expanded = TypeExprs.ExpandTaggedUnionType(tpe);
        ApplyFn want = TypeExprs.NewUnionType(
            TypeExprs.NewStructType(kindName, TypeExprs.NewSingletonType(AstSymName("/a")),
                AstSymName("/x"), Constant.NumberBound),
            TypeExprs.NewStructType(kindName, TypeExprs.NewSingletonType(AstSymName("/b")),
                AstSymName("/y"), Constant.StringBound));
        Assert.True(expanded.Equals(want), $"ExpandTaggedUnionType = {expanded}, want {want}");
    }

    [Fact]
    public void TaggedUnionStructTypeField()
    {
        Constant kindName = AstSymName("/kind");
        ApplyFn tpe = TypeExprs.NewTaggedUnionType(kindName,
            AstSymName("/a"), TypeExprs.NewStructType(AstSymName("/x"), Constant.NumberBound),
            AstSymName("/b"), TypeExprs.NewStructType(AstSymName("/x"), Constant.StringBound,
                AstSymName("/y"), Constant.NumberBound));

        // Tag field should project to union of singletons.
        BaseTerm tagTpe = TypeExprs.StructTypeField(tpe, kindName);
        BaseTerm wantTag = TypeExprs.NewUnionType(
            TypeExprs.NewSingletonType(AstSymName("/a")),
            TypeExprs.NewSingletonType(AstSymName("/b")));
        Assert.True(Sym.SetConforms(null, tagTpe, wantTag) && Sym.SetConforms(null, wantTag, tagTpe),
            $"StructTypeField(tag) = {tagTpe}, want {wantTag}");

        // Shared field /x should project to union of types from each variant.
        BaseTerm xTpe = TypeExprs.StructTypeField(tpe, AstSymName("/x"));
        BaseTerm wantX = TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound);
        Assert.True(Sym.SetConforms(null, xTpe, wantX) && Sym.SetConforms(null, wantX, xTpe),
            $"StructTypeField(/x) = {xTpe}, want {wantX}");
    }

    [Fact]
    public void UpperBound()
    {
        (BaseTerm[] Exprs, BaseTerm Want)[] tests =
        [
            ([Constant.NumberBound], Constant.NumberBound),
            ([Constant.NumberBound, Constant.StringBound],
                TypeExprs.NewUnionType(Constant.StringBound, Constant.NumberBound)),
            ([Constant.NumberBound,
                TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound)],
                TypeExprs.NewUnionType(Constant.StringBound, Constant.NumberBound)),
            ([Constant.AnyBound, Constant.StringBound], Constant.AnyBound),
            ([TypeExprs.NewListType(Constant.AnyBound), TypeExprs.NewListType(Constant.StringBound)],
                TypeExprs.NewListType(Constant.AnyBound)),
            ([TypeExprs.NewPairType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewPairType(Constant.AnyBound, Constant.NumberBound)],
                TypeExprs.NewPairType(Constant.AnyBound, Constant.NumberBound)),
            ([TypeExprs.NewTupleType(Constant.AnyBound, Constant.NumberBound, Constant.NameBound),
                TypeExprs.NewTupleType(Constant.StringBound, Constant.NumberBound, AstSymName("/foo"))],
                TypeExprs.NewTupleType(Constant.AnyBound, Constant.NumberBound, Constant.NameBound)),
            ([], Sym.EmptyType),
        ];
        foreach ((BaseTerm[] exprs, BaseTerm want) in tests)
        {
            BaseTerm got = Sym.UpperBound(null, exprs);
            Assert.True(got.Equals(want), $"UpperBound({string.Join(", ", exprs.Select(e => e.ToString()))})={got} want {want}");
        }
    }

    [Fact]
    public void LowerBound()
    {
        Constant foo = AstSymName("/foo");
        Constant fooBarBaz = AstSymName("/foo/bar/baz");
        Constant fooBarFoo = AstSymName("/foo/bar/foo");

        (BaseTerm[] Exprs, BaseTerm Want)[] tests =
        [
            ([], Constant.AnyBound),
            ([Constant.NumberBound], Constant.NumberBound),
            ([Constant.NumberBound, Constant.StringBound], TypeExprs.NewUnionType()),
            ([Constant.StringBound, Constant.NumberBound], TypeExprs.NewUnionType()),
            ([Constant.AnyBound, Constant.StringBound], Constant.StringBound),
            ([TypeExprs.NewPairType(Constant.StringBound, Constant.StringBound), Constant.StringBound],
                Sym.EmptyType),
            ([TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound), Constant.StringBound],
                Constant.StringBound),
            ([Constant.StringBound, TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound)],
                Constant.StringBound),
            ([TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound),
                TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound)],
                TypeExprs.NewUnionType(Constant.NumberBound, Constant.StringBound)),
            ([TypeExprs.NewUnionType(fooBarBaz, fooBarFoo), foo],
                TypeExprs.NewUnionType(fooBarBaz, fooBarFoo)),
            ([TypeExprs.NewUnionType(fooBarBaz, foo), fooBarBaz], fooBarBaz),
            ([TypeExprs.NewListType(Constant.AnyBound), TypeExprs.NewListType(Constant.StringBound)],
                TypeExprs.NewListType(Constant.StringBound)),
            ([TypeExprs.NewPairType(Constant.StringBound, Constant.NumberBound),
                TypeExprs.NewPairType(Constant.AnyBound, Constant.NumberBound)],
                TypeExprs.NewPairType(Constant.StringBound, Constant.NumberBound)),
            ([TypeExprs.NewTupleType(Constant.AnyBound, Constant.NumberBound, Constant.NameBound),
                TypeExprs.NewTupleType(Constant.StringBound, Constant.NumberBound, AstSymName("/foo"))],
                TypeExprs.NewTupleType(Constant.StringBound, Constant.NumberBound, AstSymName("/foo"))),
        ];
        foreach ((BaseTerm[] exprs, BaseTerm want) in tests)
        {
            BaseTerm got = Sym.LowerBound(null, exprs);
            Assert.True(Sym.SetConforms(null, got, want) && Sym.SetConforms(null, want, got),
                $"LowerBound({string.Join(", ", exprs.Select(e => e.ToString()))})={got} want {want}");
        }
    }

    // ---------------------------------------------------------------------
    // symbols/decldesugar_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void DesugarNoBound()
    {
        var decls = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("foo", 1)] = new Decl(
                Atom.New("foo", new Variable("X")),
                [],
                []),
        };

        Dictionary<PredicateSym, Decl> desugared = DeclDesugar.CheckAndDesugar(decls);
        Assert.True(desugared.TryGetValue(new PredicateSym("foo", 1), out Decl? got),
            $"no decl found: {desugared.Count} decls");

        Assert.NotNull(got);
        Assert.Single(got!.Bounds);
        Assert.Single(got.Bounds[0].Bounds);
        Assert.True(got.Bounds[0].Bounds[0].Equals(Constant.AnyBound));
    }

    [Fact]
    public void DesugarPropagate()
    {
        Constant fooPrefixType = AstSymName("/foo");
        var decls = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("foo", 1)] = new Decl(
                Atom.New("foo", new Variable("X")),
                [],
                [new BoundDecl([Constant.StringBound]), new BoundDecl([fooPrefixType])]),
            [new PredicateSym("bar", 1)] = new Decl(
                Atom.New("bar", new Variable("X")),
                [],
                [new BoundDecl([Constant.String("foo")])],
                new InclusionConstraint([], [[Atom.New("foo", new Variable("X"))]])),
            [new PredicateSym("baz", 2)] = new Decl(
                Atom.New("baz", new Variable("X"), new Variable("Y")),
                [],
                [new BoundDecl([Constant.String("foo"), Constant.String("bar")])],
                new InclusionConstraint([Atom.New("foo", new Variable("X"))], [[]])),
        };

        BaseTerm fooUnion = TypeExprs.NewUnionType(Constant.StringBound, fooPrefixType);

        (PredicateSym Sym, BaseTerm[][] Bounds, Atom[][] Alternatives)[] wants =
        [
            (new PredicateSym("foo", 1),
                [[Constant.StringBound], [fooPrefixType]],
                [[], []]),
            (new PredicateSym("bar", 1),
                [[fooUnion]],
                [[Atom.New("foo", new Variable("X"))]]),
            (new PredicateSym("baz", 2),
                [[fooUnion, fooUnion]],
                [[Atom.New("foo", new Variable("X")), Atom.New("bar", new Variable("Y"))]]),
        ];

        Dictionary<PredicateSym, Decl> desugared = DeclDesugar.CheckAndDesugar(decls);
        foreach ((PredicateSym sym, BaseTerm[][] wantBounds, Atom[][] wantAlternatives) in wants)
        {
            Assert.True(desugared.TryGetValue(sym, out Decl? decl), $"does not contain {sym}");
            Assert.NotNull(decl);
            Assert.Equal(wantBounds.Length, decl!.Bounds.Count);
            for (int i = 0; i < wantBounds.Length; i++)
            {
                Assert.Equal(wantBounds[i].Length, decl.Bounds[i].Bounds.Count);
                for (int j = 0; j < wantBounds[i].Length; j++)
                {
                    Assert.True(wantBounds[i][j].Equals(decl.Bounds[i].Bounds[j]),
                        $"[{sym}] bounds[{i}][{j}]: want {wantBounds[i][j]} got {decl.Bounds[i].Bounds[j]}");
                }
            }

            Assert.NotNull(decl.Constraints);
            Assert.NotNull(decl.Constraints!.Alternatives);
            Assert.Equal(wantAlternatives.Length, decl.Constraints.Alternatives!.Count);
            for (int i = 0; i < wantAlternatives.Length; i++)
            {
                Atom[] wantAlt = wantAlternatives[i].OrderBy(a => a.Hash()).ToArray();
                Atom[] gotAlt = decl.Constraints.Alternatives[i].OrderBy(a => a.Hash()).ToArray();
                Assert.Equal(wantAlt.Length, gotAlt.Length);
                for (int j = 0; j < wantAlt.Length; j++)
                {
                    Assert.True(wantAlt[j].Equals(gotAlt[j]),
                        $"[{sym}] constraints alt[{i}][{j}]: want {wantAlt[j]} got {gotAlt[j]}");
                }
            }
        }
    }

    [Fact]
    public void DesugarCyclic()
    {
        var decls = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("foo", 1)] = new Decl(
                Atom.New("foo", new Variable("X")),
                [],
                [new BoundDecl([Constant.String("bar")])]),
            [new PredicateSym("bar", 1)] = new Decl(
                Atom.New("bar", new Variable("X")),
                [],
                [new BoundDecl([Constant.String("foo")])]),
            [new PredicateSym("baz", 2)] = new Decl(
                Atom.New("baz", new Variable("X"), new Variable("Y")),
                [],
                [new BoundDecl([Constant.String("foo"), Constant.String("bar")])]),
        };

        MangleException ex = Assert.Throws<MangleException>(() => DeclDesugar.CheckAndDesugar(decls));
        Assert.Contains("foo->bar", ex.Message);
    }

    // ---------------------------------------------------------------------
    // symbols/nametrie_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void Trie()
    {
        (string[][] AllParts, string[] Query, int Want)[] tests =
        [
            ([], ["foo"], -1),
            ([["foo"]], ["foo"], -1),
            ([["foo"]], ["foo", "bar"], 0),
            ([["foo", "bar"]], ["foo", "bar"], -1),
            ([["foo", "bar"]], ["foo", "bar", "baz"], 1),
        ];

        foreach ((string[][] allParts, string[] query, int want) in tests)
        {
            NameTrie n = NameTrie.New();
            foreach (string[] parts in allParts)
            {
                n.Add(parts);
                Assert.True(n.Contains(parts),
                    $"Trie.Contains({string.Join("/", parts)})=false want true");
            }

            Assert.False(n.Contains(["absent"]), "Trie.Contains(absent)=true want false");
            int got = n.LongestPrefix(query);
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void PrefixTrie()
    {
        (NameTrie Trie, string Query, Constant Want)[] tests =
        [
            (NameTrie.New().Add(["foo"]).Add(["foo", "bar"]), "/foo", Constant.NameBound),
            (NameTrie.New().Add(["foo"]).Add(["foo", "bar"]), "/foo/bar", AstSymName("/foo")),
            (NameTrie.New().Add(["foo"]).Add(["foo", "bar"]), "/foo/baz", AstSymName("/foo")),
            (NameTrie.New().Add(["foo"]).Add(["foo", "bar"]), "", Constant.NameBound),
            (NameTrie.New().Add(["foo"]).Add(["foo", "bar"]), "/foo/bar/baz", AstSymName("/foo/bar")),
        ];
        foreach ((NameTrie trie, string query, Constant want) in tests)
        {
            Constant got = trie.PrefixName(query);
            Assert.True(got.Equals(want), $"prefixType(query=\"{query}\") = {got}, want {want}");
        }
    }

    [Fact]
    public void Collect()
    {
        NameTrie nameTrie = NameTrie.New();
        Constant someType = AstSymName("/something/something");
        nameTrie.Collect(new ApplyFn(Sym.List,
        [
            new ApplyFn(Sym.Pair, [Constant.StringBound, someType]),
        ]));
        Constant got = nameTrie.PrefixName("/something/something/foo");
        // The type of `/something/something/foo` is `/something/something`.
        Assert.True(someType.Equals(got), $"prefix: got {got} from trie, want {someType}");
    }
}
