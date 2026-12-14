using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Engine;

/// <summary>Data needed for top-down (backward-chaining) query evaluation.</summary>
public sealed class QueryContext
{
    public required Dictionary<PredicateSym, List<Clause>> PredToRules;
    public required Dictionary<PredicateSym, Decl> PredToDecl;
    public required IReadOnlyFactStore Store;
    public required Dictionary<PredicateSym, IExternalPredicateCallback> ExternalPredicates;

    /// <summary>Evaluates a query top-down, according to mode and union-find substitution.</summary>
    public void EvalQuery(Atom query, IReadOnlyList<ArgMode> mode, MangleUnionFind uf, Action<Atom> cb)
    {
        if (!PredToRules.TryGetValue(query.Predicate, out List<Clause>? rules))
        {
            return;
        }
        foreach (Clause clause in rules)
        {
            var vars = new List<BaseTerm>();
            var values = new List<BaseTerm>();
            for (int j = 0; j < clause.Head.Args.Count; j++)
            {
                if (clause.Head.Args[j] is Variable v && mode[j] == ArgMode.Input)
                {
                    vars.Add(v);
                    values.Add(query.Args[j]);
                }
            }
            MangleUnionFind subst;
            try
            {
                subst = MangleUnionFind.UnifyTermsExtend(vars, values, uf);
            }
            catch (MangleException)
            {
                continue;
            }
            var sols = new List<MangleUnionFind> { subst };
            if (clause.Premises is not null)
            {
                foreach (Term premise in clause.Premises)
                {
                    var next = new List<MangleUnionFind>();
                    foreach (MangleUnionFind s in sols)
                    {
                        next.AddRange(EvalPremise(premise, s));
                    }
                    sols = next;
                }
            }
            foreach (MangleUnionFind s in sols)
            {
                cb((Atom)clause.Head.ApplySubst(s));
            }
        }
    }

    /// <summary>Evaluates an external query.</summary>
    public void EvalExternalQuery(
        Atom query,
        IReadOnlyList<ArgMode> mode,
        IExternalPredicateCallback ext,
        IReadOnlyList<Term> pushdown,
        Action<Atom> cb)
    {
        // Step 1: if we already have facts, do nothing.
        if (Store.GetFacts(query).Any())
        {
            return;
        }
        var inputs = new List<Constant>();
        var filters = new List<BaseTerm>();
        for (int i = 0; i < query.Args.Count; i++)
        {
            if (mode[i] == ArgMode.Input)
            {
                inputs.Add((Constant)query.Args[i]);
            }
            else
            {
                filters.Add(query.Args[i]);
            }
        }
        if (!ext.ShouldQuery(inputs, filters, pushdown))
        {
            return;
        }
        bool hasFilters = filters.Any(f => f is not Variable);
        ext.ExecuteQuery(inputs, filters, pushdown, output =>
        {
            int j = 0;
            var args = new BaseTerm[query.Predicate.Arity];
            for (int i = 0; i < query.Args.Count; i++)
            {
                if (mode[i] == ArgMode.Input)
                {
                    args[i] = query.Args[i];
                }
                else if (!hasFilters)
                {
                    args[i] = output[j];
                    j++;
                }
                else
                {
                    BaseTerm res = output[j];
                    if (query.Args[i] is not Constant c || c.Equals(res))
                    {
                        args[i] = res;
                        j++;
                    }
                    else
                    {
                        return;
                    }
                }
            }
            cb(new Atom(query.Predicate, args));
        });
    }

    /// <summary>Evaluates a single premise top-down.</summary>
    public List<MangleUnionFind> EvalPremise(Term premise, MangleUnionFind subst)
    {
        switch (premise)
        {
            case Atom p:
            {
                Atom evaluated = Mangle.Functional.Eval.EvalAtom(p, subst);
                if (PredToDecl.TryGetValue(evaluated.Predicate, out Decl? decl) && decl.DeferredPredicate())
                {
                    var solutions = new List<MangleUnionFind>();
                    EvalQuery(evaluated, decl.Modes()[0].Args, subst, fact =>
                    {
                        try
                        {
                            solutions.Add(MangleUnionFind.UnifyTermsExtend(evaluated.Args, fact.Args, subst));
                        }
                        catch (MangleException)
                        {
                            // skip
                        }
                    });
                    return solutions;
                }
                return PremiseAtom(evaluated, Store.GetFacts, subst);
            }
            case NegAtom n:
                return PremiseNegAtom(n.Atom, Store, subst);
            case Eq e:
                return PremiseEq(e.Left, e.Right, subst);
            case Ineq e:
                return PremiseIneq(e.Left, e.Right, subst);
            default:
                return [];
        }
    }

    private static List<MangleUnionFind> PremiseAtom(Atom a, Func<Atom, IEnumerable<Atom>> lookup, MangleUnionFind subst)
    {
        Atom p = Mangle.Functional.Eval.EvalAtom(a, subst);
        var solutions = new List<MangleUnionFind>();
        if (p.Predicate.IsBuiltin())
        {
            DecideResult result = Builtin.Builtin.Decide(p, subst);
            if (result.Ok)
            {
                solutions.AddRange(result.Substs);
            }
            return solutions;
        }
        foreach (Atom fact in lookup(p))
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

    private static List<MangleUnionFind> PremiseNegAtom(Atom a, IReadOnlyFactStore store, MangleUnionFind subst)
    {
        Atom n = Mangle.Functional.Eval.EvalAtom(a, subst);
        if (n.Predicate.IsBuiltin())
        {
            return Builtin.Builtin.Decide(n, subst).Ok ? [] : [subst];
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
}
