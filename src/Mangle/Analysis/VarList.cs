using Mangle.Ast;

namespace Mangle.Analysis;

/// <summary>An ordered list of variables.</summary>
public sealed class VarList
{
    public VarList(IEnumerable<Variable>? vars = null) => Vars = vars?.ToList() ?? [];

    public List<Variable> Vars { get; }

    /// <summary>Converts a map representation to a var list.</summary>
    public static VarList FromMap(IEnumerable<Variable> vars) => new(vars);

    /// <summary>Converts to a map representation.</summary>
    public HashSet<Variable> AsMap() => [.. Vars];

    /// <summary>Returns a new list with the variables appended.</summary>
    public VarList Extend(IEnumerable<Variable> vars) => new([.. Vars, .. vars]);

    public bool Contains(Variable v) => Find(v) != -1;

    /// <summary>Returns the index of the variable, or -1.</summary>
    public int Find(Variable v)
    {
        for (int i = 0; i < Vars.Count; i++)
        {
            if (string.Equals(Vars[i].Symbol, v.Symbol, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }
}
