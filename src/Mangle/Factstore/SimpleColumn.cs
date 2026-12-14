using System.Globalization;
using System.IO.Compression;
using Mangle.Ast;
using Mangle.Functional;
using Mangle.Parse;

namespace Mangle.Factstore;

/// <summary>
/// The SimpleColumn file format: a text format storing facts column by column.
/// A file starts with the number of predicates, one header line per predicate
/// (<c>name arity numFacts</c>), followed by each argument column of each
/// predicate, one fact argument per line.
/// </summary>
public sealed class SimpleColumn
{
    public bool Deterministic { get; set; }

    /// <summary>Writes the contents of a fact store.</summary>
    public void WriteTo(IReadOnlyFactStore store, TextWriter writer)
    {
        List<PredicateSym> preds = store.ListPredicates().ToList();
        if (preds.Count > SimpleColumnStore.MaxNumPreds)
        {
            throw new MangleException("too many preds");
        }
        if (Deterministic)
        {
            preds.Sort((a, b) =>
                a.Arity != b.Arity ? a.Arity.CompareTo(b.Arity) : string.CompareOrdinal(a.Symbol, b.Symbol));
        }

        var predFactCount = new int[preds.Count];
        for (int i = 0; i < preds.Count; i++)
        {
            PredicateSym p = preds[i];
            if (p.Arity > SimpleColumnStore.MaxArity)
            {
                throw new MangleException($"pred {p}: unsupported arity");
            }
            long numFacts = store.GetFacts(Atom.NewQuery(p)).LongCount();
            if (numFacts > SimpleColumnStore.MaxFactsPerPredicate)
            {
                throw new MangleException($"pred {p}: too many facts");
            }
            predFactCount[i] = (int)numFacts;
        }

        WriteHeader(preds, predFactCount, writer);

        foreach (PredicateSym p in preds)
        {
            if (p.Arity == 0)
            {
                continue;
            }
            List<Atom> facts = store.GetFacts(Atom.NewQuery(p)).ToList();
            if (Deterministic)
            {
                facts.Sort((a, b) =>
                {
                    ulong h1 = a.Hash();
                    ulong h2 = b.Hash();
                    return h1 != h2 ? h1.CompareTo(h2) : string.CompareOrdinal(a.ToString(), b.ToString());
                });
            }
            for (int i = 0; i < p.Arity; i++)
            {
                foreach (Atom f in facts)
                {
                    if (f.Args.Count != p.Arity)
                    {
                        throw new MangleException($"malformed fact: {f} predicate arity {p.Arity}: wrong argument");
                    }
                    writer.WriteLine(f.Args[i].ToString());
                }
            }
        }
    }

    private static void WriteHeader(IReadOnlyList<PredicateSym> preds, IReadOnlyList<int> predFactCount, TextWriter writer)
    {
        writer.WriteLine(preds.Count.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < preds.Count; i++)
        {
            writer.WriteLine(
                $"{preds[i].Symbol} {preds[i].Arity.ToString(CultureInfo.InvariantCulture)} {predFactCount[i].ToString(CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>Reads a simplecolumn stream into a fact store.</summary>
    public void ReadInto(TextReader reader, IFactStore store)
    {
        (List<PredicateSym> preds, List<int> predNumFacts) = SimpleColumnStore.ReadHeader(reader);
        for (int i = 0; i < preds.Count; i++)
        {
            PredicateSym p = preds[i];
            if (p.Arity == 0)
            {
                store.Add(new Atom(p, []));
                continue;
            }
            ReadPred(reader, p, predNumFacts[i], null, args => store.Add(new Atom(p, args)));
        }
    }

    /// <summary>Reads matching facts for a single predicate with arity &gt; 0.</summary>
    internal static void ReadPred(
        TextReader reader,
        PredicateSym p,
        int numFacts,
        IReadOnlyList<BaseTerm>? filter,
        Action<List<BaseTerm>> callback)
    {
        var args = new List<BaseTerm>[numFacts];
        var skip = new bool[numFacts];
        for (int i = 0; i < numFacts; i++)
        {
            args[i] = new List<BaseTerm>(new BaseTerm[p.Arity]);
        }

        for (int j = 0; j < p.Arity; j++)
        {
            for (int i = 0; i < numFacts; i++)
            {
                string? text = reader.ReadLine();
                if (text is null)
                {
                    throw new MangleException($"scanning pred {p} column {j} fact {i}: could not read file");
                }
                if (skip[i])
                {
                    continue;
                }
                if (text.Length > 0 && text[0] == '/')
                {
                    try
                    {
                        text = PercentUnescape(text);
                    }
                    catch (Exception escapeError)
                    {
                        throw new MangleException($"unescape failed pred {p} column {j} fact {i}: {escapeError.Message}", escapeError);
                    }
                }
                BaseTerm e;
                try
                {
                    e = Parser.ParseBaseTerm(text);
                }
                catch (MangleException ex)
                {
                    throw new MangleException($"parsing failed pred {p} column {j} fact {i}: {ex.Message}", ex);
                }
                BaseTerm c;
                try
                {
                    c = Eval.EvalExpr(e, null);
                }
                catch (MangleException ex)
                {
                    throw new MangleException($"evaluating failed pred {p} column {j} fact {i}: {ex.Message}", ex);
                }
                args[i][j] = c;
                if (filter is null)
                {
                    continue;
                }
                if (filter[j] is not Constant want)
                {
                    continue;
                }
                skip[i] = !want.Equals(c);
            }
        }

        for (int i = 0; i < numFacts; i++)
        {
            if (!skip[i])
            {
                callback(args[i]);
            }
        }
    }

    /// <summary>Percent-escapes a string following RFC 3986.</summary>
    public static string PercentEscape(string s) => Uri.EscapeDataString(s);

    /// <summary>Unescapes a percent-escaped string (Go's url.QueryUnescape semantics).</summary>
    public static string PercentUnescape(string s) => Uri.UnescapeDataString(s.Replace("+", " ", StringComparison.Ordinal));
}

/// <summary>A read-only fact store backed by a simplecolumn file.</summary>
public sealed class SimpleColumnStore : IReadOnlyFactStore
{
    public const int MaxNumPreds = 1 << 16;
    public const long MaxFactsPerPredicate = 1L << 32;
    public const int MaxArity = 1 << 10;

    public static readonly MangleException ErrCouldNotRead = new("could not read file");
    public static readonly MangleException ErrNotSupported = new("not supported");
    public static readonly MangleException ErrWrongArgument = new("wrong argument");
    public static readonly MangleException ErrTooManyPreds = new("too many preds");
    public static readonly MangleException ErrTooManyFacts = new("too many facts");
    public static readonly MangleException ErrUnsupportedArity = new("unsupported arity");

    private readonly Func<Stream> _input;
    private readonly List<PredicateSym> _predicates;
    private readonly List<int> _factCount;

    private SimpleColumnStore(Func<Stream> input, List<PredicateSym> predicates, List<int> factCount)
    {
        _input = input;
        _predicates = predicates;
        _factCount = factCount;
    }

    public IReadOnlyList<PredicateSym> ListPredicates() => _predicates;

    /// <summary>Number of facts for a predicate as recorded in the header.</summary>
    public int FactCount(PredicateSym pred)
    {
        for (int i = 0; i < _predicates.Count; i++)
        {
            if (_predicates[i].Equals(pred))
            {
                return _factCount[i];
            }
        }
        return 0;
    }

    public bool Contains(Atom fact) => GetFacts(fact).Any();

    public int EstimateFactCount() => _factCount.Sum();

    public IEnumerable<Atom> GetFacts(Atom query)
    {
        PredicateSym pred = query.Predicate;
        int numFacts = 0;
        int toSkip = 1 + _predicates.Count;
        int index = -1;
        for (int i = 0; i < _predicates.Count; i++)
        {
            PredicateSym p = _predicates[i];
            if (p.Equals(pred))
            {
                index = i;
                if (p.Arity == 0)
                {
                    if (_factCount[i] > 0)
                    {
                        yield return new Atom(pred, []);
                    }
                    yield break;
                }
                numFacts = _factCount[i];
                if (numFacts == 0)
                {
                    yield break;
                }
                break;
            }
            if (p.Arity == 0)
            {
                continue;
            }
            toSkip += _factCount[i] * p.Arity;
        }
        if (index < 0)
        {
            yield break;
        }

        using Stream stream = _input();
        using var reader = new StreamReader(stream);
        for (int i = 0; i < toSkip; i++)
        {
            if (reader.ReadLine() is null)
            {
                throw ErrCouldNotRead;
            }
        }

        var results = new List<List<BaseTerm>>();
        SimpleColumn.ReadPred(reader, pred, numFacts, query.Args, args => results.Add(args));
        foreach (List<BaseTerm> args in results)
        {
            yield return new Atom(pred, args);
        }
    }

    public static SimpleColumnStore FromBytes(byte[] data) =>
        FromStream(() => new MemoryStream(data, writable: false));

    public static SimpleColumnStore FromGzipBytes(byte[] data) =>
        FromStream(() => new GZipStream(new MemoryStream(data, writable: false), CompressionMode.Decompress));

    public static SimpleColumnStore FromZstdBytes(byte[] data) =>
        FromStream(() => new ZstdSharp.DecompressionStream(new MemoryStream(data, writable: false)));

    public static SimpleColumnStore FromFile(string path) => FromStream(() => File.OpenRead(path));

    /// <summary>Creates a store; the opener is called immediately to parse the header.</summary>
    public static SimpleColumnStore FromStream(Func<Stream> input)
    {
        using Stream stream = input();
        using var reader = new StreamReader(stream);
        (List<PredicateSym> preds, List<int> counts) = ReadHeader(reader);
        return new SimpleColumnStore(input, preds, counts);
    }

    internal static (List<PredicateSym> Predicates, List<int> FactCounts) ReadHeader(TextReader reader)
    {
        string? line = reader.ReadLine();
        if (line is null || !int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numPreds))
        {
            throw ErrCouldNotRead;
        }
        if (numPreds < 0)
        {
            throw new MangleException($"invalid number of predicates {numPreds}: wrong argument");
        }
        if (numPreds > MaxNumPreds)
        {
            throw ErrTooManyPreds;
        }
        var preds = new List<PredicateSym>(numPreds);
        var counts = new List<int>(numPreds);
        for (int i = 0; i < numPreds; i++)
        {
            line = reader.ReadLine();
            if (line is null)
            {
                throw ErrCouldNotRead;
            }
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3 ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int arity) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int numFacts))
            {
                throw ErrCouldNotRead;
            }
            string name = parts[0];
            if (Parser.PredicateName(name).Length == 0)
            {
                throw new MangleException($"invalid name \"{name}\" predicate {i}: wrong argument");
            }
            if (arity < 0 || arity > MaxArity)
            {
                throw new MangleException($"for predicate {name}: unsupported arity");
            }
            if (numFacts < 0 || (long)numFacts > MaxFactsPerPredicate)
            {
                throw new MangleException($"for predicate {name}: too many facts");
            }
            preds.Add(new PredicateSym(name, arity));
            counts.Add(numFacts);
        }
        return (preds, counts);
    }
}
