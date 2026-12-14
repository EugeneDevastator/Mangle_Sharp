using System.Text;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Packages;
using Mangle.Parse;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Analysis;

/// <summary>Bounds-checking strictness.</summary>
public enum BoundsCheckingMode
{
    NoBoundsChecking,
    LogBoundsMismatch,
    ErrorForBoundsMismatch,
}

/// <summary>The result of program analysis.</summary>
public sealed class ProgramInfo
{
    public HashSet<PredicateSym> EdbPredicates = [];
    public HashSet<PredicateSym> IdbPredicates = [];
    public List<Atom> InitialFacts = [];
    public List<Interval?> InitialFactTimes = [];
    public List<Clause> Rules = [];
    public Dictionary<PredicateSym, Decl> Decls = [];
    public List<TemporalWarning> Warnings = [];
}

/// <summary>Analyzes programs: declarations, rules, stratification and bounds.</summary>
public sealed class Analyzer
{
    public Dictionary<PredicateSym, Decl> ExtraPredicates;
    public Dictionary<FunctionSym, BaseTerm> ExtraFunctions;
    public Dictionary<PredicateSym, Decl> Decl;
    public BoundsCheckingMode BoundsChecking;

    private Analyzer(
        Dictionary<PredicateSym, Decl> extraPredicates,
        Dictionary<FunctionSym, BaseTerm> extraFunctions,
        Dictionary<PredicateSym, Decl> decl,
        BoundsCheckingMode boundsChecking)
    {
        ExtraPredicates = extraPredicates;
        ExtraFunctions = extraFunctions;
        Decl = decl;
        BoundsChecking = boundsChecking;
    }

    /// <summary>Convenience: analyzes a single source unit.</summary>
    public static ProgramInfo AnalyzeOneUnit(SourceUnit unit, Dictionary<PredicateSym, Decl>? extraPredicates = null) =>
        Analyze([unit], extraPredicates);

    /// <summary>Analyzes a program, without bounds checking.</summary>
    public static ProgramInfo Analyze(IReadOnlyList<SourceUnit> program, Dictionary<PredicateSym, Decl>? extraPredicates = null) =>
        AnalyzeAndCheckBounds(program, extraPredicates, BoundsCheckingMode.NoBoundsChecking);

    /// <summary>Turns source units into merged packages.</summary>
    public static Dictionary<string, Package> ExtractPackages(IReadOnlyList<SourceUnit> program)
    {
        var pkgs = new Dictionary<string, Package>(StringComparer.Ordinal);
        foreach (SourceUnit unit in program)
        {
            Package p = Package.Extract(unit);
            if (pkgs.TryGetValue(p.Name, out Package? existing))
            {
                existing.Merge(p);
            }
            else
            {
                pkgs[p.Name] = p;
            }
        }
        return pkgs;
    }

    /// <summary>Analyzes a program and checks bounds with the given strictness.</summary>
    public static ProgramInfo AnalyzeAndCheckBounds(
        IReadOnlyList<SourceUnit> program,
        Dictionary<PredicateSym, Decl>? extraPredicates,
        BoundsCheckingMode boundsChecking)
    {
        Dictionary<string, Package> pkgs = ExtractPackages(program);
        var clauses = new List<Clause>();
        var decls = new List<Decl>();
        foreach (Package p in pkgs.Values)
        {
            decls.AddRange(p.Decls());
            clauses.AddRange(p.Clauses());
        }

        Analyzer analyzer = New(extraPredicates ?? [], decls, boundsChecking);
        analyzer.EnsureDecl(clauses);

        // Promote MaybeTemporal declarations to Temporal and drop the internal marker.
        foreach (PredicateSym pred in analyzer.Decl.Keys.ToList())
        {
            Decl decl = analyzer.Decl[pred];
            if (!decl.IsMaybeTemporal())
            {
                continue;
            }
            var newDescr = decl.Descr.Where(d => d.Predicate.Symbol != DescrNames.MaybeTemporal).ToList();
            newDescr.Add(Atom.New(DescrNames.Temporal));
            analyzer.Decl[pred] = WithDescr(decl, newDescr);
        }

        return analyzer.AnalyzeProgram(clauses);
    }

    /// <summary>Creates a new analyzer from declarations and extra predicates.</summary>
    public static Analyzer New(
        Dictionary<PredicateSym, Decl> extraPredicates,
        IReadOnlyList<Decl> decls,
        BoundsCheckingMode boundsChecking)
    {
        Dictionary<string, Decl> extraByName = ByName(extraPredicates);
        var declMap = new Dictionary<PredicateSym, Decl>();
        foreach (Decl decl in decls)
        {
            PredicateSym pred = decl.DeclaredAtom.Predicate;
            if (pred.Equals(Symbols.Symbols.Package) || pred.Equals(Symbols.Symbols.Use))
            {
                continue;
            }
            if (declMap.TryGetValue(pred, out Decl? existing))
            {
                throw new MangleException($"predicate {pred} declared more than once, previous was {existing.DeclaredAtom.Predicate}");
            }
            declMap[pred] = decl;

            if (extraByName.TryGetValue(pred.Symbol, out Decl? extraDecl))
            {
                if (!extraDecl.IsSynthetic())
                {
                    throw new MangleException($"cannot redeclare {decl}, previous Decl {extraDecl}");
                }
                if (extraDecl.DeclaredAtom.Predicate.Arity != pred.Arity)
                {
                    throw new MangleException($"declared arity {decl} conflicts with extra decl {extraDecl}");
                }
                extraPredicates.Remove(pred);
            }
        }
        return new Analyzer(extraPredicates, [], declMap, boundsChecking);
    }

    private static Dictionary<string, Decl> ByName(IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        var byName = new Dictionary<string, Decl>(StringComparer.Ordinal);
        foreach ((PredicateSym sym, Decl decl) in decls)
        {
            byName[sym.Symbol] = decl;
        }
        return byName;
    }

    private static Decl WithDescr(Decl decl, IReadOnlyList<Atom> descr) =>
        new(decl.DeclaredAtom, descr, decl.Bounds, decl.Constraints);

    /// <summary>Ensures every predicate in the program is declared, checking temporal consistency.</summary>
    public void EnsureDecl(IReadOnlyList<Clause> clauses)
    {
        Dictionary<string, Decl> extraByName = ByName(ExtraPredicates);
        Dictionary<string, Decl> declByName = ByName(Decl);
        foreach (Clause c in clauses)
        {
            PredicateSym pred = c.Head.Predicate;
            string name = pred.Symbol;
            if (ExtraPredicates.TryGetValue(pred, out Decl? extraDecl))
            {
                if (extraDecl.IsExtensional() && c.Premises is null)
                {
                    continue;
                }
                throw new MangleException($"predicate {extraDecl.DeclaredAtom.Predicate} was defined previously {extraDecl}");
            }
            if (extraByName.TryGetValue(name, out Decl? sameName))
            {
                throw new MangleException($"predicate {sameName.DeclaredAtom.Predicate} was defined previously");
            }

            if (Decl.TryGetValue(pred, out Decl? decl))
            {
                if (c.HeadTime is { } ht && !ht.IsEternal && !decl.IsTemporal() && !decl.IsMaybeTemporal())
                {
                    throw new MangleException($"predicate {pred} is not declared temporal but used with temporal annotation in {c}");
                }
                continue;
            }
            if (declByName.TryGetValue(name, out Decl? otherArity))
            {
                throw new MangleException($"{c.Head} does not match arity of {otherArity.DeclaredAtom}");
            }

            Decl synthDecl = c.Premises is not null
                ? Mangle.Ast.Decl.NewSynthetic(c.Head)
                : Mangle.Ast.Decl.NewSyntheticFromSym(pred);

            if (c.HeadTime is { } time && !time.IsEternal)
            {
                synthDecl = WithDescr(synthDecl, [.. synthDecl.Descr, Atom.New(DescrNames.MaybeTemporal)]);
            }

            Decl[pred] = synthDecl;
            declByName[pred.Symbol] = synthDecl;
        }
    }

    private ProgramInfo AnalyzeProgram(IReadOnlyList<Clause> program)
    {
        EnsureDecl(program);

        // Resolve MaybeTemporal descriptors to Temporal.
        foreach (PredicateSym sym in Decl.Keys.ToList())
        {
            Decl decl = Decl[sym];
            if (!decl.IsMaybeTemporal())
            {
                continue;
            }
            var newDescr = decl.Descr.Where(d => d.Predicate.Symbol != DescrNames.MaybeTemporal).ToList();
            newDescr.Add(Atom.New(DescrNames.Temporal));
            Decl[sym] = WithDescr(decl, newDescr);
        }

        var globalDecls = new Dictionary<PredicateSym, Decl>();
        foreach ((PredicateSym p, Decl d) in ExtraPredicates)
        {
            globalDecls[p] = d;
        }
        var declErrors = new List<Exception>();
        foreach ((PredicateSym p, Decl d) in Decl)
        {
            globalDecls[p] = d;
            declErrors.AddRange(DeclCheck.CheckDecl(d));
        }
        if (declErrors.Count > 0)
        {
            throw new MangleException(string.Join("; ", declErrors.Select(e => e.Message)));
        }
        Dictionary<PredicateSym, Decl> desugaredDecls = DeclDesugar.CheckAndDesugar(globalDecls);

        var edbSymbols = new HashSet<PredicateSym>();
        var idbSymbols = new HashSet<PredicateSym>();
        var initialFacts = new List<Atom>();
        var initialFactTimes = new List<Interval?>();
        var rules = new List<Clause>();
        var rulesMap = new Dictionary<PredicateSym, List<Clause>>();

        foreach (Clause original in program)
        {
            Clause clause = Rewrite.RewriteClause(desugaredDecls, original);

            // Normalize TemporalAtom to TemporalLiteral (or a bare Atom) for consistent analysis.
            if (clause.Premises is not null)
            {
                var newPremises = clause.Premises.ToList();
                bool changed = false;
                for (int i = 0; i < newPremises.Count; i++)
                {
                    if (newPremises[i] is TemporalAtom ta)
                    {
                        newPremises[i] = ta.Interval is null
                            ? ta.Atom
                            : new TemporalLiteral(ta.Atom, null, ta.Interval);
                        changed = true;
                    }
                }
                if (changed)
                {
                    clause = new Clause(clause.Head, clause.HeadTime, newPremises, clause.Transform);
                }
            }

            CheckRule(clause);

            if (clause.Premises is null)
            {
                Atom head = Functional.Eval.EvalAtom(clause.Head, new ConstSubstList());
                initialFacts.Add(head);
                initialFactTimes.Add(clause.HeadTime);
                edbSymbols.Add(clause.Head.Predicate);
            }
            else
            {
                rules.Add(clause);
                if (!rulesMap.TryGetValue(clause.Head.Predicate, out List<Clause>? list))
                {
                    list = [];
                    rulesMap[clause.Head.Predicate] = list;
                }
                list.Add(clause);
                idbSymbols.Add(clause.Head.Predicate);
                foreach (Term premise in clause.Premises)
                {
                    switch (premise)
                    {
                        case Atom p when !p.Predicate.IsBuiltin():
                            edbSymbols.Add(p.Predicate);
                            break;
                        case NegAtom n:
                            edbSymbols.Add(n.Atom.Predicate);
                            break;
                    }
                }
            }
        }
        // Predicates with both rules and facts are intensional.
        foreach (PredicateSym s in idbSymbols)
        {
            edbSymbols.Remove(s);
        }

        var info = new ProgramInfo
        {
            EdbPredicates = edbSymbols,
            IdbPredicates = idbSymbols,
            InitialFacts = initialFacts,
            InitialFactTimes = initialFactTimes,
            Rules = rules,
            Decls = desugaredDecls,
        };

        List<TemporalWarning> warnings = TemporalAnalysis.CheckTemporalRecursion(info);
        var critical = new List<Exception>();
        foreach (TemporalWarning w in warnings)
        {
            if (w.Severity == WarningSeverity.Critical)
            {
                critical.Add(new MangleException($"temporal analysis error: {w}"));
            }
            else
            {
                info.Warnings.Add(w);
            }
        }
        if (critical.Count > 0)
        {
            throw new MangleException(string.Join("; ", critical.Select(e => e.Message)));
        }

        // Bounds checking.
        if (BoundsChecking != BoundsCheckingMode.NoBoundsChecking)
        {
            NameTrie nameTrie = BoundsAnalyzer.CollectNames(ExtraPredicates, info.Decls);
            BoundsAnalyzer bc = BoundsAnalyzer.New(info, nameTrie, initialFacts, rulesMap);
            try
            {
                bc.BoundsCheck();
            }
            catch (MangleException)
            {
                if (BoundsChecking == BoundsCheckingMode.ErrorForBoundsMismatch)
                {
                    throw;
                }
            }
        }

        return info;
    }

    /// <summary>Checks arity and that every variable appearing in the rule is bound.</summary>
    public void CheckRule(Clause original)
    {
        Clause clause = original.ReplaceWildcards();
        var boundVars = new HashSet<Variable>();
        var headVars = new HashSet<Variable>();
        var seenVars = new HashSet<Variable>();
        AstTerms.AddVars(clause.Head, headVars);
        AstTerms.AddVars(clause.Head, seenVars);

        if (Decl.TryGetValue(clause.Head.Predicate, out Decl? headDecl) &&
            (headDecl.IsTemporal() || headDecl.IsMaybeTemporal()) &&
            clause.HeadTime is null)
        {
            throw new MangleException($"temporal predicate {clause.Head.Predicate} defined without temporal annotation");
        }

        if (clause.HeadTime is { } headTime)
        {
            if (headTime.Start.Type == TemporalBoundType.VariableBound)
            {
                headVars.Add(headTime.Start.Variable);
                seenVars.Add(headTime.Start.Variable);
            }
            if (headTime.End.Type == TemporalBoundType.VariableBound)
            {
                headVars.Add(headTime.End.Variable);
                seenVars.Add(headTime.End.Variable);
            }
        }

        MangleUnionFind uf = MangleUnionFind.New();

        if (Decl.TryGetValue(clause.Head.Predicate, out Decl? decl))
        {
            Mode mode = Rewrite.UnifyModes(decl.Modes());
            foreach (Variable v in Rewrite.VariablesForArgMode(clause.Head, mode, ArgMode.Input))
            {
                boundVars.Add(v);
            }
        }

        if (clause.Premises is not null)
        {
            foreach (Term premise in clause.Premises)
            {
                AstTerms.AddVars(premise, seenVars);
                switch (premise)
                {
                    case Atom p:
                    {
                        CheckAtomArity(p);
                        if (!p.Predicate.IsBuiltin())
                        {
                            if (Decl.TryGetValue(p.Predicate, out Decl? pDecl) && pDecl.Modes().Count > 0)
                            {
                                foreach (Variable v in Rewrite.VariablesForArgMode(
                                             p, Rewrite.UnifyModes(pDecl.Modes()), ArgMode.Output | ArgMode.InputOutput))
                                {
                                    boundVars.Add(v);
                                }
                            }
                            else
                            {
                                AstTerms.AddVars(p, boundVars);
                            }

                            if (Decl.TryGetValue(p.Predicate, out Decl? temporalDecl) &&
                                (temporalDecl.IsTemporal() || temporalDecl.IsMaybeTemporal()))
                            {
                                throw new MangleException($"temporal predicate {p.Predicate} used without temporal annotation");
                            }
                            continue;
                        }

                        var builtinVars = new HashSet<Variable>();
                        AstTerms.AddVars(p, builtinVars);
                        Mode mode = Builtin.Builtin.Predicates.TryGetValue(p.Predicate, out Mode? builtinMode)
                            ? builtinMode
                            : new Mode([]);
                        mode.Check(p, boundVars);
                        foreach (Variable v in Rewrite.VariablesForArgMode(
                                     p, mode, ArgMode.Output | ArgMode.InputOutput))
                        {
                            boundVars.Add(v);
                        }
                        foreach (Variable v in builtinVars)
                        {
                            if (!boundVars.Contains(v))
                            {
                                throw new MangleException($"variable {v} in {p} will not have a value yet; move the subgoal to the right");
                            }
                        }
                        break;
                    }
                    case TemporalLiteral tl:
                    {
                        if (tl.Literal is Atom atom)
                        {
                            AstTerms.AddVars(atom, boundVars);
                            if (!atom.Predicate.IsBuiltin() &&
                                Decl.TryGetValue(atom.Predicate, out Decl? atomDecl) &&
                                !atomDecl.IsTemporal() && !atomDecl.IsMaybeTemporal())
                            {
                                throw new MangleException($"predicate {atom.Predicate} is not declared temporal but used with temporal annotation in {tl}");
                            }
                        }
                        if (tl.Interval is { } interval)
                        {
                            if (interval.Start.Type == TemporalBoundType.VariableBound)
                            {
                                boundVars.Add(interval.Start.Variable);
                            }
                            if (interval.End.Type == TemporalBoundType.VariableBound)
                            {
                                boundVars.Add(interval.End.Variable);
                            }
                        }
                        break;
                    }
                    case Eq eq:
                    {
                        if (eq.Left is Constant && eq.Right is Variable rvConst)
                        {
                            boundVars.Add(rvConst);
                            break;
                        }
                        if (eq.Right is Constant && eq.Left is Variable lvConst)
                        {
                            boundVars.Add(lvConst);
                            break;
                        }
                        if (eq.Left is ApplyFn)
                        {
                            var vars = new HashSet<Variable>();
                            AstTerms.AddVars(eq.Left, vars);
                            foreach (Variable v in vars)
                            {
                                if (!boundVars.Contains(v))
                                {
                                    throw new MangleException($"variable {v} in apply expression {eq} not bound");
                                }
                            }
                            if (eq.Right is Variable rvApply)
                            {
                                boundVars.Add(rvApply);
                                break;
                            }
                        }
                        if (eq.Right is ApplyFn)
                        {
                            var vars = new HashSet<Variable>();
                            AstTerms.AddVars(eq.Right, vars);
                            foreach (Variable v in vars)
                            {
                                if (!boundVars.Contains(v))
                                {
                                    throw new MangleException($"variable {v} in apply expression {eq} not bound");
                                }
                            }
                            if (eq.Left is Variable lvApply)
                            {
                                boundVars.Add(lvApply);
                                break;
                            }
                        }
                        if (eq.Left is Variable l && eq.Right is Variable r)
                        {
                            uf = MangleUnionFind.UnifyTermsExtend([l], [r], uf);
                        }
                        break;
                    }
                }
            }
        }

        var transformVarDefs = new HashSet<Variable>();
        var transformVarUses = new HashSet<Variable>();
        AddTransformVars(clause.Transform, transformVarDefs, transformVarUses);
        transformVarDefs.Remove(new Variable("_"));

        foreach (Variable v in transformVarDefs)
        {
            if (boundVars.Contains(v))
            {
                throw new MangleException($"the transform of clause {clause} redefines variable {v} from rule body");
            }
        }

        foreach (Variable v in seenVars)
        {
            if (headVars.Contains(v) && transformVarDefs.Contains(v))
            {
                continue;
            }
            if (boundVars.Contains(v))
            {
                continue;
            }
            BaseTerm x = uf.Get(v)!;
            if (x is Constant)
            {
                continue;
            }
            if (x is Variable u && boundVars.Contains(u))
            {
                continue;
            }
            throw new MangleException($"variable {v} is not bound in {clause}");
        }

        foreach (Variable v in transformVarUses)
        {
            if (seenVars.Contains(v) || transformVarDefs.Contains(v))
            {
                continue;
            }
            throw new MangleException($"variable {v} used in transform {clause.Transform} does not appear in clause {clause}");
        }

        if (HasMultipleTransforms(clause))
        {
            throw new MangleException($"composing multiple transforms not implemented yet {clause}");
        }
        (HashSet<Variable>? groupByVars, bool groupBy) = HasGroupByTransform(clause);
        if (groupBy)
        {
            TransformStmt groupByStmt = clause.Transform!.Statements[0];
            if (groupByStmt.Var is not null)
            {
                throw new MangleException($"do-transforms cannot have a variable {clause}");
            }
            var transformDefs = new HashSet<Variable>();
            foreach (TransformStmt stmt in clause.Transform.Statements.Skip(1))
            {
                if (stmt.Var is null)
                {
                    throw new MangleException($"all statements following group by have to be let-statements {clause}");
                }
                if (!Builtin.Builtin.IsReducerFunction(stmt.Fn.Function))
                {
                    var uses = new HashSet<Variable>();
                    AstTerms.AddVars(stmt.Fn, uses);
                    foreach (Variable v in uses)
                    {
                        if (!groupByVars!.Contains(v) && !transformDefs.Contains(v))
                        {
                            throw new MangleException($"in {clause}, variable {v} in function {stmt.Fn} must be either part of group_by or defined in the transform");
                        }
                    }
                }
                transformDefs.Add(stmt.Var.Value);
            }
            if (groupByVars!.Count != groupByStmt.Fn.Args.Count)
            {
                throw new MangleException($"each argument of group_by must be a distinct variable, got: {groupByStmt.Fn}");
            }
            foreach (Variable v in headVars)
            {
                if (groupByVars.Contains(v) || transformVarDefs.Contains(v))
                {
                    continue;
                }
                throw new MangleException($"head variable {v} is neither part of group_by nor aggregated: {clause.Transform}");
            }
        }
        if (HasLetTransform(clause))
        {
            foreach (TransformStmt stmt in clause.Transform!.Statements.Skip(1))
            {
                if (stmt.Var is null)
                {
                    throw new MangleException($"all statements in a let transform have to be let-statements {clause}");
                }
                if (Builtin.Builtin.IsReducerFunction(stmt.Fn.Function))
                {
                    throw new MangleException($"reducer applications {stmt.Fn} not allowed in a let-transform {clause}");
                }
            }
        }

        CheckPredicates(clause);
        CheckVisibility(clause);
        if (clause.Transform is not null && clause.Premises is null)
        {
            throw new MangleException($"cannot have a transform without a body {clause}");
        }
        CheckFunctions(clause);
    }

    private static bool HasMultipleTransforms(Clause clause) => clause.Transform?.Next is not null;

    private static bool HasLetTransform(Clause clause) =>
        clause.Transform is { Statements.Count: > 0 } t && t.Statements[0].Var is not null;

    private static (HashSet<Variable>? Vars, bool Found) HasGroupByTransform(Clause clause)
    {
        if (clause.Transform is null || clause.Transform.Statements.Count == 0)
        {
            return (null, false);
        }
        TransformStmt stmt = clause.Transform.Statements[0];
        if (stmt.Fn.Function.Symbol != Symbols.Symbols.GroupBy.Symbol)
        {
            return (null, false);
        }
        var vars = new HashSet<Variable>();
        foreach (BaseTerm arg in stmt.Fn.Args)
        {
            if (arg is Variable v)
            {
                vars.Add(v);
            }
        }
        return (vars, true);
    }

    private static void AddTransformVars(Transform? transform, HashSet<Variable> vardefs, HashSet<Variable> varuse)
    {
        if (transform is null)
        {
            return;
        }
        foreach (TransformStmt stmt in transform.Statements)
        {
            if (stmt.Var is { } v)
            {
                vardefs.Add(v);
            }
            foreach (BaseTerm arg in stmt.Fn.Args)
            {
                AstTerms.AddVars(arg, varuse);
            }
        }
        AddTransformVars(transform.Next, vardefs, varuse);
    }

    private static void CheckAtomArity(Atom atom)
    {
        if (atom.Predicate.Arity != atom.Args.Count)
        {
            throw new MangleException($"Arity mismatch: {atom.Predicate.Symbol} expects {atom.Predicate.Arity} arguments but has {atom.Args.Count} in {atom}");
        }
    }

    private void Check(IReadOnlyList<Term>? premises, Func<PredicateSym, bool> check, Clause clause)
    {
        if (premises is null)
        {
            return;
        }
        foreach (Term p in premises)
        {
            switch (p)
            {
                case Atom a when !check(a.Predicate):
                    throw new MangleException($"in clause \"{clause}\" could not find predicate {a.Predicate}");
                case NegAtom n when !check(n.Atom.Predicate):
                    throw new MangleException($"in clause \"{clause}\" could not find predicate {n.Atom.Predicate}");
            }
        }
    }

    private void CheckPredicates(Clause clause)
    {
        Check(clause.Premises, sym =>
        {
            if (Decl.ContainsKey(sym) || Builtin.Builtin.Predicates.ContainsKey(sym) || ExtraPredicates.ContainsKey(sym))
            {
                return true;
            }
            var arities = Decl.Keys.Where(d => d.Symbol == sym.Symbol).Select(d => d.Arity).ToList();
            if (arities.Count > 0)
            {
                throw new MangleException(
                    $"in clause \"{clause}\": predicate {sym.Symbol} called with {sym.Arity} arguments, but available arities are: [{string.Join(", ", arities)}]");
            }
            throw new MangleException($"in clause \"{clause}\" could not find predicate {sym}");
        }, clause);
    }

    private void CheckVisibility(Clause clause)
    {
        string symbol = clause.Head.Predicate.Symbol;
        int lastDot = symbol.LastIndexOf('.');
        string pkg = lastDot != -1 ? symbol[..lastDot] : string.Empty;
        Check(clause.Premises, sym =>
        {
            if (!Decl.TryGetValue(sym, out Decl? d))
            {
                return true;
            }
            if (pkg == d.PackageID())
            {
                return true;
            }
            if (!d.Visible())
            {
                throw new MangleException($"predicate \"{sym}\" is not public");
            }
            return true;
        }, clause);
    }

    private void CheckExprArity(BaseTerm arg)
    {
        switch (arg)
        {
            case Constant:
            case Variable:
                return;
            case ApplyFn x:
                foreach (BaseTerm a in x.Args)
                {
                    CheckExprArity(a);
                }
                FunctionSym sym = x.Function;
                bool isBuiltinVar = Builtin.Builtin.IsBuiltinFunction(new FunctionSym(sym.Symbol, -1));
                bool isExtraVar = ExtraFunctions.ContainsKey(new FunctionSym(sym.Symbol, -1));
                if (isExtraVar)
                {
                    return;
                }
                if (isBuiltinVar)
                {
                    if (Builtin.Builtin.IsReducerFunction(new FunctionSym(sym.Symbol, -1)) && x.Args.Count == 0)
                    {
                        throw new MangleException($"reducer function {sym.Symbol} expects at least one argument");
                    }
                    if (sym.Symbol == Symbols.Symbols.Struct.Symbol && x.Args.Count % 2 != 0)
                    {
                        throw new MangleException($"expect even number of arguments for {x} - use {{ /key: value, ... }} syntax for structs");
                    }
                    if (sym.Symbol == Symbols.Symbols.Map.Symbol && x.Args.Count % 2 != 0)
                    {
                        throw new MangleException($"expect even number of arguments for {x} - use [ key: value, ... ] syntax for maps");
                    }
                    return;
                }
                bool isBuiltin = Builtin.Builtin.Functions.ContainsKey(sym);
                bool isExtra = ExtraFunctions.ContainsKey(sym);
                if (isBuiltin || isExtra)
                {
                    if (sym.Arity == x.Args.Count)
                    {
                        return;
                    }
                    throw new MangleException($"function {sym.Symbol} expects {sym.Arity} arguments, provided: [{string.Join(", ", x.Args)}]");
                }
                foreach (FunctionSym fn in Builtin.Builtin.Functions.Keys)
                {
                    if (fn.Symbol == sym.Symbol)
                    {
                        throw new MangleException($"wrong arity for function {fn} got {x.Args.Count} args want {fn.Arity} args");
                    }
                }
                foreach (FunctionSym fn in ExtraFunctions.Keys)
                {
                    if (fn.Symbol == sym.Symbol)
                    {
                        throw new MangleException($"wrong arity for function {fn} got {x.Args.Count} args want {fn.Arity} args");
                    }
                }
                throw new MangleException($"unknown function {sym}");
            default:
                throw new MangleException($"unexpected: {arg}");
        }
    }

    private void CheckFunctions(Clause clause)
    {
        if (clause.Premises is not null)
        {
            foreach (Term p in clause.Premises)
            {
                switch (p)
                {
                    case Atom a:
                        foreach (BaseTerm arg in a.Args)
                        {
                            CheckExprArity(arg);
                        }
                        break;
                    case NegAtom n:
                        foreach (BaseTerm arg in n.Atom.Args)
                        {
                            CheckExprArity(arg);
                        }
                        break;
                    case Eq e:
                        CheckExprArity(e.Left);
                        CheckExprArity(e.Right);
                        break;
                    case Ineq e:
                        CheckExprArity(e.Left);
                        CheckExprArity(e.Right);
                        break;
                }
            }
        }
        if (clause.Transform is null)
        {
            return;
        }
        foreach (TransformStmt stmt in clause.Transform.Statements)
        {
            CheckExprArity(stmt.Fn);
        }
    }
}
