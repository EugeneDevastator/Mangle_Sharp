namespace Mangle.Ast;

/// <summary>Descriptor names for declarations.</summary>
public static class DescrNames
{
    public const string External = "external";
    public const string Extensional = "extensional";
    public const string Mode = "mode";
    public const string Reflects = "reflects";
    public const string Synthetic = "synthetic";
    public const string Private = "private";
    public const string Doc = "doc";
    public const string Arg = "arg";
    public const string Name = "name";
    public const string Desugared = "desugared";
    public const string FunDep = "fundep";
    public const string MergePredicate = "merge";
    public const string DeferredPredicate = "deferred";
    public const string NoReorder = "no_reorder";
    public const string Temporal = "temporal";
    public const string MaybeTemporal = "internal:maybe_temporal";
}

/// <summary>Whether a predicate argument is input, output, or both.</summary>
[Flags]
public enum ArgMode
{
    Input = 0b001,
    Output = 0b010,
    InputOutput = 0b100,
}

/// <summary>A mode is a tuple of argument modes.</summary>
public sealed class Mode
{
    public Mode(IEnumerable<ArgMode> modes) => Args = modes.ToList();

    public IReadOnlyList<ArgMode> Args { get; }

    public const string InputString = "+";
    public const string OutputString = "-";
    public const string InputOutputString = "?";

    /// <summary>Checks a goal against this mode.</summary>
    public void Check(Atom goal, ISet<Variable>? boundVars)
    {
        bool IsFree(Variable v) => boundVars is null || !boundVars.Contains(v);

        if (Args.Count != goal.Args.Count)
        {
            throw new MangleException($"number of arguments, {goal.Args.Count}, does not match the mode {this}");
        }
        for (int i = 0; i < Args.Count; i++)
        {
            BaseTerm arg = goal.Args[i];
            switch (Args[i])
            {
                case ArgMode.Input:
                    if (arg is Variable v && IsFree(v))
                    {
                        throw new MangleException($"for goal \"{goal}\" expected {arg} (arg {i}) to be constant or bound variable");
                    }
                    break;
                case ArgMode.Output:
                    if (arg is not Variable ov || !IsFree(ov))
                    {
                        throw new MangleException($"for goal \"{goal}\" expected {arg} (arg {i}) to be a free variable");
                    }
                    break;
            }
        }
    }

    public override string ToString() =>
        string.Concat(Args.Select(m => m switch
        {
            ArgMode.Input => InputString,
            ArgMode.Output => OutputString,
            _ => InputOutputString,
        }));
}

/// <summary>A bound declaration for the arguments of a predicate.</summary>
public sealed class BoundDecl
{
    public BoundDecl(IReadOnlyList<BaseTerm> bounds) => Bounds = bounds;

    public IReadOnlyList<BaseTerm> Bounds { get; }

    public static BoundDecl New(params BaseTerm[] bounds) => new(bounds);
}

/// <summary>An inclusion constraint: if the predicate holds, so do the consequences.</summary>
public sealed class InclusionConstraint
{
    public InclusionConstraint(IReadOnlyList<Atom> consequences, IReadOnlyList<IReadOnlyList<Atom>>? alternatives = null)
    {
        Consequences = consequences;
        Alternatives = alternatives;
    }

    public IReadOnlyList<Atom> Consequences { get; }
    public IReadOnlyList<IReadOnlyList<Atom>>? Alternatives { get; }

    public static InclusionConstraint New(IReadOnlyList<Atom> consequences) => new(consequences);
}

/// <summary>A functional dependency between components of a relation.</summary>
public sealed class FunDep
{
    public FunDep(IReadOnlyList<int> source, IReadOnlyList<int> target)
    {
        Source = source;
        Target = target;
    }

    public IReadOnlyList<int> Source { get; }
    public IReadOnlyList<int> Target { get; }
}

/// <summary>A declaration for a predicate.</summary>
public sealed class Decl
{
    public Decl(Atom declaredAtom, IReadOnlyList<Atom> descr, IReadOnlyList<BoundDecl> bounds, InclusionConstraint? constraints = null)
    {
        DeclaredAtom = declaredAtom;
        Descr = descr;
        Bounds = bounds;
        Constraints = constraints;
    }

    public Atom DeclaredAtom { get; }
    public IReadOnlyList<Atom> Descr { get; }
    public IReadOnlyList<BoundDecl> Bounds { get; }
    public InclusionConstraint? Constraints { get; }

    private bool FindDescr(string descr, Action<Atom>? cb)    {
        bool found = false;
        foreach (Atom a in Descr)
        {
            if (a.Predicate.Symbol == descr)
            {
                found = true;
                if (cb is not null)
                {
                    cb(a);
                }
                else
                {
                    return true;
                }
            }
        }
        return found;
    }

    /// <summary>Returns the doc strings from this declaration's description atoms.</summary>
    public IReadOnlyList<string> Doc()
    {
        var res = new List<string>();
        FindDescr(DescrNames.Doc, a =>
        {
            foreach (BaseTerm arg in a.Args)
            {
                if (arg is not Constant c || !c.TryStringValue(out string? str))
                {
                    return;
                }
                res.Add(str);
            }
        });
        return res;
    }

    public bool IsExtensional() => FindDescr(DescrNames.Extensional, null);

    public bool IsTemporal() => FindDescr(DescrNames.Temporal, null);

    public bool IsMaybeTemporal() => FindDescr(DescrNames.MaybeTemporal, null);

    public bool IsDesugared() => FindDescr(DescrNames.Desugared, null);

    public bool IsSynthetic() => FindDescr(DescrNames.Synthetic, null);

    public bool IsExternal() => FindDescr(DescrNames.External, null);

    public bool DeferredPredicate() => FindDescr(DescrNames.DeferredPredicate, null);

    public bool NoReorder() => FindDescr(DescrNames.NoReorder, null);

    /// <summary>Returns the supported modes declared for this predicate.</summary>
    public IReadOnlyList<Mode> Modes()
    {
        Mode? ConvertMode(IReadOnlyList<BaseTerm> args)
        {
            var mode = new List<ArgMode>();
            foreach (BaseTerm arg in args)
            {
                if (arg is not Constant m || m.Type != ConstantType.StringType)
                {
                    return null;
                }
                switch (m.Symbol)
                {
                    case Mode.InputString:
                        mode.Add(ArgMode.Input);
                        break;
                    case Mode.OutputString:
                        mode.Add(ArgMode.Output);
                        break;
                    case Mode.InputOutputString:
                        mode.Add(ArgMode.InputOutput);
                        break;
                    default:
                        return null;
                }
            }
            return new Mode(mode);
        }

        var modes = new List<Mode>();
        FindDescr(DescrNames.Mode, a =>
        {
            Mode? mode = ConvertMode(a.Args);
            if (mode is not null && mode.Args.Count > 0)
            {
                modes.Add(mode);
            }
        });
        return modes;
    }

    /// <summary>Returns the package part (dirname) of the predicate symbol.</summary>
    public string PackageID()
    {
        PredicateSym p = DeclaredAtom.Predicate;
        if (p.Symbol == "Package")
        {
            foreach (Atom a in Descr)
            {
                if (a.Predicate.Symbol == DescrNames.Name)
                {
                    var c = (Constant)a.Args[0];
                    return c.TryStringValue(out string? s) ? s : string.Empty;
                }
            }
        }
        int lastDot = p.Symbol.LastIndexOf('.');
        return lastDot != -1 ? p.Symbol[..lastDot] : string.Empty;
    }

    /// <summary>Whether the predicate should be visible to other packages.</summary>
    public bool Visible() => !FindDescr(DescrNames.Private, null);

    /// <summary>Returns (true, prefix) if this predicate covers a name prefix type.</summary>
    public (Constant Constant, bool Found) Reflects()
    {
        bool found = false;
        Constant? c = null;
        FindDescr(DescrNames.Reflects, a =>
        {
            if (a.Args.Count != 1)
            {
                return;
            }
            if (a.Args[0] is Constant name)
            {
                found = true;
                c = name;
            }
        });
        return (c ?? Constant.Name("/any"), found);
    }

    /// <summary>Returns functional dependencies declared for this relation.</summary>
    public IReadOnlyList<FunDep> FunDeps()
    {
        var fds = new List<FunDep>();
        FindDescr(DescrNames.FunDep, a =>
        {
            if (a.Args.Count != 2)
            {
                return;
            }
            var srcVars = new List<int>();
            if (a.Args[0] is ApplyFn srcListApply && srcListApply.Function.Symbol == "fn:list")
            {
                foreach (BaseTerm srcVar in srcListApply.Args)
                {
                    if (srcVar is Variable sv)
                    {
                        for (int j = 0; j < DeclaredAtom.Args.Count; j++)
                        {
                            if (DeclaredAtom.Args[j].Equals(sv))
                            {
                                srcVars.Add(j);
                            }
                        }
                    }
                }
            }
            var tgtVars = new List<int>();
            if (a.Args[1] is ApplyFn tgtListApply && tgtListApply.Function.Symbol == "fn:list")
            {
                foreach (BaseTerm tgtVar in tgtListApply.Args)
                {
                    if (tgtVar is Variable tv)
                    {
                        for (int j = 0; j < DeclaredAtom.Args.Count; j++)
                        {
                            if (DeclaredAtom.Args[j].Equals(tv))
                            {
                                tgtVars.Add(j);
                            }
                        }
                    }
                }
            }
            fds.Add(new FunDep(srcVars, tgtVars));
        });
        return fds;
    }

    /// <summary>
    /// Returns the information from the merge predicate descriptor: the
    /// argument indices and the merge predicate symbol, or null if absent.
    /// </summary>
    public (IReadOnlyList<int> Indices, PredicateSym Predicate)? MergePredicate()
    {
        bool bad = false;
        List<int>? indices = null;
        PredicateSym mergePred = default;
        FindDescr(DescrNames.MergePredicate, a =>
        {
            if (a.Args.Count != 2)
            {
                bad = true;
                return;
            }
            var tgtVars = new List<int>();
            if (a.Args[0] is ApplyFn tgtListApply && tgtListApply.Function.Symbol == "fn:list")
            {
                foreach (BaseTerm tgtVar in tgtListApply.Args)
                {
                    if (tgtVar is Variable tv)
                    {
                        for (int j = 0; j < DeclaredAtom.Args.Count; j++)
                        {
                            if (DeclaredAtom.Args[j].Equals(tv))
                            {
                                tgtVars.Add(j);
                            }
                        }
                    }
                }
            }
            if (a.Args[1] is not Constant predNameConstant)
            {
                bad = true;
                return;
            }
            if (!predNameConstant.TryStringValue(out string? predName))
            {
                bad = true;
                return;
            }
            indices = tgtVars;
            mergePred = new PredicateSym(predName, 2 * tgtVars.Count + 1);
        });
        return bad || indices is null ? null : (indices, mergePred);
    }

    public static Decl New(Atom atom, IReadOnlyList<Atom>? descrAtoms, IReadOnlyList<BoundDecl> bounds, InclusionConstraint? constraints = null)
    {
        descrAtoms ??= [Atom.New(DescrNames.Doc, Constant.String(""))];
        for (int i = 0; i < atom.Args.Count; i++)
        {
            if (atom.Args[i] is not Variable)
            {
                throw new MangleException($"argument {i} must be a variable, found {atom.Args[i]}");
            }
        }
        return new Decl(atom, descrAtoms, bounds, constraints);
    }

    /// <summary>
    /// Constructs a synthetic declaration: empty doc, a mode supporting all
    /// arguments as input-output, and the synthetic marker.
    /// </summary>
    public static Decl NewSynthetic(Atom declaredAtom)
    {
        var unknownBounds = new BaseTerm[declaredAtom.Predicate.Arity];
        for (int i = 0; i < unknownBounds.Length; i++)
        {
            unknownBounds[i] = Constant.AnyBound;
        }
        IReadOnlyList<Atom> descrAtoms =
        [
            Atom.New(DescrNames.Doc, Constant.String("")),
            Atom.New(DescrNames.Synthetic),
        ];

        var used = new HashSet<Variable>();
        AstTerms.AddVars(declaredAtom, used);
        var args = new BaseTerm[declaredAtom.Args.Count];
        for (int i = 0; i < declaredAtom.Args.Count; i++)
        {
            args[i] = declaredAtom.Args[i] is Variable ? declaredAtom.Args[i] : AstTerms.FreshVariable(used);
        }
        return New(new Atom(declaredAtom.Predicate, args), descrAtoms, [new BoundDecl(unknownBounds)]);
    }

    /// <summary>Constructs a synthetic declaration from a predicate symbol.</summary>
    public static Decl NewSyntheticFromSym(PredicateSym sym) => NewSynthetic(Atom.NewQuery(sym));

    public override string ToString() => DeclaredAtom.ToString();
}
