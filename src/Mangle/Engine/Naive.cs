using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.UnionFind;

namespace Mangle.Engine;

/// <summary>Naive (non-incremental) bottom-up evaluation.</summary>
public static class NaiveEngine
{
    /// <summary>Evaluates a program naively, modifying the store in the process.</summary>
    public static void EvalProgramNaive(IReadOnlyList<Clause> program, SimpleInMemoryStore store)
    {
        var knownPredicates = new Dictionary<PredicateSym, Decl>();
        foreach (PredicateSym sym in store.ListPredicates())
        {
            knownPredicates[sym] = Decl.NewSyntheticFromSym(sym);
        }
        var sourceUnit = new Parse.SourceUnit([], program);
        ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(sourceUnit, knownPredicates);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = programInfo.EdbPredicates,
            IdbPredicates = programInfo.IdbPredicates,
            Rules = programInfo.Rules,
        });
        var engine = new Naive(store, programInfo, strata, predToStratum);
        engine.EvalStrata();
    }

    private sealed class Naive
    {
        private readonly SimpleInMemoryStore _store;
        private readonly ProgramInfo _programInfo;
        private readonly IReadOnlyList<Nodeset> _strata;
        private readonly Dictionary<PredicateSym, int> _predToStratum;

        public Naive(SimpleInMemoryStore store, ProgramInfo programInfo, IReadOnlyList<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum)
        {
            _store = store;
            _programInfo = programInfo;
            _strata = strata;
            _predToStratum = predToStratum;
        }

        public void EvalStrata()
        {
            foreach (Atom fact in _programInfo.InitialFacts)
            {
                _store.Add(Mangle.Functional.Eval.EvalAtom(fact, null));
            }
            for (int i = 0; i < _strata.Count; i++)
            {
                var edb = new HashSet<PredicateSym>();
                var idb = new HashSet<PredicateSym>();
                foreach ((PredicateSym sym, int stratum) in _predToStratum)
                {
                    if (stratum < i)
                    {
                        edb.Add(sym);
                    }
                    else if (stratum == i)
                    {
                        idb.Add(sym);
                    }
                }
                var rules = new List<Clause>();
                var decls = new Dictionary<PredicateSym, Decl>();
                foreach (Clause clause in _programInfo.Rules)
                {
                    if (idb.Contains(clause.Head.Predicate))
                    {
                        rules.Add(clause);
                        if (_programInfo.Decls.TryGetValue(clause.Head.Predicate, out Decl? decl))
                        {
                            decls[clause.Head.Predicate] = decl;
                        }
                    }
                }
                new Naive(_store, new ProgramInfo
                {
                    EdbPredicates = edb,
                    IdbPredicates = idb,
                    Rules = rules,
                    Decls = decls,
                }, _strata, _predToStratum).Eval();
            }
        }

        public void Eval()
        {
            while (true)
            {
                bool factAdded = false;
                foreach (Clause clause in _programInfo.Rules)
                {
                    if (clause.Transform is not null)
                    {
                        continue;
                    }
                    foreach (Atom fact in OneStepEvalClause(clause))
                    {
                        if (_store.Add(fact))
                        {
                            factAdded = true;
                        }
                    }
                }
                if (!factAdded)
                {
                    break;
                }
            }

            foreach (Clause clause in _programInfo.Rules)
            {
                if (clause.Transform is null || clause.Premises is null || clause.Premises[0] is not Atom internalPremise)
                {
                    continue;
                }
                var substs = new List<ConstSubstList>();
                foreach (Atom fact in _store.GetFacts(internalPremise))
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
                    }
                }
                Transforms.EvalTransform(clause.Head, clause.Transform, substs, a =>
                {
                    Atom evaluated = Mangle.Functional.Eval.EvalAtom(a, new ConstSubstList());
                    return _store.Add(evaluated);
                });
            }
        }

        private List<Atom> OneStepEvalClause(Clause clause)
        {
            var solutions = new List<MangleUnionFind> { MangleUnionFind.New() };
            if (clause.Premises is not null)
            {
                foreach (Term term in clause.Premises)
                {
                    var next = new List<MangleUnionFind>();
                    foreach (MangleUnionFind s in solutions)
                    {
                        next.AddRange(OneStepEvalPremise(term, s));
                    }
                    solutions = next;
                }
            }
            return solutions.Select(sol => (Atom)clause.Head.ApplySubst(sol)).ToList();
        }

        private List<MangleUnionFind> OneStepEvalPremise(Term premise, MangleUnionFind subst)
        {
            switch (premise)
            {
                case Atom a:
                {
                    Atom p = Mangle.Functional.Eval.EvalAtom(a, subst);
                    if (p.Predicate.IsBuiltin())
                    {
                        DecideResult result = Builtin.Builtin.Decide(p, subst);
                        return result.Ok ? result.Substs.ToList() : [];
                    }
                    var solutions = new List<MangleUnionFind>();
                    foreach (Atom fact in _store.GetFacts(p))
                    {
                        try
                        {
                            solutions.Add(MangleUnionFind.UnifyTermsExtend(p.Args, fact.Args, subst));
                        }
                        catch (MangleException)
                        {
                            // skip
                        }
                    }
                    return solutions;
                }
                case NegAtom n:
                {
                    Atom p = Mangle.Functional.Eval.EvalAtom(n.Atom, subst);
                    if (p.Predicate.IsBuiltin())
                    {
                        return Builtin.Builtin.Decide(p, subst).Ok ? [] : [subst];
                    }
                    foreach (Atom fact in _store.GetFacts(p))
                    {
                        try
                        {
                            MangleUnionFind.UnifyTermsExtend(p.Args, fact.Args, subst);
                            return [];
                        }
                        catch (MangleException)
                        {
                            // keep looking
                        }
                    }
                    return [subst];
                }
                case Eq e:
                {
                    (BaseTerm l, BaseTerm r) = Mangle.Functional.Eval.EvalBaseTermPair(e.Left, e.Right, subst);
                    try
                    {
                        return [MangleUnionFind.UnifyTermsExtend([l], [r], subst)];
                    }
                    catch (MangleException)
                    {
                        return [];
                    }
                }
                case Ineq e:
                {
                    (BaseTerm l, BaseTerm r) = Mangle.Functional.Eval.EvalBaseTermPair(e.Left, e.Right, subst);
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
                default:
                    return [];
            }
        }
    }
}
