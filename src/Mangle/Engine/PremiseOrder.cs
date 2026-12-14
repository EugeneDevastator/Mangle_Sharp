using Mangle.Ast;
using Mangle.Builtin;

namespace Mangle.Engine;

/// <summary>A rule whose premises were evaluated in a different order than written.</summary>
public sealed record PremiseOrder(Clause Rule, Clause Evaluated, int NewFacts);

/// <summary>
/// Chooses an evaluation order for rule premises so as to avoid building cross
/// products, while never moving a premise that may fail ahead of an earlier one.
/// </summary>
public static class PremiseReordering
{
    private enum PremiseKind
    {
        Atom,
        Builtin,
        Neg,
        Ineq,
        Eq,
    }

    private sealed class Premise
    {
        public PremiseKind Kind;
        public required Term Term;
        public List<Variable> Vars = [];
        public bool MayFail;
        public bool Wildcard;
        public Mode? Mode;
        public HashSet<Variable>? Out;
    }

    private static readonly Variable WildcardVariable = new("_");

    /// <summary>Returns the clause with reordered premises, and whether the order changed.</summary>
    public static (Clause Clause, bool Changed) ReorderPremises(Clause clause, IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        int[]? order = PremiseOrderOf(clause, decls);
        if (order is null)
        {
            return (clause, false);
        }
        var premises = new Term[order.Length];
        for (int i = 0; i < order.Length; i++)
        {
            premises[i] = clause.Premises![order[i]];
        }
        return (new Clause(clause.Head, clause.HeadTime, premises, clause.Transform), true);
    }

    private static int[]? PremiseOrderOf(Clause clause, IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        int n = clause.Premises?.Count ?? 0;
        if (n < 2 || clause.HeadTime is not null)
        {
            return null;
        }
        if (clause.Transform is not null && !clause.Transform.IsLetTransform())
        {
            return null;
        }
        if (decls.TryGetValue(clause.Head.Predicate, out Decl? headDecl) && !PlainDecl(headDecl))
        {
            return null;
        }

        var premises = new Premise[n];
        for (int i = 0; i < n; i++)
        {
            (Premise p, bool ok) = ClassifyPremise(clause.Premises![i], decls);
            if (!ok)
            {
                return null;
            }
            premises[i] = p;
        }

        var bound = new Dictionary<Variable, bool>();
        var placed = new bool[n];
        var order = new List<int>(n);

        bool Placeable(int i)
        {
            if (placed[i] || !Ready(premises[i], bound))
            {
                return false;
            }
            if (Waits(premises[i], bound))
            {
                for (int j = 0; j < i; j++)
                {
                    if (!placed[j])
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        int First(Func<Premise, bool> accept)
        {
            for (int i = 0; i < n; i++)
            {
                if (Placeable(i) && accept(premises[i]))
                {
                    return i;
                }
            }
            return -1;
        }

        while (order.Count < n)
        {
            int i = First(p => Filters(p, bound));
            if (i < 0)
            {
                i = First(p => p.Kind == PremiseKind.Eq);
            }
            if (i < 0)
            {
                i = First(p => Connected(p, bound));
            }
            if (i < 0)
            {
                i = First(_ => true);
            }
            if (i < 0)
            {
                return null;
            }
            placed[i] = true;
            order.Add(i);
            Bind(premises[i], bound);
        }

        for (int i = 0; i < order.Count; i++)
        {
            if (i != order[i])
            {
                return order.ToArray();
            }
        }
        return null;
    }

    private static bool PlainDecl(Decl decl) =>
        !decl.IsExternal() && !decl.DeferredPredicate() && !decl.IsTemporal() &&
        !decl.IsMaybeTemporal() && decl.Modes().Count == 0;

    private static (Premise, bool) ClassifyPremise(Term term, IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        var p = new Premise { Term = term };
        var vars = new HashSet<Variable>();
        AstTerms.AddVars(term, vars);
        p.Wildcard = vars.Contains(WildcardVariable);
        vars.Remove(WildcardVariable);
        p.Vars = vars.ToList();

        switch (term)
        {
            case Atom t:
                if (t.Predicate.IsBuiltin())
                {
                    if (!Builtin.Builtin.Predicates.TryGetValue(t.Predicate, out Mode? mode) ||
                        mode.Args.Count != t.Args.Count)
                    {
                        return (p, false);
                    }
                    p.Kind = PremiseKind.Builtin;
                    p.MayFail = true;
                    p.Mode = mode;
                    p.Out = [];
                    for (int i = 0; i < mode.Args.Count; i++)
                    {
                        if (t.Args[i] is Variable v &&
                            (mode.Args[i] & (ArgMode.Output | ArgMode.InputOutput)) != 0)
                        {
                            p.Out.Add(v);
                        }
                    }
                    return (p, true);
                }
                if (!PlainAtom(t, decls))
                {
                    return (p, false);
                }
                p.Kind = PremiseKind.Atom;
                return (p, true);
            case NegAtom t:
                if (!t.Atom.Predicate.IsBuiltin() && !PlainAtom(t.Atom, decls))
                {
                    return (p, false);
                }
                p.Kind = PremiseKind.Neg;
                p.MayFail = t.Atom.Predicate.IsBuiltin();
                return (p, true);
            case Ineq t:
                if (p.Wildcard)
                {
                    return (p, false);
                }
                p.Kind = PremiseKind.Ineq;
                p.MayFail = HasApply(t.Left) || HasApply(t.Right);
                return (p, true);
            case Eq t:
                if (p.Wildcard)
                {
                    return (p, false);
                }
                p.Kind = PremiseKind.Eq;
                p.MayFail = HasApply(t.Left) || HasApply(t.Right);
                return (p, true);
            default:
                return (p, false);
        }
    }

    private static bool PlainAtom(Atom atom, IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        foreach (BaseTerm arg in atom.Args)
        {
            if (HasApply(arg))
            {
                return false;
            }
        }
        PredicateSym pred = atom.Predicate;
        if (Engine.IsDeltaPredicate(pred))
        {
            pred = Engine.MakeNormalPredicate(pred);
        }
        return !decls.TryGetValue(pred, out Decl? decl) || (PlainDecl(decl) && !decl.NoReorder());
    }

    private static bool HasApply(BaseTerm term) => term is ApplyFn;

    private static bool AllBound(IReadOnlyList<Variable> vars, Dictionary<Variable, bool> bound) =>
        vars.All(v => bound.TryGetValue(v, out bool b) && b);

    private static bool Ready(Premise p, Dictionary<Variable, bool> bound)
    {
        switch (p.Kind)
        {
            case PremiseKind.Atom:
                return true;
            case PremiseKind.Builtin:
            {
                var boundSet = bound.Where(kv => kv.Value).Select(kv => kv.Key).ToHashSet();
                try
                {
                    p.Mode!.Check((Atom)p.Term, boundSet);
                }
                catch (MangleException)
                {
                    return false;
                }
                foreach (Variable v in p.Vars)
                {
                    if ((!bound.TryGetValue(v, out bool b) || !b) && !p.Out!.Contains(v))
                    {
                        return false;
                    }
                }
                return true;
            }
            case PremiseKind.Neg:
            case PremiseKind.Ineq:
                return AllBound(p.Vars, bound);
            case PremiseKind.Eq:
            {
                var eq = (Eq)p.Term;
                return EqSideReady(eq.Left, eq.Right, bound) || EqSideReady(eq.Right, eq.Left, bound);
            }
            default:
                return false;
        }
    }

    private static bool EqSideReady(BaseTerm target, BaseTerm expr, Dictionary<Variable, bool> bound)
    {
        var vars = new HashSet<Variable>();
        AstTerms.AddVars(expr, vars);
        if (vars.Any(v => !bound.TryGetValue(v, out bool b) || !b))
        {
            return false;
        }
        if (target is Variable)
        {
            return true;
        }
        vars = [];
        AstTerms.AddVars(target, vars);
        return vars.All(v => bound.TryGetValue(v, out bool b) && b);
    }

    private static bool Waits(Premise p, Dictionary<Variable, bool> bound) =>
        p.MayFail || p.Kind == PremiseKind.Neg || (p.Kind == PremiseKind.Atom && Filters(p, bound));

    private static bool Filters(Premise p, Dictionary<Variable, bool> bound)
    {
        if (p.Kind == PremiseKind.Atom && p.Wildcard)
        {
            return false;
        }
        return AllBound(p.Vars, bound);
    }

    private static bool Connected(Premise p, Dictionary<Variable, bool> bound)
    {
        switch (p.Kind)
        {
            case PremiseKind.Builtin:
                return true;
            case PremiseKind.Atom:
                foreach (BaseTerm arg in ((Atom)p.Term).Args)
                {
                    if (arg is Variable v && bound.TryGetValue(v, out bool b) && b)
                    {
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    private static void Bind(Premise p, Dictionary<Variable, bool> bound)
    {
        switch (p.Kind)
        {
            case PremiseKind.Atom:
            case PremiseKind.Builtin:
            case PremiseKind.Eq:
                foreach (Variable v in p.Vars)
                {
                    bound[v] = true;
                }
                break;
        }
    }
}
