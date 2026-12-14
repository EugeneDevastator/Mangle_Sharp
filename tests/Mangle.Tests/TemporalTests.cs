using Mangle.Ast;
using Mangle.Factstore;
using Xunit;

namespace Mangle.Tests;

public class TemporalTests
{
    private static Interval I(long start, long end) =>
        new(new TemporalBound(TemporalBoundType.TimestampBound, start),
            new TemporalBound(TemporalBoundType.TimestampBound, end));

    private static Atom A(string pred, params BaseTerm[] args) => new(new PredicateSym(pred, args.Length), args);

    [Fact]
    public void IntervalTreeInsert()
    {
        var tree = IntervalTree.New();
        Interval i1 = I(100, 200);
        Interval i2 = I(150, 250);
        Interval i3 = I(50, 75);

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
        tree.Insert(I(100, 200));
        tree.Insert(I(150, 250));
        tree.Insert(I(50, 75));
        tree.Insert(I(300, 400));

        (long Time, int Want)[] tests =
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
        foreach ((long time, int want) in tests)
        {
            Assert.Equal(want, tree.QueryPoint(time).Count());
        }
    }

    [Fact]
    public void IntervalTreeQueryRange()
    {
        var tree = IntervalTree.New();
        tree.Insert(I(100, 200));
        tree.Insert(I(150, 250));
        tree.Insert(I(50, 75));
        tree.Insert(I(300, 400));

        (long Start, long End, int Want)[] tests =
        [
            (0, 40, 0),
            (60, 70, 1),
            (175, 180, 2),
            (100, 250, 2),
            (275, 290, 0),
            (350, 375, 1),
            (0, 500, 4),
        ];
        foreach ((long start, long end, int want) in tests)
        {
            Assert.Equal(want, tree.QueryRange(start, end).Count());
        }
    }

    [Fact]
    public void IntervalTreeMany()
    {
        var tree = IntervalTree.New();
        for (long i = 0; i < 100; i++)
        {
            tree.Insert(I(i * 10, i * 10 + 5));
        }
        Assert.Equal(100, tree.Size);
        Assert.Equal(100, tree.All().Count());
        Assert.Single(tree.QueryPoint(105));
    }

    [Fact]
    public void TemporalStoreAdd()
    {
        var store = new TemporalStore();
        Atom atom = A("employed", Constant.Name("/alice"));
        Interval interval = I(1000, 2000);

        Assert.True(store.Add(atom, interval));
        Assert.False(store.Add(atom, interval));
        Assert.True(store.Add(atom, I(3000, 4000)));
        Assert.Equal(2, store.EstimateFactCount());
        Assert.True(store.ContainsAt(atom, DateTimeOffset.UnixEpoch.AddTicks(15)));
        Assert.False(store.ContainsAt(atom, DateTimeOffset.UnixEpoch.AddTicks(25)));
    }

    [Fact]
    public void TemporalStoreAddEternal()
    {
        var store = new TemporalStore();
        Atom atom = A("alive", Constant.Name("/alice"));
        Assert.True(store.AddEternal(atom));
        foreach (long time in new long[] { 0, 1_000_000_000, 10_000_000_000 })
        {
            Assert.True(store.ContainsAt(atom, DateTimeOffset.UnixEpoch.AddTicks(time / 100)));
        }
    }

    [Fact]
    public void TemporalStoreIntervalLimit()
    {
        var store = new TemporalStore(2);
        Atom atom = A("foo", Constant.Name("/x"));
        Assert.True(store.Add(atom, I(0, 10)));
        Assert.True(store.Add(atom, I(20, 30)));
        Assert.Throws<MangleException>(() => store.Add(atom, I(40, 50)));

        var unlimited = new TemporalStore(-1);
        for (long i = 0; i < 20; i++)
        {
            Assert.True(unlimited.Add(atom, I(i * 10, i * 10 + 5)));
        }
        Assert.Equal(20, unlimited.EstimateFactCount());
    }

    [Fact]
    public void TemporalStoreGetFactsAtAndDuring()
    {
        var store = new TemporalStore();
        Atom alice = A("employed", Constant.Name("/alice"));
        Atom bob = A("employed", Constant.Name("/bob"));
        store.Add(alice, I(1000, 2000));
        store.Add(bob, I(1500, 2500));

        Assert.Equal(0, store.GetFactsAt(A("employed", new Variable("X")), DateTimeOffset.UnixEpoch.AddTicks(5)).Count());
        Assert.Equal(1, store.GetFactsAt(A("employed", new Variable("X")), DateTimeOffset.UnixEpoch.AddTicks(10)).Count());
        Assert.Equal(2, store.GetFactsAt(A("employed", new Variable("X")), DateTimeOffset.UnixEpoch.AddTicks(17)).Count());
        Assert.Equal(1, store.GetFactsAt(A("employed", Constant.Name("/bob")), DateTimeOffset.UnixEpoch.AddTicks(22)).Count());

        Assert.Equal(0, store.GetFactsDuring(A("employed", new Variable("X")), I(0, 500)).Count());
        Assert.Equal(1, store.GetFactsDuring(A("employed", new Variable("X")), I(500, 1200)).Count());
        Assert.Equal(2, store.GetFactsDuring(A("employed", new Variable("X")), I(1000, 2000)).Count());
    }

    [Fact]
    public void TemporalStoreCoalesce()
    {
        var store = new TemporalStore();
        Atom atom = A("foo", Constant.Name("/x"));
        store.Add(atom, I(0, 100));
        store.Add(atom, I(100, 200));
        store.Add(atom, I(150, 300));
        Assert.Equal(3, store.EstimateFactCount());

        store.Coalesce(atom.Predicate);
        Assert.Equal(1, store.EstimateFactCount());
        Interval result = store.GetAllFacts(atom).Single().Interval;
        Assert.Equal(0, result.Start.Timestamp);
        Assert.Equal(300, result.End.Timestamp);
    }

    [Fact]
    public void TemporalStoreCoalesceAdjacent()
    {
        var store = new TemporalStore();
        Atom atom = A("foo", Constant.Name("/x"));
        store.Add(atom, I(0, 100));
        store.Add(atom, I(101, 200));
        store.Coalesce(atom.Predicate);
        Assert.Equal(1, store.EstimateFactCount());
        Interval result = store.GetAllFacts(atom).Single().Interval;
        Assert.Equal(0, result.Start.Timestamp);
        Assert.Equal(200, result.End.Timestamp);
    }

    [Fact]
    public void TemporalStoreCoalesceNonOverlapping()
    {
        var store = new TemporalStore();
        Atom atom = A("foo", Constant.Name("/x"));
        store.Add(atom, I(0, 100));
        store.Add(atom, I(200, 300));
        store.Coalesce(atom.Predicate);
        Assert.Equal(2, store.EstimateFactCount());
    }

    [Fact]
    public void AdapterExposesFacts()
    {
        var store = new TemporalStore();
        store.Add(A("employed", Constant.Name("/alice")), I(1000, 2000));
        store.Add(A("employed", Constant.Name("/bob")), I(3000, 4000));

        var adapter = new TemporalFactStoreAdapter(store);
        Assert.Equal(2, adapter.GetFacts(A("employed", new Variable("X"))).Count());

        var at = TemporalFactStoreAdapter.NewAt(store, DateTimeOffset.UnixEpoch.AddTicks(15));
        Assert.Single(at.GetFacts(A("employed", new Variable("X"))));

        Assert.True(adapter.Add(A("new", Constant.Name("/fact"))));
        Assert.True(store.ContainsAt(A("new", Constant.Name("/fact")), DateTimeOffset.UnixEpoch));
    }
}
