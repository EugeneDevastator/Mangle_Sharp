using System.Text;
using Mangle.Ast;

namespace Mangle.Symbols;

/// <summary>A circular dependency between declarations.</summary>
public sealed class CircularDependencyException : MangleException
{
    public CircularDependencyException(IReadOnlyList<string> names)
        : base("circular dependency: " + string.Join("->", names))
    {
        Names = names;
    }

    public IReadOnlyList<string> Names { get; }

    public CircularDependencyException Extend(PredicateSym predicate) =>
        new([.. Names, predicate.Symbol]);
}

/// <summary>
/// Rewrites a complete set of declarations so that bound declarations contain
/// only type bounds, and unary predicate references become inclusion constraints.
/// </summary>
public static class DeclDesugar
{
    private sealed class DesugarState
    {
        public required IReadOnlyDictionary<PredicateSym, Decl> Decls;
        public readonly HashSet<PredicateSym> Seen = [];
        public readonly Dictionary<PredicateSym, Decl> Desugared = [];
        public readonly List<Exception> Errors = [];
    }

    public static Dictionary<PredicateSym, Decl> CheckAndDesugar(IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        var state = new DesugarState { Decls = decls };
        Desugar(state);
        if (state.Errors.Count > 0)
        {
            var sb = new StringBuilder();
            foreach (Exception e in state.Errors)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(e.Message);
            }
            throw new MangleException(sb.ToString());
        }
        return state.Desugared;
    }

    private static void Desugar(DesugarState state)
    {
        foreach ((PredicateSym sym, Decl decl) in state.Decls)
        {
            if (decl.IsDesugared())
            {
                state.Seen.Add(sym);
                state.Desugared[sym] = decl;
            }
        }
        foreach (PredicateSym sym in state.Decls.Keys)
        {
            try
            {
                DesugarOneDecl(state, sym);
            }
            catch (Exception e)
            {
                state.Errors.Add(e);
            }
        }
    }

    private sealed class BoundInfo
    {
        public required List<BaseTerm> Bounds;
        public readonly List<Atom> InclusionAtoms = [];
    }

    private static void DesugarOneDecl(DesugarState state, PredicateSym sym)
    {
        if (state.Desugared.ContainsKey(sym))
        {
            return;
        }
        if (state.Seen.Contains(sym))
        {
            throw new CircularDependencyException([sym.Symbol]);
        }
        if (!state.Decls.TryGetValue(sym, out Decl? decl))
        {
            throw new MangleException($"could not find decl for {sym}");
        }
        state.Seen.Add(sym);

        var boundInfos = new List<BoundInfo>();
        if (decl.Bounds.Count == 0 && sym.Arity > 0)
        {
            var bounds = new List<BaseTerm>(sym.Arity);
            for (int i = 0; i < sym.Arity; i++)
            {
                bounds.Add(Constant.AnyBound);
            }
            boundInfos.Add(new BoundInfo { Bounds = bounds });
        }
        else
        {
            foreach (BoundDecl boundDecl in decl.Bounds)
            {
                var boundInfo = new BoundInfo { Bounds = new List<BaseTerm>(new BaseTerm[sym.Arity]) };
                boundInfos.Add(boundInfo);
                for (int j = 0; j < boundDecl.Bounds.Count; j++)
                {
                    BaseTerm b = boundDecl.Bounds[j];
                    bool wellformed = true;
                    try
                    {
                        Symbols.WellformedBound(b);
                    }
                    catch (MangleException)
                    {
                        wellformed = false;
                    }
                    if (wellformed)
                    {
                        boundInfo.Bounds[j] = b;
                        continue;
                    }

                    if (b is not Constant c || c.Type != ConstantType.StringType)
                    {
                        throw new MangleException($"not a bound expression: {b} ({b.GetType()}) in {decl}");
                    }
                    // A bound like "foo" refers to a unary predicate foo.
                    var predicate = new PredicateSym(c.Symbol, 1);
                    try
                    {
                        DesugarOneDecl(state, predicate);
                    }
                    catch (CircularDependencyException e)
                    {
                        throw e.Extend(sym);
                    }
                    catch (Exception e)
                    {
                        state.Errors.Add(new MangleException(
                            $"while desugaring decl {predicate} bound {c}: {e.Message}", e));
                        boundInfo.Bounds[j] = Constant.AnyBound;
                        continue;
                    }

                    BaseTerm typeExpr;
                    try
                    {
                        typeExpr = TypeBoundForPredicate(state.Desugared[predicate]);
                    }
                    catch (Exception e)
                    {
                        state.Errors.Add(e);
                        boundInfo.Bounds[j] = Constant.AnyBound;
                        continue;
                    }
                    boundInfo.Bounds[j] = typeExpr;

                    BaseTerm arg = decl.DeclaredAtom.Args[j];
                    if (arg is not Variable v)
                    {
                        throw new MangleException($"expected variable in declared atom: {decl} {arg} ({arg.GetType()})");
                    }
                    boundInfo.InclusionAtoms.Add(new Atom(predicate, [v]));
                }
            }
        }

        IReadOnlyList<Atom> existingInclusionAtoms =
            decl.Constraints?.Consequences ?? (IReadOnlyList<Atom>)Array.Empty<Atom>();

        var newBoundDecls = new List<BoundDecl>(boundInfos.Count);
        var alternatives = new List<IReadOnlyList<Atom>>(boundInfos.Count);
        foreach (BoundInfo boundInfo in boundInfos)
        {
            newBoundDecls.Add(new BoundDecl(boundInfo.Bounds));
            alternatives.Add(Unique(existingInclusionAtoms, boundInfo.InclusionAtoms));
        }

        var descr = new List<Atom>(decl.Descr) { Atom.New(DescrNames.Desugared) };
        state.Desugared[decl.DeclaredAtom.Predicate] = new Decl(
            decl.DeclaredAtom,
            descr,
            newBoundDecls,
            new InclusionConstraint(Array.Empty<Atom>(), alternatives));
    }

    private static BaseTerm TypeBoundForPredicate(Decl d)
    {
        if (d.Bounds.Count == 1)
        {
            return d.Bounds[0].Bounds[0];
        }
        var typeExprs = new List<BaseTerm>(d.Bounds.Count);
        foreach (BoundDecl b in d.Bounds)
        {
            typeExprs.Add(b.Bounds[0]);
        }
        return Symbols.UpperBound(null, typeExprs);
    }

    private static List<Atom> Unique(IReadOnlyList<Atom> existing, IReadOnlyList<Atom> atoms)
    {
        var hashes = new Dictionary<ulong, Atom>();
        foreach (Atom a in atoms)
        {
            hashes[a.Hash()] = a;
        }
        foreach (Atom a in existing)
        {
            hashes[a.Hash()] = a;
        }
        if (hashes.Count == atoms.Count)
        {
            return atoms.ToList();
        }
        return hashes.Values.ToList();
    }
}
