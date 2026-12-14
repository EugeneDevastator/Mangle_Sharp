using Mangle.Ast;
using Mangle.Symbols;

namespace Mangle.Analysis;

/// <summary>Context-free checks for declarations.</summary>
public static class DeclCheck
{
    /// <summary>Performs context-free checks to see whether a decl is well-formed.</summary>
    public static List<MangleException> CheckDecl(Decl decl)
    {
        var errs = new List<MangleException>();
        Atom p = decl.DeclaredAtom;
        bool seenDocAtom = false;
        var expectedArgs = new HashSet<Variable>();
        foreach (BaseTerm arg in p.Args)
        {
            if (arg is not Variable v)
            {
                errs.Add(new MangleException($"Decl requires an atom with variables got {arg}"));
                continue;
            }
            expectedArgs.Add(v);
        }
        if (errs.Count > 0)
        {
            return errs;
        }

        foreach (Atom descrAtom in decl.Descr)
        {
            string sym = descrAtom.Predicate.Symbol;
            switch (sym)
            {
                case DescrNames.Doc:
                    if (seenDocAtom)
                    {
                        errs.Add(new MangleException("descr[] can only have one doc atom"));
                    }
                    seenDocAtom = true;
                    if (descrAtom.Args.Count == 0)
                    {
                        errs.Add(new MangleException("descr atom must not be empty"));
                        continue;
                    }
                    foreach (BaseTerm docArg in descrAtom.Args)
                    {
                        CheckStringConstant(docArg, errs);
                    }
                    break;
                case DescrNames.Arg:
                    if (descrAtom.Args.Count < 2)
                    {
                        errs.Add(new MangleException("arg atom must have at least 2 args"));
                        continue;
                    }
                    if (descrAtom.Args[0] is not Variable v)
                    {
                        errs.Add(new MangleException($"arg atom must have variable as arg, got{descrAtom.Args[0]}"));
                        continue;
                    }
                    if (!expectedArgs.Contains(v))
                    {
                        errs.Add(new MangleException($"arg atom for an unknown variable {v}"));
                        continue;
                    }
                    expectedArgs.Remove(v);
                    foreach (BaseTerm argArg in descrAtom.Args.Skip(1))
                    {
                        CheckStringConstant(argArg, errs);
                    }
                    break;
                default:
                    break;
            }
        }

        if (decl.IsExternal() && decl.Modes().Count != 1)
        {
            errs.Add(new MangleException("external predicate must have exactly one mode"));
        }
        if (!decl.IsSynthetic() && expectedArgs.Count > 0 && expectedArgs.Count != p.Args.Count)
        {
            errs.Add(new MangleException($"missing arg atoms for arguments [{string.Join(", ", expectedArgs)}]"));
        }
        foreach (BoundDecl boundDecl in decl.Bounds)
        {
            CheckBound(p, boundDecl, errs);
        }
        return errs;
    }

    private static void CheckBound(Atom p, BoundDecl boundDecl, List<MangleException> errs)
    {
        if (boundDecl.Bounds.Count != p.Args.Count)
        {
            errs.Add(new MangleException(
                $"in decl {p}: expected {p.Args.Count} bounds, got {boundDecl.Bounds.Count}: {boundDecl.Bounds.Count}"));
        }
        for (int i = 0; i < boundDecl.Bounds.Count; i++)
        {
            try
            {
                Symbols.Symbols.WellformedBound(boundDecl.Bounds[i]);
            }
            catch (MangleException e)
            {
                errs.Add(new MangleException(
                    $"in decl {p}: the bound for argument {i} must be parseable as predicate name: {boundDecl.Bounds[i]} ({e.Message})", e));
            }
        }
    }

    private static void CheckStringConstant(BaseTerm baseTerm, List<MangleException> errs)
    {
        if (baseTerm is not Constant con)
        {
            errs.Add(new MangleException($"expected string constant, got {baseTerm}"));
            return;
        }
        if (con.Type != ConstantType.StringType)
        {
            errs.Add(new MangleException($"expected string constant, got {con}"));
        }
    }
}
