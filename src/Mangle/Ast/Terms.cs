using System.Text;

namespace Mangle.Ast;

/// <summary>A predicate symbol with a given arity.</summary>
public readonly record struct PredicateSym(string Symbol, int Arity)
{
    public const string InternalPredicateSuffix = "__tmp";

    public static readonly PredicateSym TruePredicate = new("true", 0);
    public static readonly PredicateSym FalsePredicate = new("false", 0);

    public bool IsInternalPredicate() => Symbol.EndsWith(InternalPredicateSuffix, StringComparison.Ordinal);

    public override string ToString()
    {
        var sb = new StringBuilder(Symbol);
        sb.Append('(');
        for (int i = 0; i < Arity; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append('A').Append(i);
        }
        return sb.Append(')').ToString();
    }

    public bool IsBuiltin() => Symbol.StartsWith(':');
}

/// <summary>A function symbol with a given arity.</summary>
public readonly record struct FunctionSym(string Symbol, int Arity)
{
    public override string ToString()
    {
        var sb = new StringBuilder(Symbol);
        sb.Append('(');
        for (int i = 0; i < Arity; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append('V').Append(i);
        }
        return sb.Append(')').ToString();
    }
}

/// <summary>A predicate symbol applied to base terms, e.g. parent(A, B).</summary>
public sealed class Atom : Term
{
    public Atom(PredicateSym predicate, IReadOnlyList<BaseTerm> args)
    {
        Predicate = predicate;
        Args = args;
    }

    public PredicateSym Predicate { get; }
    public IReadOnlyList<BaseTerm> Args { get; }

    public override string ToString()
    {
        var sb = new StringBuilder(Predicate.Symbol);
        sb.Append('(');
        for (int i = 0; i < Args.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append(Args[i]);
        }
        return sb.Append(')').ToString();
    }

    /// <summary>Like <see cref="ToString"/> but with unescaped constants.</summary>
    public string DisplayString()
    {
        var sb = new StringBuilder(Predicate.Symbol);
        sb.Append('(');
        for (int i = 0; i < Args.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append(Args[i] is Constant c ? c.DisplayString() : Args[i].ToString());
        }
        return sb.Append(')').ToString();
    }

    public bool Equals(Term? other)
    {
        if (other is not Atom o || !Predicate.Equals(o.Predicate) || Args.Count != o.Args.Count)
        {
            return false;
        }
        for (int i = 0; i < Args.Count; i++)
        {
            if (!Args[i].Equals(o.Args[i]))
            {
                return false;
            }
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is Atom a && Equals(a);

    public override int GetHashCode() => unchecked((int)Hash());

    public ulong Hash() => AstHash.TermHash(Predicate.Symbol, Args);

    public Term ApplySubst(Subst? subst)
    {
        var newArgs = new BaseTerm[Args.Count];
        for (int i = 0; i < Args.Count; i++)
        {
            newArgs[i] = Args[i].ApplySubstBase(subst);
        }
        return new Atom(Predicate, newArgs);
    }

    public bool IsGround() => Args.All(arg => arg is Constant);

    public static Atom New(string predicateSym, params BaseTerm[] args) =>
        new(new PredicateSym(predicateSym, args.Length), args);

    /// <summary>Constructs a goal atom with fresh variables X0..Xn.</summary>
    public static Atom NewQuery(PredicateSym predicate)
    {
        var vars = new BaseTerm[predicate.Arity];
        for (int i = 0; i < predicate.Arity; i++)
        {
            vars[i] = new Variable("X" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return new Atom(predicate, vars);
    }
}

/// <summary>A negated atom.</summary>
public sealed class NegAtom : Term
{
    public NegAtom(Atom atom) => Atom = atom;

    public Atom Atom { get; }

    public override string ToString() => "!" + Atom;

    public bool Equals(Term? other) => other is NegAtom o && Atom.Equals(o.Atom);

    public override bool Equals(object? obj) => obj is NegAtom a && Equals(a);

    public override int GetHashCode() => Atom.GetHashCode();

    public Term ApplySubst(Subst? subst) => new NegAtom((Atom)Atom.ApplySubst(subst));

    public bool IsGround() => Atom.IsGround();

    public static NegAtom New(string predicateSym, params BaseTerm[] args) =>
        new(Atom.New(predicateSym, args));
}

/// <summary>A function application such as fn:max(X).</summary>
public sealed class ApplyFn : BaseTerm
{
    public ApplyFn(FunctionSym function, IReadOnlyList<BaseTerm> args)
    {
        Function = function;
        Args = args;
    }

    public FunctionSym Function { get; }
    public IReadOnlyList<BaseTerm> Args { get; }

    public ulong Hash() => AstHash.TermHash(Function.Symbol, Args);

    public override string ToString()
    {
        var sb = new StringBuilder(Function.Symbol);
        sb.Append('(');
        for (int i = 0; i < Args.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append(Args[i]);
        }
        return sb.Append(')').ToString();
    }

    public bool Equals(Term? other)
    {
        if (other is not ApplyFn o || Function.Symbol != o.Function.Symbol || Args.Count != o.Args.Count)
        {
            return false;
        }
        for (int i = 0; i < Args.Count; i++)
        {
            if (!Args[i].Equals(o.Args[i]))
            {
                return false;
            }
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is ApplyFn f && Equals(f);

    public override int GetHashCode() => unchecked((int)Hash());

    public Term ApplySubst(Subst? subst)
    {
        var newArgs = new BaseTerm[Args.Count];
        for (int i = 0; i < Args.Count; i++)
        {
            newArgs[i] = Args[i].ApplySubstBase(subst);
        }
        return new ApplyFn(Function, newArgs);
    }

    public BaseTerm ApplySubstBase(Subst? subst) => (BaseTerm)ApplySubst(subst);
}

/// <summary>An equality (identity constraint) X = Y or X = c.</summary>
public sealed class Eq : Term
{
    public Eq(BaseTerm left, BaseTerm right)
    {
        Left = left;
        Right = right;
    }

    public BaseTerm Left { get; }
    public BaseTerm Right { get; }

    public override string ToString() => $"{Left} = {Right}";

    public bool Equals(Term? other) => other is Eq o && Left.Equals(o.Left) && Right.Equals(o.Right);

    public override bool Equals(object? obj) => obj is Eq e && Equals(e);

    public override int GetHashCode() => HashCode.Combine(Left.Hash(), Right.Hash());

    public Term ApplySubst(Subst? subst) =>
        new Eq(Left.ApplySubstBase(subst), Right.ApplySubstBase(subst));
}

/// <summary>An inequality (apartness constraint) X != Y or X != c.</summary>
public sealed class Ineq : Term
{
    public Ineq(BaseTerm left, BaseTerm right)
    {
        Left = left;
        Right = right;
    }

    public BaseTerm Left { get; }
    public BaseTerm Right { get; }

    public override string ToString() => $"{Left} != {Right}";

    public bool Equals(Term? other) => other is Ineq o && Left.Equals(o.Left) && Right.Equals(o.Right);

    public override bool Equals(object? obj) => obj is Ineq e && Equals(e);

    public override int GetHashCode() => HashCode.Combine(Left.Hash(), Right.Hash());

    public Term ApplySubst(Subst? subst) =>
        new Ineq(Left.ApplySubstBase(subst), Right.ApplySubstBase(subst));
}

/// <summary>Describes how to transform the relation of a rule.</summary>
public sealed class Transform
{
    public Transform(IReadOnlyList<TransformStmt> statements, Transform? next = null)
    {
        Statements = statements;
        Next = next;
    }

    public IReadOnlyList<TransformStmt> Statements { get; }
    public Transform? Next { get; }

    public bool IsLetTransform() => Statements.Count > 0 && Statements[0].Var is not null;

    public override string ToString()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < Statements.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            TransformStmt stmt = Statements[i];
            if (stmt.Var is null)
            {
                sb.Append("do ").Append(stmt.Fn);
            }
            else
            {
                sb.Append("let ").Append(stmt.Var.Value.Symbol).Append(" = ").Append(stmt.Fn);
            }
        }
        return sb.ToString();
    }
}

/// <summary>One statement of a transform: either "do fn(...)" or "let X = fn(...)".</summary>
public sealed class TransformStmt
{
    public TransformStmt(Variable? variable, ApplyFn fn)
    {
        Var = variable;
        Fn = fn;
    }

    public Variable? Var { get; }
    public ApplyFn Fn { get; }
}

/// <summary>A clause: "A." or "A :- B1, ..., Bn.", possibly with a temporal head.</summary>
public sealed class Clause
{
    public Clause(Atom head, Interval? headTime, IReadOnlyList<Term>? premises, Transform? transform = null)
    {
        Head = head;
        HeadTime = headTime;
        Premises = premises;
        Transform = transform;
    }

    public Atom Head { get; }
    public Interval? HeadTime { get; }
    public IReadOnlyList<Term>? Premises { get; }
    public Transform? Transform { get; }

    public override string ToString()
    {
        string headStr = Head.ToString();
        if (HeadTime is { } ht && !ht.IsEternal)
        {
            headStr += ht;
        }
        if (Premises is null)
        {
            return headStr + ".";
        }
        string premises = string.Join(", ", Premises);
        if (Transform is null)
        {
            return $"{headStr} :- {premises}.";
        }
        return $"{headStr} :- {premises} |> {Transform}.";
    }

    public static Clause New(Atom head, IReadOnlyList<Term>? premises) =>
        new(head, null, premises);

    public static Clause NewTemporal(Atom head, Interval? headTime, IReadOnlyList<Term>? premises) =>
        new(head, headTime, premises);

    /// <summary>Returns a clause where each wildcard is replaced with a fresh variable.</summary>
    public Clause ReplaceWildcards()
    {
        var vars = new HashSet<Variable>();
        AstTerms.AddVarsFromClause(this, vars);
        if (!vars.Contains(new Variable("_")))
        {
            return this;
        }
        // A wildcard in a fact head is a validation error; Go turns the fact
        // into a clause with an empty body so that the unbound variable is
        // reported by CheckRule.
        if (Premises is null)
        {
            return new Clause(Head, HeadTime, [], Transform);
        }
        var newPremises = new Term[Premises.Count];
        for (int i = 0; i < Premises.Count; i++)
        {
            newPremises[i] = AstTerms.ReplaceWildcards(vars, Premises[i]);
        }
        return new Clause(Head, HeadTime, newPremises, Transform);
    }
}

/// <summary>Variables, wildcards, renaming and traversal helpers.</summary>
public static class AstTerms
{
    public static Variable FreshVariable(HashSet<Variable> used)
    {
        int i = 0;
        while (true)
        {
            var v = new Variable("X" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (used.Contains(v))
            {
                i++;
                continue;
            }
            used.Add(v);
            return v;
        }
    }

    /// <summary>
    /// Replaces each wildcard with a fresh variable. The used-variables set is
    /// updated with the newly created variables.
    /// </summary>
    public static Term ReplaceWildcards(HashSet<Variable> used, Term term)
    {
        return RenameVariables(term, v =>
            v.Symbol == "_" ? FreshVariable(used) : v);
    }

    /// <summary>Renames variables in a term; the rename function is applied to every variable.</summary>
    public static Term RenameVariables(Term term, Func<Variable, Variable> rename)
    {
        bool changed = false;
        Term renamed = RenameTerm(term, v =>
        {
            Variable w = rename(v);
            if (!w.Equals(v))
            {
                changed = true;
            }
            return w;
        });
        return changed ? renamed : term;
    }

    public static BaseTerm RenameVariablesBase(BaseTerm term, Func<Variable, Variable> rename) =>
        RenameBaseTerm(term, rename);

    private static Term RenameTerm(Term term, Func<Variable, Variable> rename)
    {
        switch (term)
        {
            case Constant:
                return term;
            case Variable v:
                return rename(v);
            case ApplyFn f:
                return new ApplyFn(f.Function, RenameBaseTerms(f.Args, rename));
            case Atom a:
                return new Atom(a.Predicate, RenameBaseTerms(a.Args, rename));
            case NegAtom n:
                return new NegAtom((Atom)RenameTerm(n.Atom, rename));
            case Eq e:
                return new Eq(RenameBaseTerm(e.Left, rename), RenameBaseTerm(e.Right, rename));
            case Ineq e:
                return new Ineq(RenameBaseTerm(e.Left, rename), RenameBaseTerm(e.Right, rename));
            case TemporalAtom ta:
                return new TemporalAtom(
                    (Atom)RenameTerm(ta.Atom, rename),
                    RenameVariablesInInterval(ta.Interval, rename));
            case TemporalLiteral tl:
                TemporalOperator? op = null;
                if (tl.Operator is { } o)
                {
                    op = new TemporalOperator(o.Type, RenameVariablesInInterval(o.Interval, rename)!.Value);
                }
                return new TemporalLiteral(
                    RenameTerm(tl.Literal, rename),
                    op,
                    RenameVariablesInInterval(tl.Interval, rename));
            default:
                return term;
        }
    }

    private static BaseTerm RenameBaseTerm(BaseTerm term, Func<Variable, Variable> rename)
    {
        return term switch
        {
            Variable v => rename(v),
            ApplyFn f => new ApplyFn(f.Function, RenameBaseTerms(f.Args, rename)),
            _ => term,
        };
    }

    private static BaseTerm[] RenameBaseTerms(IReadOnlyList<BaseTerm> terms, Func<Variable, Variable> rename)
    {
        var result = new BaseTerm[terms.Count];
        for (int i = 0; i < terms.Count; i++)
        {
            result[i] = RenameBaseTerm(terms[i], rename);
        }
        return result;
    }

    /// <summary>Renames the variables of the bounds of an interval, returning null for null.</summary>
    public static Interval? RenameVariablesInInterval(Interval? interval, Func<Variable, Variable> rename)
    {
        if (interval is null)
        {
            return null;
        }
        Interval i = interval.Value;
        return new Interval(RenameBound(i.Start, rename), RenameBound(i.End, rename));
    }

    private static TemporalBound RenameBound(TemporalBound bound, Func<Variable, Variable> rename) =>
        bound.Type == TemporalBoundType.VariableBound
            ? new TemporalBound(bound.Type, bound.Timestamp, rename(bound.Variable))
            : bound;

    /// <summary>Adds all variables occurring in a term to the set.</summary>
    public static void AddVars(Term term, HashSet<Variable> vars)
    {
        switch (term)
        {
            case Constant:
                return;
            case Variable v:
                vars.Add(v);
                return;
            case ApplyFn f:
                foreach (BaseTerm arg in f.Args)
                {
                    AddVars(arg, vars);
                }
                return;
            case Atom a:
                foreach (BaseTerm arg in a.Args)
                {
                    AddVars(arg, vars);
                }
                return;
            case NegAtom n:
                AddVars(n.Atom, vars);
                return;
            case Eq e:
                AddVars(e.Left, vars);
                AddVars(e.Right, vars);
                return;
            case Ineq e:
                AddVars(e.Left, vars);
                AddVars(e.Right, vars);
                return;
            case TemporalLiteral tl:
                AddVars(tl.Literal, vars);
                if (tl.Interval is { } i)
                {
                    AddVarsFromInterval(i, vars);
                }
                if (tl.Operator is { } op)
                {
                    AddVarsFromInterval(op.Interval, vars);
                }
                return;
            case TemporalAtom ta:
                AddVars(ta.Atom, vars);
                if (ta.Interval is { } ti)
                {
                    AddVarsFromInterval(ti, vars);
                }
                return;
        }
    }

    private static void AddVarsFromInterval(Interval interval, HashSet<Variable> vars)
    {
        if (interval.Start.Type == TemporalBoundType.VariableBound)
        {
            vars.Add(interval.Start.Variable);
        }
        if (interval.End.Type == TemporalBoundType.VariableBound)
        {
            vars.Add(interval.End.Variable);
        }
    }

    /// <summary>Adds all variables of a clause to the set.</summary>
    public static void AddVarsFromClause(Clause clause, HashSet<Variable> vars)
    {
        AddVars(clause.Head, vars);
        if (clause.Premises is not null)
        {
            foreach (Term p in clause.Premises)
            {
                AddVars(p, vars);
            }
        }
    }
}
