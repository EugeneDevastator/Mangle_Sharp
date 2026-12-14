namespace Mangle.Ast;

/// <summary>
/// A term is the building block of Datalog programs: constants, variables,
/// atoms, negated atoms, equalities and inequalities.
/// </summary>
public interface Term
{
    /// <summary>Syntactic (structural) equality.</summary>
    bool Equals(Term? other);

    /// <summary>Returns a new term with the substitution applied.</summary>
    Term ApplySubst(Subst? subst);
}

/// <summary>A term that can appear as an argument: constant, variable or function application.</summary>
public interface BaseTerm : Term
{
    ulong Hash();
    BaseTerm ApplySubstBase(Subst? subst);
}

/// <summary>A substitution maps variables to base terms.</summary>
public interface Subst
{
    /// <summary>Returns the term the variable maps to, or null when not in the domain.</summary>
    BaseTerm? Get(Variable variable);
}

/// <summary>A substitution backed by a dictionary.</summary>
public sealed class SubstMap : Dictionary<Variable, BaseTerm>, Subst
{
    public SubstMap() { }
    public SubstMap(IDictionary<Variable, BaseTerm> other) : base(other) { }
    public SubstMap(int capacity) : base(capacity) { }

    public BaseTerm? Get(Variable variable) => TryGetValue(variable, out BaseTerm? term) ? term : null;
}

/// <summary>A substitution backed by a map from variables to constants.</summary>
public sealed class ConstSubstMap : Dictionary<Variable, Constant>, Subst
{
    public BaseTerm? Get(Variable variable) => TryGetValue(variable, out Constant? term) ? term : null;

    public IReadOnlyList<Variable> Domain => Keys.ToList();
}

/// <summary>One (variable, constant) binding.</summary>
public readonly record struct ConstSubstPair(Variable Variable, Constant Constant);

/// <summary>A substitution backed by a list of bindings.</summary>
public sealed class ConstSubstList : List<ConstSubstPair>, Subst
{
    public ConstSubstList() { }
    public ConstSubstList(IEnumerable<ConstSubstPair> pairs) : base(pairs) { }

    public BaseTerm? Get(Variable variable)
    {
        foreach (ConstSubstPair pair in this)
        {
            if (pair.Variable.Equals(variable))
            {
                return pair.Constant;
            }
        }
        return null;
    }

    public ConstSubstList Extend(Variable variable, Constant constant)
    {
        Add(new ConstSubstPair(variable, constant));
        return this;
    }

    public IReadOnlyList<Variable> Domain => this.Select(p => p.Variable).ToList();

    /// <summary>Turns this substitution into a tuple over the given domain.</summary>
    public Constant[] GetRow(IReadOnlyList<Variable> domain)
    {
        var result = new Constant[domain.Count];
        for (int i = 0; i < domain.Count; i++)
        {
            result[i] = (Constant)Get(domain[i])!;
        }
        return result;
    }
}

/// <summary>A variable, identified by its name.</summary>
public readonly record struct Variable(string Symbol) : BaseTerm
{
    public ulong Hash() => AstHash.TermHash(Symbol, [this]);

    public override string ToString() => Symbol;

    public bool Equals(Term? other) => other is Variable v && Symbol == v.Symbol;

    public Term ApplySubst(Subst? subst) => ApplySubstBase(subst);

    public BaseTerm ApplySubstBase(Subst? subst)
    {
        if (subst is null)
        {
            return this;
        }
        return subst.Get(this) ?? this;
    }
}
