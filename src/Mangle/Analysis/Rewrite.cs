using Mangle.Ast;
using Mangle.Symbols;

namespace Mangle.Analysis;

/// <summary>Clause rewriting, mode handling and rectification.</summary>
public static class Rewrite
{
    /// <summary>Returns variable arguments that match an argument-mode mask.</summary>
    public static List<Variable> VariablesForArgMode(Atom atom, Mode mode, ArgMode mask)
    {
        var boundVars = new List<Variable>();
        for (int i = 0; i < mode.Args.Count; i++)
        {
            if ((mode.Args[i] & mask) == 0)
            {
                continue;
            }
            if (atom.Args[i] is Variable v)
            {
                boundVars.Add(v);
            }
        }
        return boundVars;
    }

    /// <summary>Merges multiple modes into one mode per argument.</summary>
    public static Mode UnifyModes(IReadOnlyList<Mode> modes)
    {
        if (modes.Count == 0)
        {
            return new Mode([]);
        }
        var unified = new List<ArgMode>();
        for (int i = 0; i < modes[0].Args.Count; i++)
        {
            ArgMode argMode = modes[0].Args[i];
            foreach (Mode m in modes.Skip(1))
            {
                if (argMode != m.Args[i])
                {
                    argMode = ArgMode.InputOutput;
                    break;
                }
            }
            unified.Add(argMode);
        }
        return new Mode(unified);
    }

    private static bool ScrutineeIsInputArg(Decl d)
    {
        IReadOnlyList<Mode> modes = d.Modes();
        if (modes.Count == 0)
        {
            return false;
        }
        foreach (Mode m in modes)
        {
            if (m.Args[0] != ArgMode.Input)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Rewrites a clause using information from declarations.</summary>
    public static Clause RewriteClause(IReadOnlyDictionary<PredicateSym, Decl> decls, Clause clause)
    {
        clause = EliminateVariableEqualities(clause);
        if (clause.Premises is null || clause.Premises.Count == 0)
        {
            return clause;
        }

        VarList boundVars = new();
        PredicateSym pred = clause.Head.Predicate;
        if (decls.TryGetValue(pred, out Decl? headDecl))
        {
            Mode mode = UnifyModes(headDecl.Modes());
            boundVars = boundVars.Extend(VariablesForArgMode(clause.Head, mode, ArgMode.Input | ArgMode.InputOutput));
        }

        var premises = new List<Term>();
        var delayed = new List<Term>();
        var delayVars = new List<HashSet<Variable>>();
        foreach (Term p in clause.Premises)
        {
            bool needsDelay = false;
            switch (p)
            {
                case Atom atom:
                {
                    var defVarMap = new HashSet<Variable>();
                    AstTerms.AddVars(atom, defVarMap);
                    if (decls.TryGetValue(atom.Predicate, out Decl? decl) && decl.Reflects().Found)
                    {
                        (Constant prefix, _) = decl.Reflects();
                        if (atom.Args[0] is Variable v)
                        {
                            if ((ScrutineeIsInputArg(decl) || boundVars.Find(v) != -1))
                            {
                                premises.Add(new Atom(Symbols.Symbols.MatchPrefix, [atom.Args[0], prefix]));
                                continue;
                            }
                        }
                    }
                    boundVars = boundVars.Extend(defVarMap);
                    break;
                }
                case Eq eq:
                {
                    var m = boundVars.AsMap();
                    AstTerms.AddVars(eq, m);
                    boundVars = VarList.FromMap(m);
                    break;
                }
                case NegAtom neg:
                {
                    HashSet<Variable> varToBind = UnboundVarsOf(neg, boundVars);
                    if (varToBind.Count > 0)
                    {
                        needsDelay = true;
                        delayed.Add(neg);
                        delayVars.Add(varToBind);
                    }
                    break;
                }
                case Ineq ineq:
                {
                    HashSet<Variable> varToBind = UnboundVarsOf(ineq, boundVars);
                    if (varToBind.Count > 0)
                    {
                        needsDelay = true;
                        delayed.Add(ineq);
                        delayVars.Add(varToBind);
                    }
                    break;
                }
            }
            if (!needsDelay)
            {
                premises.Add(p);
                var waitingTerms = new List<Term>();
                var waitingVars = new List<HashSet<Variable>>();
                for (int i = 0; i < delayVars.Count; i++)
                {
                    bool ready = delayVars[i].All(v => boundVars.Find(v) != -1);
                    if (ready)
                    {
                        premises.Add(delayed[i]);
                    }
                    else
                    {
                        waitingTerms.Add(delayed[i]);
                        waitingVars.Add(delayVars[i]);
                    }
                }
                delayed = waitingTerms;
                delayVars = waitingVars;
            }
        }
        premises.AddRange(delayed);
        return new Clause(clause.Head, clause.HeadTime, premises, clause.Transform);
    }

    private static HashSet<Variable> UnboundVarsOf(Term term, VarList boundVars)
    {
        var vars = new HashSet<Variable>();
        AstTerms.AddVars(term, vars);
        var unbound = new HashSet<Variable>();
        foreach (Variable v in vars)
        {
            if (boundVars.Find(v) == -1)
            {
                unbound.Add(v);
            }
        }
        return unbound;
    }

    // Removes equalities between two variables by alpha-renaming one to the other.
    public static Clause EliminateVariableEqualities(Clause clause)
    {
        if (clause.Premises is null)
        {
            return clause;
        }
        var headVars = new HashSet<Variable>();
        AstTerms.AddVars(clause.Head, headVars);

        var renames = new Dictionary<Variable, Variable>();
        var dropped = new HashSet<int>();
        for (int i = 0; i < clause.Premises.Count; i++)
        {
            if (clause.Premises[i] is not Eq eq)
            {
                continue;
            }
            if (eq.Left is not Variable l || eq.Right is not Variable r)
            {
                continue;
            }
            if (l.Symbol == "_" || r.Symbol == "_")
            {
                continue;
            }
            l = ResolveVariable(l, renames);
            r = ResolveVariable(r, renames);
            if (l.Equals(r))
            {
                dropped.Add(i);
                continue;
            }
            dropped.Add(i);
            if (headVars.Contains(r) && !headVars.Contains(l))
            {
                renames[l] = r;
            }
            else
            {
                renames[r] = l;
            }
        }
        if (renames.Count == 0 && dropped.Count == 0)
        {
            return clause;
        }
        Variable Rename(Variable v) => ResolveVariable(v, renames);

        var premises = new List<Term>();
        for (int i = 0; i < clause.Premises.Count; i++)
        {
            if (!dropped.Contains(i))
            {
                premises.Add(AstTerms.RenameVariables(clause.Premises[i], Rename));
            }
        }
        return new Clause(
            (Atom)AstTerms.RenameVariables(clause.Head, Rename),
            AstTerms.RenameVariablesInInterval(clause.HeadTime, Rename),
            premises,
            RenameTransform(clause.Transform, Rename));
    }

    private static Variable ResolveVariable(Variable v, Dictionary<Variable, Variable> renames)
    {
        while (renames.TryGetValue(v, out Variable next))
        {
            v = next;
        }
        return v;
    }

    private static Transform? RenameTransform(Transform? t, Func<Variable, Variable> rename)
    {
        if (t is null)
        {
            return null;
        }
        var statements = new List<TransformStmt>(t.Statements.Count);
        foreach (TransformStmt stmt in t.Statements)
        {
            Variable? var = stmt.Var is { } v ? rename(v) : null;
            var args = new BaseTerm[stmt.Fn.Args.Count];
            for (int j = 0; j < stmt.Fn.Args.Count; j++)
            {
                args[j] = AstTerms.RenameVariablesBase(stmt.Fn.Args[j], rename);
            }
            statements.Add(new TransformStmt(var, new ApplyFn(stmt.Fn.Function, args)));
        }
        return new Transform(statements, RenameTransform(t.Next, rename));
    }

    /// <summary>
    /// Ensures all arguments of an atom are distinct variables, returning the
    /// rectified atom, extra equality terms, fresh variables and bound variables.
    /// </summary>
    public static (Atom Atom, List<Term> ExtraTerms, List<Variable> FreshVars, List<Variable> BoundVars)
        RectifyAtom(Atom atom, VarList usedVars)
    {
        HashSet<Variable> used = usedVars.AsMap();
        PredicateSym pred = atom.Predicate;
        var newArgs = new BaseTerm[pred.Arity];
        var freshVars = new List<Variable>();
        var boundVars = new List<Variable>();
        var fml = new List<Term>();

        void MakeFresh(int i, BaseTerm arg)
        {
            Variable fresh = AstTerms.FreshVariable(used);
            freshVars.Add(fresh);
            newArgs[i] = fresh;
            fml.Add(new Eq(fresh, arg));
        }

        for (int i = 0; i < atom.Args.Count; i++)
        {
            switch (atom.Args[i])
            {
                case ApplyFn:
                    MakeFresh(i, atom.Args[i]);
                    break;
                case Constant:
                    MakeFresh(i, atom.Args[i]);
                    break;
                case Variable a:
                    if (a.Symbol == "_")
                    {
                        newArgs[i] = a;
                        continue;
                    }
                    if (used.Contains(a))
                    {
                        MakeFresh(i, atom.Args[i]);
                        continue;
                    }
                    used.Add(a);
                    newArgs[i] = a;
                    boundVars.Add(a);
                    break;
            }
        }
        return (new Atom(pred, newArgs), fml, freshVars, boundVars);
    }
}
