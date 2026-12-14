using System.Text;
using Mangle.Ast;

namespace Mangle.Factstore;

/// <summary>Read access to a set of facts (ground atoms).</summary>
public interface IReadOnlyFactStore
{
    /// <summary>Streams facts matching the given atom (variables act as wildcards).</summary>
    IEnumerable<Atom> GetFacts(Atom query);

    /// <summary>True if the given atom is present.</summary>
    bool Contains(Atom atom);

    /// <summary>Lists predicates available in this store.</summary>
    IReadOnlyList<PredicateSym> ListPredicates();

    /// <summary>Estimated number of facts in the store.</summary>
    int EstimateFactCount();
}

/// <summary>Read-write access to a set of facts.</summary>
public interface IFactStore : IReadOnlyFactStore
{
    /// <summary>Adds a fact, returning true if it was not present before.</summary>
    bool Add(Atom atom);

    /// <summary>Merges the contents of another store.</summary>
    void Merge(IReadOnlyFactStore other);
}

/// <summary>A fact store that supports removal.</summary>
public interface IFactStoreWithRemove : IFactStore
{
    /// <summary>Removes a fact, returning true if it was present.</summary>
    bool Remove(Atom atom);
}

/// <summary>Helpers for fact stores.</summary>
public static class FactStoreExtensions
{
    /// <summary>Streams all facts in a store.</summary>
    public static IEnumerable<Atom> GetAllFacts(this IReadOnlyFactStore store)
    {
        foreach (PredicateSym pred in store.ListPredicates())
        {
            foreach (Atom fact in store.GetFacts(Atom.NewQuery(pred)))
            {
                yield return fact;
            }
        }
    }

    /// <summary>Matches a list of patterns against a list of arguments.</summary>
    public static bool Matches(IReadOnlyList<BaseTerm> pattern, IReadOnlyList<BaseTerm> args)
    {
        for (int i = 0; i < pattern.Count; i++)
        {
            if (pattern[i] is Constant && !pattern[i].Equals(args[i]))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>Simple in-memory store: predicate → atom hash → facts.</summary>
public sealed class SimpleInMemoryStore : IFactStoreWithRemove
{
    private readonly Dictionary<PredicateSym, Dictionary<ulong, List<Atom>>> _shards = [];

    public bool Add(Atom a)
    {
        ulong key = a.Hash();
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ulong, List<Atom>>? atoms))
        {
            _shards[a.Predicate] = new Dictionary<ulong, List<Atom>> { [key] = [a] };
            return true;
        }
        if (!atoms.TryGetValue(key, out List<Atom>? bucket))
        {
            atoms[key] = [a];
            return true;
        }
        if (IndexOf(bucket, a) >= 0)
        {
            return false;
        }
        bucket.Add(a);
        return true;
    }

    public bool Remove(Atom a)
    {
        ulong key = a.Hash();
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ulong, List<Atom>>? atoms))
        {
            return false;
        }
        if (!atoms.TryGetValue(key, out List<Atom>? bucket))
        {
            return false;
        }
        int i = IndexOf(bucket, a);
        if (i < 0)
        {
            return false;
        }
        bucket.RemoveAt(i);
        if (bucket.Count == 0)
        {
            atoms.Remove(key);
        }
        if (atoms.Count == 0)
        {
            _shards.Remove(a.Predicate);
        }
        return true;
    }

    public bool Contains(Atom a) =>
        _shards.TryGetValue(a.Predicate, out Dictionary<ulong, List<Atom>>? atoms) &&
        atoms.TryGetValue(a.Hash(), out List<Atom>? bucket) &&
        IndexOf(bucket, a) >= 0;

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        if (!_shards.TryGetValue(query.Predicate, out Dictionary<ulong, List<Atom>>? atoms))
        {
            yield break;
        }
        foreach (List<Atom> bucket in atoms.Values)
        {
            foreach (Atom fact in bucket)
            {
                if (FactStoreExtensions.Matches(query.Args, fact.Args))
                {
                    yield return fact;
                }
            }
        }
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => _shards.Keys.ToList();

    public int EstimateFactCount() => _shards.Values.Sum(m => m.Values.Sum(b => b.Count));

    public void Merge(IReadOnlyFactStore other)
    {
        foreach (Atom fact in other.GetAllFacts())
        {
            Add(fact);
        }
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (Dictionary<ulong, List<Atom>> m in _shards.Values)
        {
            foreach (List<Atom> facts in m.Values)
            {
                foreach (Atom fact in facts)
                {
                    sb.Append(fact).Append(' ');
                }
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static int IndexOf(List<Atom> facts, Atom a)
    {
        for (int i = 0; i < facts.Count; i++)
        {
            if (a.Equals(facts[i]))
            {
                return i;
            }
        }
        return -1;
    }
}

/// <summary>Store indexed by the hash of the first argument and the whole atom.</summary>
public sealed class IndexedInMemoryStore : IFactStoreWithRemove
{
    private readonly Dictionary<PredicateSym, Atom> _constants = [];
    private readonly Dictionary<PredicateSym, Dictionary<ulong, Dictionary<ulong, List<Atom>>>> _shards = [];

    public bool Add(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.TryAdd(a.Predicate, a);
        }
        ulong h = a.Args[0].Hash();
        ulong key = a.Hash();
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? shard))
        {
            _shards[a.Predicate] = new Dictionary<ulong, Dictionary<ulong, List<Atom>>>
            {
                [h] = new Dictionary<ulong, List<Atom>> { [key] = [a] },
            };
            return true;
        }
        if (!shard.TryGetValue(h, out Dictionary<ulong, List<Atom>>? atoms))
        {
            shard[h] = new Dictionary<ulong, List<Atom>> { [key] = [a] };
            return true;
        }
        if (!atoms.TryGetValue(key, out List<Atom>? bucket))
        {
            atoms[key] = [a];
            return true;
        }
        if (IndexOf(bucket, a) >= 0)
        {
            return false;
        }
        bucket.Add(a);
        return true;
    }

    public bool Remove(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.Remove(a.Predicate);
        }
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? shard) ||
            !shard.TryGetValue(a.Args[0].Hash(), out Dictionary<ulong, List<Atom>>? atoms) ||
            !atoms.TryGetValue(a.Hash(), out List<Atom>? bucket))
        {
            return false;
        }
        int i = IndexOf(bucket, a);
        if (i < 0)
        {
            return false;
        }
        bucket.RemoveAt(i);
        if (bucket.Count == 0)
        {
            atoms.Remove(a.Hash());
            if (atoms.Count == 0)
            {
                shard.Remove(a.Args[0].Hash());
                if (shard.Count == 0)
                {
                    _shards.Remove(a.Predicate);
                }
            }
        }
        return true;
    }

    public bool Contains(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.ContainsKey(a.Predicate);
        }
        return _shards.TryGetValue(a.Predicate, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? shard) &&
               shard.TryGetValue(a.Args[0].Hash(), out Dictionary<ulong, List<Atom>>? atoms) &&
               atoms.TryGetValue(a.Hash(), out List<Atom>? bucket) &&
               IndexOf(bucket, a) >= 0;
    }

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        if (query.Predicate.Arity == 0)
        {
            if (_constants.TryGetValue(query.Predicate, out Atom? constant))
            {
                yield return constant;
            }
            yield break;
        }
        if (!_shards.TryGetValue(query.Predicate, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? shard))
        {
            yield break;
        }
        IEnumerable<Dictionary<ulong, List<Atom>>> candidates;
        if (query.Args[0] is Variable)
        {
            candidates = shard.Values;
        }
        else
        {
            candidates = shard.TryGetValue(query.Args[0].Hash(), out Dictionary<ulong, List<Atom>>? indexed)
                ? [indexed]
                : [];
        }
        foreach (Dictionary<ulong, List<Atom>> atoms in candidates)
        {
            foreach (List<Atom> bucket in atoms.Values)
            {
                foreach (Atom fact in bucket)
                {
                    if (FactStoreExtensions.Matches(query.Args, fact.Args))
                    {
                        yield return fact;
                    }
                }
            }
        }
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => [.. _constants.Keys, .. _shards.Keys];

    public int EstimateFactCount() => _constants.Count + _shards.Values.Sum(m => m.Values.Sum(a => a.Values.Sum(b => b.Count)));

    public void Merge(IReadOnlyFactStore other)
    {
        foreach (Atom fact in other.GetAllFacts())
        {
            Add(fact);
        }
    }

    private static int IndexOf(List<Atom> facts, Atom a)
    {
        for (int i = 0; i < facts.Count; i++)
        {
            if (a.Equals(facts[i]))
            {
                return i;
            }
        }
        return -1;
    }
}

/// <summary>
/// Store indexed on every argument position: predicate → arg index → arg hash →
/// atom hash → facts.
/// </summary>
public sealed class MultiIndexedArrayInMemoryStore : IFactStoreWithRemove
{
    private readonly Dictionary<PredicateSym, Atom> _constants = [];
    private readonly Dictionary<PredicateSym, Dictionary<ushort, Dictionary<ulong, Dictionary<ulong, List<Atom>>>>> _shards = [];
    private int _count;

    public bool Add(Atom a)
    {
        bool added = AddAtom(a);
        if (added)
        {
            _count++;
        }
        return added;
    }

    public bool Remove(Atom a)
    {
        bool removed = RemoveAtom(a);
        if (removed)
        {
            _count--;
        }
        return removed;
    }

    private bool AddAtom(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.TryAdd(a.Predicate, a);
        }
        ulong aHash = a.Hash();
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ushort, Dictionary<ulong, Dictionary<ulong, List<Atom>>>>? shard))
        {
            shard = [];
            _shards[a.Predicate] = shard;
            for (int i = 0; i < a.Predicate.Arity; i++)
            {
                ulong iHash = a.Args[i].Hash();
                shard[(ushort)i] = new Dictionary<ulong, Dictionary<ulong, List<Atom>>>
                {
                    [iHash] = new Dictionary<ulong, List<Atom>> { [aHash] = [a] },
                };
            }
            return true;
        }

        bool added = false;
        for (int i = 0; i < a.Predicate.Arity; i++)
        {
            ulong iHash = a.Args[i].Hash();
            if (!shard.TryGetValue((ushort)i, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? paramsMap))
            {
                shard[(ushort)i] = new Dictionary<ulong, Dictionary<ulong, List<Atom>>>
                {
                    [iHash] = new Dictionary<ulong, List<Atom>> { [aHash] = [a] },
                };
                added = true;
                continue;
            }
            if (!paramsMap.TryGetValue(iHash, out Dictionary<ulong, List<Atom>>? atoms))
            {
                paramsMap[iHash] = new Dictionary<ulong, List<Atom>> { [aHash] = [a] };
                added = true;
                continue;
            }
            if (!atoms.TryGetValue(aHash, out List<Atom>? bucket))
            {
                atoms[aHash] = [a];
                added = true;
                continue;
            }
            if (bucket.Any(existing => a.Equals(existing)))
            {
                continue;
            }
            bucket.Add(a);
            added = true;
        }
        return added;
    }

    private bool RemoveAtom(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.Remove(a.Predicate);
        }
        ulong aHash = a.Hash();
        if (!_shards.TryGetValue(a.Predicate, out Dictionary<ushort, Dictionary<ulong, Dictionary<ulong, List<Atom>>>>? shard))
        {
            return false;
        }
        bool removed = false;
        for (int i = 0; i < a.Predicate.Arity; i++)
        {
            ulong iHash = a.Args[i].Hash();
            if (!shard.TryGetValue((ushort)i, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? paramsMap) ||
                !paramsMap.TryGetValue(iHash, out Dictionary<ulong, List<Atom>>? atoms) ||
                !atoms.TryGetValue(aHash, out List<Atom>? bucket))
            {
                continue;
            }
            int j = bucket.FindIndex(existing => a.Equals(existing));
            if (j >= 0)
            {
                bucket.RemoveAt(j);
                if (bucket.Count == 0)
                {
                    atoms.Remove(aHash);
                }
                removed = true;
            }
        }
        return removed;
    }

    public bool Contains(Atom a)
    {
        if (a.Predicate.Arity == 0)
        {
            return _constants.ContainsKey(a.Predicate);
        }
        return _shards.TryGetValue(a.Predicate, out Dictionary<ushort, Dictionary<ulong, Dictionary<ulong, List<Atom>>>>? shard) &&
               shard.TryGetValue(0, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? paramsMap) &&
               paramsMap.TryGetValue(a.Args[0].Hash(), out Dictionary<ulong, List<Atom>>? atoms) &&
               atoms.TryGetValue(a.Hash(), out List<Atom>? bucket) &&
               bucket.Any(existing => a.Equals(existing));
    }

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        if (query.Predicate.Arity == 0)
        {
            if (_constants.TryGetValue(query.Predicate, out Atom? constant))
            {
                yield return constant;
            }
            yield break;
        }
        if (!_shards.TryGetValue(query.Predicate, out Dictionary<ushort, Dictionary<ulong, Dictionary<ulong, List<Atom>>>>? shard))
        {
            yield break;
        }
        for (int i = 0; i < query.Predicate.Arity; i++)
        {
            if (query.Args[i] is Variable)
            {
                continue;
            }
            ulong h = query.Args[i].Hash();
            if (!shard.TryGetValue((ushort)i, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? paramsMap) ||
                !paramsMap.TryGetValue(h, out Dictionary<ulong, List<Atom>>? atoms))
            {
                yield break;
            }
            foreach (List<Atom> bucket in atoms.Values)
            {
                foreach (Atom fact in bucket)
                {
                    if (FactStoreExtensions.Matches(query.Args, fact.Args))
                    {
                        yield return fact;
                    }
                }
            }
            yield break;
        }

        if (!shard.TryGetValue(0, out Dictionary<ulong, Dictionary<ulong, List<Atom>>>? firstParams))
        {
            yield break;
        }
        foreach (Dictionary<ulong, List<Atom>> atoms in firstParams.Values)
        {
            foreach (List<Atom> bucket in atoms.Values)
            {
                foreach (Atom fact in bucket)
                {
                    if (FactStoreExtensions.Matches(query.Args, fact.Args))
                    {
                        yield return fact;
                    }
                }
            }
        }
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => [.. _constants.Keys, .. _shards.Keys];

    public int EstimateFactCount() => _count;

    public void Merge(IReadOnlyFactStore other)
    {
        foreach (Atom fact in other.GetAllFacts())
        {
            Add(fact);
        }
    }
}

/// <summary>Variant of <see cref="MultiIndexedArrayInMemoryStore"/> kept for API compatibility.</summary>
public sealed class MultiIndexedInMemoryStore : IFactStoreWithRemove
{
    private readonly MultiIndexedArrayInMemoryStore _inner = new();

    public bool Add(Atom a) => _inner.Add(a);
    public bool Remove(Atom a) => _inner.Remove(a);
    public bool Contains(Atom a) => _inner.Contains(a);
    public IEnumerable<Atom> GetFacts(Atom query) => _inner.GetFacts(query);
    public IReadOnlyList<PredicateSym> ListPredicates() => _inner.ListPredicates();
    public int EstimateFactCount() => _inner.EstimateFactCount();
    public void Merge(IReadOnlyFactStore other) => _inner.Merge(other);
}

/// <summary>Merges multiple read stores and a single write store.</summary>
public sealed class MergedStore : IFactStoreWithRemove
{
    private readonly IReadOnlyList<IReadOnlyFactStore> _readStores;
    private readonly IFactStore _writeStore;

    public MergedStore(IReadOnlyList<IReadOnlyFactStore> readStores, IFactStore writeStore)
    {
        _readStores = readStores;
        _writeStore = writeStore;
    }

    public static IFactStore New(IReadOnlyList<IReadOnlyFactStore> readStores, IFactStore writeStore) =>
        readStores.Count == 0 ? writeStore : new MergedStore(readStores, writeStore);

    public bool Add(Atom atom) => !Contains(atom) && _writeStore.Add(atom);

    public bool Remove(Atom atom) => _writeStore is IFactStoreWithRemove remover && remover.Remove(atom);

    public bool Contains(Atom atom) =>
        _readStores.Any(store => store.Contains(atom)) || _writeStore.Contains(atom);

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        foreach (IReadOnlyFactStore store in _readStores)
        {
            foreach (Atom fact in store.GetFacts(query))
            {
                yield return fact;
            }
        }
        foreach (Atom fact in _writeStore.GetFacts(query))
        {
            yield return fact;
        }
    }

    public int EstimateFactCount() => _readStores.Sum(s => s.EstimateFactCount()) + _writeStore.EstimateFactCount();

    public IReadOnlyList<PredicateSym> ListPredicates()
    {
        var preds = new HashSet<PredicateSym>();
        foreach (IReadOnlyFactStore store in _readStores)
        {
            preds.UnionWith(store.ListPredicates());
        }
        preds.UnionWith(_writeStore.ListPredicates());
        return preds.ToList();
    }

    public void Merge(IReadOnlyFactStore other) => _writeStore.Merge(other);
}

/// <summary>Reads from a base store and the output store, writes only to the output store.</summary>
public sealed class TeeingStore : IFactStoreWithRemove
{
    private readonly IFactStore _base;
    public IFactStoreWithRemove Out { get; }

    public TeeingStore(IFactStore baseStore, IFactStoreWithRemove output)
    {
        _base = baseStore;
        Out = output;
    }

    public static TeeingStore New(IFactStore baseStore) => new(baseStore, new MultiIndexedArrayInMemoryStore());

    public bool Add(Atom atom) => _base.Contains(atom) || Out.Add(atom);

    public bool Remove(Atom atom) => Out.Remove(atom);

    public bool Contains(Atom atom) => _base.Contains(atom) || Out.Contains(atom);

    public IEnumerable<Atom> GetFacts(Atom query) => _base.GetFacts(query).Concat(Out.GetFacts(query));

    public void Merge(IReadOnlyFactStore other) => Out.Merge(other);

    public IReadOnlyList<PredicateSym> ListPredicates()
    {
        var preds = new Dictionary<string, PredicateSym>(StringComparer.Ordinal);
        foreach (PredicateSym pred in _base.ListPredicates())
        {
            preds[pred.Symbol] = pred;
        }
        foreach (PredicateSym pred in Out.ListPredicates())
        {
            preds[pred.Symbol] = pred;
        }
        return preds.Values.ToList();
    }

    public int EstimateFactCount() => _base.EstimateFactCount() + Out.EstimateFactCount();
}

/// <summary>Wraps a fact store with a reader-writer lock.</summary>
public sealed class ConcurrentFactStore : IFactStoreWithRemove
{
    private readonly ReaderWriterLockSlim _mutex = new();
    private readonly IFactStoreWithRemove _base;

    public ConcurrentFactStore(IFactStoreWithRemove baseStore)
    {
        _base = baseStore;
    }

    public static ConcurrentFactStore New(IFactStoreWithRemove baseStore) => new(baseStore);

    public bool Add(Atom atom)
    {
        _mutex.EnterWriteLock();
        try
        {
            return _base.Add(atom);
        }
        finally
        {
            _mutex.ExitWriteLock();
        }
    }

    public bool Remove(Atom atom)
    {
        _mutex.EnterWriteLock();
        try
        {
            return _base.Remove(atom);
        }
        finally
        {
            _mutex.ExitWriteLock();
        }
    }

    public bool Contains(Atom atom)
    {
        _mutex.EnterReadLock();
        try
        {
            return _base.Contains(atom);
        }
        finally
        {
            _mutex.ExitReadLock();
        }
    }

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        _mutex.EnterReadLock();
        try
        {
            return _base.GetFacts(query).ToList();
        }
        finally
        {
            _mutex.ExitReadLock();
        }
    }

    public void Merge(IReadOnlyFactStore other)
    {
        _mutex.EnterWriteLock();
        try
        {
            _base.Merge(other);
        }
        finally
        {
            _mutex.ExitWriteLock();
        }
    }

    public IReadOnlyList<PredicateSym> ListPredicates()
    {
        _mutex.EnterReadLock();
        try
        {
            return _base.ListPredicates();
        }
        finally
        {
            _mutex.ExitReadLock();
        }
    }

    public int EstimateFactCount()
    {
        _mutex.EnterReadLock();
        try
        {
            return _base.EstimateFactCount();
        }
        finally
        {
            _mutex.ExitReadLock();
        }
    }
}
