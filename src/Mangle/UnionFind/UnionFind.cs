using System.Text;
using Mangle.Ast;

namespace Mangle.UnionFind;

/// <summary>Union-find structure used for unification.</summary>
public sealed class MangleUnionFind : Subst
{
    private readonly Dictionary<BaseTerm, BaseTerm> _parent;

    public MangleUnionFind() => _parent = [];

    private MangleUnionFind(Dictionary<BaseTerm, BaseTerm> parent) => _parent = parent;

    internal IEnumerable<BaseTerm> ParentKeys => _parent.Keys;

    internal void Register(BaseTerm t) => _parent[t] = t;

    internal void SetParent(BaseTerm key, BaseTerm value) => _parent[key] = value;

    public static MangleUnionFind New() => new();

    public MangleUnionFind Clone() => new(new Dictionary<BaseTerm, BaseTerm>(_parent));

    /// <summary>Turns this structure into a substitution list.</summary>
    public ConstSubstList AsConstSubstList()
    {
        var subst = new ConstSubstList();
        foreach (BaseTerm k in _parent.Keys)
        {
            if (k is Variable v && Find(v) is Constant c)
            {
                subst.Extend(v, c);
            }
        }
        return subst;
    }

    public override string ToString()
    {
        var sb = new StringBuilder("{");
        foreach ((BaseTerm k, BaseTerm v) in _parent)
        {
            if (k.Equals(v))
            {
                continue;
            }
            sb.Append(' ').Append(k).Append("->").Append(v);
        }
        return sb.Append(" }").ToString();
    }

    private void Union(BaseTerm s, BaseTerm t)
    {
        BaseTerm? sroot = Find(s);
        BaseTerm? troot = Find(t);
        if (sroot is Constant)
        {
            _parent[troot!] = sroot;
        }
        else
        {
            _parent[sroot!] = troot!;
        }
    }

    /// <summary>Finds the representative of the set containing s, or null.</summary>
    public BaseTerm? Find(BaseTerm s)
    {
        BaseTerm child = s;
        if (!_parent.TryGetValue(child, out BaseTerm? parent))
        {
            return null;
        }
        while (!child.Equals(parent))
        {
            BaseTerm grandparent = _parent[parent];
            _parent[child] = grandparent;
            child = grandparent;
            parent = _parent[child];
        }
        return parent;
    }

    private bool Unify(Variable v, BaseTerm t)
    {
        BaseTerm? vroot = Find(v) ?? v;
        BaseTerm? troot = Find(t) ?? t;
        if (vroot.Equals(troot))
        {
            return true;
        }
        bool vconst = vroot is Constant;
        bool tconst = troot is Constant;
        if (vconst && tconst)
        {
            return false;
        }
        _parent[v] = vroot;
        _parent[t] = troot;
        Union(vroot, troot);
        return true;
    }

    /// <summary>Implements Subst: returns the representative, or the variable itself.</summary>
    public BaseTerm? Get(Variable v) => Find(v) ?? v;

    public static MangleUnionFind InitVars(IReadOnlyList<Variable> vars, IReadOnlyList<BaseTerm> terms)
    {
        if (vars.Count != terms.Count)
        {
            throw new MangleException("not of equal size");
        }
        var uf = new MangleUnionFind();
        for (int i = 0; i < vars.Count; i++)
        {
            BaseTerm t = terms[i];
            uf._parent[t] = t;
            uf._parent[vars[i]] = t;
        }
        return uf;
    }

    /// <summary>Unifies two same-length lists of relational terms (no apply-expressions).</summary>
    public static MangleUnionFind UnifyTerms(IReadOnlyList<BaseTerm> xs, IReadOnlyList<BaseTerm> ys)
    {
        if (xs.Count != ys.Count)
        {
            throw new MangleException("not of equal size");
        }
        var uf = new MangleUnionFind();
        var newXs = new List<BaseTerm>();
        var newYs = new List<BaseTerm>();
        for (int i = 0; i < xs.Count; i++)
        {
            BaseTerm x = xs[i];
            BaseTerm y = ys[i];
            if (x.Equals(new Variable("_")) || y.Equals(new Variable("_")))
            {
                continue;
            }
            uf._parent[x] = x;
            uf._parent[y] = y;
            newXs.Add(x);
            newYs.Add(y);
        }
        UnifyTermsUpdate(newXs, newYs, uf);
        return uf;
    }

    /// <summary>Unifies two same-length lists of relational terms, extending a base structure.</summary>
    public static MangleUnionFind UnifyTermsExtend(IReadOnlyList<BaseTerm> xs, IReadOnlyList<BaseTerm> ys, MangleUnionFind baseUf)
    {
        if (xs.Count != ys.Count)
        {
            throw new MangleException("not of equal size");
        }
        MangleUnionFind uf = baseUf.Clone();
        var newXs = new List<BaseTerm>();
        var newYs = new List<BaseTerm>();
        for (int i = 0; i < xs.Count; i++)
        {
            BaseTerm x = xs[i];
            BaseTerm y = ys[i];
            if (x.Equals(new Variable("_")) || y.Equals(new Variable("_")))
            {
                continue;
            }
            if (uf.Find(x) is null)
            {
                uf._parent[x] = x;
            }
            newXs.Add(x);
        }
        for (int i = 0; i < ys.Count; i++)
        {
            BaseTerm y = ys[i];
            BaseTerm x = xs[i];
            if (x.Equals(new Variable("_")) || y.Equals(new Variable("_")))
            {
                continue;
            }
            if (uf.Find(y) is null)
            {
                uf._parent[y] = y;
            }
            newYs.Add(y);
        }
        UnifyTermsUpdate(newXs, newYs, uf);
        return uf;
    }

    internal static void UnifyTermsUpdate(IReadOnlyList<BaseTerm> xs, IReadOnlyList<BaseTerm> ys, MangleUnionFind uf)
    {
        for (int i = 0; i < xs.Count; i++)
        {
            BaseTerm x = xs[i];
            BaseTerm y = ys[i];
            BaseTerm? xroot = uf.Find(x);
            BaseTerm? yroot = uf.Find(y);
            if (xroot is null || yroot is null)
            {
                throw new MangleException($"cannot find representative for {x} or {y}");
            }
            if (xroot.Equals(yroot))
            {
                continue;
            }
            if (xroot is Constant && yroot is Constant)
            {
                throw new MangleException($"cannot unify {xroot} {yroot}");
            }
            uf.Union(xroot, yroot);
        }
    }

    /// <summary>Unifies two type expressions (terms containing ApplyFn nodes).</summary>
    public static Dictionary<Variable, BaseTerm> UnifyTypeExpr(IReadOnlyList<BaseTerm> xs, IReadOnlyList<BaseTerm> ys)
    {
        if (xs.Count != ys.Count)
        {
            throw new MangleException("not of equal size");
        }
        var u = new UnionFindFun();
        u.UnifyFunctional(xs, ys);
        foreach (BaseTerm t in u.RelParentKeys())
        {
            if (t is Variable v)
            {
                BaseTerm? found = u.RelFind(v);
                if (found is not null)
                {
                    u.Subst[v] = found;
                }
            }
        }
        return u.Subst;
    }

    private sealed class UnionFindFun
    {
        public MangleUnionFind Rel = new();
        public Dictionary<Variable, BaseTerm> Subst = [];

        public IEnumerable<BaseTerm> RelParentKeys() => Rel.ParentKeys;

        public BaseTerm? RelFind(BaseTerm t) => Rel.Find(t);

        public void UnifyFunctional(IReadOnlyList<BaseTerm> xs, IReadOnlyList<BaseTerm> ys)
        {
            if (xs.Count != ys.Count)
            {
                throw new MangleException($"cannot unify [{string.Join(", ", xs)}] and [{string.Join(", ", ys)}]: different number of arguments");
            }
            for (int i = 0; i < xs.Count; i++)
            {
                UnifyOne(xs[i], ys[i]);
            }
        }

        private void UnifyOne(BaseTerm x, BaseTerm y)
        {
            ApplyFn? xApply = x as ApplyFn;
            ApplyFn? yApply = y as ApplyFn;

            if (xApply is null && yApply is null)
            {
                if (x.Equals(new Variable("_")) || y.Equals(new Variable("_")))
                {
                    return;
                }
                if (Rel.Find(x) is null)
                {
                    Rel.Register(x);
                }
                if (Rel.Find(y) is null)
                {
                    Rel.Register(y);
                }
                BaseTerm xroot = Rel.Find(x)!;
                BaseTerm yroot = Rel.Find(y)!;
                if (IsWildcardBound(xroot) || IsWildcardBound(yroot))
                {
                    if (xroot is Variable xv)
                    {
                        Rel.SetParent(xv, yroot);
                    }
                    else if (yroot is Variable yv)
                    {
                        Rel.SetParent(yv, xroot);
                    }
                    return;
                }
                MangleUnionFind.UnifyTermsUpdate([x], [y], Rel);
                return;
            }

            if (x is Variable v1 && yApply is not null)
            {
                BindVarTo(v1, yApply);
                return;
            }
            if (y is Variable v2 && xApply is not null)
            {
                BindVarTo(v2, xApply);
                return;
            }

            if (IsWildcardBound(x) || IsWildcardBound(y))
            {
                return;
            }

            bool xIsUnion = xApply is not null && xApply.Function.Equals(Symbols.Symbols.UnionType);
            bool yIsUnion = yApply is not null && yApply.Function.Equals(Symbols.Symbols.UnionType);
            if (xIsUnion || yIsUnion)
            {
                UnifyUnion(x, y);
                return;
            }
            if (xApply is null || yApply is null || !xApply.Function.Equals(yApply.Function))
            {
                throw new MangleException($"cannot unify {x} and {y}");
            }
            UnifyFunctional(xApply.Args, yApply.Args);
        }

        private void BindVarTo(Variable v, ApplyFn tpe)
        {
            if (Subst.TryGetValue(v, out BaseTerm? bound) && !bound.Equals(tpe) && !IsWildcardBound(bound))
            {
                throw new MangleException($"cannot unify {tpe} and {bound}");
            }
            BaseTerm? existing = Rel.Find(v);
            if (existing is not null && !existing.Equals(tpe) && !IsWildcardBound(existing))
            {
                throw new MangleException($"cannot unify {tpe} and {existing}");
            }
            Subst[v] = tpe;
        }

        private static bool IsWildcardBound(BaseTerm tpe) =>
            tpe.Equals(Constant.AnyBound) || tpe.Equals(Constant.BotBound);

        private void UnifyUnion(BaseTerm actual, BaseTerm declared)
        {
            ApplyFn? actualApply = actual as ApplyFn;
            ApplyFn? declaredApply = declared as ApplyFn;
            bool actualIsUnion = actualApply is not null && actualApply.Function.Equals(Symbols.Symbols.UnionType);
            bool declaredIsUnion = declaredApply is not null && declaredApply.Function.Equals(Symbols.Symbols.UnionType);

            if (actualIsUnion && declaredIsUnion)
            {
                foreach (BaseTerm alt in actualApply!.Args)
                {
                    UnifyWithSomeAlternative(alt, declaredApply!.Args);
                }
                return;
            }
            if (actualIsUnion)
            {
                foreach (BaseTerm alt in actualApply!.Args)
                {
                    UnifyOne(alt, declared);
                }
                return;
            }
            UnifyWithSomeAlternative(actual, declaredApply!.Args);
        }

        private void UnifyWithSomeAlternative(BaseTerm x, IReadOnlyList<BaseTerm> alternatives)
        {
            if (alternatives.Count == 0)
            {
                throw new MangleException($"cannot unify {x} with empty union");
            }
            MangleException? last = null;
            foreach (BaseTerm alt in alternatives)
            {
                (MangleUnionFind relSnapshot, Dictionary<Variable, BaseTerm> substSnapshot) = Snapshot();
                try
                {
                    UnifyOne(x, alt);
                    return;
                }
                catch (MangleException e)
                {
                    last = e;
                    Rel = relSnapshot;
                    Subst = substSnapshot;
                }
            }
            throw last!;
        }

        private (MangleUnionFind, Dictionary<Variable, BaseTerm>) Snapshot() =>
            (Rel.Clone(), new Dictionary<Variable, BaseTerm>(Subst));
    }
}
