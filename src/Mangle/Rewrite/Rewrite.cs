using Mangle.Analysis;
using Mangle.Ast;

namespace Mangle.Rewrite;

/// <summary>Rewrites rules of a stratum so transforms only appear on single-atom clauses.</summary>
public static class Rewrite
{
    private static bool IsSingleAtomPremise(IReadOnlyList<Term>? premises) =>
        premises is { Count: 1 } && premises[0] is Atom;

    /// <summary>Transforms each clause of a stratum.</summary>
    public static StratifiableProgram RewriteProgram(StratifiableProgram stratum)
    {
        int counter = 0;
        var newRules = new List<Clause>();
        foreach (Clause clause in stratum.Rules)
        {
            if (clause.Transform is null || clause.Transform.IsLetTransform() || IsSingleAtomPremise(clause.Premises))
            {
                newRules.Add(clause);
                continue;
            }

            PredicateSym p = clause.Head.Predicate;
            var vars = new HashSet<Variable>();
            foreach (Term premise in clause.Premises!)
            {
                GetVars(premise, vars);
            }
            vars.Remove(new Variable("_"));

            counter++;
            var internalPred = new PredicateSym($"{p.Symbol}{counter}{PredicateSym.InternalPredicateSuffix}", vars.Count);
            Atom newHead = MakeHead(internalPred, vars);
            newRules.Add(new Clause(newHead, null, clause.Premises, null));
            newRules.Add(new Clause(clause.Head, clause.HeadTime, [newHead], clause.Transform));
        }
        return new StratifiableProgram
        {
            EdbPredicates = stratum.EdbPredicates,
            IdbPredicates = stratum.IdbPredicates,
            Rules = newRules,
        };
    }

    private static Atom MakeHead(PredicateSym sym, HashSet<Variable> vars)
    {
        var orderedVars = vars.Cast<BaseTerm>().OrderBy(v => v.Hash()).ToList();
        return new Atom(sym, orderedVars);
    }

    private static void GetVars(Term term, HashSet<Variable> vars)
    {
        switch (term)
        {
            case Atom a:
                AstTerms.AddVars(a, vars);
                break;
            case Eq e:
                AstTerms.AddVars(e.Left, vars);
                AstTerms.AddVars(e.Right, vars);
                break;
        }
    }
}
