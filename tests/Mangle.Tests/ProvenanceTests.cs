using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.Provenance;
using Xunit;
using P = Mangle.Parse.Parser;
using Prov = Mangle.Provenance.Provenance;

namespace Mangle.Tests;

public class ProvenanceTests
{
    private sealed record Env(ProgramInfo Info, SimpleInMemoryStore Store);

    private static Env BuildAndEval(string source, IDerivationRecorder? recorder = null)
    {
        SourceUnit unit = P.Unit(source);
        ProgramInfo info = Analyzer.AnalyzeOneUnit(unit);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = info.EdbPredicates,
            IdbPredicates = info.IdbPredicates,
            Rules = info.Rules,
        });
        var store = new SimpleInMemoryStore();
        Mangle.Engine.Engine.EvalStratifiedProgramWithStats(info, strata, predToStratum, store,
            o => o.Recorder = recorder);
        return new Env(info, store);
    }

    [Fact]
    public void ExplainsSimpleDerivation()
    {
        Env env = BuildAndEval("""
            foo(/a). foo(/b).
            bar(X) :- foo(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, P.ParseAtom("bar(/a)"), new ExplainOptions());

        Assert.Single(proofs);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.Derived, p.Kind);
        Assert.StartsWith("/proof/", p.ID);
        Assert.StartsWith("/rule/", p.RuleID);
        Assert.NotNull(p.Rule);
        Assert.Single(p.Premises);
        Assert.Equal(ProofKind.EDB, p.Premises[0].Kind);
        Assert.Equal("foo(/a)", p.Premises[0].Fact.ToString());
    }

    [Fact]
    public void ExplainsEdbLeaf()
    {
        Env env = BuildAndEval("foo(/a).");
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, P.ParseAtom("foo(/a)"), null);
        Assert.Single(proofs);
        Assert.Equal(ProofKind.EDB, proofs[0].Kind);
        Assert.Equal("/proof/" + Prov.ContentHashHex("edb", "foo(/a)"), proofs[0].ID);
    }

    [Fact]
    public void NoProofAndNonGround()
    {
        Env env = BuildAndEval("foo(/a).");
        Assert.Throws<MangleException>(() => Prov.Explain(env.Info, env.Store, P.ParseAtom("foo(/b)"), null));
        Assert.Throws<MangleException>(() => Prov.Explain(env.Info, env.Store, P.ParseAtom("foo(X)"), null));
    }

    [Fact]
    public void MultipleDerivationsAreCapped()
    {
        Env env = BuildAndEval("""
            foo(/a).
            bar(/a) :- foo(/a).
            bar(X) :- foo(X).
            """);
        Assert.Single(Prov.Explain(env.Info, env.Store, P.ParseAtom("bar(/a)"), null));
        Assert.Equal(2, Prov.Explain(env.Info, env.Store, P.ParseAtom("bar(/a)"), new ExplainOptions { MaxProofs = 5 }).Count);
    }

    [Fact]
    public void RecursiveClosure()
    {
        Env env = BuildAndEval("""
            edge(/a, /b).
            edge(/b, /c).
            edge(/c, /d).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, P.ParseAtom("path(/a, /d)"), null);
        Assert.Single(proofs);
        ProofNode node = proofs[0];
        Assert.Equal(ProofKind.Derived, node.Kind);
        Assert.Equal(2, node.Premises.Count);
        Assert.Equal("edge(/a,/b)", node.Premises[0].Fact.ToString());
        Assert.Equal("path(/b,/d)", node.Premises[1].Fact.ToString());
        Assert.DoesNotContain(Cycle(node.Premises[1]), n => n.Fact.ToString() == "path(/a,/d)");
    }

    private static IEnumerable<ProofNode> Cycle(ProofNode n)
    {
        yield return n;
        foreach (ProofNode sub in n.Premises)
        {
            foreach (ProofNode x in Cycle(sub))
            {
                yield return x;
            }
        }
    }

    [Fact]
    public void NegationUsesAbsenceLeaf()
    {
        Env env = BuildAndEval("""
            foo(/a). foo(/b).
            bar(/a).
            notbar(X) :- foo(X), !bar(X).
            """);
        ProofNode proof = Prov.Explain(env.Info, env.Store, P.ParseAtom("notbar(/b)"), null)[0];
        Assert.Equal(2, proof.Premises.Count);
        Assert.Equal(ProofKind.EDB, proof.Premises[0].Kind);
        Assert.Equal(ProofKind.Absence, proof.Premises[1].Kind);
        Assert.Equal("bar(/b)", proof.Premises[1].Fact.ToString());
    }

    [Fact]
    public void PrintAndEmitFacts()
    {
        Env env = BuildAndEval("""
            foo(/a).
            bar(X) :- foo(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, P.ParseAtom("bar(/a)"), null);
        var writer = new StringWriter();
        ProofFacts.Print(writer, proofs);
        string text = writer.ToString();
        Assert.Contains("proof 1 of 1:", text);
        Assert.Contains("bar(/a)  (/proof/", text);
        Assert.Contains("[EDB]", text);
        Assert.Contains("by rule", text);

        var facts = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, facts);
        var preds = facts.ListPredicates().Select(p => p.Symbol).ToHashSet();
        Assert.Contains("proves", preds);
        Assert.Contains("uses_rule", preds);
        Assert.Contains("premise", preds);
        Assert.Contains("edb_leaf", preds);
        Assert.Contains("rule_source", preds);
        Assert.Contains("binding", preds);
        Assert.True(facts.Contains(Atom.New("edb_leaf",
            Constant.Name(proofs[0].Premises[0].ID), ProofFacts.AtomAsList(proofs[0].Premises[0].Fact))));
    }

    [Fact]
    public void FullProvenanceWithAggregation()
    {
        var recorder = new MemoryRecorder();
        Env env = BuildAndEval("""
            num(1). num(2). num(3).
            total(N) :- num(X) |> do fn:group_by(), let N = fn:sum(X).
            """, recorder);

        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            recorder, env.Store, P.ParseAtom("total(6)"), null);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.DoAggregate, p.Kind);
        Assert.NotEmpty(p.TransformText);
        Assert.Equal(3, p.Premises.Count);
        Assert.All(p.Premises, sub => Assert.Equal(ProofKind.EDB, sub.Kind));

        var writer = new StringWriter();
        ProofFacts.Print(writer, proofs);
        Assert.Contains("input facts:", writer.ToString());
        Assert.Contains("transform:", writer.ToString());
    }

    [Fact]
    public void FullProvenanceWithLetTransform()
    {
        var recorder = new MemoryRecorder();
        Env env = BuildAndEval("""
            num(1). num(2).
            next(X, Y) :- num(X) |> let Y = fn:plus(X, 1).
            """, recorder);

        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            recorder, env.Store, P.ParseAtom("next(1, 2)"), null);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.LetRow, p.Kind);
        Assert.Single(p.Premises);
        Assert.Equal("num(1)", p.Premises[0].Fact.ToString());
    }

    [Fact]
    public void FullProvenanceNoProof()
    {
        var recorder = new MemoryRecorder();
        Env env = BuildAndEval("foo(/a).", recorder);
        Assert.Throws<MangleException>(() => MemoryRecorder.BuildFromRecording(
            recorder, env.Store, P.ParseAtom("foo(/zzz)"), null));
    }

    [Fact]
    public void ContentIDsAreDeterministic()
    {
        Env env1 = BuildAndEval("foo(/a). bar(X) :- foo(X).");
        Env env2 = BuildAndEval("foo(/a). bar(X) :- foo(X).");
        string id1 = Prov.Explain(env1.Info, env1.Store, P.ParseAtom("bar(/a)"), null)[0].ID;
        string id2 = Prov.Explain(env2.Info, env2.Store, P.ParseAtom("bar(/a)"), null)[0].ID;
        Assert.Equal(id1, id2);
        Assert.Equal(39, id1.Length); // "/proof/" + 32 hex chars
    }
}
