using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Parse;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class AnalysisTests
{
    private static ProgramInfo Analyze(string source)
    {
        SourceUnit unit = P.Unit(source);
        return Analyzer.AnalyzeOneUnit(unit);
    }

    [Fact]
    public void AnalyzeSimpleProgram()
    {
        ProgramInfo info = Analyze("""
            foo(/a).
            foo(/b).
            bar(X) :- foo(X).
            baz(X) :- bar(X), X != /b .
            """);

        Assert.Contains(new PredicateSym("foo", 1), info.EdbPredicates);
        Assert.Contains(new PredicateSym("bar", 1), info.IdbPredicates);
        Assert.DoesNotContain(new PredicateSym("bar", 1), info.EdbPredicates);
        Assert.Equal(2, info.InitialFacts.Count);
        Assert.Contains(Atom.New("foo", Constant.Name("/a")), info.InitialFacts);
        Assert.Equal(2, info.Rules.Count);
        Assert.Contains(new PredicateSym("bar", 1), info.Decls.Keys);
        Assert.Contains(new PredicateSym("baz", 1), info.Decls.Keys);
    }

    [Fact]
    public void InitialFactsAreEvaluated()
    {
        ProgramInfo info = Analyze("""
            Decl foo(X) bound [/number].
            foo(fn:plus(1, 2)).
            """);
        Assert.Single(info.InitialFacts);
        Assert.Equal(Constant.Number(3), info.InitialFacts[0].Args[0]);
    }

    [Fact]
    public void StratificationIgnoresBuiltins()
    {
        ProgramInfo info = Analyze("foo(X) :- :list:member(X, [/a]).");
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) =
            Stratification.Stratify(new StratifiableProgram
            {
                EdbPredicates = info.EdbPredicates,
                IdbPredicates = info.IdbPredicates,
                Rules = info.Rules,
            });
        Assert.Single(strata);
        Assert.Equal(0, predToStratum[new PredicateSym("foo", 1)]);
    }

    [Fact]
    public void StratificationOrdersDependencies()
    {
        ProgramInfo info = Analyze("""
            num(/one).
            a(X) :- num(X), b(X).
            b(X) :- num(X), c(X).
            c(X) :- num(X), d(X), b(X).
            d(X) :- num(X).
            """);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) =
            Stratification.Stratify(new StratifiableProgram
            {
                EdbPredicates = info.EdbPredicates,
                IdbPredicates = info.IdbPredicates,
                Rules = info.Rules,
            });
        Assert.Equal(3, strata.Count);
        Assert.Equal(0, predToStratum[new PredicateSym("d", 1)]);
        Assert.Equal(1, predToStratum[new PredicateSym("b", 1)]);
        Assert.Equal(1, predToStratum[new PredicateSym("c", 1)]);
        Assert.Equal(2, predToStratum[new PredicateSym("a", 1)]);
    }

    [Fact]
    public void StratificationThroughNegation()
    {
        ProgramInfo info = Analyze("""
            node(/a).
            node(/b).
            edge(/a, /b).
            path(X, Y) :- edge(X, Y).
            not_reachable(X, Y) :- node(X), node(Y), !path(X, Y).
            """);
        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) =
            Stratification.Stratify(new StratifiableProgram
            {
                EdbPredicates = info.EdbPredicates,
                IdbPredicates = info.IdbPredicates,
                Rules = info.Rules,
            });
        Assert.True(predToStratum[new PredicateSym("path", 2)] <
                    predToStratum[new PredicateSym("not_reachable", 2)]);
    }

    [Fact]
    public void UnstratifiableNegationCycle()
    {
        ProgramInfo info = Analyze("""
            p(X) :- q(X), !r(X).
            r(X) :- q(X), !p(X).
            q(/a).
            """);
        Assert.Throws<MangleException>(() => Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = info.EdbPredicates,
            IdbPredicates = info.IdbPredicates,
            Rules = info.Rules,
        }));
    }

    [Fact]
    public void UnboundVariableIsRejected()
    {
        Assert.Throws<MangleException>(() => Analyze("foo(X) :- bar(Y)."));
        Assert.Throws<MangleException>(() => Analyze("foo(X)."));
    }

    [Fact]
    public void EqualityElimination()
    {
        ProgramInfo info = Analyze("bar(/a). baz(/a). foo(X) :- bar(X), X = Y, baz(Y).");
        Clause rule = info.Rules[0];
        Assert.DoesNotContain(rule.Premises!, t => t is Eq);
        var vars = new HashSet<Variable>();
        AstTerms.AddVars(rule.Head, vars);
        Assert.Single(vars);
    }

    [Fact]
    public void NegationIsDelayed()
    {
        ProgramInfo info = Analyze("bar(/a). foo(X) :- !bar(X), bar(X).");
        Clause rule = info.Rules[0];
        Assert.IsType<Atom>(rule.Premises![0]);
        Assert.IsType<NegAtom>(rule.Premises![1]);
    }

    [Fact]
    public void VariableInequalityIsDelayed()
    {
        ProgramInfo info = Analyze("bar(/a). foo(X) :- X != /a, bar(X).");
        Clause rule = info.Rules[0];
        Assert.IsType<Atom>(rule.Premises![0]);
        Assert.IsType<Ineq>(rule.Premises![1]);
    }

    [Fact]
    public void DeclChecks()
    {
        Decl decl = P.Unit("Decl foo(X, Y) descr[doc(\"a\"), arg(X, \"x\"), arg(Y, \"y\")] bound [/string, /string].").Decls[1];
        Assert.Empty(DeclCheck.CheckDecl(decl));

        Decl bad = P.Unit("Decl foo(X) bound [/string, /string].").Decls[1];
        Assert.NotEmpty(DeclCheck.CheckDecl(bad));
    }

    [Fact]
    public void TemporalValidation()
    {
        ProgramInfo info = Analyze("""
            Decl link(X, Y) temporal bound [/name, /name].
            reach(X, Y)@[T] :- link(X, Y)@[T].
            """);
        Assert.True(info.Decls[new PredicateSym("link", 2)].IsTemporal());

        Assert.Throws<MangleException>(() => Analyze("""
            Decl link(X, Y) bound [/name, /name].
            reach(X, Y)@[T] :- link(X, Y)@[T].
            """));
    }

    [Fact]
    public void RectifyAtomTest()
    {
        Atom atom = P.ParseAtom("p(X, /a, fn:plus(X, 1))");
        (Atom rectified, List<Term> extra, List<Variable> fresh, List<Variable> bound) =
            Mangle.Analysis.Rewrite.RectifyAtom(atom, new VarList([new Variable("Y")]));
        Assert.Equal(3, rectified.Args.Count);
        Assert.Equal(2, extra.Count);
        Assert.Equal(2, fresh.Count);
        Assert.Single(bound);
        Assert.All(rectified.Args, arg => Assert.IsType<Variable>(arg));
    }
}
