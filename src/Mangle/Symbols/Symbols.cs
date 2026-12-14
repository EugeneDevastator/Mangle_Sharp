using Mangle.Ast;

namespace Mangle.Symbols;

/// <summary>Symbols for built-in functions and predicates.</summary>
public static class Symbols
{
    // Predicates.
    public static readonly PredicateSym MatchPrefix = new(":match_prefix", 2);
    public static readonly PredicateSym StartsWith = new(":string:starts_with", 2);
    public static readonly PredicateSym EndsWith = new(":string:ends_with", 2);
    public static readonly PredicateSym Contains = new(":string:contains", 2);
    public static readonly PredicateSym StringMatches = new(":string:matches", 2);
    public static readonly PredicateSym Filter = new(":filter", 1);
    public static readonly PredicateSym Lt = new(":lt", 2);
    public static readonly PredicateSym Le = new(":le", 2);
    public static readonly PredicateSym Gt = new(":gt", 2);
    public static readonly PredicateSym Ge = new(":ge", 2);
    public static readonly PredicateSym TimeLt = new(":time:lt", 2);
    public static readonly PredicateSym TimeLe = new(":time:le", 2);
    public static readonly PredicateSym TimeGt = new(":time:gt", 2);
    public static readonly PredicateSym TimeGe = new(":time:ge", 2);
    public static readonly PredicateSym DurationLt = new(":duration:lt", 2);
    public static readonly PredicateSym DurationLe = new(":duration:le", 2);
    public static readonly PredicateSym DurationGt = new(":duration:gt", 2);
    public static readonly PredicateSym DurationGe = new(":duration:ge", 2);
    public static readonly PredicateSym FloatLt = new(":float:lt", 2);
    public static readonly PredicateSym FloatLe = new(":float:le", 2);
    public static readonly PredicateSym FloatGt = new(":float:gt", 2);
    public static readonly PredicateSym FloatGe = new(":float:ge", 2);
    public static readonly PredicateSym MatchPair = new(":match_pair", 3);
    public static readonly PredicateSym MatchCons = new(":match_cons", 3);
    public static readonly PredicateSym MatchNil = new(":match_nil", 1);
    public static readonly PredicateSym MatchEntry = new(":match_entry", 3);
    public static readonly PredicateSym MatchField = new(":match_field", 3);
    public static readonly PredicateSym ListMember = new(":list:member", 2);
    public static readonly PredicateSym WithinDistance = new(":within_distance", 3);
    public static readonly PredicateSym IntervalBefore = new(":interval:before", 2);
    public static readonly PredicateSym IntervalAfter = new(":interval:after", 2);
    public static readonly PredicateSym IntervalMeets = new(":interval:meets", 2);
    public static readonly PredicateSym IntervalOverlaps = new(":interval:overlaps", 2);
    public static readonly PredicateSym IntervalDuring = new(":interval:during", 2);
    public static readonly PredicateSym IntervalContains = new(":interval:contains", 2);
    public static readonly PredicateSym IntervalStarts = new(":interval:starts", 2);
    public static readonly PredicateSym IntervalFinishes = new(":interval:finishes", 2);
    public static readonly PredicateSym IntervalEquals = new(":interval:equals", 2);

    // Interval functions.
    public static readonly FunctionSym IntervalStart = new("fn:interval:start", 1);
    public static readonly FunctionSym IntervalEnd = new("fn:interval:end", 1);
    public static readonly FunctionSym IntervalDuration = new("fn:interval:duration", 1);

    // Arithmetic.
    public static readonly FunctionSym Div = new("fn:div", -1);
    public static readonly FunctionSym FloatDiv = new("fn:float:div", -1);
    public static readonly FunctionSym FloatMult = new("fn:float:mult", -1);
    public static readonly FunctionSym FloatPlus = new("fn:float:plus", -1);
    public static readonly FunctionSym Mod = new("fn:mod", 2);
    public static readonly FunctionSym Mult = new("fn:mult", -1);
    public static readonly FunctionSym Plus = new("fn:plus", -1);
    public static readonly FunctionSym Minus = new("fn:minus", -1);
    public static readonly FunctionSym Sqrt = new("fn:sqrt", 1);

    // Aggregation.
    public static readonly FunctionSym Collect = new("fn:collect", -1);
    public static readonly FunctionSym CollectDistinct = new("fn:collect_distinct", -1);
    public static readonly FunctionSym CollectToMap = new("fn:collect_to_map", 2);
    public static readonly FunctionSym PickAny = new("fn:pick_any", 1);
    public static readonly FunctionSym Max = new("fn:max", 1);
    public static readonly FunctionSym FloatMax = new("fn:float:max", 1);
    public static readonly FunctionSym DurationMax = new("fn:duration:max", 1);
    public static readonly FunctionSym TimeMax = new("fn:time:max", 1);
    public static readonly FunctionSym Min = new("fn:min", 1);
    public static readonly FunctionSym FloatMin = new("fn:float:min", 1);
    public static readonly FunctionSym DurationMin = new("fn:duration:min", 1);
    public static readonly FunctionSym TimeMin = new("fn:time:min", 1);
    public static readonly FunctionSym Sum = new("fn:sum", 1);
    public static readonly FunctionSym FloatSum = new("fn:float:sum", 1);
    public static readonly FunctionSym DurationSum = new("fn:duration:sum", 1);
    public static readonly FunctionSym Count = new("fn:count", 0);
    public static readonly FunctionSym CountDistinct = new("fn:count_distinct", 0);
    public static readonly FunctionSym Avg = new("fn:avg", 1);
    public static readonly FunctionSym GroupBy = new("fn:group_by", -1);

    // Lists, pairs, maps, structs.
    public static readonly FunctionSym Append = new("fn:list:append", 2);
    public static readonly FunctionSym ListGet = new("fn:list:get", 2);
    public static readonly FunctionSym ListContains = new("fn:list:contains", 2);
    public static readonly FunctionSym Len = new("fn:list:len", 1);
    public static readonly FunctionSym Cons = new("fn:list:cons", 2);
    public static readonly FunctionSym Pair = new("fn:pair", 2);
    public static readonly FunctionSym MapGet = new("fn:map:get", 2);
    public static readonly FunctionSym StructGet = new("fn:struct:get", 2);
    public static readonly FunctionSym Tuple = new("fn:tuple", -1);
    public static readonly FunctionSym Some = new("fn:some", 1);
    public static readonly FunctionSym List = new("fn:list", -1);
    public static readonly FunctionSym Map = new("fn:map", -1);
    public static readonly FunctionSym Struct = new("fn:struct", -1);

    // Types.
    public static readonly FunctionSym FunType = new("fn:Fun", -1);
    public static readonly FunctionSym RelType = new("fn:Rel", -1);
    public static readonly FunctionSym SingletonType = new("fn:Singleton", 1);
    public static readonly FunctionSym NumberToString = new("fn:number:to_string", 1);
    public static readonly FunctionSym Float64ToString = new("fn:float64:to_string", 1);
    public static readonly FunctionSym NameToString = new("fn:name:to_string", 1);
    public static readonly FunctionSym NameRoot = new("fn:name:root", 1);
    public static readonly FunctionSym NameTip = new("fn:name:tip", 1);
    public static readonly FunctionSym NameList = new("fn:name:list", 1);
    public static readonly FunctionSym StringConcatenate = new("fn:string:concat", -1);
    public static readonly FunctionSym StringReplace = new("fn:string:replace", 4);

    // Time functions.
    public static readonly FunctionSym TimeNow = new("fn:time:now", 0);
    public static readonly FunctionSym TimeAdd = new("fn:time:add", 2);
    public static readonly FunctionSym TimeAddCivil = new("fn:time:add_civil", 4);
    public static readonly FunctionSym TimeSub = new("fn:time:sub", 2);
    public static readonly FunctionSym TimeFormat = new("fn:time:format", 2);
    public static readonly FunctionSym TimeFormatCivil = new("fn:time:format_civil", 3);
    public static readonly FunctionSym TimeParseRFC3339 = new("fn:time:parse_rfc3339", 1);
    public static readonly FunctionSym TimeParseCivil = new("fn:time:parse_civil", 2);
    public static readonly FunctionSym TimeYear = new("fn:time:year", 1);
    public static readonly FunctionSym TimeMonth = new("fn:time:month", 1);
    public static readonly FunctionSym TimeDay = new("fn:time:day", 1);
    public static readonly FunctionSym TimeHour = new("fn:time:hour", 1);
    public static readonly FunctionSym TimeMinute = new("fn:time:minute", 1);
    public static readonly FunctionSym TimeSecond = new("fn:time:second", 1);
    public static readonly FunctionSym TimeFromUnixNanos = new("fn:time:from_unix_nanos", 1);
    public static readonly FunctionSym TimeToUnixNanos = new("fn:time:to_unix_nanos", 1);
    public static readonly FunctionSym TimeTrunc = new("fn:time:trunc", 2);
    public static readonly FunctionSym TimeTruncCivil = new("fn:time:trunc_civil", 3);
    public static readonly FunctionSym TimeWeekdayCivil = new("fn:time:weekday_civil", 2);

    // Duration functions.
    public static readonly FunctionSym DurationAdd = new("fn:duration:add", 2);
    public static readonly FunctionSym DurationMult = new("fn:duration:mult", 2);
    public static readonly FunctionSym DurationHours = new("fn:duration:hours", 1);
    public static readonly FunctionSym DurationMinutes = new("fn:duration:minutes", 1);
    public static readonly FunctionSym DurationSeconds = new("fn:duration:seconds", 1);
    public static readonly FunctionSym DurationNanos = new("fn:duration:nanos", 1);
    public static readonly FunctionSym DurationFromNanos = new("fn:duration:from_nanos", 1);
    public static readonly FunctionSym DurationFromHours = new("fn:duration:from_hours", 1);
    public static readonly FunctionSym DurationFromMinutes = new("fn:duration:from_minutes", 1);
    public static readonly FunctionSym DurationFromSeconds = new("fn:duration:from_seconds", 1);
    public static readonly FunctionSym DurationParse = new("fn:duration:parse", 1);

    // Type constructors.
    public static readonly FunctionSym PairType = new("fn:Pair", 2);
    public static readonly FunctionSym TupleType = new("fn:Tuple", -1);
    public static readonly FunctionSym OptionType = new("fn:Option", 1);
    public static readonly FunctionSym ListType = new("fn:List", 1);
    public static readonly FunctionSym MapType = new("fn:Map", 2);
    public static readonly FunctionSym StructType = new("fn:Struct", -1);
    public static readonly FunctionSym UnionType = new("fn:Union", -1);
    public static readonly FunctionSym TaggedUnionType = new("fn:TaggedUnion", -1);
    public static readonly FunctionSym Optional = new("fn:opt", -1);

    public static readonly PredicateSym Package = new("Package", 0);
    public static readonly PredicateSym Use = new("Use", 0);

    /// <summary>Type constructor function symbols, keyed by symbol.</summary>
    public static readonly IReadOnlyDictionary<string, FunctionSym> TypeConstructors =
        new Dictionary<string, FunctionSym>
        {
            [UnionType.Symbol] = UnionType,
            [SingletonType.Symbol] = SingletonType,
            [ListType.Symbol] = ListType,
            [OptionType.Symbol] = OptionType,
            [PairType.Symbol] = PairType,
            [TupleType.Symbol] = TupleType,
            [MapType.Symbol] = MapType,
            [StructType.Symbol] = StructType,
            [TaggedUnionType.Symbol] = TaggedUnionType,
            [FunType.Symbol] = FunType,
            [RelType.Symbol] = RelType,
        };

    /// <summary>A type without members.</summary>
    public static readonly ApplyFn EmptyType = new(UnionType, Array.Empty<BaseTerm>());

    /// <summary>Maps each builtin predicate to its argument range list.</summary>
    public static readonly IReadOnlyDictionary<PredicateSym, BaseTerm> BuiltinRelations =
        new Dictionary<PredicateSym, BaseTerm>
        {
            [MatchPrefix] = TypeExprs.NewRelType(Constant.NameBound, Constant.NameBound),
            [StartsWith] = TypeExprs.NewRelType(Constant.StringBound, Constant.StringBound),
            [EndsWith] = TypeExprs.NewRelType(Constant.StringBound, Constant.StringBound),
            [Contains] = TypeExprs.NewRelType(Constant.StringBound, Constant.StringBound),
            [Filter] = TypeExprs.NewRelType(TypeExprs.BoolType()),
            [Lt] = TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound),
            [Le] = TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound),
            [Gt] = TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound),
            [Ge] = TypeExprs.NewRelType(Constant.NumberBound, Constant.NumberBound),
            [TimeLt] = TypeExprs.NewRelType(Constant.TimeBound, Constant.TimeBound),
            [TimeLe] = TypeExprs.NewRelType(Constant.TimeBound, Constant.TimeBound),
            [TimeGt] = TypeExprs.NewRelType(Constant.TimeBound, Constant.TimeBound),
            [TimeGe] = TypeExprs.NewRelType(Constant.TimeBound, Constant.TimeBound),
            [DurationLt] = TypeExprs.NewRelType(Constant.DurationBound, Constant.DurationBound),
            [DurationLe] = TypeExprs.NewRelType(Constant.DurationBound, Constant.DurationBound),
            [DurationGt] = TypeExprs.NewRelType(Constant.DurationBound, Constant.DurationBound),
            [DurationGe] = TypeExprs.NewRelType(Constant.DurationBound, Constant.DurationBound),
            [FloatLt] = TypeExprs.NewRelType(Constant.Float64Bound, Constant.Float64Bound),
            [FloatLe] = TypeExprs.NewRelType(Constant.Float64Bound, Constant.Float64Bound),
            [FloatGt] = TypeExprs.NewRelType(Constant.Float64Bound, Constant.Float64Bound),
            [FloatGe] = TypeExprs.NewRelType(Constant.Float64Bound, Constant.Float64Bound),
            [MatchNil] = TypeExprs.NewRelType(TypeExprs.NewListType(new Variable("X"))),
            [MatchCons] = TypeExprs.NewRelType(
                TypeExprs.NewListType(new Variable("X")), new Variable("X"), TypeExprs.NewListType(new Variable("X"))),
            [MatchPair] = TypeExprs.NewRelType(
                TypeExprs.NewPairType(new Variable("X"), new Variable("Y")), new Variable("X"), new Variable("Y")),
            [MatchEntry] = TypeExprs.NewRelType(
                TypeExprs.NewMapType(Constant.AnyBound, Constant.AnyBound), Constant.AnyBound),
            [MatchField] = TypeExprs.NewRelType(Constant.AnyBound, Constant.NameBound, Constant.AnyBound),
            [ListMember] = TypeExprs.NewRelType(new Variable("X"), TypeExprs.NewListType(new Variable("X"))),
            [IntervalBefore] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalAfter] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalMeets] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalOverlaps] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalDuring] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalContains] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalStarts] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalFinishes] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
            [IntervalEquals] = TypeExprs.NewRelType(TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound), TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
        };

    /// <summary>Status value used to signal a type mismatch inside callbacks.</summary>
    internal sealed class TypeMismatchException : Exception { }

    /// <summary>A type expression together with a type-variable context.</summary>
    public sealed class TypeHandle
    {
        private readonly BaseTerm _expr;
        private readonly IReadOnlyDictionary<Variable, BaseTerm>? _ctx;

        public TypeHandle(BaseTerm expr, IReadOnlyDictionary<Variable, BaseTerm>? ctx)
        {
            _expr = expr;
            _ctx = ctx;
        }

        public override string ToString() => _expr.ToString() ?? string.Empty;

        /// <summary>True if the constant has the type represented by this handle.</summary>
        public bool HasType(Constant c)
        {
            if (_expr is Constant baseType)
            {
                return HasBaseType(baseType, c);
            }
            if (_expr is not ApplyFn tpe)
            {
                return false;
            }
            FunctionSym fn = tpe.Function;
            if (fn.Equals(PairType))
            {
                if (c.Type != ConstantType.PairShape)
                {
                    return false;
                }
                (Constant fst, Constant snd) = c.PairValue();
                return new TypeHandle(tpe.Args[0], _ctx).HasType(fst) &&
                       new TypeHandle(tpe.Args[1], _ctx).HasType(snd);
            }
            if (fn.Equals(ListType))
            {
                var elementType = new TypeHandle(tpe.Args[0], _ctx);
                if (c.Type != ConstantType.ListShape)
                {
                    return false;
                }
                return c.ListValues().All(elementType.HasType);
            }
            if (fn.Equals(TupleType))
            {
                return new TypeHandle(TypeExprs.ExpandTupleType(tpe.Args), _ctx).HasType(c);
            }
            if (fn.Equals(MapType))
            {
                if (c.IsMapNil)
                {
                    return true;
                }
                var keyTpe = new TypeHandle(tpe.Args[0], _ctx);
                var valTpe = new TypeHandle(tpe.Args[1], _ctx);
                if (c.Type != ConstantType.MapShape)
                {
                    return false;
                }
                return c.MapValues().All(kv => keyTpe.HasType(kv.Key) && valTpe.HasType(kv.Value));
            }
            if (fn.Equals(StructType))
            {
                if (c.IsStructNil)
                {
                    return tpe.Args.Count == 0;
                }
                var fieldTpeMap = new Dictionary<Constant, TypeHandle>();
                IReadOnlyList<BaseTerm> requiredArgs = TypeExprs.StructTypeRequiredArgs(tpe);
                for (int i = 0; i < requiredArgs.Count; i++)
                {
                    var key = (Constant)requiredArgs[i];
                    i++;
                    fieldTpeMap[key] = new TypeHandle(requiredArgs[i], _ctx);
                }
                IReadOnlyList<BaseTerm> optArgs = TypeExprs.StructTypeOptionalArgs(tpe);
                foreach (BaseTerm optArg in optArgs)
                {
                    var f = (ApplyFn)optArg;
                    fieldTpeMap[(Constant)f.Args[0]] = new TypeHandle(f.Args[1], _ctx);
                }
                if (c.Type != ConstantType.StructShape)
                {
                    return false;
                }
                var seen = new HashSet<Constant>();
                foreach (KeyValuePair<Constant, Constant> field in c.StructValues())
                {
                    if (!fieldTpeMap.TryGetValue(field.Key, out TypeHandle? fieldTpe))
                    {
                        return false;
                    }
                    seen.Add(field.Key);
                    if (!fieldTpe.HasType(field.Value))
                    {
                        return false;
                    }
                }
                return fieldTpeMap.Count == seen.Count;
            }
            if (fn.Equals(UnionType))
            {
                foreach (BaseTerm arg in tpe.Args)
                {
                    if (new TypeHandle(arg, _ctx).HasType(c))
                    {
                        return true;
                    }
                }
                return false;
            }
            if (fn.Equals(SingletonType))
            {
                BaseTerm d = tpe.Args[0];
                return c.Equals(d);
            }
            if (fn.Equals(TaggedUnionType))
            {
                if (!TypeExprs.TryExpandTaggedUnionType(tpe, out ApplyFn? expanded, out _))
                {
                    return false;
                }
                return new TypeHandle(expanded!, _ctx).HasType(c);
            }
            return false;
        }
    }

    private static bool HasBaseType(Constant typeExpr, Constant c)
    {
        if (typeExpr.Equals(Constant.AnyBound))
        {
            return true;
        }
        if (typeExpr.Equals(Constant.Float64Bound))
        {
            return c.Type == ConstantType.Float64Type;
        }
        if (typeExpr.Equals(Constant.NameBound))
        {
            return c.Type == ConstantType.NameType;
        }
        if (typeExpr.Equals(Constant.NumberBound))
        {
            return c.Type == ConstantType.NumberType;
        }
        if (typeExpr.Equals(Constant.StringBound))
        {
            return c.Type == ConstantType.StringType;
        }
        if (typeExpr.Equals(Constant.TimeBound))
        {
            return c.Type == ConstantType.TimeType;
        }
        if (typeExpr.Equals(Constant.DurationBound))
        {
            return c.Type == ConstantType.DurationType;
        }
        return typeExpr.Type == ConstantType.NameType &&
               c.Type == ConstantType.NameType &&
               c.Symbol.StartsWith(typeExpr.Symbol + "/", StringComparison.Ordinal);
    }

    /// <summary>Constructs a handle for a bound expression that may contain type variables.</summary>
    public static TypeHandle NewBoundHandle(BaseTerm expr)
    {
        var typeVars = new HashSet<Variable>();
        AstTerms.AddVars(expr, typeVars);
        var ctx = new Dictionary<Variable, BaseTerm>();
        foreach (Variable v in typeVars)
        {
            // TODO: infer upper and lower type bounds instead of using a wildcard.
            ctx[v] = new Variable("_");
        }
        return NewTypeHandle(ctx, expr);
    }

    /// <summary>Constructs a handle for a monotype.</summary>
    public static TypeHandle NewSetHandle(BaseTerm expr) => NewTypeHandle(null, expr);

    public static TypeHandle NewTypeHandle(IReadOnlyDictionary<Variable, BaseTerm>? ctx, BaseTerm expr)
    {
        WellformedType(ctx, expr);
        return new TypeHandle(expr, ctx);
    }

    /// <summary>Throws if expr is not a valid bound expression.</summary>
    public static void WellformedBound(BaseTerm expr)
    {
        var typeVars = new HashSet<Variable>();
        AstTerms.AddVars(expr, typeVars);
        var ctx = new Dictionary<Variable, BaseTerm>();
        foreach (Variable v in typeVars)
        {
            ctx[v] = new Variable("_");
        }
        WellformedType(ctx, expr);
    }

    /// <summary>Throws if expr is not a well-formed type-in-context.</summary>
    public static void WellformedType(IReadOnlyDictionary<Variable, BaseTerm>? ctx, BaseTerm expr)
    {
        switch (expr)
        {
            case Constant c:
                if (TypeExprs.IsBaseTypeExpression(c) || c.Type == ConstantType.NameType)
                {
                    return;
                }
                throw new MangleException($"not a base type expression: {c}");
            case Variable v:
                if (ctx is null || !ctx.ContainsKey(v))
                {
                    throw new MangleException($"unexpected type variable: {v} context: {ctx}");
                }
                return;
            case ApplyFn apply:
            {
                if (!TypeConstructors.TryGetValue(apply.Function.Symbol, out FunctionSym fn))
                {
                    throw new MangleException($"not a structured type expression: {apply}");
                }
                IReadOnlyList<BaseTerm> args = apply.Args;
                if (fn.Equals(FunType))
                {
                    CheckFunTypeExpression(ctx, apply);
                    return;
                }
                if (fn.Arity != -1 && args.Count != fn.Arity)
                {
                    throw new MangleException($"expected {fn.Arity} arguments in type expression {apply}");
                }
                if (fn.Equals(UnionType) && args.Count <= 0)
                {
                    throw new MangleException($"union type must not be empty {apply}");
                }
                if (fn.Equals(TupleType) && args.Count <= 2)
                {
                    throw new MangleException($"tuple type must have more than 2 args {apply}");
                }
                if (fn.Equals(StructType))
                {
                    IReadOnlyList<BaseTerm> requiredArgs = TypeExprs.StructTypeRequiredArgs(apply);
                    if (requiredArgs.Count % 2 != 0)
                    {
                        throw new MangleException($"struct type must have even number of required arguments {apply}");
                    }
                    for (int i = 0; i < requiredArgs.Count; i++)
                    {
                        BaseTerm key = requiredArgs[i];
                        if (key is not Constant kc || kc.Type != ConstantType.NameType)
                        {
                            throw new MangleException($"in a struct type expression, odd arguments must be name constants, argument {i} ({key}) is not {apply}");
                        }
                        i++;
                        WellformedType(ctx, requiredArgs[i]);
                    }
                    return;
                }
                if (fn.Equals(TaggedUnionType))
                {
                    CheckTaggedUnionTypeExpression(ctx, apply);
                    return;
                }
                foreach (BaseTerm arg in args)
                {
                    WellformedType(ctx, arg);
                }
                return;
            }
            default:
                throw new MangleException($"CheckTypeExpression: unexpected case {expr} ({expr.GetType()})");
        }
    }

    /// <summary>Checks a function type expression.</summary>
    public static void CheckFunTypeExpression(IReadOnlyDictionary<Variable, BaseTerm>? ctx, ApplyFn expr)
    {
        if (expr.Args.Count == 0)
        {
            throw new MangleException($"expected at least 1 argument in function type expression {expr}");
        }
        BaseTerm codomain = expr.Args[0];
        IReadOnlyList<BaseTerm> argTpes = expr.Args.Skip(1).ToList();
        var vars = new HashSet<Variable>();
        foreach (BaseTerm arg in argTpes)
        {
            AstTerms.AddVars(arg, vars);
        }
        var codomainVars = new HashSet<Variable>();
        AstTerms.AddVars(codomain, codomainVars);
        foreach (Variable v in codomainVars)
        {
            if (!vars.Contains(v))
            {
                throw new MangleException($"type variable {v} not in domain vars [{string.Join(", ", vars)}]");
            }
        }

        var ctxMap = new Dictionary<Variable, BaseTerm>();
        foreach (Variable v in vars)
        {
            ctxMap[v] = Constant.AnyBound;
        }
        foreach (BaseTerm argTpe in argTpes)
        {
            WellformedType(ctxMap, argTpe);
        }
        WellformedType(ctxMap, codomain);
    }

    /// <summary>Checks fn:TaggedUnion(tag_field, tag1, struct_type1, ...).</summary>
    public static void CheckTaggedUnionTypeExpression(IReadOnlyDictionary<Variable, BaseTerm>? ctx, ApplyFn expr)
    {
        IReadOnlyList<BaseTerm> args = expr.Args;
        if (args.Count < 3 || args.Count % 2 != 1)
        {
            throw new MangleException($"tagged union type must have odd number of args >= 3 (tag_field, tag1, type1, ...), got {args.Count} in {expr}");
        }
        if (args[0] is not Constant tagField || tagField.Type != ConstantType.NameType)
        {
            throw new MangleException($"tagged union tag field must be a name constant, got {args[0]} in {expr}");
        }
        var seenTags = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Count; i += 2)
        {
            if (args[i] is not Constant tag || tag.Type != ConstantType.NameType)
            {
                throw new MangleException($"tagged union variant tag must be a name constant, got {args[i]} in {expr}");
            }
            if (!seenTags.Add(tag.Symbol))
            {
                throw new MangleException($"duplicate variant tag {tag} in {expr}");
            }
            BaseTerm variantType = args[i + 1];
            if (!TypeExprs.IsStructTypeExpression(variantType))
            {
                throw new MangleException($"tagged union variant type must be a struct type, got {variantType} in {expr}");
            }
            try
            {
                WellformedType(ctx, variantType);
            }
            catch (MangleException e)
            {
                throw new MangleException($"in tagged union variant {tag}: {e.Message}", e);
            }
            // The tag field must not appear in the variant struct.
            IReadOnlyList<BaseTerm> requiredArgs = TypeExprs.StructTypeRequiredArgs(variantType);
            for (int j = 0; j < requiredArgs.Count; j += 2)
            {
                if (requiredArgs[j] is Constant key && key.Symbol == tagField.Symbol)
                {
                    throw new MangleException($"variant {tag} must not contain tag field {tagField} in {expr}");
                }
            }
            IReadOnlyList<BaseTerm> optArgs = TypeExprs.StructTypeOptionalArgs(variantType);
            foreach (BaseTerm optArg in optArgs)
            {
                if (optArg is ApplyFn f && f.Args[0] is Constant key && key.Symbol == tagField.Symbol)
                {
                    throw new MangleException($"variant {tag} must not contain tag field {tagField} in {expr}");
                }
            }
        }
    }

    /// <summary>True if left &lt;: right for set expressions.</summary>
    public static bool SetConforms(IReadOnlyDictionary<Variable, BaseTerm>? typeCtx, BaseTerm left, BaseTerm right)
    {
        if (left.Equals(right) || right.Equals(Constant.AnyBound) || left.Equals(Constant.BotBound))
        {
            return true;
        }
        if (left is ApplyFn leftTuple && leftTuple.Function.Symbol == RelType.Symbol &&
            right is ApplyFn rightTuple && rightTuple.Function.Symbol == RelType.Symbol)
        {
            if (leftTuple.Args.Count != rightTuple.Args.Count)
            {
                return false;
            }
            for (int i = 0; i < leftTuple.Args.Count; i++)
            {
                if (!SetConforms(typeCtx, leftTuple.Args[i], rightTuple.Args[i]))
                {
                    return false;
                }
            }
            return true;
        }

        ApplyFn? leftApply = left as ApplyFn;
        ApplyFn? rightApply = right as ApplyFn;
        // Expand tagged unions to union-of-structs before checking conformance.
        if (leftApply is not null && leftApply.Function.Symbol == TaggedUnionType.Symbol)
        {
            if (!TypeExprs.TryExpandTaggedUnionType(leftApply, out ApplyFn? expanded, out _))
            {
                return false;
            }
            return SetConforms(typeCtx, expanded!, right);
        }
        if (rightApply is not null && rightApply.Function.Symbol == TaggedUnionType.Symbol)
        {
            if (!TypeExprs.TryExpandTaggedUnionForBounds(rightApply, out ApplyFn? expanded, out _))
            {
                return false;
            }
            return SetConforms(typeCtx, left, expanded!);
        }
        if (leftApply is not null && leftApply.Function.Symbol == UnionType.Symbol)
        {
            foreach (BaseTerm leftItem in leftApply.Args)
            {
                if (!SetConforms(typeCtx, leftItem, right))
                {
                    return false;
                }
            }
            return true;
        }
        if (rightApply is not null && rightApply.Function.Symbol == UnionType.Symbol)
        {
            foreach (BaseTerm rightItem in rightApply.Args)
            {
                if (SetConforms(typeCtx, left, rightItem))
                {
                    return true;
                }
            }
        }

        return TypeConforms(typeCtx, left, right);
    }

    /// <summary>True if ctx |- left &lt;: right. Left/right cannot be RelType or UnionType.</summary>
    public static bool TypeConforms(IReadOnlyDictionary<Variable, BaseTerm>? ctx, BaseTerm left, BaseTerm right)
    {
        if (left.Equals(right) || right.Equals(Constant.AnyBound) || left.Equals(Constant.BotBound))
        {
            return true;
        }
        if (left is Constant leftConst && right is Constant rightConst)
        {
            if (leftConst.Symbol.StartsWith(rightConst.Symbol, StringComparison.Ordinal))
            {
                return true;
            }
            return leftConst.Type == ConstantType.NameType && rightConst.Equals(Constant.NameBound);
        }
        // fn:Singleton(c) <: T if c is a member of T.
        if (left is ApplyFn leftSingleton && leftSingleton.Function.Symbol == SingletonType.Symbol &&
            leftSingleton.Args[0] is Constant singletonConst)
        {
            return new TypeHandle(right, ctx).HasType(singletonConst);
        }
        if (left is Variable leftVar)
        {
            if (ctx is null || !ctx.TryGetValue(leftVar, out BaseTerm? bound))
            {
                return true; // Unknown type variable: conservatively assume conformance.
            }
            return TypeConforms(ctx, bound, right);
        }
        if (right is Variable rightVar)
        {
            if (ctx is null || !ctx.TryGetValue(rightVar, out BaseTerm? bound))
            {
                return true;
            }
            return TypeConforms(ctx, left, bound);
        }

        ApplyFn? leftApply = left as ApplyFn;
        ApplyFn? rightApply = right as ApplyFn;
        if (leftApply is not null && rightApply is not null &&
            leftApply.Function.Symbol == FunType.Symbol &&
            rightApply.Function.Symbol == FunType.Symbol)
        {
            // Covariant in codomain, contravariant in domain.
            if (!TypeConforms(ctx, leftApply.Args[0], rightApply.Args[0]))
            {
                return false;
            }
            IReadOnlyList<BaseTerm> leftDomain = leftApply.Args.Skip(1).ToList();
            IReadOnlyList<BaseTerm> rightDomain = rightApply.Args.Skip(1).ToList();
            if (leftDomain.Count != rightDomain.Count)
            {
                return false;
            }
            for (int i = 0; i < leftDomain.Count; i++)
            {
                if (!TypeConforms(ctx, rightDomain[i], leftDomain[i]))
                {
                    return false;
                }
            }
            return true;
        }

        if (leftApply is not null && rightApply is not null)
        {
            if (leftApply.Function.Symbol == ListType.Symbol && rightApply.Function.Symbol == ListType.Symbol)
            {
                return TypeConforms(ctx, leftApply.Args[0], rightApply.Args[0]);
            }
            if (leftApply.Function.Symbol == MapType.Symbol && rightApply.Function.Symbol == MapType.Symbol)
            {
                return TypeConforms(ctx, rightApply.Args[0], leftApply.Args[0]) &&
                       TypeConforms(ctx, leftApply.Args[1], rightApply.Args[1]);
            }
            if (leftApply.Function.Symbol == StructType.Symbol && rightApply.Function.Symbol == StructType.Symbol)
            {
                return StructTypeConforms(ctx, leftApply, rightApply);
            }
            if (leftApply.Function.Symbol == PairType.Symbol && rightApply.Function.Symbol == PairType.Symbol)
            {
                return TypeConforms(ctx, leftApply.Args[0], rightApply.Args[0]) &&
                       TypeConforms(ctx, leftApply.Args[1], rightApply.Args[1]);
            }
            if (leftApply.Function.Symbol == TupleType.Symbol && rightApply.Function.Symbol == TupleType.Symbol)
            {
                if (leftApply.Args.Count != rightApply.Args.Count)
                {
                    return false;
                }
                for (int i = 0; i < leftApply.Args.Count; i++)
                {
                    if (!TypeConforms(ctx, leftApply.Args[i], rightApply.Args[i]))
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        return false;
    }

    private static bool StructTypeConforms(IReadOnlyDictionary<Variable, BaseTerm>? ctx, BaseTerm left, BaseTerm right)
    {
        IReadOnlyList<BaseTerm> leftRequired = TypeExprs.StructTypeRequiredArgs(left);
        IReadOnlyList<BaseTerm> rightRequired = TypeExprs.StructTypeRequiredArgs(right);
        if (leftRequired.Count < rightRequired.Count)
        {
            return false;
        }
        var leftMap = new Dictionary<string, BaseTerm>(StringComparer.Ordinal);
        for (int i = 0; i < leftRequired.Count; i++)
        {
            var leftKey = (Constant)leftRequired[i];
            i++;
            leftMap[leftKey.Symbol] = leftRequired[i];
        }

        for (int j = 0; j < rightRequired.Count; j++)
        {
            var rightKey = (Constant)rightRequired[j];
            j++;
            BaseTerm rightTpe = rightRequired[j];
            if (!leftMap.TryGetValue(rightKey.Symbol, out BaseTerm? leftTpe) ||
                !TypeConforms(ctx, leftTpe, rightTpe))
            {
                return false;
            }
        }

        IReadOnlyList<BaseTerm> leftOpt = TypeExprs.StructTypeOptionalArgs(left);
        IReadOnlyList<BaseTerm> rightOpt = TypeExprs.StructTypeOptionalArgs(right);
        var leftOptMap = new Dictionary<string, BaseTerm>(StringComparer.Ordinal);
        foreach (BaseTerm opt in leftOpt)
        {
            if (opt is not ApplyFn optApply)
            {
                return false;
            }
            leftOptMap[((Constant)optApply.Args[0]).Symbol] = optApply.Args[1];
        }
        foreach (BaseTerm opt in rightOpt)
        {
            if (opt is not ApplyFn optApply)
            {
                return false;
            }
            string key = ((Constant)optApply.Args[0]).Symbol;
            BaseTerm rightTpe = optApply.Args[1];
            if (leftMap.TryGetValue(key, out BaseTerm? leftTpe))
            {
                if (!TypeConforms(ctx, leftTpe, rightTpe))
                {
                    return false;
                }
            }
            else if (leftOptMap.TryGetValue(key, out BaseTerm? optLeft) &&
                     !TypeConforms(ctx, optLeft, rightTpe))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Returns an upper bound of set expressions.</summary>
    public static BaseTerm UpperBound(IReadOnlyDictionary<Variable, BaseTerm>? typeCtx, IReadOnlyList<BaseTerm> typeExprs)
    {
        var worklist = new List<BaseTerm>();
        foreach (BaseTerm typeExpr in typeExprs)
        {
            if (Constant.AnyBound.Equals(typeExpr))
            {
                return Constant.AnyBound;
            }
            if (typeExpr is ApplyFn union && union.Function.Equals(UnionType))
            {
                worklist.AddRange(union.Args);
                continue;
            }
            worklist.Add(typeExpr);
        }
        if (worklist.Count == 0)
        {
            return EmptyType;
        }
        var reduced = new List<BaseTerm> { worklist[0] };
        worklist.RemoveAt(0);
        foreach (BaseTerm typeExpr in worklist)
        {
            bool skip = false;
            for (int i = 0; i < reduced.Count; i++)
            {
                if (SetConforms(typeCtx, typeExpr, reduced[i]))
                {
                    skip = true;
                    break;
                }
                if (SetConforms(typeCtx, reduced[i], typeExpr))
                {
                    reduced[i] = typeExpr;
                    skip = true;
                    break;
                }
            }
            if (!skip)
            {
                reduced.Add(typeExpr);
            }
        }
        if (reduced.Count == 1)
        {
            return reduced[0];
        }
        reduced.Sort((a, b) => a.Hash().CompareTo(b.Hash()));
        return new ApplyFn(UnionType, reduced);
    }

    private static BaseTerm IntersectType(IReadOnlyDictionary<Variable, BaseTerm>? typeCtx, BaseTerm a, BaseTerm b)
    {
        if (a.Equals(b))
        {
            return a;
        }
        if (a.Equals(Constant.AnyBound))
        {
            return b;
        }
        if (b.Equals(Constant.AnyBound))
        {
            return a;
        }
        if (a is Variable typeVarA)
        {
            if (typeCtx is null || !typeCtx.TryGetValue(typeVarA, out BaseTerm? boundA))
            {
                return EmptyType;
            }
            return IntersectType(typeCtx, boundA, b);
        }
        if (b is Variable typeVarB)
        {
            if (typeCtx is null || !typeCtx.TryGetValue(typeVarB, out BaseTerm? boundB))
            {
                return EmptyType;
            }
            return IntersectType(typeCtx, a, boundB);
        }
        if (SetConforms(typeCtx, a, b))
        {
            return a;
        }
        if (SetConforms(typeCtx, b, a))
        {
            return b;
        }
        if (a is ApplyFn aUnion && aUnion.Function.Equals(UnionType))
        {
            var res = new List<BaseTerm>();
            foreach (BaseTerm elem in aUnion.Args)
            {
                BaseTerm u = IntersectType(typeCtx, elem, b);
                if (!u.Equals(EmptyType))
                {
                    res.Add(u);
                }
            }
            return UpperBound(typeCtx, res);
        }
        if (b is ApplyFn bUnion && bUnion.Function.Equals(UnionType))
        {
            var res = new List<BaseTerm>();
            foreach (BaseTerm elem in bUnion.Args)
            {
                if (SetConforms(typeCtx, a, elem))
                {
                    res.Add(a);
                }
                else if (SetConforms(typeCtx, elem, a))
                {
                    res.Add(elem);
                }
            }
            return UpperBound(typeCtx, res);
        }
        return EmptyType;
    }

    /// <summary>Returns a lower bound of set expressions.</summary>
    public static BaseTerm LowerBound(IReadOnlyDictionary<Variable, BaseTerm>? typeCtx, IReadOnlyList<BaseTerm> typeExprs)
    {
        BaseTerm typeExpr = Constant.AnyBound;
        foreach (BaseTerm t in typeExprs)
        {
            typeExpr = IntersectType(typeCtx, typeExpr, t);
            if (typeExpr.Equals(EmptyType))
            {
                return EmptyType;
            }
        }
        return typeExpr;
    }

    /// <summary>Applies a given base type to a list.</summary>
    public static ApplyFn CreateListType(Constant bound) =>
        new(ListType, [bound]);
}
