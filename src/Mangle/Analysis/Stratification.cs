using Mangle.Ast;
using Mangle.Builtin;

namespace Mangle.Analysis;

/// <summary>A set of predicate symbols (a node set of the dependency graph).</summary>
public sealed class Nodeset : HashSet<PredicateSym>
{
    public Nodeset() { }
    public Nodeset(IEnumerable<PredicateSym> items) : base(items) { }
}

/// <summary>A program that may or may not be stratifiable.</summary>
public sealed class StratifiableProgram
{
    public required IReadOnlySet<PredicateSym> EdbPredicates { get; init; }
    public required IReadOnlySet<PredicateSym> IdbPredicates { get; init; }
    public required IReadOnlyList<Clause> Rules { get; init; }
}

/// <summary>Dependency graph and stratification (Kosaraju SCC + topological sort).</summary>
public static class Stratification
{
    public sealed class DepGraph : Dictionary<PredicateSym, Dictionary<PredicateSym, bool>>
    {
        public void InitNode(PredicateSym src)
        {
            if (!ContainsKey(src))
            {
                this[src] = [];
            }
        }

        public void AddEdge(PredicateSym src, PredicateSym dest, bool negated)
        {
            Dictionary<PredicateSym, bool> edges = this[src];
            if (negated)
            {
                edges[dest] = true;
                return;
            }
            if (!edges.TryGetValue(dest, out bool wasNegated) || !wasNegated)
            {
                edges[dest] = false;
            }
        }

        public DepGraph Transpose()
        {
            var rev = new DepGraph();
            foreach ((PredicateSym src, Dictionary<PredicateSym, bool> edges) in this)
            {
                foreach ((PredicateSym dest, bool negated) in edges)
                {
                    rev.InitNode(dest);
                    rev.AddEdge(dest, src, negated);
                }
            }
            return rev;
        }

        public List<Nodeset> Sccs()
        {
            var postorder = new List<PredicateSym>();
            var seen = new Nodeset();
            void Visit(PredicateSym node)
            {
                if (seen.Contains(node))
                {
                    return;
                }
                seen.Add(node);
                foreach (PredicateSym e in (this.TryGetValue(node, out Dictionary<PredicateSym, bool>? nodeEdges) ? (IEnumerable<PredicateSym>)nodeEdges.Keys : Array.Empty<PredicateSym>()))
                {
                    Visit(e);
                }
                postorder.Add(node);
            }
            foreach (PredicateSym node in Keys)
            {
                Visit(node);
            }

            DepGraph rev = Transpose();
            var sccs = new List<Nodeset>();
            seen = [];
            void RVisit(PredicateSym node, Nodeset scc)
            {
                if (seen.Contains(node))
                {
                    return;
                }
                seen.Add(node);
                scc.Add(node);
                foreach (PredicateSym e in (rev.TryGetValue(node, out Dictionary<PredicateSym, bool>? revEdges) ? (IEnumerable<PredicateSym>)revEdges.Keys : Array.Empty<PredicateSym>()))
                {
                    RVisit(e, scc);
                }
            }
            for (int i = postorder.Count - 1; i >= 0; i--)
            {
                PredicateSym top = postorder[i];
                if (!seen.Contains(top))
                {
                    var scc = new Nodeset();
                    RVisit(top, scc);
                    sccs.Add(scc);
                }
            }
            return sccs;
        }

        public (List<Nodeset> Strata, Dictionary<PredicateSym, int> PredToStratum) SortResult(
            List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratumMap)
        {
            var sorted = new List<int>();
            var seen = new HashSet<int>();
            void VisitStratum(int index)
            {
                if (!seen.Add(index))
                {
                    return;
                }
                foreach (PredicateSym sym in strata[index])
                {
                    foreach (PredicateSym d in (this.TryGetValue(sym, out Dictionary<PredicateSym, bool>? symEdges) ? (IEnumerable<PredicateSym>)symEdges.Keys : Array.Empty<PredicateSym>()))
                    {
                        if (predToStratumMap.TryGetValue(d, out int di)) VisitStratum(di);
                    }
                }
                sorted.Add(index);
            }
            for (int i = 0; i < strata.Count; i++)
            {
                VisitStratum(i);
            }

            var newStrata = new List<Nodeset>(strata.Count);
            var oldToNew = new Dictionary<int, int>();
            for (int i = 0; i < strata.Count; i++)
            {
                newStrata.Add(strata[sorted[i]]);
                oldToNew[sorted[i]] = i;
            }
            var newPredToStratumMap = new Dictionary<PredicateSym, int>(predToStratumMap.Count);
            foreach (PredicateSym sym in predToStratumMap.Keys)
            {
                newPredToStratumMap[sym] = oldToNew[predToStratumMap[sym]];
            }
            return (newStrata, newPredToStratumMap);
        }
    }

    private static DepGraph MakeDepGraph(StratifiableProgram program)
    {
        var dep = new DepGraph();
        foreach (Clause rule in program.Rules)
        {
            PredicateSym s = rule.Head.Predicate;
            dep.InitNode(s);
            if (rule.Premises is null)
            {
                continue;
            }
            foreach (Term premise in rule.Premises)
            {
                switch (premise)
                {
                    case Atom p:
                        if (Builtin.Builtin.Predicates.ContainsKey(p.Predicate))
                        {
                            continue;
                        }
                        if (!program.EdbPredicates.Contains(p.Predicate))
                        {
                            if (rule.Transform is null || rule.Transform.IsLetTransform())
                            {
                                dep.AddEdge(s, p.Predicate, false);
                            }
                            else
                            {
                                // Recursion through a do-transform is treated as negation.
                                dep.AddEdge(s, p.Predicate, true);
                            }
                        }
                        break;
                    case NegAtom n:
                        if (!program.EdbPredicates.Contains(n.Atom.Predicate))
                        {
                            dep.AddEdge(s, n.Atom.Predicate, true);
                        }
                        break;
                }
            }
        }
        return dep;
    }

    /// <summary>
    /// Checks whether a program can be stratified. Returns topologically sorted
    /// strata and a predicate-to-stratum map, or throws.
    /// </summary>
    public static (List<Nodeset> Strata, Dictionary<PredicateSym, int> PredToStratum) Stratify(StratifiableProgram program)
    {
        DepGraph dep = MakeDepGraph(program);
        List<Nodeset> strata = dep.Sccs();
        var predToStratum = new Dictionary<PredicateSym, int>();
        for (int i = 0; i < strata.Count; i++)
        {
            Nodeset c = strata[i];
            foreach (PredicateSym sym in c)
            {
                predToStratum[sym] = i;
            }
            foreach (PredicateSym sym in c)
            {
                foreach ((PredicateSym dest, bool negated) in dep[sym])
                {
                    if (!negated)
                    {
                        continue;
                    }
                    if (predToStratum.TryGetValue(dest, out int destStratum) && destStratum == i)
                    {
                        throw new MangleException("program cannot be stratified");
                    }
                }
            }
        }
        return dep.SortResult(strata, predToStratum);
    }
}
