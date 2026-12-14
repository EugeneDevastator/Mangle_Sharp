using Mangle.Ast;
using Mangle.Factstore;

namespace Mangle.Cli.ScInfo;

/// <summary>Prints header information about a simplecolumn file.</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("usage: scinfo <file>");
            return 2;
        }
        try
        {
            Run(args[0], Console.Out);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"scinfo: {e.Message}");
            return 1;
        }
    }

    /// <summary>Reads the file and writes its header information.</summary>
    public static void Run(string path, TextWriter output)
    {
        byte[] data = File.ReadAllBytes(path);
        string compression;
        SimpleColumnStore store;
        if (path.EndsWith(".gz", StringComparison.Ordinal))
        {
            compression = "gzip";
            store = SimpleColumnStore.FromGzipBytes(data);
        }
        else if (path.EndsWith(".zst", StringComparison.Ordinal) || path.EndsWith(".zstd", StringComparison.Ordinal))
        {
            compression = "zstd";
            store = SimpleColumnStore.FromZstdBytes(data);
        }
        else
        {
            compression = "none";
            store = SimpleColumnStore.FromBytes(data);
        }

        IReadOnlyList<PredicateSym> preds = store.ListPredicates();
        output.WriteLine($"file:        {path}");
        output.WriteLine($"size:        {data.Length} bytes");
        output.WriteLine($"compression: {compression}");
        output.WriteLine($"predicates:  {preds.Count}");
        output.WriteLine($"facts:       {store.EstimateFactCount()}");
        if (preds.Count == 0)
        {
            return;
        }
        output.WriteLine();

        int nameWidth = Math.Max("PREDICATE".Length, preds.Max(p => p.Symbol.Length)) + 2;
        int arityWidth = Math.Max("ARITY".Length, preds.Max(p => p.Arity.ToString().Length)) + 2;
        output.WriteLine($"{"PREDICATE".PadRight(nameWidth)}{"ARITY".PadRight(arityWidth)}FACTS");
        foreach (PredicateSym p in preds)
        {
            output.WriteLine($"{p.Symbol.PadRight(nameWidth)}{p.Arity.ToString().PadRight(arityWidth)}{store.FactCount(p)}");
        }
    }
}
