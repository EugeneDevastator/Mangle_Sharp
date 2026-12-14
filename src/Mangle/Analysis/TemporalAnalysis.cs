using Mangle.Ast;

namespace Mangle.Analysis;

/// <summary>Severity of a temporal warning.</summary>
public enum WarningSeverity
{
    Info,
    Warning,
    Critical,
}

/// <summary>A warning about a potentially problematic temporal rule.</summary>
public sealed record TemporalWarning(PredicateSym Predicate, string Message, WarningSeverity Severity)
{
    public override string ToString() => $"[{Severity.ToString().ToLowerInvariant()}] {Predicate.Symbol}: {Message}";
}

/// <summary>Checks for problematic recursive temporal rules.</summary>
public static class TemporalAnalysis
{
    public static List<TemporalWarning> CheckTemporalRecursion(ProgramInfo programInfo)
    {
        var warnings = new List<TemporalWarning>();
        var temporalPreds = new HashSet<PredicateSym>();
        foreach ((PredicateSym pred, Decl decl) in programInfo.Decls)
        {
            if (decl.IsTemporal())
            {
                temporalPreds.Add(pred);
            }
        }
        if (temporalPreds.Count == 0)
        {
            return warnings;
        }

        Stratification.DepGraph dep = BuildTemporalDepGraph(programInfo);
        List<Nodeset> sccs = dep.Sccs();

        foreach (Nodeset scc in sccs)
        {
            if (scc.Count == 1)
            {
                foreach (PredicateSym pred in scc)
                {
                    if (dep.TryGetValue(pred, out Dictionary<PredicateSym, bool>? edges) && edges.ContainsKey(pred))
                    {
                        if (temporalPreds.Contains(pred))
                        {
                            warnings.Add(new TemporalWarning(
                                pred,
                                "self-recursive temporal predicate may cause interval explosion; ensure coalescing or use interval limits",
                                WarningSeverity.Warning));
                        }
                    }
                }
            }
            else
            {
                bool hasTemporalPred = scc.Any(temporalPreds.Contains);
                if (hasTemporalPred)
                {
                    PredicateSym firstPred = scc.First();
                    warnings.Add(new TemporalWarning(
                        firstPred,
                        $"mutual recursion through temporal predicates may cause non-termination; {scc.Count} predicates in cycle",
                        WarningSeverity.Critical));
                }
            }
        }

        foreach (Clause rule in programInfo.Rules)
        {
            PredicateSym headPred = rule.Head.Predicate;
            if (!temporalPreds.Contains(headPred) || rule.Premises is null)
            {
                continue;
            }
            foreach (Term premise in rule.Premises)
            {
                if (premise is not TemporalLiteral tl || tl.Operator is not { } op)
                {
                    continue;
                }
                if (op.Type != TemporalOperatorType.DiamondPlus && op.Type != TemporalOperatorType.BoxPlus)
                {
                    continue;
                }
                PredicateSym litPred = default;
                switch (tl.Literal)
                {
                    case Atom a:
                        litPred = a.Predicate;
                        break;
                    case NegAtom n:
                        litPred = n.Atom.Predicate;
                        break;
                }
                if (litPred.Symbol is not null && IsInSameScc(headPred, litPred, sccs))
                {
                    warnings.Add(new TemporalWarning(
                        headPred,
                        "future operator (<+ or [+) in recursive temporal rule may cause unbounded fact generation",
                        WarningSeverity.Critical));
                }
            }
        }
        return warnings;
    }

    private static Stratification.DepGraph BuildTemporalDepGraph(ProgramInfo programInfo)
    {
        var dep = new Stratification.DepGraph();
        foreach (PredicateSym pred in programInfo.IdbPredicates)
        {
            dep.InitNode(pred);
        }
        foreach (Clause rule in programInfo.Rules)
        {
            PredicateSym headPred = rule.Head.Predicate;
            dep.InitNode(headPred);
            if (rule.Premises is null)
            {
                continue;
            }
            foreach (Term premise in rule.Premises)
            {
                PredicateSym bodyPred = default;
                switch (premise)
                {
                    case Atom p:
                        bodyPred = p.Predicate;
                        break;
                    case NegAtom n:
                        bodyPred = n.Atom.Predicate;
                        break;
                    case TemporalLiteral tl:
                        switch (tl.Literal)
                        {
                            case Atom a:
                                bodyPred = a.Predicate;
                                break;
                            case NegAtom nn:
                                bodyPred = nn.Atom.Predicate;
                                break;
                        }
                        break;
                    default:
                        continue;
                }
                if (programInfo.IdbPredicates.Contains(bodyPred))
                {
                    dep.AddEdge(headPred, bodyPred, false);
                }
            }
        }
        return dep;
    }

    private static bool IsInSameScc(PredicateSym pred1, PredicateSym pred2, IReadOnlyList<Nodeset> sccs) =>
        sccs.Any(scc => scc.Contains(pred1) && scc.Contains(pred2));
}
