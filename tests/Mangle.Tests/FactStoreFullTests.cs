using System.IO.Compression;
using System.Reflection;
using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Functional;
using Mangle.Parse;
using Mangle.UnionFind;
using Xunit;
using Enc = Mangle.Engine.Engine;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class FactStoreFullTests
{
    // ---------------------------------------------------------------- helpers

    private static Atom FactStoreFullA(string s) => P.ParseAtom(s);

    private static Atom FactStoreFullEval(string s) => Eval.EvalAtom(P.ParseAtom(s), null);

    private static Interval FactStoreFullI(long start, long end) =>
        new(new TemporalBound(TemporalBoundType.TimestampBound, start),
            new TemporalBound(TemporalBoundType.TimestampBound, end));

    private static DateTimeOffset FactStoreFullUtc(
        int year, int month, int day, int hour = 0, int minute = 0, int second = 0, long nanos = 0) =>
        new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero).AddTicks(nanos / 100);

    private static DateTimeOffset FactStoreFullDate(int year, int month, int day) =>
        new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);

    private static byte[] FactStoreFullWriteSimpleColumn(IFactStore store, bool deterministic = true)
    {
        var writer = new StringWriter { NewLine = "\n" };
        new SimpleColumn { Deterministic = deterministic }.WriteTo(store, writer);
        return Encoding.UTF8.GetBytes(writer.ToString());
    }

    // ============================================================ factstore_test.go

    [Fact]
    public void AddContainsRemove()
    {
        var stores = new List<(IFactStore Store, bool Removable)>
        {
            (new SimpleInMemoryStore(), true),
            (new IndexedInMemoryStore(), true),
            (new MultiIndexedInMemoryStore(), true),
            (new MultiIndexedArrayInMemoryStore(), true),
            (MergedStore.New([new SimpleInMemoryStore()], new SimpleInMemoryStore()), true),
            (new ConcurrentFactStore(new SimpleInMemoryStore()), true),
        };

        foreach ((IFactStore fs, bool removable) in stores)
        {
            Atom[] tests =
            [
                FactStoreFullA("baz()"),
                FactStoreFullA("foo(/bar)"),
                FactStoreFullA("foo(/zzz)"),
                FactStoreFullA("bar(/abc)"),
                FactStoreFullA("bar(/bar,/baz)"),
                FactStoreFullA("bar(/bar,/def)"),
                FactStoreFullA("bar(/abc,/def)"),
                FactStoreFullEval("bar([/abc],1,/def)"),
                FactStoreFullEval("bar([/abc, /def],1,/def)"),
                FactStoreFullEval("bar([/def, /abc],1,/def)"),
                FactStoreFullEval("baz([/abc : 1,  /def : 2], 1, /def)"),
                FactStoreFullEval("baz({/abc : 1,  /def : 2}, 1, /def)"),
                FactStoreFullEval("baz({/abc : 1,  /def : 3}, 1, /def)"),
            ];

            foreach (Atom atom in tests)
            {
                Assert.True(fs.Add(atom), $"Add({atom}) want true");
                Assert.True(fs.Contains(atom), $"Contains({atom}) want true");
                Assert.False(fs.Add(atom), $"2nd Add({atom}) want false");
                if (removable)
                {
                    var fsr = (IFactStoreWithRemove)fs;
                    Assert.True(fsr.Remove(atom), $"Remove({atom}) want true");
                    Assert.False(fsr.Remove(atom), $"2nd Remove({atom}) want false");
                    Assert.False(fsr.Contains(atom), $"Contains({atom}) after remove want false");
                    Assert.True(fsr.Add(atom), $"3rd Add({atom}) want true");
                    Assert.True(fsr.Contains(atom), $"Contains({atom}) after 3rd add want true");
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
                HashSet<string> got = fs.GetFacts(FactStoreFullA(query))
                    .Select(f => f.ToString()).ToHashSet(StringComparer.Ordinal);
                Assert.True(want.ToHashSet(StringComparer.Ordinal).SetEquals(got),
                    $"GetFacts({query}): got [{string.Join(", ", got)}], want [{string.Join(", ", want)}]");
            }

            Assert.Equal(tests.Length, fs.EstimateFactCount());

            var other = new SimpleInMemoryStore();
            other.Add(FactStoreFullA("foo(/bar)"));
            other.Add(FactStoreFullA("foo(/new)"));
            fs.Merge(other);
            Assert.Equal(tests.Length + 1, fs.EstimateFactCount());
        }
    }

    [Fact]
    public void MergedAddContains()
    {
        var store = new SimpleInMemoryStore();
        store.Add(FactStoreFullA("i(/exist)"));
        store.Add(FactStoreFullA("you(/exist)"));
        IFactStore merged = MergedStore.New([store], new SimpleInMemoryStore());

        Assert.True(merged.Contains(FactStoreFullA("i(/exist)")));
        Assert.False(merged.Add(FactStoreFullA("i(/exist)")));
        Assert.True(merged.Add(FactStoreFullA("i(/persist)")));
        Assert.False(merged.Add(FactStoreFullA("i(/persist)")));
        merged.Add(FactStoreFullA("we(/persist)"));

        Assert.Equal(3, merged.ListPredicates().Count);

        List<Atom> got = merged.GetFacts(FactStoreFullA("i(X)")).ToList();
        Assert.Equal(2, got.Count);

        var want = new SimpleInMemoryStore();
        want.Add(FactStoreFullA("i(/exist)"));
        want.Add(FactStoreFullA("you(/exist)"));
        want.Add(FactStoreFullA("i(/persist)"));
        want.Add(FactStoreFullA("we(/persist)"));
        foreach (Atom fact in got)
        {
            Assert.True(want.Contains(fact), $"GetFacts(): unexpected fact {fact}");
        }
    }

    [Fact]
    public void MergedMerge()
    {
        var readStore = new SimpleInMemoryStore();
        readStore.Add(FactStoreFullA("i(/exist)"));
        var writeStore = new SimpleInMemoryStore();
        IFactStore merged = MergedStore.New([readStore], writeStore);

        var tmpStore = new SimpleInMemoryStore();
        tmpStore.Add(FactStoreFullA("i(/exist)"));
        tmpStore.Add(FactStoreFullA("i(/persist)"));
        merged.Merge(tmpStore);

        Assert.True(merged.Contains(FactStoreFullA("i(/persist)")));
    }

    [Fact]
    public void TeeingAddContainsMerge()
    {
        var baseStore = new SimpleInMemoryStore();
        baseStore.Add(FactStoreFullA("foo(/bar)"));

        TeeingStore tmp = TeeingStore.New(baseStore);
        tmp.Add(FactStoreFullA("foo(/zzz)"));

        Assert.False(baseStore.Contains(FactStoreFullA("foo(/zzz)")));
        Assert.True(tmp.Contains(FactStoreFullA("foo(/zzz)")));
        Assert.True(tmp.Contains(FactStoreFullA("foo(/bar)")));
        Assert.False(tmp.Out.Contains(FactStoreFullA("foo(/bar)")));
        Assert.Equal(1, baseStore.EstimateFactCount());
        Assert.Equal(2, tmp.EstimateFactCount());

        tmp.Merge(baseStore);
        Assert.True(tmp.Out.Contains(FactStoreFullA("foo(/bar)")));
        Assert.True(tmp.EstimateFactCount() >= 2);
    }

    // ============================================================ temporal_test.go

    private static Atom FactStoreFullAtom(string pred, params BaseTerm[] args) =>
        new(new PredicateSym(pred, args.Length), args);

    private static Interval FactStoreFullDateInterval(
        DateTimeOffset start, DateTimeOffset end) => TemporalHelpers.TimeInterval(start, end);

    [Fact]
    public void TemporalStoreAdd()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("employed", Constant.Name("/alice"));
        Interval interval = FactStoreFullDateInterval(
            FactStoreFullDate(2020, 1, 1), FactStoreFullDate(2023, 12, 31));

        Assert.True(store.Add(atom, interval), "First Add should return true");
        Assert.False(store.Add(atom, interval), "Duplicate Add should return false");

        Interval interval2 = FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 12, 31));
        Assert.True(store.Add(atom, interval2), "Add with different interval should return true");

        Assert.Equal(2, store.EstimateFactCount());
    }

    [Fact]
    public void TemporalStoreAddEternal()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("admin", Constant.Name("/bob"));

        Assert.True(store.AddEternal(atom), "AddEternal should return true");

        DateTimeOffset[] testTimes =
        [
            FactStoreFullDate(1900, 1, 1),
            FactStoreFullDate(2024, 6, 15),
            FactStoreFullDate(3000, 12, 31),
        ];
        foreach (DateTimeOffset queryTime in testTimes)
        {
            Assert.True(store.ContainsAt(atom, queryTime),
                $"ContainsAt({queryTime:O}) want true for eternal fact");
        }
    }

    [Fact]
    public void TemporalStoreIntervalLimit()
    {
        const int customLimit = 100;
        var store = new TemporalStore(customLimit);
        Atom atom = FactStoreFullAtom("test", Constant.Name("/foo"));

        for (int i = 0; i < customLimit; i++)
        {
            DateTimeOffset start = FactStoreFullDate(2020, 1, 1).AddHours(i);
            DateTimeOffset end = start.AddMinutes(59).AddSeconds(59);
            Assert.True(store.Add(atom, FactStoreFullDateInterval(start, end)),
                $"Add {i} should return true");
        }

        DateTimeOffset beyondStart = FactStoreFullDate(2020, 1, 1).AddHours(customLimit);
        DateTimeOffset beyondEnd = beyondStart.AddMinutes(59).AddSeconds(59);
        Assert.Throws<MangleException>(() =>
            store.Add(atom, FactStoreFullDateInterval(beyondStart, beyondEnd)));
    }

    [Fact]
    public void TemporalStoreNoLimit()
    {
        var store = new TemporalStore(-1);
        Atom atom = FactStoreFullAtom("test", Constant.Name("/foo"));

        for (int i = 0; i < TemporalStore.DefaultMaxIntervalsPerAtom + 10; i++)
        {
            DateTimeOffset start = FactStoreFullDate(2020, 1, 1).AddMinutes(i);
            DateTimeOffset end = start.AddSeconds(59);
            store.Add(atom, FactStoreFullDateInterval(start, end));
        }
    }

    [Fact]
    public void TemporalStoreGetFactsAt()
    {
        var store = new TemporalStore();

        Atom aliceEmployed = FactStoreFullAtom("employed", Constant.Name("/alice"));
        store.Add(aliceEmployed, FactStoreFullDateInterval(
            FactStoreFullDate(2020, 1, 1), FactStoreFullDate(2023, 12, 31)));

        Atom bobEmployed = FactStoreFullAtom("employed", Constant.Name("/bob"));
        store.Add(bobEmployed, FactStoreFullDateInterval(
            FactStoreFullDate(2022, 1, 1), FactStoreFullDate(2099, 12, 31)));

        (string Name, DateTimeOffset QueryTime, int WantCount)[] tests =
        [
            ("before both", FactStoreFullDate(2019, 6, 15), 0),
            ("alice only", FactStoreFullDate(2021, 6, 15), 1),
            ("both employed", FactStoreFullDate(2022, 6, 15), 2),
            ("bob only (after alice left)", FactStoreFullDate(2024, 6, 15), 1),
        ];

        Atom query = Atom.NewQuery(new PredicateSym("employed", 1));
        foreach ((string name, DateTimeOffset queryTime, int wantCount) in tests)
        {
            int count = store.GetFactsAt(query, queryTime).Count();
            Assert.Equal(wantCount, count);
        }
    }

    [Fact]
    public void TemporalStoreGetFactsDuring()
    {
        var store = new TemporalStore();

        Atom event1 = FactStoreFullAtom("event", Constant.Name("/conference"));
        store.Add(event1, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 1, 15)));

        Atom event2 = FactStoreFullAtom("event", Constant.Name("/workshop"));
        store.Add(event2, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 20), FactStoreFullDate(2024, 1, 30)));

        (string Name, Interval QueryInterval, int WantCount)[] tests =
        [
            ("before all events", FactStoreFullDateInterval(
                FactStoreFullDate(2023, 12, 1), FactStoreFullDate(2023, 12, 31)), 0),
            ("overlaps first event", FactStoreFullDateInterval(
                FactStoreFullDate(2024, 1, 10), FactStoreFullDate(2024, 1, 18)), 1),
            ("overlaps both events", FactStoreFullDateInterval(
                FactStoreFullDate(2024, 1, 10), FactStoreFullDate(2024, 1, 25)), 2),
            ("between events (no overlap)", FactStoreFullDateInterval(
                FactStoreFullDate(2024, 1, 16), FactStoreFullDate(2024, 1, 19)), 0),
        ];

        Atom query = Atom.NewQuery(new PredicateSym("event", 1));
        foreach ((string name, Interval queryInterval, int wantCount) in tests)
        {
            int count = store.GetFactsDuring(query, queryInterval).Count();
            Assert.Equal(wantCount, count);
        }
    }

    [Fact]
    public void TemporalStoreCoalesce()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("active", Constant.Name("/service"));

        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 1, 15)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 10), FactStoreFullDate(2024, 1, 25)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 20), FactStoreFullDate(2024, 1, 31)));

        Assert.Equal(3, store.EstimateFactCount());

        var pred = new PredicateSym("active", 1);
        store.Coalesce(pred);

        Assert.Equal(1, store.EstimateFactCount());

        Interval resultInterval = store.GetAllFacts(Atom.NewQuery(pred)).Single().Interval;
        Assert.Equal(FactStoreFullDate(2024, 1, 1), resultInterval.Start.Time());
        Assert.Equal(FactStoreFullDate(2024, 1, 31), resultInterval.End.Time());
    }

    [Fact]
    public void TemporalStoreCoalesceAdjacent()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("shift", Constant.Name("/worker"));

        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullUtc(2024, 1, 1, 8, 0, 0),
            FactStoreFullUtc(2024, 1, 1, 16, 0, 0)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullUtc(2024, 1, 1, 16, 0, 0, 1), // 1 nanosecond after
            FactStoreFullDate(2024, 1, 2)));

        var pred = new PredicateSym("shift", 1);
        store.Coalesce(pred);

        Assert.Equal(1, store.EstimateFactCount());
    }

    [Fact]
    public void TemporalStoreCoalesceMixedGranularity()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("event", Constant.Name("/sensor"));

        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullUtc(2024, 1, 1, 10, 0, 0),
            FactStoreFullUtc(2024, 1, 1, 10, 0, 5)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullUtc(2024, 1, 1, 10, 0, 4, 500_000_000),
            FactStoreFullUtc(2024, 1, 1, 10, 0, 6)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullUtc(2024, 1, 1, 10, 0, 6, 1),
            FactStoreFullUtc(2024, 1, 1, 10, 0, 7)));

        var pred = new PredicateSym("event", 1);
        store.Coalesce(pred);

        Assert.Equal(1, store.EstimateFactCount());

        TemporalFact tf = store.GetAllFacts(Atom.NewQuery(pred)).Single();
        Assert.Equal(FactStoreFullUtc(2024, 1, 1, 10, 0, 0), tf.Interval.Start.Time());
        Assert.Equal(FactStoreFullUtc(2024, 1, 1, 10, 0, 7), tf.Interval.End.Time());
    }

    [Fact]
    public void TemporalStoreCoalesceNonOverlapping()
    {
        var store = new TemporalStore();
        Atom atom = FactStoreFullAtom("vacation", Constant.Name("/alice"));

        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 1, 7)));
        store.Add(atom, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 6, 1), FactStoreFullDate(2024, 6, 14)));

        var pred = new PredicateSym("vacation", 1);
        store.Coalesce(pred);

        Assert.Equal(2, store.EstimateFactCount());
    }

    [Fact]
    public void TemporalFactStoreAdapterTest()
    {
        var temporal = new TemporalStore();

        Atom alice = FactStoreFullAtom("employed", Constant.Name("/alice"));
        Atom bob = FactStoreFullAtom("employed", Constant.Name("/bob"));

        temporal.Add(alice, FactStoreFullDateInterval(
            FactStoreFullDate(2020, 1, 1), FactStoreFullDate(2023, 12, 31)));
        temporal.Add(bob, FactStoreFullDateInterval(
            FactStoreFullDate(2022, 1, 1), FactStoreFullDate(2099, 12, 31)));

        var adapter = new TemporalFactStoreAdapter(temporal);
        Atom query = Atom.NewQuery(new PredicateSym("employed", 1));

        int count = adapter.GetFacts(query).Count();
        Assert.Equal(2, count);

        DateTimeOffset queryTime = FactStoreFullDate(2021, 6, 15);
        var adapterAt = TemporalFactStoreAdapter.NewAt(temporal, queryTime);
        count = adapterAt.GetFacts(query).Count();
        Assert.Equal(1, count);
    }

    [Fact]
    public void TemporalFactStoreAdapterAdd()
    {
        var temporal = new TemporalStore();
        var adapter = new TemporalFactStoreAdapter(temporal);

        Atom atom = FactStoreFullAtom("admin", Constant.Name("/charlie"));
        Assert.True(adapter.Add(atom), "Adapter.Add should return true");

        Assert.True(temporal.ContainsAt(atom, FactStoreFullDate(2024, 6, 15)),
            "Fact added through adapter should be eternal");
    }

    [Fact]
    public void TemporalStoreListPredicates()
    {
        var store = new TemporalStore();

        store.Add(FactStoreFullAtom("foo", Constant.Name("/a")), Interval.Eternal());
        store.Add(FactStoreFullAtom("bar", Constant.Name("/b")), Interval.Eternal());
        store.Add(FactStoreFullAtom("baz", Constant.Name("/c")), Interval.Eternal());

        IReadOnlyList<PredicateSym> preds = store.ListPredicates();
        Assert.Equal(3, preds.Count);

        var found = preds.Select(p => p.Symbol).ToHashSet(StringComparer.Ordinal);
        foreach (string expected in new[] { "foo", "bar", "baz" })
        {
            Assert.Contains(expected, found);
        }
    }

    // ============================================================ interval_tree_test.go

    [Fact]
    public void IntervalTreeInsert()
    {
        var tree = IntervalTree.New();
        Interval i1 = FactStoreFullI(100, 200);
        Interval i2 = FactStoreFullI(150, 250);
        Interval i3 = FactStoreFullI(50, 75);

        Assert.True(tree.Insert(i1));
        Assert.Equal(1, tree.Size);
        Assert.False(tree.Insert(i1));
        Assert.Equal(1, tree.Size);
        Assert.True(tree.Insert(i2));
        Assert.True(tree.Insert(i3));
        Assert.Equal(3, tree.Size);
    }

    [Fact]
    public void IntervalTreeQueryPoint()
    {
        var tree = IntervalTree.New();
        tree.Insert(FactStoreFullI(100, 200));
        tree.Insert(FactStoreFullI(150, 250));
        tree.Insert(FactStoreFullI(50, 75));
        tree.Insert(FactStoreFullI(300, 400));

        (long Timestamp, int WantCount)[] tests =
        [
            (25, 0),
            (60, 1),
            (100, 1),
            (175, 2),
            (200, 2),
            (275, 0),
            (350, 1),
            (500, 0),
        ];
        foreach ((long timestamp, int wantCount) in tests)
        {
            int count = tree.QueryPoint(timestamp).Count();
            Assert.Equal(wantCount, count);
        }
    }

    [Fact]
    public void IntervalTreeQueryRange()
    {
        var tree = IntervalTree.New();
        tree.Insert(FactStoreFullI(100, 200));
        tree.Insert(FactStoreFullI(150, 250));
        tree.Insert(FactStoreFullI(50, 75));
        tree.Insert(FactStoreFullI(300, 400));

        (long Start, long End, int WantCount)[] tests =
        [
            (0, 40, 0),
            (60, 70, 1),
            (175, 180, 2),
            (100, 250, 2),
            (275, 290, 0),
            (350, 375, 1),
            (0, 500, 4),
        ];
        foreach ((long start, long end, int wantCount) in tests)
        {
            int count = tree.QueryRange(start, end).Count();
            Assert.Equal(wantCount, count);
        }
    }

    [Fact]
    public void IntervalTreeBalance()
    {
        var tree = IntervalTree.New();
        for (long i = 0; i < 100; i++)
        {
            tree.Insert(FactStoreFullI(i * 10, i * 10 + 5));
        }

        Assert.Equal(100, tree.Size);

        FieldInfo rootField = typeof(IntervalTree).GetField(
            "_root", BindingFlags.NonPublic | BindingFlags.Instance)!;
        object? root = rootField.GetValue(tree);
        Assert.NotNull(root);
        FieldInfo heightField = root!.GetType().GetField(
            "Height", BindingFlags.Public | BindingFlags.Instance)!;
        int height = Convert.ToInt32(heightField.GetValue(root));
        Assert.True(height <= 10, $"Tree appears unbalanced: height {height} for 100 elements");
    }

    [Fact]
    public void IntervalTreeAll()
    {
        var tree = IntervalTree.New();
        Interval[] intervals =
        [
            FactStoreFullI(100, 200),
            FactStoreFullI(50, 75),
            FactStoreFullI(150, 250),
        ];
        foreach (Interval i in intervals)
        {
            tree.Insert(i);
        }

        Assert.Equal(intervals.Length, tree.All().Count());
    }

    [Fact]
    public void IntervalTreeClear()
    {
        var tree = IntervalTree.New();
        tree.Insert(FactStoreFullI(100, 200));
        tree.Insert(FactStoreFullI(50, 75));
        Assert.Equal(2, tree.Size);

        tree.Clear();
        Assert.Equal(0, tree.Size);
    }

    [Fact]
    public void IntervalTreeRebuild()
    {
        var tree = IntervalTree.New();
        tree.Insert(FactStoreFullI(100, 200));
        tree.Insert(FactStoreFullI(50, 75));

        Interval[] newIntervals =
        [
            FactStoreFullI(300, 400),
            FactStoreFullI(500, 600),
            FactStoreFullI(700, 800),
        ];
        tree.Rebuild(newIntervals);
        Assert.Equal(3, tree.Size);

        Assert.Equal(0, tree.QueryPoint(100).Count());
        Assert.Equal(1, tree.QueryPoint(350).Count());
    }

    [Fact]
    public void IntervalTreeEternalInterval()
    {
        var tree = IntervalTree.New();
        tree.Insert(Interval.Eternal());

        foreach (long ts in new long[] { -1_000_000_000_000, 0, 1_000_000_000_000 })
        {
            Assert.Equal(1, tree.QueryPoint(ts).Count());
        }
    }

    [Fact]
    public void TemporalStoreWithIntervalTree()
    {
        var store = new TemporalStore();
        var atom = new Atom(new PredicateSym("test", 1), [Constant.String("alice")]);
        Interval interval = FactStoreFullI(100, 200);

        Assert.True(store.Add(atom, interval), "Expected Add to return true");
        Assert.Equal(1, store.EstimateFactCount());

        Atom query = Atom.NewQuery(atom.Predicate);
        Assert.True(store.GetFactsAt(query, DateTimeOffset.UnixEpoch.AddTicks(150 / 100)).Any(),
            "Expected to find fact at valid time");
        Assert.False(store.GetFactsAt(query, DateTimeOffset.UnixEpoch.AddTicks(50 / 100)).Any(),
            "Did not expect to find fact at invalid time");
    }

    [Fact]
    public void TemporalStoreIntervalTreeLimit()
    {
        var store = new TemporalStore(3);
        var atom = new Atom(new PredicateSym("test", 1), [Constant.String("alice")]);

        for (long i = 0; i < 3; i++)
        {
            store.Add(atom, FactStoreFullI(i * 100, i * 100 + 50));
        }

        Assert.Throws<MangleException>(() => store.Add(atom, FactStoreFullI(300, 350)));
    }

    // ============================================================ simplecolumn_test.go

    private const int FactStoreFullWantNumFooFacts = 2;
    private const int FactStoreFullWantNumBarFacts = 5;
    private const int FactStoreFullWantNumQazFacts = 2;

    private static SimpleInMemoryStore FactStoreFullTestStore()
    {
        var m = new SimpleInMemoryStore();
        Atom[] facts =
        [
            FactStoreFullA("baz()"),
            FactStoreFullA("foo(`\n/bar`)"),
            FactStoreFullA("foo(/zzz)"),
            FactStoreFullA("bar(/r,1,/z)"),
            FactStoreFullA("bar(/t,2,'😤')"),
            FactStoreFullA("bar(/g,3,/h)"),
            FactStoreFullEval("bar([/abc],4,/def)"),
            FactStoreFullEval("bar([/abc, /def], 5, /def)"),
            FactStoreFullEval("qaz([/abc : 123,  /def : 345], 10, b'\\x80\\x81')"),
            FactStoreFullEval("qaz({/abc : 456,  /def : 678}, 20, /zzz)"),
        ];
        foreach (Atom f in facts)
        {
            m.Add(f);
        }
        Assert.Equal(facts.Length, m.EstimateFactCount());
        return m;
    }

    [Fact]
    public void Output()
    {
        SimpleInMemoryStore m = FactStoreFullTestStore();
        var sc = new SimpleColumn { Deterministic = true };
        var buf = new StringWriter { NewLine = "\n" };
        sc.WriteTo(m, buf);

        string want = string.Join("\n", new[]
        {
            "4",
            "baz 0 1",
            "foo 1 2",
            "bar 3 5",
            "qaz 3 2",
            @"""\n/bar""",
            "/zzz",
            "/g",
            "/t",
            "/r",
            "[/abc, /def]",
            "[/abc]",
            "3",
            "2",
            "1",
            "5",
            "4",
            "/h",
            @"""\u{01f624}""",
            "/z",
            "/def",
            "/def",
            "{/def : 678, /abc : 456}",
            "[/def : 345, /abc : 123]",
            "20",
            "10",
            "/zzz",
            @"b""\x80\x81""",
        }) + "\n";

        Assert.Equal(want, buf.ToString());
    }

    [Fact]
    public void RoundTrip()
    {
        SimpleInMemoryStore m = FactStoreFullTestStore();
        var sc = new SimpleColumn { Deterministic = true };
        var buf = new StringWriter { NewLine = "\n" };
        sc.WriteTo(m, buf);

        var n = new SimpleInMemoryStore();
        sc.ReadInto(new StringReader(buf.ToString()), n);

        Assert.Equal(m.EstimateFactCount(), n.EstimateFactCount());
        foreach (PredicateSym p in m.ListPredicates())
        {
            foreach (Atom fact in m.GetFacts(Atom.NewQuery(p)))
            {
                Assert.True(n.Contains(fact), $"missing fact: {fact}");
            }
        }
        foreach (PredicateSym p in n.ListPredicates())
        {
            foreach (Atom fact in n.GetFacts(Atom.NewQuery(p)))
            {
                Assert.True(m.Contains(fact), $"extra fact: {fact}");
            }
        }
    }

    [Fact]
    public void Store()
    {
        SimpleInMemoryStore m = FactStoreFullTestStore();
        byte[] data = FactStoreFullWriteSimpleColumn(m);
        SimpleColumnStore s = SimpleColumnStore.FromBytes(data);

        Assert.Equal(m.ListPredicates().Count, s.ListPredicates().Count);

        var foundBaz = false;
        foreach (Atom a in s.GetFacts(FactStoreFullA("baz()")))
        {
            Assert.True(a.Equals(FactStoreFullA("baz()")), $"GetFacts(baz()): got {a} want baz()");
            foundBaz = true;
        }
        Assert.True(foundBaz, "GetFacts(baz()): got nothing want baz()");

        (string Query, int Want)[] tests =
        [
            ("foo(X)", FactStoreFullWantNumFooFacts),
            ("bar(X, Y, Z)", FactStoreFullWantNumBarFacts),
            ("qaz(X, Y, Z)", FactStoreFullWantNumQazFacts),
        ];
        foreach ((string query, int want) in tests)
        {
            int count = 0;
            foreach (Atom a in s.GetFacts(FactStoreFullA(query)))
            {
                Assert.True(m.Contains(a), $"GetFacts({query}): unexpected fact: {a}");
                count++;
            }
            Assert.Equal(want, count);
        }
    }

    [Fact]
    public void Filtered()
    {
        SimpleInMemoryStore m = FactStoreFullTestStore();
        byte[] data = FactStoreFullWriteSimpleColumn(m);
        SimpleColumnStore s = SimpleColumnStore.FromBytes(data);

        Assert.True(s.Contains(FactStoreFullEval("bar([/abc, /def], 5, /def)")),
            "Contains(bar([/abc, /def], 5, /def))=false want true");
        Assert.False(s.Contains(FactStoreFullEval("bar(/nope, /nope, /nope)")),
            "Contains(bar(/nope, /nope, /nope)=true want false");
    }

    [Fact]
    public void EmptyStore()
    {
        var emptyStore = new SimpleInMemoryStore();
        var buf = new StringWriter { NewLine = "\n" };
        var sc = new SimpleColumn();
        sc.WriteTo(emptyStore, buf);
        SimpleColumnStore store = SimpleColumnStore.FromBytes(Encoding.UTF8.GetBytes(buf.ToString()));
        Assert.Empty(store.ListPredicates());
    }

    [Fact]
    public void NewBytes()
    {
        var tmpStore = new SimpleInMemoryStore();
        tmpStore.Add(FactStoreFullA("i(/persist)"));
        tmpStore.Add(FactStoreFullA("we(/persist)"));
        byte[] data = FactStoreFullWriteSimpleColumn(tmpStore);
        SimpleColumnStore store = SimpleColumnStore.FromBytes(data);

        List<PredicateSym> wantPreds = tmpStore.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        List<PredicateSym> gotPreds = store.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        Assert.Equal(wantPreds, gotPreds);

        Assert.True(store.Contains(FactStoreFullA("i(/persist)")));
        Assert.True(store.Contains(FactStoreFullA("we(/persist)")));
    }

    [Fact]
    public void Gzip()
    {
        var tmpStore = new SimpleInMemoryStore();
        tmpStore.Add(FactStoreFullA("i(/persist, '%%')"));
        tmpStore.Add(FactStoreFullA("we(/persist)"));

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var gzip = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
            using (var writer = new StreamWriter(gzip, new UTF8Encoding(false), 1024, leaveOpen: true))
            {
                new SimpleColumn().WriteTo(tmpStore, writer);
            }
            compressed = ms.ToArray();
        }

        SimpleColumnStore store = SimpleColumnStore.FromGzipBytes(compressed);

        List<PredicateSym> wantPreds = tmpStore.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        List<PredicateSym> gotPreds = store.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        Assert.Equal(wantPreds, gotPreds);

        Assert.True(store.Contains(FactStoreFullA("i(/persist, '%%')")));
        Assert.True(store.Contains(FactStoreFullA("we(/persist)")));
    }

    [Fact]
    public void Zstd()
    {
        var tmpStore = new SimpleInMemoryStore();
        tmpStore.Add(FactStoreFullA("i(/persist, '%%')"));
        tmpStore.Add(FactStoreFullA("we(/persist)"));

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zstd = new ZstdSharp.CompressionStream(ms, leaveOpen: true))
            using (var writer = new StreamWriter(zstd, new UTF8Encoding(false), 1024, leaveOpen: true))
            {
                new SimpleColumn().WriteTo(tmpStore, writer);
            }
            compressed = ms.ToArray();
        }

        SimpleColumnStore store = SimpleColumnStore.FromZstdBytes(compressed);

        List<PredicateSym> wantPreds = tmpStore.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        List<PredicateSym> gotPreds = store.ListPredicates()
            .OrderBy(p => p.Symbol, StringComparer.Ordinal).ToList();
        Assert.Equal(wantPreds, gotPreds);

        Assert.True(store.Contains(FactStoreFullA("i(/persist, '%%')")));
        Assert.True(store.Contains(FactStoreFullA("we(/persist)")));
    }

    // ============================================================ temporal_integration_test.go

    [Fact]
    public void IntegrationTemporalFactParsing()
    {
        (string Name, string Program, int WantFacts, bool WantTemporal)[] tests =
        [
            ("simple temporal fact", "foo(/bar)@[2024-01-15, 2024-06-30].", 1, true),
            ("point interval fact", "event(/login)@[2024-03-15].", 1, true),
            ("non-temporal fact", "regular(/fact).", 1, false),
        ];

        foreach ((string name, string program, int wantFacts, bool wantTemporal) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Assert.Equal(wantFacts, unit.Clauses.Count);
            if (unit.Clauses.Count > 0)
            {
                bool hasTemporal = unit.Clauses[0].HeadTime is not null;
                Assert.Equal(wantTemporal, hasTemporal);
            }
        }
    }

    [Fact]
    public void IntegrationTemporalDeclarations()
    {
        (string Name, string Program, string PredName, bool WantTemporal)[] tests =
        [
            ("temporal predicate declaration", "Decl employee(X) temporal bound [/name].", "employee", true),
            ("non-temporal predicate declaration", "Decl config(X) bound [/string].", "config", false),
            ("temporal with documentation",
                "Decl status(X, Y) temporal\n\t\t\t\tdescr [doc(\"Employee status over time\")]\n\t\t\t\tbound [/name, /string].",
                "status", true),
        ];

        foreach ((string name, string program, string predName, bool wantTemporal) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Decl decl = default!;
            foreach (Decl d in unit.Decls)
            {
                if (d.DeclaredAtom.Predicate.Symbol == predName)
                {
                    decl = d;
                    break;
                }
            }

            Assert.NotNull(decl);
            Assert.Equal(predName, decl.DeclaredAtom.Predicate.Symbol);
            Assert.Equal(wantTemporal, decl.IsTemporal());
        }
    }

    [Fact]
    public void IntegrationTemporalOperators()
    {
        (string Name, string Program, TemporalOperatorType WantOpType)[] tests =
        [
            ("diamond minus operator", "recently_active(X) :- <-[0s, 168h] active(X).",
                TemporalOperatorType.DiamondMinus),
            ("box minus operator", "stable(X) :- [-[0s, 720h] employed(X).",
                TemporalOperatorType.BoxMinus),
        ];

        foreach ((string name, string program, TemporalOperatorType wantOpType) in tests)
        {
            SourceUnit unit = P.Unit(program);
            Assert.Single(unit.Clauses);

            Clause clause = unit.Clauses[0];
            Assert.NotNull(clause.Premises);
            Assert.Single(clause.Premises!);

            var tempLit = Assert.IsType<TemporalLiteral>(clause.Premises![0]);
            Assert.NotNull(tempLit.Operator);
            Assert.Equal(wantOpType, tempLit.Operator!.Value.Type);
        }
    }

    [Fact]
    public void IntegrationTemporalStoreAndQuery()
    {
        var store = new TemporalStore();

        Atom aliceActive = FactStoreFullAtom("active", Constant.Name("/alice"));
        Atom bobActive = FactStoreFullAtom("active", Constant.Name("/bob"));

        store.Add(aliceActive, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 1, 15)));
        store.Add(bobActive, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 10), FactStoreFullDate(2024, 1, 31)));

        (string Name, DateTimeOffset EvalTime, string[] WantActive)[] tests =
        [
            ("Jan 5: only Alice active", FactStoreFullDate(2024, 1, 5), ["/alice"]),
            ("Jan 12: both active", FactStoreFullDate(2024, 1, 12), ["/alice", "/bob"]),
            ("Jan 20: only Bob active", FactStoreFullDate(2024, 1, 20), ["/bob"]),
            ("Feb 1: no one active", FactStoreFullDate(2024, 2, 1), []),
        ];

        foreach ((string name, DateTimeOffset evalTime, string[] wantActive) in tests)
        {
            var te = new TemporalEvaluator(store, evalTime);
            Atom query = FactStoreFullAtom("active", new Variable("X"));
            var tl = new TemporalLiteral(query, null, null);

            List<MangleUnionFind> solutions = te.EvalTemporalLiteral(tl, MangleUnionFind.New());

            var gotActive = new List<string>();
            foreach (MangleUnionFind sol in solutions)
            {
                if (sol.Get(new Variable("X")) is Constant c)
                {
                    gotActive.Add(c.Symbol);
                }
            }

            Assert.Equal(wantActive.Length, gotActive.Count);
        }
    }

    [Fact]
    public void IntegrationDiamondMinusQuery()
    {
        var store = new TemporalStore();

        Atom onLeave = FactStoreFullAtom("on_leave", Constant.Name("/alice"));
        store.Add(onLeave, FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 5), FactStoreFullDate(2024, 1, 10)));

        (string Name, DateTimeOffset EvalTime, int LookbackDays, bool WantMatch)[] tests =
        [
            ("Jan 15: within 30 day lookback", FactStoreFullDate(2024, 1, 15), 30, true),
            ("Jan 15: within 10 day lookback (barely)", FactStoreFullDate(2024, 1, 15), 10, true),
            ("Jan 15: 3 day lookback misses it", FactStoreFullDate(2024, 1, 15), 3, false),
            ("Feb 15: 30 day lookback misses it", FactStoreFullDate(2024, 2, 15), 30, false),
        ];

        foreach ((string name, DateTimeOffset evalTime, int lookbackDays, bool wantMatch) in tests)
        {
            var te = new TemporalEvaluator(store, evalTime);

            Atom query = FactStoreFullAtom("on_leave", Constant.Name("/alice"));
            var op = new TemporalOperator(
                TemporalOperatorType.DiamondMinus,
                new Interval(
                    TemporalBound.FromDuration(TimeSpan.Zero),
                    TemporalBound.FromDuration(TimeSpan.FromDays(lookbackDays))));
            var tl = new TemporalLiteral(query, op, null);

            List<MangleUnionFind> solutions = te.EvalTemporalLiteral(tl, MangleUnionFind.New());
            Assert.Equal(wantMatch, solutions.Count > 0);
        }
    }

    [Fact]
    public void IntegrationBoxMinusQuery()
    {
        var store = new TemporalStore();

        Atom employed = FactStoreFullAtom("employed", Constant.Name("/alice"));
        store.Add(employed, FactStoreFullDateInterval(
            FactStoreFullDate(2023, 1, 1), FactStoreFullDate(2024, 12, 31)));

        (string Name, DateTimeOffset EvalTime, int LookbackDays, bool WantMatch)[] tests =
        [
            ("Mid-2024: employed continuously for last 365 days",
                FactStoreFullDate(2024, 6, 15), 365, true),
            ("Early 2023: employed continuously for last 30 days",
                FactStoreFullDate(2023, 2, 15), 30, true),
            ("Early 2023: NOT employed continuously for last 365 days",
                FactStoreFullDate(2023, 2, 15), 365, false),
        ];

        foreach ((string name, DateTimeOffset evalTime, int lookbackDays, bool wantMatch) in tests)
        {
            var te = new TemporalEvaluator(store, evalTime);

            Atom query = FactStoreFullAtom("employed", Constant.Name("/alice"));
            var op = new TemporalOperator(
                TemporalOperatorType.BoxMinus,
                new Interval(
                    TemporalBound.FromDuration(TimeSpan.Zero),
                    TemporalBound.FromDuration(TimeSpan.FromDays(lookbackDays))));
            var tl = new TemporalLiteral(query, op, null);

            List<MangleUnionFind> solutions = te.EvalTemporalLiteral(tl, MangleUnionFind.New());
            Assert.Equal(wantMatch, solutions.Count > 0);
        }
    }

    [Fact]
    public void IntegrationEternalFacts()
    {
        var store = new TemporalStore();
        Atom admin = FactStoreFullAtom("admin", Constant.Name("/root"));
        store.AddEternal(admin);

        (string Name, DateTimeOffset EvalTime, bool WantMatch)[] tests =
        [
            ("Past: eternal fact is valid", FactStoreFullDate(1990, 1, 1), true),
            ("Present: eternal fact is valid", FactStoreFullDate(2024, 1, 1), true),
            ("Future: eternal fact is valid", FactStoreFullDate(2100, 1, 1), true),
        ];

        foreach ((string name, DateTimeOffset evalTime, bool wantMatch) in tests)
        {
            var te = new TemporalEvaluator(store, evalTime);
            Atom query = FactStoreFullAtom("admin", Constant.Name("/root"));
            var tl = new TemporalLiteral(query, null, null);

            List<MangleUnionFind> solutions = te.EvalTemporalLiteral(tl, MangleUnionFind.New());
            Assert.Equal(wantMatch, solutions.Count > 0);
        }
    }

    private static Constant FactStoreFullIntervalToConstant(Interval interval) =>
        Constant.Pair(
            Constant.Number(IntervalTree.GetStartTime(interval)),
            Constant.Number(IntervalTree.GetEndTime(interval)));

    [Fact]
    public void IntegrationIntervalFunctions()
    {
        const string program = """
            # Extract interval components
            Decl status(X) temporal.
            """;
        P.Unit(program);

        Interval interval = FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 12, 31));
        Constant intervalConst = FactStoreFullIntervalToConstant(interval);
        Assert.Equal(ConstantType.PairShape, intervalConst.Type);
    }

    [Fact]
    public void IntegrationBackwardCompatibility()
    {
        string[] programs =
        [
            """
            node(/a).
            node(/b).
            edge(/a, /b).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """,
            """
            all(/a).
            all(/b).
            excluded(/a).
            included(X) :- all(X), !excluded(X).
            """,
            """
            item(1).
            item(2).
            item(3).
            total(N) :- item(X) |> do fn:group_by(), let N = fn:count().
            """,
            """
            age(/alice, 30).
            age(/bob, 25).
            adult(Name) :- age(Name, Age), Age >= 18.
            """,
        ];

        foreach (string program in programs)
        {
            SourceUnit unit = P.Unit(program);
            foreach (Clause clause in unit.Clauses)
            {
                if (clause.HeadTime is { } ht)
                {
                    Assert.True(ht.IsEternal, $"unexpected temporal annotation: {ht}");
                }
            }
        }
    }

    [Fact]
    public void IntegrationNowKeyword()
    {
        string[] programs =
        [
            "active(/alice)@[2024-01-01, now].",
            "logged_in(/bob)@[now].",
        ];

        foreach (string program in programs)
        {
            SourceUnit unit = P.Unit(program);
            Assert.Single(unit.Clauses);

            Clause clause = unit.Clauses[0];
            Assert.NotNull(clause.HeadTime);
            Interval headTime = clause.HeadTime!.Value;
            bool hasNow = headTime.Start.Type == TemporalBoundType.NowBound ||
                          headTime.End.Type == TemporalBoundType.NowBound;
            Assert.True(hasNow, $"Expected 'now' bound in interval, got {headTime}");
        }
    }

    [Fact]
    public void IntegrationTemporalCoalesce()
    {
        var store = new TemporalStore();
        Constant status = Constant.Name("/active");

        store.Add(FactStoreFullAtom("status", status), FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 1), FactStoreFullDate(2024, 1, 15)));
        store.Add(FactStoreFullAtom("status", status), FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 10), FactStoreFullDate(2024, 1, 25)));
        store.Add(FactStoreFullAtom("status", status), FactStoreFullDateInterval(
            FactStoreFullDate(2024, 1, 20), FactStoreFullDate(2024, 1, 31)));

        store.Coalesce(new PredicateSym("status", 1));

        int factCount = 0;
        foreach (TemporalFact tf in store.GetAllFacts(FactStoreFullAtom("status", status)))
        {
            factCount++;
            Assert.Equal(FactStoreFullDate(2024, 1, 1), tf.Interval.Start.Time());
            Assert.Equal(FactStoreFullDate(2024, 1, 31), tf.Interval.End.Time());
        }
        Assert.Equal(1, factCount);
    }

    [Fact]
    public void IntegrationDurationBoundScenarios()
    {
        DateTimeOffset refTime = FactStoreFullUtc(2024, 1, 20, 12, 0, 0);

        (string Name, string[] Decls, string[] Facts, string[] Rules, string Query, string[] Want)[] tests =
        [
            (
                "diamond minus - within last 7 days",
                ["Decl event(Action) temporal."],
                ["event(/login) @[2024-01-15T10:00:00Z].", "event(/logout) @[2024-01-10T10:00:00Z]."],
                ["recent(Action) :- <-[0s, 7d] event(Action)."],
                "recent(X)",
                ["recent(/login)"]
            ),
            (
                "box minus - active for all of last 24 hours",
                ["Decl active(S) temporal."],
                ["active(/srv1) @[2024-01-19T00:00:00Z, 2024-01-21T00:00:00Z].",
                 "active(/srv2) @[2024-01-20T00:00:00Z, 2024-01-20T06:00:00Z]."],
                ["stable(S) :- [-[0s, 24h] active(S)."],
                "stable(X)",
                ["stable(/srv1)"]
            ),
            (
                "diamond plus - upcoming maintenance in next 2 days",
                ["Decl maint(N) temporal."],
                ["maint(/node1) @[2024-01-21T10:00:00Z].", "maint(/node2) @[2024-01-25T10:00:00Z]."],
                ["warn(N) :- <+[0s, 2d] maint(N)."],
                "warn(X)",
                ["warn(/node1)"]
            ),
            (
                "box plus - reserved for next 1 hour",
                ["Decl reserved(C) temporal."],
                ["reserved(/cpu1) @[2024-01-20T12:00:00Z, 2024-01-20T14:00:00Z].",
                 "reserved(/cpu2) @[2024-01-20T12:00:00Z, 2024-01-20T12:30:00Z]."],
                ["unavailable(C) :- [+[0s, 1h] reserved(C)."],
                "unavailable(X)",
                ["unavailable(/cpu1)"]
            ),
            (
                "temporal recursion - reachability",
                ["Decl reachable(X, Y) temporal.", "Decl link(X, Y) temporal."],
                ["link(/a, /b)@[2024-01-01].", "link(/b, /c)@[2024-01-01].", "link(/c, /d)@[2024-01-02]."],
                ["reachable(X, Y)@[T] :- link(X, Y)@[T].",
                 "reachable(X, Z)@[T] :- reachable(X, Y)@[T], link(Y, Z)@[T]."],
                "reachable(X, Y)",
                ["reachable(/a,/b)", "reachable(/b,/c)", "reachable(/a,/c)", "reachable(/c,/d)"]
            ),
            (
                "mixing duration and now - recent session starting after Jan 18",
                ["Decl session(U) temporal."],
                ["session(/user1) @[2024-01-19T10:00:00Z, 2024-01-20T13:00:00Z].",
                 "session(/user2) @[2024-01-10T10:00:00Z, 2024-01-12T10:00:00Z]."],
                ["current_session(U) :- session(U) @[TStart, TEnd], LimitStart = fn:time:from_unix_nanos(1705536000000000000), LimitEnd = fn:time:from_unix_nanos(1705752000000000000), :time:ge(TStart, LimitStart), :time:ge(TEnd, LimitEnd)."],
                "current_session(X)",
                ["current_session(/user1)"]
            ),
        ];

        foreach ((string name, string[] decls, string[] facts, string[] rules, string query, string[] want) in tests)
        {
            var store = new TemporalStore();
            var allClauses = new List<Clause>();
            var allDecls = new List<Decl>();

            foreach (string d in decls)
            {
                SourceUnit unit = P.Unit(d);
                allDecls.AddRange(unit.Decls);
            }

            foreach (string f in facts)
            {
                SourceUnit unit = P.Unit(f);
                Clause clause = unit.Clauses[0];
                if (clause.HeadTime is null)
                {
                    store.AddEternal(clause.Head);
                }
                else
                {
                    store.Add(clause.Head, clause.HeadTime.Value);
                }
                allClauses.Add(clause);
            }

            foreach (string r in rules)
            {
                SourceUnit unit = P.Unit(r);
                allClauses.AddRange(unit.Clauses);
            }

            ProgramInfo programInfo = Analyzer.AnalyzeOneUnit(new SourceUnit(allDecls, allClauses));
            Enc.EvalProgram(programInfo, new TemporalFactStoreAdapter(store),
                Enc.WithTemporalStore(store), Enc.WithEvaluationTime(refTime));

            Atom queryAtom = P.ParseAtom(query);
            var got = store.GetAllFacts(queryAtom).Select(tf => tf.Atom.ToString()).ToList();
            got.Sort(StringComparer.Ordinal);
            var wantSorted = want.ToList();
            wantSorted.Sort(StringComparer.Ordinal);

            Assert.Equal(wantSorted.Count, got.Count);
            Assert.Equal(wantSorted, got);
        }
    }
}
