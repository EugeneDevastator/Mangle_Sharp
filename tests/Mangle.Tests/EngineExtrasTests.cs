using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.UnionFind;
using Xunit;
using EngineStatic = Mangle.Engine.Engine;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

/// <summary>
/// Port of engine/aggregate_repeated_var_test.go, equality_link_test.go,
/// helper_names_test.go, inclusioncheck_test.go, inequality_unbound_test.go,
/// map_lattice_test.go, naivebottomup_test.go, sameround_test.go,
/// topdown_test.go and transformer_test.go.
/// </summary>
public class EngineExtrasTests
{
    private static Atom EngineExtraAtom(string s) => P.ParseAtom(s);

    private static Atom EngineExtraEvalAtom(string s) =>
        Mangle.Functional.Eval.EvalAtom(P.ParseAtom(s), null);

    private static Clause EngineExtraClause(string s) => P.ParseClause(s);

    private static SourceUnit EngineExtraUnit(string s) => P.Unit(s);

    private static Dictionary<PredicateSym, Decl> EngineExtraAsMap(IReadOnlyList<PredicateSym> preds)
    {
        var m = new Dictionary<PredicateSym, Decl>();
        foreach (PredicateSym sym in preds)
        {
            m[sym] = Decl.NewSyntheticFromSym(sym);
        }
        return m;
    }

    // Analyzes and evaluates a unit that contains both declarations and facts,
    // mirroring the Go tests' parse.Unit + AnalyzeOneUnit + EvalProgram path.
    private static SimpleInMemoryStore EngineExtraRun(string source, params EvalOption[] options)
    {
        SourceUnit unit = EngineExtraUnit(source);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(
            new StratifiableProgram
            {
                EdbPredicates = info.EdbPredicates,
                IdbPredicates = info.IdbPredicates,
                Rules = info.Rules,
            });
        var store = new SimpleInMemoryStore();
        EngineStatic.EvalStratifiedProgramWithStats(info, strata, predToStratum, store, options);
        return store;
    }

    // Analyzes and evaluates a given program on the given facts, modifying the
    // fact store in the process. Analysis considers only predicates present in
    // the store, mirroring the Go helper.
    private static void EngineExtraAnalyzeAndEvalWithDecls(
        IReadOnlyList<Clause> clauses,
        IReadOnlyList<Decl>? decls,
        SimpleInMemoryStore store,
        params EvalOption[] options)
    {
        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(
            new SourceUnit(decls ?? [], clauses), EngineExtraAsMap(store.ListPredicates()));
        foreach (Atom f in programInfo.InitialFacts)
        {
            store.Add(f);
        }

        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(
            new StratifiableProgram
            {
                EdbPredicates = programInfo.EdbPredicates,
                IdbPredicates = programInfo.IdbPredicates,
                Rules = programInfo.Rules,
            });
        EngineStatic.EvalStratifiedProgramWithStats(programInfo, strata, predToStratum, store, options);
    }

    private static HashSet<string> EngineExtraFacts(SimpleInMemoryStore store, string pred)
    {
        PredicateSym? sym = store.ListPredicates().FirstOrDefault(p => p.Symbol == pred);
        if (sym is null)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
        return store.GetFacts(Atom.NewQuery(sym.Value))
            .Select(a => a.ToString())
            .ToHashSet(StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------
    // aggregate_repeated_var_test.go
    // ------------------------------------------------------------------

    // An aggregation's premise with a repeated variable only matches facts whose
    // arguments at those positions are equal.
    // Library bug: Engine.cs (fixed-point do-transform) uses `break` instead of
    // skipping the fact when a repeated variable does not match, so e(1,2) is
    // still fed into the aggregation. Expected n(2), actual n(3).
    [Fact]
    public void EngineExtraAggregationPremiseWithRepeatedVariable()
    {
        SimpleInMemoryStore store = EngineExtraRun("""
            e(1, 1). e(2, 2). e(1, 2).
            n(N) :- e(X, X) |> do fn:group_by(), let N = fn:count().
            """);
        Atom want = Atom.New("n", Constant.Number(2));
        Assert.True(store.Contains(want), $"missing {want} in store {store}");
    }

    // ------------------------------------------------------------------
    // equality_link_test.go
    // ------------------------------------------------------------------

    // M = X does not give X a value. The negation and the inequality below must
    // wait for x(X): run before it, the negation matched any q(1, _) and removed
    // p(1), and the inequality failed with "X is not bound".
    [Theory]
    [InlineData("z(1). x(1). x(2). q(1, 2).\np(M) :- M = X, z(Z), !q(Z, X), x(X).", "p(1)")]
    [InlineData("x(1). x(2).\np(M) :- M = X, X != 1, x(X).", "p(2)")]
    public void EngineExtraEqualityOfUnboundVariablesWaitsForABinding(string program, string want)
    {
        SimpleInMemoryStore store = EngineExtraRun(program);
        HashSet<string> got = EngineExtraFacts(store, "p");
        Assert.Equal(new HashSet<string> { want }, got);
    }

    // ------------------------------------------------------------------
    // helper_names_test.go
    // ------------------------------------------------------------------

    // Two aggregations over several premises with the same head predicate each
    // get their own helper predicate, so each counts only its own rows.
    [Fact]
    public void EngineExtraAggregationsWithOneHeadCountSeparately()
    {
        SimpleInMemoryStore store = EngineExtraRun("""
            o(1, 5). o(2, 7). o(3, -2).
            c("sales", N) :- o(I, Q), Q > 0 |> do fn:group_by(), let N = fn:count().
            c("refunds", N) :- o(I, Q), Q < 0 |> do fn:group_by(), let N = fn:count().
            """);
        Atom[] expected =
        [
            Atom.New("c", Constant.String("sales"), Constant.Number(2)),
            Atom.New("c", Constant.String("refunds"), Constant.Number(1)),
        ];
        foreach (Atom want in expected)
        {
            Assert.True(store.Contains(want), $"missing {want} in store {store}");
        }
    }

    // ------------------------------------------------------------------
    // inclusioncheck_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void EngineExtraInclusionCheck()
    {
        var store = new SimpleInMemoryStore();
        for (int i = 0; i < 255; i++)
        {
            store.Add(EngineExtraAtom($"range({i})"));
        }
        store.Add(EngineExtraAtom("color(1,2,3)"));
        store.Add(EngineExtraAtom("color(123,243,33)"));
        store.Add(EngineExtraAtom("color(13,23,33)"));

        Decl rangeDecl = Decl.New(
            Atom.New("range", new Variable("N")),
            null,
            [new BoundDecl([Constant.NumberBound])]);
        Decl colorDecl = Decl.New(
            Atom.New("color", new Variable("R"), new Variable("G"), new Variable("B")),
            null,
            [new BoundDecl([Constant.String("range"), Constant.String("range"), Constant.String("range")])]);
        Decl paletteDecl = Decl.New(
            Atom.New("palette", new Variable("Name"), new Variable("R"), new Variable("G"), new Variable("B")),
            null,
            [new BoundDecl([Constant.StringBound, Constant.NumberBound, Constant.NumberBound, Constant.NumberBound])],
            new InclusionConstraint(
            [
                Atom.New("color", new Variable("R"), new Variable("G"), new Variable("B")),
            ]));
        var decl = new Dictionary<PredicateSym, Decl>
        {
            [new PredicateSym("palette", 4)] = paletteDecl,
            [new PredicateSym("color", 3)] = colorDecl,
            [new PredicateSym("range", 1)] = rangeDecl,
        };

        InclusionChecker checker = InclusionChecker.New(decl);
        Atom badColor = EngineExtraAtom("color(999,99,99)");
        Assert.Throws<MangleException>(() => checker.CheckFact(badColor, store));
        Atom okFact = EngineExtraAtom("palette('kind of blue', 13, 23, 33)");
        checker.CheckFact(okFact, store);
        Atom badFact = EngineExtraAtom("palette('kind of black', 0, 0, 0)");
        Assert.Throws<MangleException>(() => checker.CheckFact(badFact, store));
    }

    // ------------------------------------------------------------------
    // inequality_unbound_test.go
    // ------------------------------------------------------------------

    // Premise order does not matter for inequalities: a `!=` whose variables are
    // not bound yet is delayed until they are, like a negation.
    [Theory]
    [InlineData("e(1). e(2). e(3). p(X) :- X != 1, e(X).", new[] { "p(2)", "p(3)" })]
    [InlineData("e(1). e(2). e(3). p(X) :- e(X), X != 1.", new[] { "p(2)", "p(3)" })]
    [InlineData("e(1). e(2). f(1). p(X) :- e(X), X != Y, f(Y).", new[] { "p(2)" })]
    [InlineData("e(1). e(2). f(1). p(X) :- X != Y, e(X), f(Y).", new[] { "p(2)" })]
    public void EngineExtraInequalityOrderIsIrrelevant(string source, string[] want)
    {
        SimpleInMemoryStore store = EngineExtraRun(source);
        foreach (string w in want)
        {
            Atom wantAtom = EngineExtraAtom(w);
            Assert.True(store.Contains(wantAtom), $"EvalProgram({source}): missing {wantAtom}");
        }
    }

    // An inequality whose variable no premise binds is an error, not a premise
    // that silently fails. The delayed premise is kept at the end of the body, so
    // rule checking reports the unbound variable.
    [Theory]
    [InlineData("e(1). p(X) :- e(X), X != Y.")]
    [InlineData("e(1). p(X) :- X != Y, e(X).")]
    public void EngineExtraInequalityWithNeverBoundVariableIsRejected(string source)
    {
        SourceUnit unit = EngineExtraUnit(source);
        Assert.Throws<MangleException>(() => Analyzer.AnalyzeOneUnit(unit));
    }

    // premiseIneq itself refuses an unbound variable. After delay rewriting this
    // should be unreachable from programs that pass analysis; the refusal is a
    // safety net that keeps a would-be silent wrong answer loud.
    [Fact]
    public void EngineExtraPremiseIneqRefusesUnboundVariable()
    {
        var context = new QueryContext
        {
            PredToRules = [],
            PredToDecl = [],
            Store = new SimpleInMemoryStore(),
            ExternalPredicates = [],
        };
        Assert.Throws<MangleException>(() =>
            context.EvalPremise(new Ineq(new Variable("X"), Constant.Number(1)), MangleUnionFind.New()));
    }

    // ------------------------------------------------------------------
    // map_lattice_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void EngineExtraShortestPaths()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> clauses =
        [
            EngineExtraClause("edge(/a, /b)."),
            EngineExtraClause("edge(/b, /c)."),
            EngineExtraClause("edge(/c, /d)."),
            EngineExtraClause("edge(/a, /d)."),

            // The shortest_path relation.
            EngineExtraClause("shortest_path(X, Y, [Y, X]) :- edge(X, Y)."),
            EngineExtraClause(
                "shortest_path(X, Z, NewPath) :- " +
                "shortest_path(X, Y, Path), edge(Y, Z) |> let NewPath = fn:list:cons(Z, Path)."),

            // The merge predicate. This returns the join (least-upper bound)
            // of P1 and P2 in P. It need not be datalog (P is not bound), since
            // it is evaluated top-down.
            EngineExtraClause("shorter(P1, P2, P) :- fn:list:len(P1) < fn:list:len(P2), P = P1."),
            EngineExtraClause("shorter(P1, P2, P) :- fn:list:len(P2) <= fn:list:len(P1), P = P2."),
        ];

        // We need to declare two things to enable custom joins:
        // - a functional dependency: X, Y determine P.
        // - a merge predicate name that provides the lattice-join operation.
        Decl shortestPathDecl = Decl.New(
            EngineExtraAtom("shortest_path(X, Y, P)"),
            [
                EngineExtraAtom("fundep([X, Y], [P])"),
                EngineExtraAtom("merge([P], 'shorter')"),
            ],
            []);
        // The merge predicate is marked deferred(). Such predicates have to come
        // with a mode declaration that specifies what the inputs and outputs are.
        // Merge predicates in particular must have mode('+', '+', '-').
        Decl shorterDecl = Decl.New(
            EngineExtraAtom("shorter(P1, P2, P)"),
            [
                EngineExtraAtom("mode('+', '+', '-')"),
                EngineExtraAtom("deferred()"),
            ],
            []);
        Decl[] decls = [shortestPathDecl, shorterDecl];
        EngineExtraAnalyzeAndEvalWithDecls(clauses, decls, store);

        Atom wantShortPath = EngineExtraEvalAtom("shortest_path(/a, /d, [/d, /a])");
        Assert.True(store.Contains(wantShortPath),
            $"store does not contain {wantShortPath} that is shortest: {store}");
        Atom notWantLongPath = EngineExtraEvalAtom("shortest_path(/a, /d, [/d, /c, /b, /a])");
        Assert.False(store.Contains(notWantLongPath),
            $"store contains path {notWantLongPath} that is not shortest: {store}");
    }

    // ------------------------------------------------------------------
    // naivebottomup_test.go
    // ------------------------------------------------------------------

    private static List<Clause> EngineExtraNaiveProgram() =>
    [
        EngineExtraClause("path(X,Y) :- edge(X,Y)."),
        EngineExtraClause("path(X,Z) :- edge(X,Y), path(Y,Z)."),
        EngineExtraClause("not_reachable(X, Y) :- node(X), node(Y), !path(X, Y)."),
        EngineExtraClause("in_cycle_eq(X) :- node(X), path(X, Y), X = Y."),
        EngineExtraClause("in_between(X, Z) :- node(X), node(Y), node(Z), path(X, Y), path(Y, Z), X != Y, Y != Z, X != Z."),
        EngineExtraClause("decompose_pair(Y,Z) :- :match_pair(fn:pair(1,2),Y,Z)."),
        EngineExtraClause("decompose_cons(Y,Z) :- :match_cons(fn:list:cons(1,[]),Y,Z)."),
        EngineExtraClause("decompose_nil() :- :match_nil([])."),
    ];

    [Fact]
    public void EngineExtraSimpleEvalNaive()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineExtraAtom("node(/a)"));
        store.Add(EngineExtraAtom("node(/b)"));
        store.Add(EngineExtraAtom("node(/c)"));
        store.Add(EngineExtraAtom("node(/d)"));
        store.Add(EngineExtraAtom("edge(/a,/b)"));
        store.Add(EngineExtraAtom("edge(/b,/c)"));
        store.Add(EngineExtraAtom("edge(/c,/d)"));

        NaiveEngine.EvalProgramNaive(EngineExtraNaiveProgram(), store);

        Atom[] expected =
        [
            EngineExtraAtom("path(/a,/b)"),
            EngineExtraAtom("path(/a,/c)"),
            EngineExtraAtom("path(/a,/d)"),
            EngineExtraAtom("path(/b,/c)"),
            EngineExtraAtom("path(/b,/d)"),
            EngineExtraAtom("path(/c,/d)"),
            EngineExtraAtom("decompose_pair(1, 2)"),
            Atom.New("decompose_cons", Constant.Number(1), Constant.ListNil),
            EngineExtraAtom("decompose_nil()"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void EngineExtraManyPathsNaive()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineExtraAtom("node(/a)"));
        for (int i = 1; i <= 10; i++)
        {
            store.Add(EngineExtraAtom($"node(/b{i})"));
            store.Add(EngineExtraAtom($"node(/c{i})"));
            store.Add(EngineExtraAtom($"edge(/a,/b{i})"));
            store.Add(EngineExtraAtom($"edge(/b{i}, /c{i})"));
        }
        store.Add(EngineExtraAtom("edge(/c9,/b9)"));
        NaiveEngine.EvalProgramNaive(EngineExtraNaiveProgram(), store);

        Atom[] expected =
        [
            EngineExtraAtom("path(/a,/c2)"),
            EngineExtraAtom("path(/c9,/c9)"),
            EngineExtraAtom("in_cycle_eq(/c9)"),
            EngineExtraAtom("in_between(/a,/c9)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void EngineExtraBuiltinNaive()
    {
        var store = new SimpleInMemoryStore();
        store.Add(Atom.New("foo", Constant.Number(1)));
        store.Add(Atom.New("foo", Constant.Number(2)));
        store.Add(Atom.New("foo", Constant.Number(11)));
        List<Clause> program =
        [
            EngineExtraClause("lt_two(X) :- foo(X), X < 2."),
            EngineExtraClause("le_two(X) :- foo(X), X <= 2."),
            EngineExtraClause("two_le(X) :- foo(X), 2 <= X."),
            EngineExtraClause("within_ten(X) :- foo(X), :within_distance(10, X, 2)."),
        ];
        NaiveEngine.EvalProgramNaive(program, store);
        Atom[] expected =
        [
            EngineExtraAtom("lt_two(1)"),
            EngineExtraAtom("le_two(1)"),
            EngineExtraAtom("le_two(2)"),
            EngineExtraAtom("two_le(2)"),
            EngineExtraAtom("within_ten(11)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    // ------------------------------------------------------------------
    // sameround_test.go
    // ------------------------------------------------------------------

    // Two premises of one recursive rule that first hold in the same incremental
    // round must still be joined. s, l and r are mutually recursive: round 1
    // derives s(1), the next round derives l(1) and r(1) together, and s(2) needs
    // the join of those two facts.
    [Fact]
    public void EngineExtraJoinOfFactsNewInTheSameRound()
    {
        SimpleInMemoryStore store = EngineExtraRun("""
            start(1).
            next(1, 2).
            s(X) :- start(X).
            l(X) :- s(X).
            r(X) :- s(X).
            s(Y) :- l(X), r(X), next(X, Y).
            """);
        Atom want = Atom.New("s", Constant.Number(2));
        Assert.True(store.Contains(want), $"missing {want} in store {store}");
    }

    // ------------------------------------------------------------------
    // topdown_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void EngineExtraTopDown()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> clauses =
        [
            EngineExtraClause("""
                missing_required(RequiredList, EnabledList, Witness) :-
                    :list:member(Witness, RequiredList),
                    !:list:member(Witness, EnabledList).
                """),
        ];

        Decl missingRequiredDecl = Decl.New(
            EngineExtraAtom("missing_required(EnabledList, RequiredList, Witness)"),
            [
                EngineExtraAtom("mode('+', '+', '-')"),
                EngineExtraAtom("deferred()"),
            ],
            []);
        Decl[] decls = [missingRequiredDecl];
        EngineExtraAnalyzeAndEvalWithDecls(clauses, decls, store);

        Atom query = EngineExtraEvalAtom("missing_required(['foo'], ['bar'], Witness)");
        Atom want = EngineExtraEvalAtom("missing_required(['foo'], ['bar'],'foo')");
        var context = new QueryContext
        {
            PredToRules = new Dictionary<PredicateSym, List<Clause>>
            {
                [new PredicateSym("missing_required", 3)] = clauses,
            },
            PredToDecl = new Dictionary<PredicateSym, Decl>
            {
                [new PredicateSym("missing_required", 3)] = missingRequiredDecl,
            },
            Store = store,
            ExternalPredicates = [],
        };

        MangleUnionFind uf = MangleUnionFind.New();
        bool found = false;
        context.EvalQuery(query, [ArgMode.Input, ArgMode.Input, ArgMode.Output], uf, got =>
        {
            found = true;
            Assert.True(got.Equals(want), $"got: {got} want: {want}");
        });
        Assert.True(found, $"got nothing want: {want}");
    }

    // ------------------------------------------------------------------
    // transformer_test.go
    // ------------------------------------------------------------------

    private sealed record EngineExtraTransformCase(
        Atom[] InitialFacts, Clause Clause, Atom[] ExpectedFacts);

    private static void EngineExtraRunEval(EngineExtraTransformCase test)
    {
        var store = new SimpleInMemoryStore();
        foreach (Atom fact in test.InitialFacts)
        {
            store.Add(fact);
        }

        var input = new List<ConstSubstList>();
        var premise = (Atom)test.Clause.Premises![0];
        foreach (Atom fact in store.GetFacts(premise))
        {
            var subst = new ConstSubstList();
            for (int i = 0; i < premise.Args.Count; i++)
            {
                subst = subst.Extend((Variable)premise.Args[i], (Constant)fact.Args[i]);
            }
            input.Add(subst);
        }
        Transforms.EvalTransform(test.Clause.Head, test.Clause.Transform!, input, a => store.Add(a));
        foreach (Atom fact in test.ExpectedFacts)
        {
            Assert.True(store.Contains(fact), $"for clause {test.Clause} did not find {fact} in store {store}");
        }
    }

    [Fact]
    public void EngineExtraMap()
    {
        EngineExtraTransformCase[] tests =
        [
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(X) :- bar(Y) |> let X = fn:plus(Y, 1)."),
                [EngineExtraAtom("foo(1)"), EngineExtraAtom("foo(2)")]),
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(Z) :- bar(Y) |> let X = fn:plus(Y, 1), let Z = fn:plus(X, 1)."),
                [EngineExtraAtom("foo(2)"), EngineExtraAtom("foo(3)")]),
        ];

        foreach (EngineExtraTransformCase test in tests)
        {
            EngineExtraRunEval(test);
        }
    }

    [Fact]
    public void EngineExtraReduce()
    {
        EngineExtraTransformCase[] tests =
        [
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(X) :- bar(Y) |> do fn:group_by(), let X = fn:sum(Y)."),
                [EngineExtraAtom("foo(1)")]),
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(X) :- bar(Y) |> do fn:group_by(), let X = fn:count()."),
                [EngineExtraAtom("foo(2)")]),
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(X) :- bar(Y) |> do fn:group_by(), let X = fn:min(Y)."),
                [EngineExtraAtom("foo(0)")]),
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(Min, Max) :- bar(Y) |> do fn:group_by(), let Min = fn:min(Y), let Max = fn:max(Y)."),
                [EngineExtraAtom("foo(0, 1)")]),
            // An alternative way to fn:count()
            new(
                [EngineExtraAtom("bar(0)"), EngineExtraAtom("bar(1)")],
                EngineExtraClause("foo(Num) :- bar(Y) |> do fn:group_by(), let L = fn:collect(Y), let Num = fn:list:len(L)."),
                [EngineExtraAtom("foo(2)")]),
        ];

        foreach (EngineExtraTransformCase test in tests)
        {
            EngineExtraRunEval(test);
        }
    }

    [Fact]
    public void EngineExtraGroupBy()
    {
        EngineExtraTransformCase[] tests =
        [
            new(
                [EngineExtraAtom("bar(0, 11)"), EngineExtraAtom("bar(0, 12)")],
                EngineExtraClause("foo(Y, X) :- bar(Y, Z) |> do fn:group_by(Y), let X = fn:sum(Z)."),
                [EngineExtraAtom("foo(0, 23)")]),
            new(
                [
                    EngineExtraAtom("""bar("a", 11, 100)"""),
                    EngineExtraAtom("""bar("a", 11, 150)"""),
                    EngineExtraAtom("""bar("b", 3, 200)"""),
                ],
                EngineExtraClause("""
                    foo(Y, Count, Sum, Max) :- bar(Y, Z, A)
                    |> do fn:group_by(Y), let Count = fn:count(), let Sum = fn:sum(Z), let Max = fn:max(A).
                    """),
                [
                    EngineExtraAtom("""foo("a", 2, 22, 150)"""),
                    EngineExtraAtom("""foo("b", 1, 3, 200)"""),
                ]),
        ];

        foreach (EngineExtraTransformCase test in tests)
        {
            EngineExtraRunEval(test);
        }
    }

    // TestGroupByManyKeys exercises a large number of distinct group keys to
    // guard against the old FNV-32 hash-collision bug in which two distinct
    // keys could silently merge into a single group.
    [Fact]
    public void EngineExtraGroupByManyKeys()
    {
        const int numKeys = 5000;
        var facts = new List<Atom>();
        for (int i = 0; i < numKeys; i++)
        {
            facts.Add(P.ParseAtom($"bar({i}, 10)"));
            facts.Add(P.ParseAtom($"bar({i}, 32)"));
        }
        Clause c = EngineExtraClause("foo(Y, S) :- bar(Y, Z) |> do fn:group_by(Y), let S = fn:sum(Z).");

        var store = new SimpleInMemoryStore();
        foreach (Atom f in facts)
        {
            store.Add(f);
        }
        var input = new List<ConstSubstList>();
        var premise = (Atom)c.Premises![0];
        foreach (Atom a in store.GetFacts(premise))
        {
            var subst = new ConstSubstList();
            for (int i = 0; i < premise.Args.Count; i++)
            {
                subst = subst.Extend((Variable)premise.Args[i], (Constant)a.Args[i]);
            }
            input.Add(subst);
        }
        Transforms.EvalTransform(c.Head, c.Transform!, input, a => store.Add(a));
        for (int i = 0; i < numKeys; i++)
        {
            Atom want = P.ParseAtom($"foo({i}, 42)");
            Assert.True(store.Contains(want),
                $"missing aggregate {want} - suggests distinct group keys collided");
        }
    }
}
