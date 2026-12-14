using System.Text;
using Mangle.Ast;
using Xunit;

namespace Mangle.Tests;

/// <summary>
/// Port of the Go tests in ast/decl_test.go, ast/hash_test.go,
/// ast/renamevariables_test.go, ast/serde_test.go and
/// ast/temporal_string_test.go.
/// </summary>
public class AstExtrasTests
{
    private static readonly PredicateSym AstExtraPred = new("p", 2);

    private static readonly FunctionSym AstExtraFn = new("fn:max", 1);

    private static Constant AstExtraEmptyString => Constant.String("");

    private static Term AstExtraTemporalAtom(Atom atom, Variable start, TemporalBound end) =>
        new TemporalAtom(
            atom,
            Interval.New(TemporalBound.NewVariableBound(start), end));

    // ---------------------------------------------------------------------
    // ast/decl_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void NewSyntheticDecl()
    {
        (Atom Atom, Atom DeclaredAtom)[] tests =
        [
            (
                new Atom(
                    new PredicateSym("foo", 4),
                    [
                        new Variable("A"),
                        Constant.String("constant 1"),
                        Constant.String("constant 2"),
                        new Variable("B"),
                    ]),
                Atom.New("foo", new Variable("A"), new Variable("X0"), new Variable("X1"), new Variable("B"))),
            (
                new Atom(
                    new PredicateSym("foo", 3),
                    [
                        Constant.String("constant"),
                        new Variable("X0"),
                        Constant.String("constant"),
                    ]),
                Atom.New("foo", new Variable("X1"), new Variable("X0"), new Variable("X2"))),
            (
                Atom.NewQuery(new PredicateSym("foo", 3)),
                Atom.New("foo", new Variable("X0"), new Variable("X1"), new Variable("X2"))),
        ];
        foreach ((Atom atom, Atom declaredAtom) in tests)
        {
            Decl got = Decl.NewSynthetic(atom);
            Assert.True(got.DeclaredAtom.Equals(declaredAtom),
                $"NewSyntheticDecl({atom}).DeclaredAtom = {got.DeclaredAtom}, want {declaredAtom}");
        }
    }

    // ---------------------------------------------------------------------
    // ast/hash_test.go
    // ---------------------------------------------------------------------

    // Lists, maps and structs that differ in one value must not share a hash,
    // whether that value is nested deepest or not. Szudzik's pairing overflowed
    // 64 bits on nested pairs, so lists of seven or more items, and maps of
    // eight or more entries, all had the same hash.
    [Fact]
    public void LongCompoundsHashApart()
    {
        Constant label = Constant.Name("/label");
        for (int n = 1; n <= 12; n++)
        {
            foreach (int pos in new[] { 0, n - 1 })
            {
                var lists = new Dictionary<ulong, string>();
                var maps = new Dictionary<ulong, string>();
                var structs = new Dictionary<ulong, string>();
                for (long v = 0; v < 50; v++)
                {
                    var items = new Constant[n];
                    for (int i = 0; i < n; i++)
                    {
                        items[i] = Constant.Number(i + 1);
                    }

                    items[pos] = Constant.Number(v);
                    Constant list = Constant.List(items);
                    Constant m = Constant.MapNil;
                    Constant s = Constant.StructNil;
                    for (int i = 0; i < n; i++)
                    {
                        Constant key = Constant.Number(i);
                        m = Constant.MapCons(key, items[i], m);
                        s = Constant.StructCons(label, items[i], s);
                    }

                    foreach ((Dictionary<ulong, string> seen, Constant value) in
                        new[] { (lists, list), (maps, m), (structs, s) })
                    {
                        if (seen.TryGetValue(value.Hash(), out string? prev))
                        {
                            Assert.Fail($"{prev} and {value} have the same hash");
                        }

                        seen[value.Hash()] = value.ToString();
                    }
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // ast/renamevariables_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void RenameVariables()
    {
        // rename prefixes every variable with "R".
        static Variable Rename(Variable v) => new("R" + v.Symbol);

        var temporalAtom = new Atom(AstExtraPred, [new Variable("X"), new Variable("Y")]);
        var renamedTemporalAtom = new Atom(AstExtraPred, [new Variable("RX"), new Variable("RY")]);
        (string Name, Term In, Term Want)[] tests =
        [
            ("variable", new Variable("X"), new Variable("RX")),
            ("constant", AstExtraEmptyString, AstExtraEmptyString),
            (
                "atom",
                new Atom(AstExtraPred, [new Variable("X"), AstExtraEmptyString]),
                new Atom(AstExtraPred, [new Variable("RX"), AstExtraEmptyString])),
            (
                "neg atom",
                new NegAtom(temporalAtom),
                new NegAtom(renamedTemporalAtom)),
            (
                "equality",
                new Eq(new Variable("X"), AstExtraEmptyString),
                new Eq(new Variable("RX"), AstExtraEmptyString)),
            (
                "inequality",
                new Ineq(AstExtraEmptyString, new Variable("X")),
                new Ineq(AstExtraEmptyString, new Variable("RX"))),
            (
                "apply fn",
                new ApplyFn(AstExtraFn, [new Variable("X")]),
                new ApplyFn(AstExtraFn, [new Variable("RX")])),
            (
                "temporal atom",
                AstExtraTemporalAtom(
                    temporalAtom,
                    new Variable("S"),
                    TemporalBound.NewVariableBound(new Variable("E"))),
                AstExtraTemporalAtom(
                    renamedTemporalAtom,
                    new Variable("RS"),
                    TemporalBound.NewVariableBound(new Variable("RE")))),
            (
                "temporal literal",
                new TemporalLiteral(
                    new NegAtom(temporalAtom),
                    new TemporalOperator(
                        TemporalOperatorType.DiamondMinus,
                        Interval.New(
                            TemporalBound.NewVariableBound(new Variable("S")),
                            TemporalBound.NewVariableBound(new Variable("E")))),
                    Interval.New(
                        TemporalBound.NewVariableBound(new Variable("T")),
                        TemporalBound.PositiveInfinity())),
                new TemporalLiteral(
                    new NegAtom(renamedTemporalAtom),
                    new TemporalOperator(
                        TemporalOperatorType.DiamondMinus,
                        Interval.New(
                            TemporalBound.NewVariableBound(new Variable("RS")),
                            TemporalBound.NewVariableBound(new Variable("RE")))),
                    Interval.New(
                        TemporalBound.NewVariableBound(new Variable("RT")),
                        TemporalBound.PositiveInfinity()))),
        ];
        foreach ((string name, Term input, Term want) in tests)
        {
            Term got = AstTerms.RenameVariables(input, Rename);
            Assert.True(got.Equals(want),
                $"{name}: RenameVariables({input}) = {got}, want {want}");
        }
    }

    // A term without renamed variables is returned unchanged.
    [Fact]
    public void RenameVariablesKeepsTermWithoutRenamedVariables()
    {
        var atom = new Atom(new PredicateSym("p", 1), [new Variable("X"), AstExtraEmptyString]);
        Term same = AstTerms.RenameVariables(atom, v => v);
        Assert.True(same.Equals(atom), $"RenameVariables({atom}) = {same}, want {atom}");
        Assert.Same(atom, same);

        BaseTerm renamedBase = AstTerms.RenameVariablesBase(new Variable("X"), v => v);
        Assert.True(renamedBase.Equals(new Variable("X")), $"RenameVariablesBase(X) = {renamedBase}, want X");
    }

    // ReplaceWildcards is renaming: each wildcard becomes a fresh variable,
    // including one in a temporal interval bound.
    [Fact]
    public void ReplaceWildcardsTemporal()
    {
        var pred = new PredicateSym("p", 1);
        var used = new HashSet<Variable> { new Variable("X") };
        var ta = new TemporalAtom(
            new Atom(pred, [new Variable("X")]),
            Interval.New(
                TemporalBound.NewVariableBound(new Variable("_")),
                TemporalBound.PositiveInfinity()));
        var got = (TemporalAtom)AstTerms.ReplaceWildcards(used, ta);
        Variable start = got.Interval!.Value.Start.Variable;
        Assert.NotEqual("_", start.Symbol);
        Assert.NotEqual("X", start.Symbol);
        Assert.Contains(start, used);
    }

    // ---------------------------------------------------------------------
    // ast/serde_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void Roundtrip()
    {
        // Byte-string constants in this library store one byte per character
        // (Latin-1), while Go byte-strings hold raw UTF-8 bytes. This is the
        // Latin-1 form of the Go input "\U0001f624".
        string faceBytes = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("\U0001f624"));

        (string Name, string Str, bool Bytes, string Want)[] tests =
        [
            ("string constant", "h'e\"l\nl\to", false, """h\'e\"l\nl\to"""),
            ("bytestring constant", "h'e\"l\nl\to\\", true, """h\x27e\x22l\x0al\x09o\x5c"""),
            ("string constant unicode face with steam from nose",
                faceBytes, true, """\xf0\x9f\x98\xa4"""),
            ("string constant unicode face with steam from nose",
                "\U0001f624", false, """\u{01f624}"""),
            ("byte string non utf8 compatible", "\u0080\u0081", true, """\x80\x81"""),
        ];
        foreach ((string name, string str, bool bytes, string want) in tests)
        {
            string got = Serde.Escape(str, bytes);
            Assert.True(got == want, $"{name}: Escape({str}, {bytes}) = {got} want {want}");

            string unesc = Serde.Unescape(got, bytes);
            Assert.True(unesc == str, $"{name}: Unescape(Escape({str}), {bytes}) = {unesc} want {str}");
        }
    }

    [Fact]
    public void Bad()
    {
        (string Name, string Str, bool Bytes)[] tests =
        [
            ("invalid byte escape in string constant", @"hello \x80", false),
            ("invalid unicode escape in string constant", @"bogus \u{2affff}", false),
        ];
        foreach ((string name, string str, bool bytes) in tests)
        {
            Assert.Throws<MangleException>(() => Serde.Unescape(str, bytes));
        }
    }

    // Go's Escape rejects invalid UTF-8 input. The only invalid-Unicode value a
    // .NET string can carry is an unpaired UTF-16 surrogate.
    [Fact]
    public void EscapeInvalidUTF8()
    {
        const string invalidStr = "\ud800";
        Assert.Throws<MangleException>(() => Serde.Escape(invalidStr, false));
    }

    // ---------------------------------------------------------------------
    // ast/temporal_string_test.go
    // ---------------------------------------------------------------------

    [Fact]
    public void IntervalString_Point()
    {
        var v = new Variable("T");
        TemporalBound bound = TemporalBound.NewVariableBound(v);
        Interval interval = Interval.New(bound, bound);

        string got = interval.ToString();
        Assert.Equal("@[T]", got);
    }

    [Fact]
    public void TemporalAtomString_Point()
    {
        var v = new Variable("T");
        TemporalBound bound = TemporalBound.NewVariableBound(v);
        Interval interval = Interval.New(bound, bound);
        Atom atom = Atom.New("p", new Variable("X"));
        var ta = new TemporalAtom(atom, interval);

        string got = ta.ToString();
        Assert.Equal("p(X)@[T]", got);
    }
}
