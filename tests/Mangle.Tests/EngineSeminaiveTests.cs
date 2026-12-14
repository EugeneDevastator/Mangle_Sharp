using System.Reflection;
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
/// Port of engine/seminaivebottomup_test.go.
/// </summary>
public class EngineSeminaiveTests
{
    private static Atom EngineSemiAtom(string s) => P.ParseAtom(s);

    private static Atom EngineSemiEvalAtom(string s) =>
        Mangle.Functional.Eval.EvalAtom(P.ParseAtom(s), null);

    private static Clause EngineSemiClause(string s) => P.ParseClause(s);

    private static SourceUnit EngineSemiUnit(string s) => P.Unit(s);

    private static Dictionary<PredicateSym, Decl> EngineSemiAsMap(IReadOnlyList<PredicateSym> preds)
    {
        var m = new Dictionary<PredicateSym, Decl>();
        foreach (PredicateSym sym in preds)
        {
            m[sym] = Decl.NewSyntheticFromSym(sym);
        }
        return m;
    }

    private static void EngineSemiAnalyzeAndEval(
        IReadOnlyList<Clause> clauses, SimpleInMemoryStore store, params EvalOption[] options) =>
        EngineSemiAnalyzeAndEvalWithDecls(clauses, null, store, options);

    // Analyzes and evaluates a given program on the given facts, modifying the
    // fact store in the process. Analysis considers only predicates present in
    // the store, mirroring the Go helper.
    private static void EngineSemiAnalyzeAndEvalWithDecls(
        IReadOnlyList<Clause> clauses,
        IReadOnlyList<Decl>? decls,
        SimpleInMemoryStore store,
        params EvalOption[] options)
    {
        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(
            new SourceUnit(decls ?? [], clauses), EngineSemiAsMap(store.ListPredicates()));
        foreach (Atom f in programInfo.InitialFacts)
        {
            store.Add(f);
        }

        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });
        EngineStatic.EvalStratifiedProgramWithStats(programInfo, strata, predToStratum, store, options);
    }

    private static MethodInfo EngineSemiPrivateEvaluatorMethod(string name)
    {
        Type evaluator = typeof(EngineStatic).Assembly.GetType("Mangle.Engine.Evaluator")!;
        return evaluator.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
    }

    private static Dictionary<PredicateSym, List<Clause>> EngineSemiRulesByPredicate(IEnumerable<Clause> rules)
    {
        var predToRules = new Dictionary<PredicateSym, List<Clause>>();
        foreach (Clause rule in rules)
        {
            PredicateSym pred = rule.Head.Predicate;
            if (!predToRules.TryGetValue(pred, out List<Clause>? list))
            {
                list = [];
                predToRules[pred] = list;
            }
            list.Add(rule);
        }
        return predToRules;
    }

    private static void EngineSemiAssertClauseEqual(Clause want, Clause got)
    {
        Assert.True(want.Head.Equals(got.Head), $"want head {want.Head} got {got.Head}");
        int wantCount = want.Premises?.Count ?? 0;
        int gotCount = got.Premises?.Count ?? 0;
        Assert.Equal(wantCount, gotCount);
        if (want.Premises is not null && got.Premises is not null)
        {
            for (int i = 0; i < want.Premises.Count; i++)
            {
                Assert.True(want.Premises[i].Equals(got.Premises[i]),
                    $"want premise {want.Premises[i]} got {got.Premises[i]}");
            }
        }
        Assert.Equal(want.Transform is null, got.Transform is null);
    }

    private static readonly List<Clause> EngineSemiProgram =
    [
        EngineSemiClause("path(X,Y) :- edge(X,Y)."),
        EngineSemiClause("path(X,Z) :- edge(X,Y), path(Y,Z)."),
        EngineSemiClause("not_reachable(X, Y) :- node(X), node(Y), !path(X, Y)."),
        EngineSemiClause("in_cycle_eq(X) :- node(X), path(X, Y), X = Y."),
        EngineSemiClause("in_between(X, Z) :- node(X), node(Y), node(Z), path(X, Y), path(Y, Z), X != Y, Y != Z, X != Z."),
        EngineSemiClause("neighbor_label(X, Y, Num) :- edge(X, Y), label(Y, Num)."),
        EngineSemiClause("has_neighbor(X) :- edge(X, _)."),
        EngineSemiClause("decompose_pair(Y,Z) :- :match_pair(fn:pair(1,2),Y,Z)."),
        EngineSemiClause("decompose_cons(Y,Z) :- :match_cons(fn:list:cons(1,[]),Y,Z)."),
        EngineSemiClause("decompose_nil() :- :match_nil([])."),
        EngineSemiClause("expanded_stuff(X) :- :list:member(X, [1, 2, 3])."),
    ];

    [Fact]
    public void SingleDeltaRule()
    {
        Clause rule = EngineSemiClause("path(X,Z,U) :- edge(X,Y), path(Y,W,Z) |> let U = fn:plus(Z, 1).");
        MethodInfo makeSingleDeltaRule = EngineSemiPrivateEvaluatorMethod("MakeSingleDeltaRule");
        Clause res = (Clause)makeSingleDeltaRule.Invoke(null, [rule, 1])!;
        Term[] expectedNewPremises =
        [
            EngineSemiAtom("edge(X, Y)"),
            Atom.New("Δpath", new Variable("Y"), new Variable("W"), new Variable("Z")),
        ];
        Assert.Equal(expectedNewPremises.Length, res.Premises!.Count);
        for (int i = 0; i < expectedNewPremises.Length; i++)
        {
            Assert.True(expectedNewPremises[i].Equals(res.Premises[i]),
                $"premise {i}: want {expectedNewPremises[i]} got {res.Premises[i]}");
        }
        Assert.Same(rule.Transform, res.Transform);
    }

    [Fact]
    public void RewriteIdempotency()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("""attr("node", "name", 1, "description")"""));
        List<Clause> program =
        [
            EngineSemiClause("""
                attrs(Node, Attrs) :- attr(Node, Name, Value, Description),
                    Attr = fn:tuple(Name, Value, Description)
                    |> do fn:group_by(Node), let Attrs=fn:collect(Attr).
                """),
        ];

        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(
            new SourceUnit([], program), EngineSemiAsMap(store.ListPredicates()));
        foreach (Atom f in programInfo.InitialFacts)
        {
            store.Add(f);
        }

        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });

        EngineStatic.EvalStratifiedProgramWithStats(programInfo, strata, predToStratum, store);
        int facts = store.EstimateFactCount();

        for (int i = 0; i < 10; i++)
        {
            EngineStatic.EvalStratifiedProgramWithStats(programInfo, strata, predToStratum, store);
        }

        Assert.Equal(facts, store.EstimateFactCount());
    }

    [Fact]
    public void Negation()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> negationProgram =
        [
            EngineSemiClause("foo(/a)."),
            EngineSemiClause("foo(/b)."),
            EngineSemiClause("foo(/c)."),
            EngineSemiClause("bar(/a)."),
            EngineSemiClause("bar(/b)."),
            EngineSemiClause("notbar(X) :- foo(X), !bar(X)."),
        ];
        EngineSemiAnalyzeAndEval(negationProgram, store);

        Atom[] expected = [EngineSemiAtom("notbar(/c)")];
        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
        Atom[] notExpected = [EngineSemiAtom("notbar(/a)"), EngineSemiAtom("notbar(/b)")];
        foreach (Atom fact in notExpected)
        {
            Assert.False(store.Contains(fact), $"did not expect fact {fact} in store {store}");
        }
    }

    [Fact]
    public void ListMemberBound()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> prog =
        [
            EngineSemiClause("seen(/a)."),
            EngineSemiClause("seen(/c)."),
            EngineSemiClause("approved(X) :- seen(X), :list:member(X, [/a, /b])."),
            EngineSemiClause("is_member() :- :list:member(/a, [/a, /b])."),
        ];
        EngineSemiAnalyzeAndEval(prog, store);
        Atom[] expected = [EngineSemiAtom("approved(/a)"), EngineSemiAtom("is_member()")];
        foreach (Atom a in expected)
        {
            Assert.True(store.Contains(a), $"expected fact {a} not found");
        }
        Atom unexpected = EngineSemiAtom("approved(/c)");
        Assert.False(store.Contains(unexpected), $"unexpected fact {unexpected} found");
    }

    [Fact]
    public void NegationOrder()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> negationProgram =
        [
            EngineSemiClause("even(0)."),
            EngineSemiClause("even(2)."),
            EngineSemiClause("even(4)."),
            EngineSemiClause("even(6)."),
            EngineSemiClause("third(0)."),
            EngineSemiClause("third(3)."),
            EngineSemiClause("third(6)."),
            EngineSemiClause("even_third(X):- even(X), third(X)."),
            EngineSemiClause("even_not_third(X):- even(X), !third(X)."),
            EngineSemiClause("not_even_third(X):- !even(X), third(X)."),
        ];
        EngineSemiAnalyzeAndEval(negationProgram, store);
        Atom[] expected =
        [
            EngineSemiAtom("even_third(0)"),
            EngineSemiAtom("even_third(6)"),
            EngineSemiAtom("even_not_third(2)"),
            EngineSemiAtom("even_not_third(4)"),
            EngineSemiAtom("not_even_third(3)"),
        ];
        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }

        Atom[] notExpected =
        [
            EngineSemiAtom("even_third(2)"),
            EngineSemiAtom("even_third(3)"),
            EngineSemiAtom("even_not_third(0)"),
            EngineSemiAtom("even_not_third(6)"),
            EngineSemiAtom("not_even_third(0)"),
            EngineSemiAtom("not_even_third(6)"),
        ];
        foreach (Atom fact in notExpected)
        {
            Assert.False(store.Contains(fact), $"did not expect fact {fact} in store {store}");
        }
    }

    [Fact]
    public void MakeDeltaRules()
    {
        List<Clause> pathProgram =
        [
            EngineSemiClause("path(X,Y) :- edge(X,Y)."),
            EngineSemiClause("path(X,Z) :- edge(X,Y), path(Y,Z)."),
        ];
        var pathSym = new PredicateSym("path", 2);
        Decl decl = Decl.NewSyntheticFromSym(pathSym);
        var decls = new Dictionary<PredicateSym, Decl> { [pathSym] = decl };
        Dictionary<PredicateSym, List<Clause>> predToRules = EngineSemiRulesByPredicate(pathProgram);
        MethodInfo makeDeltaRules = EngineSemiPrivateEvaluatorMethod("MakeDeltaRules");
        var predToDeltaRules = (Dictionary<PredicateSym, List<Clause>>)makeDeltaRules.Invoke(null, [decls, predToRules])!;
        Assert.Single(predToDeltaRules);
        List<Clause> deltaRules = predToDeltaRules[new PredicateSym("path", 2)];
        Clause want = new(
            EngineSemiAtom("path(X,Z)"),
            null,
            [EngineSemiAtom("edge(X, Y)"), Atom.New("Δpath", new Variable("Y"), new Variable("Z"))]);
        Assert.Single(deltaRules);
        EngineSemiAssertClauseEqual(want, deltaRules[0]);
    }

    [Fact]
    public void SimpleEval()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("node(/a)"));
        store.Add(EngineSemiAtom("node(/b)"));
        store.Add(EngineSemiAtom("label(/b, 100)"));
        store.Add(EngineSemiAtom("node(/c)"));
        store.Add(EngineSemiAtom("node(/d)"));
        store.Add(EngineSemiAtom("edge(/a,/b)"));
        store.Add(EngineSemiAtom("edge(/b,/c)"));
        store.Add(EngineSemiAtom("edge(/c,/d)"));

        EngineSemiAnalyzeAndEval(EngineSemiProgram, store);

        Atom[] expected =
        [
            EngineSemiAtom("path(/a,/b)"),
            EngineSemiAtom("path(/a,/c)"),
            EngineSemiAtom("path(/a,/d)"),
            EngineSemiAtom("path(/b,/c)"),
            EngineSemiAtom("path(/b,/d)"),
            EngineSemiAtom("path(/c,/d)"),
            EngineSemiAtom("neighbor_label(/a, /b, 100)"),
            EngineSemiAtom("has_neighbor(/c)"),
            EngineSemiAtom("expanded_stuff(1)"),
            EngineSemiAtom("expanded_stuff(2)"),
            EngineSemiAtom("expanded_stuff(3)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void SimpleEvalDefer()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("node(/a)"));
        store.Add(EngineSemiAtom("node(/b)"));
        store.Add(EngineSemiAtom("node(/c)"));
        store.Add(EngineSemiAtom("edge(/a,/b)"));
        store.Add(EngineSemiAtom("edge(/b,/c)"));
        store.Add(EngineSemiAtom("label(/a, 100)"));

        EngineSemiAnalyzeAndEval(EngineSemiProgram, store, o =>
        {
            // Evaluate only this particular predicate and nothing else.
            o.PredicateAllowList = sym => sym == new PredicateSym("path", 2);
        });

        Atom[] expected =
        [
            EngineSemiAtom("node(/a)"),
            EngineSemiAtom("node(/b)"),
            EngineSemiAtom("node(/c)"),
            EngineSemiAtom("edge(/a,/b)"),
            EngineSemiAtom("edge(/b,/c)"),
            EngineSemiAtom("label(/a, 100)"),
            EngineSemiAtom("path(/a,/b)"),
            EngineSemiAtom("path(/a,/c)"),
            EngineSemiAtom("path(/b,/c)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
        Assert.False(store.EstimateFactCount() > expected.Length, $"extra facts: {store}");
    }

    [Fact]
    public void ManyPaths()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("node(/a)"));
        store.Add(EngineSemiAtom("label(/a, 100)"));

        for (int i = 1; i <= 10; i++)
        {
            store.Add(EngineSemiAtom($"node(/b{i})"));
            store.Add(EngineSemiAtom($"node(/c{i})"));
            store.Add(EngineSemiAtom($"edge(/a,/b{i})"));
            store.Add(EngineSemiAtom($"edge(/b{i}, /c{i})"));
        }
        store.Add(EngineSemiAtom("edge(/c9,/b9)"));
        EngineSemiAnalyzeAndEval(EngineSemiProgram, store);

        Atom[] expected =
        [
            EngineSemiAtom("path(/a,/c2)"),
            EngineSemiAtom("path(/c9,/c9)"),
            EngineSemiAtom("in_cycle_eq(/c9)"),
            EngineSemiAtom("in_between(/a,/c9)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void NonLinear()
    {
        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("par(1, 2)"));
        store.Add(EngineSemiAtom("par(2, 3)"));

        // Non-linear rule.
        List<Clause> program =
        [
            EngineSemiClause("anc(X, Y) :- par(X, Y)."),
            EngineSemiClause("anc(X, Y) :- anc(X, Z), anc(Z, Y)."),
        ];

        EngineSemiAnalyzeAndEval(program, store);
        Atom[] expected =
        [
            EngineSemiAtom("anc(1, 2)"),
            EngineSemiAtom("anc(2, 3)"),
            EngineSemiAtom("anc(1, 3)"),
        ];
        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void Builtin()
    {
        var store = new SimpleInMemoryStore();
        store.Add(Atom.New("foo", Constant.Number(1)));
        store.Add(Atom.New("foo", Constant.Number(2)));
        store.Add(Atom.New("foo", Constant.Number(11)));
        List<Clause> program =
        [
            EngineSemiClause("lt_two(X) :- foo(X), X < 2."),
            EngineSemiClause("le_two(X) :- foo(X), X <= 2."),
            EngineSemiClause("two_le(X) :- foo(X), 2 <= X."),
            EngineSemiClause("gt_two(X) :- foo(X), X > 2."),
            EngineSemiClause("ge_two(X) :- foo(X), X >= 2."),
            EngineSemiClause("two_ge(X) :- foo(X), 2 >= X."),
            EngineSemiClause("within_ten(X) :- foo(X), :within_distance(10, X, 2)."),
            EngineSemiClause("interesting(X) :- within_ten(X), :filter(fn:list:contains([11], X))."),
        ];
        EngineSemiAnalyzeAndEval(program, store);
        Atom[] expected =
        [
            EngineSemiAtom("lt_two(1)"),
            EngineSemiAtom("le_two(1)"),
            EngineSemiAtom("le_two(2)"),
            EngineSemiAtom("two_le(2)"),
            EngineSemiAtom("gt_two(11)"),
            EngineSemiAtom("ge_two(11)"),
            EngineSemiAtom("ge_two(2)"),
            EngineSemiAtom("two_ge(2)"),
            EngineSemiAtom("within_ten(11)"),
            EngineSemiAtom("interesting(11)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void BuiltinFloatComparisons()
    {
        var store = new SimpleInMemoryStore();
        store.Add(Atom.New("reading", Constant.Float64(1.5)));
        store.Add(Atom.New("reading", Constant.Float64(2.5)));
        List<Clause> program =
        [
            EngineSemiClause("below_two(X) :- reading(X), :float:lt(X, 2.0)."),
            EngineSemiClause("at_most_two(X) :- reading(X), :float:le(X, 2.0)."),
            EngineSemiClause("two_le(X) :- reading(X), :float:le(2.0, X)."),
            EngineSemiClause("above_two(X) :- reading(X), :float:gt(X, 2.0)."),
            EngineSemiClause("at_least_two(X) :- reading(X), :float:ge(X, 2.0)."),
        ];
        EngineSemiAnalyzeAndEval(program, store);
        Atom[] expected =
        [
            EngineSemiAtom("below_two(1.5)"),
            EngineSemiAtom("at_most_two(1.5)"),
            EngineSemiAtom("two_le(2.5)"),
            EngineSemiAtom("above_two(2.5)"),
            EngineSemiAtom("at_least_two(2.5)"),
        ];
        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void ListMapStruct()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> program =
        [
            // List
            EngineSemiClause("bar(1)."),
            EngineSemiClause("foo(X) :- bar(Y), X = [Y]."),
            EngineSemiClause("baz(Y) :- X = [0,1,2], Y = fn:list:get(X, 1)."),
            // Map
            EngineSemiClause("""bar_map([ "foo" : /foo, "bar": /bar ])."""),
            EngineSemiClause("""bar_map([ "foo" : /hoo, "bar": /zar ])."""),
            EngineSemiClause("""bar_entry(Y, Z) :- bar_map(X), :match_entry(X, "foo", Y), :match_entry(X, "bar", Z)."""),
            // Struct
            EngineSemiClause("""bar_struct({ /foo : 1, /bar : "barbar"})."""),
            EngineSemiClause("bar_extracted(Y, Z) :- bar_struct(X), :match_field(X, /foo, Y), :match_field(X, /bar, Z)."),
        ];

        EngineSemiAnalyzeAndEval(program, store);

        Atom[] expected =
        [
            Atom.New("foo", Constant.List([Constant.Number(1)])),
            EngineSemiAtom("baz(1)"),
            EngineSemiAtom("bar_entry(/foo, /bar)"),
            EngineSemiAtom("bar_entry(/hoo, /zar)"),
            Atom.New("bar_extracted", Constant.Number(1), Constant.String("barbar")),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void Transform()
    {
        var store = new SimpleInMemoryStore();
        Atom[] facts =
        [
            EngineSemiAtom("node(/a)"),
            EngineSemiAtom("node(/b)"),
            EngineSemiAtom("node(/c)"),
            EngineSemiAtom("node(/d)"),
            EngineSemiAtom("edge(/a,/b)"),
            EngineSemiAtom("edge(/b,/c)"),
            EngineSemiAtom("edge(/c,/d)"),
            EngineSemiAtom("label(/a, 100)"),
            EngineSemiAtom("label(/b, 20)"),
            EngineSemiAtom("label(/c, 50)"),
            EngineSemiAtom("label(/d, 500)"),
            EngineSemiAtom("decompose_pair(1, 2)"),
            Atom.New("decompose_cons", Constant.Number(1), Constant.ListNil),
            EngineSemiAtom("decompose_nil()"),
        ];
        foreach (Atom fact in facts)
        {
            store.Add(fact);
        }
        List<Clause> program =
        [
            EngineSemiClause("""
                max_inner(Max, fn:pair(1,2)) :-
                    node(Y), edge(X, Y), edge(Y, _), label(Y, N)
                    |> do fn:group_by(), let Max = fn:max(N).
                """),
        ];
        EngineSemiAnalyzeAndEval(program, store);

        Atom wantAtom = EngineSemiEvalAtom("max_inner(50, fn:pair(1,2))");
        Assert.True(store.Contains(wantAtom), $"expected fact {wantAtom} in store {store}");

        foreach (PredicateSym p in store.ListPredicates())
        {
            foreach (Atom a in store.GetFacts(Atom.NewQuery(p)))
            {
                foreach (BaseTerm arg in a.Args)
                {
                    Assert.True(arg is Constant, $"found non constant {arg} {arg.GetType()} in atom {a}");
                }
            }
        }
    }

    [Fact]
    public void CreatedFactLimit()
    {
        var store = new SimpleInMemoryStore();
        for (int i = 0; i < 1000; i++)
        {
            store.Add(EngineSemiAtom($"other_node({i})"));
        }
        for (int i = 0; i < 10; i++)
        {
            store.Add(EngineSemiAtom($"node({i})"));
        }

        List<Clause> program =
        [
            EngineSemiClause("node_square(X,Y) :- node(X), node(Y)."),
        ];
        EngineSemiAnalyzeAndEval(program, store, EngineStatic.WithCreatedFactLimit(200));

        program =
        [
            EngineSemiClause("node_cube(X,Y,Z) :- node(X), node(Y), node(Z)."),
        ];
        int startCount = store.EstimateFactCount();
        Assert.Throws<MangleException>(() =>
            EngineSemiAnalyzeAndEval(program, store, EngineStatic.WithCreatedFactLimit(500)));
        int maxSize = startCount + 600;
        Assert.False(store.EstimateFactCount() > maxSize,
            $"fact size limit is not effective enough got {store.EstimateFactCount()} facts > {maxSize}");

        var multipleClauses = new List<Clause>();
        for (int i = 0; i < 100; i++)
        {
            multipleClauses.Add(EngineSemiClause($"node_square_{i}(X,Y) :- node(X), node(Y)."));
        }

        startCount = store.EstimateFactCount();
        Assert.Throws<MangleException>(() =>
            EngineSemiAnalyzeAndEval(multipleClauses, store, EngineStatic.WithCreatedFactLimit(500)));
        maxSize = startCount + 600;
        Assert.False(store.EstimateFactCount() > maxSize,
            $"fact size limit is not effective enough got {store.EstimateFactCount()} facts > {maxSize}");
    }

    [Fact]
    public void TransformPartsExplosion()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> program =
        [
            // The 'component(Subpart, Part, Quantity)' relation expresses that
            //    <Quantity> units of <SubPart> go directly into one unit of <Part>.
            EngineSemiClause("component(1, 5, 9)."),
            EngineSemiClause("component(2, 5, 7)."),
            EngineSemiClause("component(3, 5, 2)."),
            EngineSemiClause("component(2, 6, 12)."),
            EngineSemiClause("component(3, 6, 3)."),
            EngineSemiClause("component(4, 7, 1)."),
            EngineSemiClause("component(6, 7, 1)."),
            // The `transitive(DescPart, Part, Quantity, Path)` relation
            // expresses that <Quantity> units of <DescPart> go overall into one
            // unit of <Part> along a dependency path <Path>
            EngineSemiClause("transitive(DescPart, Part, Quantity, []) :- component(DescPart, Part, Quantity)."),
            EngineSemiClause("""
                transitive(DescPart, Part, Quantity, Path) :-
                    component(SubPart, Part, DirectQuantity),
                    transitive(DescPart, SubPart, DescQuantity, SubPath)
                    |> let Quantity = fn:mult(DirectQuantity, DescQuantity),
                       let Path = fn:list:cons(SubPart, SubPath).
                """),
            // The `full(DescPart, Part, Quantity) relation expresses that <Quantity>
            // units of <DescPart> go overall into one unit of <Part>.
            EngineSemiClause("""
                full(DescPart, Part, Sum) :-
                    transitive(DescPart, Part, Quantity, Path)
                    |> do fn:group_by(DescPart, Part), let Sum = fn:sum(Quantity).
                """),
        ];
        EngineSemiAnalyzeAndEval(program, store);
        Atom transitiveAtom = EngineSemiEvalAtom("transitive(2,7,12,[6])");
        Atom[] expected =
        [
            transitiveAtom,
            EngineSemiAtom("full(2,7,12)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void TransformFib()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> program =
        [
            EngineSemiClause("fib(0, 1)."),
            EngineSemiClause("fib(1, 1)."),
            EngineSemiClause("num(1)."),
            EngineSemiClause("num(2)."),
            EngineSemiClause("num(3)."),
            EngineSemiClause("num(4)."),
            EngineSemiClause("num(5)."),
            EngineSemiClause("fib(I, O) :- num(I), fib(fn:minus(I, 1), M), fib(fn:minus(I, 2), N) |> let O = fn:plus(M, N)."),
        ];
        EngineSemiAnalyzeAndEval(program, store);
        Atom[] expected =
        [
            EngineSemiAtom("fib(2,2)"),
            EngineSemiAtom("fib(3,3)"),
            EngineSemiAtom("fib(4,5)"),
            EngineSemiAtom("fib(5,8)"),
        ];

        foreach (Atom fact in expected)
        {
            Assert.True(store.Contains(fact), $"expected fact {fact} in store {store}");
        }
    }

    [Fact]
    public void EmptyArrayProgram()
    {
        var store = new SimpleInMemoryStore();
        List<Clause> program =
        [
            EngineSemiClause("a_list([])."),
        ];
        EngineSemiAnalyzeAndEval(program, store);

        Atom goal = EngineSemiAtom("a_list(A)");
        var facts = new Dictionary<ulong, Atom>();
        foreach (Atom storefact in store.GetFacts(goal))
        {
            MangleUnionFind subst;
            try
            {
                subst = MangleUnionFind.UnifyTerms(goal.Args, storefact.Args);
            }
            catch (MangleException)
            {
                continue;
            }
            var fact = (Atom)goal.ApplySubst(subst);
            facts[fact.Hash()] = fact;
        }
        Assert.Single(facts);
    }

    [Theory]
    [InlineData("bar([0,1,2]).\n\t\t\t  baz(Y) :- bar(X), |> let Y = fn:max(X).", "baz(2)")]
    [InlineData(" baz(Y) :- X = [0,1,2], Y = fn:max(X).", "baz(2)")]
    [InlineData("baz(Y) :- X = [0,1,2], |> let Y = fn:max(X).", "baz(2)")]
    public void TransformMax(string program, string want)
    {
        var store = new SimpleInMemoryStore();
        SourceUnit u = EngineSemiUnit(program);
        EngineSemiAnalyzeAndEval(u.Clauses, store);
        Atom wantAtom = EngineSemiAtom(want);
        Assert.True(store.Contains(wantAtom), $"expected fact {wantAtom} in store {store}");
    }

    [Theory]
    [InlineData("baz(Y) :- X = [0,1,2], Y = fn:list:get(1).", "wrong arity")]
    [InlineData("baz(Y) :- X = [0,1,2], Y = fn:collect(1).", "unknown function fn:collect")]
    [InlineData("num(1).\n\t\t\t\tnum(2).\n\t\t\t\tfib(I, O) :- fib(fn:minus(I, 1), M), fib(fn:minus(I, 2), N), num(I) |> let O = fn:plus(M, N).", "evaluation produced something that is not a value")]
    public void TransformErrors(string program, string wantErr)
    {
        SourceUnit u = EngineSemiUnit(program);
        var store = new SimpleInMemoryStore();
        MangleException ex = Assert.Throws<MangleException>(() => EngineSemiAnalyzeAndEval(u.Clauses, store));
        Assert.Contains(wantErr, ex.Message);
    }

    public static IEnumerable<object[]> EngineSemiFunctionEvalCases()
    {
        yield return ["fun(O) :- one(I) |> let O = fn:div().", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:div(I).", "fun(1)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:div(0).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:div(2).", "fun(0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:div(1, 2).", "fun(0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:div(10, 2, 2).", "fun(2)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:div(1.0, 2).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(7, 3).", "fun(1)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(-7, 3).", "fun(-1)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(6, 3).", "fun(0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(7, 0).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(7).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:mod(7.0, 3).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:mult().", "fun(1)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mult(2).", "fun(2)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mult(1, 2).", "fun(2)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:mult(1.0, 2).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:plus().", "fun(0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:plus(2).", "fun(2)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:plus(1, 2).", "fun(3)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:plus(1.0, 2).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:minus().", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:minus(2).", "fun(-2)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:minus(1, 2).", "fun(-1)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:minus(1.0, 2).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:float:div().", null!, true];
        yield return ["fun(O) :- f_one(I) |> let O = fn:float:div(I).", "fun(1.0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:div(0.0).", null!, true];
        yield return ["fun(O) :- one(I) |> let O = fn:float:div(2).", "fun(0.5)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:div(1, 2).", "fun(0.5)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:div(10, 2, 2.0).", "fun(2.5)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:mult().", "fun(1.0)", false];
        yield return ["fun(O) :- f_one(I) |> let O = fn:float:mult(I).", "fun(1.0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:mult(2).", "fun(2.0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:mult(1.5, 2).", "fun(3.0)", false];
        yield return ["fun(O) :- one(I) |> let O = fn:float:mult(0.5, 1.5, 2.0).", "fun(1.5)", false];
        yield return ["e(fn:min()).", null!, true];
        yield return ["e(fn:min(1)).", null!, true];
        yield return ["e(fn:min(1, 2)).", null!, true];
        yield return ["e(fn:min([1, 2])).", "e(1)", false];
        yield return ["e(fn:max()).", null!, true];
        yield return ["e(fn:max(1)).", null!, true];
        yield return ["e(fn:max(1, 2)).", null!, true];
        yield return ["e(fn:max([1, 2])).", "e(2)", false];
        yield return ["e(fn:float:min()).", null!, true];
        yield return ["e(fn:float:min(1.0)).", null!, true];
        yield return ["e(fn:float:min(1.1, 2.2)).", null!, true];
        yield return ["e(fn:float:min([1.1, 2])).", null!, true];
        yield return ["e(fn:float:min([1.1, 2.2])).", "e(1.1)", false];
        yield return ["e(fn:float:max()).", null!, true];
        yield return ["e(fn:float:max(1.0)).", null!, true];
        yield return ["e(fn:float:max(1.1, 2.2)).", null!, true];
        yield return ["e(fn:float:max([1.1, 2])).", null!, true];
        yield return ["e(fn:float:max([1.1, 2.2])).", "e(2.2)", false];
        yield return ["e(fn:sum()).", null!, true];
        yield return ["e(fn:sum(1)).", null!, true];
        yield return ["e(fn:sum(1, 2)).", null!, true];
        yield return ["e(fn:sum([1, 2.2])).", null!, true];
        yield return ["e(fn:sum([1, 2])).", "e(3)", false];
        yield return ["e(fn:float:sum()).", null!, true];
        yield return ["e(fn:float:sum(1.1)).", null!, true];
        yield return ["e(fn:float:sum(1.1, 3.3)).", null!, true];
        yield return ["e(fn:float:sum([1, 3.3])).", null!, true];
        yield return ["e(fn:float:sum([1.1, 3.3])).", "e(4.4)", false];
        yield return ["e(fn:list:append()).", null!, true];
        yield return ["e(fn:list:append(1)).", null!, true];
        yield return ["e(fn:list:append(1, 2)).", null!, true];
        yield return ["e(fn:list:append(1, 2, 3)).", null!, true];
        yield return ["e(fn:list:append([1, 2], 3)).", "e([1, 2, 3])", false];
        yield return ["e(fn:list:contains()).", null!, true];
        yield return ["e(fn:list:contains(1)).", null!, true];
        yield return ["e(fn:list:contains(1, 2)).", null!, true];
        yield return ["e(fn:list:contains(1, 2, 3)).", null!, true];
        yield return ["e(fn:list:contains([1, 2], 2)).", "e(/true)", false];
        yield return ["e(fn:list:cons()).", null!, true];
        yield return ["e(fn:list:cons(1)).", null!, true];
        yield return ["e(fn:list:cons(1, [2])).", "e([1,2])", false];
        yield return ["e(fn:list:cons(1, 2)).", null!, true];
        yield return ["e(fn:list:cons(1, 2, 3)).", null!, true];
        yield return ["e(fn:pair()).", null!, true];
        yield return ["e(fn:pair(1)).", null!, true];
        yield return ["e(fn:pair(1, [2])).", "e(fn:pair(1,[2]))", false];
        yield return ["e(fn:pair(1, 2)).", "e(fn:pair(1,2))", false];
        yield return ["e(fn:pair(1, 2, 3)).", null!, true];
        yield return ["e(fn:list:len()).", null!, true];
        yield return ["e(fn:list:len(1)).", null!, true];
        yield return ["e(fn:list:len(1, 2)).", null!, true];
        yield return ["e(fn:list:len(1, 2, 3)).", null!, true];
        yield return ["e(fn:list:len([1, 2])).", "e(2)", false];
        yield return ["e(fn:list()).", "e([])", false];
        yield return ["e(fn:list(1)).", "e([1])", false];
        yield return ["e(fn:list(1, \"x\")).", "e([1, 'x'])", false];
        yield return ["e(fn:tuple()).", null!, true];
        yield return ["e(fn:tuple(1)).", "e(1)", false];
        yield return ["e(fn:tuple(1, 2)).", "e(fn:tuple(1, 2))", false];
        yield return ["e(fn:tuple(1, 2, 3)).", "e(fn:tuple(1, fn:tuple(2, 3)))", false];
        yield return ["e(fn:tuple(1, 2, 3,4)).", "e(fn:tuple(1, fn:tuple(2, fn:tuple(3,4))))", false];
        yield return ["e(fn:number:to_string()).", null!, true];
        yield return ["e(fn:number:to_string(1, 2)).", null!, true];
        yield return ["e(fn:number:to_string(1.1)).", null!, true];
        yield return ["e(fn:number:to_string(1)).", "e('1')", false];
        yield return ["e(S):- S = fn:number:to_string(1).", "e('1')", false];
        yield return ["e(S):- S = fn:float64:to_string(1.0).", "e('1')", false];
        yield return ["e(fn:name:to_string()).", null!, true];
        yield return ["e(fn:name:to_string(/a, /b)).", null!, true];
        yield return ["e(fn:name:to_string(1)).", null!, true];
        yield return ["e(fn:name:to_string(/abc)).", "e('/abc')", false];
        yield return ["e(S):- S = fn:name:to_string(/abc).", "e('/abc')", false];
        yield return ["e(S):- S = fn:name:to_string('some string').", null!, true];
        yield return ["e(fn:string:concat()).", "e('')", false];
        yield return ["e(fn:string:concat('a', 'b')).", "e('ab')", false];
        yield return ["e(S):- S = fn:string:concat('a', 'b').", "e('ab')", false];
        yield return ["e(fn:string:concat([1, 2])).", null!, true];
        yield return ["a(/abc). a(/def). e(S):- a(A), S = fn:name:to_string(A), :string:contains(S, \"ab\").", "e('/abc')", false];
        yield return ["e(fn:list:get()).", null!, true];
        yield return ["e(fn:list:get([])).", null!, true];
        yield return ["e(fn:list:get([1, 2], 'a')).", null!, true];
        yield return ["e(fn:list:get(1, 2)).", null!, true];
        yield return ["e(fn:list:get([1, 2], 1)).", "e(2)", false];
        yield return ["e(fn:list:get([1, 2], 5)).", null!, true];
        yield return ["e(fn:map(0, 1)).", "e(fn:map(0, 1))", false];
        yield return ["e(fn:map(0)).", null!, true];
        yield return ["e(fn:map:get()).", null!, true];
        yield return ["e(fn:map:get(1)).", null!, true];
        yield return ["e(fn:map:get(fn:map(1, 2), 1)).", "e(2)", false];
        yield return ["e(fn:struct(0, 1)).", "e(fn:struct(0, 1))", false];
        yield return ["e(fn:struct(0)).", null!, true];
        yield return ["e(fn:struct:get()).", null!, true];
        yield return ["e(fn:struct:get(1)).", null!, true];
        yield return ["e(fn:struct:get(fn:struct(1, 2), 1)).", "e(2)", false];
    }

    [Theory]
    [MemberData(nameof(EngineSemiFunctionEvalCases))]
    public void FunctionEval(string program, string? want, bool wantErr)
    {
        var store = new SimpleInMemoryStore();
        SourceUnit u = EngineSemiUnit(program);
        List<Clause> clauses =
        [
            .. u.Clauses,
            EngineSemiClause("one(1)."),
            EngineSemiClause("f_one(1.0)."),
        ];
        if (wantErr)
        {
            Assert.Throws<MangleException>(() => EngineSemiAnalyzeAndEval(clauses, store));
            return;
        }
        EngineSemiAnalyzeAndEval(clauses, store);
        Atom expected = EngineSemiEvalAtom(want!);
        Assert.True(store.Contains(expected), $"expected fact {expected} in store {store}");
    }

    private sealed class EngineSemiExtImpl : IExternalPredicateCallback
    {
        public int Called1;
        public int Called2;
        public List<List<Term>> Pushdowns = [];
        public int Called3;
        public IReadOnlyList<BaseTerm> Filters = [];

        public bool ShouldPushdown() => true;

        public bool ShouldQuery(
            IReadOnlyList<Constant> inputs, IReadOnlyList<BaseTerm> filters, IReadOnlyList<Term> pushdown)
        {
            if (inputs[0].Equals(Constant.Number(1)))
            {
                Called1++;
                return true;
            }
            if (inputs[0].Equals(Constant.Number(2)))
            {
                Called2++;
                Pushdowns.Add(pushdown.ToList());
            }
            if (inputs[0].Equals(Constant.Number(3)))
            {
                Called3++;
                Filters = filters.ToList();
                return true;
            }
            return false;
        }

        public void ExecuteQuery(
            IReadOnlyList<Constant> inputs,
            IReadOnlyList<BaseTerm> filters,
            IReadOnlyList<Term> pushdown,
            Action<IReadOnlyList<BaseTerm>> callback)
        {
            if (inputs[0].Equals(Constant.Number(1)))
            {
                callback([Constant.String("ExecuteQuery(1)")]);
            }
            if (inputs[0].Equals(Constant.Number(3)) &&
                filters.Count == 1 &&
                filters[0].Equals(Constant.String("MatchMe")))
            {
                callback([filters[0]]);
            }
        }
    }

    [Fact]
    public void EvalExternal()
    {
        SourceUnit u = EngineSemiUnit("""
            Decl testExt(X, Y)
              descr [
                  external(),
                  mode('+', '-'),
                ]
                bound [ /number, /string ]
            .

            foo(Z) :- testExt(1, Y), Z = Y.
            bar() :- testExt(2, Filter), :string:contains(Filter, 'Filter').
            notexist() :- testExt(1, _), testExt(2, _).
            withfilter() :- testExt(3, 'MatchMe').
            """);
        Atom stringContainsSubgoal = EngineSemiAtom(":string:contains(Filter, 'Filter')");

        var store = new SimpleInMemoryStore();
        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(
            new SourceUnit(u.Decls, u.Clauses), EngineSemiAsMap(store.ListPredicates()));
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });
        var extImpl = new EngineSemiExtImpl();
        EvalOption opt = EngineStatic.WithExternalPredicates(
            new Dictionary<PredicateSym, IExternalPredicateCallback>
            {
                [new PredicateSym("testExt", 2)] = extImpl,
            });
        EngineStatic.EvalStratifiedProgramWithStats(
            programInfo, strata, predToStratum, store, opt, EngineStatic.WithDeterministicOrder());

        Assert.Equal(1, extImpl.Called1);
        Assert.Equal(2, extImpl.Called2);
        bool foundPushdown = extImpl.Pushdowns.Any(pd =>
            pd.Count == 1 && pd[0].Equals(stringContainsSubgoal));
        Assert.True(foundPushdown,
            $"expected at least one ShouldQuery(testExt(2)) call with pushdown [{stringContainsSubgoal}], got {extImpl.Pushdowns}");
        Assert.Equal(1, extImpl.Called3);
        Assert.True(extImpl.Filters[0].Equals(Constant.String("MatchMe")),
            $"expected ShouldQuery(testExt(3)) to be called with filter 'MatchMe', was {extImpl.Filters[0]}");
        Assert.True(store.Contains(EngineSemiAtom("foo('ExecuteQuery(1)')")),
            $"expected fact foo('ExecuteQuery(1)') in store {store}");
        Assert.True(store.Contains(EngineSemiAtom("testExt(3, 'MatchMe')")),
            $"expected fact testExt(3, 'MatchMe') in store {store}");
        Assert.True(store.Contains(EngineSemiAtom("testExt(1, 'ExecuteQuery(1)')")),
            $"expected fact testExt(1, 'ExecuteQuery(1)') in store {store}");
        Assert.True(store.Contains(EngineSemiAtom("withfilter()")),
            $"expected fact withfilter() in store {store}");
        Assert.Equal(4, store.EstimateFactCount());
    }

    // Checks that an external predicate whose input position is supplied by a
    // variable bound in an earlier premise is evaluated correctly.
    [Fact]
    public void EvalExternalInputFromPremise()
    {
        SourceUnit u = EngineSemiUnit("""
            Decl testExt(X, Y)
              descr [
                  external(),
                  mode('+', '-'),
                ]
                bound [ /number, /string ]
            .

            # seed/1 binds X before testExt consumes it as an input argument.
            foo(Z) :- seed(X), testExt(X, Y), Z = Y.
            """);

        var store = new SimpleInMemoryStore();
        store.Add(EngineSemiAtom("seed(1)"));

        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(
            new SourceUnit(u.Decls, u.Clauses), EngineSemiAsMap(store.ListPredicates()));
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });
        var extImpl = new EngineSemiExtImpl();
        EvalOption opt = EngineStatic.WithExternalPredicates(
            new Dictionary<PredicateSym, IExternalPredicateCallback>
            {
                [new PredicateSym("testExt", 2)] = extImpl,
            });
        EngineStatic.EvalStratifiedProgramWithStats(
            programInfo, strata, predToStratum, store, opt, EngineStatic.WithDeterministicOrder());

        Assert.Equal(1, extImpl.Called1);
        Assert.True(store.Contains(EngineSemiAtom("foo('ExecuteQuery(1)')")),
            $"expected fact foo('ExecuteQuery(1)') in store {store}");
    }

    [Theory]
    [InlineData("fun(O) :- one(I)|> let O = fn:div(I).", "fun(1)", false)]
    [InlineData("fun(O) :- zero(Z)|> let O = fn:div(Z).", "", true)]
    [InlineData("fun(O) :- one(I) |> let O = fn:div(I, 2).", "fun(0)", false)]
    [InlineData("fun(O) :- one(I) |> let O = fn:div(2, I).", "fun(2)", false)]
    public void Functions(string program, string want, bool wantErr)
    {
        var store = new SimpleInMemoryStore();
        SourceUnit u = EngineSemiUnit(program);
        List<Clause> clauses =
        [
            .. u.Clauses,
            EngineSemiClause("zero(0)."),
            EngineSemiClause("one(1)."),
            EngineSemiClause("two(2)."),
        ];
        if (wantErr)
        {
            Assert.Throws<MangleException>(() => EngineSemiAnalyzeAndEval(clauses, store));
            return;
        }
        EngineSemiAnalyzeAndEval(clauses, store);
        Atom expected = EngineSemiAtom(want);
        Assert.True(store.Contains(expected), $"expected fact {expected} in store {store}");
    }
}
