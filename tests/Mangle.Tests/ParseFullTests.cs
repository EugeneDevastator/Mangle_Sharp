using Mangle.Ast;
using Mangle.Parse;
using Mangle.Symbols;
using Xunit;
using P = Mangle.Parse.Parser;
using Sym = Mangle.Symbols.Symbols;

namespace Mangle.Tests;

/// <summary>
/// Port of mangle_GO/parse/parse_test.go and mangle_GO/parse/temporal_test.go.
/// </summary>
public class ParseFullTests
{
    private static Constant ParseFullName(string s) => Constant.Name(s);

    private static ApplyFn ParseFullApply(string function, params BaseTerm[] args) =>
        new(new FunctionSym(function, -1), args);

    private static readonly Atom[] ParseFullEmptyDoc = [Atom.New("doc", Constant.String(""))];

    private static void ParseFullAssertTermEquals(Term want, Term got) =>
        Assert.True(want.Equals(got), $"want {want} got {got}");

    private static void ParseFullAssertDeclEquals(Decl want, Decl got)
    {
        Assert.True(want.DeclaredAtom.Equals(got.DeclaredAtom),
            $"atom: want {want.DeclaredAtom} got {got.DeclaredAtom}");
        Assert.Equal(want.Descr.Count, got.Descr.Count);
        for (int i = 0; i < want.Descr.Count; i++)
        {
            Assert.True(want.Descr[i].Equals(got.Descr[i]),
                $"descr[{i}]: want {want.Descr[i]} got {got.Descr[i]}");
        }
        Assert.Equal(want.Bounds.Count, got.Bounds.Count);
        for (int i = 0; i < want.Bounds.Count; i++)
        {
            Assert.Equal(want.Bounds[i].Bounds.Count, got.Bounds[i].Bounds.Count);
            for (int j = 0; j < want.Bounds[i].Bounds.Count; j++)
            {
                Assert.True(want.Bounds[i].Bounds[j].Equals(got.Bounds[i].Bounds[j]),
                    $"bound {i}/{j}: want {want.Bounds[i].Bounds[j]} got {got.Bounds[i].Bounds[j]}");
            }
        }
        Assert.Equal(want.Constraints is null, got.Constraints is null);
        if (want.Constraints is not null)
        {
            Assert.Equal(want.Constraints.Consequences.Count, got.Constraints!.Consequences.Count);
            for (int i = 0; i < want.Constraints.Consequences.Count; i++)
            {
                Assert.True(want.Constraints.Consequences[i].Equals(got.Constraints.Consequences[i]),
                    $"constraint[{i}]: want {want.Constraints.Consequences[i]} got {got.Constraints.Consequences[i]}");
            }
        }
    }

    private static void ParseFullAssertTransformEquals(Transform? want, Transform? got)
    {
        Assert.Equal(want is null, got is null);
        if (want is null)
        {
            return;
        }
        Assert.Equal(want.Statements.Count, got!.Statements.Count);
        for (int i = 0; i < want.Statements.Count; i++)
        {
            Assert.Equal(want.Statements[i].Var, got.Statements[i].Var);
            Assert.True(want.Statements[i].Fn.Equals(got.Statements[i].Fn),
                $"stmt[{i}] fn: want {want.Statements[i].Fn} got {got.Statements[i].Fn}");
        }
        ParseFullAssertTransformEquals(want.Next, got.Next);
    }

    private static void ParseFullAssertClauseEquals(Clause want, Clause got)
    {
        Assert.True(want.Head.Equals(got.Head), $"head: want {want.Head} got {got.Head}");
        Assert.Equal(want.HeadTime is null, got.HeadTime is null);
        if (want.HeadTime is { } wantTime)
        {
            Assert.True(wantTime.Equals(got.HeadTime!.Value),
                $"headTime: want {wantTime} got {got.HeadTime!.Value}");
        }
        Assert.Equal(want.Premises is null, got.Premises is null);
        if (want.Premises is not null)
        {
            Assert.NotNull(got.Premises);
            Assert.Equal(want.Premises.Count, got.Premises!.Count);
            for (int i = 0; i < want.Premises.Count; i++)
            {
                Assert.True(want.Premises[i].Equals(got.Premises[i]),
                    $"premise[{i}]: want {want.Premises[i]} got {got.Premises[i]}");
            }
        }
        ParseFullAssertTransformEquals(want.Transform, got.Transform);
    }

    private static TemporalBound ParseFullTimestampBound(int year, int month, int day, int hour = 0, int minute = 0) =>
        TemporalBound.FromTimestamp(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero));

    // ---------------------------------------------------------------------
    // parse_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void ParseDecl()
    {
        var inclConstraint = new InclusionConstraint(
        [
            Atom.New("bar", new Variable("X")),
            Atom.New("baz", new Variable("X")),
            Atom.New("bak", new Variable("X"), new Variable("Y")),
        ]);

        (string Name, string Source, Decl Want)[] tests =
        [
            ("one decl", "Decl foo(X,Y).",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), ParseFullEmptyDoc, [])),
            ("one decl one bound", "Decl foo(X,Y) bound [/string, fn:List(/string)].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), null,
                    [new BoundDecl([Constant.StringBound, TypeExprs.NewListType(Constant.StringBound)])])),
            ("one decl one bound fancy syntax", "Decl foo(X,Y) bound [/string, .List</string>].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), null,
                    [new BoundDecl([Constant.StringBound, new ApplyFn(new FunctionSym("fn:List", -1), [Constant.StringBound])])])),
            ("one decl two bounds w/ whitespace", "Decl foo(X,Y) bound[   /string, /string ]bound[/number, /number].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), ParseFullEmptyDoc,
                    [new BoundDecl([Constant.StringBound, Constant.StringBound]),
                     new BoundDecl([Constant.NumberBound, Constant.NumberBound])])),
            ("one decl one inclusion", "Decl foo(X,Y) inclusion[bar(X), baz(X), bak(X, Y)].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), ParseFullEmptyDoc, [], inclConstraint)),
            ("one decl one bound one inclusion",
                "Decl foo(X,Y) bound[/string, .Pair</string, /number>] inclusion[bar(X), baz(X), bak(X, Y)].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), ParseFullEmptyDoc,
                    [new BoundDecl([
                        Constant.StringBound,
                        new ApplyFn(new FunctionSym("fn:Pair", -1), [Constant.StringBound, Constant.NumberBound]),
                    ])],
                    inclConstraint)),
            ("one decl descr", "Decl foo(X,Y)\n descr[doc(\"a foo predicate\")].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")),
                    [Atom.New("doc", Constant.String("a foo predicate"))], [])),
            ("one decl descr multi", "Decl foo(X,Y)\n descr[\n   doc(\"a foo predicate\",\n       \"goes well with bar\"),\n   arg(X, \"ID of the foo\"),\n   arg(Y, \"parameter of the foo\")\n ].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")),
                    [
                        Atom.New("doc", Constant.String("a foo predicate"), Constant.String("goes well with bar")),
                        Atom.New("arg", new Variable("X"), Constant.String("ID of the foo")),
                        Atom.New("arg", new Variable("Y"), Constant.String("parameter of the foo")),
                    ], [])),
            ("one decl descr bound", "Decl foo(X,Y)\n descr[doc(\"a foo predicate\"), fundep([X], [Y])]\n bound[/string, /string].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")),
                    [
                        Atom.New("doc", Constant.String("a foo predicate")),
                        Atom.New("fundep",
                            new ApplyFn(Sym.List, [new Variable("X")]),
                            new ApplyFn(Sym.List, [new Variable("Y")])),
                    ],
                    [new BoundDecl([Constant.StringBound, Constant.StringBound])])),
            ("pair tuple struct map union singleton",
                "Decl foo(X,Y) bound [.Pair</string, .Struct<opt /a : /string, /b : .List<.Option</string>>>>, .Map</string, .Union</a, .Singleton</b>>> ].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), null,
                    [new BoundDecl([
                        ParseFullApply("fn:Pair",
                            Constant.StringBound,
                            ParseFullApply("fn:Struct",
                                ParseFullApply("fn:opt", ParseFullName("/a"), Constant.StringBound),
                                ParseFullName("/b"),
                                ParseFullApply("fn:List",
                                    ParseFullApply("fn:Option", Constant.StringBound)))),
                        ParseFullApply("fn:Map",
                            Constant.StringBound,
                            ParseFullApply("fn:Union",
                                ParseFullName("/a"),
                                ParseFullApply("fn:Singleton", ParseFullName("/b")))),
                    ])])),
            ("tagged union",
                "Decl foo(X) bound [.TaggedUnion</kind, /move : .Struct</x : /number, /y : /number>, /quit : .Struct<>>].",
                Decl.New(Atom.New("foo", new Variable("X")), null,
                    [new BoundDecl([
                        ParseFullApply("fn:TaggedUnion",
                            ParseFullName("/kind"),
                            ParseFullName("/move"),
                            ParseFullApply("fn:Struct",
                                ParseFullName("/x"), Constant.NumberBound,
                                ParseFullName("/y"), Constant.NumberBound),
                            ParseFullName("/quit"),
                            ParseFullApply("fn:Struct")),
                    ])])),
        ];

        foreach ((string name, string source, Decl want) in tests)
        {
            SourceUnit unit = P.Unit(source);
            Assert.Single(unit.Decls.Skip(1));
            Assert.True(want.DeclaredAtom.Equals(unit.Decls[1].DeclaredAtom), $"{name}: atom");
            ParseFullAssertDeclEquals(want, unit.Decls[1]);
        }
    }

    [Fact]
    public void ParsePackage()
    {
        (string Name, string Source, Decl Want)[] tests =
        [
            ("Regular package", "Package foo.bar!",
                Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))], [])),
            ("White space allowed after identifier", "Package foo.bar !",
                Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))], [])),
            ("Package with atoms", "Package foo [atom1(\"hello\"), atom2()]!",
                Decl.New(Atom.New("Package"),
                    [
                        Atom.New("name", Constant.String("foo")),
                        Atom.New("atom1", Constant.String("hello")),
                        Atom.New("atom2"),
                    ], [])),
        ];

        foreach ((string name, string source, Decl want) in tests)
        {
            SourceUnit unit = P.Unit(source);
            Assert.Single(unit.Decls);
            ParseFullAssertDeclEquals(want, unit.Decls[0]);
        }
    }

    [Fact]
    public void ParsePackageError()
    {
        string[] tests =
        [
            "Package foo..bar!",
            "Package foo#",
            "Package foo. ",
            "Package fOo!",
            "Package foo.!",
            "Package .foo!",
            "Package!",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.Unit(source));
        }
    }

    [Fact]
    public void ParseUnitDecls()
    {
        (string Name, string Source, Decl[] Want)[] tests =
        [
            ("Regular use", "Use foo.bar!",
                [
                    Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String(""))], []),
                    Decl.New(Atom.New("Use"), [Atom.New("name", Constant.String("foo.bar"))], []),
                ]),
            ("Regular use with package", "Package foo! Use bar!",
                [
                    Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String("foo"))], []),
                    Decl.New(Atom.New("Use"), [Atom.New("name", Constant.String("bar"))], []),
                ]),
            ("Use with atoms (trailing comma)", "Use foo.bar [atom1(\"hello\"), atom2(),]!",
                [
                    Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String(""))], []),
                    Decl.New(Atom.New("Use"),
                        [
                            Atom.New("name", Constant.String("foo.bar")),
                            Atom.New("atom1", Constant.String("hello")),
                            Atom.New("atom2"),
                        ], []),
                ]),
            ("One decl", "Decl pred().",
                [
                    Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String(""))], []),
                    Decl.New(Atom.New("pred"), null, []),
                ]),
            ("Multiple uses", "Use foo! Use bar!",
                [
                    Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String(""))], []),
                    Decl.New(Atom.New("Use"), [Atom.New("name", Constant.String("foo"))], []),
                    Decl.New(Atom.New("Use"), [Atom.New("name", Constant.String("bar"))], []),
                ]),
        ];

        foreach ((string name, string source, Decl[] want) in tests)
        {
            SourceUnit unit = P.Unit(source);
            Assert.Equal(want.Length, unit.Decls.Count);
            for (int i = 0; i < want.Length; i++)
            {
                Assert.True(want[i].DeclaredAtom.Equals(unit.Decls[i].DeclaredAtom), $"{name}: decl {i} atom");
                ParseFullAssertDeclEquals(want[i], unit.Decls[i]);
            }
        }
    }

    [Fact]
    public void ParseUnitPositive()
    {
        (string Name, string Source, Clause[]? Want)[] tests =
        [
            ("empty program 1", "", null),
            ("empty program 2", "  \n\n  ", null),
            ("one clause, no body.", "foo(X).",
                [Clause.New(Atom.New("foo", new Variable("X")), null)]),
            ("one clause, no body, wildcard.", "foo(_).",
                [Clause.New(Atom.New("foo", new Variable("_")), null)]),
            ("one clause, with body.", "foo(X) \u27F8 bar(X).",
                [Clause.New(Atom.New("foo", new Variable("X")), [Atom.New("bar", new Variable("X"))])]),
            ("one clause, with body, both contain '.', trailing comma", "foo.bar(X) \u27F8 bar.foo(X),.",
                [Clause.New(Atom.New("foo.bar", new Variable("X")), [Atom.New("bar.foo", new Variable("X"))])]),
            ("one clause, with body and one do-transform.", "foo(X) \u27F8 bar(X) |> do fn:party(), let Z = fn:foo(X).",
                [
                    new Clause(
                        Atom.New("foo", new Variable("X")),
                        null,
                        [Atom.New("bar", new Variable("X"))],
                        new Transform(
                        [
                            new TransformStmt(null, ParseFullApply("fn:party")),
                            new TransformStmt(new Variable("Z"), ParseFullApply("fn:foo", new Variable("X"))),
                        ])),
                ]),
            ("one clause, with body and one do-transform and let-transform.",
                "foo(X, ZZ) :- bar(X) |> do fn:party(), let Z = fn:foo(X) |> let ZZ = fn:mul(Z, 2).",
                [
                    new Clause(
                        Atom.New("foo", new Variable("X"), new Variable("ZZ")),
                        null,
                        [Atom.New("bar", new Variable("X"))],
                        new Transform(
                        [
                            new TransformStmt(null, ParseFullApply("fn:party")),
                            new TransformStmt(new Variable("Z"), ParseFullApply("fn:foo", new Variable("X"))),
                        ],
                        new Transform(
                        [
                            new TransformStmt(new Variable("ZZ"),
                                ParseFullApply("fn:mul", new Variable("Z"), Constant.Number(2))),
                        ]))),
                ]),
            ("one clause, with body and one let-transform.", "foo(X) :- bar(X) |> let Y = fn:plus(X, 1).",
                [
                    new Clause(
                        Atom.New("foo", new Variable("X")),
                        null,
                        [Atom.New("bar", new Variable("X"))],
                        new Transform(
                        [
                            new TransformStmt(new Variable("Y"),
                                ParseFullApply("fn:plus", new Variable("X"), Constant.Number(1))),
                        ])),
                ]),
            ("two clauses", "foo(X). foo(X). foo(X) :- bar(X).\nfoo(X) :- bar(X).\n",
                [
                    Clause.New(Atom.New("foo", new Variable("X")), null),
                    Clause.New(Atom.New("foo", new Variable("X")), null),
                    Clause.New(Atom.New("foo", new Variable("X")), [Atom.New("bar", new Variable("X"))]),
                    Clause.New(Atom.New("foo", new Variable("X")), [Atom.New("bar", new Variable("X"))]),
                ]),
            ("two clauses with comments",
                "foo(X). foo(X). foo(X) :- # Some comment about this\nbar(X).\n# Some comment about stuff\nfoo(X) :- bar(X).\n",
                [
                    Clause.New(Atom.New("foo", new Variable("X")), null),
                    Clause.New(Atom.New("foo", new Variable("X")), null),
                    Clause.New(Atom.New("foo", new Variable("X")), [Atom.New("bar", new Variable("X"))]),
                    Clause.New(Atom.New("foo", new Variable("X")), [Atom.New("bar", new Variable("X"))]),
                ]),
        ];

        foreach ((string name, string source, Clause[]? want) in tests)
        {
            SourceUnit unit = P.Unit(source);
            if (want is null)
            {
                Assert.Empty(unit.Clauses);
                continue;
            }
            Assert.Equal(want.Length, unit.Clauses.Count);
            for (int i = 0; i < want.Length; i++)
            {
                ParseFullAssertClauseEquals(want[i], unit.Clauses[i]);
            }
        }
    }

    [Fact]
    public void ParseUnitNegative()
    {
        string[] tests =
        [
            "a(B) :-",
            "fn:(n()).",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.Unit(source));
        }
    }

    [Fact]
    public void ParseClausePositive()
    {
        (string Name, string Source, Clause Want)[] tests =
        [
            ("bodiless clause 1", "foo(/bar.baz.Bak).",
                Clause.New(Atom.New("foo", ParseFullName("/bar.baz.Bak")), null)),
            ("bodiless clause 2; invalid but should parse ok.", "foo(X).",
                Clause.New(Atom.New("foo", new Variable("X")), null)),
            ("weird recursive clause", "foo(/bar-1logjam) :- foo(/bar-1logjam).",
                Clause.New(
                    Atom.New("foo", ParseFullName("/bar-1logjam")),
                    [Atom.New("foo", ParseFullName("/bar-1logjam"))])),
            ("weird clause with body", "foo(Xyz) :- Xyz = /foo, /foo != Xyz.",
                Clause.New(Atom.New("foo", new Variable("Xyz")),
                [
                    new Eq(new Variable("Xyz"), ParseFullName("/foo")),
                    new Ineq(ParseFullName("/foo"), new Variable("Xyz")),
                ])),
        ];

        foreach ((string name, string source, Clause want) in tests)
        {
            Clause got = P.ParseClause(source);
            Assert.True(want.Head.Equals(got.Head), $"{name}: head");
            ParseFullAssertClauseEquals(want, got);
        }
    }

    [Fact]
    public void ParseClauseNegative()
    {
        string[] tests =
        [
            "foo(/bar)",
            "_(/bar).",
            "X :- X = /foo, /foo != X.",
            "/foo :- foo(/bar).",
            "a(B) :-",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.ParseClause(source));
        }
    }

    [Fact]
    public void ParseLiteralOrFormulaPositive()
    {
        (string Name, string Source, Term Want)[] tests =
        [
            ("equality 1", "X=Y", new Eq(new Variable("X"), new Variable("Y"))),
            ("equality 2", "X=/foo", new Eq(new Variable("X"), ParseFullName("/foo"))),
            ("equality 3", "/foo =Y", new Eq(ParseFullName("/foo"), new Variable("Y"))),
            ("equality 4", "[/foo] =Y",
                new Eq(new ApplyFn(Sym.List, [ParseFullName("/foo")]), new Variable("Y"))),
            ("equality 4 fn", "fn:list(/foo) =Y",
                new Eq(new ApplyFn(new FunctionSym("fn:list", 1), [ParseFullName("/foo")]), new Variable("Y"))),
            ("inequality 1", "X!=Y", new Ineq(new Variable("X"), new Variable("Y"))),
            ("inequality 2", "X!=/foo", new Ineq(new Variable("X"), ParseFullName("/foo"))),
            ("inequality 3", "/foo!= Y", new Ineq(ParseFullName("/foo"), new Variable("Y"))),
            ("builtin :lt", "0 < 1", Atom.New(":lt", Constant.Number(0), Constant.Number(1))),
            ("builtin :le", "0 <= 1", Atom.New(":le", Constant.Number(0), Constant.Number(1))),
            ("builtin :gt", "1 > 0", Atom.New(":gt", Constant.Number(1), Constant.Number(0))),
            ("builtin :ge", "1 >= 0", Atom.New(":ge", Constant.Number(1), Constant.Number(0))),
            ("atom (trailing comma)", "foo(/bar,)", Atom.New("foo", ParseFullName("/bar"))),
            ("negated atom", "!foo(/bar)", new NegAtom(Atom.New("foo", ParseFullName("/bar")))),
        ];

        foreach ((string name, string source, Term want) in tests)
        {
            Term got = P.ParseLiteralOrFormula(source);
            ParseFullAssertTermEquals(want, got);
        }
    }

    [Fact]
    public void ParseLiteralOrFormulaNegative()
    {
        string[] tests =
        [
            "/bar",
            "X",
            "!X",
            "[]",
            "foo(X) = Y",
            "X = foo(Y)",
            "X =",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.ParseLiteralOrFormula(source));
        }
    }

    [Fact]
    public void ParseTermPositive()
    {
        (string Name, string Source, Term Want)[] tests =
        [
            ("constant", "/bar", ParseFullName("/bar")),
            ("constant 2", "/bar/baz", ParseFullName("/bar/baz")),
            ("number", "42", Constant.Number(42)),
            ("negative number", "-42", Constant.Number(-42)),
            ("number constant", "0000", Constant.Number(0)),
            ("float64 constant", "-100.123", Constant.Float64(-100.123)),
            ("variable", "X", new Variable("X")),
            ("atom", "foo(/bar)", Atom.New("foo", ParseFullName("/bar"))),
            ("atom whitespace", " foo( /bar  ,/baz  ,  /bak  )",
                Atom.New("foo", ParseFullName("/bar"), ParseFullName("/baz"), ParseFullName("/bak"))),
            ("atom number", "foo(100)", Atom.New("foo", Constant.Number(100))),
            ("atom float number", "foo(.123)", Atom.New("foo", Constant.Float64(.123))),
            ("constant skip whitespace", "  /bar", ParseFullName("/bar")),
            ("empty list", "[]", new ApplyFn(Sym.List, [])),
            ("empty list arg", "foo([])", Atom.New("foo", new ApplyFn(Sym.List, []))),
            ("empty list arg fn", "foo(fn:list())",
                Atom.New("foo", new ApplyFn(new FunctionSym("fn:list", 0), []))),
            ("singleton list", "[1]", new ApplyFn(Sym.List, [Constant.Number(1)])),
            ("singleton list (trailing comma)", "[1,]", new ApplyFn(Sym.List, [Constant.Number(1)])),
            ("singleton list arg fn'", "foo(fn:list(1))",
                Atom.New("foo", new ApplyFn(new FunctionSym("fn:list", 1), [Constant.Number(1)]))),
            ("list of length 2", "[1, /foo]",
                new ApplyFn(Sym.List, [Constant.Number(1), ParseFullName("/foo")])),
            ("list of length 2 arg fn'", "foo(fn:list(1,/bar))",
                Atom.New("foo", new ApplyFn(new FunctionSym("fn:list", 2),
                    [Constant.Number(1), ParseFullName("/bar")]))),
            ("list 2", "[[], [1, /foo]]",
                new ApplyFn(Sym.List,
                [
                    new ApplyFn(Sym.List, []),
                    new ApplyFn(Sym.List, [Constant.Number(1), ParseFullName("/foo")]),
                ])),
            ("empty map", "fn:map()", new ApplyFn(Sym.Map, [])),
            ("map", "[ 1 : 'one', 2 : 'two']",
                new ApplyFn(Sym.Map,
                [
                    Constant.Number(1), Constant.String("one"),
                    Constant.Number(2), Constant.String("two"),
                ])),
            ("map (trailing comma)", "[ 1 : 'one', 2 : 'two', ]",
                new ApplyFn(Sym.Map,
                [
                    Constant.Number(1), Constant.String("one"),
                    Constant.Number(2), Constant.String("two"),
                ])),
            ("bad map - caught in validation", "fn:map('foo')",
                new ApplyFn(Sym.Map, [Constant.String("foo")])),
            ("bad struct - caught in validation", "fn:struct('foo')",
                new ApplyFn(Sym.Struct, [Constant.String("foo")])),
            ("struct", "{}", new ApplyFn(Sym.Struct, [])),
            ("struct2", "{ /foo : 'bar', /bar : /baz, }",
                new ApplyFn(Sym.Struct,
                [
                    ParseFullName("/foo"), Constant.String("bar"),
                    ParseFullName("/bar"), ParseFullName("/baz"),
                ])),
        ];

        foreach ((string name, string source, Term want) in tests)
        {
            Term got = P.ParseTerm(source);
            ParseFullAssertTermEquals(want, got);
        }
    }

    [Fact]
    public void ParseTermNegative()
    {
        string[] tests =
        [
            "",
            "/",
            "/bar/",
            "//",
            "/\"",
            "/prefix/\"string\"",
            "!/bar",
            "!X",
            "x",
            "foo(/bar",
            "287326487236487264378264",
            ".e",
            "/catch/[22]",
            "[ /foo : ]",
            "[,]",
            "{,}",
            "{ /foo : }",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.ParseTerm(source));
        }
    }

    [Fact]
    public void Roundtrip()
    {
        Constant[] tests =
        [
            Constant.String("foo"),
            Constant.String("fo\"\\o"),
            Constant.String("\""),
        ];
        foreach (Constant c in tests)
        {
            BaseTerm parsed = P.ParseBaseTerm(c.ToString());
            Assert.True(c.Equals(parsed), $"BaseTerm({c}) = {parsed} want {c}");
        }
    }

    [Fact]
    public void PredicateNamePositive()
    {
        (string Name, string Source, string Want)[] tests =
        [
            ("empty", "", ""),
            ("single letter name", "x", "x"),
            ("simple name", "xYz", "xYz"),
            ("with parameters", "xYz(A,B,C)", "xYz"),
            ("when does it end?", "foo(/bar", "foo"),
        ];
        foreach ((string name, string source, string want) in tests)
        {
            Assert.Equal(want, P.PredicateName(source));
        }
    }

    [Fact]
    public void PredicateNameNegative()
    {
        string[] tests =
        [
            "/",
            "/bar/",
            "//",
            "/\"",
            "/prefix/\"string\"",
            "!/bar",
            "!X",
            "287326487236487264378264",
            "/catch/[22]",
        ];
        foreach (string source in tests)
        {
            string got;
            try
            {
                got = P.PredicateName(source);
            }
            catch (MangleException)
            {
                continue;
            }
            Assert.Equal("", got);
        }
    }

    [Fact]
    public void ParseNotAtom()
    {
        string[] tests =
        [
            "/foo",
            "42",
            "X",
            "[1, 2]",
            "[]",
            "[/a : /b]",
            "{ /a : /b }",
            "fn:list(1, 2)",
        ];
        foreach (string source in tests)
        {
            Assert.Throws<MangleException>(() => P.ParseAtom(source));
        }
    }

    // ---------------------------------------------------------------------
    // temporal_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void ParseTemporalFact()
    {
        (string Name, string Source, Atom WantHead, Interval? WantTime)[] tests =
        [
            ("simple fact without temporal annotation", "foo(/bar).",
                Atom.New("foo", ParseFullName("/bar")), null),
            ("fact with date interval", "foo(/bar)@[2024-01-15, 2024-06-30].",
                Atom.New("foo", ParseFullName("/bar")),
                Interval.New(ParseFullTimestampBound(2024, 1, 15), ParseFullTimestampBound(2024, 6, 30))),
            ("fact with datetime interval", "foo(/bar)@[2024-01-15T10:30:00, 2024-01-15T18:00:00].",
                Atom.New("foo", ParseFullName("/bar")),
                Interval.New(ParseFullTimestampBound(2024, 1, 15, 10, 30),
                    ParseFullTimestampBound(2024, 1, 15, 18, 0))),
            ("fact with point interval (single timestamp)", "login(/alice)@[2024-03-15].",
                Atom.New("login", ParseFullName("/alice")),
                Interval.New(ParseFullTimestampBound(2024, 3, 15), ParseFullTimestampBound(2024, 3, 15))),
            ("fact with unbounded start (negative infinity)", "admin(/bob)@[_, 2024-12-31].",
                Atom.New("admin", ParseFullName("/bob")),
                Interval.New(TemporalBound.NegativeInfinity(), ParseFullTimestampBound(2024, 12, 31))),
            ("fact with unbounded end (positive infinity)", "employed(/alice)@[2020-01-01, _].",
                Atom.New("employed", ParseFullName("/alice")),
                Interval.New(ParseFullTimestampBound(2020, 1, 1), TemporalBound.PositiveInfinity())),
            ("fact with variable bounds", "active(X)@[T1, T2].",
                Atom.New("active", new Variable("X")),
                Interval.New(TemporalBound.NewVariableBound(new Variable("T1")),
                    TemporalBound.NewVariableBound(new Variable("T2")))),
            ("fact with 'now' as end bound", "active(/alice)@[2024-01-01, now].",
                Atom.New("active", ParseFullName("/alice")),
                Interval.New(ParseFullTimestampBound(2024, 1, 1), TemporalBound.Now())),
            ("fact with 'now' as start and end", "event(/login)@[now].",
                Atom.New("event", ParseFullName("/login")),
                Interval.New(TemporalBound.Now(), TemporalBound.Now())),
        ];

        foreach ((string name, string source, Atom wantHead, Interval? wantTime) in tests)
        {
            Clause clause = P.ParseClause(source);
            Assert.True(wantHead.Equals(clause.Head), $"{name}: head");
            if (wantTime is null)
            {
                Assert.Null(clause.HeadTime);
            }
            else
            {
                Assert.NotNull(clause.HeadTime);
                Assert.True(wantTime.Value.Equals(clause.HeadTime!.Value),
                    $"{name}: headTime want {wantTime.Value} got {clause.HeadTime!.Value}");
            }
        }
    }

    [Fact]
    public void ParseTemporalRule()
    {
        (string Name, string Source, Atom WantHead, Interval? WantTime)[] tests =
        [
            ("rule without temporal annotation", "foo(X) :- bar(X).",
                Atom.New("foo", new Variable("X")), null),
            ("rule with temporal annotation on head", "active(X)@[T, T] :- login(X).",
                Atom.New("active", new Variable("X")),
                Interval.New(TemporalBound.NewVariableBound(new Variable("T")),
                    TemporalBound.NewVariableBound(new Variable("T")))),
        ];

        foreach ((string name, string source, Atom wantHead, Interval? wantTime) in tests)
        {
            Clause clause = P.ParseClause(source);
            Assert.True(wantHead.Equals(clause.Head), $"{name}: head");
            if (wantTime is null)
            {
                Assert.Null(clause.HeadTime);
            }
            else
            {
                Assert.NotNull(clause.HeadTime);
                Assert.True(wantTime.Value.Equals(clause.HeadTime!.Value),
                    $"{name}: headTime want {wantTime.Value} got {clause.HeadTime!.Value}");
            }
        }
    }

    [Fact]
    public void ParseTimestamp()
    {
        (string Name, string Input, DateTimeOffset? Want)[] tests =
        [
            ("date only", "2024-01-15", new DateTimeOffset(2024, 1, 15, 0, 0, 0, TimeSpan.Zero)),
            ("date and time without Z", "2024-01-15T10:30:00", new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero)),
            ("date and time with Z", "2024-01-15T10:30:00Z", new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero)),
            ("invalid format", "not-a-date", null),
        ];

        foreach ((string name, string input, DateTimeOffset? want) in tests)
        {
            if (want is null)
            {
                Assert.Throws<MangleException>(() => DurationParser.ParseTimestamp(input));
                continue;
            }
            DateTimeOffset got = DurationParser.ParseTimestamp(input);
            Assert.Equal(want.Value, got);
        }
    }

    [Fact]
    public void ParseDuration()
    {
        (string Name, string Input, long? WantNanos)[] tests =
        [
            ("days supported", "7d", 7L * 24 * 3600 * 1_000_000_000),
            ("hours", "24h", 24L * 3600 * 1_000_000_000),
            ("minutes", "30m", 30L * 60 * 1_000_000_000),
            ("seconds", "60s", 60L * 1_000_000_000),
            ("milliseconds", "500ms", 500L * 1_000_000),
            ("invalid suffix", "10x", null),
            ("too short", "s", null),
        ];

        foreach ((string name, string input, long? wantNanos) in tests)
        {
            if (wantNanos is null)
            {
                Assert.Throws<MangleException>(() => DurationParser.ParseWithDays(input));
                continue;
            }
            Assert.Equal(wantNanos.Value, DurationParser.ParseWithDays(input));
        }
    }

    [Fact]
    public void ParseTemporalOperator()
    {
        (string Name, string Source, TemporalOperatorType? WantOp)[] tests =
        [
            ("diamond minus with durations", "recently_active(X) :- <-[0s, 168h] active(X).",
                TemporalOperatorType.DiamondMinus),
            ("box minus with durations", "stable(X) :- [-[0s, 8760h] employed(X).",
                TemporalOperatorType.BoxMinus),
            ("diamond plus with durations", "upcoming(X) :- <+[0s, 168h] scheduled(X).",
                TemporalOperatorType.DiamondPlus),
            ("box plus with durations", "guaranteed(X) :- [+[0s, 720h] available(X).",
                TemporalOperatorType.BoxPlus),
            ("negative duration rejected", "bad(X) :- <-[-30m, 1h] foo(X).", null),
        ];

        foreach ((string name, string source, TemporalOperatorType? wantOp) in tests)
        {
            if (wantOp is null)
            {
                Assert.Throws<MangleException>(() => P.Unit(source));
                continue;
            }
            SourceUnit unit = P.Unit(source);
            Assert.Single(unit.Clauses);
            Clause clause = unit.Clauses[0];
            Assert.NotNull(clause.Premises);
            Assert.Single(clause.Premises!);
            TemporalLiteral tempLit = Assert.IsType<TemporalLiteral>(clause.Premises![0]);
            Assert.NotNull(tempLit.Operator);
            Assert.Equal(wantOp.Value, tempLit.Operator!.Value.Type);
        }
    }

    [Fact]
    public void TemporalFactBackwardCompatibility()
    {
        string[] tests =
        [
            "foo(/bar).",
            "foo(X) :- bar(X).",
            "reachable(X, Y) :- edge(X, Y). reachable(X, Z) :- edge(X, Y), reachable(Y, Z).",
            "active(X) :- registered(X), !deleted(X).",
            "count(N) :- item(X) |> do fn:group_by(), let N = fn:Count().",
            "adult(X) :- person(X, Age), Age >= 18.",
        ];

        foreach (string source in tests)
        {
            SourceUnit unit = P.Unit(source);
            Assert.NotEmpty(unit.Clauses);
        }
    }

    [Fact]
    public void ParseTemporalDecl()
    {
        (string Name, string Source, bool WantTemporal)[] tests =
        [
            ("simple temporal declaration", "Decl foo(X) temporal.", true),
            ("temporal declaration with bounds", "Decl event(X, Y) temporal bound [/name, /number].", true),
            ("temporal declaration with descr", "Decl activity(X) temporal descr [doc(\"A temporal predicate\")].", true),
            ("non-temporal declaration", "Decl bar(X, Y) bound [/string, /number].", false),
            ("temporal declaration with multiple bounds", "Decl status(X, Y, Z) temporal bound [/name, /string, /number].", true),
        ];

        foreach ((string name, string source, bool wantTemporal) in tests)
        {
            SourceUnit unit = P.Unit(source);
            Decl? decl = null;
            foreach (Decl d in unit.Decls)
            {
                if (d.DeclaredAtom.Predicate.Symbol != "Package")
                {
                    decl = d;
                    break;
                }
            }
            Assert.NotNull(decl);
            Assert.False(string.IsNullOrEmpty(decl!.DeclaredAtom.Predicate.Symbol), $"{name}: no user declarations");
            Assert.Equal(wantTemporal, decl.IsTemporal());
        }
    }
}
