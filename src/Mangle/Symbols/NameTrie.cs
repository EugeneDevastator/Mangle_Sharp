using System.Text;
using Mangle.Ast;

namespace Mangle.Symbols;

/// <summary>A trie of name-constant prefixes used as type expressions.</summary>
public sealed class NameTrie
{
    private sealed class Node
    {
        public readonly Dictionary<string, Node> Next = new(StringComparer.Ordinal);
        public bool End;
    }

    private readonly Node _root = new();

    public static NameTrie New() => new();

    /// <summary>Traverses a type expression and extracts name constants.</summary>
    public void Collect(BaseTerm typeExpr)
    {
        switch (typeExpr)
        {
            case Constant c:
                if (TypeExprs.IsBaseTypeExpression(c))
                {
                    return;
                }
                if (c.Type == ConstantType.NameType)
                {
                    Add(c.Symbol[1..].Split('/'));
                }
                return;
            case ApplyFn f:
                if (f.Function.Symbol == Symbols.TaggedUnionType.Symbol && f.Args.Count >= 3)
                {
                    // Only collect names from variant struct types, not tags.
                    for (int i = 2; i < f.Args.Count; i += 2)
                    {
                        Collect(f.Args[i]);
                    }
                }
                else
                {
                    foreach (BaseTerm arg in f.Args)
                    {
                        Collect(arg);
                    }
                }
                return;
        }
    }

    /// <summary>Adds a name-part sequence to the trie.</summary>
    public NameTrie Add(IReadOnlyList<string> parts)
    {
        Node m = _root;
        foreach (string p in parts)
        {
            if (!m.Next.TryGetValue(p, out Node? next))
            {
                next = new Node();
                m.Next[p] = next;
            }
            m = next;
        }
        m.End = true;
        return this;
    }

    /// <summary>True if the part sequence is contained.</summary>
    public bool Contains(IReadOnlyList<string> parts)
    {
        Node m = _root;
        foreach (string p in parts)
        {
            if (!m.Next.TryGetValue(p, out Node? next))
            {
                return false;
            }
            m = next;
        }
        return m.End;
    }

    /// <summary>Returns the longest prefix of a name constant contained in the trie.</summary>
    public Constant PrefixName(string symName)
    {
        string[] parts = symName.Split('/');
        if (parts.Length == 1)
        {
            return Constant.NameBound;
        }
        int index = LongestPrefix(parts.Skip(1).ToList());
        if (index == -1)
        {
            return Constant.NameBound;
        }
        int prefixStrLen = index + 1;
        for (int i = 0; i <= index; i++)
        {
            prefixStrLen += parts[i + 1].Length;
        }
        return Constant.TryName(symName[..prefixStrLen], out Constant? node) ? node! : Constant.NameBound;
    }

    /// <summary>Returns the index of the last element of the longest prefix, or -1.</summary>
    public int LongestPrefix(IReadOnlyList<string> parts)
    {
        int last = -1;
        Node current = _root;
        int i = -1;
        foreach (string p in parts)
        {
            if (current.End)
            {
                last = i;
            }
            if (!current.Next.TryGetValue(p, out Node? next))
            {
                break;
            }
            current = next;
            i++;
        }
        return last;
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append('{');
        foreach ((string k, Node v) in _root.Next)
        {
            sb.Append(k).Append("=>").Append(v).Append(' ');
        }
        sb.Append("} ");
        if (_root.End)
        {
            sb.Append("(end)");
        }
        return sb.ToString();
    }
}
