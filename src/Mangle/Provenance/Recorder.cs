using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.UnionFind;

namespace Mangle.Provenance;

public enum EventKind
{
    Rule,
    Let,
    Do,
}

/// <summary>One recorded derivation.</summary>
public sealed class Event
{
    public EventKind Kind { get; set; }
    public required Clause Rule { get; set; }
    public required Atom Head { get; set; }
    public MangleUnionFind? Subst { get; set; }
    public ConstSubstList? Row { get; set; }
    public IReadOnlyList<Atom> PremiseFacts { get; set; } = [];
    public IReadOnlyList<Constant> GroupKey { get; set; } = [];
    public IReadOnlyList<Atom> InputFacts { get; set; } = [];
    public required Atom Output { get; set; }
    public string TransformText { get; set; } = string.Empty;
}

/// <summary>Buffers every derivation event in memory.</summary>
public sealed class MemoryRecorder : IDerivationRecorder
{
    private readonly Dictionary<ulong, List<Event>> _byOutputHash = [];
    private readonly List<Event> _all = [];

    public static MemoryRecorder New() => new();

    public void RuleFired(Clause rule, Atom head, Subst subst, IReadOnlyList<Atom> premiseFacts)
    {
        Add(new Event
        {
            Kind = EventKind.Rule,
            Rule = rule,
            Head = head,
            Subst = subst as MangleUnionFind,
            PremiseFacts = premiseFacts.ToList(),
            Output = head,
        });
    }

    public void LetEmit(Clause rule, Atom head, ConstSubstList row, Atom output)
    {
        Add(new Event
        {
            Kind = EventKind.Let,
            Rule = rule,
            Head = head,
            Row = row,
            Output = output,
            TransformText = rule.Transform?.ToString() ?? string.Empty,
        });
    }

    public void DoEmit(Clause rule, Atom head, IReadOnlyList<Constant> groupKey, IReadOnlyList<Atom> groupFacts, Atom output)
    {
        Add(new Event
        {
            Kind = EventKind.Do,
            Rule = rule,
            Head = head,
            GroupKey = groupKey.ToList(),
            InputFacts = groupFacts.ToList(),
            Output = output,
            TransformText = rule.Transform?.ToString() ?? string.Empty,
        });
    }

    private void Add(Event ev)
    {
        _all.Add(ev);
        ulong h = ev.Output.Hash();
        if (!_byOutputHash.TryGetValue(h, out List<Event>? list))
        {
            list = [];
            _byOutputHash[h] = list;
        }
        list.Add(ev);
    }

    public IReadOnlyList<Event> Events() => _all;

    /// <summary>Returns events concluding the given atom, in a stable order.</summary>
    public List<Event> EventsFor(Atom a)
    {
        var output = new List<Event>();
        if (_byOutputHash.TryGetValue(a.Hash(), out List<Event>? events))
        {
            foreach (Event ev in events)
            {
                if (ev.Output.Equals(a))
                {
                    output.Add(ev);
                }
            }
        }
        var keyed = output.Select(ev => (Key: EventKey(ev), Event: ev)).ToList();
        keyed.Sort((x, y) => CompareKeys(x.Key, y.Key));
        return keyed.Select(k => k.Event).ToList();
    }

    private static int CompareKeys(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            int c = string.CompareOrdinal(a[i], b[i]);
            if (c != 0)
            {
                return c;
            }
        }
        return a.Count.CompareTo(b.Count);
    }

    private static List<string> EventKey(Event ev)
    {
        var key = new List<string> { ev.Rule.ToString() ?? string.Empty };
        key.AddRange(ev.PremiseFacts.Select(f => f.ToString() ?? string.Empty));
        key.AddRange(ev.InputFacts.Select(f => f.ToString() ?? string.Empty).OrderBy(s => s, StringComparer.Ordinal));
        if (ev.Row is not null)
        {
            foreach (Variable v in ev.Row.Domain.OrderBy(v => v.Symbol, StringComparer.Ordinal))
            {
                key.Add(v.Symbol);
                key.Add(ev.Row.Get(v)?.ToString() ?? string.Empty);
            }
        }
        return key;
    }

    /// <summary>Assembles proof trees from a recording.</summary>
    public static List<ProofNode> BuildFromRecording(
        MemoryRecorder rec, IReadOnlyFactStore store, Atom goal, ExplainOptions? options = null)
    {
        ExplainOptions opts = Provenance.Normalize(options);
        if (!Provenance.IsGround(goal))
        {
            throw Provenance.ErrGoalNotGround;
        }
        var b = new Builder(rec, store, opts);
        List<ProofNode> proofs = b.Build(goal, 0);
        if (proofs.Count == 0)
        {
            throw Provenance.ErrNoProof;
        }
        return proofs;
    }

    private sealed class Builder
    {
        private readonly MemoryRecorder _rec;
        private readonly IReadOnlyFactStore _store;
        private readonly ExplainOptions _opts;
        private readonly Dictionary<ulong, List<ProofNode>> _cache = [];
        private readonly HashSet<ulong> _onStack = [];
        private readonly Dictionary<string, string> _ruleIds = new(StringComparer.Ordinal);

        public Builder(MemoryRecorder rec, IReadOnlyFactStore store, ExplainOptions opts)
        {
            _rec = rec;
            _store = store;
            _opts = opts;
        }

        public List<ProofNode> Build(Atom goal, int depth)
        {
            if (depth > _opts.MaxDepth)
            {
                return [new ProofNode { Fact = goal, Partial = true, ID = Provenance.PartialID(goal) }];
            }
            ulong h = goal.Hash();
            if (_cache.TryGetValue(h, out List<ProofNode>? cached))
            {
                return cached;
            }
            if (!_onStack.Add(h))
            {
                return [];
            }
            try
            {
                var proofs = new List<ProofNode>();
                List<Event> events = _rec.EventsFor(goal);
                if (events.Count == 0)
                {
                    if (_store.Contains(goal))
                    {
                        proofs.Add(new ProofNode { ID = Provenance.EdbProofID(goal), Fact = goal, Kind = ProofKind.EDB });
                    }
                    _cache[h] = proofs;
                    return proofs;
                }
                foreach (Event ev in events)
                {
                    if (proofs.Count >= _opts.MaxProofs)
                    {
                        break;
                    }
                    ProofNode? p = BuildFromEvent(ev, depth);
                    if (p is not null)
                    {
                        proofs.Add(p);
                    }
                }
                _cache[h] = proofs;
                return proofs;
            }
            finally
            {
                _onStack.Remove(h);
            }
        }

        private string RuleId(Clause r)
        {
            string key = r.ToString() ?? string.Empty;
            if (_ruleIds.TryGetValue(key, out string? id))
            {
                return id;
            }
            id = Provenance.RuleContentID(r);
            _ruleIds[key] = id;
            return id;
        }

        private ProofNode? BuildFromEvent(Event ev, int depth)
        {
            string ruleId = RuleId(ev.Rule);
            return ev.Kind switch
            {
                EventKind.Rule => BuildRule(ev, ruleId, depth),
                EventKind.Let => BuildLet(ev, ruleId, depth),
                EventKind.Do => BuildDo(ev, ruleId, depth),
                _ => null,
            };
        }

        private ProofNode BuildRule(Event ev, string ruleId, int depth)
        {
            var premiseProofs = new List<ProofNode>();
            bool partial = false;
            IReadOnlyList<Term> premises = ev.Rule.Premises ?? [];
            for (int i = 0; i < premises.Count; i++)
            {
                switch (premises[i])
                {
                    case Atom:
                    {
                        Atom fact = i < ev.PremiseFacts.Count ? ev.PremiseFacts[i] : new Atom(default, []);
                        if (fact.Predicate.Symbol is null || fact.Predicate.Symbol.Length == 0)
                        {
                            partial = true;
                            continue;
                        }
                        List<ProofNode> sub = Build(fact, depth + 1);
                        if (sub.Count == 0)
                        {
                            partial = true;
                            continue;
                        }
                        premiseProofs.Add(sub[0]);
                        break;
                    }
                    case NegAtom neg:
                    {
                        Atom ground = (Atom)neg.Atom.ApplySubst(ev.Subst);
                        if (!Provenance.IsGround(ground))
                        {
                            partial = true;
                            continue;
                        }
                        if (_store.Contains(ground))
                        {
                            partial = true;
                            continue;
                        }
                        premiseProofs.Add(new ProofNode
                        {
                            ID = Provenance.AbsenceProofID(ground),
                            Fact = ground,
                            Kind = ProofKind.Absence,
                        });
                        break;
                    }
                    case Eq:
                    case Ineq:
                        break;
                    default:
                        partial = true;
                        break;
                }
            }
            return new ProofNode
            {
                Fact = ev.Output,
                Kind = ProofKind.Derived,
                Rule = ev.Rule,
                RuleID = ruleId,
                Bindings = ev.Subst is not null ? Provenance.ExtractBindings(ev.Rule, ev.Subst) : [],
                Premises = premiseProofs,
                Partial = partial,
                ID = Provenance.DerivedProofID(ruleId, ev.Output, premiseProofs),
            };
        }

        private ProofNode BuildLet(Event ev, string ruleId, int depth)
        {
            var premiseProofs = new List<ProofNode>();
            bool partial = false;
            foreach (Term p in ev.Rule.Premises ?? [])
            {
                if (p is not Atom atom)
                {
                    continue;
                }
                Atom ground = (Atom)atom.ApplySubst(ev.Row);
                if (!Provenance.IsGround(ground))
                {
                    partial = true;
                    continue;
                }
                List<ProofNode> sub = Build(ground, depth + 1);
                if (sub.Count == 0)
                {
                    if (_store.Contains(ground))
                    {
                        sub = [new ProofNode { ID = Provenance.EdbProofID(ground), Fact = ground, Kind = ProofKind.EDB }];
                    }
                    else
                    {
                        partial = true;
                        continue;
                    }
                }
                premiseProofs.Add(sub[0]);
            }
            return new ProofNode
            {
                Fact = ev.Output,
                Kind = ProofKind.LetRow,
                Rule = ev.Rule,
                RuleID = ruleId,
                Premises = premiseProofs,
                TransformText = ev.TransformText,
                Partial = partial,
                ID = Provenance.DerivedProofID(ruleId, ev.Output, premiseProofs),
            };
        }

        private ProofNode BuildDo(Event ev, string ruleId, int depth)
        {
            var premiseProofs = new List<ProofNode>();
            bool partial = false;
            foreach (Atom f in ev.InputFacts)
            {
                List<ProofNode> sub = Build(f, depth + 1);
                if (sub.Count == 0)
                {
                    if (_store.Contains(f))
                    {
                        sub = [new ProofNode { ID = Provenance.EdbProofID(f), Fact = f, Kind = ProofKind.EDB }];
                    }
                    else
                    {
                        partial = true;
                        continue;
                    }
                }
                premiseProofs.Add(sub[0]);
            }
            premiseProofs.Sort((a, b) => string.CompareOrdinal(a.ID, b.ID));
            return new ProofNode
            {
                Fact = ev.Output,
                Kind = ProofKind.DoAggregate,
                Rule = ev.Rule,
                RuleID = ruleId,
                GroupKey = ev.GroupKey,
                Premises = premiseProofs,
                TransformText = ev.TransformText,
                Partial = partial,
                ID = Provenance.DerivedProofID(ruleId, ev.Output, premiseProofs),
            };
        }
    }
}
