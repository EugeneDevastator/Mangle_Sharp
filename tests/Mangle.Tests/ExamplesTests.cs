using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class ExamplesTests
{
    private static string ExamplesDir => Path.Combine(AppContext.BaseDirectory, "examples");

    private static string ReadExample(string name) => File.ReadAllText(Path.Combine(ExamplesDir, name));

    private static (ProgramInfo Info, TemporalStore Store, List<TemporalFact> Facts) RunTemporal(string program)
    {
        SourceUnit unit = P.Unit(program);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        var store = new TemporalStore();
        var adapter = new TemporalFactStoreAdapter(store);
        Mangle.Engine.Engine.EvalProgramWithStats(info, adapter, Mangle.Engine.Engine.WithTemporalStore(store));
        return (info, store, store.GetAllFacts(null).ToList());
    }

    private static bool ContainsFact(IReadOnlyList<TemporalFact> facts, string prefix) =>
        facts.Any(f => f.Atom.ToString().Contains(prefix, StringComparison.Ordinal));

    private static void VerifyInterval(IReadOnlyList<TemporalFact> facts, string prefix, string start, string end)
    {
        bool found = facts.Any(f =>
            f.Atom.ToString().Contains(prefix, StringComparison.Ordinal) &&
            f.Interval.Start.Time().ToString("yyyy-MM-dd") == start &&
            f.Interval.End.Time().ToString("yyyy-MM-dd") == end);
        Assert.True(found, $"Expected {prefix} with interval [{start}, {end}]");
    }

    [Fact]
    public void TemporalGraphIntervals()
    {
        (_, _, List<TemporalFact> facts) = RunTemporal(ReadExample("temporal_graph_intervals.mg"));

        foreach (string want in new[]
                 {
                     "reachable(/a,/b)", "reachable(/b,/c)", "reachable(/c,/d)",
                     "reachable(/a,/c)", "reachable(/b,/d)",
                 })
        {
            Assert.True(ContainsFact(facts, want), $"Missing expected fact {want}");
        }

        VerifyInterval(facts, "reachable(/a,/c)", "2024-01-05", "2024-01-10");
        VerifyInterval(facts, "reachable(/b,/d)", "2024-01-12", "2024-01-15");
        Assert.False(ContainsFact(facts, "reachable(/a,/d)"));
    }

    [Fact]
    public void TemporalGraphPoints()
    {
        (_, _, List<TemporalFact> facts) = RunTemporal(ReadExample("temporal_graph_points.mg"));
        VerifyInterval(facts, "reachable(/a,/c)", "2024-01-01", "2024-01-01");
        VerifyInterval(facts, "reachable(/a,/d)", "2024-01-02", "2024-01-02");
    }

    [Fact]
    public void TemporalSequence()
    {
        (_, _, List<TemporalFact> facts) = RunTemporal(ReadExample("temporal_sequence.mg"));
        Assert.True(ContainsFact(facts, "match(/u1)"));
        Assert.False(ContainsFact(facts, "match(/u2)"));
    }

    [Fact]
    public void AllNonTemporalExamplesEvaluate()
    {
        // flow_checking.mg is not accepted by the reference analyzer either:
        // its equality elimination rewrites `:match_field(...,/rhs,RhsVar), Var = RhsVar`
        // so that the output position is an already-bound variable.
        string[] knownReferenceLimitations = ["flow_checking.mg"];
        string[] examples = Directory.GetFiles(ExamplesDir, "*.mg")
            .Select(Path.GetFileName)
            .Where(n => n is not null && !n.Contains("temporal", StringComparison.Ordinal) &&
                        n != "example_type_error.mg" && !knownReferenceLimitations.Contains(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(examples);

        var failures = new List<string>();
        foreach (string example in examples)
        {
            try
            {
                SourceUnit unit = P.Unit(ReadExample(example));
                ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
                (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(
                    new StratifiableProgram
                    {
                        EdbPredicates = info.EdbPredicates,
                        IdbPredicates = info.IdbPredicates,
                        Rules = info.Rules,
                    });
                var store = new SimpleInMemoryStore();
                Mangle.Engine.Engine.EvalStratifiedProgramWithStats(info, strata, predToStratum, store);
                if (store.EstimateFactCount() == 0)
                {
                    failures.Add($"{example}: derived no facts");
                }
            }
            catch (MangleException e)
            {
                failures.Add($"{example}: {e.Message}");
            }
        }
        Assert.Empty(failures);
    }

    [Fact]
    public void TypeErrorExampleIsRejectedByBoundsChecking()
    {
        SourceUnit unit = P.Unit(ReadExample("example_type_error.mg"));
        Assert.Throws<MangleException>(() =>
            Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
    }
}
