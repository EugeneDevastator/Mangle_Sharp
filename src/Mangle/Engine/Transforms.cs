using System.Text;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Functional;
using Mangle.Symbols;

namespace Mangle.Engine;

/// <summary>Which kind of transform produced an output fact.</summary>
public enum TransformKind
{
    Let,
    Do,
}

/// <summary>Emission callback for transform evaluation.</summary>
public delegate bool TransformEmit(
    Atom output, TransformKind kind, IReadOnlyList<Constant>? groupKey, IReadOnlyList<Atom>? inputFacts);

/// <summary>Evaluation of let- and do-transforms.</summary>
public static class Transforms
{
    public static void EvalTransform(Atom head, Transform transform, IReadOnlyList<ConstSubstList> input, Func<Atom, bool> emit) =>
        EvalTransformWithInputFacts(head, transform, input, null,
            (outAtom, _, _, _) => emit(outAtom));

    public static void EvalTransformWithInputFacts(
        Atom head,
        Transform transform,
        IReadOnlyList<ConstSubstList> input,
        IReadOnlyList<Atom>? inputFacts,
        TransformEmit emit)
    {
        if (transform.IsLetTransform())
        {
            EvalLet(head, transform, input, emit);
            return;
        }
        EvalDo(head, transform, input, inputFacts, emit);
    }

    private static void EvalLet(Atom head, Transform transform, IReadOnlyList<ConstSubstList> rows, TransformEmit emit)
    {
        foreach (ConstSubstList init in rows)
        {
            ConstSubstList subst = init;
            foreach (TransformStmt stmt in transform.Statements)
            {
                Constant con = Mangle.Functional.Eval.EvalApplyFn(stmt.Fn, subst);
                subst = subst.Extend(stmt.Var!.Value, con);
            }
            emit((Atom)head.ApplySubst(subst), TransformKind.Let, null, null);
        }
    }

    private sealed class Grouped
    {
        public required List<Constant> Key;
        public List<ConstSubstList> Values = [];
        public List<int> Indices = [];
    }

    private static string GroupKeyString(IReadOnlyList<Constant> keys)
    {
        var sb = new StringBuilder();
        foreach (Constant k in keys)
        {
            string s = k.ToString() ?? string.Empty;
            sb.Append(s.Length).Append(':').Append(s).Append('|');
        }
        return sb.ToString();
    }

    private static void EvalDo(
        Atom head,
        Transform transform,
        IReadOnlyList<ConstSubstList> input,
        IReadOnlyList<Atom>? inputFacts,
        TransformEmit emit)
    {
        TransformStmt doStmt = transform.Statements[0];
        if (doStmt.Fn.Function.Symbol != Symbols.Symbols.GroupBy.Symbol)
        {
            return;
        }
        var keyToGroup = new Dictionary<string, Grouped>(StringComparer.Ordinal);
        for (int idx = 0; idx < input.Count; idx++)
        {
            ConstSubstList subst = input[idx];
            var key = new List<Constant>(doStmt.Fn.Args.Count);
            foreach (BaseTerm v in doStmt.Fn.Args)
            {
                key.Add((Constant)subst.Get(((Variable)v))!);
            }
            string h = GroupKeyString(key);
            if (!keyToGroup.TryGetValue(h, out Grouped? group))
            {
                group = new Grouped { Key = key };
                keyToGroup[h] = group;
            }
            group.Values.Add(subst);
            group.Indices.Add(idx);
        }

        foreach (Grouped group in keyToGroup.Values)
        {
            var subst = new ConstSubstList();
            for (int i = 0; i < group.Key.Count; i++)
            {
                subst = subst.Extend((Variable)doStmt.Fn.Args[i], group.Key[i]);
            }
            foreach (TransformStmt stmt in transform.Statements.Skip(1))
            {
                Constant con = Builtin.Builtin.IsReducerFunction(stmt.Fn.Function)
                    ? Mangle.Functional.Eval.EvalReduceFn(stmt.Fn, group.Values)
                    : Mangle.Functional.Eval.EvalApplyFn(stmt.Fn, subst);
                subst = subst.Extend(stmt.Var!.Value, con);
            }
            IReadOnlyList<Atom>? groupFacts = null;
            if (inputFacts is not null)
            {
                var facts = new List<Atom>(group.Indices.Count);
                foreach (int idx in group.Indices)
                {
                    facts.Add(inputFacts[idx]);
                }
                groupFacts = facts;
            }
            emit((Atom)head.ApplySubst(subst), TransformKind.Do, group.Key, groupFacts);
        }
    }
}
