using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.Provenance;
using Xunit;
using P = Mangle.Parse.Parser;
using Prov = Mangle.Provenance.Provenance;

namespace Mangle.Tests;

/// <summary>
/// Ports of the Go test suites in provenance/reorder_test.go and
/// provenance/stableorder_test.go.
/// </summary>
public class ProvenanceExtraTests
{
    // ------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------

    private sealed record ProvExtraEnv(ProgramInfo Info, SimpleInMemoryStore Store, MemoryRecorder Recorder);

    /// <summary>
    /// Parses, analyzes and evaluates source with a MemoryRecorder attached and
    /// returns the program info, store and recorder.
    /// </summary>
    private static ProvExtraEnv ProvExtraBuildEvalRec(string source)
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
        var recorder = new MemoryRecorder();
        Mangle.Engine.Engine.EvalStratifiedProgramWithStats(info, strata, predToStratum, store,
            o => o.Recorder = recorder);
        return new ProvExtraEnv(info, store, recorder);
    }

    private static Atom ProvExtraMustAtom(string text) => P.ParseAtom(text);

    // ------------------------------------------------------------------
    // provenance/reorder_test.go
    // ------------------------------------------------------------------

    /// <summary>
    /// Evaluates source with a recorder and returns, for every derived fact, the
    /// IDs of its proofs and the rules they show.
    /// </summary>
    private static Dictionary<string, string> ProvExtraProofsOf(string source, params EvalOption[] options)
    {
        SourceUnit unit = P.Unit(source);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        var store = new SimpleInMemoryStore();
        var recorder = new MemoryRecorder();
        EvalOption[] all = [.. options, o => o.Recorder = recorder];
        Stats stats = Mangle.Engine.Engine.EvalProgramWithStats(info, store, all);
        if (options.Length > 0 && stats.PremiseOrders.Count == 0)
        {
            throw new InvalidOperationException(
                "no rule was reordered: the test needs a rule written in a poor order");
        }

        var proofs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (PredicateSym pred in info.IdbPredicates)
        {
            foreach (Atom fact in store.GetFacts(Atom.NewQuery(pred)))
            {
                List<ProofNode> nodes;
                try
                {
                    nodes = MemoryRecorder.BuildFromRecording(recorder, store, fact, new ExplainOptions());
                }
                catch (MangleException e)
                {
                    throw new InvalidOperationException(
                        $"BuildFromRecording({fact}): {e.Message}", e);
                }
                List<string> parts = nodes
                    .Select(n => n.ID + " " + (n.Rule?.ToString() ?? string.Empty))
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToList();
                proofs[fact.ToString()] = string.Join("; ", parts);
            }
        }
        return proofs;
    }

    /// <summary>
    /// Reordering premises changes how a rule is evaluated, not what it means:
    /// the proofs show each rule as written, and are the same.
    /// </summary>
    [Fact]
    public void PremiseReorderingKeepsProofs()
    {
        const string source = """
            a(1). a(2). a(3). b(1). b(2). b(3). link(1, 2). link(2, 3). bad(3).
            start(1). edge(1, 2). edge(2, 3). edge(3, 4). edge(1, 3).
            r(X, Y) :- a(X), b(Y), link(X, Y).
            s(X, Y) :- a(X), b(Y), link(X, Y), !bad(X).
            reach(X) :- start(X).
            reach(Z) :- reach(X), edge(Y, Z), edge(X, Y).
            """;
        Dictionary<string, string> written = ProvExtraProofsOf(source);
        Dictionary<string, string> reordered =
            ProvExtraProofsOf(source, Mangle.Engine.Engine.WithPremiseReordering());
        Assert.NotEmpty(written);
        foreach ((string fact, string want) in written)
        {
            string got = reordered.GetValueOrDefault(fact, string.Empty);
            Assert.True(got == want, $"proofs of {fact}:\nreordered: {got}\nwritten:   {want}");
        }
        Assert.True(reordered.Count == written.Count,
            $"reordered derived {reordered.Count} facts, written {written.Count}");
    }

    // ------------------------------------------------------------------
    // provenance/stableorder_test.go
    // ------------------------------------------------------------------

    /// <summary>
    /// The store hands facts to the engine in map order, so p(0)'s five
    /// derivations are recorded in a different order from run to run. EventsFor
    /// must return them in the same order every time: by the facts they rest on.
    /// </summary>
    [Fact]
    public void AlternativeDerivationsComeInAStableOrder()
    {
        const string source = """
            a(1). a(2). a(3). a(4). a(5).
            p(0) :- a(X).
            """;
        const string want = "a(1) a(2) a(3) a(4) a(5)";
        Atom goal = ProvExtraMustAtom("p(0)");
        for (int run = 0; run < 50; run++)
        {
            ProvExtraEnv env = ProvExtraBuildEvalRec(source);
            List<string> got = env.Recorder.EventsFor(goal)
                .Select(ev => ev.PremiseFacts[0].ToString())
                .ToList();
            string g = string.Join(" ", got);
            Assert.True(g == want, $"run {run}: derivations of p(0) rest on {g}, want {want}");
        }
    }

    /// <summary>
    /// Derivations by different rules come in rule order. p(1) is derived first
    /// by the rule from start (in the first round) and later by the rule from q,
    /// but the rule from q sorts first.
    /// </summary>
    [Fact]
    public void AlternativeDerivationsAreOrderedByRule()
    {
        const string source = """
            start(1).
            q(X) :- start(X).
            p(X) :- start(X).
            p(X) :- q(X).
            """;
        ProvExtraEnv env = ProvExtraBuildEvalRec(source);
        List<string> got = env.Recorder.EventsFor(ProvExtraMustAtom("p(1)"))
            .Select(ev => ev.Rule.ToString())
            .ToList();
        string[] want = ["p(X) :- q(X).", "p(X) :- start(X)."];
        Assert.True(string.Join("\n", got) == string.Join("\n", want),
            $"derivations of p(1) by [{string.Join(", ", got)}], want [{string.Join(", ", want)}]");
    }

    /// <summary>
    /// c(2) is derived from two groups, and each group's input facts also arrive
    /// in map order. The groups must still come in the same order every time.
    /// </summary>
    [Fact]
    public void AlternativeAggregatesComeInAStableOrder()
    {
        const string source = """
            a(1, 7). a(3, 7). a(2, 8). a(4, 8).
            c(N) :- a(X, Y) |> do fn:group_by(Y), let N = fn:count().
            """;
        const string want = "7 8";
        Atom goal = ProvExtraMustAtom("c(2)");
        for (int run = 0; run < 100; run++)
        {
            ProvExtraEnv env = ProvExtraBuildEvalRec(source);
            List<string> got = env.Recorder.EventsFor(goal)
                .Select(ev => ev.GroupKey[0].ToString())
                .ToList();
            string g = string.Join(" ", got);
            Assert.True(g == want, $"run {run}: derivations of c(2) from groups {g}, want {want}");
        }
    }

    /// <summary>
    /// p(10) is derived from five rows of a let-transform, which come from the
    /// store in map order. They must come in the same order every time: by their
    /// bindings.
    /// </summary>
    [Fact]
    public void AlternativeLetRowsComeInAStableOrder()
    {
        const string source = """
            a(1, 10). a(2, 10). a(3, 10). a(4, 10). a(5, 10).
            p(N) :- a(X, Y) |> let N = fn:mult(Y, 1).
            """;
        const string want = "1 2 3 4 5";
        Atom goal = ProvExtraMustAtom("p(10)");
        var x = new Variable("X");
        for (int run = 0; run < 100; run++)
        {
            ProvExtraEnv env = ProvExtraBuildEvalRec(source);
            List<string> got = env.Recorder.EventsFor(goal)
                .Select(ev => ev.Row!.Get(x)!.ToString()!)
                .ToList();
            string g = string.Join(" ", got);
            Assert.True(g == want,
                $"run {run}: derivations of p(10) from rows with X = {g}, want {want}");
        }
    }
}
