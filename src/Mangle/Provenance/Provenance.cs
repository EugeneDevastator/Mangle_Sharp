using System.Security.Cryptography;
using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.UnionFind;

namespace Mangle.Provenance;

/// <summary>Distinguishes EDB leaves from derivations.</summary>
public enum ProofKind
{
    EDB,
    Derived,
    Absence,
    LetRow,
    DoAggregate,
}

/// <summary>One entry of a rule's substitution.</summary>
public readonly record struct Binding(Variable Var, Constant Value);

/// <summary>A node in the proof DAG. Shared sub-proofs point to the same node.</summary>
public sealed class ProofNode
{
    public required string ID { get; set; }
    public required Atom Fact { get; set; }
    public ProofKind Kind { get; set; }
    public Clause? Rule { get; set; }
    public string RuleID { get; set; } = string.Empty;
    public IReadOnlyList<Binding> Bindings { get; set; } = [];
    public IReadOnlyList<ProofNode> Premises { get; set; } = [];
    public IReadOnlyList<Constant> GroupKey { get; set; } = [];
    public string TransformText { get; set; } = string.Empty;
    public bool Partial { get; set; }
}

/// <summary>Explainer options.</summary>
public sealed class ExplainOptions
{
    public int MaxProofs { get; set; }
    public int MaxDepth { get; set; }
}

/// <summary>Computes proof trees for derived (IDB) facts.</summary>
public static class Provenance
{
    public const int DefaultMaxProofs = 1;
    public const int DefaultMaxDepth = 64;

    public static readonly MangleException ErrNoProof = new("provenance: no proof found");
    public static readonly MangleException ErrGoalNotGround = new("provenance: goal must be ground");

    /// <summary>Returns proof trees for the given ground goal (post-hoc, simple mode).</summary>
    public static List<ProofNode> Explain(
        ProgramInfo program, IReadOnlyFactStore store, Atom goal, ExplainOptions? options = null)
    {
        ExplainOptions opts = Normalize(options);
        if (!IsGround(goal))
        {
            throw ErrGoalNotGround;
        }
        var e = new Explainer(program, store, opts);
        List<ProofNode> proofs = e.ExplainGoal(goal, 0);
        if (proofs.Count == 0)
        {
            throw ErrNoProof;
        }
        return proofs;
    }

    internal static ExplainOptions Normalize(ExplainOptions? options)
    {
        options ??= new ExplainOptions();
        if (options.MaxProofs == 0)
        {
            options.MaxProofs = DefaultMaxProofs;
        }
        if (options.MaxDepth == 0)
        {
            options.MaxDepth = DefaultMaxDepth;
        }
        return options;
    }

    internal static bool IsGround(Atom a) => a.Args.All(arg => arg is Constant);

    internal static BaseTerm[] BaseTermsFrom(Atom a) => a.Args.ToArray();

    private sealed class Explainer
    {
        private readonly ProgramInfo _program;
        private readonly IReadOnlyFactStore _store;
        private readonly ExplainOptions _opts;
        private readonly Dictionary<ulong, List<ProofNode>> _cache = [];
        private readonly HashSet<ulong> _onStack = [];
        private readonly Dictionary<int, string> _ruleIds = [];

        public Explainer(ProgramInfo program, IReadOnlyFactStore store, ExplainOptions opts)
        {
            _program = program;
            _store = store;
            _opts = opts;
        }

        public List<ProofNode> ExplainGoal(Atom goal, int depth)
        {
            if (depth > _opts.MaxDepth)
            {
                return [new ProofNode { Fact = goal, Partial = true, ID = PartialID(goal) }];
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
                if (IsEdb(goal.Predicate) && _store.Contains(goal))
                {
                    proofs.Add(new ProofNode { ID = EdbProofID(goal), Fact = goal, Kind = ProofKind.EDB });
                }

                for (int ruleIdx = 0; ruleIdx < _program.Rules.Count; ruleIdx++)
                {
                    if (proofs.Count >= _opts.MaxProofs)
                    {
                        break;
                    }
                    Clause rule = _program.Rules[ruleIdx];
                    if (!rule.Head.Predicate.Equals(goal.Predicate))
                    {
                        continue;
                    }
                    if (rule.Transform is not null)
                    {
                        continue;
                    }
                    MangleUnionFind headUf;
                    try
                    {
                        headUf = MangleUnionFind.UnifyTermsExtend(rule.Head.Args, BaseTermsFrom(goal), MangleUnionFind.New());
                    }
                    catch (MangleException)
                    {
                        continue;
                    }
                    int remaining = _opts.MaxProofs - proofs.Count;
                    foreach (BodySolution sol in SolveBody(rule.Premises ?? [], headUf, depth, remaining))
                    {
                        if (proofs.Count >= _opts.MaxProofs)
                        {
                            break;
                        }
                        ProofNode proof = BuildProof(rule, ruleIdx, goal, sol);
                        proofs.Add(proof);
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

        private sealed class BodySolution
        {
            public required MangleUnionFind Subst;
            public required IReadOnlyList<Atom> PremiseAtoms;
            public required IReadOnlyList<ProofNode> SubProofs;
            public bool Partial;
        }

        private List<BodySolution> SolveBody(IReadOnlyList<Term> premises, MangleUnionFind uf, int depth, int need) =>
            SolveBodyRec(premises, uf, depth, need, [], [], false);

        private List<BodySolution> SolveBodyRec(
            IReadOnlyList<Term> premises,
            MangleUnionFind uf,
            int depth,
            int need,
            List<Atom> accAtoms,
            List<ProofNode> accProofs,
            bool partial)
        {
            if (premises.Count == 0)
            {
                return [new BodySolution { Subst = uf, PremiseAtoms = accAtoms, SubProofs = accProofs, Partial = partial }];
            }
            if (need <= 0)
            {
                return [];
            }
            Term first = premises[0];
            IReadOnlyList<Term> rest = premises.Skip(1).ToList();
            switch (first)
            {
                case Atom p:
                    return SolveAtomPremise(p, rest, uf, depth, need, accAtoms, accProofs, partial);
                case Eq eq:
                    return EvalEq(eq.Left, eq.Right, uf, true)
                        ? SolveBodyRec(rest, uf, depth, need, accAtoms, accProofs, partial)
                        : [];
                case Ineq ineq:
                    return EvalEq(ineq.Left, ineq.Right, uf, false)
                        ? SolveBodyRec(rest, uf, depth, need, accAtoms, accProofs, partial)
                        : [];
                case NegAtom neg:
                {
                    Atom ground;
                    try
                    {
                        ground = Eval.EvalAtom(neg.Atom, uf);
                    }
                    catch (MangleException)
                    {
                        return SolveBodyRec(rest, uf, depth, need, accAtoms, accProofs, true);
                    }
                    if (!IsGround(ground))
                    {
                        return SolveBodyRec(rest, uf, depth, need, accAtoms, accProofs, true);
                    }
                    if (_store.Contains(ground))
                    {
                        return [];
                    }
                    var leaf = new ProofNode { ID = AbsenceProofID(ground), Fact = ground, Kind = ProofKind.Absence };
                    return SolveBodyRec(rest, uf, depth, need,
                        [.. accAtoms, ground], [.. accProofs, leaf], partial);
                }
                default:
                    return SolveBodyRec(rest, uf, depth, need, accAtoms, accProofs, true);
            }
        }

        private List<BodySolution> SolveAtomPremise(
            Atom pAtom,
            IReadOnlyList<Term> rest,
            MangleUnionFind uf,
            int depth,
            int need,
            List<Atom> accAtoms,
            List<ProofNode> accProofs,
            bool partial)
        {
            Atom pattern = Eval.EvalAtom(pAtom, uf);
            var results = new List<BodySolution>();
            foreach (Atom fact in _store.GetFacts(pattern))
            {
                if (results.Count >= need)
                {
                    break;
                }
                MangleUnionFind extended;
                try
                {
                    extended = MangleUnionFind.UnifyTermsExtend(pattern.Args, fact.Args, uf);
                }
                catch (MangleException)
                {
                    continue;
                }
                List<ProofNode> subProofs = ExplainGoal(fact, depth + 1);
                if (subProofs.Count == 0)
                {
                    continue;
                }
                ProofNode sub = subProofs[0];
                List<BodySolution> tail = SolveBodyRec(rest, extended, depth, need - results.Count,
                    [.. accAtoms, fact], [.. accProofs, sub], partial || sub.Partial);
                results.AddRange(tail);
            }
            return results;
        }

        private ProofNode BuildProof(Clause rule, int ruleIdx, Atom goal, BodySolution sol)
        {
            if (!_ruleIds.TryGetValue(ruleIdx, out string? ruleId))
            {
                ruleId = RuleContentID(rule);
                _ruleIds[ruleIdx] = ruleId;
            }
            return new ProofNode
            {
                Fact = goal,
                Kind = ProofKind.Derived,
                Rule = rule,
                RuleID = ruleId,
                Bindings = ExtractBindings(rule, sol.Subst),
                Premises = sol.SubProofs,
                Partial = sol.Partial,
                ID = DerivedProofID(ruleId, goal, sol.SubProofs),
            };
        }

        private bool IsEdb(PredicateSym p) => _program.EdbPredicates.Contains(p);
    }

    // --- content-addressed IDs (128 bits, hex encoded) ---

    public static string ContentHashHex(params string[] parts)
    {
        using var sha = SHA256.Create();
        var sb = new StringBuilder();
        foreach (string p in parts)
        {
            sb.Append(p.Length).Append(':').Append(p).Append('\n');
        }
        byte[] sum = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(sum.AsSpan(0, 16)).ToLowerInvariant();
    }

    internal static string EdbProofID(Atom a) => "/proof/" + ContentHashHex("edb", a.ToString());

    internal static string AbsenceProofID(Atom a) => "/proof/" + ContentHashHex("absence", a.ToString());

    internal static string DerivedProofID(string ruleId, Atom goal, IReadOnlyList<ProofNode> subs)
    {
        var parts = new List<string> { "derived", ruleId, goal.ToString() };
        parts.AddRange(subs.Select(s => s.ID));
        return "/proof/" + ContentHashHex(parts.ToArray());
    }

    internal static string RuleContentID(Clause r) => "/rule/" + ContentHashHex("rule", r.ToString());

    internal static string PartialID(Atom a) => "/proof/partial/" + ContentHashHex("partial", a.ToString());

    internal static List<Binding> ExtractBindings(Clause rule, MangleUnionFind uf)
    {
        var result = new List<Binding>();
        foreach (Variable v in CollectVars(rule))
        {
            if (uf.Get(v) is Constant c)
            {
                result.Add(new Binding(v, c));
            }
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Var.Symbol, b.Var.Symbol));
        return result;
    }

    internal static List<Variable> CollectVars(Clause rule)
    {
        var seen = new Dictionary<string, Variable>(StringComparer.Ordinal);
        void AddFromAtom(Atom a)
        {
            foreach (BaseTerm arg in a.Args)
            {
                if (arg is Variable v && v.Symbol != "_")
                {
                    seen[v.Symbol] = v;
                }
            }
        }
        AddFromAtom(rule.Head);
        if (rule.Premises is not null)
        {
            foreach (Term p in rule.Premises)
            {
                if (p is Atom a)
                {
                    AddFromAtom(a);
                }
            }
        }
        return seen.Values.ToList();
    }

    private static bool EvalEq(BaseTerm l, BaseTerm r, MangleUnionFind uf, bool wantEqual)
    {
        BaseTerm lv = Eval.EvalExpr(l, uf);
        BaseTerm rv = Eval.EvalExpr(r, uf);
        bool eq = lv.Equals(rv);
        return wantEqual ? eq : !eq;
    }
}
