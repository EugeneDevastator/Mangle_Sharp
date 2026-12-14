using System.Text;
using Mangle.Ast;
using Xunit;

namespace Mangle.Tests;

public class AstTests
{
    private static Constant Name(string s) => Constant.Name(s);

    private static readonly Constant FooName = Name("/foo");
    private static readonly Constant FooNameSame = Name("/foo");
    private static readonly Constant BarName = Name("/bar");
    private static readonly Constant BarString = Constant.String("bar");
    private static readonly Constant BazString = Constant.String("baz");
    private const long Num = -123;
    private static readonly Constant NumConstant = Constant.Number(Num);
    private const double FloatNum = 3.1415;
    private static readonly Constant FloatNumConstant = Constant.Float64(FloatNum);
    private static readonly Constant FooBarPair = Constant.Pair(FooName, BarString);
    private static readonly Constant BarFooPair = Constant.Pair(BarString, FooName);
    private static readonly Constant FooFooPair = Constant.Pair(FooName, FooName);
    private static readonly Constant FooBarList = Constant.List([FooName, BarString]);
    private static readonly Constant BarFooList = Constant.List([BarString, FooName]);
    private static readonly Constant FooFooList = Constant.List([FooName, FooName]);
    private static readonly Constant FooPair = Constant.Pair(FooName, Constant.ListNil);
    private static readonly Constant FooList = Constant.List([FooName]);
    private static readonly Constant FooBarMap = Constant.Map(new Dictionary<Constant, Constant> { [FooName] = BarString });
    private static readonly Constant FooBarStruct = Constant.Struct(new Dictionary<Constant, Constant> { [FooName] = BarString });
    private static readonly Constant MapExample = Constant.Map(new Dictionary<Constant, Constant>
    {
        [BarString] = FooName,
        [BazString] = BarName,
    });
    private static readonly Constant MapExampleSame = Constant.Map(new Dictionary<Constant, Constant>
    {
        [BazString] = BarName,
        [BarString] = FooNameSame,
    });
    private static readonly Constant MapExampleOther = Constant.Map(new Dictionary<Constant, Constant>
    {
        [BazString] = BarName,
    });
    private static readonly Constant StructExample = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [FooName] = FooName,
        [BarName] = NumConstant,
    });
    private static readonly Constant StructExampleSame = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [FooNameSame] = FooNameSame,
        [BarName] = NumConstant,
    });
    private static readonly Constant StructExampleOther = Constant.Struct(new Dictionary<Constant, Constant>
    {
        [BarName] = NumConstant,
    });

    [Fact]
    public void SelfEquals()
    {
        Term[] tests =
        [
            new Variable("X"),
            Name("/foo"),
            Constant.String("foo"),
            Constant.Number(-123),
            FloatNumConstant,
            FooBarPair,
            FooBarList,
            Atom.New("foo", new Variable("X")),
            new Eq(new Variable("X"), new Variable("Y")),
            new Ineq(new Variable("X"), new Variable("Y")),
            new ApplyFn(new FunctionSym("fn:list", -1), [Constant.Number(1), Name("/foo")]),
            MapExample,
            StructExample,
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
            (FooPair, FooList, false),
            (FooFooPair, FooFooList, false),
            (FooPair, FooName, false),
            (FooBarPair, FooBarMap, false),
            (FooBarStruct, FooBarMap, false),
            (FooBarList, FooBarStruct, false),
            (FooBarPair, FooBarPair, true),
            (FooBarPair, BarFooPair, false),
            (FooBarList, BarFooList, false),
            (FooBarList, FooBarList, true),
            (MapExample, MapExampleSame, true),
            (MapExample, MapExampleOther, false),
            (MapExample, Constant.MapNil, false),
            (Constant.MapNil, MapExample, false),
            (Constant.MapNil, Constant.MapNil, true),
            (StructExample, StructExampleSame, true),
            (StructExample, StructExampleOther, false),
            (StructExample, Constant.StructNil, false),
            (Constant.StructNil, StructExample, false),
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
            ([FooName], [], false),
            ([FooName, FooName], [FooName, FooName], true),
            ([FooName, FooName], [FooName], false),
            ([FooFooPair, FooFooList], [FooFooPair, FooFooList], true),
        ];
        foreach ((Constant[] left, Constant[] right, bool want) in tests)
        {
            Assert.Equal(want, Constant.EqualsConstants(left, right));
        }
    }

    [Fact]
    public void SortIndexInto()
    {
        Constant[] keys = [FooName, BarString, FooBarPair];
        int[] index = Constant.SortedIndices(keys);
        Assert.Equal([2, 1, 0], index);
    }

    [Fact]
    public void EqualsNegative()
    {
        (Term Left, Term Right)[] tests =
        [
            (FooBarPair, FooBarList),
            (FooBarPair, BarFooPair),
            (FooBarPair, FooFooPair),
            (FooBarList, FooBarPair),
            (FooBarList, BarFooList),
            (FooBarList, FooFooList),
            (FooBarList, Constant.ListNil),
            (FloatNumConstant, NumConstant),
            (Constant.ListNil, FooBarList),
            (new Variable("X"), new Variable("Y")),
            (Name("/foo"), Name("/bar")),
            (Name("/foo"), Constant.String("foo")),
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
            (FooName, AstHash.Fnv64("/foo")),
            (BarString, AstHash.Fnv64("bar")),
            (Constant.Number(Num), unchecked((ulong)Num)),
            (FloatNumConstant, unchecked((ulong)BitConverter.DoubleToInt64Bits(FloatNum))),
            (FooBarPair, unchecked((ulong)AstHash.FuzzyPairHash(FooName, BarString, ConstantType.PairShape))),
            (Constant.List([FooName]), unchecked((ulong)AstHash.FuzzyPairHash(FooName, Constant.ListNil, ConstantType.ListShape))),
            (Constant.MapCons(FooName, BarString, Constant.MapNil), unchecked((ulong)AstHash.FuzzyPairHash(FooBarPair, Constant.MapNil, ConstantType.MapShape))),
            (Constant.StructCons(FooName, BarString, Constant.StructNil), unchecked((ulong)AstHash.FuzzyPairHash(FooBarPair, Constant.StructNil, ConstantType.StructShape))),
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
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(b, ((Constant)a.Args[0]).Hash());
        foreach (byte x in b)
        {
            h *= 1099511628211UL;
            h ^= x;
        }
        Assert.Equal(h, a.Hash());
    }

    [Fact]
    public void StringRepresentations()
    {
        (string Name, Term Term, string Want)[] tests =
        [
            ("name constant", Name("/foo"), "/foo"),
            ("number constant", Constant.Number(52), "52"),
            ("float constant", Constant.Float64(52.34), "52.34"),
            ("pair constant", FooBarPair, "fn:pair(/foo, \"bar\")"),
            ("list constant", FooBarList, "[/foo, \"bar\"]"),
            ("variable", new Variable("X"), "X"),
            ("atom", Atom.New("bar", new Variable("X")), "bar(X)"),
            ("moreargs", Atom.New("bar", new Variable("X"), new Variable("Y"), Name("/foo")), "bar(X,Y,/foo)"),
            ("negated atom", NegAtom.New("bar", new Variable("X")), "!bar(X)"),
            ("equality", new Eq(Name("/bar"), new Variable("X")), "/bar = X"),
            ("equality 2", new Eq(new Variable("Y"), new Variable("X")), "Y = X"),
            ("inequality", new Ineq(new Variable("Y"), new Variable("X")), "Y != X"),
        ];
        foreach ((string name, Term term, string want) in tests)
        {
            Assert.Equal(want, term.ToString());
        }
    }

    [Fact]
    public void NameValidation()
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
        Assert.Equal("Lean down your ear upon the earth and listen.",
            Constant.String("Lean down your ear upon the earth and listen.").StringValue());
        Assert.Equal("hello world \" \\\\ \"", Constant.String("hello world \" \\\\ \"").StringValue());
    }

    [Fact]
    public void NumberConstant()
    {
        Assert.Equal(-42, Constant.Number(-42).NumberValue());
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
        Assert.Equal(elems.Length, c.ListValues().Count());
        Assert.True(Constant.EqualsConstants(c.ListValues().ToList(), elems));
    }

    [Fact]
    public void BasicData()
    {
        Subst[] substs =
        [
            new ConstSubstList([new ConstSubstPair(new Variable("X"), Name("/bar")), new ConstSubstPair(new Variable("Y"), Name("/baz"))]),
            new ConstSubstMap { [new Variable("X")] = Name("/bar"), [new Variable("Y")] = Name("/baz") },
        ];
        foreach (Subst subst in substs)
        {
            Assert.True(subst.Get(new Variable("X"))!.Equals(Name("/bar")));
            Assert.True(subst.Get(new Variable("Y"))!.Equals(Name("/baz")));
        }
    }

    [Fact]
    public void AddVars()
    {
        (Term Term, string[] Want)[] tests =
        [
            (new Variable("X"), ["X"]),
            (new Variable("_"), ["_"]),
            (Atom.New("foo", new Variable("X")), ["X"]),
            (new Eq(new Variable("Y"), new ApplyFn(new FunctionSym("fn:foo", 1), [new Variable("X")])), ["X", "Y"]),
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
        var clause = Clause.New(
            Atom.New("foo", new Variable("X")),
            [
                Atom.New("baz", new Variable("X"), new Variable("_")),
                Atom.New("bar", new Variable("_"), new Variable("X")),
            ]);
        Clause got = clause.ReplaceWildcards();
        var vars = new HashSet<Variable>();
        AstTerms.AddVarsFromClause(got, vars);
        Assert.DoesNotContain(new Variable("_"), vars);
        Assert.Equal(3, vars.Count);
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
            Decl decl = Decl.NewSynthetic(Atom.NewQuery(new PredicateSym(predicate, 1)));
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
        Decl MakeDecl(Atom atom, Atom[]? descr) => Decl.New(atom, descr, []);

        Assert.False(MakeDecl(Atom.New("foo.bar"), [Atom.New("private")]).Visible());
        Assert.True(MakeDecl(Atom.New("foo.bar"), [Atom.New("public")]).Visible());
        Assert.True(MakeDecl(Atom.New("foo.bar"), null).Visible());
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
        Assert.Equal(-1_000_000_000L, Constant.Time(-1_000_000_000L).TimeValue());
    }

    [Fact]
    public void TimeConstantEquality()
    {
        Constant t1 = Constant.Time(1705315800000000000);
        Constant t2 = Constant.Time(1705315800000000000);
        Constant t3 = Constant.Time(1705315801000000000);
        Assert.True(t1.Equals(t2));
        Assert.False(t1.Equals(t3));
        Assert.False(t1.Equals(Constant.Number(1705315800000000000)));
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
        Assert.False(d1.Equals(Constant.Number(3600000000000)));
        Assert.False(d1.Equals(Constant.Time(3600000000000)));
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
        Assert.Equal(Constant.Time(1705314600000000000).Hash(), Constant.Time(1705314600000000000).Hash());
        Assert.Equal(Constant.Duration(3600000000000).Hash(), Constant.Duration(3600000000000).Hash());
        Assert.NotEqual(Constant.Time(1705314600000000000).Hash(), Constant.Time(1705314601000000000).Hash());
        Assert.NotEqual(Constant.Duration(3600000000000).Hash(), Constant.Duration(7200000000000).Hash());
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("quote \" and ' and \\\\ and \n\t")]
    [InlineData("Ünïcödé ☃")]
    public void EscapeRoundTrip(string s)
    {
        Assert.Equal(s, Serde.Unescape(Serde.Escape(s, false), false));
    }

    [Fact]
    public void BytesEscapeRoundTrip()
    {
        byte[] bytes = [0, 1, 0x7f, 0x80, 0xff, (byte)'"', (byte)'\\'];
        Constant c = Constant.Bytes(bytes);
        Assert.Equal(bytes, c.BytesValue());
        Assert.Equal(c, Constant.Bytes(Encoding.Latin1.GetBytes(c.Symbol)));
        Assert.Equal(c.ToString(), Constant.Bytes(bytes).ToString());
    }
}
