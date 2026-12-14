using Mangle.Ast;
using Mangle.Parse;
using Mangle.Symbols;

namespace Mangle.Packages;

/// <summary>A Mangle package (one or more merged source units).</summary>
public sealed class Package
{
    private static readonly PredicateSym NameSym = new("name", 1);

    public string Name { get; private set; }
    public List<Atom> Atoms { get; private set; }
    private readonly List<SourceUnit> _units = [];

    public Package(string name, IEnumerable<Atom>? atoms = null)
    {
        Name = name;
        Atoms = atoms?.ToList() ?? [];
    }

    private (HashSet<string> UsedPackages, Dictionary<PredicateSym, bool> Defined) DeclarationMappings()
    {
        var usedPackages = new HashSet<string>(StringComparer.Ordinal) { Name };
        var defined = new Dictionary<PredicateSym, bool>();
        foreach (SourceUnit u in _units)
        {
            foreach (Clause clause in u.Clauses)
            {
                defined[clause.Head.Predicate] = true;
            }
            foreach (Decl decl in u.Decls)
            {
                if (decl.DeclaredAtom.Predicate.Equals(Symbols.Symbols.Package))
                {
                    continue;
                }
                if (decl.DeclaredAtom.Predicate.Equals(Symbols.Symbols.Use))
                {
                    foreach (Atom desc in decl.Descr)
                    {
                        if (desc.Predicate.Equals(NameSym))
                        {
                            if (desc.Args.Count != 1)
                            {
                                throw new MangleException($"unexpected length {desc.Args.Count}");
                            }
                            if (desc.Args[0] is not Constant n)
                            {
                                throw new MangleException("unexpected type for name, expected constant");
                            }
                            string v = n.StringValue();
                            if (v == Name)
                            {
                                throw new MangleException($"used package \"{v}\" is same as current package");
                            }
                            usedPackages.Add(v);
                            break;
                        }
                    }
                }
                defined[decl.DeclaredAtom.Predicate] = true;
            }
        }
        return (usedPackages, defined);
    }

    /// <summary>Returns declarations with rewritten identifiers.</summary>
    public List<Decl> Decls()
    {
        (HashSet<string> usedPackages, Dictionary<PredicateSym, bool> defined) = DeclarationMappings();
        var decls = new List<Decl>();
        foreach (SourceUnit u in _units)
        {
            foreach (Decl decl in u.Decls)
            {
                if (decl.DeclaredAtom.Predicate.Equals(Symbols.Symbols.Package) ||
                    decl.DeclaredAtom.Predicate.Equals(Symbols.Symbols.Use))
                {
                    continue;
                }

                PredicateSym pred = decl.DeclaredAtom.Predicate;
                PredicateSym newPred = Name.Length == 0
                    ? pred
                    : new PredicateSym($"{Name}.{pred.Symbol}", pred.Arity);
                Atom declaredAtom = new(newPred, decl.DeclaredAtom.Args);

                var newBounds = new List<BoundDecl>();
                foreach (BoundDecl bd in decl.Bounds)
                {
                    var newTerms = bd.Bounds.ToList();
                    for (int j = 0; j < newTerms.Count; j++)
                    {
                        BaseTerm b = newTerms[j];
                        bool wellformed = true;
                        try
                        {
                            Symbols.Symbols.WellformedBound(b);
                        }
                        catch (MangleException)
                        {
                            wellformed = false;
                        }
                        if (wellformed)
                        {
                            continue;
                        }

                        if (b is Constant c)
                        {
                            if (c.Type != ConstantType.StringType)
                            {
                                throw new MangleException($"cannot handle bound {c} part of {bd} for decl {pred.Symbol}");
                            }
                            string sv = c.StringValue();
                            if (defined.ContainsKey(new PredicateSym(sv, 1)))
                            {
                                if (Name.Length != 0)
                                {
                                    newTerms[j] = Constant.String($"{Name}.{sv}");
                                }
                                continue;
                            }
                            int u2 = sv.LastIndexOf('.');
                            if (u2 == -1)
                            {
                                continue;
                            }
                            if (!usedPackages.Contains(sv[..u2]))
                            {
                                throw new MangleException($"in package \"{Name}\", 'Use' declaration for {sv} not found");
                            }
                        }
                    }
                    newBounds.Add(new BoundDecl(newTerms));
                }

                decls.Add(new Decl(declaredAtom, decl.Descr, newBounds, decl.Constraints));
            }
        }
        return decls;
    }

    private Atom UpdatedAtom(Atom a, Dictionary<PredicateSym, bool> defined, HashSet<string> usedPackages)
    {
        if (defined.ContainsKey(a.Predicate))
        {
            if (Name.Length == 0)
            {
                return a;
            }
            return new Atom(new PredicateSym($"{Name}.{a.Predicate.Symbol}", a.Predicate.Arity), a.Args);
        }
        int u = a.Predicate.Symbol.LastIndexOf('.');
        if (u == -1)
        {
            return a;
        }
        string pkgName = a.Predicate.Symbol[..u];
        if (!usedPackages.Contains(pkgName))
        {
            throw new MangleException($"in package \"{Name}\", 'Use' declaration for {a.Predicate} not found");
        }
        return a;
    }

    /// <summary>Returns clauses with rewritten identifiers.</summary>
    public List<Clause> Clauses()
    {
        (HashSet<string> usedPackages, Dictionary<PredicateSym, bool> defined) = DeclarationMappings();
        var clauses = new List<Clause>();
        foreach (SourceUnit u in _units)
        {
            foreach (Clause clause in u.Clauses)
            {
                PredicateSym headPred = clause.Head.Predicate;
                Atom head = Name.Length == 0
                    ? clause.Head
                    : new Atom(new PredicateSym($"{Name}.{headPred.Symbol}", headPred.Arity), clause.Head.Args);

                List<Term>? newPremises = null;
                if (clause.Premises is not null)
                {
                    newPremises = clause.Premises.ToList();
                    for (int i = 0; i < newPremises.Count; i++)
                    {
                        switch (newPremises[i])
                        {
                            case Atom a:
                                newPremises[i] = UpdatedAtom(a, defined, usedPackages);
                                break;
                            case NegAtom neg:
                                newPremises[i] = new NegAtom(UpdatedAtom(neg.Atom, defined, usedPackages));
                                break;
                        }
                    }
                }
                clauses.Add(new Clause(head, clause.HeadTime, newPremises, clause.Transform));
            }
        }
        return clauses;
    }

    private static Package FindPackage(IReadOnlyList<Decl> decls)
    {
        string name = string.Empty;
        var atoms = new List<Atom>();
        foreach (Decl decl in decls)
        {
            if (!decl.DeclaredAtom.Predicate.Equals(Symbols.Symbols.Package))
            {
                continue;
            }
            foreach (Atom desc in decl.Descr)
            {
                if (desc.Predicate.Equals(NameSym))
                {
                    if (desc.Args.Count != 1)
                    {
                        throw new MangleException($"unexpected length {desc.Args.Count}");
                    }
                    if (desc.Args[0] is not Constant n)
                    {
                        throw new MangleException($"invalid description {desc} for name");
                    }
                    name = n.StringValue();
                }
                else
                {
                    atoms.Add(desc);
                }
            }
            break;
        }
        return new Package(name, atoms);
    }

    /// <summary>Merges another package with the same name.</summary>
    public void Merge(Package other)
    {
        if (other.Name != Name)
        {
            throw new MangleException($"other package name \"{other.Name}\" does not match this package name \"{Name}\"");
        }
        Atoms.AddRange(other.Atoms);
        _units.AddRange(other._units);
    }

    /// <summary>Extracts a package from a source unit.</summary>
    public static Package Extract(SourceUnit su)
    {
        Package pkg = FindPackage(su.Decls);
        pkg._units.Add(su);
        return pkg;
    }
}
