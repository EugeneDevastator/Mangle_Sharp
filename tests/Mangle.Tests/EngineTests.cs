using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class EngineTests
{
    private sealed record RunResult(Stats Stats, SimpleInMemoryStore Store, ProgramInfo Info, ITemporalFactStore? Temporal);

    private static RunResult Run(string source, EvalOptions? options = null)
    {
        SourceUnit unit = P.Unit(source);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = info.EdbPredicates,
            IdbPredicates = info.IdbPredicates,
            Rules = info.Rules,
        });
        var store = new SimpleInMemoryStore();
        EvalOptions evalOptions = options ?? new EvalOptions();
        Stats stats = Mangle.Engine.Engine.EvalStratifiedProgramWithStats(info, strata, predToStratum, store,
            o =>
            {
                o.CreatedFactLimit = evalOptions.CreatedFactLimit;
                o.TotalFactLimit = evalOptions.TotalFactLimit;
                o.PredicateAllowList = evalOptions.PredicateAllowList;
                o.ExternalPredicates = evalOptions.ExternalPredicates;
                o.TemporalStore = evalOptions.TemporalStore;
                o.EvalTime = evalOptions.EvalTime;
                o.AddNowMarker = evalOptions.AddNowMarker;
                o.DeterministicOrder = evalOptions.DeterministicOrder;
                o.Recorder = evalOptions.Recorder;
                o.ReorderPremises = evalOptions.ReorderPremises;
            });
        return new RunResult(stats, store, info, evalOptions.TemporalStore);
    }

    private static HashSet<string> Facts(RunResult result, string pred)
    {
        PredicateSym? sym = result.Store.ListPredicates().FirstOrDefault(p => p.Symbol == pred);
        if (sym is null)
        {
            return [];
        }
        return result.Store.GetFacts(Atom.NewQuery(sym.Value)).Select(a => a.ToString()).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void TransitiveClosure()
    {
        RunResult result = Run("""
            edge(/a, /b).
            edge(/b, /c).
            edge(/c, /d).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """);
        HashSet<string> paths = Facts(result, "path");
        Assert.Contains("path(/a,/b)", paths);
        Assert.Contains("path(/a,/c)", paths);
        Assert.Contains("path(/a,/d)", paths);
        Assert.Contains("path(/b,/d)", paths);
        Assert.Contains("path(/c,/d)", paths);
        Assert.Equal(6, paths.Count);
    }

    [Fact]
    public void Negation()
    {
        RunResult result = Run("""
            foo(/a).
            foo(/b).
            foo(/c).
            bar(/a).
            bar(/b).
            notbar(X) :- foo(X), !bar(X).
            """);
        Assert.Equal(["notbar(/c)"], Facts(result, "notbar"));
    }

    [Fact]
    public void BuiltinsAndListMembers()
    {
        RunResult result = Run("""
            seen(/a).
            seen(/c).
            approved(X) :- seen(X), :list:member(X, [/a, /b]).
            is_member() :- :list:member(/a, [/a, /b]).
            smaller(X) :- seen(X), :string:contains("abc", "b").
            """);
        Assert.Equal(["approved(/a)"], Facts(result, "approved"));
        Assert.Equal(["is_member()"], Facts(result, "is_member"));
        Assert.Equal(2, Facts(result, "smaller").Count);
    }

    [Fact]
    public void MatchPredicates()
    {
        RunResult result = Run("""
            decompose_pair(Y, Z) :- :match_pair(fn:pair(1, 2), Y, Z).
            decompose_cons(Y, Z) :- :match_cons(fn:list:cons(1, []), Y, Z).
            decompose_nil() :- :match_nil([]).
            expanded(X) :- :list:member(X, [1, 2, 3]).
            """);
        Assert.Equal(["decompose_pair(1,2)"], Facts(result, "decompose_pair"));
        Assert.Equal(["decompose_cons(1,[])"], Facts(result, "decompose_cons"));
        Assert.Equal(["decompose_nil()"], Facts(result, "decompose_nil"));
        Assert.Equal(3, Facts(result, "expanded").Count);
    }

    [Fact]
    public void EqualityAndInequality()
    {
        RunResult result = Run("""
            node(/a).
            node(/b).
            node(/c).
            edge(/a, /b).
            edge(/b, /c).
            in_cycle_eq(X) :- node(X), edge(X, Y), X = Y.
            diff(X, Y) :- node(X), node(Y), X != Y.
            """);
        Assert.Empty(Facts(result, "in_cycle_eq"));
        Assert.Equal(6, Facts(result, "diff").Count);
    }

    [Fact]
    public void LetTransform()
    {
        RunResult result = Run("""
            num(1). num(2). num(3).
            next(X, Y) :- num(X) |> let Y = fn:plus(X, 1).
            """);
        Assert.Equal(["next(1,2)", "next(2,3)", "next(3,4)"], Facts(result, "next"));
    }

    [Fact]
    public void Aggregation()
    {
        RunResult result = Run("""
            num(1). num(2). num(3).
            total(N) :- num(X) |> do fn:group_by(), let N = fn:sum(X).
            count(N) :- num(X) |> do fn:group_by(), let N = fn:count().
            """);
        Assert.Equal(["total(6)"], Facts(result, "total"));
        Assert.Equal(["count(3)"], Facts(result, "count"));
    }

    [Fact]
    public void GroupByCollectWithMultiplePremises()
    {
        RunResult result = Run("""
            attr("node", "name", 1, "description").
            attr("node", "other", 2, "description2").
            attrs(Node, Attrs) :- attr(Node, Name, Value, Description),
                Attr = fn:tuple(Name, Value, Description)
                |> do fn:group_by(Node), let Attrs = fn:collect(Attr).
            """);
        HashSet<string> attrs = Facts(result, "attrs");
        Assert.Single(attrs);
        Assert.Contains("attrs(\"node\",", attrs.First());
        Assert.Contains("\"name\"", attrs.First());
        Assert.Contains("\"other\"", attrs.First());
    }

    [Fact]
    public void ArithmeticFilters()
    {
        RunResult result = Run("""
            num(1). num(2). num(3).
            big(X) :- num(X), X > 1.
            even(X) :- num(X), fn:mod(X, 2) = 0.
            """);
        Assert.Equal(["big(2)", "big(3)"], Facts(result, "big"));
        Assert.Equal(["even(2)"], Facts(result, "even"));
    }

    [Fact]
    public void NaiveEngineMatches()
    {
        var store = new SimpleInMemoryStore();
        NaiveEngine.EvalProgramNaive(
        [
            P.ParseClause("edge(/a, /b)."),
            P.ParseClause("edge(/b, /c)."),
            P.ParseClause("path(X, Y) :- edge(X, Y)."),
            P.ParseClause("path(X, Z) :- edge(X, Y), path(Y, Z)."),
        ], store);
        var paths = store.GetFacts(Atom.NewQuery(new PredicateSym("path", 2))).Select(a => a.ToString()).ToHashSet();
        Assert.Equal(3, paths.Count);
        Assert.Contains("path(/a,/c)", paths);
    }

    [Fact]
    public void PremiseReorderingAvoidsCrossProduct()
    {
        RunResult result = Run("""
            node(/a).
            node(/b).
            node(/c).
            edge(/a, /b).
            reachable(X, Y) :- node(X), node(Y), edge(X, Y).
            """, new EvalOptions { ReorderPremises = true });

        Assert.Equal(["reachable(/a,/b)"], Facts(result, "reachable"));
        Assert.NotEmpty(result.Stats.PremiseOrders);
        PremiseOrder order = result.Stats.PremiseOrders[0];
        Assert.IsType<Atom>(order.Evaluated.Premises![0]);
        Assert.IsType<Atom>(order.Evaluated.Premises[1]);
        Assert.Equal("edge", ((Atom)order.Evaluated.Premises[1]).Predicate.Symbol);
        Assert.Equal("node", ((Atom)order.Evaluated.Premises[2]).Predicate.Symbol);
    }

    [Fact]
    public void PremiseReorderingKeepsWrittenOrderWhenDisabled()
    {
        RunResult result = Run("""
            node(/a).
            node(/b).
            edge(/a, /b).
            reachable(X, Y) :- node(X), node(Y), edge(X, Y).
            """);
        Assert.Empty(result.Stats.PremiseOrders);
        Assert.Equal(["reachable(/a,/b)"], Facts(result, "reachable"));
    }

    [Fact]
    public void CreatedFactLimit()
    {
        Assert.Throws<MangleException>(() => Run("""
            num(1). num(2). num(3).
            big(X) :- num(X).
            """, new EvalOptions { CreatedFactLimit = 1 }));
    }

    [Fact]
    public void TemporalReasoning()
    {
        var temporalStore = new TemporalStore();
        var options = new EvalOptions
        {
            TemporalStore = temporalStore,
            EvalTime = DateTimeOffset.Parse("2024-06-01T00:00:00Z"),
        };
        RunResult result = Run("""
            Decl link(X, Y) temporal bound [/name, /name].
            link(/a, /b)@[2024-01-01, 2024-12-31].
            reach(X, Y)@[T1, T2] :- link(X, Y)@[T1, T2].
            """, options);

        Atom reach = Atom.New("reach", Constant.Name("/a"), Constant.Name("/b"));
        Assert.True(temporalStore.ContainsAt(reach, DateTimeOffset.Parse("2024-06-01T00:00:00Z")));
        Assert.False(temporalStore.ContainsAt(reach, DateTimeOffset.Parse("2025-06-01T00:00:00Z")));
        Assert.Equal(2, temporalStore.EstimateFactCount());
    }
}
