using Mangle.Ast;

namespace Mangle.Factstore;

/// <summary>A fact with a validity interval.</summary>
public readonly record struct TemporalFact(Atom Atom, Interval Interval)
{
    public override string ToString() => Atom + Interval.ToString();

    public string DisplayString() => Atom.DisplayString() + Interval;
}

/// <summary>Read access to temporal facts.</summary>
public interface IReadOnlyTemporalFactStore
{
    /// <summary>Facts valid at a specific point in time.</summary>
    IEnumerable<TemporalFact> GetFactsAt(Atom query, DateTimeOffset time);

    /// <summary>Facts whose validity overlaps the given interval.</summary>
    IEnumerable<TemporalFact> GetFactsDuring(Atom query, Interval interval);

    /// <summary>All facts matching the query; a null query returns everything.</summary>
    IEnumerable<TemporalFact> GetAllFacts(Atom? query);

    /// <summary>True if the atom is valid at the given time.</summary>
    bool ContainsAt(Atom atom, DateTimeOffset time);

    IReadOnlyList<PredicateSym> ListPredicates();

    int EstimateFactCount();
}

/// <summary>Read-write access to temporal facts.</summary>
public interface ITemporalFactStore : IReadOnlyTemporalFactStore
{
    /// <summary>Adds a fact; returns false when the (atom, interval) pair is a duplicate.</summary>
    bool Add(Atom atom, Interval interval);

    /// <summary>Adds a fact valid for all time.</summary>
    bool AddEternal(Atom atom);

    /// <summary>Merges adjacent or overlapping intervals for the same fact.</summary>
    void Coalesce(PredicateSym predicate);

    /// <summary>Merges another store.</summary>
    void Merge(IReadOnlyTemporalFactStore other);
}

/// <summary>An in-memory temporal fact store backed by interval trees.</summary>
public sealed class TemporalStore : ITemporalFactStore
{
    public const int DefaultMaxIntervalsPerAtom = 1000;

    private readonly Dictionary<PredicateSym, Dictionary<ulong, IntervalTree>> _facts = [];
    private readonly Dictionary<ulong, Atom> _atoms = [];
    private int _count;
    private readonly int _maxIntervalsPerAtom;

    public TemporalStore(int maxIntervalsPerAtom = DefaultMaxIntervalsPerAtom)
    {
        _maxIntervalsPerAtom = maxIntervalsPerAtom;
    }

    public static TemporalStore New(int maxIntervalsPerAtom = DefaultMaxIntervalsPerAtom) => new(maxIntervalsPerAtom);

    public bool Add(Atom atom, Interval interval)
    {
        if (interval.Start.Type == TemporalBoundType.TimestampBound &&
            interval.End.Type == TemporalBoundType.TimestampBound &&
            interval.Start.Timestamp > interval.End.Timestamp)
        {
            throw new MangleException($"invalid temporal interval: start {interval.Start} > end {interval.End}");
        }

        ulong hash = atom.Hash();
        _atoms[hash] = atom;
        if (!_facts.TryGetValue(atom.Predicate, out Dictionary<ulong, IntervalTree>? predMap))
        {
            predMap = [];
            _facts[atom.Predicate] = predMap;
        }
        if (!predMap.TryGetValue(hash, out IntervalTree? tree))
        {
            tree = IntervalTree.New();
            predMap[hash] = tree;
        }
        if (_maxIntervalsPerAtom > 0 && tree.Size >= _maxIntervalsPerAtom)
        {
            throw new MangleException($"interval limit exceeded: maximum {_maxIntervalsPerAtom} intervals per atom");
        }
        if (!tree.Insert(interval))
        {
            return false;
        }
        _count++;
        return true;
    }

    public bool AddEternal(Atom atom) => Add(atom, Interval.Eternal());

    public IEnumerable<TemporalFact> GetFactsAt(Atom query, DateTimeOffset time)
    {
        if (!_facts.TryGetValue(query.Predicate, out Dictionary<ulong, IntervalTree>? predMap))
        {
            yield break;
        }
        long timestamp = NanoTime(time);
        foreach ((ulong hash, IntervalTree tree) in predMap)
        {
            Atom atom = _atoms[hash];
            if (!FactStoreExtensions.Matches(query.Args, atom.Args))
            {
                continue;
            }
            foreach (Interval interval in tree.QueryPoint(timestamp))
            {
                yield return new TemporalFact(atom, interval);
            }
        }
    }

    public IEnumerable<TemporalFact> GetFactsDuring(Atom query, Interval interval)
    {
        if (!_facts.TryGetValue(query.Predicate, out Dictionary<ulong, IntervalTree>? predMap))
        {
            yield break;
        }
        long start = IntervalTree.GetStartTime(interval);
        long end = IntervalTree.GetEndTime(interval);
        foreach ((ulong hash, IntervalTree tree) in predMap)
        {
            Atom atom = _atoms[hash];
            if (!FactStoreExtensions.Matches(query.Args, atom.Args))
            {
                continue;
            }
            foreach (Interval factInterval in tree.QueryRange(start, end))
            {
                yield return new TemporalFact(atom, factInterval);
            }
        }
    }

    public IEnumerable<TemporalFact> GetAllFacts(Atom? query)
    {
        if (query is null || query.Predicate.Symbol.Length == 0)
        {
            foreach (Dictionary<ulong, IntervalTree> predMap in _facts.Values)
            {
                foreach ((ulong hash, IntervalTree tree) in predMap)
                {
                    Atom atom = _atoms[hash];
                    foreach (Interval interval in tree.All())
                    {
                        yield return new TemporalFact(atom, interval);
                    }
                }
            }
            yield break;
        }

        if (!_facts.TryGetValue(query.Predicate, out Dictionary<ulong, IntervalTree>? queryPredMap))
        {
            yield break;
        }
        foreach ((ulong hash, IntervalTree tree) in queryPredMap)
        {
            Atom atom = _atoms[hash];
            if (!FactStoreExtensions.Matches(query.Args, atom.Args))
            {
                continue;
            }
            foreach (Interval interval in tree.All())
            {
                yield return new TemporalFact(atom, interval);
            }
        }
    }

    public bool ContainsAt(Atom atom, DateTimeOffset time)
    {
        if (!_facts.TryGetValue(atom.Predicate, out Dictionary<ulong, IntervalTree>? predMap) ||
            !predMap.TryGetValue(atom.Hash(), out IntervalTree? tree))
        {
            return false;
        }
        return tree.QueryPoint(NanoTime(time)).Any();
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => _facts.Keys.ToList();

    public int EstimateFactCount() => _count;

    public void Coalesce(PredicateSym predicate)
    {
        if (!_facts.TryGetValue(predicate, out Dictionary<ulong, IntervalTree>? predMap))
        {
            return;
        }
        foreach (IntervalTree tree in predMap.Values)
        {
            if (tree.Size <= 1)
            {
                continue;
            }
            List<Interval> intervals = tree.All().ToList();
            List<Interval> coalesced = CoalesceIntervals(intervals);
            _count -= intervals.Count - coalesced.Count;
            tree.Rebuild(coalesced);
        }
    }

    /// <summary>Merges overlapping or adjacent intervals with concrete timestamps.</summary>
    public static List<Interval> CoalesceIntervals(IReadOnlyList<Interval> intervals)
    {
        if (intervals.Count <= 1)
        {
            return intervals.ToList();
        }
        var concrete = new List<Interval>();
        var other = new List<Interval>();
        foreach (Interval i in intervals)
        {
            if (i.Start.Type == TemporalBoundType.TimestampBound && i.End.Type == TemporalBoundType.TimestampBound)
            {
                concrete.Add(i);
            }
            else
            {
                other.Add(i);
            }
        }
        if (concrete.Count <= 1)
        {
            return [.. concrete, .. other];
        }

        concrete.Sort((a, b) => a.Start.Timestamp.CompareTo(b.Start.Timestamp));
        var result = new List<Interval> { concrete[0] };
        for (int i = 1; i < concrete.Count; i++)
        {
            Interval last = result[^1];
            Interval curr = concrete[i];
            if (last.End.Timestamp >= curr.Start.Timestamp - 1)
            {
                if (curr.End.Timestamp > last.End.Timestamp)
                {
                    result[^1] = new Interval(last.Start, curr.End);
                }
            }
            else
            {
                result.Add(curr);
            }
        }
        result.AddRange(other);
        return result;
    }

    public void Merge(IReadOnlyTemporalFactStore other)
    {
        foreach (PredicateSym pred in other.ListPredicates())
        {
            foreach (TemporalFact fact in other.GetAllFacts(Atom.NewQuery(pred)))
            {
                Add(fact.Atom, fact.Interval);
            }
        }
    }

    public static long NanoTime(DateTimeOffset time) =>
        (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
}

/// <summary>Exposes a temporal store as a regular fact store (losing intervals).</summary>
public sealed class TemporalFactStoreAdapter : IFactStore
{
    private readonly ITemporalFactStore _temporal;
    private readonly DateTimeOffset? _queryAt;

    public TemporalFactStoreAdapter(ITemporalFactStore temporal, DateTimeOffset? queryAt = null)
    {
        _temporal = temporal;
        _queryAt = queryAt;
    }

    public static TemporalFactStoreAdapter New(ITemporalFactStore temporal) => new(temporal);

    public static TemporalFactStoreAdapter NewAt(ITemporalFactStore temporal, DateTimeOffset time) => new(temporal, time);

    public bool Add(Atom atom) => _temporal.AddEternal(atom);

    public bool Contains(Atom atom)
    {
        if (_queryAt is { } t)
        {
            return _temporal.ContainsAt(atom, t);
        }
        return _temporal.GetAllFacts(atom).Any(tf => tf.Atom.Equals(atom));
    }

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        var seen = new HashSet<ulong>();
        IEnumerable<TemporalFact> facts = _queryAt is { } t
            ? _temporal.GetFactsAt(query, t)
            : _temporal.GetAllFacts(query);
        foreach (TemporalFact tf in facts)
        {
            if (seen.Add(tf.Atom.Hash()))
            {
                yield return tf.Atom;
            }
        }
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => _temporal.ListPredicates();

    public int EstimateFactCount() => _temporal.EstimateFactCount();

    public void Merge(IReadOnlyFactStore other)
    {
        foreach (Atom fact in other.GetAllFacts())
        {
            Add(fact);
        }
    }
}

/// <summary>Reads from a base temporal store and an output temporal store.</summary>
public sealed class TeeingTemporalStore : ITemporalFactStore
{
    private readonly ITemporalFactStore _base;
    public ITemporalFactStore Out { get; }

    public TeeingTemporalStore(ITemporalFactStore baseStore, ITemporalFactStore output)
    {
        _base = baseStore;
        Out = output;
    }

    public static TeeingTemporalStore New(ITemporalFactStore baseStore) =>
        new(baseStore, new TemporalStore());

    public IEnumerable<TemporalFact> GetFactsAt(Atom query, DateTimeOffset time) =>
        _base.GetFactsAt(query, time).Concat(Out.GetFactsAt(query, time));

    public IEnumerable<TemporalFact> GetFactsDuring(Atom query, Interval interval) =>
        _base.GetFactsDuring(query, interval).Concat(Out.GetFactsDuring(query, interval));

    public IEnumerable<TemporalFact> GetAllFacts(Atom? query) =>
        _base.GetAllFacts(query).Concat(Out.GetAllFacts(query));

    public bool ContainsAt(Atom atom, DateTimeOffset time) =>
        _base.ContainsAt(atom, time) || Out.ContainsAt(atom, time);

    public IReadOnlyList<PredicateSym> ListPredicates() =>
        _base.ListPredicates().Concat(Out.ListPredicates()).Distinct().ToList();

    public int EstimateFactCount() => _base.EstimateFactCount() + Out.EstimateFactCount();

    public bool Add(Atom atom, Interval interval) => Out.Add(atom, interval);

    public bool AddEternal(Atom atom) => Out.AddEternal(atom);

    public void Coalesce(PredicateSym predicate) => Out.Coalesce(predicate);

    public void Merge(IReadOnlyTemporalFactStore other) => Out.Merge(other);
}
