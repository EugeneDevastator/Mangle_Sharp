using Mangle.Ast;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.UnionFind;

namespace Mangle.Engine;

/// <summary>Temporal reasoning over a temporal fact store.</summary>
public sealed class TemporalEvaluator
{
    private readonly ITemporalFactStore _temporalStore;
    private readonly DateTimeOffset _evaluationTime;

    public TemporalEvaluator(ITemporalFactStore store, DateTimeOffset evalTime)
    {
        _temporalStore = store;
        _evaluationTime = evalTime;
    }

    /// <summary>Evaluates a temporal literal (atom with an optional temporal operator).</summary>
    public List<MangleUnionFind> EvalTemporalLiteral(TemporalLiteral tl, MangleUnionFind subst)
    {
        if (tl.Literal is not Atom atom)
        {
            throw new MangleException($"temporal literal must wrap an atom, got {tl.Literal.GetType()}");
        }
        Atom evaledAtom = Mangle.Functional.Eval.EvalAtom(atom, subst);
        if (tl.Operator is not { } op)
        {
            return EvalAtomWithoutOperator(evaledAtom, tl.Interval, subst);
        }
        return op.Type switch
        {
            TemporalOperatorType.DiamondMinus => EvalDiamondMinus(evaledAtom, op.Interval, tl.Interval, subst),
            TemporalOperatorType.BoxMinus => EvalBoxMinus(evaledAtom, op.Interval, tl.Interval, subst),
            TemporalOperatorType.DiamondPlus => EvalDiamondPlus(evaledAtom, op.Interval, tl.Interval, subst),
            TemporalOperatorType.BoxPlus => EvalBoxPlus(evaledAtom, op.Interval, tl.Interval, subst),
            _ => throw new MangleException($"unknown temporal operator type: {op.Type}"),
        };
    }

    private List<MangleUnionFind> EvalAtomWithoutOperator(Atom atom, Interval? interval, MangleUnionFind subst)
    {
        Interval queryInterval = default;
        bool hasConcreteInterval = false;
        if (interval is { } requested)
        {
            try
            {
                Interval? resolved = ResolveHeadTime(requested, subst, _evaluationTime);
                if (resolved is { } r)
                {
                    queryInterval = r;
                    hasConcreteInterval = true;
                }
            }
            catch (MangleException)
            {
                // Unbound interval variable: fetch all and bind after.
            }
        }

        var solutions = new List<MangleUnionFind>();
        IEnumerable<TemporalFact> facts = hasConcreteInterval
            ? _temporalStore.GetFactsDuring(atom, queryInterval)
            : _temporalStore.GetAllFacts(atom);
        foreach (TemporalFact tf in facts)
        {
            if (!hasConcreteInterval)
            {
                if (interval is null && !tf.Interval.Contains(_evaluationTime))
                {
                    continue;
                }
            }
            else if (!IntervalContains(tf.Interval, queryInterval))
            {
                continue;
            }

            MangleUnionFind newSubst;
            try
            {
                newSubst = MangleUnionFind.UnifyTermsExtend(atom.Args, tf.Atom.Args, subst);
            }
            catch (MangleException)
            {
                continue;
            }
            if (interval is { } original)
            {
                newSubst = BindIntervalVariables(original, tf.Interval, newSubst);
            }
            solutions.Add(newSubst);
        }
        return solutions;
    }

    private List<MangleUnionFind> EvalWithOverlap(Atom atom, Interval queryInterval, Interval? interval, MangleUnionFind subst)
    {
        var solutions = new List<MangleUnionFind>();
        foreach (TemporalFact tf in _temporalStore.GetFactsDuring(atom, queryInterval))
        {
            MangleUnionFind newSubst;
            try
            {
                newSubst = MangleUnionFind.UnifyTermsExtend(atom.Args, tf.Atom.Args, subst);
            }
            catch (MangleException)
            {
                continue;
            }
            if (interval is { } original)
            {
                newSubst = BindIntervalVariables(original, tf.Interval, newSubst);
            }
            solutions.Add(newSubst);
        }
        return solutions;
    }

    private List<MangleUnionFind> EvalWithContainment(Atom atom, Interval queryInterval, Interval? interval, MangleUnionFind subst)
    {
        var solutions = new List<MangleUnionFind>();
        foreach (TemporalFact tf in _temporalStore.GetAllFacts(atom))
        {
            MangleUnionFind newSubst;
            try
            {
                newSubst = MangleUnionFind.UnifyTermsExtend(atom.Args, tf.Atom.Args, subst);
            }
            catch (MangleException)
            {
                continue;
            }
            if (IntervalContains(tf.Interval, queryInterval))
            {
                if (interval is { } original)
                {
                    newSubst = BindIntervalVariables(original, tf.Interval, newSubst);
                }
                solutions.Add(newSubst);
            }
        }
        return solutions;
    }

    private List<MangleUnionFind> EvalDiamondMinus(Atom atom, Interval opInterval, Interval? interval, MangleUnionFind subst) =>
        EvalWithOverlap(atom, ResolveOperatorInterval(opInterval), interval, subst);

    private List<MangleUnionFind> EvalBoxMinus(Atom atom, Interval opInterval, Interval? interval, MangleUnionFind subst) =>
        EvalWithContainment(atom, ResolveOperatorInterval(opInterval), interval, subst);

    private List<MangleUnionFind> EvalDiamondPlus(Atom atom, Interval opInterval, Interval? interval, MangleUnionFind subst) =>
        EvalWithOverlap(atom, ResolveFutureOperatorInterval(opInterval), interval, subst);

    private List<MangleUnionFind> EvalBoxPlus(Atom atom, Interval opInterval, Interval? interval, MangleUnionFind subst) =>
        EvalWithContainment(atom, ResolveFutureOperatorInterval(opInterval), interval, subst);

    private Interval ResolveOperatorInterval(Interval interval) =>
        Interval.New(ResolveBound(interval.End, true), ResolveBound(interval.Start, true));

    private Interval ResolveFutureOperatorInterval(Interval interval) =>
        Interval.New(ResolveBound(interval.Start, false), ResolveBound(interval.End, false));

    private TemporalBound ResolveBound(TemporalBound bound, bool isPast)
    {
        switch (bound.Type)
        {
            case TemporalBoundType.TimestampBound:
                return bound;
            case TemporalBoundType.DurationTemporalBound:
                long ticks = bound.Timestamp / 100;
                return TemporalBound.FromTimestamp(isPast ? _evaluationTime.AddTicks(-ticks) : _evaluationTime.AddTicks(ticks));
            case TemporalBoundType.VariableBound:
            case TemporalBoundType.NegativeInfinityBound:
            case TemporalBoundType.PositiveInfinityBound:
                return bound;
            case TemporalBoundType.NowBound:
                return TemporalBound.FromTimestamp(_evaluationTime);
            default:
                throw new MangleException($"unknown bound type: {bound.Type}");
        }
    }

    private static bool IntervalContains(Interval a, Interval b)
    {
        bool bStartInf = b.Start.Type == TemporalBoundType.NegativeInfinityBound;
        if (a.Start.Type != TemporalBoundType.NegativeInfinityBound && a.Start.Type == TemporalBoundType.TimestampBound)
        {
            if (!bStartInf && b.Start.Type == TemporalBoundType.TimestampBound)
            {
                if (a.Start.Timestamp > b.Start.Timestamp)
                {
                    return false;
                }
            }
            else if (bStartInf)
            {
                return false;
            }
        }
        bool bEndInf = b.End.Type == TemporalBoundType.PositiveInfinityBound;
        if (a.End.Type != TemporalBoundType.PositiveInfinityBound && a.End.Type == TemporalBoundType.TimestampBound)
        {
            if (!bEndInf && b.End.Type == TemporalBoundType.TimestampBound)
            {
                if (a.End.Timestamp < b.End.Timestamp)
                {
                    return false;
                }
            }
            else if (bEndInf)
            {
                return false;
            }
        }
        return true;
    }

    private static MangleUnionFind BindIntervalVariables(Interval queryInterval, Interval factInterval, MangleUnionFind subst)
    {
        MangleUnionFind newSubst = subst;
        if (queryInterval.Start.Type == TemporalBoundType.VariableBound)
        {
            long startNano = IntervalTree.GetStartTime(factInterval);
            try
            {
                newSubst = MangleUnionFind.UnifyTermsExtend(
                    [queryInterval.Start.Variable], [Constant.Time(startNano)], newSubst);
            }
            catch (MangleException)
            {
                // ignore failed binding
            }
        }
        if (queryInterval.End.Type == TemporalBoundType.VariableBound)
        {
            long endNano = IntervalTree.GetEndTime(factInterval);
            try
            {
                newSubst = MangleUnionFind.UnifyTermsExtend(
                    [queryInterval.End.Variable], [Constant.Time(endNano)], newSubst);
            }
            catch (MangleException)
            {
                // ignore failed binding
            }
        }
        return newSubst;
    }

    /// <summary>Resolves variables and 'now' in a head-time interval.</summary>
    public static Interval? ResolveHeadTime(Interval? headTime, MangleUnionFind subst, DateTimeOffset evalTime)
    {
        if (headTime is null)
        {
            return null;
        }
        Interval ht = headTime.Value;
        TemporalBound start = ResolveBoundWithSubst(ht.Start, subst, evalTime);
        TemporalBound end = ResolveBoundWithSubst(ht.End, subst, evalTime);
        return Interval.New(start, end);
    }

    private static TemporalBound ResolveBoundWithSubst(TemporalBound bound, MangleUnionFind subst, DateTimeOffset evalTime)
    {
        switch (bound.Type)
        {
            case TemporalBoundType.TimestampBound:
                return bound;
            case TemporalBoundType.VariableBound:
            {
                BaseTerm term = subst.Get(bound.Variable)
                    ?? throw new MangleException($"variable {bound.Variable.Symbol} not bound in substitution");
                return term switch
                {
                    Constant c when c.Type == ConstantType.NumberType =>
                        new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue),
                    Constant c when c.Type == ConstantType.TimeType =>
                        new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue),
                    Variable v => throw new MangleException($"variable {v.Symbol} not fully resolved"),
                    _ => throw new MangleException($"unexpected term type for temporal bound: {term.GetType()}"),
                };
            }
            case TemporalBoundType.NegativeInfinityBound:
            case TemporalBoundType.PositiveInfinityBound:
                return bound;
            case TemporalBoundType.NowBound:
                return TemporalBound.FromTimestamp(evalTime);
            default:
                throw new MangleException($"unknown bound type: {bound.Type}");
        }
    }

    /// <summary>Evaluates a temporal literal premise.</summary>
    public static List<MangleUnionFind> PremiseTemporalLiteral(
        TemporalLiteral tl, ITemporalFactStore store, DateTimeOffset evalTime, MangleUnionFind subst) =>
        new TemporalEvaluator(store, evalTime).EvalTemporalLiteral(tl, subst);

    /// <summary>Converts an interval to a Mangle constant (a pair of numbers).</summary>
    public static Constant IntervalToConstant(Interval interval)
    {
        long startNano = interval.Start.Type switch
        {
            TemporalBoundType.TimestampBound => interval.Start.Timestamp,
            TemporalBoundType.NegativeInfinityBound => long.MinValue,
            _ => 0,
        };
        long endNano = interval.End.Type switch
        {
            TemporalBoundType.TimestampBound => interval.End.Timestamp,
            TemporalBoundType.PositiveInfinityBound => long.MaxValue,
            _ => 0,
        };
        return Constant.Pair(Constant.Number(startNano), Constant.Number(endNano));
    }
}
