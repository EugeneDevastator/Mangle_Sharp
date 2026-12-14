using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Engine;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.Provenance;
using P = Mangle.Parse.Parser;
using Prov = Mangle.Provenance.Provenance;

namespace Mangle.Cli.MgWhy;

/// <summary>Explains why a fact was derived by a Mangle program.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        var opts = new CliOptions();
        try
        {
            if (!opts.Parse(args))
            {
                Usage(Console.Error);
                return 2;
            }
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine($"mgwhy: {e.Message}");
            return 2;
        }
        if (opts.ProgramPath.Length == 0 || opts.Positional.Count != 1)
        {
            Usage(Console.Error);
            return 2;
        }
        if (opts.Format is not ("tree" or "facts"))
        {
            Console.Error.WriteLine("mgwhy: -format must be \"tree\" or \"facts\"");
            return 2;
        }
        if (opts.Mode is not ("simple" or "full"))
        {
            Console.Error.WriteLine("mgwhy: -mode must be \"simple\" or \"full\"");
            return 2;
        }
        try
        {
            Run(Console.Out, opts.ProgramPath, opts.FactsPath, opts.Positional[0],
                opts.Mode, opts.Format, opts.MaxProofs, opts.MaxDepth);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"mgwhy: {e.Message}");
            return 1;
        }
    }

    private sealed class CliOptions
    {
        public string ProgramPath = string.Empty;
        public string FactsPath = string.Empty;
        public string Mode = "simple";
        public string Format = "tree";
        public int MaxProofs = 1;
        public int MaxDepth = 64;
        public List<string> Positional = [];

        public bool Parse(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string TakeValue()
                {
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException($"missing value for {arg}");
                    }
                    return args[++i];
                }
                string ReadValue(string name) =>
                    arg.StartsWith(name + "=", StringComparison.Ordinal)
                        ? arg[(name.Length + 1)..]
                        : TakeValue();

                if (arg == "-program" || arg.StartsWith("-program=", StringComparison.Ordinal))
                {
                    ProgramPath = ReadValue("-program");
                }
                else if (arg == "-facts" || arg.StartsWith("-facts=", StringComparison.Ordinal))
                {
                    FactsPath = ReadValue("-facts");
                }
                else if (arg == "-mode" || arg.StartsWith("-mode=", StringComparison.Ordinal))
                {
                    Mode = ReadValue("-mode");
                }
                else if (arg == "-format" || arg.StartsWith("-format=", StringComparison.Ordinal))
                {
                    Format = ReadValue("-format");
                }
                else if (arg == "-max-proofs" || arg.StartsWith("-max-proofs=", StringComparison.Ordinal))
                {
                    MaxProofs = int.Parse(ReadValue("-max-proofs"));
                }
                else if (arg == "-max-depth" || arg.StartsWith("-max-depth=", StringComparison.Ordinal))
                {
                    MaxDepth = int.Parse(ReadValue("-max-depth"));
                }
                else if (arg == "-h" || arg == "--help")
                {
                    return false;
                }
                else if (arg.StartsWith('-'))
                {
                    throw new ArgumentException($"unknown flag {arg}");
                }
                else
                {
                    Positional.Add(arg);
                }
            }
            return true;
        }
    }

    private static void Usage(TextWriter error) => error.WriteLine(
        "usage: mgwhy -program PROG.mg [-facts STORE.sc] [-mode simple|full] [-format tree|facts] GOAL\n\n" +
        "  -program string      Mangle program source file (required)\n" +
        "  -facts string        simplecolumn factstore file (optional; .gz / .zst auto-detected)\n" +
        "  -mode string         provenance mode: simple (post-hoc) or full (engine-recorded) (default \"simple\")\n" +
        "  -format string       output format: tree or facts (default \"tree\")\n" +
        "  -max-proofs int      maximum number of alternative proofs (default 1)\n" +
        "  -max-depth int       maximum proof depth (default 64)");

    /// <summary>Loads, evaluates, explains, and prints a proof.</summary>
    public static void Run(
        TextWriter output,
        string programPath,
        string factsPath,
        string goalStr,
        string mode,
        string format,
        int maxProofs,
        int maxDepth)
    {
        SourceUnit unit;
        using (StreamReader reader = File.OpenText(programPath))
        {
            try
            {
                unit = P.Unit(reader);
            }
            catch (MangleException e)
            {
                throw new MangleException($"parse program: {e.Message}", e);
            }
        }

        var store = new SimpleInMemoryStore();
        if (factsPath.Length != 0)
        {
            IReadOnlyFactStore loaded = LoadFactStore(factsPath);
            foreach (Atom fact in loaded.GetAllFacts())
            {
                store.Add(fact);
            }
        }

        var knownPreds = new Dictionary<PredicateSym, Decl>();
        foreach (PredicateSym p in store.ListPredicates())
        {
            knownPreds[p] = Decl.NewSyntheticFromSym(p);
        }
        ProgramInfo pi;
        try
        {
            pi = Analyzer.AnalyzeOneUnit(unit, knownPreds);
        }
        catch (MangleException e)
        {
            throw new MangleException($"analyze: {e.Message}", e);
        }

        (List<Nodeset> strata, Dictionary<PredicateSym, int> predToStratum) = Stratification.Stratify(new StratifiableProgram
        {
            EdbPredicates = pi.EdbPredicates,
            IdbPredicates = pi.IdbPredicates,
            Rules = pi.Rules,
        });

        MemoryRecorder? recorder = null;
        var evalOptions = new List<EvalOption>();
        if (mode == "full")
        {
            recorder = new MemoryRecorder();
            evalOptions.Add(Mangle.Engine.Engine.WithRecorder(recorder));
        }
        Mangle.Engine.Engine.EvalStratifiedProgramWithStats(pi, strata, predToStratum, store, evalOptions.ToArray());

        Atom goal = P.ParseAtom(goalStr);
        var explainOptions = new ExplainOptions { MaxProofs = maxProofs, MaxDepth = maxDepth };
        List<ProofNode> proofs = mode == "full"
            ? MemoryRecorder.BuildFromRecording(recorder!, store, goal, explainOptions)
            : Prov.Explain(pi, store, goal, explainOptions);

        if (format == "tree")
        {
            ProofFacts.Print(output, proofs);
            return;
        }

        var factStore = new SimpleInMemoryStore();
        ProofFacts.EmitFacts(proofs, factStore);
        foreach (PredicateSym p in factStore.ListPredicates())
        {
            foreach (Atom fact in factStore.GetFacts(Atom.NewQuery(p)))
            {
                output.WriteLine($"{fact}.");
            }
        }
    }

    /// <summary>Loads a simplecolumn store, auto-detecting gzip and zstd.</summary>
    public static IReadOnlyFactStore LoadFactStore(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (path.EndsWith(".gz", StringComparison.Ordinal))
        {
            return SimpleColumnStore.FromGzipBytes(data);
        }
        if (path.EndsWith(".zst", StringComparison.Ordinal) || path.EndsWith(".zstd", StringComparison.Ordinal))
        {
            return SimpleColumnStore.FromZstdBytes(data);
        }
        return SimpleColumnStore.FromBytes(data);
    }
}
