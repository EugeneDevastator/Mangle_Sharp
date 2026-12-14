using Mangle.Ast;
using I = Mangle.Interpreter.Interpreter;

namespace Mangle.Cli.Mg;

/// <summary>Shell for the interactive Mangle interpreter.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        string load = string.Empty;
        string exec = string.Empty;
        string root = string.Empty;
        string outputPath = string.Empty;
        string stats = string.Empty;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Take() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"missing value for {arg}");
            string Read(string name) =>
                arg.StartsWith(name + "=", StringComparison.Ordinal) ? arg[(name.Length + 1)..] : Take();
            switch (arg)
            {
                case "-load":
                    load = Take();
                    break;
                case "-exec":
                    exec = Take();
                    break;
                case "-root":
                    root = Take();
                    break;
                case "-out":
                    outputPath = Take();
                    break;
                case "-stats":
                    stats = Take();
                    break;
                default:
                    if (arg.StartsWith("-load=", StringComparison.Ordinal))
                    {
                        load = Read("-load");
                    }
                    else if (arg.StartsWith("-exec=", StringComparison.Ordinal))
                    {
                        exec = Read("-exec");
                    }
                    else if (arg.StartsWith("-root=", StringComparison.Ordinal))
                    {
                        root = Read("-root");
                    }
                    else if (arg.StartsWith("-out=", StringComparison.Ordinal))
                    {
                        outputPath = Read("-out");
                    }
                    else if (arg.StartsWith("-stats=", StringComparison.Ordinal))
                    {
                        stats = Read("-stats");
                    }
                    else if (arg is "-h" or "--help")
                    {
                        Usage(Console.Error);
                        return 2;
                    }
                    else
                    {
                        Console.Error.WriteLine($"mg: unknown flag {arg}");
                        return 2;
                    }
                    break;
            }
        }

        TextWriter writer = Console.Out;
        FileStream? outputFile = null;
        try
        {
            if (outputPath.Length != 0)
            {
                outputFile = File.Create(outputPath);
                writer = new StreamWriter(outputFile) { AutoFlush = true };
            }
            var interpreter = new I(writer, root, stats.Split(','));
            if (load.Length > 0)
            {
                interpreter.Load(load);
            }

            if (exec.Length != 0)
            {
                Atom query = interpreter.ParseQuery(exec);
                List<QueryFact> facts = interpreter.QueryFacts(query);
                List<string> results = facts.Select(f => f switch
                {
                    Atom a => a.ToString(),
                    TemporalAtom ta => ta.ToString(),
                }).ToList();
                writer.WriteLine(string.Join("\n", results));
                if (facts.Count != 0)
                {
                    writer.WriteLine("#PASS");
                    return 0;
                }
                writer.WriteLine("#FAIL");
                return 1;
            }

            interpreter.Loop();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"mg: {e.Message}");
            return 1;
        }
        finally
        {
            outputFile?.Dispose();
        }
    }

    private static void Usage(TextWriter error) => error.WriteLine(
        "usage: mg [-load libs] [-exec query] [-root dir] [-out file] [-stats preds]\n" +
        "  -load   comma-separated list of libraries to load\n" +
        "  -exec   run a single query and exit 0 if the result is non-empty\n" +
        "  -root   all ::load commands are relative to this directory\n" +
        "  -out    write output to this file\n" +
        "  -stats  comma-separated predicates to show stats for, or 'all'");
}
