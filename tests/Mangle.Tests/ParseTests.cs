using Mangle.Ast;
using Mangle.Parse;
using Mangle.Symbols;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class ParseTests
{
    private static Constant Name(string s) => Constant.Name(s);

    private static void AssertTermEquals(Term want, Term got)
    {
        Assert.True(want.Equals(got), $"want {want} got {got}");
    }

    private static void AssertDeclEquals(Decl want, Decl got)
    {
        Assert.True(want.DeclaredAtom.Equals(got.DeclaredAtom), $"atom: want {want.DeclaredAtom} got {got.DeclaredAtom}");
        Assert.Equal(want.Descr.Count, got.Descr.Count);
        for (int i = 0; i < want.Descr.Count; i++)
        {
            Assert.True(want.Descr[i].Equals(got.Descr[i]), $"descr[{i}]: want {want.Descr[i]} got {got.Descr[i]}");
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
                Assert.True(want.Constraints.Consequences[i].Equals(got.Constraints.Consequences[i]));
            }
        }
    }

    private static readonly Atom[] EmptyDoc = [Atom.New("doc", Constant.String(""))];

    [Fact]
    public void ParseDecls()
    {
        var incl = new InclusionConstraint(
        [
            Atom.New("bar", new Variable("X")),
            Atom.New("baz", new Variable("X")),
            Atom.New("bak", new Variable("X"), new Variable("Y")),
        ]);

        (string Name, string Source, Decl Want)[] tests =
        [
            ("one decl", "Decl foo(X,Y).",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), EmptyDoc, [])),
            ("one bound", "Decl foo(X,Y) bound [/string, fn:List(/string)].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), null,
                    [new BoundDecl([Constant.StringBound, TypeExprs.NewListType(Constant.StringBound)])])),
            ("fancy syntax", "Decl foo(X,Y) bound [/string, .List</string>].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), null,
                    [new BoundDecl([Constant.StringBound, new ApplyFn(new FunctionSym("fn:List", -1), [Constant.StringBound])])])),
            ("two bounds", "Decl foo(X,Y) bound[   /string, /string ]bound[/number, /number].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), EmptyDoc,
                    [new BoundDecl([Constant.StringBound, Constant.StringBound]), new BoundDecl([Constant.NumberBound, Constant.NumberBound])])),
            ("inclusion", "Decl foo(X,Y) inclusion[bar(X), baz(X), bak(X, Y)].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")), EmptyDoc, [], incl)),
            ("descr", "Decl foo(X,Y) descr[doc(\"a foo predicate\")].",
                Decl.New(Atom.New("foo", new Variable("X"), new Variable("Y")),
                    [Atom.New("doc", Constant.String("a foo predicate"))], [])),
            ("tagged union", "Decl foo(X) bound [.TaggedUnion</kind, /move : .Struct</x : /number, /y : /number>, /quit : .Struct<>>].",
                Decl.New(Atom.New("foo", new Variable("X")), null,
                    [new BoundDecl([
                        new ApplyFn(new FunctionSym("fn:TaggedUnion", -1),
                        [
                            Name("/kind"),
                            Name("/move"),
                            new ApplyFn(new FunctionSym("fn:Struct", -1), [Name("/x"), Constant.NumberBound, Name("/y"), Constant.NumberBound]),
                            Name("/quit"),
                            new ApplyFn(new FunctionSym("fn:Struct", -1), []),
                        ]),
                    ])])),
        ];

        foreach ((string name, string source, Decl want) in tests)
        {
            SourceUnit unit = P.Unit(source);
            Assert.Single(unit.Decls.Skip(1));
            AssertDeclEquals(want, unit.Decls[1]);
        }
    }

    [Fact]
    public void ParsePackage()
    {
        SourceUnit unit = P.Unit("Package foo.bar!");
        AssertDeclEquals(
            Decl.New(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))], []),
            unit.Decls[0]);

        unit = P.Unit("Package foo [atom1(\"hello\"), atom2()]!");
        Assert.Equal(3, unit.Decls[0].Descr.Count);
    }

    [Fact]
    public void ParsePackageErrors()
    {
        string[] bad =
        [
            "Package foo..bar!",
            "Package foo#",
            "Package foo. ",
            "Package fOo!",
            "Package foo.!",
            "Package .foo!",
            "Package!",
        ];
        foreach (string source in bad)
        {
            Assert.Throws<MangleException>(() => P.Unit(source));
        }
    }

    [Fact]
    public void ParseUse()
    {
        SourceUnit unit = P.Unit("Use foo.bar [atom1(\"hello\"), atom2(),]!");
        Assert.Equal(2, unit.Decls.Count);
        Assert.Equal("Package", unit.Decls[0].DeclaredAtom.Predicate.Symbol);
        Assert.Equal("Use", unit.Decls[1].DeclaredAtom.Predicate.Symbol);
        Assert.Equal(3, unit.Decls[1].Descr.Count);
    }

    [Fact]
    public void ParseClauses()
    {
        SourceUnit unit = P.Unit("foo(X). foo(X) :- bar(X).");
        Assert.Equal(2, unit.Clauses.Count);
        Assert.Null(unit.Clauses[0].Premises);
        AssertTermEquals(Atom.New("foo", new Variable("X")), unit.Clauses[0].Head);
        Assert.NotNull(unit.Clauses[1].Premises);
        Assert.Single(unit.Clauses[1].Premises!);
        AssertTermEquals(Atom.New("bar", new Variable("X")), unit.Clauses[1].Premises![0]);

        unit = P.Unit("foo.bar(X) ⟸ bar.foo(X),.");
        Assert.Single(unit.Clauses[0].Premises!);
    }

    [Fact]
    public void ParseTransforms()
    {
        SourceUnit unit = P.Unit("foo(X, ZZ) :- bar(X) |> do fn:party(), let Z = fn:foo(X) |> let ZZ = fn:mul(Z, 2).");
        Clause clause = unit.Clauses[0];
        Assert.NotNull(clause.Transform);
        Transform first = clause.Transform!;
        Assert.Equal(2, first.Statements.Count);
        Assert.Null(first.Statements[0].Var);
        Assert.Equal("fn:party", first.Statements[0].Fn.Function.Symbol);
        Assert.Equal(new Variable("Z"), first.Statements[1].Var!.Value);

        Assert.NotNull(first.Next);
        Transform second = first.Next!;
        Assert.Single(second.Statements);
        Assert.Equal(new Variable("ZZ"), second.Statements[0].Var!.Value);
        Assert.Equal("fn:mul", second.Statements[0].Fn.Function.Symbol);
        AssertTermEquals(Constant.Number(2), second.Statements[0].Fn.Args[1]);
    }

    [Fact]
    public void ParseLiteralOrFormula()
    {
        AssertTermEquals(new Eq(Name("/bar"), new Variable("X")), P.ParseLiteralOrFormula("/bar = X"));
        AssertTermEquals(new Ineq(new Variable("Y"), new Variable("X")), P.ParseLiteralOrFormula("Y != X"));
        AssertTermEquals(Atom.New(":lt", new Variable("X"), Constant.Number(2)), P.ParseLiteralOrFormula("X < 2"));
        AssertTermEquals(Atom.New(":le", new Variable("X"), Constant.Number(2)), P.ParseLiteralOrFormula("X <= 2"));
        AssertTermEquals(Atom.New(":gt", new Variable("X"), Constant.Number(2)), P.ParseLiteralOrFormula("X > 2"));
        AssertTermEquals(Atom.New(":ge", new Variable("X"), Constant.Number(2)), P.ParseLiteralOrFormula("X >= 2"));
        AssertTermEquals(new NegAtom(Atom.New("bar", new Variable("X"))), P.ParseLiteralOrFormula("!bar(X)"));
    }

    [Fact]
    public void ParseTerms()
    {
        AssertTermEquals(Constant.Name("/foo"), P.ParseTerm("/foo"));
        AssertTermEquals(Constant.Number(-123), P.ParseTerm("-123"));
        AssertTermEquals(Constant.Float64(3.25), P.ParseTerm("3.25"));
        AssertTermEquals(Constant.String("hi"), P.ParseTerm("\"hi\""));
        AssertTermEquals(new Variable("X"), P.ParseTerm("X"));
        AssertTermEquals(Atom.New("bar", new Variable("X"), Constant.Number(1)), P.ParseTerm("bar(X, 1)"));

        AssertTermEquals(
            new ApplyFn(new FunctionSym("fn:list", -1), [Constant.Number(1), Constant.Number(2)]),
            P.ParseTerm("[1, 2]"));
        AssertTermEquals(
            new ApplyFn(new FunctionSym("fn:map", -1), [Constant.String("a"), Constant.Number(1)]),
            P.ParseTerm("[\"a\" : 1]"));
        AssertTermEquals(
            new ApplyFn(new FunctionSym("fn:struct", -1), [Name("/a"), Constant.Number(1)]),
            P.ParseTerm("{/a : 1}"));
        AssertTermEquals(
            new ApplyFn(new FunctionSym("fn:Pair", -1), [Constant.StringBound, Constant.NumberBound]),
            P.ParseTerm(".Pair</string, /number>"));
    }

    [Fact]
    public void ParseTemporal()
    {
        SourceUnit unit = P.Unit("Decl link(X, Y) temporal bound [/name, /name].");
        Assert.True(unit.Decls[1].IsTemporal());

        unit = P.Unit("reachable(X, Y)@[2024-01-15T10:30:00Z] :- link(X, Y)@[T].");
        Clause clause = unit.Clauses[0];
        Assert.NotNull(clause.HeadTime);
        Assert.NotNull(clause.Premises);
        Assert.IsType<TemporalLiteral>(clause.Premises![0]);

        unit = P.Unit("reachable(X, Y) :- <-[0d, 7d] link(X, Y).");
        var literal = Assert.IsType<TemporalLiteral>(unit.Clauses[0].Premises![0]);
        Assert.Equal(TemporalOperatorType.DiamondMinus, literal.Operator!.Value.Type);
    }

    [Fact]
    public void PredicateName()
    {
        Assert.Equal("foo", P.PredicateName("foo(X)"));
        Assert.Equal("foo.bar", P.PredicateName("foo.bar"));
        Assert.Equal("", P.PredicateName("123"));
    }

    [Fact]
    public void ParseQuoteAndUnicode()
    {
        AssertTermEquals(Constant.String("Lean down your ear."), P.ParseTerm("\"Lean down your ear.\""));
        AssertTermEquals(Constant.String("Ünïcödé ☃"), P.ParseTerm("\"\\u{0000dc}n\\u{0000ef}c\\u{0000f6}d\\u{0000e9} \\u{002603}\""));
    }
}
