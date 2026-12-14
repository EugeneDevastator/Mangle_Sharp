using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Factstore;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Engine;

/// <summary>Checks inclusion constraints (and the types of the alternatives).</summary>
public sealed class InclusionChecker
{
    private readonly IReadOnlyDictionary<PredicateSym, Decl> _decls;
    private readonly TypeChecker _typeChecker;

    private InclusionChecker(IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        _decls = decls;
        _typeChecker = TypeChecker.FromDesugared(decls);
    }

    public static InclusionChecker New(IReadOnlyDictionary<PredicateSym, Decl> decls) =>
        new(DeclDesugar.CheckAndDesugar(decls));

    public static InclusionChecker FromDesugared(IReadOnlyDictionary<PredicateSym, Decl> decls) => new(decls);

    /// <summary>Verifies that a store containing this fact respects the inclusion constraints.</summary>
    public void CheckFact(Atom fact, IFactStore store)
    {
        if (!_decls.TryGetValue(fact.Predicate, out Decl? decl))
        {
            throw new MangleException($"could not find declaration for {fact.Predicate}");
        }
        MangleUnionFind subst;
        try
        {
            subst = MangleUnionFind.UnifyTerms(fact.Args, decl.DeclaredAtom.Args);
        }
        catch (MangleException e)
        {
            throw new MangleException($"could not unify {fact} and {decl.DeclaredAtom}: {e.Message}", e);
        }

        var reasons = new List<string>();
        IReadOnlyList<IReadOnlyList<Atom>> alternatives = decl.Constraints?.Alternatives ?? [];
        for (int j = 0; j < alternatives.Count; j++)
        {
            try
            {
                _typeChecker.CheckOneBoundDecl(fact, decl.Bounds[j]);
            }
            catch (MangleException)
            {
                reasons.Add($"{fact} does not match type bounds {decl.Bounds[j]}");
                continue;
            }

            bool alternativeFailed = false;
            foreach (Atom c in alternatives[j])
            {
                Term want = c.ApplySubst(subst);
                var extraVars = new HashSet<Variable>();
                AstTerms.AddVars(want, extraVars);
                if (extraVars.Count > 0)
                {
                    throw new MangleException($"{want} found extra variables [{string.Join(", ", extraVars)}]");
                }
                switch (want)
                {
                    case Atom a:
                        if (!store.Contains(a))
                        {
                            reasons.Add($"{c} fails, store does not contain {want}");
                            alternativeFailed = true;
                        }
                        break;
                    case NegAtom n:
                        if (store.Contains(n.Atom))
                        {
                            reasons.Add($"{c} fails, store contains {want} but shouldn't");
                            alternativeFailed = true;
                        }
                        break;
                    case Eq e:
                        if (!e.Left.Equals(e.Right))
                        {
                            reasons.Add($"{c} fails, equality does not hold {want}");
                            alternativeFailed = true;
                        }
                        break;
                    case Ineq e:
                        if (e.Left.Equals(e.Right))
                        {
                            reasons.Add($"{c} fails, equality {want} holds but shouldn't");
                            alternativeFailed = true;
                        }
                        break;
                    default:
                        throw new MangleException($"unexpected inclusion constraint {want}");
                }
                if (alternativeFailed)
                {
                    break;
                }
            }
            if (!alternativeFailed)
            {
                return;
            }
        }
        throw new MangleException(
            $"none of the inclusion constraints are satisfied. reasons: {string.Join(",", reasons)}");
    }
}
