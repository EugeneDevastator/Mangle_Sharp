using System.Text;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Analysis;

/// <summary>Infers and checks relation-type bounds for a program.</summary>
public sealed class BoundsAnalyzer
{
    internal ProgramInfo ProgramInfo;
    internal NameTrie NameTrie;
    internal Dictionary<PredicateSym, List<Clause>> RulesMap;
    internal Dictionary<PredicateSym, BaseTerm> RelTypeMap;
    internal Dictionary<PredicateSym, BaseTerm> InitialFactMap;
    internal Dictionary<PredicateSym, BaseTerm> Inferred = [];
    internal HashSet<PredicateSym> Visiting = [];

    internal BoundsAnalyzer(
        ProgramInfo programInfo,
        NameTrie nameTrie,
        Dictionary<PredicateSym, List<Clause>> rulesMap,
        Dictionary<PredicateSym, BaseTerm> relTypeMap,
        Dictionary<PredicateSym, BaseTerm> initialFactMap)
    {
        ProgramInfo = programInfo;
        NameTrie = nameTrie;
        RulesMap = rulesMap;
        RelTypeMap = relTypeMap;
        InitialFactMap = initialFactMap;
    }

    /// <summary>Extracts name constants from declarations.</summary>
    public static NameTrie CollectNames(
        IReadOnlyDictionary<PredicateSym, Decl> extraPredicates,
        IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        NameTrie trie = NameTrie.New();
        void HandleDecl(Decl d)
        {
            foreach (BoundDecl bs in d.Bounds)
            {
                foreach (BaseTerm typeExpr in bs.Bounds)
                {
                    trie.Collect(typeExpr);
                }
            }
        }
        foreach (Decl d in extraPredicates.Values)
        {
            HandleDecl(d);
        }
        foreach (Decl d in decls.Values)
        {
            HandleDecl(d);
        }
        return trie;
    }

    public static BoundsAnalyzer New(
        ProgramInfo programInfo,
        NameTrie nameTrie,
        IReadOnlyList<Atom> initialFacts,
        Dictionary<PredicateSym, List<Clause>> rulesMap)
    {
        var relTypeMap = new Dictionary<PredicateSym, BaseTerm>();

        var initialFactTypes = new Dictionary<PredicateSym, Dictionary<ulong, BaseTerm>>();
        foreach (Atom f in initialFacts)
        {
            var observation = new BaseTerm[f.Args.Count];
            for (int i = 0; i < f.Args.Count; i++)
            {
                observation[i] = Bounds.BoundOfArg(f.Args[i], null, nameTrie);
            }
            ApplyFn relType = TypeExprs.NewRelType(observation);
            if (!initialFactTypes.TryGetValue(f.Predicate, out Dictionary<ulong, BaseTerm>? m))
            {
                m = [];
                initialFactTypes[f.Predicate] = m;
            }
            m[relType.Hash()] = relType;
        }

        var initialFactMap = new Dictionary<PredicateSym, BaseTerm>();
        foreach ((PredicateSym pred, Dictionary<ulong, BaseTerm> map) in initialFactTypes)
        {
            List<BaseTerm> relTypes = map.Values.ToList();
            initialFactMap[pred] = relTypes.Count == 1
                ? relTypes[0]
                : TypeExprs.NewUnionType(relTypes.ToArray());
        }

        foreach (Decl decl in programInfo.Decls.Values)
        {
            if (decl.IsSynthetic() && !decl.IsExtensional())
            {
                continue;
            }
            PredicateSym pred = decl.DeclaredAtom.Predicate;
            relTypeMap[pred] = TypeExprs.RelTypeExprFromDecl(programInfo.Decls[pred]);
        }

        foreach ((PredicateSym pred, BaseTerm relTypeExpr) in Symbols.Symbols.BuiltinRelations)
        {
            relTypeMap[pred] = relTypeExpr;
        }

        return new BoundsAnalyzer(programInfo, nameTrie, rulesMap, relTypeMap, initialFactMap);
    }

    /// <summary>Checks whether the rules respect the bounds.</summary>
    public void BoundsCheck()
    {
        var predMap = new Dictionary<string, PredicateSym>(StringComparer.Ordinal);
        foreach (PredicateSym pred in ProgramInfo.IdbPredicates)
        {
            predMap[pred.Symbol] = pred;
        }
        foreach (PredicateSym pred in InitialFactMap.Keys)
        {
            predMap[pred.Symbol] = pred;
        }
        List<PredicateSym> preds = predMap.Values.ToList();
        preds.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
        foreach (PredicateSym pred in preds)
        {
            InferAndCheckBounds(pred);
        }
    }

    private void InferAndCheckBounds(PredicateSym pred)
    {
        if (!ProgramInfo.Decls.TryGetValue(pred, out Decl? decl))
        {
            return;
        }
        if (!decl.IsSynthetic())
        {
            CheckClauses(decl);
            return;
        }
        InferRelTypes(pred);
    }

    private void CheckClauses(Decl decl)
    {
        PredicateSym pred = decl.DeclaredAtom.Predicate;
        List<Clause> clauses = RulesMap.TryGetValue(pred, out List<Clause>? list) ? list : [];

        BaseTerm declaredRelTypeExpr = TypeExprs.RelTypeExprFromDecl(decl);

        if (InitialFactMap.TryGetValue(pred, out BaseTerm? initialFactRelTypes))
        {
            foreach (BaseTerm inferred in TypeExprs.RelTypeAlternatives(initialFactRelTypes))
            {
                Dictionary<Variable, BaseTerm> typeCtx = TypeExprs.GetTypeContext(declaredRelTypeExpr);
                if (!Symbols.Symbols.SetConforms(typeCtx, inferred, declaredRelTypeExpr))
                {
                    throw new MangleException($"found unit clause with {inferred} that does not conform to any decl {declaredRelTypeExpr}");
                }
            }
        }

        foreach (Clause clause in clauses)
        {
            var ic = new InferContext(this, decl, clause);
            BaseTerm inferredRelTypeExpr = ic.InferRelTypesFromClause();
            Dictionary<Variable, BaseTerm> typeCtx = TypeExprs.GetTypeContext(declaredRelTypeExpr);
            if (!Symbols.Symbols.SetConforms(typeCtx, inferredRelTypeExpr, declaredRelTypeExpr))
            {
                var rules = new StringBuilder();
                foreach (Clause r in clauses)
                {
                    rules.Append(r).Append('\n');
                }
                throw new MangleException(
                    $"type mismatch for pred {decl.DeclaredAtom} rule: {clause} \n inferred: {inferredRelTypeExpr}\nvs declared {declaredRelTypeExpr}");
            }
        }
    }

    /// <summary>Returns feasible alternatives for a subgoal p(e1...eN).</summary>
    internal (List<BaseTerm> Alternatives, List<Dictionary<Variable, BaseTerm>> Contexts) FeasibleAlternatives(
        PredicateSym pred,
        BaseTerm relTypeExpr,
        IReadOnlyList<BaseTerm> args,
        Dictionary<Variable, BaseTerm>? varRanges,
        Dictionary<Variable, BaseTerm>? typeCtx)
    {
        if (pred.Symbol == Symbols.Symbols.ListMember.Symbol)
        {
            BaseTerm tpe = Bounds.BoundOfArg(args[1], varRanges, NameTrie);
            if (tpe.Equals(Constant.AnyBound))
            {
                return ([TypeExprs.NewRelType(Constant.AnyBound, TypeExprs.NewListType(Constant.AnyBound))], []);
            }
            if (TypeExprs.IsListTypeExpression(tpe))
            {
                BaseTerm elemTpe = TypeExprs.ListTypeArg(tpe);
                BaseTerm bound;
                if (args[0] is Variable v && varRanges is not null && varRanges.TryGetValue(v, out BaseTerm? range))
                {
                    bound = range;
                }
                else if (args[0] is Variable)
                {
                    bound = elemTpe;
                }
                else
                {
                    bound = Bounds.BoundOfArg(args[0], varRanges, NameTrie);
                }
                BaseTerm meet = Symbols.Symbols.LowerBound(typeCtx, [bound, elemTpe]);
                if (!meet.Equals(Symbols.Symbols.EmptyType))
                {
                    return ([TypeExprs.NewRelType(meet, tpe)], [typeCtx ?? []]);
                }
                throw new MangleException($"pred {pred} on args [{string.Join(", ", args)}] cannot succeed var ranges [{Describe(varRanges)}]");
            }
        }
        if (pred.Symbol == Symbols.Symbols.MatchPrefix.Symbol)
        {
            BaseTerm tpe = Bounds.BoundOfArg(args[0], varRanges, NameTrie);
            BaseTerm prefix = args[1];
            BaseTerm meet = Symbols.Symbols.LowerBound(null, [tpe, prefix]);
            if (!meet.Equals(Symbols.Symbols.EmptyType))
            {
                return ([TypeExprs.NewRelType(meet, Constant.NameBound)], [typeCtx ?? []]);
            }
            throw new MangleException($"pred {pred} cannot succeed: type {tpe} is incompatible with {prefix}");
        }
        if (pred.Symbol == Symbols.Symbols.MatchEntry.Symbol)
        {
            BaseTerm tpe = Bounds.BoundOfArg(args[0], varRanges, NameTrie);
            if (TypeExprs.IsMapTypeExpression(tpe))
            {
                (BaseTerm keyType, BaseTerm valTpe) = TypeExprs.MapTypeArgs(tpe);
                BaseTerm bound;
                if (args[1] is Variable v && varRanges is not null && varRanges.TryGetValue(v, out BaseTerm? range))
                {
                    bound = range;
                }
                else if (args[1] is Variable)
                {
                    bound = keyType;
                }
                else
                {
                    bound = Bounds.BoundOfArg(args[1], varRanges, NameTrie);
                }
                BaseTerm meet = Symbols.Symbols.LowerBound(typeCtx, [bound, keyType]);
                if (!meet.Equals(Symbols.Symbols.EmptyType))
                {
                    BaseTerm valbound;
                    if (args[2] is Variable v2 && varRanges is not null && varRanges.TryGetValue(v2, out BaseTerm? range2))
                    {
                        valbound = range2;
                    }
                    else if (args[2] is Variable)
                    {
                        valbound = valTpe;
                    }
                    else
                    {
                        valbound = Bounds.BoundOfArg(args[2], varRanges, NameTrie);
                    }
                    BaseTerm valmeet = Symbols.Symbols.LowerBound(null, [valbound, valTpe]);
                    if (!valmeet.Equals(Symbols.Symbols.EmptyType))
                    {
                        return ([TypeExprs.NewRelType(tpe, keyType, valmeet)], [typeCtx ?? []]);
                    }
                    throw new MangleException($"pred {pred} on args [{string.Join(", ", args)}] val type mismatch got {valbound} want {valTpe}");
                }
                throw new MangleException($"pred {pred} on args [{string.Join(", ", args)}] key type mismatch got {bound} want {keyType}");
            }
        }
        if (pred.Symbol == Symbols.Symbols.MatchField.Symbol)
        {
            BaseTerm tpe = Bounds.BoundOfArg(args[0], varRanges, NameTrie);
            if (TypeExprs.IsStructTypeExpression(tpe) ||
                TypeExprs.IsTaggedUnionTypeExpression(tpe) ||
                TypeExprs.IsUnionTypeExpression(tpe))
            {
                BaseTerm fieldTpe = TypeExprs.StructTypeField(tpe, (Constant)args[1]);
                BaseTerm bound;
                if (args[2] is Variable v && varRanges is not null && varRanges.TryGetValue(v, out BaseTerm? range))
                {
                    bound = range;
                }
                else if (args[2] is Variable)
                {
                    bound = fieldTpe;
                }
                else
                {
                    bound = Bounds.BoundOfArg(args[2], varRanges, NameTrie);
                }
                BaseTerm meet = Symbols.Symbols.LowerBound(typeCtx, [bound, fieldTpe]);
                if (!meet.Equals(Symbols.Symbols.EmptyType))
                {
                    return ([TypeExprs.NewRelType(Constant.AnyBound, Constant.NameBound, meet)], [typeCtx ?? []]);
                }
                throw new MangleException($"pred {pred} on args [{string.Join(", ", args)}] cannot succeed var ranges [{Describe(varRanges)}]");
            }
        }
        if (pred.Symbol == Symbols.Symbols.Filter.Symbol)
        {
            if (args.Count != 1)
            {
                throw new MangleException($"pred {pred} expects one argument, got [{string.Join(", ", args)}]");
            }
            BaseTerm fnTpe = Bounds.BoundOfArg(args[0], varRanges, NameTrie);
            if (fnTpe.Equals(Symbols.Symbols.EmptyType))
            {
                throw new MangleException($":filter argument {args[0]} has a type error");
            }
            if (Symbols.Symbols.LowerBound(typeCtx, [fnTpe, TypeExprs.BoolType()]).Equals(Symbols.Symbols.EmptyType))
            {
                throw new MangleException($":filter argument {args[0]} has type {fnTpe}, which is not boolean");
            }
            return ([Symbols.Symbols.BuiltinRelations[Symbols.Symbols.Filter]], [typeCtx ?? []]);
        }

        List<BaseTerm> alternatives = TypeExprs.RelTypeAlternatives(relTypeExpr).ToList();

        (BaseTerm ArgBound, SubstMap Subst) ArgBoundForAlternative(BaseTerm alternative)
        {
            HashSet<Variable> usedTypeVars = typeCtx is null ? [] : new HashSet<Variable>(typeCtx.Keys);
            var argBound = new BaseTerm[args.Count];
            IReadOnlyList<BaseTerm> relTypeArgs = TypeExprs.RelTypeArgs(alternative);
            for (int i = 0; i < args.Count; i++)
            {
                Variable v = args[i] is Variable vv ? vv : default;
                if (args[i] is not Variable)
                {
                    argBound[i] = Bounds.BoundOfArg(args[i], varRanges, NameTrie);
                }
                if (varRanges is not null && varRanges.TryGetValue(v, out BaseTerm? range))
                {
                    argBound[i] = range;
                }
                else
                {
                    argBound[i] = relTypeArgs[i];
                }
            }
            ApplyFn relTpe = TypeExprs.NewRelType(argBound);
            var typeVars = new HashSet<Variable>();
            AstTerms.AddVars(relTpe, typeVars);
            var freshTypeSubst = new SubstMap();
            foreach (Variable tv in typeVars)
            {
                freshTypeSubst[tv] = AstTerms.FreshVariable(usedTypeVars);
            }
            return ((BaseTerm)relTpe.ApplySubstBase(freshTypeSubst), freshTypeSubst);
        }

        var feasible = new List<BaseTerm>();
        var feasibleSubst = new List<Dictionary<Variable, BaseTerm>>();
        foreach (BaseTerm alternative in alternatives)
        {
            (BaseTerm argBound, SubstMap newTypeSubst) = ArgBoundForAlternative(alternative);
            BaseTerm substitutedAlternative = alternative.ApplySubstBase(newTypeSubst);
            var newTypeCtx = new Dictionary<Variable, BaseTerm>();
            if (typeCtx is not null)
            {
                foreach ((Variable v, BaseTerm bound) in typeCtx)
                {
                    newTypeCtx[v] = bound;
                }
            }
            foreach (Variable v in newTypeSubst.Keys)
            {
                newTypeCtx[v] = Constant.AnyBound;
            }
            BaseTerm tpe = Symbols.Symbols.LowerBound(newTypeCtx, [argBound, substitutedAlternative]);
            if (!tpe.Equals(Symbols.Symbols.EmptyType))
            {
                feasible.Add(substitutedAlternative);
                feasibleSubst.Add(newTypeSubst);
            }
        }
        if (feasible.Count == 0)
        {
            throw new MangleException(
                $"no feasible alternative reltypes {relTypeExpr} args [{string.Join(", ", args)}] var ranges [{Describe(varRanges)}]");
        }
        return (feasible, feasibleSubst);
    }

    private static string Describe(Dictionary<Variable, BaseTerm>? map) =>
        map is null ? "" : string.Join(", ", map.Select(kv => $"{kv.Key}:{kv.Value}"));

    internal List<BaseTerm> GetOrInferRelTypes(
        PredicateSym pred,
        IReadOnlyList<BaseTerm> args,
        Dictionary<Variable, BaseTerm>? varRanges,
        Dictionary<Variable, BaseTerm>? typeCtx)
    {
        if (RelTypeMap.TryGetValue(pred, out BaseTerm? relType))
        {
            return FeasibleAlternatives(pred, relType, args, varRanges, typeCtx).Alternatives;
        }
        if (Inferred.TryGetValue(pred, out BaseTerm? inferredRelType))
        {
            return FeasibleAlternatives(pred, inferredRelType, args, varRanges, typeCtx).Alternatives;
        }
        if (Visiting.Contains(pred))
        {
            BaseTerm relTypeExpr = TypeExprs.RelTypeExprFromDecl(ProgramInfo.Decls[pred]);
            return [relTypeExpr];
        }
        Visiting.Add(pred);
        try
        {
            BaseTerm relTypeExpr = InferRelTypes(pred);
            Inferred[pred] = relTypeExpr;
            return FeasibleAlternatives(pred, relTypeExpr, args, varRanges, null).Alternatives;
        }
        finally
        {
            Visiting.Remove(pred);
        }
    }

    internal BaseTerm InferRelTypes(PredicateSym pred)
    {
        if (RelTypeMap.TryGetValue(pred, out BaseTerm? existing))
        {
            return existing;
        }
        if (Inferred.TryGetValue(pred, out BaseTerm? inferredExisting))
        {
            return inferredExisting;
        }

        var alternatives = new List<BaseTerm>();
        if (InitialFactMap.TryGetValue(pred, out BaseTerm? initialFactRelTypeExpr))
        {
            alternatives.AddRange(TypeExprs.RelTypeAlternatives(initialFactRelTypeExpr));
        }

        List<Clause> clauses = RulesMap.TryGetValue(pred, out List<Clause>? list) ? list : [];
        foreach (Clause clause in clauses)
        {
            var ic = new InferContext(this, null, clause);
            BaseTerm relType = ic.InferRelTypesFromClause();
            foreach (BaseTerm alternative in TypeExprs.RelTypeAlternatives(relType))
            {
                if (!Symbols.Symbols.SetConforms(null, alternative, TypeExprs.RelTypeFromAlternatives(alternatives)))
                {
                    alternatives.Add(alternative);
                }
            }
        }
        BaseTerm result = TypeExprs.RelTypeFromAlternatives(alternatives);
        Inferred[pred] = result;
        return result;
    }
}

/// <summary>Inference context for one clause.</summary>
internal sealed class InferContext
{
    private readonly BoundsAnalyzer _bc;
    private readonly PredicateSym _pred;
    private readonly Decl? _decl;
    private readonly IReadOnlyList<Mode> _modes;
    private readonly Clause _clause;

    public InferContext(BoundsAnalyzer bc, Decl? decl, Clause clause)
    {
        _bc = bc;
        _decl = decl;
        _pred = decl?.DeclaredAtom.Predicate ?? default;
        _modes = decl?.Modes() ?? [];
        _clause = clause;
    }

    internal sealed class InferState
    {
        public int Index;
        public VarList UsedVars;
        public List<BaseTerm> VarTpe;

        public InferState(int index, VarList usedVars, List<BaseTerm> varTpe)
        {
            Index = index;
            UsedVars = usedVars;
            VarTpe = varTpe;
        }

        public InferState MakeNext() => new(Index + 1, UsedVars, new List<BaseTerm>(VarTpe));

        public void AddOrRefine(Variable v, BaseTerm tpe)
        {
            if (tpe.Equals(Symbols.Symbols.EmptyType))
            {
                throw new MangleException($"variable {v} has empty type");
            }
            if (v.Symbol == "_")
            {
                return;
            }
            int i = UsedVars.Find(v);
            if (i == -1)
            {
                UsedVars = UsedVars.Extend([v]);
                VarTpe.Add(tpe);
                return;
            }
            BaseTerm old = VarTpe[i];
            BaseTerm refined = Symbols.Symbols.LowerBound(new Dictionary<Variable, BaseTerm>(), [old, tpe]);
            if (refined.Equals(Symbols.Symbols.EmptyType))
            {
                throw new MangleException($"variable {v} cannot have both {old} and {tpe}");
            }
            VarTpe[i] = refined;
        }

        public void RefineNegative(Variable v, BaseTerm tpe)
        {
            if (v.Symbol == "_")
            {
                return;
            }
            int i = UsedVars.Find(v);
            if (i == -1)
            {
                return;
            }
            BaseTerm existing = VarTpe[i];
            if (existing.Equals(tpe))
            {
                throw new MangleException($"variable {v} bounded by {existing} cannot be refined with negative {tpe}");
            }
            if (!TypeExprs.IsUnionTypeExpression(existing))
            {
                return;
            }
            BaseTerm newTpe = TypeExprs.RemoveFromUnionType(tpe, existing);
            if (newTpe.Equals(Symbols.Symbols.EmptyType))
            {
                throw new MangleException($"variable {v} bounded by {existing} cannot be refined with negative {tpe}");
            }
            VarTpe[i] = newTpe;
        }

        public Dictionary<Variable, BaseTerm> AsMap()
        {
            var m = new Dictionary<Variable, BaseTerm>(VarTpe.Count);
            for (int i = 0; i < UsedVars.Vars.Count; i++)
            {
                m[UsedVars.Vars[i]] = VarTpe[i];
            }
            return m;
        }
    }

    internal BaseTerm InferRelTypesFromClause()
    {
        var usedVars = new VarList();
        var state = new InferState(0, usedVars, []);

        if (_decl is not null && _modes.Count == 1)
        {
            for (int i = 0; i < _modes[0].Args.Count; i++)
            {
                if (_clause.Head.Args[i] is not Variable v)
                {
                    continue;
                }
                if (_modes[0].Args[i] == ArgMode.Input)
                {
                    state.UsedVars = state.UsedVars.Extend([v]);
                    var types = new List<BaseTerm>();
                    if (_decl.Bounds.Count > 0)
                    {
                        foreach (BoundDecl b in _decl.Bounds)
                        {
                            types.Add(b.Bounds[i]);
                        }
                    }
                    else
                    {
                        types.Add(Constant.AnyBound);
                    }
                    state.VarTpe.Add(types.Count == 1 ? types[0] : TypeExprs.NewUnionType(types.ToArray()));
                }
            }
        }

        IReadOnlyList<Term> premises = _clause.Premises ?? [];
        var levels = new List<List<InferState>>();
        for (int i = 0; i <= premises.Count; i++)
        {
            levels.Add([]);
        }
        levels[0] = [state];
        for (int i = 0; i < premises.Count; i++)
        {
            foreach (InferState s in levels[i])
            {
                try
                {
                    levels[i + 1].AddRange(InferRelTypesFromPremise(premises, s));
                }
                catch (MangleException)
                {
                    // Skip this state.
                }
            }
            if (levels[i + 1].Count == 0)
            {
                throw new MangleException($"type mismatch: cannot find assignment that works for premise {premises[i]}");
            }
        }

        if (_clause.HeadTime is { } headTime)
        {
            var nextStates = new List<InferState>();
            MangleException? lastErr = null;
            foreach (InferState s in levels[premises.Count])
            {
                bool valid = true;
                try
                {
                    if (headTime.Start.Type == TemporalBoundType.VariableBound)
                    {
                        s.AddOrRefine(headTime.Start.Variable, Constant.TimeBound);
                    }
                }
                catch (MangleException e)
                {
                    valid = false;
                    lastErr = e;
                }
                if (valid && headTime.End.Type == TemporalBoundType.VariableBound)
                {
                    try
                    {
                        s.AddOrRefine(headTime.End.Variable, Constant.TimeBound);
                    }
                    catch (MangleException e)
                    {
                        valid = false;
                        lastErr = e;
                    }
                }
                if (valid)
                {
                    nextStates.Add(s);
                }
            }
            if (nextStates.Count == 0)
            {
                if (lastErr is null)
                {
                    throw new MangleException("HeadTime variables must be of type Time");
                }
                throw new MangleException($"HeadTime variables must be of type Time: {lastErr.Message}", lastErr);
            }
            levels[premises.Count] = nextStates;
        }

        var relTypes = new List<BaseTerm>();
        foreach (InferState s in levels[premises.Count])
        {
            InferState next = s.MakeNext();
            if (_clause.Transform is not null)
            {
                bool inGroupBy = HasGroupByTransform(_clause);
                foreach (TransformStmt tr in _clause.Transform.Statements)
                {
                    if (tr.Var is { } var)
                    {
                        BaseTerm tpe = inGroupBy && Builtin.Builtin.IsReducerFunction(tr.Fn.Function)
                            ? Bounds.TypeOfReducerStmt(tr.Fn, next.AsMap(), _bc.NameTrie)
                            : Bounds.TypeOfFn(tr.Fn, next.AsMap(), _bc.NameTrie);
                        next.AddOrRefine(var, tpe);
                    }
                }
            }
            var headTuple = new BaseTerm[_clause.Head.Args.Count];
            for (int i = 0; i < _clause.Head.Args.Count; i++)
            {
                headTuple[i] = Bounds.BoundOfArg(_clause.Head.Args[i], next.AsMap(), _bc.NameTrie);
            }
            relTypes.Add(TypeExprs.NewRelType(headTuple));
        }
        return TypeExprs.RelTypeFromAlternatives(relTypes);
    }

    private static bool HasGroupByTransform(Clause clause) =>
        clause.Transform is { Statements.Count: > 0 } t &&
        t.Statements[0].Fn.Function.Symbol == Symbols.Symbols.GroupBy.Symbol;

    private List<InferState> InferRelTypesFromPremise(IReadOnlyList<Term> premises, InferState state)
    {
        var nextStates = new List<InferState>();
        var typeCtx = new Dictionary<Variable, BaseTerm>();

        Term premise = premises[state.Index];
        switch (premise)
        {
            case Atom atom:
            {
                List<BaseTerm> alternatives;
                if (atom.Predicate.Equals(Symbols.Symbols.MatchField))
                {
                    if (atom.Args[0] is not Variable scrutinee)
                    {
                        throw new MangleException(":match_field must be applied to a variable");
                    }
                    int i = state.UsedVars.Find(scrutinee);
                    if (i == -1)
                    {
                        throw new MangleException(":match_field must be applied to a bound variable");
                    }
                    BaseTerm scrutineeType = state.VarTpe[i];
                    if (scrutineeType.Equals(Constant.AnyBound))
                    {
                        alternatives = [Symbols.Symbols.BuiltinRelations[Symbols.Symbols.MatchField]];
                    }
                    else
                    {
                        if (atom.Args[1] is not Constant name || name.Type != ConstantType.NameType)
                        {
                            throw new MangleException(":match_field field selector must be a constant");
                        }
                        BaseTerm projected;
                        try
                        {
                            projected = TypeExprs.StructTypeField(scrutineeType, name);
                        }
                        catch (MangleException)
                        {
                            throw new MangleException($":match_field struct type {scrutineeType} does not have field {name}");
                        }
                        alternatives = [TypeExprs.NewRelType(scrutineeType, Constant.NameBound, projected)];
                    }
                }
                else if (_bc.RelTypeMap.TryGetValue(atom.Predicate, out BaseTerm? declared))
                {
                    alternatives = _bc.FeasibleAlternatives(atom.Predicate, declared, atom.Args, state.AsMap(), typeCtx).Alternatives;
                }
                else
                {
                    alternatives = _bc.GetOrInferRelTypes(atom.Predicate, atom.Args, state.AsMap(), typeCtx);
                }

                foreach (BaseTerm alternative in alternatives)
                {
                    IReadOnlyList<BaseTerm> relTypeArgs = TypeExprs.RelTypeArgs(alternative);
                    InferState nextState = state.MakeNext();
                    for (int i = 0; i < atom.Args.Count; i++)
                    {
                        if (atom.Args[i] is Variable v)
                        {
                            try
                            {
                                nextState.AddOrRefine(v, relTypeArgs[i]);
                            }
                            catch (MangleException)
                            {
                                // Feasible alternatives guarantee this succeeds.
                            }
                        }
                    }
                    nextStates.Add(nextState);
                }
                return nextStates;
            }
            case NegAtom neg:
            {
                Atom atom = neg.Atom;
                List<BaseTerm> alternatives;
                if (_bc.RelTypeMap.TryGetValue(atom.Predicate, out BaseTerm? declared))
                {
                    alternatives = _bc.FeasibleAlternatives(atom.Predicate, declared, atom.Args, state.AsMap(), typeCtx).Alternatives;
                }
                else
                {
                    alternatives = _bc.GetOrInferRelTypes(atom.Predicate, atom.Args, state.AsMap(), typeCtx);
                }

                foreach (BaseTerm alternative in alternatives)
                {
                    IReadOnlyList<BaseTerm> relTypeArgs = TypeExprs.RelTypeArgs(alternative);
                    InferState nextState = state.MakeNext();
                    bool feasible = true;
                    if (atom.Predicate.Equals(Symbols.Symbols.MatchPrefix))
                    {
                        for (int i = 0; i < atom.Args.Count; i++)
                        {
                            if (atom.Args[i] is Variable v)
                            {
                                try
                                {
                                    nextState.RefineNegative(v, relTypeArgs[i]);
                                }
                                catch (MangleException)
                                {
                                    feasible = false;
                                    break;
                                }
                            }
                        }
                    }
                    if (feasible)
                    {
                        nextStates.Add(nextState);
                    }
                }
                return nextStates;
            }
            case TemporalLiteral tl:
            {
                var tempState = new InferState(0, state.UsedVars, state.VarTpe);
                List<InferState> tempNextStates = InferRelTypesFromPremise([tl.Literal], tempState);
                foreach (InferState s in tempNextStates)
                {
                    s.Index = state.Index + 1;
                    if (tl.Interval is { } interval)
                    {
                        if (interval.Start.Type == TemporalBoundType.VariableBound)
                        {
                            s.AddOrRefine(interval.Start.Variable, Constant.TimeBound);
                        }
                        if (interval.End.Type == TemporalBoundType.VariableBound)
                        {
                            s.AddOrRefine(interval.End.Variable, Constant.TimeBound);
                        }
                    }
                }
                return tempNextStates;
            }
            case Eq eq:
            {
                InferState nextState = state.MakeNext();
                Dictionary<Variable, BaseTerm> varRanges = nextState.AsMap();
                if (eq.Left is Variable leftVar)
                {
                    BaseTerm tpe = Bounds.BoundOfArg(eq.Right, varRanges, _bc.NameTrie);
                    nextState.AddOrRefine(leftVar, tpe);
                }
                if (eq.Right is Variable rightVar)
                {
                    BaseTerm tpe = Bounds.BoundOfArg(eq.Left, varRanges, _bc.NameTrie);
                    nextState.AddOrRefine(rightVar, tpe);
                }
                return [nextState];
            }
            case Ineq ineq:
            {
                InferState nextState = state.MakeNext();
                BaseTerm leftTpe = Bounds.BoundOfArg(ineq.Left, state.AsMap(), _bc.NameTrie);
                BaseTerm rightTpe = Bounds.BoundOfArg(ineq.Right, state.AsMap(), _bc.NameTrie);
                BaseTerm tpe = Symbols.Symbols.LowerBound(new Dictionary<Variable, BaseTerm>(), [leftTpe, rightTpe]);
                if (tpe.Equals(Symbols.Symbols.EmptyType))
                {
                    throw new MangleException($"type mismatch {premise} : left type {leftTpe} right type {rightTpe}");
                }
                if (ineq.Left is Variable leftVar)
                {
                    nextState.AddOrRefine(leftVar, tpe);
                }
                if (ineq.Right is Variable rightVar)
                {
                    nextState.AddOrRefine(rightVar, tpe);
                }
                return [nextState];
            }
        }
        throw new MangleException($"unexpected state {premise}");
    }
}

/// <summary>Type computation for bounds checking.</summary>
public static class Bounds
{
    public static BaseTerm BoundOfArg(BaseTerm x, Dictionary<Variable, BaseTerm>? varRanges, NameTrie nameTrie)
    {
        switch (x)
        {
            case Variable z:
                if (varRanges is not null && varRanges.TryGetValue(z, out BaseTerm? bound))
                {
                    return bound;
                }
                return Constant.AnyBound;

            case Constant z:
                switch (z.Type)
                {
                    case ConstantType.NumberType:
                        return Constant.NumberBound;
                    case ConstantType.Float64Type:
                        return Constant.Float64Bound;
                    case ConstantType.StringType:
                        return Constant.StringBound;
                    case ConstantType.TimeType:
                        return Constant.TimeBound;
                    case ConstantType.DurationType:
                        return Constant.DurationBound;
                    case ConstantType.NameType:
                        return nameTrie.PrefixName(z.Symbol);
                    case ConstantType.ListShape:
                        return BoundOfArg(new ApplyFn(Symbols.Symbols.List, z.ListValues().Cast<BaseTerm>().ToArray()), varRanges, nameTrie);
                    case ConstantType.MapShape:
                    {
                        var args = new List<BaseTerm>();
                        foreach (KeyValuePair<Constant, Constant> kv in z.MapValues())
                        {
                            args.Add(kv.Key);
                            args.Add(kv.Value);
                        }
                        return BoundOfArg(new ApplyFn(Symbols.Symbols.Map, args), varRanges, nameTrie);
                    }
                    case ConstantType.StructShape:
                    {
                        var args = new List<BaseTerm>();
                        foreach (KeyValuePair<Constant, Constant> kv in z.StructValues())
                        {
                            args.Add(kv.Key);
                            args.Add(kv.Value);
                        }
                        return BoundOfArg(new ApplyFn(Symbols.Symbols.Struct, args), varRanges, nameTrie);
                    }
                    default:
                        return Constant.AnyBound;
                }

            case ApplyFn z:
                switch (z.Function.Symbol)
                {
                    case "fn:list":
                    {
                        if (z.Args.Count == 0)
                        {
                            return new ApplyFn(Symbols.Symbols.ListType, [Constant.BotBound]);
                        }
                        var argTypes = z.Args.Select(a => BoundOfArg(a, varRanges, nameTrie)).ToList();
                        return TypeExprs.NewListType(Symbols.Symbols.UpperBound(null, argTypes));
                    }
                    case "fn:map":
                    {
                        var keyTpes = new List<BaseTerm>();
                        var valTpes = new List<BaseTerm>();
                        for (int i = 0; i < z.Args.Count; i += 2)
                        {
                            keyTpes.Add(BoundOfArg(z.Args[i], varRanges, nameTrie));
                            valTpes.Add(BoundOfArg(z.Args[i + 1], varRanges, nameTrie));
                        }
                        return TypeExprs.NewMapType(
                            Symbols.Symbols.UpperBound(null, keyTpes),
                            Symbols.Symbols.UpperBound(null, valTpes));
                    }
                    case "fn:struct":
                    {
                        var fields = new List<BaseTerm>();
                        for (int i = 0; i < z.Args.Count; i += 2)
                        {
                            fields.Add(z.Args[i]);
                            fields.Add(BoundOfArg(z.Args[i + 1], varRanges, nameTrie));
                        }
                        return TypeExprs.NewStructType(fields.ToArray());
                    }
                    case "fn:struct:get":
                    {
                        BaseTerm structTpe = BoundOfArg(z.Args[0], varRanges, nameTrie);
                        if (!TypeExprs.IsStructTypeExpression(structTpe))
                        {
                            return Symbols.Symbols.EmptyType;
                        }
                        if (z.Args[1] is not Constant field || field.Type != ConstantType.NameType)
                        {
                            return Symbols.Symbols.EmptyType;
                        }
                        try
                        {
                            return TypeExprs.StructTypeField(structTpe, field);
                        }
                        catch (MangleException)
                        {
                            return Symbols.Symbols.EmptyType;
                        }
                    }
                    case "fn:tuple":
                    {
                        var argTypes = z.Args.Select(a => BoundOfArg(a, varRanges, nameTrie)).ToList();
                        return TypeExprs.NewTupleType(argTypes.ToArray());
                    }
                    case "fn:string:concat":
                        return Constant.StringBound;
                    case "fn:sum":
                    case "fn:min":
                    case "fn:max":
                        return ListReducerBound(z, varRanges, nameTrie, Constant.NumberBound);
                    case "fn:duration:sum":
                    case "fn:duration:min":
                    case "fn:duration:max":
                        return ListReducerBound(z, varRanges, nameTrie, Constant.DurationBound);
                    case "fn:time:min":
                    case "fn:time:max":
                        return ListReducerBound(z, varRanges, nameTrie, Constant.TimeBound);
                    case "fn:plus":
                    case "fn:minus":
                    case "fn:mult":
                    case "fn:mod":
                    case "fn:div":
                        foreach (BaseTerm arg in z.Args)
                        {
                            if (!Constant.NumberBound.Equals(BoundOfArg(arg, varRanges, nameTrie)))
                            {
                                return Symbols.Symbols.EmptyType;
                            }
                        }
                        return Constant.NumberBound;
                    case "fn:float:plus":
                    case "fn:float:mult":
                    case "fn:float:div":
                        foreach (BaseTerm arg in z.Args)
                        {
                            if (!Constant.Float64Bound.Equals(BoundOfArg(arg, varRanges, nameTrie)))
                            {
                                return Symbols.Symbols.EmptyType;
                            }
                        }
                        return Constant.Float64Bound;
                }

                BaseTerm? fnTpe = Builtin.Builtin.GetBuiltinFunctionType(z.Function);
                if (fnTpe is not null)
                {
                    try
                    {
                        return CheckFunApply(z, fnTpe, varRanges, nameTrie);
                    }
                    catch (MangleException)
                    {
                        return Symbols.Symbols.EmptyType;
                    }
                }
                return Constant.AnyBound;

            default:
                return Constant.AnyBound;
        }
    }

    public static BaseTerm TypeOfFn(ApplyFn x, Dictionary<Variable, BaseTerm> varRanges, NameTrie nameTrie)
    {
        switch (x.Function.Symbol)
        {
            case "fn:plus":
            case "fn:minus":
            case "fn:mult":
            case "fn:mod":
            case "fn:div":
                foreach (BaseTerm arg in x.Args)
                {
                    if (!Constant.NumberBound.Equals(BoundOfArg(arg, varRanges, nameTrie)))
                    {
                        return Symbols.Symbols.EmptyType;
                    }
                }
                return Constant.NumberBound;
            case "fn:float:div":
            case "fn:float:plus":
            case "fn:float:mult":
                foreach (BaseTerm arg in x.Args)
                {
                    if (!Constant.Float64Bound.Equals(BoundOfArg(arg, varRanges, nameTrie)))
                    {
                        return Symbols.Symbols.EmptyType;
                    }
                }
                return Constant.Float64Bound;
        }
        BaseTerm? fnTpe = Builtin.Builtin.GetBuiltinFunctionType(x.Function);
        if (fnTpe is null)
        {
            return Constant.AnyBound;
        }
        try
        {
            return CheckFunApply(x, fnTpe, varRanges, nameTrie);
        }
        catch (MangleException)
        {
            return Constant.AnyBound;
        }
    }

    public static BaseTerm TypeOfReducerStmt(ApplyFn x, Dictionary<Variable, BaseTerm> varRanges, NameTrie nameTrie)
    {
        switch (x.Function.Symbol)
        {
            case "fn:count":
            case "fn:count_distinct":
                return Constant.NumberBound;
            case "fn:collect":
            case "fn:collect_distinct":
            {
                var elemTpes = x.Args.Select(a => BoundOfArg(a, varRanges, nameTrie)).ToList();
                BaseTerm elem = elemTpes[0];
                if (elemTpes.Count > 1)
                {
                    elem = TypeExprs.NewTupleType(elemTpes.ToArray());
                }
                return TypeExprs.NewListType(elem);
            }
            case "fn:sum":
            case "fn:min":
            case "fn:max":
                return AggregateReducerBound(x, varRanges, nameTrie, Constant.NumberBound, Constant.NumberBound);
            case "fn:float:sum":
            case "fn:float:min":
            case "fn:float:max":
                return AggregateReducerBound(x, varRanges, nameTrie, Constant.Float64Bound, Constant.Float64Bound);
            case "fn:duration:sum":
            case "fn:duration:min":
            case "fn:duration:max":
                return AggregateReducerBound(x, varRanges, nameTrie, Constant.DurationBound, Constant.DurationBound);
            case "fn:time:min":
            case "fn:time:max":
                return AggregateReducerBound(x, varRanges, nameTrie, Constant.TimeBound, Constant.TimeBound);
        }
        BaseTerm? fnTpe = Builtin.Builtin.GetBuiltinFunctionType(x.Function);
        if (fnTpe is null)
        {
            return Constant.AnyBound;
        }
        try
        {
            return CheckFunApply(x, fnTpe, varRanges, nameTrie);
        }
        catch (MangleException)
        {
            return Constant.AnyBound;
        }
    }

    private static BaseTerm ListReducerBound(ApplyFn x, Dictionary<Variable, BaseTerm>? varRanges, NameTrie nameTrie, BaseTerm want)
    {
        if (x.Args.Count != 1)
        {
            return Symbols.Symbols.EmptyType;
        }
        BaseTerm bound = BoundOfArg(x.Args[0], varRanges, nameTrie);
        if (bound is not ApplyFn fn || !TypeExprs.IsListTypeExpression(fn))
        {
            return Symbols.Symbols.EmptyType;
        }
        BaseTerm elem = fn.Args[0];
        return elem.Equals(want) || elem.Equals(Constant.AnyBound) ? want : Symbols.Symbols.EmptyType;
    }

    private static BaseTerm AggregateReducerBound(
        ApplyFn x,
        Dictionary<Variable, BaseTerm> varRanges,
        NameTrie nameTrie,
        BaseTerm res,
        params BaseTerm[] allowed)
    {
        foreach (BaseTerm arg in x.Args)
        {
            if (arg is not Variable v)
            {
                return Symbols.Symbols.EmptyType;
            }
            BaseTerm bound = BoundOfArg(v, varRanges, nameTrie);
            if (!allowed.Any(a => bound.Equals(a)))
            {
                return Symbols.Symbols.EmptyType;
            }
        }
        return res;
    }

    private static BaseTerm CheckFunApply(
        ApplyFn z,
        BaseTerm fnTpe,
        Dictionary<Variable, BaseTerm>? varRanges,
        NameTrie nameTrie)
    {
        if (fnTpe.Equals(Symbols.Symbols.EmptyType))
        {
            throw new MangleException($"type checking for {z} not implemented");
        }
        IReadOnlyList<BaseTerm> argTypes;
        try
        {
            argTypes = TypeExprs.FunTypeArgs(fnTpe);
        }
        catch (MangleException)
        {
            throw new MangleException($"not a function type: {fnTpe}");
        }
        if (argTypes.Count != z.Args.Count)
        {
            throw new MangleException($"wrong number of arguments: expected {argTypes.Count} got {z.Args.Count}");
        }
        var actualTpes = new List<BaseTerm>(argTypes.Count);
        foreach (BaseTerm arg in z.Args)
        {
            actualTpes.Add(BoundOfArg(arg, varRanges, nameTrie));
        }
        Dictionary<Variable, BaseTerm> subst;
        try
        {
            subst = MangleUnionFind.UnifyTypeExpr(actualTpes, argTypes);
        }
        catch (MangleException e)
        {
            throw new MangleException($"could not unify [{string.Join(", ", actualTpes)}] and [{string.Join(", ", argTypes)}]: {e.Message}", e);
        }
        BaseTerm res;
        try
        {
            res = TypeExprs.FunTypeResult(fnTpe);
        }
        catch (MangleException)
        {
            throw new MangleException($"not a function type: {fnTpe}");
        }
        return res.ApplySubstBase(new SubstMap(subst));
    }
}
