using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.Provenance;
using Xunit;
using Interp = Mangle.Interpreter.Interpreter;
using JsonConv = Mangle.Json2Struct.Json2Struct;
using P = Mangle.Parse.Parser;
using Pkg = Mangle.Packages.Package;
using Prov = Mangle.Provenance.Provenance;

namespace Mangle.Tests;

/// <summary>
/// Ports of the Go test suites in provenance/provenance_test.go,
/// provenance/recorder_test.go, packages/packages_test.go,
/// interpreter/interpreter_test.go, interpreter/interpreter_temporal_test.go
/// and json2struct/json2struct_test.go.
/// </summary>
public class ProvenancePackagesInterpreterTests
{
    // ------------------------------------------------------------------
    // Provenance helpers
    // ------------------------------------------------------------------

    private sealed record PPIEnv(ProgramInfo Info, SimpleInMemoryStore Store, MemoryRecorder? Recorder);

    private static PPIEnv PPIBuildAndEval(string source, MemoryRecorder? recorder = null)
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
        return new PPIEnv(info, store, recorder);
    }

    private static Atom PPIMustAtom(string text) => P.ParseAtom(text);

    private static int PPIProofDepth(ProofNode? node, HashSet<string> seen)
    {
        if (node is null || !seen.Add(node.ID))
        {
            return 0;
        }
        int maxChild = 0;
        foreach (ProofNode sub in node.Premises)
        {
            maxChild = Math.Max(maxChild, PPIProofDepth(sub, seen));
        }
        return 1 + maxChild;
    }

    private static void PPICollectLeafFacts(ProofNode? node, HashSet<string> seen, HashSet<string> output)
    {
        if (node is null || !seen.Add(node.ID))
        {
            return;
        }
        if (node.Kind == ProofKind.EDB)
        {
            output.Add(node.Fact.ToString());
            return;
        }
        foreach (ProofNode sub in node.Premises)
        {
            PPICollectLeafFacts(sub, seen, output);
        }
    }

    private static string? PPIFindFact(ProofNode? node, string predicate)
    {
        if (node is null)
        {
            return null;
        }
        if (node.Fact.Predicate.Symbol == predicate)
        {
            return node.Fact.ToString();
        }
        foreach (ProofNode sub in node.Premises)
        {
            string? found = PPIFindFact(sub, predicate);
            if (found is not null)
            {
                return found;
            }
        }
        return null;
    }

    private static Dictionary<string, int> PPICountFacts(SimpleInMemoryStore store)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (PredicateSym pred in store.ListPredicates())
        {
            foreach (Atom fact in store.GetFacts(Atom.NewQuery(pred)))
            {
                counts[fact.Predicate.Symbol] = counts.GetValueOrDefault(fact.Predicate.Symbol) + 1;
            }
        }
        return counts;
    }

    // ------------------------------------------------------------------
    // provenance/provenance_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void PPIExplainSimpleDerivation()
    {
        PPIEnv env = PPIBuildAndEval("""
            bar(1).
            bar(2).
            baz(1).
            foo(X) :- bar(X), baz(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo(1)"), new ExplainOptions());

        Assert.Single(proofs);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.Derived, p.Kind);
        Assert.Equal(2, p.Premises.Count);
        foreach (ProofNode sub in p.Premises)
        {
            Assert.Equal(ProofKind.EDB, sub.Kind);
        }
        Assert.StartsWith("/proof/", p.ID);
        Assert.Equal("/proof/".Length + 32, p.ID.Length);
    }

    [Fact]
    public void PPIExplainNoProof()
    {
        PPIEnv env = PPIBuildAndEval("""
            bar(1).
            baz(1).
            foo(X) :- bar(X), baz(X).
            """);
        MangleException err = Assert.Throws<MangleException>(
            () => Prov.Explain(env.Info, env.Store, PPIMustAtom("foo(2)"), new ExplainOptions()));
        Assert.Same(Prov.ErrNoProof, err);
    }

    [Fact]
    public void PPIExplainNonGroundGoal()
    {
        PPIEnv env = PPIBuildAndEval("bar(1).");
        MangleException err = Assert.Throws<MangleException>(
            () => Prov.Explain(env.Info, env.Store, PPIMustAtom("bar(X)"), new ExplainOptions()));
        Assert.Same(Prov.ErrGoalNotGround, err);
    }

    [Fact]
    public void PPIExplainMultipleDerivations()
    {
        PPIEnv env = PPIBuildAndEval("""
            a(1).
            b(1).
            foo(X) :- a(X).
            foo(X) :- b(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo(1)"),
            new ExplainOptions { MaxProofs = 10 });

        Assert.Equal(2, proofs.Count);
        Assert.NotEqual(proofs[0].ID, proofs[1].ID);
        Assert.NotEqual(proofs[0].RuleID, proofs[1].RuleID);
    }

    [Fact]
    public void PPIExplainRecursiveClosure()
    {
        PPIEnv env = PPIBuildAndEval("""
            edge(1, 2).
            edge(2, 3).
            edge(3, 4).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("path(1, 4)"),
            new ExplainOptions { MaxDepth = 20 });

        Assert.NotEmpty(proofs);
        int depth = PPIProofDepth(proofs[0], []);
        Assert.True(depth >= 3, $"recursive proof depth = {depth}, want >= 3");
    }

    [Fact]
    public void PPIExplainCycleDetection()
    {
        PPIEnv env = PPIBuildAndEval("""
            base(1).
            p(X) :- base(X).
            p(X) :- q(X).
            q(X) :- p(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("p(1)"),
            new ExplainOptions { MaxProofs = 5 });

        Assert.NotEmpty(proofs);
    }

    [Fact]
    public void PPIContentHashDeterminism()
    {
        const string src = """
            bar(1).
            baz(1).
            foo(X) :- bar(X), baz(X).
            """;
        Atom goal = PPIMustAtom("foo(1)");

        string Run()
        {
            PPIEnv env = PPIBuildAndEval(src);
            return Prov.Explain(env.Info, env.Store, goal, new ExplainOptions())[0].ID;
        }

        string id1 = Run();
        string id2 = Run();
        Assert.Equal(id1, id2);
    }

    [Fact]
    public void PPISharedSubProofId()
    {
        PPIEnv env = PPIBuildAndEval("""
            bar(1).
            baz(1).
            qux(1).
            foo1(X) :- bar(X), baz(X).
            foo2(X) :- bar(X), qux(X).
            """);
        List<ProofNode> p1 = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo1(1)"), new ExplainOptions());
        List<ProofNode> p2 = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo2(1)"), new ExplainOptions());

        Assert.Equal(p1[0].Premises[0].ID, p2[0].Premises[0].ID);
    }

    [Fact]
    public void PPIEmitFactsSchema()
    {
        PPIEnv env = PPIBuildAndEval("""
            bar(1).
            baz(1).
            foo(X) :- bar(X), baz(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo(1)"), new ExplainOptions());
        var output = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, output);

        Dictionary<string, int> counts = PPICountFacts(output);
        var want = new Dictionary<string, int>
        {
            ["proves"] = 3,
            ["uses_rule"] = 1,
            ["rule_source"] = 1,
            ["premise"] = 2,
            ["binding"] = 1,
            ["edb_leaf"] = 2,
        };
        foreach ((string symbol, int expected) in want)
        {
            Assert.True(counts.GetValueOrDefault(symbol) == expected,
                $"predicate {symbol}: got {counts.GetValueOrDefault(symbol)} facts, want {expected}");
        }
    }

    [Fact]
    public void PPIEmitFactsAtomEncoding()
    {
        PPIEnv env = PPIBuildAndEval("bar(1).");
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("bar(1)"), new ExplainOptions());
        var output = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, output);

        Atom? found = null;
        foreach (PredicateSym pred in output.ListPredicates())
        {
            if (pred.Symbol != "proves")
            {
                continue;
            }
            foreach (Atom a in output.GetFacts(Atom.NewQuery(pred)))
            {
                found = a;
                Assert.IsType<Constant>(a.Args[1]);
                Assert.Equal("[/bar, 1]", a.Args[1].ToString());
            }
        }
        Assert.NotNull(found);
    }

    [Fact]
    public void PPIPrintOutput()
    {
        PPIEnv env = PPIBuildAndEval("""
            bar(1).
            baz(1).
            foo(X) :- bar(X), baz(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("foo(1)"), new ExplainOptions());
        var writer = new StringWriter();
        ProofFacts.Print(writer, proofs);
        string got = writer.ToString();

        foreach (string fragment in new[]
                 {
                     "foo(1)", "by rule /rule/", "with X=1", "premises:", "bar(1)", "baz(1)", "[EDB]",
                 })
        {
            Assert.Contains(fragment, got);
        }
    }

    [Fact]
    public void PPIMaxProofs()
    {
        PPIEnv env = PPIBuildAndEval("""
            a(1).
            b(1).
            c(1).
            foo(X) :- a(X).
            foo(X) :- b(X).
            foo(X) :- c(X).
            """);
        Atom goal = PPIMustAtom("foo(1)");
        foreach (int max in new[] { 1, 2, 3 })
        {
            List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, goal,
                new ExplainOptions { MaxProofs = max });
            Assert.True(proofs.Count == max, $"MaxProofs={max}: got {proofs.Count} proofs, want {max}");
        }
    }

    [Fact]
    public void PPIExplainStratifiedNegation()
    {
        PPIEnv env = PPIBuildAndEval("""
            node(1).
            node(2).
            node(3).
            reachable(1).
            reachable(2).
            unreachable(X) :- node(X), !reachable(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("unreachable(3)"),
            new ExplainOptions());

        Assert.Single(proofs);
        ProofNode p = proofs[0];
        Assert.False(p.Partial);
        Assert.Equal(2, p.Premises.Count);
        Assert.Equal(ProofKind.EDB, p.Premises[0].Kind);
        ProofNode absence = p.Premises[1];
        Assert.Equal(ProofKind.Absence, absence.Kind);
        Assert.Equal("reachable", absence.Fact.Predicate.Symbol);

        MangleException err = Assert.Throws<MangleException>(
            () => Prov.Explain(env.Info, env.Store, PPIMustAtom("unreachable(1)"), new ExplainOptions()));
        Assert.Same(Prov.ErrNoProof, err);
    }

    [Fact]
    public void PPIEmitFactsAbsenceLeaf()
    {
        PPIEnv env = PPIBuildAndEval("""
            node(1).
            reachable(1).
            node(2).
            unreachable(X) :- node(X), !reachable(X).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("unreachable(2)"),
            new ExplainOptions());
        var output = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, output);

        int absenceCount = 0;
        Constant? absenceId = null;
        foreach (PredicateSym pred in output.ListPredicates())
        {
            if (pred.Symbol != "absence_leaf")
            {
                continue;
            }
            foreach (Atom a in output.GetFacts(Atom.NewQuery(pred)))
            {
                absenceCount++;
                absenceId = (Constant)a.Args[0];
            }
        }
        Assert.Equal(1, absenceCount);
        Assert.NotNull(absenceId);

        int provesForAbsence = 0;
        foreach (PredicateSym pred in output.ListPredicates())
        {
            if (pred.Symbol != "proves")
            {
                continue;
            }
            foreach (Atom a in output.GetFacts(Atom.NewQuery(pred)))
            {
                if (a.Args[0].Equals(absenceId))
                {
                    provesForAbsence++;
                }
            }
        }
        Assert.Equal(0, provesForAbsence);
    }

    [Fact]
    public void PPIExplainShowcase()
    {
        PPIEnv env = PPIBuildAndEval("""
            edge(1, 2).
            edge(2, 3).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """);
        List<ProofNode> proofs = Prov.Explain(env.Info, env.Store, PPIMustAtom("path(1, 3)"),
            new ExplainOptions { MaxDepth = 10 });
        var writer = new StringWriter();
        ProofFacts.Print(writer, proofs);
        Assert.False(string.IsNullOrEmpty(writer.ToString()));
    }

    // ------------------------------------------------------------------
    // provenance/recorder_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void PPIFullModeMatchesSimpleOnDatalog()
    {
        const string source = """
            edge(1, 2).
            edge(2, 3).
            edge(3, 4).
            path(X, Y) :- edge(X, Y).
            path(X, Z) :- edge(X, Y), path(Y, Z).
            """;
        PPIEnv env = PPIBuildAndEval(source, new MemoryRecorder());
        Atom goal = PPIMustAtom("path(1, 4)");

        List<ProofNode> simple = Prov.Explain(env.Info, env.Store, goal, new ExplainOptions());
        List<ProofNode> full = MemoryRecorder.BuildFromRecording(env.Recorder!, env.Store, goal,
            new ExplainOptions());

        var simpleLeaves = new HashSet<string>();
        PPICollectLeafFacts(simple[0], [], simpleLeaves);
        var fullLeaves = new HashSet<string>();
        PPICollectLeafFacts(full[0], [], fullLeaves);

        Assert.NotEmpty(simpleLeaves);
        Assert.NotEmpty(fullLeaves);
        Assert.Equal(simpleLeaves.OrderBy(x => x, StringComparer.Ordinal),
            fullLeaves.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void PPIFullExplainLetTransform()
    {
        PPIEnv env = PPIBuildAndEval("""
            measurement(1, 10).
            measurement(2, 20).
            scaled(ID, V) :- measurement(ID, Raw) |> let V = fn:mult(Raw, 2).
            """, new MemoryRecorder());

        Assert.True(env.Store.Contains(PPIMustAtom("scaled(1, 20)")));

        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            env.Recorder!, env.Store, PPIMustAtom("scaled(1, 20)"), new ExplainOptions());
        Assert.Single(proofs);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.LetRow, p.Kind);
        Assert.NotEmpty(p.TransformText);
        Assert.Single(p.Premises);
        Assert.Equal("measurement(1,10)", p.Premises[0].Fact.ToString());
        Assert.Equal(ProofKind.EDB, p.Premises[0].Kind);
    }

    [Fact]
    public void PPIFullExplainAggregation()
    {
        PPIEnv env = PPIBuildAndEval("""
            sale("apple", 3).
            sale("apple", 5).
            sale("pear", 2).
            totals(Product, Sum) :- sale(Product, N)
                |> do fn:group_by(Product), let Sum = fn:sum(N).
            """, new MemoryRecorder());

        Assert.True(env.Store.Contains(PPIMustAtom("totals(\"apple\", 8)")));

        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            env.Recorder!, env.Store, PPIMustAtom("totals(\"apple\", 8)"), new ExplainOptions());
        Assert.Single(proofs);
        ProofNode p = proofs[0];
        Assert.Equal(ProofKind.DoAggregate, p.Kind);
        Assert.Single(p.GroupKey);
        Assert.Equal("\"apple\"", p.GroupKey[0].ToString());
        Assert.NotEmpty(p.TransformText);
        Assert.Equal(2, p.Premises.Count);

        var seenFacts = new HashSet<string>();
        foreach (ProofNode sub in p.Premises)
        {
            string? sale = PPIFindFact(sub, "sale");
            if (sale is not null)
            {
                seenFacts.Add(sale);
            }
        }
        Assert.Contains("sale(\"apple\",3)", seenFacts);
        Assert.Contains("sale(\"apple\",5)", seenFacts);
    }

    [Fact]
    public void PPIFullEmitFactsSchema()
    {
        PPIEnv env = PPIBuildAndEval("""
            sale("apple", 3).
            sale("apple", 5).
            totals(Product, Sum) :- sale(Product, N)
                |> do fn:group_by(Product), let Sum = fn:sum(N).
            """, new MemoryRecorder());
        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            env.Recorder!, env.Store, PPIMustAtom("totals(\"apple\", 8)"), new ExplainOptions());
        var output = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, output);

        Dictionary<string, int> counts = PPICountFacts(output);
        Assert.True(counts.GetValueOrDefault("uses_transform") > 0);
        Assert.True(counts.GetValueOrDefault("group_key") > 0);
    }

    [Fact]
    public void PPIFullPrintAggregation()
    {
        PPIEnv env = PPIBuildAndEval("""
            sale("apple", 3).
            sale("apple", 5).
            totals(Product, Sum) :- sale(Product, N)
                |> do fn:group_by(Product), let Sum = fn:sum(N).
            """, new MemoryRecorder());
        List<ProofNode> proofs = MemoryRecorder.BuildFromRecording(
            env.Recorder!, env.Store, PPIMustAtom("totals(\"apple\", 8)"), new ExplainOptions());
        var writer = new StringWriter();
        ProofFacts.Print(writer, proofs);
        string got = writer.ToString();

        foreach (string fragment in new[] { "input facts:", "group key:", "\"apple\"", "transform:" })
        {
            Assert.Contains(fragment, got);
        }
    }

    // ------------------------------------------------------------------
    // packages/packages_test.go
    // ------------------------------------------------------------------

    private static Decl PPIMakeDecl(Atom atom, List<Atom>? descr = null, List<BoundDecl>? bounds = null) =>
        Decl.New(atom, descr, bounds ?? []);

    private static Decl PPIPackageDecl(string name) =>
        PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String(name))]);

    private static SourceUnit PPISourceUnit(
        IEnumerable<Decl>? decls = null, IEnumerable<Clause>? clauses = null) =>
        new(decls?.ToList() ?? [], clauses?.ToList() ?? []);

    private static string PPIDeclKey(Decl decl)
    {
        var sb = new StringBuilder();
        sb.Append(decl.DeclaredAtom);
        sb.Append(" descr[");
        sb.Append(string.Join(";", decl.Descr.Select(a => a.ToString())));
        sb.Append("] bounds[");
        sb.Append(string.Join(";", decl.Bounds.Select(
            b => string.Join(",", b.Bounds.Select(t => t.ToString())))));
        sb.Append(']');
        return sb.ToString();
    }

    private static void PPIAssertDecls(IReadOnlyList<Decl> expected, IReadOnlyList<Decl> actual)
    {
        Assert.Equal(expected.Select(PPIDeclKey), actual.Select(PPIDeclKey));
    }

    private static void PPIAssertClauses(IReadOnlyList<Clause> expected, IReadOnlyList<Clause> actual)
    {
        Assert.Equal(expected.Select(c => c.ToString()), actual.Select(c => c.ToString()));
    }

    [Fact]
    public void PPIPackageMerge()
    {
        // "units are merged"
        SourceUnit unit1 = PPISourceUnit(
            [PPIMakeDecl(Atom.New("some_decl"))],
            [Clause.New(Atom.New("some_clause"), null)]);
        SourceUnit unit2 = PPISourceUnit([PPIMakeDecl(Atom.New("some_decl_in_another_unit"))]);

        Pkg input = Pkg.Extract(unit1);
        input.Merge(Pkg.Extract(unit2));
        Pkg other = Pkg.Extract(unit1);
        other.Merge(Pkg.Extract(unit2));
        input.Merge(other);

        Assert.Equal(
            new[] { "some_decl", "some_decl_in_another_unit", "some_decl", "some_decl_in_another_unit" },
            input.Decls().Select(d => d.DeclaredAtom.Predicate.Symbol));
        Assert.Equal(2, input.Clauses().Count);

        // "atoms are merged"
        var atomsInput = new Pkg("", [Atom.New("atom1")]);
        var atomsOther = new Pkg("", [Atom.New("atom2")]);
        atomsInput.Merge(atomsOther);
        Assert.Equal(new[] { "atom1", "atom2" }, atomsInput.Atoms.Select(a => a.Predicate.Symbol));
    }

    [Fact]
    public void PPIPackageDecls()
    {
        // no package name, declarations are returned as is
        Pkg noName = Pkg.Extract(PPISourceUnit([PPIMakeDecl(Atom.New("some_decl"))]));
        noName.Merge(Pkg.Extract(PPISourceUnit([PPIMakeDecl(Atom.New("some_decl_in_another_unit"))])));
        PPIAssertDecls(
            [PPIMakeDecl(Atom.New("some_decl")), PPIMakeDecl(Atom.New("some_decl_in_another_unit"))],
            noName.Decls());

        // has package name, declarations are prefixed
        Pkg namedPackage = Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar"), PPIMakeDecl(Atom.New("some_decl"))]));
        namedPackage.Merge(Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar"), PPIMakeDecl(Atom.New("some_decl_in_another_unit"))])));
        PPIAssertDecls(
            [
                PPIMakeDecl(Atom.New("foo.bar.some_decl")),
                PPIMakeDecl(Atom.New("foo.bar.some_decl_in_another_unit")),
            ],
            namedPackage.Decls());

        // bound uses declared decl
        Pkg boundedNamed = Pkg.Extract(PPISourceUnit(
            [
                PPIPackageDecl("foo.bar"),
                PPIMakeDecl(Atom.New("some_decl", new Variable("X"))),
                PPIMakeDecl(Atom.New("some_decl_with_bound"), null,
                    [BoundDecl.New(Constant.String("some_decl"))]),
            ],
            null));
        PPIAssertDecls(
            [
                PPIMakeDecl(Atom.New("foo.bar.some_decl", new Variable("X"))),
                PPIMakeDecl(Atom.New("foo.bar.some_decl_with_bound"), null,
                    [BoundDecl.New(Constant.String("foo.bar.some_decl"))]),
            ],
            boundedNamed.Decls());

        // package decl is not included
        Pkg packageOnly = Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar"),
                PPIMakeDecl(Atom.New("Package"),
                    [Atom.New("name", Constant.String("does.not.matter1"))])]));
        packageOnly.Merge(Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar"),
                PPIMakeDecl(Atom.New("Package"),
                    [Atom.New("name", Constant.String("does.not.matter2"))])])));
        Assert.Empty(packageOnly.Decls());
    }

    [Fact]
    public void PPIPackageDeclsErrors()
    {
        // Use has name descr atom with wrong type
        Pkg badType = Pkg.Extract(PPISourceUnit(
            [PPIMakeDecl(Atom.New("Use"), [Atom.New("name", Constant.Number(1))])]));
        Assert.Throws<MangleException>(() => badType.Decls());

        // Use has atom with unexpected args length
        Pkg badLength = Pkg.Extract(PPISourceUnit(
            [PPIMakeDecl(Atom.New("Use"), [new Atom(new PredicateSym("name", 1), [])])]));
        Assert.Throws<MangleException>(() => badLength.Decls());

        // Bound uses package but there is no Use Decl
        Pkg noUseNamed = Pkg.Extract(PPISourceUnit(
            [
                PPIPackageDecl("foo.bar"),
                PPIMakeDecl(Atom.New("some_decl_with_bound"), null,
                    [BoundDecl.New(Constant.String("package.id"))]),
            ],
            null));
        Assert.Throws<MangleException>(() => noUseNamed.Decls());

        // Used package is the same current package
        Pkg sameNamed = Pkg.Extract(PPISourceUnit(
            [
                PPIPackageDecl("foo.bar"),
                PPIMakeDecl(Atom.New("Use"), [Atom.New("name", Constant.String("foo.bar"))]),
            ]));
        Assert.Throws<MangleException>(() => sameNamed.Decls());
    }

    [Fact]
    public void PPIPackageClauses()
    {
        // no package name, clauses are not rewritten
        Clause c1 = Clause.New(Atom.New("clause_defined_here"), [Atom.New("other_clause")]);
        Clause c2 = Clause.New(Atom.New("clause_also_defined_here"), [Atom.New("other_clause")]);
        Pkg noName = Pkg.Extract(PPISourceUnit(null, [c1]));
        noName.Merge(Pkg.Extract(PPISourceUnit(null, [c2])));
        PPIAssertClauses([c1, c2], noName.Clauses());

        // references to predicates outside the package are left as-is
        Pkg named = Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar")],
            [Clause.New(Atom.New("clause_defined_here"), [Atom.New("other_clause")])]));
        named.Merge(Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar")],
            [Clause.New(Atom.New("clause_also_defined_here"), [Atom.New("other_clause")])])));
        PPIAssertClauses(
            [
                Clause.New(Atom.New("foo.bar.clause_defined_here"), [Atom.New("other_clause")]),
                Clause.New(Atom.New("foo.bar.clause_also_defined_here"), [Atom.New("other_clause")]),
            ],
            named.Clauses());

        // clauses defined in this package are rewritten
        Pkg renamed = Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar")],
            [
                Clause.New(Atom.New("other_clause"), [Constant.String("here")]),
                Clause.New(Atom.New("clause_defined_here"), [Atom.New("other_clause")]),
            ]));
        renamed.Merge(Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar")],
            [Clause.New(Atom.New("clause_also_defined_here"), [Atom.New("other_clause")])])));
        PPIAssertClauses(
            [
                Clause.New(Atom.New("foo.bar.other_clause"), [Constant.String("here")]),
                Clause.New(Atom.New("foo.bar.clause_defined_here"), [Atom.New("foo.bar.other_clause")]),
                Clause.New(Atom.New("foo.bar.clause_also_defined_here"), [Atom.New("foo.bar.other_clause")]),
            ],
            renamed.Clauses());

        // clause with a negation is rewritten
        Pkg negated = Pkg.Extract(PPISourceUnit(
            [PPIPackageDecl("foo.bar")],
            [
                Clause.New(Atom.New("clause_defined_here"), [NegAtom.New("other_clause")]),
                Clause.New(Atom.New("other_clause"), [Constant.String("here")]),
            ]));
        PPIAssertClauses(
            [
                Clause.New(Atom.New("foo.bar.clause_defined_here"), [NegAtom.New("foo.bar.other_clause")]),
                Clause.New(Atom.New("foo.bar.other_clause"), [Constant.String("here")]),
            ],
            negated.Clauses());

        // clause with corresponding use in RHS is allowed
        Pkg used = Pkg.Extract(PPISourceUnit(
            [
                PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))]),
                PPIMakeDecl(Atom.New("Use"), [Atom.New("name", Constant.String("package"))]),
            ],
            [Clause.New(Atom.New("clause_defined_here"), [Atom.New("package.other_clause")])]));
        PPIAssertClauses(
            [Clause.New(Atom.New("foo.bar.clause_defined_here"), [Atom.New("package.other_clause")])],
            used.Clauses());

        // clauses are also rewritten if the decl was declared in this package
        Pkg declared = Pkg.Extract(PPISourceUnit(
            [
                PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))]),
                PPIMakeDecl(Atom.New("from_decl")),
            ],
            [Clause.New(Atom.New("clause"), [Atom.New("from_decl")])]));
        PPIAssertClauses(
            [Clause.New(Atom.New("foo.bar.clause"), [Atom.New("foo.bar.from_decl")])],
            declared.Clauses());

        // decl has different arity
        Pkg differentArity = Pkg.Extract(PPISourceUnit(
            [
                PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))]),
                PPIMakeDecl(Atom.New("same_name_different_arity", new Variable("X"), new Variable("Y"))),
            ],
            [Clause.New(Atom.New("clause"), [Atom.New("same_name_different_arity")])]));
        PPIAssertClauses(
            [Clause.New(Atom.New("foo.bar.clause"), [Atom.New("same_name_different_arity")])],
            differentArity.Clauses());
    }

    [Fact]
    public void PPIPackageClausesErrors()
    {
        // Use has name descr atom with wrong type
        Pkg badType = Pkg.Extract(PPISourceUnit(
            [PPIMakeDecl(Atom.New("Use"), [Atom.New("name", Constant.Number(1))])]));
        Assert.Throws<MangleException>(() => badType.Clauses());

        // Use has atom with unexpected args length
        Pkg badLength = Pkg.Extract(PPISourceUnit(
            [PPIMakeDecl(Atom.New("Use"), [new Atom(new PredicateSym("name", 1), [])])]));
        Assert.Throws<MangleException>(() => badLength.Clauses());

        // Clause has reference to used package that has not been declared
        Pkg undeclared = Pkg.Extract(PPISourceUnit(
            [PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))])],
            [Clause.New(Atom.New("clause_defined_here"), [Atom.New("package.other_clause")])]));
        Assert.Throws<MangleException>(() => undeclared.Clauses());
    }

    [Fact]
    public void PPIPackageExtract()
    {
        // package decl contains extra atoms
        Decl packageWithExtra = PPIMakeDecl(Atom.New("Package"),
            [
                Atom.New("name", Constant.String("foo.bar")),
                Atom.New("extra", Constant.String("string")),
            ]);
        Pkg extracted = Pkg.Extract(PPISourceUnit([packageWithExtra]));
        Assert.Equal("foo.bar", extracted.Name);
        Assert.Equal(new[] { Atom.New("extra", Constant.String("string")).ToString() },
            extracted.Atoms.Select(a => a.ToString()));
        Assert.Empty(extracted.Decls());
        Assert.Empty(extracted.Clauses());

        // contains package decl
        Decl headDecl = PPIMakeDecl(Atom.New("head"));
        Pkg withPackage = Pkg.Extract(PPISourceUnit(
            [
                headDecl,
                PPIMakeDecl(Atom.New("Package"), [Atom.New("name", Constant.String("foo.bar"))]),
            ],
            [
                Clause.New(Atom.New("head", new Variable("X")), [Atom.New("expanded", new Variable("X"))]),
                Clause.New(Atom.New("expanded", new Variable("X")), [Constant.String("constant")]),
            ]));
        Assert.Equal("foo.bar", withPackage.Name);
        Assert.Empty(withPackage.Atoms);
        PPIAssertClauses(
            [
                Clause.New(Atom.New("foo.bar.head", new Variable("X")),
                    [Atom.New("foo.bar.expanded", new Variable("X"))]),
                Clause.New(Atom.New("foo.bar.expanded", new Variable("X")), [Constant.String("constant")]),
            ],
            withPackage.Clauses());

        // does not contain package decl
        Pkg withoutPackage = Pkg.Extract(PPISourceUnit(
            [headDecl],
            [Clause.New(Atom.New("head", new Variable("X")), [Atom.New("rhs", new Variable("X"))])]));
        Assert.Equal("", withoutPackage.Name);
        Assert.Empty(withoutPackage.Atoms);
        PPIAssertDecls([headDecl], withoutPackage.Decls());
        PPIAssertClauses(
            [Clause.New(Atom.New("head", new Variable("X")), [Atom.New("rhs", new Variable("X"))])],
            withoutPackage.Clauses());
    }

    // ------------------------------------------------------------------
    // interpreter/interpreter_test.go (DisplayString)
    // ------------------------------------------------------------------

    private static Constant PPIMap(params (string Key, Constant Value)[] entries) =>
        Constant.Map(entries.Select(e =>
            new KeyValuePair<Constant, Constant>(Constant.Name("/" + e.Key), e.Value)));

    private static Constant PPIStruct(params (string Key, Constant Value)[] entries) =>
        Constant.Struct(entries.Select(e =>
            new KeyValuePair<Constant, Constant>(Constant.Name("/" + e.Key), e.Value)));

    [Fact]
    public void PPIConstantDisplayString()
    {
        var cases = new (string Name, Constant Constant, string Want)[]
        {
            ("name constant", Constant.Name("/foo"), "/foo"),
            ("simple string constant", Constant.String("hello"), "\"hello\""),
            ("string with unicode characters", Constant.String("hello世界"), "\"hello世界\""),
            ("string with special characters", Constant.String("hello\nworld\ttab"), "\"hello\nworld\ttab\""),
            ("string with quotes", Constant.String("say \"hello\""), "\"say \"hello\"\""),
            ("bytes constant", Constant.Bytes("hello"), "b\"hello\""),
            ("bytes with unicode", Constant.Bytes("hello世界"), "b\"hello世界\""),
            ("number constant", Constant.Number(42), "42"),
            ("negative number constant", Constant.Number(-123), "-123"),
            ("float constant", Constant.Float64(3.14159), "3.14159"),
            ("negative float constant", Constant.Float64(-2.718), "-2.718"),
            ("pair constant", Constant.Pair(Constant.Name("/foo"), Constant.String("bar")),
                "fn:pair(/foo, \"bar\")"),
            ("empty list", Constant.ListNil, "[]"),
            ("simple list", Constant.List([Constant.Name("/foo"), Constant.String("bar")]),
                "[/foo, \"bar\"]"),
            ("nested list with unicode", Constant.List([Constant.String("hello世界"), Constant.Number(42)]),
                "[\"hello世界\", 42]"),
            ("empty map", Constant.MapNil, "fn:map()"),
            ("simple map", PPIMap(("foo", Constant.String("bar"))), "[/foo : \"bar\"]"),
            ("map with unicode values", PPIMap(("greeting", Constant.String("hello世界"))),
                "[/greeting : \"hello世界\"]"),
            ("empty struct", Constant.StructNil, "{}"),
            ("simple struct", PPIStruct(("name", Constant.String("John"))), "{/name : \"John\"}"),
            ("struct with unicode values", PPIStruct(("message", Constant.String("こんにちは"))),
                "{/message : \"こんにちは\"}"),
            ("complex nested structure",
                Constant.List([
                    PPIStruct(
                        ("name", Constant.String("世界")),
                        ("value", Constant.Number(42)),
                        ("active", Constant.Name("/true"))),
                    Constant.String("end"),
                ]),
                "[{/name : \"世界\", /value : 42, /active : /true}, \"end\"]"),
        };

        foreach ((string name, Constant constant, string want) in cases)
        {
            string got = constant.DisplayString();
            Assert.True(got == want, $"{name}: DisplayString() = {got}, want {want}");
        }
    }

    // ------------------------------------------------------------------
    // interpreter/interpreter_temporal_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void PPIInterpreterTemporalSequencePop()
    {
        var output = new StringWriter();
        var interp = new Interp(output, "");

        interp.Define("""
            Decl event_a(Name) temporal bound [/name].
            Decl event_b(Name) temporal bound [/name].
            Decl match(Name) bound [/name].

            event_a(/u1)@[2024-01-01T10:00:00].
            event_b(/u1)@[2024-01-01T10:05:00].

            event_a(/u2)@[2024-01-01T10:00:00].
            event_b(/u2)@[2024-01-01T10:15:00].

            match(U) :-
              event_b(U)@[Tb],
              event_a(U)@[Ta],
              :time:lt(Ta, Tb),
              Diff = fn:time:sub(Tb, Ta),
              Limit = fn:duration:parse("10m"),
              :duration:le(Diff, Limit).
            """);

        List<Term> results = interp.Query(interp.ParseQuery("match(X)"));
        bool foundU1 = false;
        bool foundU2 = false;
        foreach (Term result in results)
        {
            var atom = Assert.IsType<Atom>(result);
            if (atom.Args[0].ToString() == "/u1")
            {
                foundU1 = true;
            }
            if (atom.Args[0].ToString() == "/u2")
            {
                foundU2 = true;
            }
        }
        Assert.True(foundU1, "expected match(/u1)");
        Assert.False(foundU2, "did not expect match(/u2)");

        interp.Pop();

        Assert.Empty(interp.Query(interp.ParseQuery("match(X)")));
        Assert.Empty(interp.Query(interp.ParseQuery("event_a(X)")));
        Assert.Throws<MangleException>(() => interp.Show("match"));
    }

    // ------------------------------------------------------------------
    // json2struct/json2struct_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void PPIJsonToStruct()
    {
        const string json = """
            {"foo": "bar", "fnum": 3.13, "b": [true, false], "c": { "d": "e" }}
            """;
        Constant got = JsonConv.JsonToStruct(json);

        Constant want = Constant.Struct(new[]
        {
            new KeyValuePair<Constant, Constant>(Constant.Name("/foo"), Constant.String("bar")),
            new KeyValuePair<Constant, Constant>(Constant.Name("/fnum"), Constant.Float64(3.13)),
            new KeyValuePair<Constant, Constant>(Constant.Name("/b"),
                Constant.ListCons(Constant.TrueConstant,
                    Constant.ListCons(Constant.FalseConstant, Constant.ListNil))),
            new KeyValuePair<Constant, Constant>(Constant.Name("/c"),
                Constant.Struct(new[]
                {
                    new KeyValuePair<Constant, Constant>(Constant.Name("/d"), Constant.String("e")),
                })),
        });

        Assert.True(got.Equals(want), $"JSONtoStruct() = {got}, want {want}");
    }
}
