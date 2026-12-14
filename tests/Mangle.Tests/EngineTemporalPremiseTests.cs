using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.UnionFind;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

/// <summary>
/// Ported from the Go engine tests temporal_test.go, temporal_integration_test.go,
/// premiseorder_test.go and premiseorder_random_test.go.
/// </summary>
public class EngineTemporalPremiseTests
{
    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static Atom EngineTPAtom(string pred, params BaseTerm[] args) =>
        new(new PredicateSym(pred, args.Length), args);

    private static DateTimeOffset EngineTPDate(int year, int month, int day) =>
        Timezones.Date(year, month, day);

    private static Interval EngineTPTime(DateTimeOffset start, DateTimeOffset end) =>
        TemporalHelpers.TimeInterval(start, end);

    private static TemporalOperator EngineTPDurationOp(
        TemporalOperatorType type, TimeSpan start, TimeSpan end) =>
        new(type, Interval.New(TemporalBound.FromDuration(start), TemporalBound.FromDuration(end)));

    private static int EngineTPTemporalCount(
        TemporalStore store, DateTimeOffset evalTime, Atom atom,
        TemporalOperator? op, Interval? interval = null)
    {
        var evaluator = new TemporalEvaluator(store, evalTime);
        var tl = new TemporalLiteral(atom, op, interval);
        return evaluator.EvalTemporalLiteral(tl, MangleUnionFind.New()).Count;
    }

    // Tests the same containment relation as the Go test's te.intervalContains
    // through the public box-plus operator: a fact valid over [a] satisfies a
    // box-plus query over [b] exactly when [a] contains [b].
    private static bool EngineTPCheckIntervalContains(Interval a, Interval b)
    {
        var store = new TemporalStore();
        Atom atom = EngineTPAtom("engine_tp_contains", Constant.Name("/x"));
        store.Add(atom, a);
        var op = new TemporalOperator(TemporalOperatorType.BoxPlus, b);
        return EngineTPTemporalCount(store, EngineTPDate(2024, 1, 7), atom, op) > 0;
    }

    private static string EngineTPPremises(Clause clause) =>
        string.Join(", ", clause.Premises!.Select(p => p.ToString()));

    private static ProgramInfo EngineTPAnalyze(string source)
    {
        SourceUnit unit = P.Unit(source);
        return Analyzer.AnalyzeOneUnit(unit);
    }

    private static List<string> EngineTPAllFacts(IFactStore store)
    {
        var facts = new List<string>();
        foreach (PredicateSym pred in store.ListPredicates())
        {
            foreach (Atom fact in store.GetFacts(Atom.NewQuery(pred)))
            {
                facts.Add(fact.ToString());
            }
        }
        facts.Sort(StringComparer.Ordinal);
        return facts;
    }

    private static Stats EngineTPEval(ProgramInfo info, IFactStore store, params EvalOption[] options) =>
        Mangle.Engine.Engine.EvalProgramWithStats(info, store, options);

    private sealed record EngineTPTemporalCase(
        string Name,
        TemporalOperatorType Type,
        int StartDays,
        int EndDays,
        int Want);

    // ------------------------------------------------------------------
    // temporal_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void EngineTPTemporalEvaluatorDiamondMinus()
    {
        var store = new TemporalStore();
        Atom activeAtom = EngineTPAtom("active", Constant.Name("/alice"));
        store.Add(activeAtom, TemporalHelpers.DateInterval(2024, 1, 1, 2024, 1, 15));

        DateTimeOffset evalTime = EngineTPDate(2024, 1, 20);
        EngineTPTemporalCase[] tests =
        [
            new("within_range", TemporalOperatorType.DiamondMinus, 0, 30, 1),
            new("outside_range", TemporalOperatorType.DiamondMinus, 0, 3, 0),
        ];
        foreach (EngineTPTemporalCase test in tests)
        {
            var op = EngineTPDurationOp(test.Type, TimeSpan.FromDays(test.StartDays), TimeSpan.FromDays(test.EndDays));
            Assert.Equal(test.Want, EngineTPTemporalCount(store, evalTime, activeAtom, op));
        }
    }

    [Fact]
    public void EngineTPTemporalEvaluatorBoxMinus()
    {
        var store = new TemporalStore();
        Atom runningAtom = EngineTPAtom("running", Constant.Name("/service"));
        store.Add(runningAtom, EngineTPTime(EngineTPDate(2023, 12, 1), EngineTPDate(2024, 2, 1)));

        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);
        EngineTPTemporalCase[] tests =
        [
            new("continuously_true", TemporalOperatorType.BoxMinus, 0, 30, 1),
            new("not_continuously_true", TemporalOperatorType.BoxMinus, 0, 60, 0),
        ];
        foreach (EngineTPTemporalCase test in tests)
        {
            var op = EngineTPDurationOp(test.Type, TimeSpan.FromDays(test.StartDays), TimeSpan.FromDays(test.EndDays));
            Assert.Equal(test.Want, EngineTPTemporalCount(store, evalTime, runningAtom, op));
        }
    }

    [Fact]
    public void EngineTPTemporalEvaluatorWithVariable()
    {
        var store = new TemporalStore();
        store.Add(EngineTPAtom("active", Constant.Name("/alice")),
            EngineTPTime(EngineTPDate(2024, 1, 1), EngineTPDate(2024, 1, 15)));
        store.Add(EngineTPAtom("active", Constant.Name("/bob")),
            EngineTPTime(EngineTPDate(2024, 1, 10), EngineTPDate(2024, 1, 25)));
        store.Add(EngineTPAtom("active", Constant.Name("/charlie")),
            EngineTPTime(EngineTPDate(2023, 6, 1), EngineTPDate(2023, 12, 31)));

        DateTimeOffset evalTime = EngineTPDate(2024, 1, 20);
        Atom queryAtom = EngineTPAtom("active", new Variable("X"));
        var op = EngineTPDurationOp(TemporalOperatorType.DiamondMinus, TimeSpan.Zero, TimeSpan.FromDays(30));

        Assert.Equal(3, EngineTPTemporalCount(store, evalTime, queryAtom, op));
    }

    [Fact]
    public void EngineTPTemporalEvaluatorEternalFact()
    {
        var store = new TemporalStore();
        store.AddEternal(EngineTPAtom("admin", Constant.Name("/root")));

        Atom queryAtom = EngineTPAtom("admin", Constant.Name("/root"));
        var op = EngineTPDurationOp(TemporalOperatorType.DiamondMinus, TimeSpan.Zero, TimeSpan.FromDays(365));

        Assert.Equal(1, EngineTPTemporalCount(store, EngineTPDate(2024, 1, 20), queryAtom, op));
    }

    [Fact]
    public void EngineTPTemporalEvaluatorNoOperator()
    {
        var store = new TemporalStore();
        store.Add(EngineTPAtom("status", Constant.Name("/ok")),
            EngineTPTime(EngineTPDate(2024, 1, 1), EngineTPDate(2024, 1, 31)));

        (DateTimeOffset EvalTime, int Want)[] tests =
        [
            (EngineTPDate(2024, 1, 15), 1),
            (EngineTPDate(2023, 12, 15), 0),
            (EngineTPDate(2024, 2, 15), 0),
        ];
        Atom atom = EngineTPAtom("status", Constant.Name("/ok"));
        foreach ((DateTimeOffset evalTime, int want) in tests)
        {
            Assert.Equal(want, EngineTPTemporalCount(store, evalTime, atom, null));
        }
    }

    [Fact]
    public void EngineTPTemporalEvaluatorDiamondPlus()
    {
        var store = new TemporalStore();
        Atom maintenanceAtom = EngineTPAtom("maintenance", Constant.Name("/server"));
        store.Add(maintenanceAtom,
            EngineTPTime(EngineTPDate(2024, 2, 1), EngineTPDate(2024, 2, 15)));

        DateTimeOffset evalTime = EngineTPDate(2024, 1, 20);
        EngineTPTemporalCase[] tests =
        [
            new("within_future_range", TemporalOperatorType.DiamondPlus, 0, 30, 1),
            new("outside_future_range", TemporalOperatorType.DiamondPlus, 0, 5, 0),
        ];
        foreach (EngineTPTemporalCase test in tests)
        {
            var op = EngineTPDurationOp(test.Type, TimeSpan.FromDays(test.StartDays), TimeSpan.FromDays(test.EndDays));
            Assert.Equal(test.Want, EngineTPTemporalCount(store, evalTime, maintenanceAtom, op));
        }
    }

    [Fact]
    public void EngineTPTemporalEvaluatorBoxPlus()
    {
        var store = new TemporalStore();
        Atom contractAtom = EngineTPAtom("contract", Constant.Name("/customer"));
        store.Add(contractAtom,
            EngineTPTime(EngineTPDate(2024, 1, 1), EngineTPDate(2024, 12, 31)));

        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);
        EngineTPTemporalCase[] tests =
        [
            new("continuously_true_future", TemporalOperatorType.BoxPlus, 0, 30, 1),
            new("not_continuously_true_future", TemporalOperatorType.BoxPlus, 0, 365, 0),
        ];
        foreach (EngineTPTemporalCase test in tests)
        {
            var op = EngineTPDurationOp(test.Type, TimeSpan.FromDays(test.StartDays), TimeSpan.FromDays(test.EndDays));
            Assert.Equal(test.Want, EngineTPTemporalCount(store, evalTime, contractAtom, op));
        }
    }

    [Fact]
    public void EngineTPTemporalEvaluatorIntervalVariableBinding()
    {
        var store = new TemporalStore();
        DateTimeOffset startTime = EngineTPDate(2024, 1, 1);
        DateTimeOffset endTime = EngineTPDate(2024, 1, 31);
        Atom eventAtom = EngineTPAtom("event", Constant.Name("/meeting"));
        store.Add(eventAtom, EngineTPTime(startTime, endTime));

        var t1Var = new Variable("T1");
        var t2Var = new Variable("T2");
        Interval interval = Interval.New(
            TemporalBound.NewVariableBound(t1Var),
            TemporalBound.NewVariableBound(t2Var));

        var evaluator = new TemporalEvaluator(store, EngineTPDate(2024, 1, 15));
        var tl = new TemporalLiteral(eventAtom, null, interval);
        List<MangleUnionFind> solutions = evaluator.EvalTemporalLiteral(tl, MangleUnionFind.New());

        Assert.Single(solutions);
        BaseTerm? boundStart = solutions[0].Get(t1Var);
        BaseTerm? boundEnd = solutions[0].Get(t2Var);
        Assert.NotNull(boundStart);
        Assert.NotNull(boundEnd);

        var startConstant = Assert.IsType<Constant>(boundStart);
        Assert.Equal(TemporalStore.NanoTime(startTime), startConstant.NumValue);
        var endConstant = Assert.IsType<Constant>(boundEnd);
        Assert.Equal(TemporalStore.NanoTime(endTime), endConstant.NumValue);
    }

    [Fact]
    public void EngineTPIntervalContains()
    {
        DateTimeOffset jan1 = EngineTPDate(2024, 1, 1);
        DateTimeOffset jan10 = EngineTPDate(2024, 1, 10);
        DateTimeOffset jan15 = EngineTPDate(2024, 1, 15);
        DateTimeOffset jan20 = EngineTPDate(2024, 1, 20);
        DateTimeOffset jan31 = EngineTPDate(2024, 1, 31);

        (string Name, Interval A, Interval B, bool Want)[] tests =
        [
            ("exact_match", EngineTPTime(jan1, jan31), EngineTPTime(jan1, jan31), true),
            ("a_contains_b", EngineTPTime(jan1, jan31), EngineTPTime(jan10, jan20), true),
            ("a_does_not_contain_b_start", EngineTPTime(jan10, jan31), EngineTPTime(jan1, jan20), false),
            ("a_does_not_contain_b_end", EngineTPTime(jan1, jan15), EngineTPTime(jan10, jan31), false),
            ("eternal_contains_any", Interval.Eternal(), EngineTPTime(jan1, jan31), true),
        ];
        foreach ((string name, Interval a, Interval b, bool want) in tests)
        {
            Assert.True(want == EngineTPCheckIntervalContains(a, b), name);
        }
    }

    [Fact]
    public void EngineTPResolveHeadTimeNilHeadTime()
    {
        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);
        MangleUnionFind subst = MangleUnionFind.New();
        Assert.Null(TemporalEvaluator.ResolveHeadTime(null, subst, evalTime));
    }

    [Fact]
    public void EngineTPResolveHeadTimeTimestampBounds()
    {
        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);
        MangleUnionFind subst = MangleUnionFind.New();

        Interval headTime = Interval.New(
            TemporalBound.FromTimestamp(EngineTPDate(2024, 1, 1)),
            TemporalBound.FromTimestamp(EngineTPDate(2024, 6, 30)));

        Interval? result = TemporalEvaluator.ResolveHeadTime(headTime, subst, evalTime);
        Assert.NotNull(result);
        Assert.Equal(headTime, result!.Value);
    }

    [Fact]
    public void EngineTPResolveHeadTimeNowBound()
    {
        DateTimeOffset evalTime = new DateTimeOffset(2024, 1, 15, 12, 0, 0, TimeSpan.Zero);
        MangleUnionFind subst = MangleUnionFind.New();

        Interval headTime = Interval.New(
            TemporalBound.FromTimestamp(EngineTPDate(2024, 1, 1)),
            TemporalBound.Now());

        Interval? result = TemporalEvaluator.ResolveHeadTime(headTime, subst, evalTime);
        Assert.NotNull(result);

        TemporalBound expectedEnd = TemporalBound.FromTimestamp(evalTime);
        Assert.Equal(TemporalBoundType.TimestampBound, result!.Value.End.Type);
        Assert.Equal(expectedEnd.Timestamp, result.Value.End.Timestamp);
    }

    [Fact]
    public void EngineTPResolveHeadTimeVariableBound()
    {
        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);
        MangleUnionFind subst = MangleUnionFind.New();
        DateTimeOffset startTime = EngineTPDate(2024, 2, 1);
        DateTimeOffset endTime = EngineTPDate(2024, 2, 28);

        var t1Var = new Variable("T1");
        var t2Var = new Variable("T2");
        subst = MangleUnionFind.UnifyTermsExtend(
            [t1Var], [Constant.Number(TemporalStore.NanoTime(startTime))], subst);
        subst = MangleUnionFind.UnifyTermsExtend(
            [t2Var], [Constant.Number(TemporalStore.NanoTime(endTime))], subst);

        Interval headTime = Interval.New(
            TemporalBound.NewVariableBound(t1Var),
            TemporalBound.NewVariableBound(t2Var));

        Interval? result = TemporalEvaluator.ResolveHeadTime(headTime, subst, evalTime);
        Assert.NotNull(result);

        Assert.Equal(TemporalBoundType.TimestampBound, result!.Value.Start.Type);
        Assert.Equal(TemporalStore.NanoTime(startTime), result.Value.Start.Timestamp);
        Assert.Equal(TemporalBoundType.TimestampBound, result.Value.End.Type);
        Assert.Equal(TemporalStore.NanoTime(endTime), result.Value.End.Timestamp);
    }

    [Fact]
    public void EngineTPEvalClauseWithTemporalHead()
    {
        DateTimeOffset evalTime = EngineTPDate(2024, 1, 15);

        (string Name, string Source, string Pred, int WantFacts, bool WantInterval)[] tests =
        [
            (
                "clause_without_temporal_head",
                """
                x(/alice).
                derived(X) :- x(X).
                """,
                "derived", 1, false),
            (
                "clause_with_temporal_head_timestamp",
                """
                Decl active(X) temporal bound [/name].
                x(/bob).
                active(X)@[2024-01-01, 2024-12-31] :- x(X).
                """,
                "active", 1, true),
            (
                "clause_with_temporal_head_now",
                """
                Decl current(X) temporal bound [/name].
                x(/charlie).
                current(X)@[2024-01-01, now] :- x(X).
                """,
                "current", 1, true),
        ];

        foreach ((string name, string source, string pred, int wantFacts, bool wantInterval) in tests)
        {
            SourceUnit unit = P.Unit(source);
            ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
            var regular = new SimpleInMemoryStore();
            var temporal = new TemporalStore();
            EngineTPEval(info, regular,
                Mangle.Engine.Engine.WithTemporalStore(temporal),
                Mangle.Engine.Engine.WithEvaluationTime(evalTime));

            if (wantInterval)
            {
                List<TemporalFact> facts = temporal.GetAllFacts(Atom.NewQuery(new PredicateSym(pred, 1))).ToList();
                Assert.True(wantFacts == facts.Count, name);
                Assert.All(facts, f => Assert.NotEqual(default, f.Interval));
            }
            else
            {
                int count = regular.GetFacts(Atom.NewQuery(new PredicateSym(pred, 1))).Count();
                Assert.True(wantFacts == count, name);
            }
        }
    }

    // ------------------------------------------------------------------
    // temporal_integration_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void EngineTPIntegrationTemporalFactParsing()
    {
        (string Name, string Program, int WantFacts, bool WantTemporal)[] tests =
        [
            ("simple temporal fact", "foo(/bar)@[2024-01-15, 2024-06-30].", 1, true),
            ("point interval fact", "event(/login)@[2024-03-15].", 1, true),
            ("non-temporal fact", "regular(/fact).", 1, false),
        ];
        foreach ((string name, string program, int wantFacts, bool wantTemporal) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Assert.True(wantFacts == unit.Clauses.Count, name);
            if (unit.Clauses.Count > 0)
            {
                bool hasTemporal = unit.Clauses[0].HeadTime is not null;
                Assert.True(wantTemporal == hasTemporal, name);
            }
        }
    }

    [Fact]
    public void EngineTPIntegrationTemporalDeclarations()
    {
        (string Name, string Program, string PredName, bool WantTemporal)[] tests =
        [
            ("temporal predicate declaration", "Decl employee(X) temporal bound [/name].", "employee", true),
            ("non-temporal predicate declaration", "Decl config(X) bound [/string].", "config", false),
            (
                "temporal with documentation",
                """
                Decl status(X, Y) temporal
                    descr [doc("Employee status over time")]
                    bound [/name, /string].
                """,
                "status", true),
        ];
        foreach ((string name, string program, string predName, bool wantTemporal) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Decl? decl = unit.Decls.FirstOrDefault(d => d.DeclaredAtom.Predicate.Symbol == predName);
            Assert.True(decl is not null, name);
            Assert.True(wantTemporal == decl!.IsTemporal(), name);
        }
    }

    [Fact]
    public void EngineTPIntegrationTemporalOperators()
    {
        (string Name, string Program, TemporalOperatorType WantType)[] tests =
        [
            ("diamond minus operator", "recently_active(X) :- <-[0s, 168h] active(X).", TemporalOperatorType.DiamondMinus),
            ("box minus operator", "stable(X) :- [-[0s, 720h] employed(X).", TemporalOperatorType.BoxMinus),
        ];
        foreach ((string name, string program, TemporalOperatorType wantType) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Assert.True(unit.Clauses.Count == 1, name);
            Clause clause = unit.Clauses[0];
            Assert.True(clause.Premises!.Count == 1, name);
            var tempLit = Assert.IsType<TemporalLiteral>(clause.Premises![0]);
            Assert.NotNull(tempLit.Operator);
            Assert.True(wantType == tempLit.Operator!.Value.Type, name);
        }
    }

    [Fact]
    public void EngineTPIntegrationTemporalStoreAndQuery()
    {
        var store = new TemporalStore();
        store.Add(EngineTPAtom("active", Constant.Name("/alice")),
            EngineTPTime(EngineTPDate(2024, 1, 1), EngineTPDate(2024, 1, 15)));
        store.Add(EngineTPAtom("active", Constant.Name("/bob")),
            EngineTPTime(EngineTPDate(2024, 1, 10), EngineTPDate(2024, 1, 31)));

        (string Name, DateTimeOffset EvalTime, string[] WantActive)[] tests =
        [
            ("Jan 5: only Alice active", EngineTPDate(2024, 1, 5), ["/alice"]),
            ("Jan 12: both active", EngineTPDate(2024, 1, 12), ["/alice", "/bob"]),
            ("Jan 20: only Bob active", EngineTPDate(2024, 1, 20), ["/bob"]),
            ("Feb 1: no one active", EngineTPDate(2024, 2, 1), []),
        ];

        var varX = new Variable("X");
        foreach ((string name, DateTimeOffset evalTime, string[] wantActive) in tests)
        {
            var evaluator = new TemporalEvaluator(store, evalTime);
            var query = EngineTPAtom("active", varX);
            var tl = new TemporalLiteral(query, null, null);
            List<MangleUnionFind> solutions = evaluator.EvalTemporalLiteral(tl, MangleUnionFind.New());
            List<string> got = solutions
                .Select(s => s.Get(varX))
                .OfType<Constant>()
                .Select(c => c.Symbol)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();
            Assert.True(wantActive.SequenceEqual(got), name);
        }
    }

    [Fact]
    public void EngineTPIntegrationDiamondMinusQuery()
    {
        var store = new TemporalStore();
        Atom onLeave = EngineTPAtom("on_leave", Constant.Name("/alice"));
        store.Add(onLeave, EngineTPTime(EngineTPDate(2024, 1, 5), EngineTPDate(2024, 1, 10)));

        (string Name, DateTimeOffset EvalTime, int LookbackDays, bool WantMatch)[] tests =
        [
            ("Jan 15: within 30 day lookback", EngineTPDate(2024, 1, 15), 30, true),
            ("Jan 15: within 10 day lookback (barely)", EngineTPDate(2024, 1, 15), 10, true),
            ("Jan 15: 3 day lookback misses it", EngineTPDate(2024, 1, 15), 3, false),
            ("Feb 15: 30 day lookback misses it", EngineTPDate(2024, 2, 15), 30, false),
        ];
        foreach ((string name, DateTimeOffset evalTime, int lookbackDays, bool wantMatch) in tests)
        {
            var op = EngineTPDurationOp(
                TemporalOperatorType.DiamondMinus, TimeSpan.Zero, TimeSpan.FromDays(lookbackDays));
            bool gotMatch = EngineTPTemporalCount(store, evalTime, onLeave, op) > 0;
            Assert.True(wantMatch == gotMatch, name);
        }
    }

    [Fact]
    public void EngineTPIntegrationBoxMinusQuery()
    {
        var store = new TemporalStore();
        Atom employed = EngineTPAtom("employed", Constant.Name("/alice"));
        store.Add(employed, EngineTPTime(EngineTPDate(2023, 1, 1), EngineTPDate(2024, 12, 31)));

        (string Name, DateTimeOffset EvalTime, int LookbackDays, bool WantMatch)[] tests =
        [
            ("Mid-2024: employed continuously for last 365 days", EngineTPDate(2024, 6, 15), 365, true),
            ("Early 2023: employed continuously for last 30 days", EngineTPDate(2023, 2, 15), 30, true),
            ("Early 2023: NOT employed continuously for last 365 days", EngineTPDate(2023, 2, 15), 365, false),
        ];
        foreach ((string name, DateTimeOffset evalTime, int lookbackDays, bool wantMatch) in tests)
        {
            var op = EngineTPDurationOp(
                TemporalOperatorType.BoxMinus, TimeSpan.Zero, TimeSpan.FromDays(lookbackDays));
            bool gotMatch = EngineTPTemporalCount(store, evalTime, employed, op) > 0;
            Assert.True(wantMatch == gotMatch, name);
        }
    }

    [Fact]
    public void EngineTPIntegrationEternalFacts()
    {
        var store = new TemporalStore();
        Atom admin = EngineTPAtom("admin", Constant.Name("/root"));
        store.AddEternal(admin);

        (string Name, DateTimeOffset EvalTime)[] tests =
        [
            ("Past: eternal fact is valid", EngineTPDate(1990, 1, 1)),
            ("Present: eternal fact is valid", EngineTPDate(2024, 1, 1)),
            ("Future: eternal fact is valid", EngineTPDate(2100, 1, 1)),
        ];
        foreach ((string name, DateTimeOffset evalTime) in tests)
        {
            var tl = new TemporalLiteral(admin, null, null);
            var evaluator = new TemporalEvaluator(store, evalTime);
            bool gotMatch = evaluator.EvalTemporalLiteral(tl, MangleUnionFind.New()).Count > 0;
            Assert.True(gotMatch, name);
        }
    }

    [Fact]
    public void EngineTPIntegrationIntervalFunctions()
    {
        const string program = """
            # Extract interval components
            Decl status(X) temporal.
            """;
        P.Unit(program);
        // Go asserts intervalToConstant(TimeInterval(...)).Type == PairShape.
        var interval = TemporalHelpers.TimeInterval(
            DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
            DateTimeOffset.Parse("2024-01-10T00:00:00Z"));
        Constant c = TemporalEvaluator.IntervalToConstant(interval);
        Assert.Equal(ConstantType.PairShape, c.Type);
        Assert.Equal(Constant.Number(interval.Start.Timestamp), c.PairValue().First);
        Assert.Equal(Constant.Number(interval.End.Timestamp), c.PairValue().Second);
    }

    [Fact]
    public void EngineTPIntegrationBackwardCompatibility()
    {
        (string Name, string Program)[] tests =
        [
            (
                "simple facts and rules",
                """
                node(/a).
                node(/b).
                edge(/a, /b).
                path(X, Y) :- edge(X, Y).
                path(X, Z) :- edge(X, Y), path(Y, Z).
                """),
            (
                "negation",
                """
                all(/a).
                all(/b).
                excluded(/a).
                included(X) :- all(X), !excluded(X).
                """),
            (
                "transforms",
                """
                item(1).
                item(2).
                item(3).
                total(N) :- item(X) |> do fn:group_by(), let N = fn:count().
                """),
            (
                "comparisons",
                """
                age(/alice, 30).
                age(/bob, 25).
                adult(Name) :- age(Name, Age), Age >= 18.
                """),
        ];
        foreach ((string name, string program) in tests)
        {
            SourceUnit unit = P.Unit(program);
            foreach (Clause clause in unit.Clauses)
            {
                Assert.True(clause.HeadTime is null || clause.HeadTime.Value.IsEternal, name);
            }
        }
    }

    [Fact]
    public void EngineTPIntegrationNowKeyword()
    {
        (string Name, string Program)[] tests =
        [
            ("now as end bound", "active(/alice)@[2024-01-01, now]."),
            ("now as point interval", "logged_in(/bob)@[now]."),
        ];
        foreach ((string name, string program) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Assert.True(unit.Clauses.Count == 1, name);
            Clause clause = unit.Clauses[0];
            Assert.NotNull(clause.HeadTime);
            bool hasNow = clause.HeadTime!.Value.Start.Type == TemporalBoundType.NowBound ||
                clause.HeadTime.Value.End.Type == TemporalBoundType.NowBound;
            Assert.True(hasNow, name);
        }
    }

    [Fact]
    public void EngineTPIntegrationTemporalCoalesce()
    {
        var store = new TemporalStore();
        Constant status = Constant.Name("/active");
        store.Add(EngineTPAtom("status", status),
            EngineTPTime(EngineTPDate(2024, 1, 1), EngineTPDate(2024, 1, 15)));
        store.Add(EngineTPAtom("status", status),
            EngineTPTime(EngineTPDate(2024, 1, 10), EngineTPDate(2024, 1, 25)));
        store.Add(EngineTPAtom("status", status),
            EngineTPTime(EngineTPDate(2024, 1, 20), EngineTPDate(2024, 1, 31)));

        store.Coalesce(new PredicateSym("status", 1));

        Atom query = EngineTPAtom("status", status);
        List<TemporalFact> facts = store.GetAllFacts(query).ToList();
        Assert.Single(facts);

        TemporalFact fact = facts[0];
        if (fact.Interval.Start.Type == TemporalBoundType.TimestampBound)
        {
            Assert.Equal(EngineTPDate(2024, 1, 1), fact.Interval.Start.Time());
        }
        if (fact.Interval.End.Type == TemporalBoundType.TimestampBound)
        {
            Assert.Equal(EngineTPDate(2024, 1, 31), fact.Interval.End.Time());
        }
    }

    [Fact]
    public void EngineTPIntegrationDurationBoundScenarios()
    {
        DateTimeOffset refTime = new DateTimeOffset(2024, 1, 20, 12, 0, 0, TimeSpan.Zero);

        (string Name, string[] Decls, string[] Facts, string[] Rules, string Query, string[] Want)[] tests =
        [
            (
                "diamond minus - within last 7 days",
                ["Decl event(Action) temporal."],
                ["event(/login) @[2024-01-15T10:00:00Z].", "event(/logout) @[2024-01-10T10:00:00Z]."],
                ["recent(Action) :- <-[0s, 7d] event(Action)."],
                "recent(X)",
                ["recent(/login)"]),
            (
                "box minus - active for all of last 24 hours",
                ["Decl active(S) temporal."],
                [
                    "active(/srv1) @[2024-01-19T00:00:00Z, 2024-01-21T00:00:00Z].",
                    "active(/srv2) @[2024-01-20T00:00:00Z, 2024-01-20T06:00:00Z].",
                ],
                ["stable(S) :- [-[0s, 24h] active(S)."],
                "stable(X)",
                ["stable(/srv1)"]),
            (
                "diamond plus - upcoming maintenance in next 2 days",
                ["Decl maint(N) temporal."],
                ["maint(/node1) @[2024-01-21T10:00:00Z].", "maint(/node2) @[2024-01-25T10:00:00Z]."],
                ["warn(N) :- <+[0s, 2d] maint(N)."],
                "warn(X)",
                ["warn(/node1)"]),
            (
                "box plus - reserved for next 1 hour",
                ["Decl reserved(C) temporal."],
                [
                    "reserved(/cpu1) @[2024-01-20T12:00:00Z, 2024-01-20T14:00:00Z].",
                    "reserved(/cpu2) @[2024-01-20T12:00:00Z, 2024-01-20T12:30:00Z].",
                ],
                ["unavailable(C) :- [+[0s, 1h] reserved(C)."],
                "unavailable(X)",
                ["unavailable(/cpu1)"]),
            (
                "temporal recursion - reachability",
                ["Decl reachable(X, Y) temporal.", "Decl link(X, Y) temporal."],
                ["link(/a, /b)@[2024-01-01].", "link(/b, /c)@[2024-01-01].", "link(/c, /d)@[2024-01-02]."],
                [
                    "reachable(X, Y)@[T] :- link(X, Y)@[T].",
                    "reachable(X, Z)@[T] :- reachable(X, Y)@[T], link(Y, Z)@[T].",
                ],
                "reachable(X, Y)",
                ["reachable(/a,/b)", "reachable(/b,/c)", "reachable(/a,/c)", "reachable(/c,/d)"]),
            (
                "mixing duration and now - recent session starting after Jan 18",
                ["Decl session(U) temporal."],
                [
                    "session(/user1) @[2024-01-19T10:00:00Z, 2024-01-20T13:00:00Z].",
                    "session(/user2) @[2024-01-10T10:00:00Z, 2024-01-12T10:00:00Z].",
                ],
                [
                    "current_session(U) :- session(U) @[TStart, TEnd], " +
                    "LimitStart = fn:time:from_unix_nanos(1705536000000000000), " +
                    "LimitEnd = fn:time:from_unix_nanos(1705752000000000000), " +
                    ":time:ge(TStart, LimitStart), :time:ge(TEnd, LimitEnd).",
                ],
                "current_session(X)",
                ["current_session(/user1)"]),
        ];

        foreach ((string name, string[] decls, string[] facts, string[] rules, string query, string[] want) in tests)
        {
            var allDecls = new List<Decl>();
            var allClauses = new List<Clause>();
            foreach (string d in decls)
            {
                allDecls.AddRange(P.Unit(d).Decls);
            }
            foreach (string f in facts)
            {
                allClauses.AddRange(P.Unit(f).Clauses);
            }
            foreach (string r in rules)
            {
                allClauses.AddRange(P.Unit(r).Clauses);
            }

            ProgramInfo info = Analyzer.AnalyzeOneUnit(new SourceUnit(allDecls, allClauses));
            var temporal = new TemporalStore();
            var regular = new TemporalFactStoreAdapter(temporal);
            EngineTPEval(info, regular,
                Mangle.Engine.Engine.WithTemporalStore(temporal),
                Mangle.Engine.Engine.WithEvaluationTime(refTime));

            Atom queryAtom = P.ParseAtom(query);
            var got = temporal.GetAllFacts(queryAtom).Select(tf => tf.Atom.ToString()).ToList();
            got.Sort(StringComparer.Ordinal);
            var wantSorted = want.ToList();
            wantSorted.Sort(StringComparer.Ordinal);

            Assert.True(wantSorted.SequenceEqual(got),
                $"{name}: got [{string.Join(", ", got)}], want [{string.Join(", ", wantSorted)}]");
        }
    }

    // ------------------------------------------------------------------
    // premiseorder_test.go
    // ------------------------------------------------------------------

    private const string EngineTPReorderBase = """
        Decl a(X). Decl b(Y). Decl big(X). Decl link(X, Y). Decl bad(X).
        Decl c(X, Y). Decl lists(L). Decl q(X). Decl numval(X, T).
        Decl tiny(X, Y). Decl huge(K, Y).
        Decl moded(X, Y) descr [mode('+', '-')].
        Decl activity(X) temporal.
        Decl frozen(X, Y) descr [no_reorder()].
        """;

    [Fact]
    public void EngineTPReorderPremises()
    {
        (string Name, string Rule, string? Want)[] tests =
        [
            ("a cross product is avoided",
                "r(X, Y) :- a(X), b(Y), link(X, Y).",
                "a(X), link(X,Y), b(Y)"),
            ("a rule without a cross product keeps its order",
                "r(X, Z) :- a(X), link(X, Y), c(Y, Z).",
                null),
            ("a negation never moves ahead of a premise written before it",
                "r(X, Y) :- a(X), link(X, Y), c(Y, Z), !bad(X).",
                null),
            ("an inequality filters as soon as its variables are bound",
                "r(X, Y) :- a(X), link(X, Y), c(Y, Z), X != 3.",
                "a(X), X != 3, link(X,Y), c(Y,Z)"),
            ("an atom whose variables are all bound never moves ahead of a premise written before it",
                "r(X, Y) :- a(X), link(X, Y), big(X).",
                null),
            ("an atom with a wildcard is not a filter: it gives a row per match",
                "r(X, Y) :- a(X), link(X, Y), c(X, _).",
                null),
            ("an equality that binds a variable to a value goes early",
                "r(X, Y, Z) :- a(X), link(X, Y), Z = 3.",
                "Z = 3, a(X), link(X,Y)"),
            ("an equality with a constant goes first, so that lookups use the value",
                "r(X, Y) :- a(X), link(X, Y), X = 1.",
                "X = 1, a(X), link(X,Y)"),
            ("a constant does not make an atom go first",
                "r(Y) :- a(X), tiny(X, Y), huge(/k, Y).",
                null),
            ("a constant does not make an atom join: the cross product is still avoided",
                "r(Y) :- big(X), c(/k, Y), link(X, Y).",
                "big(X), link(X,Y), c(/k,Y)"),
            ("a comparison never moves ahead of a premise written before it",
                "r(X, Y) :- a(X), link(X, Y), X < 10.",
                null),
            ("a comparison waits for the premises before it, while others move",
                "r(X, Y) :- a(X), b(Y), X < 10, link(X, Y).",
                "a(X), link(X,Y), b(Y), :lt(X,10)"),
            ("a function application never moves ahead of a premise written before it",
                "r(X, Z) :- a(X), numval(X, T), Z = fn:plus(X, 1).",
                null),
            ("a built-in that binds an output keeps its place",
                "r(H) :- lists(L), :match_cons(L, H, T), q(H).",
                null),
            ("a rule with a moded predicate is evaluated as written",
                "r(X, Y) :- a(X), b(Y), moded(X, Y).",
                null),
            ("a rule with a premise over a no_reorder predicate is evaluated as written",
                "r(X, Y) :- a(X), b(Y), frozen(X, Y).",
                null),
            ("a premise over a no_reorder predicate keeps a recursive rule as written too",
                "r(X, Y) :- b(Y), r(X, Z), frozen(Z, Y).",
                null),
            ("a rule with a temporal predicate is evaluated as written",
                "r(X, Y) :- a(X), b(Y), link(X, Y), activity(X)@[_, _].",
                null),
            ("a let-transform is kept, and the body reordered",
                "r(X, N) :- a(X), b(Y), link(X, Y) |> let N = fn:plus(Y, 1).",
                "a(X), link(X,Y), b(Y)"),
        ];

        foreach ((string name, string ruleText, string? want) in tests)
        {
            ProgramInfo pi = EngineTPAnalyze(EngineTPReorderBase + ruleText);
            Assert.True(pi.Rules.Count == 1, name);
            Clause rule = pi.Rules[0];
            (Clause got, bool changed) = PremiseReordering.ReorderPremises(rule, pi.Decls);
            if (want is null)
            {
                Assert.False(changed, name);
                continue;
            }
            Assert.True(changed, name);
            Assert.True(want == EngineTPPremises(got), $"{name}: got {EngineTPPremises(got)}");
            Assert.Equal(rule.Head.ToString(), got.Head.ToString());
            Assert.Equal(rule.Transform is null, got.Transform is null);
        }
    }

    [Fact]
    public void EngineTPReorderPremisesKeepsAnOrderItCannotImprove()
    {
        Clause rule = P.ParseClause("r(X) :- a(X), !b(X, Y).");
        (Clause got, bool changed) = PremiseReordering.ReorderPremises(rule, new Dictionary<PredicateSym, Decl>());
        Assert.False(changed);
        Assert.Same(rule, got);
    }

    [Fact]
    public void EngineTPPremiseReorderingReportsWhatItChanged()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            a(1). a(2). b(1). b(2). link(1, 2). edge(1, 2). edge(2, 3). start(1).
            r(X, Y) :- a(X), b(Y), link(X, Y).
            t(X, Y) :- a(X), link(X, Y).
            reach(X) :- start(X).
            reach(Z) :- reach(X), edge(Y, Z), edge(X, Y).
            """);

        Stats stats = EngineTPEval(pi, new SimpleInMemoryStore(), Mangle.Engine.Engine.WithPremiseReordering());
        var got = new List<string>();
        foreach (PremiseOrder order in stats.PremiseOrders)
        {
            string newFacts = "first round";
            if (order.NewFacts >= 0)
            {
                newFacts = "new facts: " + order.Rule.Premises![order.NewFacts];
            }
            got.Add(order.Rule + " => " + EngineTPPremises(order.Evaluated) + " (" + newFacts + ")");
        }
        got.Sort(StringComparer.Ordinal);
        string[] want =
        [
            "r(X,Y) :- a(X), b(Y), link(X,Y). => a(X), link(X,Y), b(Y) (first round)",
            "reach(Z) :- reach(X), edge(Y,Z), edge(X,Y). => reach(X), edge(X,Y), edge(Y,Z) (first round)",
            "reach(Z) :- reach(X), edge(Y,Z), edge(X,Y). => reach(X), edge(X,Y), edge(Y,Z) (new facts: reach(X))",
        ];
        Assert.Equal(string.Join("\n", want), string.Join("\n", got));

        Stats plain = EngineTPEval(pi, new SimpleInMemoryStore());
        Assert.Empty(plain.PremiseOrders);
    }

    [Fact]
    public void EngineTPPremiseReorderingNeverAddsAnError()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            a(1). a(2). a("x"). numval(1, /n). numval(2, /n).
            small(X) :- a(X), numval(X, T), X < 2.
            next(X, Z) :- a(X), numval(X, T), Z = fn:plus(X, 1).
            """);

        IFactStore written = new SimpleInMemoryStore();
        EngineTPEval(pi, written);
        IFactStore reordered = new SimpleInMemoryStore();
        EngineTPEval(pi, reordered, Mangle.Engine.Engine.WithPremiseReordering());

        Assert.Equal(string.Join(" ", EngineTPAllFacts(written)), string.Join(" ", EngineTPAllFacts(reordered)));
    }

    [Fact]
    public void EngineTPPremiseReorderingWithAMergePredicate()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            Decl shortest_path(X, Y, P) descr [fundep([X, Y], [P]), merge([P], 'shorter')].
            Decl shorter(P1, P2, P) descr [mode('+', '+', '-'), deferred()].
            node(/a). node(/b). node(/c). node(/d). node(/e).
            edge(/a, /b). edge(/b, /c). edge(/c, /d). edge(/a, /d). edge(/d, /e).
            shortest_path(X, Y, [Y, X]) :- edge(X, Y).
            shortest_path(X, Z, NewPath) :- edge(Y, Z), node(X), shortest_path(X, Y, Path)
                |> let NewPath = fn:list:cons(Z, Path).
            shorter(P1, P2, P) :- fn:list:len(P1) < fn:list:len(P2), P = P1.
            shorter(P1, P2, P) :- fn:list:len(P2) <= fn:list:len(P1), P = P2.
            """);

        for (int run = 0; run < 20; run++)
        {
            IFactStore written = new SimpleInMemoryStore();
            EngineTPEval(pi, written);
            IFactStore reordered = new SimpleInMemoryStore();
            Stats stats = EngineTPEval(pi, reordered, Mangle.Engine.Engine.WithPremiseReordering());

            Assert.True(stats.PremiseOrders.Count > 0,
                "no rule was reordered: the test needs a rule written in a poor order");
            string got = string.Join(" ", EngineTPAllFacts(reordered));
            string want = string.Join(" ", EngineTPAllFacts(written));
            Assert.True(got == want, $"run {run}:\nreordered: {got}\nwritten:   {want}");
            Assert.True(got.Contains("shortest_path(/a,/e,[/e, /d, /a])", StringComparison.Ordinal),
                $"run {run}: want only the shortest path from /a to /e: {got}");
            Assert.False(got.Contains("shortest_path(/a,/e,[/e, /d, /c, /b, /a])", StringComparison.Ordinal),
                $"run {run}: want only the shortest path from /a to /e: {got}");
        }
    }

    [Fact]
    public void EngineTPPremiseReorderingKeepsCollectedRows()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            a(1). a(2). a(3). b(1). b(2). b(3). link(1, 2). link(2, 1). link(3, 3). link(1, 3).
            col(L) :- a(X), b(Y), link(X, Y) |> do fn:group_by(), let L = fn:collect(X).
            """);

        List<string> Collected(params EvalOption[] options)
        {
            var store = new SimpleInMemoryStore();
            EngineTPEval(pi, store, options);
            var elems = new List<string>();
            foreach (Atom fact in store.GetFacts(Atom.NewQuery(new PredicateSym("col", 1))))
            {
                var list = (Constant)fact.Args[0];
                foreach (Constant c in list.ListValues())
                {
                    elems.Add(c.ToString());
                }
            }
            elems.Sort(StringComparer.Ordinal);
            return elems;
        }

        string want = string.Join(" ", Collected());
        Assert.True(want == "1 1 2 3", $"as written, collected {want}, want 1 1 2 3");
        for (int run = 0; run < 20; run++)
        {
            string got = string.Join(" ", Collected(Mangle.Engine.Engine.WithPremiseReordering()));
            Assert.True(got == want, $"run {run}: reordered collected {got}, written {want}");
        }
    }

    [Fact]
    public void EngineTPPremiseReorderingCanAvoidAnError()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            a(1). lists2("not a number"). gen(2, /k).
            p(X, K) :- a(X), lists2(L), L < 3, gen(X, K).
            """);

        MangleException asWritten = Assert.Throws<MangleException>(
            () => EngineTPEval(pi, new SimpleInMemoryStore()));
        Assert.Contains("not a number", asWritten.Message, StringComparison.Ordinal);

        var store = new SimpleInMemoryStore();
        Stats stats = EngineTPEval(pi, store, Mangle.Engine.Engine.WithPremiseReordering());
        Assert.True(stats.PremiseOrders.Count == 1);
        Assert.Equal("a(X), gen(X,K), lists2(L), :lt(L,3)",
            EngineTPPremises(stats.PremiseOrders[0].Evaluated));

        Assert.DoesNotContain("p(", string.Join(" ", EngineTPAllFacts(store)), StringComparison.Ordinal);
    }

    [Fact]
    public void EngineTPPremiseOrdersHaveOneEntryPerRule()
    {
        var sb = new StringBuilder();
        sb.Append("start(0).\n");
        for (int i = 0; i < 100; i++)
        {
            sb.Append($"edge({i}, {i + 1}).\n");
        }
        sb.Append("reach(X) :- start(X).\nreach(Z) :- reach(X), edge(Y, Z), edge(X, Y).\n");
        ProgramInfo pi = EngineTPAnalyze(sb.ToString());

        var store = new SimpleInMemoryStore();
        Stats stats = EngineTPEval(pi, store, Mangle.Engine.Engine.WithPremiseReordering());
        Assert.Contains("reach(100)", string.Join(" ", EngineTPAllFacts(store)), StringComparison.Ordinal);

        List<int> newFacts = stats.PremiseOrders.Select(o => o.NewFacts).ToList();
        newFacts.Sort();
        Assert.Equal("[-1, 0]", "[" + string.Join(", ", newFacts) + "]");
    }

    [Fact]
    public void EngineTPNoReorderKeepsDeltaVariantsAsWritten()
    {
        ProgramInfo pi = EngineTPAnalyze("""
            Decl path(X, Y) descr [no_reorder()].
            node(1). node(2). node(3). node(4). edge(1, 2). edge(2, 3). edge(3, 4).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- node(Z), path(X, Y), edge(Y, Z).
            """);

        IFactStore written = new SimpleInMemoryStore();
        EngineTPEval(pi, written);
        IFactStore store = new SimpleInMemoryStore();
        Stats stats = EngineTPEval(pi, store, Mangle.Engine.Engine.WithPremiseReordering());

        Assert.Empty(stats.PremiseOrders);
        string got = string.Join(" ", EngineTPAllFacts(store));
        string want = string.Join(" ", EngineTPAllFacts(written));
        Assert.True(got == want, $"reordered: {got}\nwritten:   {want}");
        Assert.Contains("path(1,4)", got, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // premiseorder_random_test.go
    // ------------------------------------------------------------------

    private sealed record EngineTPRandomPred(string Name, int Arity, int Layer);

    private sealed class EngineTPTerm
    {
        public required string Text;
        public List<string> Binds = [];
        public List<string> Uses = [];
        public bool Fail;
    }

    private static readonly string[] EngineTPRandomVars = ["X", "Y", "Z", "W"];

    private static bool EngineTPIsVariable(string arg) =>
        arg != "_" && !char.IsDigit(arg[0]);

    private static string EngineTPRandomArg(Random r) => r.Next(10) switch
    {
        0 or 1 => r.Next(6).ToString(),
        2 => "_",
        _ => EngineTPRandomVars[r.Next(EngineTPRandomVars.Length)],
    };

    private static string EngineTPRandomProgram(Random r)
    {
        var sb = new StringBuilder();
        EngineTPRandomPred[] basePreds =
        [
            new("e1", 1, 0),
            new("e2", 2, 0),
            new("e3", 2, 0),
            new("e4", 1, 0),
        ];
        foreach (EngineTPRandomPred p in basePreds)
        {
            int n = 3 + r.Next(8);
            for (int i = 0; i < n; i++)
            {
                var args = new string[p.Arity];
                for (int j = 0; j < args.Length; j++)
                {
                    args[j] = r.Next(6).ToString();
                }
                sb.Append($"{p.Name}({string.Join(", ", args)}).\n");
            }
        }

        var preds = new List<EngineTPRandomPred>(basePreds);
        for (int layer = 1; layer <= 3; layer++)
        {
            var layerPreds = new List<EngineTPRandomPred>();
            for (int i = 0; i < 2; i++)
            {
                layerPreds.Add(new EngineTPRandomPred($"p{layer}_{i}", 1 + r.Next(2), layer));
            }
            var available = new List<EngineTPRandomPred>(preds);
            available.AddRange(layerPreds);
            foreach (EngineTPRandomPred head in layerPreds)
            {
                int k = 1 + r.Next(2);
                for (int j = 0; j < k; j++)
                {
                    sb.Append(EngineTPRandomRule(r, head, available));
                }
            }
            preds.AddRange(layerPreds);
        }

        var agg = new EngineTPRandomPred("agg", 1, 4);
        string body = EngineTPRandomRule(r, new EngineTPRandomPred("unused", 1, 4), preds);
        int idx = body.IndexOf(":-", StringComparison.Ordinal);
        body = body.Substring(idx + 2, body.Length - 2 - (idx + 2));
        sb.Append($"{agg.Name}(N) :- {body} |> do fn:group_by(), let N = fn:count().\n");
        return sb.ToString();
    }

    private static string EngineTPRandomRule(
        Random r, EngineTPRandomPred head, List<EngineTPRandomPred> preds)
    {
        var positives = new List<EngineTPRandomPred>();
        var lower = new List<EngineTPRandomPred>();
        foreach (EngineTPRandomPred p in preds)
        {
            if (p.Layer <= head.Layer)
            {
                positives.Add(p);
            }
            if (p.Layer < head.Layer)
            {
                lower.Add(p);
            }
        }

        var terms = new List<EngineTPTerm>();
        var bound = new HashSet<string>(StringComparer.Ordinal);
        bool recursive = false;

        int premiseCount = 1 + r.Next(4);
        for (int i = 0; i < premiseCount; i++)
        {
            EngineTPRandomPred p = positives[r.Next(positives.Count)];
            recursive = recursive || p.Layer == head.Layer;
            var args = new string[p.Arity];
            var vars = new List<string>();
            for (int j = 0; j < args.Length; j++)
            {
                args[j] = EngineTPRandomArg(r);
                if (EngineTPIsVariable(args[j]))
                {
                    vars.Add(args[j]);
                    bound.Add(args[j]);
                }
            }
            terms.Add(new EngineTPTerm
            {
                Text = $"{p.Name}({string.Join(", ", args)})",
                Binds = vars,
            });
        }

        List<string> boundVars = EngineTPRandomVars.Where(bound.Contains).ToList();

        string Pick()
        {
            if (boundVars.Count == 0 || r.Next(4) == 0)
            {
                return r.Next(6).ToString();
            }
            return boundVars[r.Next(boundVars.Count)];
        }

        List<string> UsesOf(params string[] args) => args.Where(bound.Contains).ToList();

        if (lower.Count > 0 && r.Next(3) == 0)
        {
            EngineTPRandomPred p = lower[r.Next(lower.Count)];
            var args = new string[p.Arity];
            for (int j = 0; j < args.Length; j++)
            {
                args[j] = Pick();
            }
            terms.Add(new EngineTPTerm
            {
                Text = $"!{p.Name}({string.Join(", ", args)})",
                Uses = UsesOf(args),
            });
        }
        if (r.Next(3) == 0)
        {
            string a = Pick();
            string b = Pick();
            terms.Add(new EngineTPTerm { Text = $"{a} != {b}", Uses = UsesOf(a, b) });
        }
        if (r.Next(4) == 0 && boundVars.Count > 0)
        {
            string a = boundVars[r.Next(boundVars.Count)];
            terms.Add(new EngineTPTerm
            {
                Text = $"{a} < {1 + r.Next(5)}",
                Uses = [a],
                Fail = true,
            });
        }

        var headVars = new List<string>(boundVars);
        if (!recursive && r.Next(4) == 0 && boundVars.Count > 0)
        {
            string a = boundVars[r.Next(boundVars.Count)];
            terms.Add(new EngineTPTerm
            {
                Text = $"N = fn:plus({a}, 1)",
                Binds = ["N"],
                Uses = [a],
                Fail = true,
            });
            headVars.Add("N");
        }
        if (!recursive && r.Next(4) == 0 && boundVars.Count > 0)
        {
            string a = Pick();
            string b = Pick();
            terms.Add(new EngineTPTerm
            {
                Text = $"Lst = fn:list({a}, {b})",
                Binds = ["Lst"],
                Uses = UsesOf(a, b),
                Fail = true,
            });
            if (r.Next(2) == 0)
            {
                terms.Add(new EngineTPTerm
                {
                    Text = ":list:member(Elt, Lst)",
                    Binds = ["Elt"],
                    Uses = ["Lst"],
                    Fail = true,
                });
                headVars.Add("Elt");
                if (r.Next(2) == 0)
                {
                    terms.Add(new EngineTPTerm
                    {
                        Text = $"Elt < {1 + r.Next(5)}",
                        Uses = ["Elt"],
                        Fail = true,
                    });
                }
            }
            else
            {
                terms.Add(new EngineTPTerm
                {
                    Text = ":match_cons(Lst, Hd, Tl)",
                    Binds = ["Hd", "Tl"],
                    Uses = ["Lst"],
                    Fail = true,
                });
                headVars.Add("Hd");
            }
        }
        if (r.Next(5) == 0 && boundVars.Count > 0)
        {
            string a = boundVars[r.Next(boundVars.Count)];
            terms.Add(new EngineTPTerm { Text = $"M = {a}" });
            headVars.Add("M");
        }
        if (r.Next(5) == 0 && boundVars.Count > 0)
        {
            terms.Add(new EngineTPTerm
            {
                Text = $"{boundVars[r.Next(boundVars.Count)]} = {r.Next(6)}",
            });
        }

        var free = new List<EngineTPTerm>();
        var failing = new List<EngineTPTerm>();
        foreach (EngineTPTerm t in terms)
        {
            if (t.Fail)
            {
                failing.Add(t);
            }
            else
            {
                free.Add(t);
            }
        }
        for (int i = free.Count - 1; i > 0; i--)
        {
            int j = r.Next(i + 1);
            (free[i], free[j]) = (free[j], free[i]);
        }

        var body = new List<EngineTPTerm>(free);
        foreach (EngineTPTerm f in failing)
        {
            int after = 0;
            for (int i = 0; i < body.Count; i++)
            {
                foreach (string v in f.Uses)
                {
                    foreach (string w in body[i].Binds)
                    {
                        if (v == w && i + 1 > after)
                        {
                            after = i + 1;
                        }
                    }
                }
            }
            int at = after + r.Next(body.Count - after + 1);
            body.Insert(at, f);
        }

        var parts = body.Select(t => t.Text).ToList();
        var headArgs = new string[head.Arity];
        for (int j = 0; j < headArgs.Length; j++)
        {
            headArgs[j] = headVars.Count == 0
                ? r.Next(6).ToString()
                : headVars[r.Next(headVars.Count)];
        }
        string rule = $"{head.Name}({string.Join(", ", headArgs)}) :- {string.Join(", ", parts)}";
        if (!recursive && r.Next(6) == 0 && head.Layer < 4)
        {
            var letArgs = headArgs.Take(head.Arity - 1).Append("L");
            rule = $"{head.Name}({string.Join(", ", letArgs)}) :- {string.Join(", ", parts)} " +
                $"|> let L = fn:plus({Pick()}, 0)";
        }
        return rule + ".\n";
    }

    [Fact]
    public void EngineTPPremiseReorderingRandomPrograms()
    {
        const int programs = 300;
        int accepted = 0;
        int failing = 0;
        int reordered = 0;

        for (int seed = 1; seed <= programs; seed++)
        {
            var r = new Random(seed);
            string source = EngineTPRandomProgram(r);

            SourceUnit unit;
            try
            {
                unit = P.Unit(source);
            }
            catch (Exception e)
            {
                Assert.Fail($"seed {seed}: parse: {e.Message}\n{source}");
                return;
            }

            ProgramInfo pi;
            try
            {
                pi = Analyzer.AnalyzeOneUnit(unit);
            }
            catch (MangleException)
            {
                // The generator can write an invalid rule; skip it.
                continue;
            }

            foreach (bool simple in new[] { true, false })
            {
                Func<IFactStore> newStore = simple
                    ? () => new SimpleInMemoryStore()
                    : () => new MultiIndexedArrayInMemoryStore();

                IFactStore written = newStore();
                try
                {
                    EngineTPEval(pi, written);
                }
                catch (MangleException)
                {
                    // Nothing to compare with.
                    failing++;
                    break;
                }

                IFactStore store = newStore();
                Stats stats = EngineTPEval(pi, store, Mangle.Engine.Engine.WithPremiseReordering());
                string got = string.Join(" ", EngineTPAllFacts(store));
                string want = string.Join(" ", EngineTPAllFacts(written));
                Assert.True(got == want,
                    $"seed {seed}: facts differ\nreordered: {got}\nwritten:   {want}\nprogram:\n{source}");
                if (simple)
                {
                    accepted++;
                    if (stats.PremiseOrders.Count > 0)
                    {
                        reordered++;
                    }
                }
            }
        }

        Assert.True(accepted >= programs / 2,
            $"only {accepted} of {programs} programs valid ({failing} failing as written)");
        Assert.True(reordered >= accepted / 4,
            $"only {reordered} of {accepted} valid programs had a rule reordered");
    }
}
