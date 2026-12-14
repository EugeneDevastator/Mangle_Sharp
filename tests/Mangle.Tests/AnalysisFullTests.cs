using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Parse;
using Mangle.Symbols;
using Mangle.UnionFind;
using Xunit;
using ARewrite = Mangle.Analysis.Rewrite;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

/// <summary>
/// Ports the Go analysis test suite (validation, declcheck, stratification,
/// rewriteclause, exprtyping, filter, delay handling, reducer modes, temporal,
/// issue 103, equality linking, varlist and rectify tests).
/// </summary>
public class AnalysisFullTests
{
    // ------------------------------------------------------------------
    // Shared helpers (all prefixed AnalysisFull to avoid collisions).
    // ------------------------------------------------------------------

    private static Clause AnalysisFullClause(string source) => P.ParseClause(source);

    private static Atom AnalysisFullAtom(string source) => P.ParseAtom(source);

    private static Term AnalysisFullFml(string source) => P.ParseLiteralOrFormula(source);

    private static Constant AnalysisFullName(string source) => Constant.Name(source);

    private static Decl AnalysisFullMakeDecl(
        Atom atom,
        IReadOnlyList<Atom>? descr = null,
        IReadOnlyList<BoundDecl>? bounds = null,
        InclusionConstraint? constraints = null) =>
        Decl.New(atom, descr, bounds ?? [], constraints);

    private static Decl AnalysisFullSyntheticDecl(Atom atom) => Decl.NewSynthetic(atom);

    private static Decl AnalysisFullSimpleDecl(Atom atom, params BaseTerm[] bounds) =>
        new(atom, [], [new BoundDecl(bounds)]);

    private static Dictionary<PredicateSym, Decl> AnalysisFullDesugar(params Decl[] decls) =>
        AnalysisFullDesugar((IEnumerable<Decl>)decls);

    private static Dictionary<PredicateSym, Decl> AnalysisFullDesugar(IEnumerable<Decl> decls)
    {
        var declMap = new Dictionary<PredicateSym, Decl>();
        foreach (Decl decl in decls)
        {
            declMap[decl.DeclaredAtom.Predicate] = decl;
        }
        return DeclDesugar.CheckAndDesugar(declMap);
    }

    private static Dictionary<PredicateSym, List<Clause>> AnalysisFullRulesMap(IEnumerable<Clause> clauses)
    {
        var result = new Dictionary<PredicateSym, List<Clause>>();
        foreach (Clause clause in clauses)
        {
            if (!result.TryGetValue(clause.Head.Predicate, out List<Clause>? list))
            {
                list = [];
                result[clause.Head.Predicate] = list;
            }
            list.Add(clause);
        }
        return result;
    }

    private static ProgramInfo AnalysisFullProgramInfo(IEnumerable<Clause> clauses, IEnumerable<Decl> decls)
    {
        var clauseList = clauses.ToList();
        return new ProgramInfo
        {
            EdbPredicates = [],
            IdbPredicates = clauseList.Select(c => c.Head.Predicate).ToHashSet(),
            InitialFacts = [],
            InitialFactTimes = [],
            Rules = clauseList,
            Decls = AnalysisFullDesugar(decls),
        };
    }

    private static BoundsAnalyzer AnalysisFullMakeBoundsAnalyzer(
        IEnumerable<Clause> clauses,
        IEnumerable<Decl> decls,
        NameTrie? nameTrie = null,
        IEnumerable<Atom>? initialFacts = null)
    {
        var clauseList = clauses.ToList();
        ProgramInfo info = AnalysisFullProgramInfo(clauseList, decls);
        return BoundsAnalyzer.New(
            info,
            nameTrie ?? NameTrie.New(),
            (initialFacts ?? []).ToList(),
            AnalysisFullRulesMap(clauseList));
    }

    private static void AnalysisFullAssertStrata(
        Dictionary<int, List<PredicateSym>> expected,
        (List<Nodeset> Strata, Dictionary<PredicateSym, int> PredToStratum) actual)
    {
        var got = new Dictionary<int, List<PredicateSym>>();
        foreach ((PredicateSym sym, int stratum) in actual.PredToStratum)
        {
            if (!got.TryGetValue(stratum, out List<PredicateSym>? list))
            {
                list = [];
                got[stratum] = list;
            }
            list.Add(sym);
        }
        foreach (List<PredicateSym> list in got.Values)
        {
            list.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
        }
        Assert.Equal(actual.Strata.Count, got.Count);
        Assert.Equal(expected.Keys.OrderBy(x => x), got.Keys.OrderBy(x => x));
        foreach (int key in expected.Keys)
        {
            Assert.Equal(
                expected[key].OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList(),
                got[key].OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList());
        }
    }

    private static (List<Nodeset> Strata, Dictionary<PredicateSym, int> PredToStratum) AnalysisFullStratify(ProgramInfo info) =>
        Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = info.EdbPredicates,
            IdbPredicates = info.IdbPredicates,
            Rules = info.Rules,
        });

    // ------------------------------------------------------------------
    // validation_test.go: file based test_cases/*.mg
    // ------------------------------------------------------------------

    public const string AnalysisFullTestCaseDeclStruct = """
        Decl o(O, P)
          bound[
            .Struct<opt /foo : /string>,
            .Struct<
                /inputs: .List<
                    .Struct<
                        /type: /string,
                        /repeated: .Union<.Singleton</true>, .Singleton</false>>
                    >
                >,
                /output_type: /string,
              >
          ].
        """;

    public const string AnalysisFullTestCaseDeclTaggedUnion = """
        # A tagged union with two variants: move and quit.
        Decl event(E)
          bound[
            .TaggedUnion</kind,
              /move : .Struct</x : /number, /y : /number>,
              /quit : .Struct<>
            >
          ].

        # A move event.
        event({/kind: /move, /x: 10, /y: 20}).

        # A quit event.
        event({/kind: /quit}).

        # Extracting the tag field from a tagged union.
        Decl event_kind(E, K)
          bound[
            .TaggedUnion</kind,
              /move : .Struct</x : /number, /y : /number>,
              /quit : .Struct<>
            >,
            /name
          ].
        event_kind(E, K) :- event(E), :match_field(E, /kind, K).
        """;

    public const string AnalysisFullTestCaseFilter = """
        foo() :- :filter(fn:list:contains([], 23)).
        """;

    public const string AnalysisFullTestCaseFun = """
        Decl f(R)
          descr [
            mode("+")
          ]
          bound [.Struct</g : .List</string>>].

        f(R) :-
          :match_field(R, /g, G),
          fn:list:len(G) > 0.
        """;

    public const string AnalysisFullTestCaseInfinite = """
        # The following is not a datalog program.
        # It uses function symbols and does not terminate.
        # We should still be able to type-check it, though.

        Decl p(N)
          bound [/number].

        p(0).
        p(X) :- p(Y), X = fn:plus(Y, 1).
        """;

    public const string AnalysisFullTestCaseNegArityMismatch = """
        p(1,2,3).

        # This should fail because we call p with 2 arguments but it has arity 3.
        q(X,Y) :- p(X,Y).
        """;

    public const string AnalysisFullTestCaseNegDuplicateDecl = """
        # Test case for issue #25 - duplicate declarations should cause an error

        Decl foo(X, Y, Z) descr [ extensional() ] bound [/x, /y, /z].

        # This should cause an error - duplicate declaration
        Decl foo(X, Y, Z) descr [ extensional() ].

        foo(1, 2, 3).
        """;

    public const string AnalysisFullTestCaseNegPlusArg = """
        p(X) :- Y = "A", X = fn:plus(1, Y).
        """;

    public const string AnalysisFullTestCaseNegPolymorphicMatch = """
        Decl o(Owner) bound[/number].

        foo(X) :- 
          o(O), 
          :match_pair(O, A, X), .
        """;

    public const string AnalysisFullTestCasePolymorphicFeasible = """
        Decl o(Owner) bound[/any].

        foo(X) :-
          o(O),
          #
          # {} | {} | {O: /any} |- O : /any
          #
          :match_pair(O, A, X),
          #
          # {?X1, ?X2} | {} | {O: Pair(?X1,?X2), A: X1, X: X2}
          #
          :string:contains(X, "foo")
          #
          # {?X1, ?X2} | {?X2 <: /string} | {... X : /string}
          #
        .
        """;

    public static TheoryData<string, string, bool> AnalysisFullTestCases => new()
    {
        { "decl_struct.mg", AnalysisFullTestCaseDeclStruct, false },
        { "decl_tagged_union.mg", AnalysisFullTestCaseDeclTaggedUnion, false },
        { "filter.mg", AnalysisFullTestCaseFilter, false },
        { "fun.mg", AnalysisFullTestCaseFun, false },
        { "infinite.mg", AnalysisFullTestCaseInfinite, false },
        { "neg_arity_mismatch.mg", AnalysisFullTestCaseNegArityMismatch, true },
        { "neg_duplicate_decl.mg", AnalysisFullTestCaseNegDuplicateDecl, true },
        { "neg_plusarg.mg", AnalysisFullTestCaseNegPlusArg, true },
        { "neg_polymorphic_match.mg", AnalysisFullTestCaseNegPolymorphicMatch, true },
        { "polymorphic_feasible.mg", AnalysisFullTestCasePolymorphicFeasible, false },
    };

    [Theory]
    [MemberData(nameof(AnalysisFullTestCases))]
    public void AnalysisFullTestCasesFromFiles(string name, string source, bool wantError)
    {
        Assert.NotEmpty(name);
        SourceUnit unit = P.Unit(source);
        if (wantError)
        {
            Assert.Throws<MangleException>(() =>
                Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
            return;
        }
        Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
    }

    // ------------------------------------------------------------------
    // validation_test.go: CheckRule
    // ------------------------------------------------------------------

    private static readonly string[] AnalysisFullCheckRulePositiveCases =
    [
        "foo(/bar).",
        "foo(X) :- bar(X).",
        "foo(X) :- bar(X), bar(_).",
        "foo(X) :- X = /bar .",
        "foo(X) :- X = Y, bar(Y).",
        "foo(X) :- X = Y, Y = /bar .",
        "foo(X) :- Z = 2, bar(X), X < Z.",
        "foo(X) :- X = fn:list:cons(fn:list:get([1], 1), []).",
        "foo([]).",
        "foo([23]).",
        "foo(fn:cons(1, [23])).",
        "foo({/foo: 37}).",
        "foo([37: /foo]).",
        "foo(X) :- X = [37].",
        "foo(X) :- Y = 2, X = [Y].",
        "foo(X) :- Y = 2 |> let X = [Y].",
        "foo(X) :- Y = 2, X = fn:list(Y).",
        "foo(X) :- X = {/foo: 37}.",
        "foo(X) :- X = [37: /foo].",
        "foo(X) :- bar(X), 0 < X.",
        "foo(Y) :- bar(X) |> let Y = fn:plus(X, X).",
        "foo(Y) :- bar(X) |> let Y = fn:list:get(X, 1).",
        "foo(Y) :- bar(X) |> do fn:group_by(X), let Y = fn:sum(X).",
        "c(R,S,T) :- bar(R), bar(S), bar(T), fn:plus(fn:mult(R, R), fn:mult(S,S)) = fn:mult(T,T).",
        "foo(X) :- bar(Y), bar(Z) |> do fn:group_by(Y), let X = fn:collect(Z).",
        "foo(A) :- bar(Y), bar(Z) |> do fn:group_by(Y), let X = fn:sum(Z), let A = fn:plus(X, 1).",
    ];

    [Fact]
    public void AnalysisFullCheckRulePositive()
    {
        foreach (string src in AnalysisFullCheckRulePositiveCases)
        {
            Clause clause = AnalysisFullClause(src);
            var known = new Dictionary<PredicateSym, Decl>
            {
                [new PredicateSym("bar", 1)] = AnalysisFullSyntheticDecl(AnalysisFullAtom("bar(X)")),
            };
            Analyzer analyzer = Analyzer.New(known, [], BoundsCheckingMode.ErrorForBoundsMismatch);
            analyzer.CheckRule(clause);
        }
    }

    [Fact]
    public void AnalysisFullCheckRuleBindsByDecl()
    {
        Decl d = AnalysisFullMakeDecl(
            AnalysisFullAtom("bar(Struct, FieldValue)"),
            [AnalysisFullAtom("mode('+', '+')"), AnalysisFullAtom("mode('+', '-')")],
            [new BoundDecl([Constant.AnyBound]), new BoundDecl([Constant.AnyBound])]);

        Analyzer analyzer = Analyzer.New([], [d], BoundsCheckingMode.ErrorForBoundsMismatch);
        // :match_field expects its first argument to be bound.
        analyzer.CheckRule(AnalysisFullClause("bar(S, F) :- :match_field(S, /random, F)."));
    }

    [Fact]
    public void AnalysisFullCheckRulePositiveExtraFun()
    {
        var known = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("bar", 1)] = AnalysisFullSyntheticDecl(AnalysisFullAtom("bar(X)")),
        };
        Analyzer analyzer = Analyzer.New(known, [], BoundsCheckingMode.ErrorForBoundsMismatch);
        analyzer.ExtraFunctions = new Dictionary<FunctionSym, BaseTerm>
        {
            [new FunctionSym("fn:ring_the_alarm", 0)] = Constant.AnyBound,
        };
        analyzer.CheckRule(AnalysisFullClause(
            "foo(Y) :- bar(X) |> let Y = fn:plus(X, X), let _ = fn:ring_the_alarm()."));
    }

    private static readonly string[] AnalysisFullCheckRuleNegativeCases =
    [
        "foo(X).",
        "foo(_) :- bar(_).",
        "foo(X, _) :- foo(2, 1).",
        "foo(X) :- bar(Y).",
        "foo(X) :- X != Y, bar(Y).",
        "foo(X) :- X = Y.",
        "foo(X) :- X < Y, foo(Y).",
        "foo(X) :- X = [Y].",
        "foo(X) :- X = fn:list(Y).",
        "foo(X) :- X = fn:list:get(1).",
        "foo(X) :- X = fn:list(fn:list:get(1)).",
        "foo(X) :- X = fn:list(_).",
        // Head variable neither defined by body nor transform.
        "foo(A) :- bar(X) |> let Y = fn:plus(X, X).",
        // Wildcard is like a variable neither defined by body nor transform.
        "foo(Y) :- bar(X) |> let Y = fn:plus(X, _).",
        // Transform variable not defined by body.
        "foo(Y) :- bar(X) |> do fn:group_by(A).",
        // Wildcard is like a variable not defined by body.
        "foo(Y) :- bar(X) |> do fn:group_by(_).",
        // Wildcard references do not make sense in a transform.
        "foo(Y) :- bar(X) |> let Y = fn:plus(X, X), let Z = fn:ring_the_alarm(_).",
        // A transform may not redefine a variable from body.
        "foo(X) :- bar(X) |> let X = fn:plus(X, X).",
        // Wrong arity
        "foo(Y) :- bar(X) |> let Y = fn:list:get(1).",
        // fn:collect() needs at least one argument.
        "foo(X) :- bar(Y) |> do fn:group_by(), let X = fn:collect().",
        // fn:collect_distinct() needs at least one argument.
        "foo(X) :- bar(Y) |> do fn:group_by(), let X = fn:collect_distinct().",
        // In a reducer, need to refer to variables from body.
        "foo(X) :- bar(Y), baz(Z) |> do fn:group_by(Y), let X = fn:collect(X).",
        // nonsensical uses of fn:struct and fn:map
        "foo(X) :- X = fn:struct(1).",
        "foo(X) :- X = fn:struct(1,2,3).",
        "foo(X) :- X = fn:map(1).",
        "foo(X) :- X = fn:map(1,2,3).",
        "foo(A) :- bar(Y), bar(Z) |> do fn:group_by(Y), let A = fn:plus(Z, 1).",
    ];

    [Fact]
    public void AnalysisFullCheckRuleNegative()
    {
        foreach (string src in AnalysisFullCheckRuleNegativeCases)
        {
            Clause clause = AnalysisFullClause(src);
            var known = new Dictionary<PredicateSym, Decl>
            {
                [new PredicateSym("bar", 1)] = AnalysisFullSyntheticDecl(AnalysisFullAtom("bar(X)")),
            };
            Analyzer analyzer = Analyzer.New(known, [], BoundsCheckingMode.ErrorForBoundsMismatch);
            Assert.Throws<MangleException>(() => analyzer.CheckRule(clause));
        }
    }

    [Fact]
    public void AnalysisFullCheckRuleWildcardHeadFact()
    {
        var known = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("bar", 1)] = AnalysisFullSyntheticDecl(AnalysisFullAtom("bar(X)")),
        };
        Analyzer analyzer = Analyzer.New(known, [], BoundsCheckingMode.ErrorForBoundsMismatch);
        Assert.Throws<MangleException>(() => analyzer.CheckRule(AnalysisFullClause("foo(_).")));
    }

    // ------------------------------------------------------------------
    // validation_test.go: AnalyzePositive / AnalyzeNegative
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullAnalyzePositive()
    {
        // 1. self-contained program with two clauses, no decls.
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
                AnalysisFullClause("foo(/bar)."),
                AnalysisFullClause("sna(X) :- foo(X)."),
            ]));
            Assert.True(new HashSet<PredicateSym> { new("sna", 1) }.SetEquals(info.IdbPredicates));
            Assert.True(new HashSet<PredicateSym> { new("foo", 1) }.SetEquals(info.EdbPredicates));
            Assert.Single(info.InitialFacts);
            Assert.True(info.InitialFacts[0].Equals(AnalysisFullAtom("foo(/bar)")));
            Assert.Single(info.InitialFactTimes);
            Assert.Null(info.InitialFactTimes[0]);
            Assert.Single(info.Rules);
            Assert.Equal(AnalysisFullClause("sna(X) :- foo(X).").ToString(), info.Rules[0].ToString());
            Assert.True(new HashSet<PredicateSym> { new("foo", 1), new("sna", 1) }.SetEquals(info.Decls.Keys));
        }

        // 2. overriding a synthetic decl is permitted.
        {
            Decl decl = AnalysisFullMakeDecl(AnalysisFullAtom("foo(X,Y)"));
            var known = new Dictionary<PredicateSym, Decl>
            {
                [new PredicateSym("foo", 2)] = AnalysisFullSyntheticDecl(AnalysisFullAtom("foo(X,Y)")),
            };
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([decl], []), known);
            Assert.Empty(info.IdbPredicates);
            Assert.Empty(info.EdbPredicates);
            Assert.True(new HashSet<PredicateSym> { new("foo", 2) }.SetEquals(info.Decls.Keys));
            Assert.False(info.Decls[new PredicateSym("foo", 2)].IsSynthetic());
        }

        // 3. foo.baz is private, but the referencing predicate has same prefix.
        {
            Decl privateDecl = AnalysisFullMakeDecl(AnalysisFullAtom("foo.baz(X)"), [AnalysisFullAtom("private()")]);
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([privateDecl], [
                AnalysisFullClause("foo.baz(1)."),
                AnalysisFullClause("foo.bar(X) :- foo.baz(X)."),
            ]));
            Assert.True(new HashSet<PredicateSym> { new("foo.bar", 1) }.SetEquals(info.IdbPredicates));
            Assert.True(new HashSet<PredicateSym> { new("foo.baz", 1) }.SetEquals(info.EdbPredicates));
            Assert.Single(info.InitialFacts);
            Assert.True(info.InitialFacts[0].Equals(AnalysisFullAtom("foo.baz(1)")));
            Assert.Single(info.Rules);
            Assert.Equal(
                AnalysisFullClause("foo.bar(X) :- foo.baz(X).").ToString(),
                info.Rules[0].ToString());
            Assert.True(new HashSet<PredicateSym> { new("foo.baz", 1), new("foo.bar", 1) }.SetEquals(info.Decls.Keys));
        }

        // 4. baz is private, but is referenced from the empty package.
        {
            Decl privateDecl = AnalysisFullMakeDecl(AnalysisFullAtom("baz(X)"), [AnalysisFullAtom("private()")]);
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([privateDecl], [
                AnalysisFullClause("baz(1)."),
                AnalysisFullClause("bar(X) :- baz(X)."),
            ]));
            Assert.True(new HashSet<PredicateSym> { new("bar", 1) }.SetEquals(info.IdbPredicates));
            Assert.True(new HashSet<PredicateSym> { new("baz", 1) }.SetEquals(info.EdbPredicates));
            Assert.Single(info.InitialFacts);
            Assert.True(info.InitialFacts[0].Equals(AnalysisFullAtom("baz(1)")));
            Assert.Single(info.Rules);
            Assert.True(new HashSet<PredicateSym> { new("baz", 1), new("bar", 1) }.SetEquals(info.Decls.Keys));
        }

        // 5. match.
        {
            Decl inputDecl = AnalysisFullMakeDecl(
                AnalysisFullAtom("input(X)"),
                null,
                [new BoundDecl([new ApplyFn(Symbols.Symbols.ListType, [Constant.NameBound])])]);
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([inputDecl], [
                AnalysisFullClause("starts_with_a(X) :- input(X), :match_cons(X, Y, Z), Y = /a ."),
            ]));
            Assert.True(new HashSet<PredicateSym> { new("starts_with_a", 1) }.SetEquals(info.IdbPredicates));
            Assert.True(new HashSet<PredicateSym> { new("input", 1) }.SetEquals(info.EdbPredicates));
            Assert.Empty(info.InitialFacts);
            Assert.Single(info.Rules);
            Assert.True(new HashSet<PredicateSym> { new("starts_with_a", 1), new("input", 1) }.SetEquals(info.Decls.Keys));
        }

        // 6. empty array is evaluated.
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
                AnalysisFullClause("a_list([])."),
            ]));
            Assert.Empty(info.IdbPredicates);
            Assert.True(new HashSet<PredicateSym> { new("a_list", 1) }.SetEquals(info.EdbPredicates));
            Assert.Single(info.InitialFacts);
            Assert.True(info.InitialFacts[0].Equals(
                new Atom(new PredicateSym("a_list", 1), [Constant.ListNil])));
            Assert.Single(info.InitialFactTimes);
            Assert.Null(info.InitialFactTimes[0]);
        }
    }

    [Fact]
    public void AnalysisFullAnalyzeNegative()
    {
        Decl fooDecl = AnalysisFullSyntheticDecl(AnalysisFullAtom("foo(X,Y)"));
        Decl fooThreeArgs = AnalysisFullSyntheticDecl(AnalysisFullAtom("foo(X, Y, Z)"));
        Decl privateDecl = AnalysisFullMakeDecl(AnalysisFullAtom("bar.pred(X)"), [AnalysisFullAtom("private()")]);
        Decl FooNonSynthetic = AnalysisFullMakeDecl(
            fooDecl.DeclaredAtom, null, fooDecl.Bounds, fooDecl.Constraints);

        var cases = new (string descr, Dictionary<PredicateSym, Decl>? known, List<Decl> decls, List<Clause> program)[]
        {
            ("foo not defined, referenced in premise", null, [],
                [AnalysisFullClause("sna(X) :- foo(X).")]),
            ("bar.pred is private", null, [privateDecl],
                [AnalysisFullClause("bar.pred(1)."), AnalysisFullClause("foo.pred(X) :- bar.pred(X).")]),
            ("foo defined with different arity", null, [],
                [AnalysisFullClause("foo(1)."), AnalysisFullClause("foo(1, 'a').")]),
            ("foo not defined, referenced in transform", null, [],
                [AnalysisFullClause("sna(X) :- sna(X) |> do fn:foo(X).")]),
            ("variable Y does not appear anywhere", null, [],
                [AnalysisFullClause("ok(/foo)."), AnalysisFullClause("sna(Y) :- ok(X) |> do fn:group_by(X), let X = fn:count().")]),
            ("cannot reference Y, not grouped", null, [],
                [AnalysisFullClause("ok(/foo, /bar)."), AnalysisFullClause("sna(X, Y, Z) :- ok(X, Y) |> do fn:group_by(X), let Z = fn:count().")]),
            ("cannot call reducer in let-transform", null, [],
                [AnalysisFullClause("ok(/foo, /bar)."), AnalysisFullClause("sna(X, Y, Z) :- ok(X, Y) |> let X = fn:sum(Y), let Z = fn:count().")]),
            ("arity mismatch with decl", null, [AnalysisFullSyntheticDecl(AnalysisFullAtom("foo(X,Y)"))],
                [AnalysisFullClause("foo(1).")]),
            ("arity mismatch with known predicate",
                new Dictionary<PredicateSym, Decl> { [new PredicateSym("foo", 2)] = fooDecl }, [],
                [AnalysisFullClause("foo(1).")]),
            ("synthetic cannot override non-synthetic",
                new Dictionary<PredicateSym, Decl> { [new PredicateSym("foo", 2)] = FooNonSynthetic },
                [fooDecl], []),
            ("arity mismatch between decl and known predicate",
                new Dictionary<PredicateSym, Decl> { [new PredicateSym("foo", 2)] = FooNonSynthetic },
                [fooThreeArgs], []),
            ("arity mismatch between decl and known predicate (3)",
                new Dictionary<PredicateSym, Decl> { [new PredicateSym("foo", 3)] = fooThreeArgs },
                [fooDecl], []),
        };

        foreach ((string descr, Dictionary<PredicateSym, Decl>? known, List<Decl> decls, List<Clause> program) in cases)
        {
            try
            {
                Analyzer.AnalyzeOneUnit(new SourceUnit(decls, program), known);
            }
            catch (MangleException)
            {
                continue;
            }
            catch (Exception e)
            {
                Assert.Fail($"{descr}: wrong exception type {e.GetType().Name}: {e.Message}");
            }
            Assert.Fail($"{descr}: expected MangleException but no exception was thrown");
        }

        // Duplicate declarations across different source units.
        Decl dup = AnalysisFullSyntheticDecl(AnalysisFullAtom("foo(X,Y)"));
        Assert.Throws<MangleException>(() => Analyzer.Analyze(
        [
            new SourceUnit([dup], []),
            new SourceUnit([dup], []),
        ], null));
    }

    [Fact]
    public void AnalysisFullAnalyzeUnknownBuiltinPredicate()
    {
        foreach (List<Clause> program in new[]
        {
            new List<Clause>
            {
                AnalysisFullClause("input([/foo])."),
                AnalysisFullClause("do_the_match(X, Y) :- input(X), :match(X, Y, Y)."),
            },
            new List<Clause>
            {
                AnalysisFullClause("input([/foo])."),
                AnalysisFullClause("do_the_match(X, Y) :- input(X), :match(X, Y, X)."),
            },
        })
        {
            Assert.Throws<MangleException>(() =>
                Analyzer.AnalyzeOneUnit(new SourceUnit([], program)));
        }
    }

    // ------------------------------------------------------------------
    // validation_test.go: BoundsAnalyzer
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullBoundsAnalyzerTests()
    {
        var cases = new List<(List<Clause> Clauses, List<Decl> Decls)>
        {
            ([AnalysisFullClause("foo(X) :- bar(X), X = 3.")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X, Y, Z) :- bar(X, Y), baz(Y, Z).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X, Y, Z)"), Constant.StringBound, Constant.NumberBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A, B)"), Constant.StringBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(E, F)"), Constant.NumberBound, Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X, X) :- bar(X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X, Y)"), Constant.NumberBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X)."), AnalysisFullClause("foo(X) :- baz(X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), TypeExprs.NewUnionType(Constant.StringBound, Constant.NumberBound)),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(A)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X)."), AnalysisFullClause("foo(X) :- baz(X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(A)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(1)."), AnalysisFullClause("foo(X) :- bar(X)."), AnalysisFullClause("bar(X) :- foo(X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(1)."), AnalysisFullClause("foo(['a'])."),
              AnalysisFullClause("foo(X) :- bar(X)."), AnalysisFullClause("bar(X) :- foo(X).")],
                [new Decl(AnalysisFullAtom("foo(X)"), [], [
                    new BoundDecl([Constant.NumberBound]),
                    new BoundDecl([TypeExprs.NewListType(Constant.StringBound)]),
                 ]),
                 new Decl(AnalysisFullAtom("bar(X)"), [], [
                    new BoundDecl([Constant.NumberBound]),
                    new BoundDecl([TypeExprs.NewListType(Constant.StringBound)]),
                 ])]),

            ([AnalysisFullClause("foo(X) :- bar(X), :match_prefix(X, /foo).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NameBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), AnalysisFullName("/foo"))]),

            ([AnalysisFullClause("foo(X) :- bar(Y), :match_entry(Y, 'a', X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(Y)"), TypeExprs.NewMapType(Constant.StringBound, Constant.NumberBound))]),

            ([AnalysisFullClause("foo(X) :- bar(Y), :match_field(Y, /value, X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(Y)"), TypeExprs.NewStructType(AnalysisFullName("/value"), Constant.NumberBound))]),

            ([AnalysisFullClause("foo(X) :- bar(Y), :list:member(X, Y).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(Y)"), TypeExprs.NewListType(Constant.NumberBound))]),

            ([AnalysisFullClause("foo(X) :- bar(X), :list:member(X, [/a, /b]).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NameBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.NameBound)]),

            ([AnalysisFullClause("""bar(T) :-	T = fn:string:concat("A", 123).""")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), Constant.StringBound)]),

            ([AnalysisFullClause("bar(T) :-	T = fn:list:get(['a'], 0).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), TypeExprs.NewOptionType(Constant.StringBound))]),

            ([AnalysisFullClause("bar(fn:pair('a', 0)).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), TypeExprs.NewPairType(Constant.StringBound, Constant.NumberBound))]),

            ([AnalysisFullClause("bar(fn:tuple('a', 0, /foo)).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), TypeExprs.NewTupleType(Constant.StringBound, Constant.NumberBound, Constant.NameBound))]),

            ([AnalysisFullClause("bar(X) :- X = fn:tuple('a', 0, /foo).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), TypeExprs.NewTupleType(Constant.StringBound, Constant.NumberBound, Constant.NameBound))]),

            ([AnalysisFullClause("bar(X) :- Z = { /foo: 'a' }, :match_field(Z, /foo, X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("bar(X) :- Z = { /foo: 'a' }, X = fn:struct:get(Z, /foo).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X), :match_prefix(X, /baz).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), AnalysisFullName("/baz")),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), TypeExprs.NewUnionType(AnalysisFullName("/bar"), AnalysisFullName("/baz")))]),

            ([AnalysisFullClause("foo(X) :- boo(X), !:match_prefix(X, /bazzz).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), AnalysisFullName("/bar")),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("boo(X)"), TypeExprs.NewUnionType(AnalysisFullName("/bar"), AnalysisFullName("/bazzz")))]),

            ([AnalysisFullClause("""foo(X) :- bar(X), :string:starts_with(X, "baz").""")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.StringBound)]),

            ([AnalysisFullClause("""foo(X) :- bar(X), :string:ends_with(X, "baz").""")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.StringBound)]),

            ([AnalysisFullClause("""foo(X) :- bar(X), :string:contains(X, "baz").""")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.StringBound)]),
        };

        foreach ((List<Clause> clauses, List<Decl> decls) in cases)
        {
            BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(clauses, decls);
            bc.BoundsCheck();
        }
    }

    [Fact]
    public void AnalysisFullBoundsAnalyzerNegative()
    {
        var cases = new List<(List<Clause> Clauses, List<Decl> Decls)>
        {
            ([AnalysisFullClause("foo(X, Y, Z) :- bar(X, Y), baz(Y, Z).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X, Y, Z)"), Constant.StringBound, Constant.StringBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A, B)"), Constant.StringBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(E, F)"), Constant.NumberBound, Constant.NumberBound)]),

            ([AnalysisFullClause("foo('hello').")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(Num)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X), X = 'hello'.")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X), :lt(X, 10).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), Constant.StringBound)]),

            ([AnalysisFullClause("foo(X, Y) :- bar(X, Y).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X, Y)"), Constant.StringBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A, B)"), Constant.AnyBound, Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X, Y) :- bar(X, Y), bar(X, Z), bar(Z, Y).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X, Y)"), Constant.StringBound, Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A, B)"), Constant.StringBound, Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X)."), AnalysisFullClause("foo(X) :- baz(X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A)"), Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(A)"), Constant.NumberBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X, Y), baz(['hello']).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NumberBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(A, B)"), Constant.StringBound, Constant.StringBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("baz(A)"), TypeExprs.NewListType(Constant.NumberBound))]),

            ([AnalysisFullClause("bar(X) :- Z = { /foo: 'a' }, :match_field(Z, /baz, X).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("bar(X) :- X = fn:struct:get({ /foo: 2 }, /foo).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("bar(X) :- X = fn:struct:get({ /foo: 2 }, /baz).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("bar(X) :- Z = { /foo: 2 }, :match_field(Z, /foo, X), X > 1.")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(S)"), Constant.StringBound)]),

            ([AnalysisFullClause("foo(X) :- bar(X), :match_prefix(X, /foo).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), Constant.NameBound),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), AnalysisFullName("/bar"))]),

            ([AnalysisFullClause("foo(X) :- bar(X), :match_prefix(X, /baz).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("foo(X)"), AnalysisFullName("/bar")),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("bar(X)"), TypeExprs.NewUnionType(AnalysisFullName("/bar"), AnalysisFullName("/baz")))]),

            ([AnalysisFullClause("bar(T) :-	T = fn:list:get(['a'], 0).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("bar(T)"), TypeExprs.NewOptionType(Constant.NumberBound))]),
        };

        foreach ((List<Clause> clauses, List<Decl> decls) in cases)
        {
            BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(clauses, decls);
            Assert.Throws<MangleException>(() => bc.BoundsCheck());
        }
    }

    [Fact]
    public void AnalysisFullCollectNames()
    {
        var extraPredicates = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("z", 1)] = AnalysisFullSimpleDecl(AnalysisFullAtom("z(X)"), AnalysisFullName("/foo/bar")),
        };

        // a(X) /foo, b(X) /foo, c(X) /foo/bar together with z /foo/bar.
        {
            Dictionary<PredicateSym, Decl> decls = AnalysisFullDesugar(
                AnalysisFullSimpleDecl(AnalysisFullAtom("a(X)"), AnalysisFullName("/foo")),
                AnalysisFullSimpleDecl(AnalysisFullAtom("b(X)"), AnalysisFullName("/foo")),
                AnalysisFullSimpleDecl(AnalysisFullAtom("c(X)"), AnalysisFullName("/foo/bar")));
            NameTrie got = BoundsAnalyzer.CollectNames(extraPredicates, decls);
            Assert.True(got.Contains(["foo"]));
            Assert.True(got.Contains(["foo", "bar"]));
            Assert.False(got.Contains(["foo", "baz"]));
        }

        // b(X) /foo/baz together with z /foo/bar.
        {
            Dictionary<PredicateSym, Decl> decls = AnalysisFullDesugar(
                AnalysisFullSimpleDecl(AnalysisFullAtom("b(X)"), AnalysisFullName("/foo/baz")));
            NameTrie got = BoundsAnalyzer.CollectNames(extraPredicates, decls);
            Assert.True(got.Contains(["foo", "bar"]));
            Assert.True(got.Contains(["foo", "baz"]));
            Assert.False(got.Contains(["foo"]));
        }
    }

    [Fact]
    public void AnalysisFullDeferred()
    {
        Clause clause = AnalysisFullClause("""
            missing_required(RequiredList, EnabledList, Witness) :-
            	:list:member(Witness, RequiredList),
            	!:list:member(Witness, EnabledList).
            """);
        Decl decl = AnalysisFullMakeDecl(
            AnalysisFullAtom("missing_required(EnabledList, RequiredList, Witness)"),
            [AnalysisFullAtom("mode('+', '+', '-')"), AnalysisFullAtom("deferred()")]);

        Analyzer.AnalyzeOneUnit(new SourceUnit([decl], [clause]));
    }

    [Fact]
    public void AnalysisFullBoundsAnalyzerWithNames()
    {
        NameTrie trie = NameTrie.New().Add(["foo"]);
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("a(X) :- b(X).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("a(X)"), AnalysisFullName("/foo")),
             AnalysisFullSimpleDecl(AnalysisFullAtom("b(X)"), AnalysisFullName("/foo"))],
            trie,
            [AnalysisFullAtom("b(/foo/bar)")]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullBoundsAnalyzerWithManyInitialFacts()
    {
        NameTrie trie = NameTrie.New().Add(["foo"]);
        var facts = new List<Atom>(100000);
        for (int i = 0; i < 100000; i++)
        {
            facts.Add(new Atom(
                new PredicateSym("b", 1),
                [Constant.Name("/foo/bar" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))]));
        }
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("a(X) :- b(X).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("a(X)"), AnalysisFullName("/foo")),
             AnalysisFullSimpleDecl(AnalysisFullAtom("b(X)"), AnalysisFullName("/foo"))],
            trie,
            facts);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullBoundsAnalyzerWithNamesNegative()
    {
        NameTrie trie = NameTrie.New().Add(["foo"]);
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("a(X) :- b(X).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("a(X)"), AnalysisFullName("/foo"))],
            trie);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullBoundOfArgTimeDuration()
    {
        NameTrie trie = NameTrie.New();
        Assert.Equal(Constant.TimeBound, Bounds.BoundOfArg(Constant.Time(123456789), null, trie));
        Assert.Equal(Constant.DurationBound, Bounds.BoundOfArg(Constant.Duration(1000), null, trie));
        Assert.Equal(Constant.Float64Bound, Bounds.BoundOfArg(Constant.Float64(3.14), null, trie));
    }

    [Fact]
    public void AnalysisFullAnalyzeTemporal()
    {
        SourceUnit unit = P.Unit("""
            Decl temp(Name) temporal bound [/name].
            Decl derived(Name, Time) bound [/name, /any].

            temp(/a)@[2024-01-01].
            derived(X, T) :- temp(X)@[T].
            """);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        Assert.Single(info.InitialFacts);
        Assert.Single(info.InitialFactTimes);
        Assert.NotNull(info.InitialFactTimes[0]);
        Assert.Single(info.Rules);
    }

    // ------------------------------------------------------------------
    // declcheck_test.go
    // ------------------------------------------------------------------

    private static Atom AnalysisFullDeclAtom() =>
        new(new PredicateSym("foobar", 3), [new Variable("Bar"), new Variable("Baz")]);

    private static Atom AnalysisFullDocAtomOne() => Atom.New("doc", Constant.String("a foo predicate"));

    private static Atom AnalysisFullArgAtomBar() =>
        Atom.New("arg", new Variable("Bar"), Constant.String("an arg docu for Bar"));

    private static Atom AnalysisFullArgAtomBaz() =>
        Atom.New("arg", new Variable("Baz"), Constant.String("an arg docu for Baz"));

    private static Decl AnalysisFullMustDecl(
        IReadOnlyList<Atom>? descrAtoms,
        IReadOnlyList<BoundDecl>? boundDecls,
        InclusionConstraint? constraint = null) =>
        Decl.New(AnalysisFullDeclAtom(), descrAtoms, boundDecls ?? [], constraint);

    private static List<MangleException> AnalysisFullCheckBoundDecl(BoundDecl boundDecl) =>
        DeclCheck.CheckDecl(AnalysisFullMustDecl(
            [AnalysisFullDocAtomOne(), AnalysisFullArgAtomBar(), AnalysisFullArgAtomBaz()],
            [boundDecl]));

    [Fact]
    public void AnalysisFullBoundsCheckingPositive()
    {
        var cases = new List<(string Name, BoundDecl BoundDecl)>
        {
            ("simple arguments", new BoundDecl([Constant.NameBound, Constant.NumberBound])),
            ("proper type expressions", new BoundDecl([
                new ApplyFn(Symbols.Symbols.ListType, [Constant.NumberBound]),
                new ApplyFn(Symbols.Symbols.PairType, [Constant.NumberBound, Constant.StringBound]),
            ])),
            ("union type expressions", new BoundDecl([
                new ApplyFn(Symbols.Symbols.UnionType, [Constant.NameBound, Constant.NumberBound]),
                new ApplyFn(Symbols.Symbols.UnionType, [Constant.NumberBound, Constant.StringBound]),
            ])),
        };
        foreach ((string name, BoundDecl boundDecl) in cases)
        {
            List<MangleException> errs = AnalysisFullCheckBoundDecl(boundDecl);
            Assert.True(errs.Count == 0, name + ": " + string.Join("; ", errs.Select(e => e.Message)));
        }
    }

    [Fact]
    public void AnalysisFullCheckDeclExternal()
    {
        var cases = new (string Desc, string Source, bool WantErr)[]
        {
            ("valid external decl", """
                Decl testExt(X, Y)
                  descr [
                      external(),
                      mode('+', '-'),
                    ]
                    bound [ /number, /string ]
                .
                """, false),
            ("external decl with no modes", """
                Decl testExt(X, Y)
                  descr [
                      external()
                    ]
                    bound [ /number, /string ]
                .
                """, true),
            ("external decl with two modes", """
                Decl testExt(X, Y)
                  descr [
                      external(),
                      mode('+', '-'),
                      mode('-', '+')
                    ]
                    bound [ /number, /string ]
                .
                """, true),
        };
        foreach ((string desc, string source, bool wantErr) in cases)
        {
            SourceUnit unit = P.Unit(source);
            Assert.Equal(2, unit.Decls.Count); // package decl + test decl
            Decl decl = unit.Decls[1];
            List<MangleException> errs = DeclCheck.CheckDecl(decl);
            Assert.True((errs.Count > 0) == wantErr, desc + ": " + string.Join("; ", errs.Select(e => e.Message)));
        }
    }

    [Fact]
    public void AnalysisFullBoundsCheckingNegative()
    {
        var cases = new List<(string Name, BoundDecl BoundDecl)>
        {
            ("not enough bounds", new BoundDecl([Constant.StringBound])),
            ("bad type expressions - too many args", new BoundDecl([
                new ApplyFn(Symbols.Symbols.ListType, [Constant.NumberBound, Constant.AnyBound]),
                Constant.AnyBound,
            ])),
            ("bad type expression - not enough args", new BoundDecl([
                Constant.AnyBound,
                new ApplyFn(Symbols.Symbols.PairType, [Constant.NumberBound]),
            ])),
            ("bad type expression - empty union", new BoundDecl([
                Constant.AnyBound,
                new ApplyFn(Symbols.Symbols.UnionType, []),
            ])),
            ("bad type expression - tuple with less than 3 args", new BoundDecl([
                Constant.AnyBound,
                new ApplyFn(Symbols.Symbols.TupleType, [Constant.NumberBound]),
            ])),
            ("predicate bound not allowed in structured type expression", new BoundDecl([
                new ApplyFn(Symbols.Symbols.ListType, [Constant.String("foo")]),
                new ApplyFn(Symbols.Symbols.PairType, [Constant.NumberBound, Constant.AnyBound]),
            ])),
        };
        foreach ((string name, BoundDecl boundDecl) in cases)
        {
            Assert.True(AnalysisFullCheckBoundDecl(boundDecl).Count > 0, name);
        }
    }

    [Fact]
    public void AnalysisFullDescrCheckingPositive()
    {
        var cases = new List<(string Name, List<Atom> DescrAtoms)>
        {
            ("one-arg doc atom", [AnalysisFullDocAtomOne(), AnalysisFullArgAtomBar(), AnalysisFullArgAtomBaz()]),
            ("two-args doc atoms", [
                Atom.New("doc", Constant.String("a foo predicate"), Constant.String("does a lot of work")),
                AnalysisFullArgAtomBar(),
                AnalysisFullArgAtomBaz(),
            ]),
        };
        foreach ((string name, List<Atom> descrAtoms) in cases)
        {
            List<MangleException> errs = DeclCheck.CheckDecl(AnalysisFullMustDecl(descrAtoms, null));
            Assert.True(errs.Count == 0, name + ": " + string.Join("; ", errs.Select(e => e.Message)));
        }
    }

    [Fact]
    public void AnalysisFullDescrCheckingNegative()
    {
        var cases = new List<(string Name, List<Atom> DescrAtoms)>
        {
            ("empty doc atom", [Atom.New("doc"), AnalysisFullArgAtomBar(), AnalysisFullArgAtomBaz()]),
            ("bad doc atom", [Atom.New("doc", Constant.Number(42)), AnalysisFullArgAtomBar(), AnalysisFullArgAtomBaz()]),
            ("missing argdoc", [AnalysisFullDocAtomOne(), AnalysisFullArgAtomBar()]),
            ("too many argdoc", [AnalysisFullDocAtomOne(), AnalysisFullArgAtomBar(), AnalysisFullArgAtomBaz(), AnalysisFullArgAtomBaz()]),
            ("wrong argdoc", [
                AnalysisFullDocAtomOne(),
                AnalysisFullArgAtomBar(),
                Atom.New("arg", new Variable("Wrong"), Constant.String("an arg docu for Wrong")),
            ]),
        };
        foreach ((string name, List<Atom> descrAtoms) in cases)
        {
            Assert.True(DeclCheck.CheckDecl(AnalysisFullMustDecl(descrAtoms, null)).Count > 0, name);
        }
    }

    // ------------------------------------------------------------------
    // stratification_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullStratificationPositive()
    {
        // Ignore built-in predicates.
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
                AnalysisFullClause("foo(X) :- :list:member(X, [/a])."),
            ]));
            AnalysisFullAssertStrata(
                new Dictionary<int, List<PredicateSym>> { [0] = [new("foo", 1)] },
                AnalysisFullStratify(info));
        }

        // Cycles are ok as long as they are positive.
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
                AnalysisFullClause("num(/one)."),
                AnalysisFullClause("num(/two)."),
                AnalysisFullClause("num(/three)."),
                AnalysisFullClause("succ(/one, /two)."),
                AnalysisFullClause("succ(/two, /three)."),
                AnalysisFullClause("odd(/one)."),
                AnalysisFullClause("odd(X) :- num(X), succ(Y,X), even(Y)."),
                AnalysisFullClause("even(X) :- num(X), succ(X,Y), odd(X)."),
                AnalysisFullClause("count(Z) :- odd(X) |> do fn:group_by(), let Z = fn:count()."),
            ]));
            AnalysisFullAssertStrata(
                new Dictionary<int, List<PredicateSym>>
                {
                    [0] = [new("even", 1), new("odd", 1)],
                    [1] = [new("count", 1)],
                },
                AnalysisFullStratify(info));
        }

        // The result is ordered by dependencies.
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
                AnalysisFullClause("num(/one)."),
                AnalysisFullClause("a(X) :- num(X), b(X)."),
                AnalysisFullClause("b(X) :- num(X), c(X)."),
                AnalysisFullClause("c(X) :- num(X), d(X), b(X)."),
                AnalysisFullClause("d(X) :- num(X)."),
            ]));
            AnalysisFullAssertStrata(
                new Dictionary<int, List<PredicateSym>>
                {
                    [0] = [new("d", 1)],
                    [1] = [new("b", 1), new("c", 1)],
                    [2] = [new("a", 1)],
                },
                AnalysisFullStratify(info));
        }
    }

    [Fact]
    public void AnalysisFullStratificationMultipleStrata()
    {
        ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], [
            AnalysisFullClause("node(/foo)."),
            AnalysisFullClause("node(/bar)."),
            AnalysisFullClause("edge(/foo, /bar)."),
            AnalysisFullClause("path(X,Y) :- edge(X,Y)."),
            AnalysisFullClause("path(X,Z) :- edge(X,Y), path(Y,Z)."),
            AnalysisFullClause("not_reachable(X, Y) :- node(X), node(Y), !path(X, Y)."),
            AnalysisFullClause("in_cycle_eq(X) :- node(X), path(X, Y), X = Y."),
            AnalysisFullClause("in_between(X, Y) :- node(X), node(Y), node(Z), path(X, Y), path(Y, Z), X != Y, Y != Z, X != Z."),
        ]));

        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = AnalysisFullStratify(info);
        Assert.Equal(4, strata.Count);

        Assert.True(predToStratum.TryGetValue(new PredicateSym("path", 2), out int path));
        Assert.True(predToStratum.TryGetValue(new PredicateSym("in_between", 2), out int inBetween));
        Assert.True(predToStratum.TryGetValue(new PredicateSym("in_cycle_eq", 1), out int inCycleEq));
        Assert.True(predToStratum.TryGetValue(new PredicateSym("not_reachable", 2), out int notReachable));

        Assert.True(path < inBetween);
        Assert.True(path < inCycleEq);
        Assert.True(path < notReachable);
    }

    [Fact]
    public void AnalysisFullStratificationNegative()
    {
        var programs = new List<List<Clause>>
        {
            new List<Clause>
            {
                AnalysisFullClause("bar(/baz)."),
                AnalysisFullClause("foo(X) :- !sna(X), bar(X)."),
                AnalysisFullClause("sna(X) :- !foo(X), bar(X)."),
            },
            new List<Clause>
            {
                AnalysisFullClause("yes(/yes)."),
                AnalysisFullClause("no(/no)."),
                AnalysisFullClause("yesorno(X) :- !yesorno(X), yes(X)."),
                AnalysisFullClause("yesorno(X) :- yesorno(X), no(X)."),
            },
            new List<Clause>
            {
                AnalysisFullClause("rec(/yes)."),
                AnalysisFullClause("rec(Z) :- rec(X) |> do fn:group_by(), let Z = fn:count()."),
            },
        };
        foreach (List<Clause> program in programs)
        {
            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit([], program));
            Assert.Throws<MangleException>(() => AnalysisFullStratify(info));
        }
    }

    // ------------------------------------------------------------------
    // rewriteclause_test.go
    // ------------------------------------------------------------------

    private static Clause AnalysisFullRewriteClause(
        Dictionary<PredicateSym, Decl>? decls,
        Clause clause) =>
        ARewrite.RewriteClause(decls ?? new Dictionary<PredicateSym, Decl>(), clause);

    [Fact]
    public void AnalysisFullRewriteClauseNop()
    {
        var clause = new Clause(AnalysisFullAtom("foo(X)"), null, [AnalysisFullAtom("bar(X)")]);
        Clause got = AnalysisFullRewriteClause(null, clause);
        Assert.Single(got.Premises!);
        Assert.True(got.Premises![0].Equals(clause.Premises![0]));
    }

    [Fact]
    public void AnalysisFullRewriteClauseNegative()
    {
        Decl d = AnalysisFullMakeDecl(
            AnalysisFullAtom("bar(Z)"),
            [AnalysisFullAtom("reflects(/bar)")],
            [new BoundDecl([AnalysisFullName("/bar")])]);
        var decls = new Dictionary<PredicateSym, Decl> { [new PredicateSym("bar", 1)] = d };
        Clause cl = AnalysisFullClause("foo(X) :- bar(X).");
        Clause got = AnalysisFullRewriteClause(decls, cl);
        Assert.Single(got.Premises!);
        Assert.True(got.Premises![0].Equals(cl.Premises![0]));
    }

    [Fact]
    public void AnalysisFullRewriteClauseInputMode()
    {
        Decl d = AnalysisFullMakeDecl(
            AnalysisFullAtom("bar(Z)"),
            [AnalysisFullAtom("reflects(/bar)"), AnalysisFullAtom("mode('+')")],
            [new BoundDecl([AnalysisFullName("/bar")])]);
        var decls = new Dictionary<PredicateSym, Decl> { [new PredicateSym("bar", 1)] = d };
        Clause clause = AnalysisFullClause("foo(X) :- bar(X).");
        Clause got = AnalysisFullRewriteClause(decls, clause);
        Atom want = AnalysisFullAtom(":match_prefix(X, /bar)");
        Assert.Single(got.Premises!);
        Assert.True(got.Premises![0].Equals(want));
    }

    [Fact]
    public void AnalysisFullRewriteClauseDefinedPreviously()
    {
        Decl scanDecl = AnalysisFullSyntheticDecl(AnalysisFullAtom("scan(X)"));
        Decl d = AnalysisFullMakeDecl(
            AnalysisFullAtom("bar(Z)"),
            [AnalysisFullAtom("reflects(/bar)")],
            [new BoundDecl([AnalysisFullName("/bar")])]);
        var decls = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("scan", 1)] = scanDecl,
            [new PredicateSym("bar", 1)] = d,
        };
        Clause clause = AnalysisFullClause("foo(X) :- scan(X), bar(X).");
        Clause got = AnalysisFullRewriteClause(decls, clause);
        Atom want = AnalysisFullAtom(":match_prefix(X, /bar)");
        Assert.Equal(2, got.Premises!.Count);
        Assert.True(got.Premises![1].Equals(want));
    }

    [Fact]
    public void AnalysisFullRewriteClauseDelayNegAtoms()
    {
        var clause = new Clause(
            AnalysisFullAtom("foo(X)"),
            null,
            [new NegAtom(AnalysisFullAtom("bar(X)")), AnalysisFullAtom("baz(Y, X)")]);
        Clause got = AnalysisFullRewriteClause(null, clause);
        Term[] wantPremises =
        [
            AnalysisFullAtom("baz(Y, X)"),
            new NegAtom(AnalysisFullAtom("bar(X)")),
        ];
        Assert.Equal(wantPremises.Length, got.Premises!.Count);
        for (int i = 0; i < wantPremises.Length; i++)
        {
            Assert.True(got.Premises![i].Equals(wantPremises[i]));
        }
    }

    [Fact]
    public void AnalysisFullRewriteClauseDelayNegAtomsNone()
    {
        var clause = new Clause(
            AnalysisFullAtom("foo(X)"),
            null,
            [
                new NegAtom(AnalysisFullAtom("bar(X)")),
                new NegAtom(AnalysisFullAtom("baz(X)")),
                AnalysisFullAtom("bak(Y, X)"),
            ]);
        Clause got = AnalysisFullRewriteClause(null, clause);
        Term[] wantPremises =
        [
            AnalysisFullAtom("bak(Y, X)"),
            new NegAtom(AnalysisFullAtom("bar(X)")),
            new NegAtom(AnalysisFullAtom("baz(X)")),
        ];
        Assert.Equal(wantPremises.Length, got.Premises!.Count);
        for (int i = 0; i < wantPremises.Length; i++)
        {
            Assert.True(got.Premises![i].Equals(wantPremises[i]));
        }
    }

    [Fact]
    public void AnalysisFullRewriteClauseDelayNegAtomsUnchanged()
    {
        var clause = new Clause(
            AnalysisFullAtom("foo(X)"),
            null,
            [
                AnalysisFullAtom("faz(X)"),
                new NegAtom(AnalysisFullAtom("bar(X)")),
                AnalysisFullAtom("baz(Y, X)"),
            ]);
        Clause got = AnalysisFullRewriteClause(null, clause);
        Assert.Equal(clause.Premises!.Count, got.Premises!.Count);
        for (int i = 0; i < clause.Premises.Count; i++)
        {
            Assert.True(got.Premises![i].Equals(clause.Premises[i]));
        }
    }

    // ------------------------------------------------------------------
    // exprtyping_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullExprTypingTransformPlusOnString()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X) |> let Y = fn:plus(X, 1).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X)"), Constant.StringBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTransformMinusOnString()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X) |> let Y = fn:minus(X, 1).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X)"), Constant.StringBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTransformMultOnName()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X) |> let Y = fn:mult(X, 2).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X)"), Constant.NameBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTransformSumOnStrings()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:sum(Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(X, Y)"), Constant.StringBound, Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.StringBound, Constant.StringBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTransformMaxOnStrings()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:max(Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(X, Y)"), Constant.StringBound, Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.StringBound, Constant.StringBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTypedReducers()
    {
        var cases = new (string Name, string Reducer, BaseTerm Elem, BaseTerm Result, bool WantErr)[]
        {
            ("sum of numbers is number", "fn:sum", Constant.NumberBound, Constant.NumberBound, false),
            ("sum of durations is rejected", "fn:sum", Constant.DurationBound, Constant.DurationBound, true),
            ("max of durations is rejected", "fn:max", Constant.DurationBound, Constant.DurationBound, true),
            ("max of times is rejected", "fn:max", Constant.TimeBound, Constant.TimeBound, true),
            ("duration:sum of durations is duration", "fn:duration:sum", Constant.DurationBound, Constant.DurationBound, false),
            ("duration:sum of numbers is rejected", "fn:duration:sum", Constant.NumberBound, Constant.NumberBound, true),
            ("duration:sum of times is rejected", "fn:duration:sum", Constant.TimeBound, Constant.TimeBound, true),
            ("duration:max of durations is duration", "fn:duration:max", Constant.DurationBound, Constant.DurationBound, false),
            ("duration:min of durations is duration", "fn:duration:min", Constant.DurationBound, Constant.DurationBound, false),
            ("duration:max of times is rejected", "fn:duration:max", Constant.TimeBound, Constant.TimeBound, true),
            ("time:max of times is time", "fn:time:max", Constant.TimeBound, Constant.TimeBound, false),
            ("time:min of times is time", "fn:time:min", Constant.TimeBound, Constant.TimeBound, false),
            ("time:max of durations is rejected", "fn:time:max", Constant.DurationBound, Constant.DurationBound, true),
        };
        foreach ((string name, string reducer, BaseTerm elem, BaseTerm result, bool wantErr) in cases)
        {
            BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
                [AnalysisFullClause($"result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = {reducer}(Z).")],
                [AnalysisFullSimpleDecl(AnalysisFullAtom("result(X, Y)"), Constant.StringBound, result),
                 AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.StringBound, elem)]);
            if (wantErr)
            {
                Assert.Throws<MangleException>(() => bc.BoundsCheck());
            }
            else
            {
                bc.BoundsCheck();
            }
        }
    }

    [Fact]
    public void AnalysisFullExprTypingTransformFloatDivReturnsNumberBound()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X, Z) |> let Y = fn:float:div(X, Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.Float64Bound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.Float64Bound, Constant.Float64Bound)]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullExprTypingTransformFloatPlusReturnsAnyBound()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X, Z) |> let Y = fn:float:plus(X, Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.StringBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.Float64Bound, Constant.Float64Bound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTransformFloatMultReturnsAnyBound()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X, Z) |> let Y = fn:float:mult(X, Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.StringBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.Float64Bound, Constant.Float64Bound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingFloatPlusInBody()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X, Z), Y = fn:float:plus(X, Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.Float64Bound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.Float64Bound, Constant.Float64Bound)]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullExprTypingFloatMultInBody()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X, Z), Y = fn:float:mult(X, Z).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.Float64Bound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.Float64Bound, Constant.Float64Bound)]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullExprTypingSqrtInBody()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X), Y = fn:sqrt(X).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.Float64Bound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X)"), Constant.Float64Bound)]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullExprTypingPlusOnStringInBody()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(Y) :- source(X), Y = fn:plus(X, 1).")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(Y)"), Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X)"), Constant.StringBound)]);
        Assert.Throws<MangleException>(() => bc.BoundsCheck());
    }

    [Fact]
    public void AnalysisFullExprTypingTypeCtxNotThreaded()
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause("result(X) :- source(P), :match_pair(P, X, Y), X < 10.")],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(X)"), Constant.NumberBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(P)"), TypeExprs.NewPairType(Constant.StringBound, Constant.NumberBound))]);
        // The Go test only requires that this does not crash.
        try
        {
            bc.BoundsCheck();
        }
        catch (MangleException)
        {
            // Ignored: the Go test discards the error.
        }
    }

    // ------------------------------------------------------------------
    // filter_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullFilterPremise()
    {
        var cases = new (string Name, string Src, bool WantErr)[]
        {
            ("boolean function", "result() :- :filter(fn:list:contains([1, 2], 3)).", false),
            ("empty list", "result() :- :filter(fn:list:contains([], 23)).", false),
            ("type error in argument", "result() :- :filter(fn:list:contains([1, 2], 'a')).", true),
            ("non-boolean function", "result() :- :filter(fn:string:concat('a', 'b')).", true),
        };
        foreach ((string name, string src, bool wantErr) in cases)
        {
            SourceUnit unit = P.Unit(src);
            if (wantErr)
            {
                Assert.Throws<MangleException>(() =>
                    Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
            }
            else
            {
                Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
            }
        }
    }

    [Fact]
    public void AnalysisFullFilterPremiseAnyTypedArgument()
    {
        SourceUnit unit = P.Unit("""
            Decl p(X)
              bound [/any].

            result() :- p(X), :filter(fn:list:contains([1, 2], X)).
            """);
        Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
    }

    // ------------------------------------------------------------------
    // ineq_delay_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullInequalityWithUnboundVariableIsDelayed()
    {
        Clause got = AnalysisFullRewriteClause(null, AnalysisFullClause("p(X) :- X != Y, e(X), f(Y)."));
        Clause want = AnalysisFullClause("p(X) :- e(X), f(Y), X != Y.");
        Assert.Equal(want.Premises!.Count, got.Premises!.Count);
        for (int i = 0; i < want.Premises.Count; i++)
        {
            Assert.True(got.Premises![i].Equals(want.Premises[i]));
        }
    }

    [Fact]
    public void AnalysisFullDelayedInequalitiesAndNegationsKeepOrder()
    {
        Clause got = AnalysisFullRewriteClause(null, AnalysisFullClause("p(X) :- !a(Y), X != Z, q(X), r(Y), s(Z)."));
        Clause want = AnalysisFullClause("p(X) :- q(X), r(Y), !a(Y), s(Z), X != Z.");
        Assert.Equal(want.Premises!.Count, got.Premises!.Count);
        for (int i = 0; i < want.Premises.Count; i++)
        {
            Assert.True(got.Premises![i].Equals(want.Premises[i]));
        }
    }

    [Fact]
    public void AnalysisFullNeverBoundInequalityIsKeptAndReported()
    {
        Clause got = AnalysisFullRewriteClause(null, AnalysisFullClause("p(X) :- e(X), X != 1, X != Y."));
        Clause want = AnalysisFullClause("p(X) :- e(X), X != 1, X != Y.");
        Assert.Equal(want.Premises!.Count, got.Premises!.Count);

        SourceUnit unit = P.Unit("e(1). p(X) :- e(X), X != Y.");
        Assert.Throws<MangleException>(() => Analyzer.AnalyzeOneUnit(unit));
    }

    // ------------------------------------------------------------------
    // negation_delay_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullNegationWithUnboundVariableIsRejected()
    {
        foreach (string src in new[]
        {
            "e(1, 2). q(2). p(W) :- q(W), !e(Any, W).",
            "e(1, 2). q(2). p(W) :- q(W), !e(_, W).",
        })
        {
            SourceUnit unit = P.Unit(src);
            Assert.Throws<MangleException>(() => Analyzer.AnalyzeOneUnit(unit));
        }
    }

    [Fact]
    public void AnalysisFullEveryDelayedNegationIsKept()
    {
        Clause got = AnalysisFullRewriteClause(null, AnalysisFullClause("p(X) :- !a(Y), !b(X), q(X), r(Y)."));
        Clause want = AnalysisFullClause("p(X) :- q(X), !b(X), r(Y), !a(Y).");
        Assert.Equal(want.Premises!.Count, got.Premises!.Count);
        for (int i = 0; i < want.Premises.Count; i++)
        {
            Assert.True(got.Premises![i].Equals(want.Premises[i]));
        }
    }

    // ------------------------------------------------------------------
    // reducer_modes_test.go
    // ------------------------------------------------------------------

    private static void AnalysisFullRunBoundsCheck(string rule, BaseTerm resultBound, BaseTerm sourceBound)
    {
        BoundsAnalyzer bc = AnalysisFullMakeBoundsAnalyzer(
            [AnalysisFullClause(rule)],
            [AnalysisFullSimpleDecl(AnalysisFullAtom("result(X, Y)"), Constant.StringBound, resultBound),
             AnalysisFullSimpleDecl(AnalysisFullAtom("source(X, Z)"), Constant.StringBound, sourceBound)]);
        bc.BoundsCheck();
    }

    [Fact]
    public void AnalysisFullReducerModesAggregation()
    {
        var cases = new (string Name, string Reducer, BaseTerm SourceBound, BaseTerm ResultBound, bool WantErr)[]
        {
            ("sum of numbers", "fn:sum", Constant.NumberBound, Constant.NumberBound, false),
            ("max of numbers", "fn:max", Constant.NumberBound, Constant.NumberBound, false),
            ("min of numbers", "fn:min", Constant.NumberBound, Constant.NumberBound, false),
            ("float:sum of floats", "fn:float:sum", Constant.Float64Bound, Constant.Float64Bound, false),
            ("float:max of floats", "fn:float:max", Constant.Float64Bound, Constant.Float64Bound, false),
            ("duration:sum of durations", "fn:duration:sum", Constant.DurationBound, Constant.DurationBound, false),
            ("time:max of times", "fn:time:max", Constant.TimeBound, Constant.TimeBound, false),
            ("sum over strings", "fn:sum", Constant.StringBound, Constant.NumberBound, true),
            ("float:max over numbers", "fn:float:max", Constant.NumberBound, Constant.Float64Bound, true),
            ("duration:sum over numbers", "fn:duration:sum", Constant.NumberBound, Constant.DurationBound, true),
            ("float:sum declared as string", "fn:float:sum", Constant.Float64Bound, Constant.StringBound, true),
        };
        foreach ((string name, string reducer, BaseTerm sourceBound, BaseTerm resultBound, bool wantErr) in cases)
        {
            string rule = $"result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = {reducer}(Z).";
            if (wantErr)
            {
                Assert.Throws<MangleException>(() => AnalysisFullRunBoundsCheck(rule, resultBound, sourceBound));
            }
            else
            {
                AnalysisFullRunBoundsCheck(rule, resultBound, sourceBound);
            }
        }
    }

    [Fact]
    public void AnalysisFullReducerModesAggregationRequiresVariableArguments()
    {
        Assert.Throws<MangleException>(() => AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:max([1, 2]).",
            Constant.NumberBound, Constant.NumberBound));
    }

    [Fact]
    public void AnalysisFullReducerModesAggregationOverListColumn()
    {
        Assert.Throws<MangleException>(() => AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:max(Z).",
            Constant.NumberBound, TypeExprs.NewListType(Constant.NumberBound)));
    }

    [Fact]
    public void AnalysisFullReducerModesListModeInsideGroupBy()
    {
        AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:plus(fn:max([1, 2]), 3).",
            Constant.NumberBound, Constant.NumberBound);
        Assert.Throws<MangleException>(() => AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:plus(fn:max([1, 2]), 3).",
            Constant.StringBound, Constant.NumberBound));
    }

    [Fact]
    public void AnalysisFullReducerModesAggregationCollect()
    {
        AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:collect(Z).",
            TypeExprs.NewListType(Constant.NumberBound), Constant.NumberBound);
        Assert.Throws<MangleException>(() => AnalysisFullRunBoundsCheck(
            "result(X, Y) :- source(X, Z) |> do fn:group_by(X), let Y = fn:collect(Z).",
            TypeExprs.NewListType(Constant.StringBound), Constant.NumberBound));
    }

    // ------------------------------------------------------------------
    // temporal_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullCheckTemporalRecursion()
    {
        var cases = new (string Name, string Program, int WantWarnings, WarningSeverity WantSeverity, string WantMsgContains)[]
        {
            ("no temporal predicates", """
                foo(X) :- bar(X).
                bar(1).
                """, 0, WarningSeverity.Info, ""),
            ("non-recursive temporal predicate", """
                Decl active(X) temporal bound [/name].
                Decl base_active(X) bound [/name].
                active(X) @[_, _] :- base_active(X).
                base_active(/alice).
                """, 0, WarningSeverity.Info, ""),
            ("self-recursive temporal predicate", """
                Decl derived(X) temporal bound [/name].
                Decl some_condition(X) bound [/name].
                derived(X) @[_, _] :- derived(X) @[_,_], some_condition(X).
                some_condition(/alice).
                """, 1, WarningSeverity.Warning, "self-recursive"),
            ("mutual recursion with temporal", """
                Decl foo(X) temporal bound [/name].
                Decl bar(X) temporal bound [/name].
                foo(X) @[_, _] :- bar(X) @[_,_].
                bar(X) @[_, _] :- foo(X) @[_,_].
                bar(/alice) @[_, _].
                """, 1, WarningSeverity.Critical, "mutual recursion"),
        };

        foreach ((string name, string program, int wantWarnings, WarningSeverity wantSeverity, string wantMsg) in cases)
        {
            SourceUnit unit = P.Unit(program);
            if (wantSeverity == WarningSeverity.Critical)
            {
                MangleException ex = Assert.Throws<MangleException>(() => Analyzer.AnalyzeOneUnit(unit));
                Assert.Contains(wantMsg, ex.Message);
                continue;
            }

            ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
            List<TemporalWarning> warnings = TemporalAnalysis.CheckTemporalRecursion(info);
            Assert.Equal(wantWarnings, warnings.Count);
            if (wantWarnings > 0)
            {
                Assert.Equal(wantSeverity, warnings[0].Severity);
                Assert.Contains(wantMsg, warnings[0].Message);
            }
        }
    }

    [Fact]
    public void AnalysisFullWarningSeverityString()
    {
        var cases = new (WarningSeverity Severity, string Want)[]
        {
            (WarningSeverity.Info, "info"),
            (WarningSeverity.Warning, "warning"),
            (WarningSeverity.Critical, "critical"),
        };
        foreach ((WarningSeverity severity, string want) in cases)
        {
            var warning = new TemporalWarning(new PredicateSym("p", 0), "message", severity);
            Assert.StartsWith($"[{want}]", warning.ToString());
        }
    }

    // ------------------------------------------------------------------
    // temporal_validation_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullTemporalValidation()
    {
        var cases = new (string Name, string Program, bool WantErr, string Err)[]
        {
            ("valid temporal predicate", """
                Decl p(X) temporal bound [/any].
                p(1) @[2020-01-01, 2021-01-01].
                """, false, ""),
            ("valid synthetic temporal predicate", """
                p(1) @[2020-01-01, 2021-01-01].
                p(2) @[2021-01-01, 2022-01-01].
                """, false, ""),
            ("invalid non-temporal predicate with annotation", """
                Decl p(X) bound [/any].
                p(1) @[2020-01-01, 2021-01-01].
                """, true, "predicate p(A0) is not declared temporal"),
            ("invalid eternal fact for temporal predicate", """
                Decl p(X) temporal bound [/any].
                p(1).
                """, true, "defined without temporal annotation"),
            ("valid annotated fact for temporal predicate", """
                Decl p(X) temporal bound [/any].
                p(1) @[2020-01-01, 2021-01-01].
                """, false, ""),
            ("mixed usage synthetic (invalid)", """
                p(1) @[2020-01-01, 2021-01-01].
                p(2).
                """, true, "defined without temporal annotation"),
            ("mixed usage explicit temporal (invalid)", """
                Decl p(X) temporal bound [/any].
                p(1) @[2020-01-01, 2021-01-01].
                p(2).
                """, true, "defined without temporal annotation"),
        };

        foreach ((string name, string program, bool wantErr, string wantMessage) in cases)
        {
            SourceUnit unit = P.Unit(program);
            if (wantErr)
            {
                MangleException ex = Assert.Throws<MangleException>(() => Analyzer.AnalyzeOneUnit(unit));
                if (wantMessage.Length > 0)
                {
                    Assert.Contains(wantMessage, ex.Message);
                }
            }
            else
            {
                Analyzer.AnalyzeOneUnit(unit);
            }
        }
    }

    [Fact]
    public void AnalysisFullIntervalVariableTypes()
    {
        var cases = new (string Name, string Program, bool WantErr, string Err)[]
        {
            ("valid interval time variable", """
                Decl p(X) temporal bound [/any].
                Decl q(T) bound [/time].
                p(1) @[T, _] :- q(T).
                """, false, ""),
            ("invalid interval string variable in head", """
                Decl p(X) temporal bound [/any].
                Decl q(S) bound [/string].
                p(1) @[S, _] :- q(S).
                """, true, "HeadTime variables must be of type Time"),
            ("invalid interval string variable in premise", """
                Decl p(X) temporal bound [/any].
                Decl q(S) bound [/string].
                p(1) @[2020-01-01, 2021-01-01] :- p(1) @[S, _], q(S).
                """, true, "type mismatch"),
            ("invalid non-temporal predicate in premise temporal annotation", """
                Decl p(X) temporal bound [/any].
                Decl q(X) bound [/any].
                p(X) @[_,_] :- q(X) @[2020-01-01, 2021-01-01].
                """, true, "predicate q(A0) is not declared temporal"),
            ("invalid bare usage of temporal predicate", """
                Decl p(X) temporal bound [/any].
                Decl q(X) temporal bound [/any].
                p(X) @[_,_] :- q(X).
                """, true, "temporal predicate q(A0) used without temporal annotation"),
        };

        foreach ((string name, string program, bool wantErr, string wantMessage) in cases)
        {
            SourceUnit unit = P.Unit(program);
            if (wantErr)
            {
                MangleException ex = Assert.Throws<MangleException>(() =>
                    Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
                if (wantMessage.Length > 0)
                {
                    Assert.Contains(wantMessage, ex.Message);
                }
            }
            else
            {
                Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
            }
        }
    }

    private static Interval AnalysisFullInterval(string start, string end) =>
        Interval.New(
            TemporalBound.NewVariableBound(new Variable(start)),
            TemporalBound.NewVariableBound(new Variable(end)));

    private static List<Decl> AnalysisFullTemporalDecls()
    {
        return
        [
            AnalysisFullMakeDecl(AnalysisFullAtom("p(X)"), [Atom.New(DescrNames.Temporal)]),
            AnalysisFullMakeDecl(AnalysisFullAtom("q(X)"), [Atom.New(DescrNames.Temporal)]),
        ];
    }

    [Fact]
    public void AnalysisFullTemporalAtomNormalization()
    {
        var p = new PredicateSym("p", 1);
        var q = new PredicateSym("q", 1);
        Atom pAtom = new(p, [new Variable("X")]);
        Atom qAtom = new(q, [new Variable("X")]);

        // Case 1: valid TemporalAtom (should be normalized and pass).
        var validClause = new Clause(
            pAtom,
            AnalysisFullInterval("S", "E"),
            [new TemporalAtom(qAtom, AnalysisFullInterval("S", "E"))]);

        ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit(AnalysisFullTemporalDecls(), [validClause]));
        Assert.Single(info.Rules);
        Assert.IsType<TemporalLiteral>(info.Rules[0].Premises![0]);

        // Case 2: invalid TemporalAtom (bare usage, nil interval for temporal predicate).
        var invalidClause = new Clause(
            pAtom,
            AnalysisFullInterval("S", "E"),
            [new TemporalAtom(qAtom, null)]);

        MangleException ex = Assert.Throws<MangleException>(() =>
            Analyzer.AnalyzeOneUnit(new SourceUnit(AnalysisFullTemporalDecls(), [invalidClause])));
        Assert.Contains("used without temporal annotation", ex.Message);
    }

    // ------------------------------------------------------------------
    // issue103_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullIssue103()
    {
        var cases = new (string Src, bool WantErr)[]
        {
            ("result(X) :- X = fn:max([1, 2]).", false),
            ("result(X) :- X = fn:min([1, 2]).", false),
            ("result(X) :- X = fn:sum([1, 2]).", false),
            ("result(X) :- X = fn:sum([fn:max([1, 2]), 3]).", false),
            ("result(X) :- X = fn:max([fn:min([1, 2]), fn:sum([3, 4])]).", false),
            ("result(X) :- X = fn:duration:max([fn:duration:parse('1h'), fn:duration:parse('2h')]).", false),
            ("result(X) :- X = fn:duration:min([fn:duration:parse('1h'), fn:duration:parse('2h')]).", false),
            ("result(X) :- X = fn:duration:sum([fn:duration:parse('1h'), fn:duration:parse('2h')]).", false),
            ("result(X) :- X = fn:time:min([fn:time:parse_rfc3339('2024-01-01T00:00:00Z'), fn:time:parse_rfc3339('2024-06-01T00:00:00Z')]).", false),
            ("result(X) :- X = fn:time:max([fn:time:parse_rfc3339('2024-01-01T00:00:00Z'), fn:time:parse_rfc3339('2024-06-01T00:00:00Z')]).", false),
            ("result(X) :- X = fn:sum([fn:duration:parse('1h'), fn:duration:parse('2h')]).", true),
            ("result(X) :- X = fn:max([fn:duration:parse('1h'), fn:duration:parse('2h')]).", true),
            ("result(X) :- X = fn:duration:sum([1, 2]).", true),
            ("result(X) :- X = fn:time:max([fn:duration:parse('1h'), fn:duration:parse('2h')]).", true),
        };
        foreach ((string src, bool wantErr) in cases)
        {
            SourceUnit unit = P.Unit(src);
            if (wantErr)
            {
                Assert.Throws<MangleException>(() =>
                    Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
            }
            else
            {
                Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
            }
        }
    }

    // ------------------------------------------------------------------
    // equality_link_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullEqualityOfUnboundVariablesDoesNotBind()
    {
        var cases = new (string Rule, string Want)[]
        {
            ("p(M) :- M = X, X != 1, x(X).", "p(M) :- x(M), M != 1."),
            ("p(M) :- M = X, z(Z), !q(Z, X), x(X).", "p(M) :- z(Z), x(M), !q(Z, M)."),
            ("p(M) :- M = X, Y = M, !q(Y), x(X).", "p(M) :- x(M), !q(M)."),
            ("p(M) :- X = M, !q(M), x(X).", "p(M) :- x(M), !q(M)."),
            ("p(M) :- x(X), M = X, !q(M).", "p(M) :- x(M), !q(M)."),
            ("p(M) :- M = 1, !q(M), x(M).", "p(M) :- M = 1, !q(M), x(M)."),
        };
        foreach ((string rule, string want) in cases)
        {
            Clause got = AnalysisFullRewriteClause(null, AnalysisFullClause(rule));
            Clause wantClause = AnalysisFullClause(want);
            Assert.Equal(wantClause.ToString(), got.ToString());
        }
    }

    // ------------------------------------------------------------------
    // varlist_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullVarList()
    {
        var vs = new VarList([new Variable("X"), new Variable("Y")]);
        Assert.Equal(0, vs.Find(new Variable("X")));
        Assert.True(vs.Contains(new Variable("Y")));
        Assert.Equal(-1, vs.Find(new Variable("Z")));
        Assert.False(vs.Contains(new Variable("Z")));

        vs = vs.Extend([new Variable("Z")]);
        Assert.True(vs.Contains(new Variable("Z")));
        Assert.Equal(2, vs.Find(new Variable("Z")));
    }

    // ------------------------------------------------------------------
    // rectify_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void AnalysisFullRectifyAtom()
    {
        var cases = new (Atom Atom, List<Variable> Used, Atom WantAtom, List<Term> WantFml, List<Variable> WantBound, List<Variable> Fresh)[]
        {
            (
                AnalysisFullAtom("foo(_)"),
                [],
                AnalysisFullAtom("foo(_)"),
                [],
                [],
                []
            ),
            (
                AnalysisFullAtom("foo(X)"),
                [],
                AnalysisFullAtom("foo(X)"),
                [],
                [new Variable("X")],
                []
            ),
            (
                AnalysisFullAtom("foo(X)"),
                [new Variable("X")],
                AnalysisFullAtom("foo(Y)"),
                [new Eq(new Variable("Y"), new Variable("X"))],
                [],
                [new Variable("Y")]
            ),
            (
                AnalysisFullAtom("foo(X, Y)"),
                [new Variable("X")],
                AnalysisFullAtom("foo(Z, Y)"),
                [new Eq(new Variable("Z"), new Variable("X"))],
                [new Variable("Y")],
                [new Variable("Z")]
            ),
            (
                AnalysisFullAtom("foo(X, 23001)"),
                [new Variable("X")],
                AnalysisFullAtom("foo(Z, Y)"),
                [
                    new Eq(new Variable("Z"), new Variable("X")),
                    new Eq(new Variable("Y"), Constant.Number(23001)),
                ],
                [],
                [new Variable("Z"), new Variable("Y")]
            ),
            (
                AnalysisFullAtom("foo(X, X)"),
                [],
                AnalysisFullAtom("foo(X, Y)"),
                [new Eq(new Variable("Y"), new Variable("X"))],
                [new Variable("X")],
                [new Variable("Y")]
            ),
            (
                AnalysisFullAtom("foo(fn:plus(X, 1))"),
                [],
                AnalysisFullAtom("foo(Y)"),
                [AnalysisFullFml("Y = fn:plus(X, 1)")],
                [],
                [new Variable("Y")]
            ),
            (
                AnalysisFullAtom("foo(fn:plus(A, fn:plus(B, 1)))"),
                [],
                AnalysisFullAtom("foo(Y)"),
                [AnalysisFullFml("Y = fn:plus(A, fn:plus(B, 1))")],
                [],
                [new Variable("Y")]
            ),
        };

        foreach ((Atom atom, List<Variable> used, Atom wantAtom, List<Term> wantFml, List<Variable> wantBound, List<Variable> fresh) in cases)
        {
            (Atom gotAtom, List<Term> gotFml, List<Variable> freshVars, List<Variable> boundVars) =
                ARewrite.RectifyAtom(atom, new VarList(used));

            Assert.Equal(fresh.Count, freshVars.Count);
            Assert.Equal(wantBound, boundVars);

            var freshTerms = freshVars.Cast<BaseTerm>().ToList();
            MangleUnionFind rename = MangleUnionFind.InitVars(fresh, freshTerms);

            Atom renamedWantAtom = (Atom)wantAtom.ApplySubst(rename);
            Assert.True(gotAtom.Equals(renamedWantAtom),
                $"RectifyAtom({atom}) atom = {gotAtom}, want {renamedWantAtom}");

            var renamedWantFml = wantFml.Select(f => f.ApplySubst(rename)).ToList();
            Assert.Equal(renamedWantFml.Count, gotFml.Count);
            for (int i = 0; i < renamedWantFml.Count; i++)
            {
                Assert.True(gotFml[i].Equals(renamedWantFml[i]),
                    $"RectifyAtom({atom}) fml[{i}] = {gotFml[i]}, want {renamedWantFml[i]}");
            }
        }
    }
}
