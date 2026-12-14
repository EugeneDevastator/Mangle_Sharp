using Mangle.Ast;

namespace Mangle.Factstore;

/// <summary>An AVL-based augmented interval tree.</summary>
public sealed class IntervalTree
{
    private sealed class TreeNode
    {
        public required Interval Interval;
        public long MaxEnd;
        public int Height;
        public TreeNode? Left;
        public TreeNode? Right;
    }

    private TreeNode? _root;
    private int _size;

    public static IntervalTree New() => new();

    public int Size => _size;

    public void Clear()
    {
        _root = null;
        _size = 0;
    }

    /// <summary>Adds an interval, returning false when it was already present.</summary>
    public bool Insert(Interval interval)
    {
        if (Contains(interval))
        {
            return false;
        }
        _root = Insert(_root, interval);
        _size++;
        return true;
    }

    public bool Contains(Interval interval) => FindExact(_root, interval);

    private TreeNode Insert(TreeNode? node, Interval interval)
    {
        if (node is null)
        {
            return new TreeNode
            {
                Interval = interval,
                MaxEnd = GetEndTime(interval),
                Height = 1,
            };
        }

        long start = GetStartTime(interval);
        long nodeStart = GetStartTime(node.Interval);
        if (start < nodeStart)
        {
            node.Left = Insert(node.Left, interval);
        }
        else
        {
            node.Right = Insert(node.Right, interval);
        }
        node.MaxEnd = Math.Max(node.MaxEnd, GetEndTime(interval));
        return Rebalance(node);
    }

    private bool FindExact(TreeNode? node, Interval interval)
    {
        if (node is null)
        {
            return false;
        }
        if (node.Interval.Equals(interval))
        {
            return true;
        }
        long start = GetStartTime(interval);
        long nodeStart = GetStartTime(node.Interval);
        if (start < nodeStart)
        {
            return FindExact(node.Left, interval);
        }
        if (FindExact(node.Right, interval))
        {
            return true;
        }
        if (start == nodeStart)
        {
            return FindExact(node.Left, interval);
        }
        return false;
    }

    /// <summary>Returns all intervals containing the given timestamp.</summary>
    public IEnumerable<Interval> QueryPoint(long timestamp)
    {
        foreach (Interval i in QueryPoint(_root, timestamp))
        {
            yield return i;
        }
    }

    private IEnumerable<Interval> QueryPoint(TreeNode? node, long timestamp)
    {
        if (node is null || node.MaxEnd < timestamp)
        {
            yield break;
        }
        foreach (Interval i in QueryPoint(node.Left, timestamp))
        {
            yield return i;
        }
        if (ContainsTimestamp(node.Interval, timestamp))
        {
            yield return node.Interval;
        }
        if (timestamp >= GetStartTime(node.Interval))
        {
            foreach (Interval i in QueryPoint(node.Right, timestamp))
            {
                yield return i;
            }
        }
    }

    /// <summary>Returns all intervals overlapping [start, end].</summary>
    public IEnumerable<Interval> QueryRange(long start, long end)
    {
        foreach (Interval i in QueryRange(_root, start, end))
        {
            yield return i;
        }
    }

    private IEnumerable<Interval> QueryRange(TreeNode? node, long start, long end)
    {
        if (node is null || node.MaxEnd < start)
        {
            yield break;
        }
        foreach (Interval i in QueryRange(node.Left, start, end))
        {
            yield return i;
        }
        long nodeStart = GetStartTime(node.Interval);
        long nodeEnd = GetEndTime(node.Interval);
        if (nodeStart <= end && start <= nodeEnd)
        {
            yield return node.Interval;
        }
        if (nodeStart <= end)
        {
            foreach (Interval i in QueryRange(node.Right, start, end))
            {
                yield return i;
            }
        }
    }

    /// <summary>Returns all intervals in in-order.</summary>
    public IEnumerable<Interval> All() => InOrder(_root);

    private static IEnumerable<Interval> InOrder(TreeNode? node)
    {
        if (node is null)
        {
            yield break;
        }
        foreach (Interval i in InOrder(node.Left))
        {
            yield return i;
        }
        yield return node.Interval;
        foreach (Interval i in InOrder(node.Right))
        {
            yield return i;
        }
    }

    /// <summary>Rebuilds the tree from a list of intervals.</summary>
    public void Rebuild(IEnumerable<Interval> intervals)
    {
        Clear();
        foreach (Interval interval in intervals)
        {
            Insert(interval);
        }
    }

    private static int Height(TreeNode? node) => node?.Height ?? 0;

    private static void UpdateHeight(TreeNode node) =>
        node.Height = 1 + Math.Max(Height(node.Left), Height(node.Right));

    private static int BalanceFactor(TreeNode? node) => node is null ? 0 : Height(node.Left) - Height(node.Right);

    private static void UpdateMaxEnd(TreeNode node)
    {
        node.MaxEnd = GetEndTime(node.Interval);
        if (node.Left is not null && node.Left.MaxEnd > node.MaxEnd)
        {
            node.MaxEnd = node.Left.MaxEnd;
        }
        if (node.Right is not null && node.Right.MaxEnd > node.MaxEnd)
        {
            node.MaxEnd = node.Right.MaxEnd;
        }
    }

    private static TreeNode RotateRight(TreeNode y)
    {
        TreeNode x = y.Left!;
        TreeNode? z = x.Right;
        x.Right = y;
        y.Left = z;
        UpdateHeight(y);
        UpdateMaxEnd(y);
        UpdateHeight(x);
        UpdateMaxEnd(x);
        return x;
    }

    private static TreeNode RotateLeft(TreeNode x)
    {
        TreeNode y = x.Right!;
        TreeNode? z = y.Left;
        y.Left = x;
        x.Right = z;
        UpdateHeight(x);
        UpdateMaxEnd(x);
        UpdateHeight(y);
        UpdateMaxEnd(y);
        return y;
    }

    private static TreeNode Rebalance(TreeNode node)
    {
        UpdateHeight(node);
        UpdateMaxEnd(node);
        int balance = BalanceFactor(node);
        if (balance > 1)
        {
            if (BalanceFactor(node.Left) < 0)
            {
                node.Left = RotateLeft(node.Left!);
            }
            return RotateRight(node);
        }
        if (balance < -1)
        {
            if (BalanceFactor(node.Right) > 0)
            {
                node.Right = RotateRight(node.Right!);
            }
            return RotateLeft(node);
        }
        return node;
    }

    /// <summary>Start time, with MinValue for negative infinity.</summary>
    public static long GetStartTime(Interval interval) => interval.Start.Type switch
    {
        TemporalBoundType.TimestampBound => interval.Start.Timestamp,
        TemporalBoundType.NegativeInfinityBound => long.MinValue,
        TemporalBoundType.PositiveInfinityBound => long.MaxValue,
        _ => 0,
    };

    /// <summary>End time, with MaxValue for positive infinity.</summary>
    public static long GetEndTime(Interval interval) => interval.End.Type switch
    {
        TemporalBoundType.TimestampBound => interval.End.Timestamp,
        TemporalBoundType.PositiveInfinityBound => long.MaxValue,
        TemporalBoundType.NegativeInfinityBound => long.MinValue,
        _ => 0,
    };

    private static bool ContainsTimestamp(Interval interval, long timestamp) =>
        GetStartTime(interval) <= timestamp && timestamp <= GetEndTime(interval);
}
