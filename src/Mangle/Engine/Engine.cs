using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Engine;

/// <summary>Strata and their running times.</summary>
public sealed class Stats
{
    public List<List<PredicateSym>> Strata = [];
    public List<TimeSpan> Duration = [];
    public Dictionary<PredicateSym, int> PredToStratum = [];
    public List<PremiseOrder> PremiseOrders = [];
}

/// <summary>Callback interface for external predicates.</summary>
public interface IExternalPredicateCallback
{
    bool ShouldPushdown();
    bool ShouldQuery(IReadOnlyList<Constant> inputs, IReadOnlyList<BaseTerm> filters, IReadOnlyList<Term> pushdown);
    void ExecuteQuery(
        IReadOnlyList<Constant> inputs,
        IReadOnlyList<BaseTerm> filters,
        IReadOnlyList<Term> pushdown,
        Action<IReadOnlyList<BaseTerm>> callback);
}

/// <summary>Receives derivation callbacks during evaluation (for provenance).</summary>
public interface IDerivationRecorder
{
    void RuleFired(Clause rule, Atom head, Subst subst, IReadOnlyList<Atom> premiseFacts);
    void LetEmit(Clause rule, Atom head, ConstSubstList row, Atom outAtom);
    void DoEmit(Clause rule, Atom head, IReadOnlyList<Constant> groupKey, IReadOnlyList<Atom> groupFacts, Atom outAtom);
}

/// <summary>Evaluation options.</summary>
public sealed class EvalOptions
{
    public int CreatedFactLimit;
    public int TotalFactLimit;
    public Func<PredicateSym, bool> PredicateAllowList = _ => true;
    public Dictionary<PredicateSym, IExternalPredicateCallback> ExternalPredicates = [];
    public ITemporalFactStore? TemporalStore;
    public DateTimeOffset EvalTime;
    public bool AddNowMarker;
    public bool DeterministicOrder;
    public IDerivationRecorder? Recorder;
    public bool ReorderPremises;
}

public delegate void EvalOption(EvalOptions options);

/// <summary>Semi-naive bottom-up evaluation of stratified Datalog programs.</summary>
public static class Engine
{
    public const string DeltaStringPrefix = "\u0394";

    public static EvalOption WithCreatedFactLimit(int limit) => o => o.CreatedFactLimit = limit;
    public static EvalOption WithExternalPredicates(Dictionary<PredicateSym, IExternalPredicateCallback> callbacks) => o => o.ExternalPredicates = callbacks;
    public static EvalOption WithTemporalStore(ITemporalFactStore store) => o => o.TemporalStore = store;
    public static EvalOption WithEvaluationTime(DateTimeOffset time) => o => o.EvalTime = time;
    public static EvalOption WithNowMarker() => o => o.AddNowMarker = true;
    public static EvalOption WithDeterministicOrder() => o => o.DeterministicOrder = true;
    public static EvalOption WithRecorder(IDerivationRecorder recorder) => o => o.Recorder = recorder;
    public static EvalOption WithPremiseReordering() => o => o.ReorderPremises = true;

    /// <summary>Evaluates a program on the given facts, modifying the store.</summary>
    public static void EvalProgram(ProgramInfo programInfo, IFactStore store, params EvalOption[] options) =>
        EvalProgramWithStats(programInfo, store, options);

    public static Stats EvalProgramWithStats(ProgramInfo programInfo, IFactStore store, params EvalOption[] options)
    {
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });
        return EvalStratifiedProgramWithStats(programInfo, strata, predToStratum, store, options);
    }

    public static Stats EvalStratifiedProgramWithStats(
        ProgramInfo programInfo,
        IReadOnlyList<Nodeset> strata,
        Dictionary<PredicateSym, int> predToStratum,
        IFactStore store,
        params EvalOption[] options)
    {
        var predToRules = new Dictionary<PredicateSym, List<Clause>>();
        var predToDecl = new Dictionary<PredicateSym, Decl>();
        foreach ((PredicateSym sym, Decl decl) in programInfo.Decls)
        {
            predToDecl[sym] = decl;
        }
        foreach (Clause clause in programInfo.Rules)
        {
            PredicateSym sym = clause.Head.Predicate;
            if (!predToRules.TryGetValue(sym, out List<Clause>? list))
            {
                list = [];
                predToRules[sym] = list;
            }
            list.Add(clause);
        }

        var stats = new Stats
        {
            Strata = Enumerable.Range(0, strata.Count).Select(_ => new List<PredicateSym>()).ToList(),
            Duration = Enumerable.Repeat(TimeSpan.Zero, strata.Count).ToList(),
            PredToStratum = predToStratum,
        };
        foreach ((PredicateSym sym, int stratum) in predToStratum)
        {
            stats.Strata[stratum].Add(sym);
        }

        var opts = new EvalOptions();
        foreach (EvalOption option in options)
        {
            option(opts);
        }
        if (opts.DeterministicOrder)
        {
            foreach (List<PredicateSym> list in stats.Strata)
            {
                list.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
            }
        }
        foreach (PredicateSym sym in opts.ExternalPredicates.Keys)
        {
            if (!predToDecl.TryGetValue(sym, out Decl? decl))
            {
                throw new MangleException($"ext callback for a predicate {sym} without decl");
            }
            if (!decl.IsExternal())
            {
                throw new MangleException($"ext callback for predicate {sym} that is not marked as external()");
            }
        }
        if (opts.CreatedFactLimit > 0)
        {
            opts.TotalFactLimit = store.EstimateFactCount() + opts.CreatedFactLimit;
        }
        if (opts.EvalTime == default)
        {
            opts.EvalTime = DateTimeOffset.UtcNow;
        }

        ITemporalFactStore? temporalDelta = opts.TemporalStore is null ? null : new TemporalStore();
        var premiseOrders = new List<PremiseOrder>();
        var evaluator = new Evaluator
        {
            Store = store,
            DeltaStore = new MultiIndexedArrayInMemoryStore(),
            TemporalStore = opts.TemporalStore,
            TemporalDeltaStore = temporalDelta,
            EvalTime = opts.EvalTime,
            ProgramInfo = programInfo,
            Strata = strata,
            PredToStratum = predToStratum,
            PredToRules = predToRules,
            PredToDecl = predToDecl,
            Stats = stats,
            Options = opts,
            PremiseOrders = premiseOrders,
        };
        evaluator.EvalStrata();
        if (opts.AddNowMarker)
        {
            Atom nowAtom = Atom.New("__now", Constant.Time(Mangle.Factstore.TemporalStore.NanoTime(opts.EvalTime)));
            if (opts.TemporalStore is not null)
            {
                opts.TemporalStore.Add(nowAtom, Interval.NewPoint(opts.EvalTime));
            }
            else
            {
                store.Add(nowAtom);
            }
        }
        stats.PremiseOrders = premiseOrders;
        return stats;
    }

    internal static bool IsDeltaPredicate(PredicateSym pred) => pred.Symbol.StartsWith(DeltaStringPrefix, StringComparison.Ordinal);

    internal static PredicateSym MakeDeltaPredicate(PredicateSym pred) => new(DeltaStringPrefix + pred.Symbol, pred.Arity);

    internal static Atom MakeDeltaAtom(Atom atom) => new(MakeDeltaPredicate(atom.Predicate), atom.Args);

    internal static PredicateSym MakeNormalPredicate(PredicateSym pred) =>
        new(pred.Symbol.StartsWith(DeltaStringPrefix, StringComparison.Ordinal) ? pred.Symbol[DeltaStringPrefix.Length..] : pred.Symbol, pred.Arity);

    internal static Atom MakeNormalAtom(Atom atom) => new(MakeNormalPredicate(atom.Predicate), atom.Args);
}

internal sealed class Evaluator
{
    private const string ErrBreak = "break";

    public required IFactStore Store;
    public required IFactStore DeltaStore;
    public ITemporalFactStore? TemporalStore;
    public ITemporalFactStore? TemporalDeltaStore;
    public required DateTimeOffset EvalTime;
    public required ProgramInfo ProgramInfo;
    public required IReadOnlyList<Nodeset> Strata;
    public required Dictionary<PredicateSym, int> PredToStratum;
    public required Dictionary<PredicateSym, List<Clause>> PredToRules;
    public required Dictionary<PredicateSym, Decl> PredToDecl;
    public required Stats Stats;
    public required EvalOptions Options;
    public required List<PremiseOrder> PremiseOrders;

    public void EvalStrata()
    {
        for (int i = 0; i < ProgramInfo.InitialFacts.Count; i++)
        {
            Atom fact = ProgramInfo.InitialFacts[i];
            if (!Options.PredicateAllowList(fact.Predicate))
            {
                continue;
            }
            Atom evaluated = Mangle.Functional.Eval.EvalAtom(fact, null);
            Interval? interval = i < ProgramInfo.InitialFactTimes.Count ? ProgramInfo.InitialFactTimes[i] : null;
            if (interval is { } iv && TemporalStore is not null)
            {
                TemporalStore.Add(evaluated, iv);
            }
            else
            {
                Store.Add(evaluated);
            }
        }

        for (int i = 0; i < Strata.Count; i++)
        {
            var stratumEdb = new HashSet<PredicateSym>();
            for (int j = 0; j < i; j++)
            {
                stratumEdb.UnionWith(Stats.Strata[j]);
            }
            var stratumIdb = new HashSet<PredicateSym>(Stats.Strata[i]);
            var stratumRules = new List<Clause>();
            var stratumDecls = new Dictionary<PredicateSym, Decl>();
            foreach (PredicateSym sym in Stats.Strata[i])
            {
                if (PredToRules.TryGetValue(sym, out List<Clause>? rules))
                {
                    stratumRules.AddRange(rules);
                }
                if (PredToDecl.TryGetValue(sym, out Decl? decl))
                {
                    stratumDecls[sym] = decl;
                }
            }
            StratifiableProgram rewritten = Mangle.Rewrite.Rewrite.RewriteProgram(new StratifiableProgram
            {
                EdbPredicates = stratumEdb,
                IdbPredicates = stratumIdb,
                Rules = stratumRules,
            });

            DateTime start = DateTime.UtcNow;
            ITemporalFactStore? temporalDelta = TemporalStore is null ? null : new TemporalStore();
            var sub = new Evaluator
            {
                Store = Store,
                DeltaStore = new MultiIndexedArrayInMemoryStore(),
                TemporalStore = TemporalStore,
                TemporalDeltaStore = temporalDelta,
                EvalTime = EvalTime,
                ProgramInfo = new ProgramInfo
                {
                    EdbPredicates = rewritten.EdbPredicates.ToHashSet(),
                    IdbPredicates = rewritten.IdbPredicates.ToHashSet(),
                    Rules = rewritten.Rules.ToList(),
                    Decls = stratumDecls,
                },
                Strata = Strata,
                PredToStratum = PredToStratum,
                PredToRules = PredToRules,
                PredToDecl = PredToDecl,
                Stats = Stats,
                Options = Options,
                PremiseOrders = PremiseOrders,
            };
            sub.Eval();
            Stats.Duration[i] = DateTime.UtcNow - start;
        }
    }

    public void Eval()
    {
        // First round.
        foreach (Clause clause in ProgramInfo.Rules)
        {
            if (!Options.PredicateAllowList(clause.Head.Predicate))
            {
                continue;
            }
            if (clause.Transform is not null && !clause.Transform.IsLetTransform())
            {
                continue;
            }
            List<DerivedTemporalFact> derived = OneStepEvalClause(clause, PremisesInOrder(clause));
            foreach (DerivedTemporalFact tf in derived)
            {
                if (tf.Interval is { } interval && TemporalStore is not null)
                {
                    TemporalStore.Add(tf.Atom, interval);
                    TemporalDeltaStore?.Add(tf.Atom, interval);
                }
                else
                {
                    DeltaStore.Add(tf.Atom);
                }
            }
        }

        if (DeltaStore.EstimateFactCount() > 0 ||
            (TemporalDeltaStore is not null && TemporalDeltaStore.EstimateFactCount() > 0))
        {
            Dictionary<PredicateSym, List<Clause>> deltaRuleMap = MakeDeltaRules(ProgramInfo.Decls, PredToRules);
            List<PredicateSym> deltaRulePreds = deltaRuleMap.Keys.ToList();
            if (Options.DeterministicOrder)
            {
                deltaRulePreds.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
            }
            var deltaRules = new List<Clause>();
            foreach (PredicateSym pred in deltaRulePreds)
            {
                deltaRules.AddRange(deltaRuleMap[pred]);
            }
            var deltaRulePremises = deltaRules.Select(PremisesInOrder).ToList();

            MergeDelta();
            while (true)
            {
                var newDeltaStore = new MultiIndexedArrayInMemoryStore();
                ITemporalFactStore? newTemporalDeltaStore = TemporalStore is null ? null : new TemporalStore();
                bool incrementalFactAdded = false;
                for (int i = 0; i < deltaRules.Count; i++)
                {
                    Clause deltaRule = deltaRules[i];
                    if (!Options.PredicateAllowList(deltaRule.Head.Predicate))
                    {
                        continue;
                    }
                    List<DerivedTemporalFact> derived = OneStepEvalClause(deltaRule, deltaRulePremises[i]);
                    foreach (DerivedTemporalFact tf in derived)
                    {
                        if (tf.Interval is { } interval && TemporalStore is not null)
                        {
                            bool added = TemporalStore.Add(tf.Atom, interval);
                            if (added && newTemporalDeltaStore is not null)
                            {
                                newTemporalDeltaStore.Add(tf.Atom, interval);
                                incrementalFactAdded = true;
                            }
                        }
                        else if (!Store.Contains(tf.Atom) && !DeltaStore.Contains(tf.Atom))
                        {
                            incrementalFactAdded = newDeltaStore.Add(tf.Atom) || incrementalFactAdded;
                        }
                        if (Options.CreatedFactLimit > 0 &&
                            newDeltaStore.EstimateFactCount() > Options.CreatedFactLimit)
                        {
                            throw new MangleException(
                                $"fact size limit reached evaluating \"{deltaRule}\" {newDeltaStore.EstimateFactCount()} > {Options.CreatedFactLimit}");
                        }
                    }
                }
                DeltaStore = newDeltaStore;
                TemporalDeltaStore = newTemporalDeltaStore;
                MergeDelta();
                if (Options.TotalFactLimit > 0 && Store.EstimateFactCount() > Options.TotalFactLimit)
                {
                    throw new MangleException(
                        $"fact size limit reached {Store.EstimateFactCount()} > {Options.TotalFactLimit}");
                }
                if (!incrementalFactAdded)
                {
                    break;
                }
            }
        }

        // Fixed point: apply do-transforms.
        foreach (Clause clause in ProgramInfo.Rules)
        {
            if (clause.Transform is null || clause.Transform.IsLetTransform())
            {
                continue;
            }
            if (clause.Premises is null || clause.Premises[0] is not Atom internalPremise)
            {
                throw new MangleException($"expected first premise of clause: {clause} to be an atom");
            }
            var substs = new List<ConstSubstList>();
            var inputFacts = new List<Atom>();
            foreach (Atom fact in Store.GetFacts(internalPremise))
            {
                var subst = new ConstSubstList();
                bool ok = true;
                for (int i = 0; i < internalPremise.Args.Count; i++)
                {
                    if (internalPremise.Args[i] is Variable v && v.Symbol != "_" && fact.Args[i] is Constant c)
                    {
                        BaseTerm? prev = subst.Get(v);
                        if (prev is not null)
                        {
                            if (!prev.Equals(c))
                            {
                                ok = false;
                                break;
                            }
                            continue;
                        }
                        subst.Extend(v, c);
                    }
                }
                if (ok)
                {
                    substs.Add(subst);
                    inputFacts.Add(fact);
                }
            }
            Transforms.EvalTransformWithInputFacts(clause.Head, clause.Transform, substs, inputFacts,
                (a, kind, groupKey, groupFacts) =>
                {
                    Atom evaluated = Mangle.Functional.Eval.EvalAtom(a, new ConstSubstList());
                    Options.Recorder?.DoEmit(clause, clause.Head, groupKey ?? [], groupFacts ?? [], evaluated);
                    return Store.Add(evaluated);
                });
        }
    }

    private List<Term> PremisesInOrder(Clause clause)
    {
        if (clause.Premises is null)
        {
            return [];
        }
        if (!Options.ReorderPremises)
        {
            return clause.Premises.ToList();
        }
        (Clause reordered, bool changed) = PremiseReordering.ReorderPremises(clause, PredToDecl);
        if (!changed)
        {
            return clause.Premises.ToList();
        }
        int newFacts = -1;
        for (int i = 0; i < clause.Premises.Count; i++)
        {
            if (clause.Premises[i] is Atom a && Engine.IsDeltaPredicate(a.Predicate))
            {
                newFacts = i;
            }
        }
        PremiseOrders.Add(new PremiseOrder(NormalizeRule(clause), NormalizeRule(reordered), newFacts));
        return reordered.Premises!.ToList();
    }

    private bool HasMergePredicate(PredicateSym pred, out FunDep fundep, out PredicateSym mergePred)
    {
        fundep = null!;
        mergePred = default;
        if (!PredToDecl.TryGetValue(pred, out Decl? decl))
        {
            return false;
        }
        IReadOnlyList<FunDep> fundeps = decl.FunDeps();
        if (fundeps.Count != 1)
        {
            return false;
        }
        var merge = decl.MergePredicate();
        if (merge is null)
        {
            return false;
        }
        fundep = fundeps[0];
        mergePred = merge.Value.Predicate;
        return true;
    }

    private static readonly ArgMode[] MergePredMode = [ArgMode.Input, ArgMode.Input, ArgMode.Output];

    public void MergeDelta()
    {
        foreach (Atom original in FactStoreExtensions.GetAllFacts(DeltaStore))
        {
            Atom fact = original;
            PredicateSym pred = fact.Predicate;
            if (!HasMergePredicate(pred, out FunDep fundep, out PredicateSym mergePred))
            {
                Store.Add(fact);
                continue;
            }
            if (fundep.Target.Count != 1)
            {
                throw new MangleException($"merging with |target vars| != 1 not implemented: [{string.Join(", ", fundep.Target)}]");
            }
            int targetColumn = fundep.Target[0];
            var queryArgs = new BaseTerm[pred.Arity];
            for (int i = 0; i < pred.Arity; i++)
            {
                queryArgs[i] = new Variable("_");
            }
            foreach (int idx in fundep.Source)
            {
                queryArgs[idx] = fact.Args[idx];
            }
            var queryExisting = new Atom(pred, queryArgs);
            bool existing = false;
            foreach (Atom existingFact in Store.GetFacts(queryExisting).ToList())
            {
                existing = true;
                if (fact.Equals(existingFact))
                {
                    continue;
                }
                bool merged = false;
                var mergeQuery = new Atom(mergePred,
                [
                    existingFact.Args[targetColumn],
                    fact.Args[targetColumn],
                    new Variable("_"),
                ]);
                try
                {
                    NewContext().EvalQuery(mergeQuery, MergePredMode, MangleUnionFind.New(), mergeFact =>
                    {
                        merged = true;
                        BaseTerm value = mergeFact.Args[2];
                        var args = fact.Args.ToList();
                        args[targetColumn] = value;
                        fact = new Atom(fact.Predicate, args);
                        if (!existingFact.Equals(fact))
                        {
                            if (Store is IFactStoreWithRemove remover)
                            {
                                remover.Remove(existingFact);
                            }
                            Store.Add(fact);
                            throw new BreakException();
                        }
                        return;
                    });
                }
                catch (BreakException)
                {
                    continue;
                }
                if (!merged)
                {
                    Store.Add(fact);
                }
            }
            if (!existing)
            {
                Store.Add(fact);
            }
        }
    }

    private sealed class BreakException : Exception { }

    private static Clause MakeSingleDeltaRule(Clause rule, int index)
    {
        var newPremises = new List<Term>();
        for (int j = 0; j < rule.Premises!.Count; j++)
        {
            Term subgoal = rule.Premises[j];
            if (index == j)
            {
                switch (subgoal)
                {
                    case Atom p:
                        newPremises.Add(Engine.MakeDeltaAtom(p));
                        break;
                    case TemporalLiteral tl when tl.Literal is Atom atom:
                        newPremises.Add(new TemporalLiteral(Engine.MakeDeltaAtom(atom), tl.Operator, tl.Interval));
                        break;
                    default:
                        newPremises.Add(subgoal);
                        break;
                }
            }
            else
            {
                newPremises.Add(subgoal);
            }
        }
        return new Clause(rule.Head, null, newPremises, rule.Transform);
    }

    private static Dictionary<PredicateSym, List<Clause>> MakeDeltaRules(
        IReadOnlyDictionary<PredicateSym, Decl> decls,
        IReadOnlyDictionary<PredicateSym, List<Clause>> predToRules)
    {
        var predToDeltaRules = new Dictionary<PredicateSym, List<Clause>>();
        foreach (Decl decl in decls.Values)
        {
            PredicateSym pred = decl.DeclaredAtom.Predicate;
            if (!predToRules.TryGetValue(pred, out List<Clause>? rules))
            {
                continue;
            }
            foreach (Clause clause in rules)
            {
                if (clause.Transform is not null && !clause.Transform.IsLetTransform())
                {
                    continue;
                }
                var deltaRules = new List<Clause>();
                for (int i = 0; i < clause.Premises!.Count; i++)
                {
                    Term subgoal = clause.Premises[i];
                    PredicateSym pred2 = default;
                    switch (subgoal)
                    {
                        case Atom p:
                            pred2 = p.Predicate;
                            break;
                        case TemporalLiteral tl when tl.Literal is Atom atom:
                            pred2 = atom.Predicate;
                            break;
                    }
                    if (pred2.Symbol is null || pred2.IsBuiltin())
                    {
                        continue;
                    }
                    if (decls.ContainsKey(pred2))
                    {
                        deltaRules.Add(MakeSingleDeltaRule(clause, i));
                    }
                }
                if (!predToDeltaRules.TryGetValue(pred, out List<Clause>? list))
                {
                    list = [];
                    predToDeltaRules[pred] = list;
                }
                list.AddRange(deltaRules);
            }
        }
        return predToDeltaRules;
    }

    private IReadOnlyList<Atom> ResolvePremiseFacts(IReadOnlyList<Term> premises, MangleUnionFind sol)
    {
        var result = new Atom?[premises.Count];
        for (int i = 0; i < premises.Count; i++)
        {
            Atom? atom = null;
            switch (premises[i])
            {
                case Atom a:
                    atom = a;
                    break;
                case TemporalLiteral tl when tl.Literal is Atom ta:
                    atom = ta;
                    break;
                default:
                    continue;
            }
            if (Engine.IsDeltaPredicate(atom.Predicate))
            {
                atom = Engine.MakeNormalAtom(atom);
            }
            try
            {
                result[i] = Mangle.Functional.Eval.EvalAtom(atom, sol);
            }
            catch (MangleException)
            {
                // Keep null.
            }
        }
        return result.Select(a => a ?? new Atom(default, [])).ToList();
    }

    private static Clause NormalizeRule(Clause rule)
    {
        if (rule.Premises is null)
        {
            return rule;
        }
        bool needs = rule.Premises.Any(p => p is Atom a && Engine.IsDeltaPredicate(a.Predicate));
        if (!needs)
        {
            return rule;
        }
        var premises = new List<Term>(rule.Premises.Count);
        foreach (Term p in rule.Premises)
        {
            switch (p)
            {
                case Atom a when Engine.IsDeltaPredicate(a.Predicate):
                    premises.Add(Engine.MakeNormalAtom(a));
                    break;
                case TemporalLiteral tl when tl.Literal is Atom ta && Engine.IsDeltaPredicate(ta.Predicate):
                    premises.Add(new TemporalLiteral(Engine.MakeNormalAtom(ta), tl.Operator, tl.Interval));
                    break;
                default:
                    premises.Add(p);
                    break;
            }
        }
        return new Clause(rule.Head, rule.HeadTime, premises, rule.Transform);
    }

    private List<DerivedTemporalFact> OneStepEvalClause(Clause clause, IReadOnlyList<Term> premises)
    {
        PredicateSym pred = clause.Head.Predicate;
        if (PredToDecl.TryGetValue(pred, out Decl? decl) && decl.DeferredPredicate())
        {
            return [];
        }

        var solutions = new List<MangleUnionFind> { MangleUnionFind.New() };
        foreach (Term term in premises)
        {
            var newSolutions = new List<MangleUnionFind>();
            foreach (MangleUnionFind s in solutions)
            {
                newSolutions.AddRange(OneStepEvalPremise(term, s, clause));
                if (Options.CreatedFactLimit > 0 && newSolutions.Count > Options.CreatedFactLimit)
                {
                    throw new MangleException($"fact size limit reached \"{clause.Head}\" {newSolutions.Count} > {Options.CreatedFactLimit}");
                }
            }
            solutions = newSolutions;
        }

        var facts = new List<DerivedTemporalFact>();
        foreach (MangleUnionFind sol in solutions)
        {
            Atom head = Mangle.Functional.Eval.EvalAtom(clause.Head, sol);
            Interval? interval = null;
            if (clause.HeadTime is { } headTime)
            {
                interval = ResolveHeadTime(headTime, sol);
            }

            if (clause.Transform is null)
            {
                if (Options.Recorder is not null)
                {
                    Clause normal = NormalizeRule(clause);
                    IReadOnlyList<Atom> premiseFacts = ResolvePremiseFacts(normal.Premises!, sol);
                    Options.Recorder.RuleFired(normal, head, sol, premiseFacts);
                }
                facts.Add(new DerivedTemporalFact(head, interval));
                continue;
            }

            ConstSubstList row = sol.AsConstSubstList();
            Clause normalized = NormalizeRule(clause);
            Transforms.EvalTransformWithInputFacts(head, clause.Transform, [row], null,
                (outAtom, kind, groupKey, inputFacts) =>
                {
                    if (Options.Recorder is not null)
                    {
                        if (kind == TransformKind.Let)
                        {
                            Options.Recorder.LetEmit(normalized, head, row, outAtom);
                        }
                        else
                        {
                            Options.Recorder.DoEmit(normalized, head, groupKey ?? [], inputFacts ?? [], outAtom);
                        }
                    }
                    facts.Add(new DerivedTemporalFact(outAtom, interval));
                    return true;
                });
            if (Options.TotalFactLimit > 0 && Store.EstimateFactCount() > Options.TotalFactLimit)
            {
                throw new MangleException($"fact size limit reached evaluating \"{clause.Head}\" {Store.EstimateFactCount()} > {Options.TotalFactLimit}");
            }
        }
        return facts;
    }

    private List<MangleUnionFind> OneStepEvalPremise(Term premise, MangleUnionFind subst, Clause clause)
    {
        switch (premise)
        {
            case Atom p:
            {
                if (Options.ExternalPredicates.TryGetValue(p.Predicate, out IExternalPredicateCallback? ext))
                {
                    if (!PredToDecl.TryGetValue(p.Predicate, out Decl? decl))
                    {
                        throw new MangleException($"no decl for predicate {p.Predicate}");
                    }
                    Mode mode = decl.Modes()[0];
                    Atom substP = Mangle.Functional.Eval.EvalAtom(p, subst);
                    var pushdown = new List<Term>();
                    if (ext.ShouldPushdown())
                    {
                        pushdown = GetPushdown(substP, mode.Args, clause, subst);
                    }
                    NewContext().EvalExternalQuery(substP, mode.Args, ext, pushdown, fact =>
                    {
                        Store.Add(fact);
                    });
                }

                Func<Atom, IEnumerable<Atom>> lookupFn;
                if (Engine.IsDeltaPredicate(p.Predicate))
                {
                    lookupFn = query => DeltaStore.GetFacts(Engine.MakeNormalAtom(query));
                }
                else
                {
                    lookupFn = Store.GetFacts;
                }
                if (PredToDecl.TryGetValue(p.Predicate, out Decl? pDecl) && pDecl.DeferredPredicate())
                {
                    return NewContext().EvalPremise(p, subst);
                }
                return PremiseAtom(p, lookupFn, subst);
            }
            case NegAtom n:
                return PremiseNegAtom(n.Atom, Store, subst);
            case Eq e:
                return PremiseEq(e.Left, e.Right, subst);
            case Ineq e:
                return PremiseIneq(e.Left, e.Right, subst);
            case TemporalLiteral tl:
            {
                ITemporalFactStore? store = TemporalStore;
                TemporalLiteral literal = tl;
                if (tl.Literal is Atom atom && Engine.IsDeltaPredicate(atom.Predicate))
                {
                    store = TemporalDeltaStore;
                    literal = new TemporalLiteral(Engine.MakeNormalAtom(atom), tl.Operator, tl.Interval);
                }
                if (store is null)
                {
                    throw new MangleException("temporal literal encountered but no temporal store configured");
                }
                return TemporalEvaluator.PremiseTemporalLiteral(literal, store, EvalTime, subst);
            }
            case TemporalAtom ta:
                if (TemporalStore is null)
                {
                    throw new MangleException("temporal atom encountered but no temporal store configured");
                }
                return TemporalEvaluator.PremiseTemporalLiteral(new TemporalLiteral(ta.Atom, null, ta.Interval), TemporalStore, EvalTime, subst);
            default:
                return [];
        }
    }

    public QueryContext NewContext() => new()
    {
        PredToRules = PredToRules,
        PredToDecl = PredToDecl,
        Store = Store,
        ExternalPredicates = Options.ExternalPredicates,
    };

    private static List<MangleUnionFind> PremiseAtom(Atom a, Func<Atom, IEnumerable<Atom>> lookupFn, MangleUnionFind subst)
    {
        Atom p = Mangle.Functional.Eval.EvalAtom(a, subst);
        var solutions = new List<MangleUnionFind>();
        if (p.Predicate.IsBuiltin())
        {
            DecideResult result = Builtin.Builtin.Decide(p, subst);
            if (!result.Ok)
            {
                return [];
            }
            solutions.AddRange(result.Substs);
            return solutions;
        }
        foreach (Atom fact in lookupFn(p))
        {
            try
            {
                solutions.Add(MangleUnionFind.UnifyTermsExtend(p.Args, fact.Args, subst));
            }
            catch (MangleException)
            {
                // Not unifiable.
            }
        }
        return solutions;
    }

    private static List<MangleUnionFind> PremiseNegAtom(Atom a, IReadOnlyFactStore store, MangleUnionFind subst)
    {
        Atom n = Mangle.Functional.Eval.EvalAtom(a, subst);
        if (n.Predicate.IsBuiltin())
        {
            DecideResult result = Builtin.Builtin.Decide(n, subst);
            return result.Ok ? [] : [subst];
        }
        foreach (Atom fact in store.GetFacts(n))
        {
            try
            {
                MangleUnionFind.UnifyTermsExtend(n.Args, fact.Args, subst);
                return [];
            }
            catch (MangleException)
            {
                // keep looking
            }
        }
        return [subst];
    }

    private static List<MangleUnionFind> PremiseEq(BaseTerm left, BaseTerm right, MangleUnionFind subst)
    {
        (BaseTerm l, BaseTerm r) = Mangle.Functional.Eval.EvalBaseTermPair(left, right, subst);
        try
        {
            return [MangleUnionFind.UnifyTermsExtend([l], [r], subst)];
        }
        catch (MangleException)
        {
            return [];
        }
    }

    private static List<MangleUnionFind> PremiseIneq(BaseTerm left, BaseTerm right, MangleUnionFind subst)
    {
        (BaseTerm l, BaseTerm r) = Mangle.Functional.Eval.EvalBaseTermPair(left, right, subst);
        foreach (BaseTerm t in new[] { l, r })
        {
            if (t is not Constant)
            {
                throw new MangleException($"inequality {l} != {r}: {t} is not bound");
            }
        }
        try
        {
            MangleUnionFind.UnifyTermsExtend([l], [r], subst);
            return [];
        }
        catch (MangleException)
        {
            return [subst];
        }
    }

    private static List<Term> GetPushdown(Atom premise, IReadOnlyList<ArgMode> mode, Clause clause, MangleUnionFind subst)
    {
        var outputVars = new List<Variable>();
        for (int i = 0; i < mode.Count; i++)
        {
            if (mode[i] == ArgMode.Output && premise.Args[i] is Variable v && v.Symbol != "_")
            {
                outputVars.Add(v);
            }
        }
        var pushdown = new List<Term>();
        foreach (Term subgoal in clause.Premises!)
        {
            if (subgoal.Equals(premise))
            {
                continue;
            }
            if (subgoal is Atom)
            {
                Term substituted = subgoal.ApplySubst(subst);
                var freeVars = new HashSet<Variable>();
                AstTerms.AddVars(premise, freeVars);
                foreach (Variable v in outputVars)
                {
                    if (freeVars.Contains(v))
                    {
                        pushdown.Add(substituted);
                    }
                }
            }
        }
        return pushdown;
    }

    private Interval? ResolveHeadTime(Interval headTime, MangleUnionFind subst)
    {
        TemporalBound start = ResolveBoundWithSubst(headTime.Start, subst);
        TemporalBound end = ResolveBoundWithSubst(headTime.End, subst);
        return Interval.New(start, end);
    }

    private TemporalBound ResolveBoundWithSubst(TemporalBound bound, MangleUnionFind subst)
    {
        switch (bound.Type)
        {
            case TemporalBoundType.TimestampBound:
                return bound;
            case TemporalBoundType.VariableBound:
            {
                BaseTerm term = subst.Get(bound.Variable)
                    ?? throw new MangleException($"variable {bound.Variable.Symbol} not bound in substitution");
                return term switch
                {
                    Constant { Type: ConstantType.NumberType } c =>
                        new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue),
                    Constant { Type: ConstantType.TimeType } c =>
                        new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue),
                    Constant c => throw new MangleException($"expected number or time constant for temporal bound, got {c.Type}"),
                    Variable v => throw new MangleException($"variable {v.Symbol} not fully resolved"),
                    _ => throw new MangleException($"unexpected term type for temporal bound: {term.GetType()}"),
                };
            }
            case TemporalBoundType.NegativeInfinityBound:
            case TemporalBoundType.PositiveInfinityBound:
                return bound;
            case TemporalBoundType.NowBound:
                return TemporalBound.FromTimestamp(EvalTime);
            default:
                throw new MangleException($"unknown bound type: {bound.Type}");
        }
    }
}

internal sealed record DerivedTemporalFact(Atom Atom, Interval? Interval);
