using Mangle.Ast;
using Mangle.Factstore;
using Mangle.Parse;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class FactStoreTests
{
    private static Atom A(string s) => P.ParseAtom(s);

    private static Constant L(params Constant[] elems) => Constant.List(elems);
    private static Constant M(params (Constant Key, Constant Value)[] entries) =>
        Constant.Map(entries.Select(e => new KeyValuePair<Constant, Constant>(e.Key, e.Value)));
    private static Constant S(params (Constant Key, Constant Value)[] entries) =>
        Constant.Struct(entries.Select(e => new KeyValuePair<Constant, Constant>(e.Key, e.Value)));

    private static Atom WithArgs(string pred, params BaseTerm[] args) => new(new PredicateSym(pred, args.Length), args);

    [Fact]
    public void AddContainsRemove()
    {
        var stores = new List<(IFactStore Store, bool Removable)>
        {
            (new SimpleInMemoryStore(), true),
            (new IndexedInMemoryStore(), true),
            (new MultiIndexedInMemoryStore(), true),
            (new MultiIndexedArrayInMemoryStore(), true),
            (new MergedStore([new SimpleInMemoryStore()], new SimpleInMemoryStore()), true),
            (new ConcurrentFactStore(new SimpleInMemoryStore()), true),
        };

        foreach ((IFactStore fs, bool removable) in stores)
        {
            Atom[] tests =
            [
                A("baz()"),
                A("foo(/bar)"),
                A("foo(/zzz)"),
                A("bar(/abc)"),
                A("bar(/bar,/baz)"),
                A("bar(/bar,/def)"),
                A("bar(/abc,/def)"),
                WithArgs("bar", L(Constant.Name("/abc")), Constant.Number(1), Constant.Name("/def")),
                WithArgs("bar", L(Constant.Name("/abc"), Constant.Name("/def")), Constant.Number(1), Constant.Name("/def")),
                WithArgs("bar", L(Constant.Name("/def"), Constant.Name("/abc")), Constant.Number(1), Constant.Name("/def")),
                WithArgs("baz", M((Constant.Name("/abc"), Constant.Number(1)), (Constant.Name("/def"), Constant.Number(2))), Constant.Number(1), Constant.Name("/def")),
                WithArgs("baz", S((Constant.Name("/abc"), Constant.Number(1)), (Constant.Name("/def"), Constant.Number(2))), Constant.Number(1), Constant.Name("/def")),
                WithArgs("baz", S((Constant.Name("/abc"), Constant.Number(1)), (Constant.Name("/def"), Constant.Number(3))), Constant.Number(1), Constant.Name("/def")),
            ];

            foreach (Atom atom in tests)
            {
                Assert.True(fs.Add(atom), $"Add({atom})");
                Assert.True(fs.Contains(atom), $"Contains({atom})");
                Assert.False(fs.Add(atom), $"2nd Add({atom})");
                if (removable)
                {
                    var remover = (IFactStoreWithRemove)fs;
                    Assert.True(remover.Remove(atom), $"Remove({atom})");
                    Assert.False(remover.Remove(atom), $"2nd Remove({atom})");
                    Assert.False(remover.Contains(atom), $"Contains after remove ({atom})");
                    Assert.True(remover.Add(atom), $"2nd Add after remove ({atom})");
                    Assert.True(remover.Contains(atom), $"Contains after 2nd add ({atom})");
                }
            }

            (string Query, string[] Want)[] queries =
            [
                ("baz()", ["baz()"]),
                ("baz(X)", []),
                ("baaaaz()", []),
                ("foo(/bar)", ["foo(/bar)"]),
                ("foo(/abc)", []),
                ("fooooo(/bar)", []),
                ("foo(X)", ["foo(/bar)", "foo(/zzz)"]),
                ("bar(/bar,X)", ["bar(/bar,/baz)", "bar(/bar,/def)"]),
                ("bar(X,Y)", ["bar(/bar,/baz)", "bar(/bar,/def)", "bar(/abc,/def)"]),
            ];
            foreach ((string query, string[] want) in queries)
            {
                var got = fs.GetFacts(A(query)).Select(f => f.ToString()).ToHashSet(StringComparer.Ordinal);
                Assert.True(want.ToHashSet(StringComparer.Ordinal).SetEquals(got),
                    $"query {query}: got [{string.Join(", ", got)}], want [{string.Join(", ", want)}]");
            }

            Assert.Equal(tests.Length, fs.EstimateFactCount());

            var other = new SimpleInMemoryStore();
            other.Add(A("foo(/bar)"));
            other.Add(A("foo(/new)"));
            fs.Merge(other);
            Assert.Equal(tests.Length + 1, fs.EstimateFactCount());
        }
    }

    [Fact]
    public void MergedAddContains()
    {
        var store = new SimpleInMemoryStore();
        store.Add(A("i(/exist)"));
        store.Add(A("you(/exist)"));
        IFactStore merged = MergedStore.New([store], new SimpleInMemoryStore());

        Assert.True(merged.Contains(A("i(/exist)")));
        Assert.False(merged.Add(A("i(/exist)")));
        Assert.True(merged.Add(A("i(/persist)")));
        Assert.False(merged.Add(A("i(/persist)")));
        merged.Add(A("we(/persist)"));

        Assert.Equal(3, merged.ListPredicates().Count);
        var got = merged.GetFacts(A("i(X)")).ToList();
        Assert.Equal(2, got.Count);

        var want = new SimpleInMemoryStore();
        want.Add(A("i(/exist)"));
        want.Add(A("you(/exist)"));
        want.Add(A("i(/persist)"));
        want.Add(A("we(/persist)"));
        foreach (Atom fact in got)
        {
            Assert.True(want.Contains(fact));
        }
    }

    [Fact]
    public void MergedMerge()
    {
        var readStore = new SimpleInMemoryStore();
        readStore.Add(A("i(/exist)"));
        var writeStore = new SimpleInMemoryStore();
        IFactStore merged = MergedStore.New([readStore], writeStore);
        var tmpStore = new SimpleInMemoryStore();
        tmpStore.Add(A("i(/exist)"));
        tmpStore.Add(A("i(/persist)"));
        merged.Merge(tmpStore);
        Assert.True(merged.Contains(A("i(/persist)")));
    }

    [Fact]
    public void TeeingAddContainsMerge()    {
        var baseStore = new SimpleInMemoryStore();
        baseStore.Add(A("foo(/bar)"));

        TeeingStore tmp = TeeingStore.New(baseStore);
        tmp.Add(A("foo(/zzz)"));

        Assert.False(baseStore.Contains(A("foo(/zzz)")));
        Assert.True(tmp.Contains(A("foo(/zzz)")));
        Assert.True(tmp.Contains(A("foo(/bar)")));
        Assert.False(tmp.Out.Contains(A("foo(/bar)")));
        Assert.Equal(1, baseStore.EstimateFactCount());
        Assert.Equal(2, tmp.EstimateFactCount());

        tmp.Merge(baseStore);
        Assert.True(tmp.Out.Contains(A("foo(/bar)")));
        Assert.True(tmp.EstimateFactCount() >= 2);
    }

    private static byte[] WriteSimpleColumn(IFactStore store, bool deterministic = true)
    {
        var writer = new StringWriter();
        new SimpleColumn { Deterministic = deterministic }.WriteTo(store, writer);
        return System.Text.Encoding.UTF8.GetBytes(writer.ToString());
    }

    [Fact]
    public void SimpleColumnRoundTrip()
    {
        var store = new SimpleInMemoryStore();
        store.Add(A("foo(/a)"));
        store.Add(A("baz()"));
        Atom structured = WithArgs("bar", L(Constant.Name("/abc")), Constant.Number(1), Constant.Name("/def"));
        store.Add(structured);

        byte[] data = WriteSimpleColumn(store);
        SimpleColumnStore scs = SimpleColumnStore.FromBytes(data);

        Assert.Equal(3, scs.ListPredicates().Count);
        Assert.Equal(3, scs.EstimateFactCount());
        Assert.Equal(1, scs.FactCount(new PredicateSym("bar", 3)));
        Assert.True(scs.Contains(A("foo(/a)")));
        Assert.True(scs.Contains(structured));
        Assert.True(scs.Contains(A("baz()")));
        Assert.False(scs.Contains(A("foo(/zzz)")));

        var got = scs.GetFacts(A("bar(X, 1, /def)")).Select(f => f.ToString()).ToHashSet();
        Assert.Equal([structured.ToString()], got);
    }

    [Fact]
    public void SimpleColumnIntoStore()
    {
        var store = new SimpleInMemoryStore();
        store.Add(A("foo(/a)"));
        store.Add(WithArgs("bar", Constant.String("s"), Constant.Number(2)));
        byte[] data = WriteSimpleColumn(store);

        var target = new SimpleInMemoryStore();
        new SimpleColumn().ReadInto(new StreamReader(new MemoryStream(data)), target);

        Assert.Equal(2, target.EstimateFactCount());
        Assert.True(target.Contains(A("foo(/a)")));
        Assert.True(target.Contains(WithArgs("bar", Constant.String("s"), Constant.Number(2))));
    }

    [Fact]
    public void SimpleColumnGzipRoundTrip()    {
        var store = new SimpleInMemoryStore();
        store.Add(A("foo(/a)"));
        byte[] raw = WriteSimpleColumn(store);
        using var compressed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(raw);
        }
        SimpleColumnStore scs = SimpleColumnStore.FromGzipBytes(compressed.ToArray());
        Assert.True(scs.Contains(A("foo(/a)")));
        Assert.Equal(1, scs.EstimateFactCount());
    }

    [Fact]
    public void SimpleColumnZstdRoundTrip()
    {
        var store = new SimpleInMemoryStore();
        store.Add(A("foo(/a)"));
        byte[] raw = WriteSimpleColumn(store);
        using var compressed = new MemoryStream();
        using (var zstd = new ZstdSharp.CompressionStream(compressed, leaveOpen: true))
        {
            zstd.Write(raw);
        }
        SimpleColumnStore scs = SimpleColumnStore.FromZstdBytes(compressed.ToArray());
        Assert.True(scs.Contains(A("foo(/a)")));
        Assert.Equal(1, scs.EstimateFactCount());
    }
}
