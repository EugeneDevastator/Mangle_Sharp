using System.IO.Compression;
using Mangle.Ast;
using Mangle.Factstore;
using Xunit;
using P = Mangle.Parse.Parser;
using ScInfoProgram = Mangle.Cli.ScInfo.Program;
using MgWhyProgram = Mangle.Cli.MgWhy.Program;

namespace Mangle.Tests;

public class CliTests
{
    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mangle-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string WriteProgram(string dir, string name, string source)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, source);
        return path;
    }

    [Fact]
    public void ScInfoPrintsHeader()
    {
        string dir = TempDir();
        try
        {
            var store = new SimpleInMemoryStore();
            store.Add(P.ParseAtom("foo(/a)"));
            store.Add(P.ParseAtom("bar(/a, /b)"));
            string path = Path.Combine(dir, "facts.sc");
            using (StreamWriter writer = File.CreateText(path))
            {
                new SimpleColumn { Deterministic = true }.WriteTo(store, writer);
            }

            var output = new StringWriter();
            ScInfoProgram.Run(path, output);
            string text = output.ToString();
            Assert.Contains("predicates:  2", text);
            Assert.Contains("facts:       2", text);
            Assert.Contains("PREDICATE", text);
            Assert.Contains("bar", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ScInfoReadsGzip()
    {
        string dir = TempDir();
        try
        {
            var store = new SimpleInMemoryStore();
            store.Add(P.ParseAtom("foo(/a)"));
            var raw = new StringWriter();
            new SimpleColumn().WriteTo(store, raw);
            string path = Path.Combine(dir, "facts.sc.gz");
            using (FileStream file = File.Create(path))
            using (var gzip = new GZipStream(file, CompressionMode.Compress))
            using (var writer = new StreamWriter(gzip))
            {
                writer.Write(raw.ToString());
            }

            var output = new StringWriter();
            ScInfoProgram.Run(path, output);
            Assert.Contains("compression: gzip", output.ToString());
            Assert.Contains("foo", output.ToString());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MgWhyPrintsTree()
    {
        string dir = TempDir();
        try
        {
            string program = WriteProgram(dir, "prog.mg", """
                foo(/a).
                bar(X) :- foo(X).
                """);
            var output = new StringWriter();
            MgWhyProgram.Run(output, program, "", "bar(/a)", "simple", "tree", 1, 64);
            string text = output.ToString();
            Assert.Contains("proof 1 of 1:", text);
            Assert.Contains("[EDB]", text);
            Assert.Contains("by rule", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MgWhyFullModeHandlesAggregation()
    {
        string dir = TempDir();
        try
        {
            string program = WriteProgram(dir, "prog.mg", """
                num(1). num(2). num(3).
                total(N) :- num(X) |> do fn:group_by(), let N = fn:sum(X).
                """);
            var output = new StringWriter();
            MgWhyProgram.Run(output, program, "", "total(6)", "full", "tree", 1, 64);
            string text = output.ToString();
            Assert.Contains("input facts:", text);
            Assert.Contains("transform:", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MgWhyFactsFormat()
    {
        string dir = TempDir();
        try
        {
            string program = WriteProgram(dir, "prog.mg", """
                foo(/a).
                bar(X) :- foo(X).
                """);
            var output = new StringWriter();
            MgWhyProgram.Run(output, program, "", "bar(/a)", "simple", "facts", 1, 64);
            string text = output.ToString();
            Assert.Contains("proves(", text);
            Assert.Contains("edb_leaf(", text);
            Assert.Contains("rule_source(", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MgWhyLoadsFactsFile()
    {
        string dir = TempDir();
        try
        {
            var facts = new SimpleInMemoryStore();
            facts.Add(P.ParseAtom("foo(/a)"));
            string factsPath = Path.Combine(dir, "facts.sc");
            using (StreamWriter writer = File.CreateText(factsPath))
            {
                new SimpleColumn().WriteTo(facts, writer);
            }
            string program = WriteProgram(dir, "prog.mg", "bar(X) :- foo(X).");

            var output = new StringWriter();
            MgWhyProgram.Run(output, program, factsPath, "bar(/a)", "simple", "tree", 1, 64);
            Assert.Contains("bar(/a)", output.ToString());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
