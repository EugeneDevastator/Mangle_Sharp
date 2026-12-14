using Mangle.Ast;
using Mangle.Factstore;
using Interp = Mangle.Interpreter.Interpreter;
using P = Mangle.Parse.Parser;
using Mangle.Parse;
using Xunit;

namespace Mangle.Tests;

public class InterpreterTests
{
    private static (Interp Interp, StringWriter Out) Make()
    {
        var output = new StringWriter();
        var interp = new Interp(output, Directory.GetCurrentDirectory());
        return (interp, output);
    }

    [Fact]
    public void DefineAndQuery()
    {
        (Interp interp, StringWriter output) = Make();
        interp.Define("foo(/a). foo(/b).");
        interp.Define("bar(X) :- foo(X), X != /b .");

        List<Term> results = interp.Query(P.ParseAtom("bar(X)"));
        Assert.Single(results);
        Assert.Equal("bar(/a)", results[0].ToString());

        interp.QueryInteractive("bar(X)");
        Assert.Contains("Found 1 entries", output.ToString());
    }

    [Fact]
    public void PopRestoresState()
    {
        (Interp interp, _) = Make();
        interp.Define("foo(/a).");
        Assert.Single(interp.Query(P.ParseAtom("foo(X)")));

        interp.Pop();
        Assert.Empty(interp.Query(P.ParseAtom("foo(X)")));
    }

    [Fact]
    public void ShowAllPredicates()
    {
        (Interp interp, StringWriter output) = Make();
        interp.Define("Decl foo(X) descr[doc(\"a predicate\")]. foo(/a).");
        interp.Show("all");
        Assert.Contains("foo(X)", output.ToString());
        Assert.Contains("a predicate", output.ToString());
    }

    [Fact]
    public void LoadFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mangle-interp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "prog.mg"), """
                edge(/a, /b).
                edge(/b, /c).
                path(X, Y) :- edge(X, Y).
                path(X, Z) :- edge(X, Y), path(Y, Z).
                """);
            var output = new StringWriter();
            var interp = new Interp(output, dir);
            interp.Load("prog.mg");

            List<Term> results = interp.Query(P.ParseAtom("path(/a, X)"));
            Assert.Equal(2, results.Count);
            Assert.Contains("loaded prog.mg.", output.ToString());
            Assert.Contains("path(/a,/b)", string.Join(",", results));
            Assert.Contains("path(/a,/c)", string.Join(",", results));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Preload()
    {
        var output = new StringWriter();
        var interp = new Interp(output, Directory.GetCurrentDirectory());
        SourceUnit unit = P.Unit("foo(/a).");
        interp.Preload([unit], new SimpleInMemoryStore(), new Dictionary<PredicateSym, Decl>());

        List<Term> results = interp.Query(P.ParseAtom("foo(X)"));
        Assert.Single(results);
        Assert.Equal("foo(/a)", results[0].ToString());
    }

    [Fact]
    public void QueryFactsReturnsClosedUnion()
    {
        (Interp interp, _) = Make();
        interp.Define("""
            foo(/a).
            Decl link(X, Y) temporal bound [/name, /name].
            link(/a, /b)@[2024-01-01, 2024-12-31].
            """);

        List<QueryFact> plain = interp.QueryFacts(P.ParseAtom("foo(X)"));
        Assert.Single(plain);
        Assert.Equal("foo(/a)", plain[0] switch
        {
            Atom a => a.ToString(),
            TemporalAtom ta => ta.ToString(),
        });

        List<QueryFact> temporal = interp.QueryFacts(P.ParseAtom("link(/a, /b)"));
        Assert.Single(temporal);
        Assert.StartsWith("link(/a,/b)@[", temporal[0] switch
        {
            Atom a => a.ToString(),
            TemporalAtom ta => ta.ToString(),
        });
    }

    [Fact]
    public void TemporalQuery()
    {
        (Interp interp, _) = Make();
        interp.Define("""
            Decl link(X, Y) temporal bound [/name, /name].
            link(/a, /b)@[2024-01-01, 2024-12-31].
            """);
        List<Term> results = interp.Query(P.ParseAtom("link(/a, /b)"));
        Assert.Single(results);
        Assert.IsType<TemporalAtom>(results[0]);
        Assert.Contains("@[2024-01-01", results[0].ToString());
    }
}
