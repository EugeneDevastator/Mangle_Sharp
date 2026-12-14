using Mangle.Ast;
using Mangle.Factstore;

namespace Mangle.Provenance;

/// <summary>Emits proofs as facts and prints human-readable proof trees.</summary>
public static class ProofFacts
{
    /// <summary>
    /// Writes the proof DAG into a fact store using the predicates
    /// <c>proves</c>, <c>uses_rule</c>, <c>premise</c>, <c>edb_leaf</c>,
    /// <c>absence_leaf</c>, <c>binding</c>, <c>rule_source</c>,
    /// <c>uses_transform</c>, and <c>group_key</c>.
    /// </summary>
    public static void EmitFacts(IReadOnlyList<ProofNode> proofs, IFactStore output)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Walk(ProofNode? n)
        {
            if (n is null || !seen.Add(n.ID))
            {
                return;
            }
            Constant pid = Constant.Name(n.ID);
            Constant factList = AtomAsList(n.Fact);

            switch (n.Kind)
            {
                case ProofKind.EDB:
                    output.Add(Atom.New("edb_leaf", pid, factList));
                    output.Add(Atom.New("proves", pid, factList));
                    break;
                case ProofKind.Absence:
                    output.Add(Atom.New("absence_leaf", pid, factList));
                    break;
                case ProofKind.Derived:
                case ProofKind.LetRow:
                case ProofKind.DoAggregate:
                {
                    output.Add(Atom.New("proves", pid, factList));
                    Constant rid = Constant.Name(n.RuleID);
                    output.Add(Atom.New("uses_rule", pid, rid));
                    if (n.Rule is not null)
                    {
                        output.Add(Atom.New("rule_source", rid, Constant.String(n.Rule.ToString() ?? string.Empty)));
                    }
                    foreach (Binding b in n.Bindings)
                    {
                        output.Add(Atom.New("binding", pid, Constant.String(b.Var.Symbol), b.Value));
                    }
                    if (n.TransformText.Length != 0)
                    {
                        output.Add(Atom.New("uses_transform", pid, Constant.String(n.TransformText)));
                    }
                    for (int i = 0; i < n.GroupKey.Count; i++)
                    {
                        output.Add(Atom.New("group_key", pid, Constant.Number(i), n.GroupKey[i]));
                    }
                    for (int i = 0; i < n.Premises.Count; i++)
                    {
                        ProofNode sub = n.Premises[i];
                        Constant subId = Constant.Name(sub.ID);
                        output.Add(Atom.New("premise", pid, Constant.Number(i), subId));
                        Walk(sub);
                    }
                    break;
                }
            }
        }
        foreach (ProofNode p in proofs)
        {
            Walk(p);
        }
    }

    /// <summary>Encodes foo(a, b) as <c>[/foo, a, b]</c>.</summary>
    public static Constant AtomAsList(Atom a)
    {
        string predSym = a.Predicate.Symbol ?? string.Empty;
        if (!predSym.StartsWith('/'))
        {
            predSym = "/" + predSym;
        }
        Constant predName = Constant.TryName(predSym, out Constant? name) ? name! : Constant.String(predSym);
        var items = new List<Constant>(a.Args.Count + 1) { predName };
        foreach (BaseTerm arg in a.Args)
        {
            items.Add(arg is Constant c ? c : Constant.String(arg.ToString() ?? string.Empty));
        }
        return Constant.List(items);
    }

    /// <summary>Prints a human-readable proof tree. Shared sub-proofs are printed once.</summary>
    public static void Print(TextWriter writer, IReadOnlyList<ProofNode> proofs)
    {
        var printed = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < proofs.Count; i++)
        {
            if (i > 0)
            {
                writer.WriteLine();
            }
            writer.WriteLine($"proof {i + 1} of {proofs.Count}:");
            PrintNode(writer, proofs[i], "  ", printed);
        }
    }

    private static void PrintNode(TextWriter writer, ProofNode? n, string indent, HashSet<string> printed)
    {
        if (n is null)
        {
            return;
        }
        string tag = n.Partial ? " [partial]" : string.Empty;
        writer.WriteLine($"{indent}{n.Fact}  ({n.ID}){tag}");
        if (!printed.Add(n.ID))
        {
            writer.WriteLine($"{indent}  ... see {n.ID}");
            return;
        }

        switch (n.Kind)
        {
            case ProofKind.EDB:
                writer.WriteLine($"{indent}  [EDB]");
                break;
            case ProofKind.Absence:
                writer.WriteLine($"{indent}  [absent: !{n.Fact}]");
                break;
            case ProofKind.LetRow:
            case ProofKind.DoAggregate:
            case ProofKind.Derived:
            {
                string ruleStr = n.Rule?.ToString() ?? string.Empty;
                writer.WriteLine($"{indent}  by rule {n.RuleID}:  {ruleStr}");
                if (n.Bindings.Count > 0)
                {
                    writer.WriteLine($"{indent}  with {string.Join(", ", n.Bindings.Select(b => $"{b.Var.Symbol}={b.Value}"))}");
                }
                if (n.TransformText.Length != 0)
                {
                    writer.WriteLine($"{indent}  transform: {n.TransformText}");
                }
                if (n.GroupKey.Count > 0)
                {
                    writer.WriteLine($"{indent}  group key: ({string.Join(", ", n.GroupKey)})");
                }
                if (n.Premises.Count > 0)
                {
                    string label = n.Kind == ProofKind.DoAggregate ? "input facts" : "premises";
                    writer.WriteLine($"{indent}  {label}:");
                    foreach (ProofNode sub in n.Premises)
                    {
                        PrintNode(writer, sub, indent + "    ", printed);
                    }
                }
                break;
            }
        }
    }
}
