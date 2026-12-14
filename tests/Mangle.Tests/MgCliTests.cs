using Xunit;
using MgProgram = Mangle.Cli.Mg.Program;

namespace Mangle.Tests;

public class MgCliTests
{
    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mangle-mg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ExecPassesForNonEmptyResult()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "prog.mg"), """
                edge(/a, /b).
                edge(/b, /c).
                path(X, Y) :- edge(X, Y).
                path(X, Z) :- edge(X, Y), path(Y, Z).
                """);
            string outPath = Path.Combine(dir, "out.txt");
            int code = MgProgram.Main(["-root", dir, "-load", "prog.mg", "-exec", "path(/a, X)", "-out", outPath]);
            Assert.Equal(0, code);
            string text = File.ReadAllText(outPath);
            Assert.Contains("path(/a,/b)", text);
            Assert.Contains("path(/a,/c)", text);
            Assert.Contains("#PASS", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ExecFailsForEmptyResult()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "prog.mg"), "foo(/a).");
            string outPath = Path.Combine(dir, "out.txt");
            int code = MgProgram.Main(["-root", dir, "-load", "prog.mg", "-exec", "foo(/zzz)", "-out", outPath]);
            Assert.Equal(1, code);
            Assert.Contains("#FAIL", File.ReadAllText(outPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
