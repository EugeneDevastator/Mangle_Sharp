using System.Text.RegularExpressions;
using Mangle.Ast;
using Mangle.Functional;
using Mangle.Symbols;
using Mangle.UnionFind;

namespace Mangle.Builtin;

/// <summary>The result of evaluating a built-in predicate.</summary>
public sealed record DecideResult(bool Ok, IReadOnlyList<MangleUnionFind> Substs)
{
    public static readonly DecideResult False = new(false, []);
    public static DecideResult True(MangleUnionFind? subst) =>
        new(true, subst is null ? [] : [subst]);
}

/// <summary>Built-in predicates, functions, and their evaluation.</summary>
public static class Builtin
{
    private static readonly Variable VarX = new("X");
    private static readonly Variable VarY = new("Y");
    private static readonly ApplyFn ListOfX = TypeExprs.NewListType(VarX);
    private static readonly ApplyFn ListOfNum = TypeExprs.NewListType(Constant.NumberBound);
    private static readonly ApplyFn ListOfDurations = TypeExprs.NewListType(Constant.DurationBound);
    private static readonly ApplyFn ListOfTimes = TypeExprs.NewListType(Constant.TimeBound);
    private static readonly ApplyFn ListOfFloats = TypeExprs.NewListType(Constant.Float64Bound);
    private static readonly ApplyFn MapOfXY = TypeExprs.NewMapType(VarX, VarY);
    private static readonly ApplyFn EmptyType = TypeExprs.NewUnionType();

    /// <summary>All built-in predicates and their modes.</summary>
    public static readonly IReadOnlyDictionary<PredicateSym, Mode> Predicates =
        new Dictionary<PredicateSym, Mode>
        {
            [Symbols.Symbols.MatchPrefix] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.StartsWith] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.EndsWith] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.Contains] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.StringMatches] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.Filter] = new([ArgMode.Input]),
            [Symbols.Symbols.Lt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.Le] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.Gt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.Ge] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.TimeLt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.TimeLe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.TimeGt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.TimeGe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.DurationLt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.DurationLe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.DurationGt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.DurationGe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.FloatLt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.FloatLe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.FloatGt] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.FloatGe] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.ListMember] = new([ArgMode.InputOutput, ArgMode.Input]),
            [Symbols.Symbols.WithinDistance] = new([ArgMode.Input, ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.MatchPair] = new([ArgMode.Input, ArgMode.Output, ArgMode.Output]),
            [Symbols.Symbols.MatchCons] = new([ArgMode.Input, ArgMode.Output, ArgMode.Output]),
            [Symbols.Symbols.MatchNil] = new([ArgMode.Input]),
            [Symbols.Symbols.MatchField] = new([ArgMode.Input, ArgMode.Input, ArgMode.Output]),
            [Symbols.Symbols.MatchEntry] = new([ArgMode.Input, ArgMode.Input, ArgMode.Output]),
            [Symbols.Symbols.IntervalBefore] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalAfter] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalMeets] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalOverlaps] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalDuring] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalContains] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalStarts] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalFinishes] = new([ArgMode.Input, ArgMode.Input]),
            [Symbols.Symbols.IntervalEquals] = new([ArgMode.Input, ArgMode.Input]),
        };

    /// <summary>All built-in functions and their types.</summary>
    public static readonly Dictionary<FunctionSym, BaseTerm> Functions = new()
    {
        [Symbols.Symbols.Div] = EmptyType,
        [Symbols.Symbols.FloatDiv] = EmptyType,
        [Symbols.Symbols.FloatMult] = EmptyType,
        [Symbols.Symbols.FloatPlus] = EmptyType,
        [Symbols.Symbols.Mod] = TypeExprs.NewFunType(Constant.NumberBound, Constant.NumberBound, Constant.NumberBound),
        [Symbols.Symbols.Mult] = EmptyType,
        [Symbols.Symbols.Plus] = EmptyType,
        [Symbols.Symbols.Minus] = EmptyType,
        [Symbols.Symbols.Sqrt] = TypeExprs.NewFunType(Constant.Float64Bound, Constant.Float64Bound),
        [Symbols.Symbols.GroupBy] = EmptyType,
        [Symbols.Symbols.ListGet] = TypeExprs.NewFunType(TypeExprs.NewOptionType(VarX), ListOfX, Constant.NumberBound),
        [Symbols.Symbols.ListContains] = TypeExprs.NewFunType(TypeExprs.BoolType(), ListOfX, VarX),
        [Symbols.Symbols.Append] = TypeExprs.NewFunType(ListOfX, ListOfX, VarX),
        [Symbols.Symbols.Cons] = TypeExprs.NewFunType(ListOfX, VarX, ListOfX),
        [Symbols.Symbols.Len] = TypeExprs.NewFunType(Constant.NumberBound, ListOfX),
        [Symbols.Symbols.Pair] = TypeExprs.NewFunType(TypeExprs.NewPairType(VarX, VarY), VarX, VarY),
        [Symbols.Symbols.Some] = TypeExprs.NewFunType(TypeExprs.NewOptionType(VarX), VarX),
        [Symbols.Symbols.StringConcatenate] = TypeExprs.NewFunType(Constant.StringBound, Constant.AnyBound),
        [Symbols.Symbols.StringReplace] = TypeExprs.NewFunType(Constant.StringBound, Constant.StringBound),
        [Symbols.Symbols.StructGet] = TypeExprs.NewFunType(Constant.AnyBound, Constant.AnyBound, Constant.NameBound),
        [Symbols.Symbols.NumberToString] = TypeExprs.NewFunType(Constant.StringBound, Constant.NumberBound),
        [Symbols.Symbols.Float64ToString] = TypeExprs.NewFunType(Constant.StringBound, Constant.Float64Bound),
        [Symbols.Symbols.NameToString] = TypeExprs.NewFunType(Constant.StringBound, Constant.NameBound),
        [Symbols.Symbols.NameRoot] = TypeExprs.NewFunType(Constant.NameBound, Constant.NameBound),
        [Symbols.Symbols.NameTip] = TypeExprs.NewFunType(Constant.NameBound, Constant.NameBound),
        [Symbols.Symbols.NameList] = TypeExprs.NewFunType(TypeExprs.NewListType(Constant.NameBound), Constant.NameBound),
        [Symbols.Symbols.List] = TypeExprs.NewFunType(TypeExprs.NewListType(VarX), VarX),
        [Symbols.Symbols.Map] = EmptyType,
        [Symbols.Symbols.Tuple] = EmptyType,
        [Symbols.Symbols.Struct] = EmptyType,
        [Symbols.Symbols.TimeNow] = TypeExprs.NewFunType(Constant.TimeBound),
        [Symbols.Symbols.TimeAdd] = TypeExprs.NewFunType(Constant.TimeBound, Constant.TimeBound, Constant.DurationBound),
        [Symbols.Symbols.TimeSub] = TypeExprs.NewFunType(Constant.DurationBound, Constant.TimeBound, Constant.TimeBound),
        [Symbols.Symbols.TimeFormat] = TypeExprs.NewFunType(Constant.StringBound, Constant.TimeBound, Constant.NameBound),
        [Symbols.Symbols.TimeFormatCivil] = TypeExprs.NewFunType(Constant.StringBound, Constant.TimeBound, Constant.StringBound, Constant.NameBound),
        [Symbols.Symbols.TimeParseRFC3339] = TypeExprs.NewFunType(Constant.TimeBound, Constant.StringBound),
        [Symbols.Symbols.TimeParseCivil] = TypeExprs.NewFunType(Constant.TimeBound, Constant.StringBound, Constant.StringBound),
        [Symbols.Symbols.TimeYear] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeMonth] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeDay] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeHour] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeMinute] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeSecond] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeFromUnixNanos] = TypeExprs.NewFunType(Constant.TimeBound, Constant.NumberBound),
        [Symbols.Symbols.TimeToUnixNanos] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound),
        [Symbols.Symbols.TimeTrunc] = TypeExprs.NewFunType(Constant.TimeBound, Constant.TimeBound, Constant.NameBound),
        [Symbols.Symbols.TimeTruncCivil] = TypeExprs.NewFunType(Constant.TimeBound, Constant.TimeBound, Constant.StringBound, Constant.NameBound),
        [Symbols.Symbols.TimeAddCivil] = TypeExprs.NewFunType(Constant.TimeBound, Constant.TimeBound, Constant.StringBound, Constant.NumberBound, Constant.NameBound),
        [Symbols.Symbols.TimeWeekdayCivil] = TypeExprs.NewFunType(Constant.NumberBound, Constant.TimeBound, Constant.StringBound),
        [Symbols.Symbols.DurationAdd] = TypeExprs.NewFunType(Constant.DurationBound, Constant.DurationBound, Constant.DurationBound),
        [Symbols.Symbols.DurationMult] = TypeExprs.NewFunType(Constant.DurationBound, Constant.DurationBound, Constant.NumberBound),
        [Symbols.Symbols.DurationHours] = TypeExprs.NewFunType(Constant.Float64Bound, Constant.DurationBound),
        [Symbols.Symbols.DurationMinutes] = TypeExprs.NewFunType(Constant.Float64Bound, Constant.DurationBound),
        [Symbols.Symbols.DurationSeconds] = TypeExprs.NewFunType(Constant.Float64Bound, Constant.DurationBound),
        [Symbols.Symbols.DurationNanos] = TypeExprs.NewFunType(Constant.NumberBound, Constant.DurationBound),
        [Symbols.Symbols.DurationFromNanos] = TypeExprs.NewFunType(Constant.DurationBound, Constant.NumberBound),
        [Symbols.Symbols.DurationFromHours] = TypeExprs.NewFunType(Constant.DurationBound, Constant.Float64Bound),
        [Symbols.Symbols.DurationFromMinutes] = TypeExprs.NewFunType(Constant.DurationBound, Constant.Float64Bound),
        [Symbols.Symbols.DurationFromSeconds] = TypeExprs.NewFunType(Constant.DurationBound, Constant.Float64Bound),
        [Symbols.Symbols.DurationParse] = TypeExprs.NewFunType(Constant.DurationBound, Constant.StringBound),
        [Symbols.Symbols.IntervalStart] = TypeExprs.NewFunType(Constant.TimeBound, TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
        [Symbols.Symbols.IntervalEnd] = TypeExprs.NewFunType(Constant.TimeBound, TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
        [Symbols.Symbols.IntervalDuration] = TypeExprs.NewFunType(Constant.DurationBound, TypeExprs.NewPairType(Constant.TimeBound, Constant.TimeBound)),
    };

    /// <summary>Built-in reducer functions and their types.</summary>
    public static readonly IReadOnlyDictionary<FunctionSym, BaseTerm> ReducerFunctions =
        new Dictionary<FunctionSym, BaseTerm>
        {
            [Symbols.Symbols.Collect] = TypeExprs.NewFunType(ListOfX, ListOfX),
            [Symbols.Symbols.CollectDistinct] = TypeExprs.NewFunType(ListOfX, ListOfX),
            [Symbols.Symbols.CollectToMap] = TypeExprs.NewFunType(MapOfXY, VarX, VarY),
            [Symbols.Symbols.PickAny] = TypeExprs.NewFunType(VarX, ListOfX),
            [Symbols.Symbols.Max] = TypeExprs.NewFunType(Constant.NumberBound, ListOfNum),
            [Symbols.Symbols.Min] = TypeExprs.NewFunType(Constant.NumberBound, ListOfNum),
            [Symbols.Symbols.Sum] = TypeExprs.NewFunType(Constant.NumberBound, ListOfNum),
            [Symbols.Symbols.FloatMax] = TypeExprs.NewFunType(Constant.Float64Bound, ListOfFloats),
            [Symbols.Symbols.FloatMin] = TypeExprs.NewFunType(Constant.Float64Bound, ListOfFloats),
            [Symbols.Symbols.FloatSum] = TypeExprs.NewFunType(Constant.Float64Bound, ListOfFloats),
            [Symbols.Symbols.DurationMax] = TypeExprs.NewFunType(Constant.DurationBound, ListOfDurations),
            [Symbols.Symbols.DurationMin] = TypeExprs.NewFunType(Constant.DurationBound, ListOfDurations),
            [Symbols.Symbols.DurationSum] = TypeExprs.NewFunType(Constant.DurationBound, ListOfDurations),
            [Symbols.Symbols.TimeMax] = TypeExprs.NewFunType(Constant.TimeBound, ListOfTimes),
            [Symbols.Symbols.TimeMin] = TypeExprs.NewFunType(Constant.TimeBound, ListOfTimes),
            [Symbols.Symbols.Count] = TypeExprs.NewFunType(Constant.NumberBound, ListOfX),
            [Symbols.Symbols.Avg] = TypeExprs.NewFunType(Constant.Float64Bound, ListOfFloats),
        };

    static Builtin()
    {
        foreach ((FunctionSym fn, BaseTerm tpe) in ReducerFunctions)
        {
            Functions[fn] = tpe;
        }
    }

    public static BaseTerm? GetBuiltinFunctionType(FunctionSym sym)
    {
        if (Functions.TryGetValue(sym, out BaseTerm? tpe))
        {
            return tpe;
        }
        if (Functions.TryGetValue(new FunctionSym(sym.Symbol, -1), out tpe))
        {
            return tpe;
        }
        return null;
    }

    public static bool IsBuiltinFunction(FunctionSym sym) => GetBuiltinFunctionType(sym) is not null;

    public static bool IsReducerFunction(FunctionSym sym) =>
        ReducerFunctions.ContainsKey(sym) || ReducerFunctions.ContainsKey(new FunctionSym(sym.Symbol, -1));

    /// <summary>Evaluates a built-in predicate. The atom must contain no apply-expressions.</summary>
    public static DecideResult Decide(Atom atom, MangleUnionFind? subst)
    {
        if (IsTemporalPredicate(atom.Predicate))
        {
            return DecideTemporalPredicate(atom, subst);
        }

        string symbol = atom.Predicate.Symbol;
        switch (symbol)
        {
            case ":string:starts_with":
            case ":string:ends_with":
            case ":string:contains":
            case ":string:matches":
            case ":match_prefix":
            case ":match_pair":
            case ":match_cons":
            case ":match_entry":
            case ":match_field":
            case ":match_nil":
            {
                (bool ok, MangleUnionFind? nsubst) = Match(atom, subst ?? MangleUnionFind.New());
                return ok ? DecideResult.True(nsubst) : DecideResult.False;
            }
            case ":filter":
            {
                if (atom.Args.Count != 1)
                {
                    throw new MangleException($"wrong number of arguments for built-in predicate 'filter': {atom.Args[0]}");
                }
                BaseTerm evaluatedArg = Eval.EvalExpr(atom.Args[0], subst);
                return evaluatedArg is Constant c && c.Equals(Constant.TrueConstant)
                    ? DecideResult.True(subst)
                    : DecideResult.False;
            }
            case ":lt":
            {
                RequireArgs(atom, 2, "'<'");
                long[] nums = GetNumberValues(atom.Args);
                return nums[0] < nums[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":le":
            {
                RequireArgs(atom, 2, "'<='");
                long[] nums = GetNumberValues(atom.Args);
                return nums[0] <= nums[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":gt":
            {
                RequireArgs(atom, 2, "'>'");
                long[] nums = GetNumberValues(atom.Args);
                return nums[0] > nums[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":ge":
            {
                RequireArgs(atom, 2, "'>='");
                long[] nums = GetNumberValues(atom.Args);
                return nums[0] >= nums[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":time:lt":
            {
                RequireArgs(atom, 2, "':time:lt'");
                long[] times = GetTimeValues(atom.Args);
                return times[0] < times[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":time:le":
            {
                RequireArgs(atom, 2, "':time:le'");
                long[] times = GetTimeValues(atom.Args);
                return times[0] <= times[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":time:gt":
            {
                RequireArgs(atom, 2, "':time:gt'");
                long[] times = GetTimeValues(atom.Args);
                return times[0] > times[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":time:ge":
            {
                RequireArgs(atom, 2, "':time:ge'");
                long[] times = GetTimeValues(atom.Args);
                return times[0] >= times[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":duration:lt":
            {
                RequireArgs(atom, 2, "':duration:lt'");
                long[] durations = GetDurationValues(atom.Args);
                return durations[0] < durations[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":duration:le":
            {
                RequireArgs(atom, 2, "':duration:le'");
                long[] durations = GetDurationValues(atom.Args);
                return durations[0] <= durations[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":duration:gt":
            {
                RequireArgs(atom, 2, "':duration:gt'");
                long[] durations = GetDurationValues(atom.Args);
                return durations[0] > durations[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":duration:ge":
            {
                RequireArgs(atom, 2, "':duration:ge'");
                long[] durations = GetDurationValues(atom.Args);
                return durations[0] >= durations[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":float:lt":
            {
                RequireArgs(atom, 2, "':float:lt'");
                double[] floats = GetFloatValues(atom.Args);
                return floats[0] < floats[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":float:le":
            {
                RequireArgs(atom, 2, "':float:le'");
                double[] floats = GetFloatValues(atom.Args);
                return floats[0] <= floats[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":float:gt":
            {
                RequireArgs(atom, 2, "':float:gt'");
                double[] floats = GetFloatValues(atom.Args);
                return floats[0] > floats[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":float:ge":
            {
                RequireArgs(atom, 2, "':float:ge'");
                double[] floats = GetFloatValues(atom.Args);
                return floats[0] >= floats[1] ? DecideResult.True(subst) : DecideResult.False;
            }
            case ":list:member":
            {
                BaseTerm evaluatedArg = Eval.EvalExpr(atom.Args[1], subst);
                if (evaluatedArg is not Constant c)
                {
                    throw new MangleException($"not a constant: {evaluatedArg}");
                }
                BaseTerm evaluatedMember = atom.Args[0];
                if (evaluatedMember is Variable memberVar && subst is not null)
                {
                    evaluatedMember = subst.Get(memberVar) ?? memberVar;
                }
                if (evaluatedMember is not Variable freeMember)
                {
                    Constant res = Eval.EvalApplyFn(
                        new ApplyFn(Symbols.Symbols.ListContains, [evaluatedArg, evaluatedMember]), null);
                    return res.Equals(Constant.TrueConstant) ? DecideResult.True(subst) : DecideResult.False;
                }
                if (c.Type != ConstantType.ListShape)
                {
                    return DecideResult.False;
                }
                List<Constant> values = c.ListValues().ToList();
                if (values.Count == 0)
                {
                    return DecideResult.False;
                }
                var nsubsts = new List<MangleUnionFind>();
                foreach (Constant elem in values)
                {
                    nsubsts.Add(MangleUnionFind.UnifyTermsExtend(
                        [freeMember], [elem], subst ?? MangleUnionFind.New()));
                }
                return new DecideResult(true, nsubsts);
            }
            case ":within_distance":
            {
                RequireArgs(atom, 3, "'within_distance'");
                long[] nums = GetNumberValues(atom.Args);
                return Abs(nums[0] - nums[1]) < nums[2] ? DecideResult.True(subst) : DecideResult.False;
            }
            default:
                throw new MangleException($"not a builtin predicate: {atom.Predicate.Symbol}");
        }
    }

    private static void RequireArgs(Atom atom, int count, string name)
    {
        if (atom.Args.Count != count)
        {
            throw new MangleException($"wrong number of arguments for built-in predicate {name}: {atom.Args.Count}");
        }
    }

    private static (bool Ok, MangleUnionFind? Subst) Match(Atom pattern, MangleUnionFind subst)
    {
        BaseTerm evaluatedArg = Eval.EvalExpr(pattern.Args[0], subst);
        if (evaluatedArg is not Constant scrutinee)
        {
            throw new MangleException($"not a constant: {evaluatedArg}");
        }

        switch (pattern.Predicate.Symbol)
        {
            case ":match_prefix":
            {
                if (pattern.Args.Count != 2)
                {
                    throw new MangleException($"wrong number of arguments for built-in predicate ':match_prefix': {pattern.Args.Count}");
                }
                if (pattern.Args[1] is not Constant pat || pat.Type != ConstantType.NameType)
                {
                    throw new MangleException($"2nd arguments must be name constant for ':match_prefix': {pattern}");
                }
                if (scrutinee.Type != ConstantType.NameType)
                {
                    return (false, null);
                }
                return (scrutinee.Symbol.StartsWith(pat.Symbol, StringComparison.Ordinal) &&
                        scrutinee.Symbol.Length > pat.Symbol.Length, subst);
            }
            case ":string:starts_with":
            {
                RequirePatternArgs(pattern, 2, "':string:starts_with'");
                Constant pat = RequireStringPattern(pattern);
                return scrutinee.Type != ConstantType.StringType
                    ? (false, null)
                    : (scrutinee.Symbol.StartsWith(pat.Symbol, StringComparison.Ordinal), subst);
            }
            case ":string:ends_with":
            {
                RequirePatternArgs(pattern, 2, "':string:ends_with'");
                Constant pat = RequireStringPattern(pattern);
                return scrutinee.Type != ConstantType.StringType
                    ? (false, null)
                    : (scrutinee.Symbol.EndsWith(pat.Symbol, StringComparison.Ordinal), subst);
            }
            case ":string:contains":
            {
                RequirePatternArgs(pattern, 2, "':string:contains'");
                Constant pat = RequireStringPattern(pattern);
                return scrutinee.Type != ConstantType.StringType
                    ? (false, null)
                    : (scrutinee.Symbol.Contains(pat.Symbol, StringComparison.Ordinal), subst);
            }
            case ":string:matches":
            {
                RequirePatternArgs(pattern, 2, "':string:matches'");
                Constant pat = RequireStringPattern(pattern);
                Regex re;
                try
                {
                    re = CompiledPattern(pat.Symbol);
                }
                catch (Exception e)
                {
                    throw new MangleException($"':string:matches' pattern \"{pat.Symbol}\" does not compile: {e.Message}", e);
                }
                return scrutinee.Type != ConstantType.StringType
                    ? (false, null)
                    : (re.IsMatch(scrutinee.Symbol), subst);
            }
            case ":match_pair":
            {
                if (pattern.Args.Count != 3)
                {
                    throw new MangleException($"wrong number of arguments for built-in predicate ':match_pair': {pattern.Args.Count}");
                }
                if (pattern.Args[1] is not Variable leftVar || pattern.Args[2] is not Variable rightVar)
                {
                    throw new MangleException($"2nd and 3rd arguments must be variables for ':match_pair': {pattern}");
                }
                if (scrutinee.Type != ConstantType.PairShape)
                {
                    return (false, null);
                }
                (Constant fst, Constant snd) = scrutinee.PairValue();
                return (true, MangleUnionFind.UnifyTermsExtend([leftVar, rightVar], [fst, snd], subst));
            }
            case ":match_cons":
            {
                if (pattern.Args.Count != 3)
                {
                    throw new MangleException($"wrong number of arguments for built-in predicate ':match_cons': {pattern.Args.Count}");
                }
                if (pattern.Args[1] is not Variable leftVar || pattern.Args[2] is not Variable rightVar)
                {
                    throw new MangleException($"2nd and 3rd arguments must be variables for ':match_cons': {pattern}");
                }
                if (scrutinee.Type != ConstantType.ListShape || scrutinee.IsListNil)
                {
                    return (false, null);
                }
                (Constant hd, Constant tail) = scrutinee.ConsValue();
                return (true, MangleUnionFind.UnifyTermsExtend([leftVar, rightVar], [hd, tail], subst));
            }
            case ":match_nil":
                if (pattern.Args.Count != 1)
                {
                    throw new MangleException($"wrong number of arguments for built-in predicate ':match_nil': {pattern.Args.Count}");
                }
                return scrutinee.IsListNil ? (true, subst) : (false, null);
            case ":match_entry":
            {
                if (scrutinee.Type != ConstantType.MapShape || scrutinee.IsMapNil)
                {
                    return (false, null);
                }
                if (pattern.Args[1] is not Constant patternKey)
                {
                    throw new MangleException($"bad pattern {pattern}");
                }
                foreach (KeyValuePair<Constant, Constant> kv in scrutinee.MapValues())
                {
                    if (kv.Key.Equals(patternKey))
                    {
                        try
                        {
                            return (true, MangleUnionFind.UnifyTermsExtend([pattern.Args[2]], [kv.Value], subst));
                        }
                        catch (MangleException)
                        {
                            return (false, null);
                        }
                    }
                }
                return (false, null);
            }
            case ":match_field":
            {
                if (scrutinee.Type != ConstantType.StructShape || scrutinee.IsStructNil)
                {
                    return (false, null);
                }
                if (pattern.Args[1] is not Constant patternKey)
                {
                    throw new MangleException($"bad pattern {pattern}");
                }
                foreach (KeyValuePair<Constant, Constant> kv in scrutinee.StructValues())
                {
                    if (kv.Key.Equals(patternKey))
                    {
                        try
                        {
                            return (true, MangleUnionFind.UnifyTermsExtend([pattern.Args[2]], [kv.Value], subst));
                        }
                        catch (MangleException)
                        {
                            return (false, null);
                        }
                    }
                }
                return (false, null);
            }
            default:
                throw new MangleException($"unexpected case: {pattern.Predicate.Symbol}");
        }
    }

    private static void RequirePatternArgs(Atom pattern, int count, string name)
    {
        if (pattern.Args.Count != count)
        {
            throw new MangleException($"wrong number of arguments for built-in predicate {name}: {pattern.Args.Count}");
        }
    }

    private static Constant RequireStringPattern(Atom pattern)
    {
        if (pattern.Args[1] is not Constant pat || pat.Type != ConstantType.StringType)
        {
            throw new MangleException($"2nd arguments must be string constant for '{pattern.Predicate.Symbol}': {pattern}");
        }
        return pat;
    }

    private static long GetNumberValue(BaseTerm b)
    {
        if (b is not Constant c)
        {
            throw new MangleException($"not a value {b}");
        }
        if (c.Type != ConstantType.NumberType)
        {
            throw new MangleException($"value {c} ({c.Type}) is not a number");
        }
        return c.NumValue;
    }

    private static long[] GetNumberValues(IReadOnlyList<BaseTerm> terms) => terms.Select(GetNumberValue).ToArray();

    private static double GetFloatValue(BaseTerm b)
    {
        if (b is not Constant c)
        {
            throw new MangleException($"not a value {b}");
        }
        if (c.Type != ConstantType.Float64Type)
        {
            throw new MangleException($"value {c} ({c.Type}) is not a number");
        }
        return c.Float64Value();
    }

    private static double[] GetFloatValues(IReadOnlyList<BaseTerm> terms) => terms.Select(GetFloatValue).ToArray();

    private static long GetTimeValue(BaseTerm b)
    {
        if (b is not Constant c)
        {
            throw new MangleException($"not a value {b}");
        }
        if (c.Type != ConstantType.TimeType)
        {
            throw new MangleException($"value {c} ({c.Type}) is not a time");
        }
        return c.NumValue;
    }

    private static long[] GetTimeValues(IReadOnlyList<BaseTerm> terms) => terms.Select(GetTimeValue).ToArray();

    private static long GetDurationValue(BaseTerm b)
    {
        if (b is not Constant c)
        {
            throw new MangleException($"not a value {b}");
        }
        if (c.Type != ConstantType.DurationType)
        {
            throw new MangleException($"value {c} ({c.Type}) is not a duration");
        }
        return c.NumValue;
    }

    private static long[] GetDurationValues(IReadOnlyList<BaseTerm> terms) => terms.Select(GetDurationValue).ToArray();

    private static long Abs(long x)
    {
        if (x == long.MinValue)
        {
            return long.MaxValue;
        }
        return x < 0 ? -x : x;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> RegexCache = new();

    private static Regex CompiledPattern(string pat) => RegexCache.GetOrAdd(pat, p =>
    {
        try
        {
            return new Regex(p, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
        }
        catch (NotSupportedException)
        {
            return new Regex(p, RegexOptions.CultureInvariant);
        }
    });

    // Temporal interval predicates.

    public static DecideResult DecideTemporalPredicate(Atom atom, MangleUnionFind? subst)
    {
        if (atom.Args.Count != 2)
        {
            throw new MangleException($"temporal predicate {atom.Predicate.Symbol} requires 2 arguments, got {atom.Args.Count}");
        }
        Interval interval1 = GetIntervalValue(atom.Args[0]);
        Interval interval2 = GetIntervalValue(atom.Args[1]);
        bool result = atom.Predicate.Symbol switch
        {
            ":interval:before" => IntervalBefore(interval1, interval2),
            ":interval:after" => IntervalBefore(interval2, interval1),
            ":interval:meets" => IntervalMeets(interval1, interval2),
            ":interval:overlaps" => interval1.Overlaps(interval2),
            ":interval:during" => IntervalDuring(interval1, interval2),
            ":interval:contains" => IntervalDuring(interval2, interval1),
            ":interval:starts" => IntervalStarts(interval1, interval2),
            ":interval:finishes" => IntervalFinishes(interval1, interval2),
            ":interval:equals" => interval1.Equals(interval2),
            _ => throw new MangleException($"unknown temporal predicate: {atom.Predicate.Symbol}"),
        };
        return result ? DecideResult.True(subst) : DecideResult.False;
    }

    private static Interval GetIntervalValue(BaseTerm term)
    {
        if (term is not Constant c)
        {
            throw new MangleException($"expected constant for interval, got {term.GetType()}");
        }
        if (c.Type != ConstantType.PairShape)
        {
            throw new MangleException($"expected pair for interval, got {c.Type}");
        }
        (Constant fst, Constant snd) = c.PairValue();
        return new Interval(
            new TemporalBound(TemporalBoundType.TimestampBound, fst.NumberValue()),
            new TemporalBound(TemporalBoundType.TimestampBound, snd.NumberValue()));
    }

    private static bool IntervalBefore(Interval t1, Interval t2) =>
        t1.End.Type == TemporalBoundType.TimestampBound &&
        t2.Start.Type == TemporalBoundType.TimestampBound &&
        t1.End.Timestamp < t2.Start.Timestamp;

    private static bool IntervalMeets(Interval t1, Interval t2) =>
        t1.End.Type == TemporalBoundType.TimestampBound &&
        t2.Start.Type == TemporalBoundType.TimestampBound &&
        t1.End.Timestamp == t2.Start.Timestamp;

    private static bool IntervalDuring(Interval t1, Interval t2)
    {
        if (t1.Start.Type != TemporalBoundType.TimestampBound || t1.End.Type != TemporalBoundType.TimestampBound)
        {
            return false;
        }
        if (t2.Start.Type != TemporalBoundType.TimestampBound || t2.End.Type != TemporalBoundType.TimestampBound)
        {
            if (t2.Start.Type == TemporalBoundType.NegativeInfinityBound)
            {
                if (t2.End.Type == TemporalBoundType.PositiveInfinityBound)
                {
                    return true;
                }
                if (t2.End.Type == TemporalBoundType.TimestampBound)
                {
                    return t1.End.Timestamp <= t2.End.Timestamp;
                }
            }
            if (t2.End.Type == TemporalBoundType.PositiveInfinityBound &&
                t2.Start.Type == TemporalBoundType.TimestampBound)
            {
                return t1.Start.Timestamp >= t2.Start.Timestamp;
            }
            return false;
        }
        return t1.Start.Timestamp >= t2.Start.Timestamp && t1.End.Timestamp <= t2.End.Timestamp;
    }

    private static bool IntervalStarts(Interval t1, Interval t2)
    {
        if (t1.Start.Type == TemporalBoundType.TimestampBound && t2.Start.Type == TemporalBoundType.TimestampBound)
        {
            return t1.Start.Timestamp == t2.Start.Timestamp;
        }
        return t1.Start.Type == t2.Start.Type &&
               t1.Start.Type is TemporalBoundType.NegativeInfinityBound or TemporalBoundType.PositiveInfinityBound;
    }

    private static bool IntervalFinishes(Interval t1, Interval t2)
    {
        if (t1.End.Type == TemporalBoundType.TimestampBound && t2.End.Type == TemporalBoundType.TimestampBound)
        {
            return t1.End.Timestamp == t2.End.Timestamp;
        }
        return t1.End.Type == t2.End.Type &&
               t1.End.Type is TemporalBoundType.NegativeInfinityBound or TemporalBoundType.PositiveInfinityBound;
    }

    public static bool IsTemporalPredicate(PredicateSym pred) => pred.Symbol switch
    {
        ":interval:before" or ":interval:after" or ":interval:meets" or ":interval:overlaps" or
        ":interval:during" or ":interval:contains" or ":interval:starts" or ":interval:finishes" or
        ":interval:equals" => true,
        _ => false,
    };
}

/// <summary>Runtime type checker based on declaration bounds.</summary>
public sealed class TypeChecker
{
    private readonly IReadOnlyDictionary<PredicateSym, Decl> _decls;

    public TypeChecker(IReadOnlyDictionary<PredicateSym, Decl> decls)
    {
        _decls = DeclDesugar.CheckAndDesugar(decls);
    }

    private TypeChecker(IReadOnlyDictionary<PredicateSym, Decl> desugaredDecls, bool _)
    {
        _decls = desugaredDecls;
    }

    public static TypeChecker FromDesugared(IReadOnlyDictionary<PredicateSym, Decl> decls) => new(decls, true);

    /// <summary>Checks whether a fact is consistent with at least one bound declaration.</summary>
    public void CheckTypeBounds(Atom fact)
    {
        if (!_decls.TryGetValue(fact.Predicate, out Decl? decl))
        {
            throw new MangleException($"could not find declaration for {fact.Predicate}");
        }
        var errs = new List<string>();
        foreach (BoundDecl boundDecl in decl.Bounds)
        {
            try
            {
                CheckOneBoundDecl(fact, boundDecl);
                return;
            }
            catch (MangleException e)
            {
                errs.Add($"bound decl {boundDecl} fails with {e.Message}");
            }
        }
        throw new MangleException($"fact {fact} matches none of the bound decls: {string.Join(",", errs)}");
    }

    /// <summary>Checks whether a fact is consistent with a given type bounds tuple.</summary>
    public void CheckOneBoundDecl(Atom fact, BoundDecl boundDecl)
    {
        for (int j = 0; j < boundDecl.Bounds.Count; j++)
        {
            if (fact.Args[j] is not Constant c)
            {
                throw new MangleException($"fact {fact} could not check fact argument {fact.Args[j]}");
            }
            Symbols.Symbols.TypeHandle t = Symbols.Symbols.NewBoundHandle(boundDecl.Bounds[j]);
            if (!t.HasType(c))
            {
                throw new MangleException($"argument {c} is not an element of |{t}|");
            }
        }
    }
}
