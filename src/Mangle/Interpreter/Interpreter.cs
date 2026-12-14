using System.Text;
using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Factstore;
using Mangle.Parse;

namespace Mangle.Interpreter;

/// <summary>An interactive Mangle interpreter.</summary>
public sealed class Interpreter
{
    private const string NormalPrompt = "mg >";
    private const string ContinuedPrompt = ".. >";
    private const string InteractivePath = "interactive-buffer";
    private const string PreloadPathset = "interactive-preload";

    private sealed record SourceFragment(
        IReadOnlyList<SourceUnit> Units,
        ProgramInfo Program,
        IFactStoreWithRemove SimpleCheckpoint,
        ITemporalFactStore TemporalCheckpoint);

    private readonly TextWriter _out;
    private readonly string _root;
    private IFactStoreWithRemove _store = null!;
    private IFactStoreWithRemove _simpleStore;
    private ITemporalFactStore _temporalStore;
    private readonly List<string> _src = [];
    private readonly Dictionary<string, SourceFragment> _sourceFragments = new(StringComparer.Ordinal);
    private readonly Dictionary<PredicateSym, Decl> _knownPredicates = [];
    private string _buffer = string.Empty;
    private readonly List<string> _stats;
    private readonly List<Func<IFactStore, bool>> _postProcessors = [];

    /// <summary>Optional line reader; when null, Console.ReadLine is used.</summary>
    public Func<string, string?>? ReadLine { get; set; }

    public Interpreter(TextWriter output, string root, IReadOnlyList<string>? stats = null)
    {
        _out = output;
        _root = root;
        _simpleStore = new SimpleInMemoryStore();
        _temporalStore = new TemporalStore();
        _stats = stats?.ToList() ?? [];
        UpdateCombinedStore();
    }

    public static Interpreter New(TextWriter output, string root, IReadOnlyList<string>? stats = null) =>
        new(output, root, stats);

    private void UpdateCombinedStore()
    {
        var adapter = new TemporalFactStoreAdapter(_temporalStore);
        IFactStore merged = MergedStore.New([adapter], _simpleStore);
        _store = (IFactStoreWithRemove)merged;
    }

    public void AddPostProcessor(Func<IFactStore, bool> postProcessor) => _postProcessors.Add(postProcessor);

    private void ShowPredicate(PredicateSym p)
    {
        const int docStringMargin = 50;
        Decl decl = _knownPredicates[p];
        string atomText = decl.DeclaredAtom.DisplayString();
        IReadOnlyList<string> docLines = decl.Doc();
        if (docLines.Count != 0 && docLines[0].Length != 0)
        {
            int prefixLen = atomText.Length < docStringMargin ? atomText.Length : 0;
            string spacer = new(' ', docStringMargin - prefixLen);
            if (atomText.Length < docStringMargin)
            {
                _out.WriteLine($"{atomText}{spacer}{docLines[0]}");
            }
            else
            {
                _out.WriteLine(atomText);
                _out.WriteLine($"{spacer}{docLines[0]}");
            }
        }
        else
        {
            _out.WriteLine(atomText);
        }
    }

    /// <summary>Shows information about predicates ("all" lists all).</summary>
    public bool Show(string arg)
    {
        if (arg == "all")
        {
            List<PredicateSym> preds = _knownPredicates.Keys.ToList();
            preds.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
            foreach (PredicateSym p in preds)
            {
                ShowPredicate(p);
            }
            return true;
        }

        var matches = new List<string>();
        foreach (PredicateSym sym in _knownPredicates.Keys)
        {
            if (sym.Symbol == arg)
            {
                ShowPredicate(sym);
                return true;
            }
            if (sym.Symbol.StartsWith(arg, StringComparison.Ordinal))
            {
                matches.Add(sym.Symbol);
            }
        }
        if (matches.Count != 0)
        {
            throw new MangleException($"predicate {arg} not found, did you mean [{string.Join(", ", matches)}]");
        }
        throw new MangleException($"predicate {arg} not found");
    }

    /// <summary>Loads source files from a comma-separated path set and analyzes them together.</summary>
    public bool Load(string pathset)
    {
        ResetInteractiveDefs(string.Empty);
        var units = new List<SourceUnit>();
        foreach (string path in pathset.Split(','))
        {
            if (path.Length == 0)
            {
                continue;
            }
            string fullPath = Path.Combine(_root, path);
            SourceUnit unit;
            using (StreamReader reader = File.OpenText(fullPath))
            {
                unit = Parser.Unit(reader);
            }
            units.Add(unit);
        }
        return PushLoadedFragment(pathset, units);
    }

    private bool PushLoadedFragment(string pathset, IReadOnlyList<SourceUnit> units)
    {
        ProgramInfo programInfo = Analyzer.AnalyzeAndCheckBounds(units, _knownPredicates, BoundsCheckingMode.ErrorForBoundsMismatch);
        PushSourceFragment(pathset, units, programInfo);
        _out.WriteLine($"loaded {pathset}.");
        return EvalProgram(programInfo);
    }

    /// <summary>Parses a query: a predicate name or an atom with constants/variables.</summary>
    public Atom ParseQuery(string query)
    {
        if (query.Contains('('))
        {
            return Parser.ParseAtom(query);
        }
        foreach (PredicateSym sym in _knownPredicates.Keys)
        {
            if (sym.Symbol == query)
            {
                return Atom.NewQuery(sym);
            }
        }
        throw new MangleException($"predicate {query} not found");
    }

    /// <summary>Queries the interpreter's state.</summary>
    public List<Term> Query(Atom query)
    {
        var results = new List<Term>();
        foreach (Atom a in _simpleStore.GetFacts(query))
        {
            results.Add(a);
        }
        foreach (TemporalFact tf in _temporalStore.GetAllFacts(query))
        {
            results.Add(new TemporalAtom(tf.Atom, tf.Interval));
        }
        return results;
    }

    /// <summary>
    /// Queries the interpreter's state, returning the closed C# 15 union of
    /// fact shapes. A switch over the result is exhaustive by construction.
    /// </summary>
    public List<QueryFact> QueryFacts(Atom query)
    {
        var results = new List<QueryFact>();
        foreach (Term fact in Query(query))
        {
            results.Add(fact switch
            {
                Atom a => a,
                TemporalAtom ta => ta,
                _ => throw new MangleException($"unexpected query result {fact}"),
            });
        }
        return results;
    }

    /// <summary>Parses a query, queries the state, and prints the results.</summary>
    public bool QueryInteractive(string queryString)
    {
        Atom query = ParseQuery(queryString);
        var results = new List<string>();
        foreach (QueryFact fact in QueryFacts(query))
        {
            results.Add(fact switch
            {
                Atom a => a.DisplayString(),
                TemporalAtom ta => ta.DisplayString(),
            });
        }
        results.Sort(StringComparer.Ordinal);
        _out.WriteLine(string.Join("\n", results));
        if (results.Count == 0)
        {
            _out.WriteLine($"No entries for {query}.");
        }
        else
        {
            _out.WriteLine($"Found {results.Count} entries for {query}.");
        }
        return true;
    }

    /// <summary>Adds rule definitions to the interpreter's state.</summary>
    public bool Define(string clauseText)
    {
        string buffer = _buffer + clauseText;
        SourceUnit unit;
        try
        {
            unit = Parser.Unit(buffer);
        }
        catch (MangleException e)
        {
            throw new MangleException($"parsing failed: {e.Message}", e);
        }
        ResetInteractiveDefs(buffer);
        ProgramInfo programInfo;
        try
        {
            programInfo = Analyzer.AnalyzeOneUnit(unit, _knownPredicates);
        }
        catch (MangleException e)
        {
            throw new MangleException($"analysis failed: {e.Message}", e);
        }
        PushSourceFragment(InteractivePath, [unit], programInfo);
        try
        {
            EvalProgram(programInfo);
        }
        catch (MangleException e)
        {
            throw new MangleException($"evaluation failed: {e.Message}", e);
        }
        _out.WriteLine($"defined [{string.Join(", ", programInfo.Decls.Keys)}].");
        return true;
    }

    /// <summary>Resets the interpreter's state to before the last change.</summary>
    public void Pop()
    {
        if (_src.Count == 0)
        {
            _out.WriteLine("nothing to pop.");
            return;
        }
        if (HasInteractiveDefs())
        {
            ResetInteractiveDefs(string.Empty);
            _out.WriteLine("popped interactive defs.");
            return;
        }
        _out.WriteLine($"popped \"{_src[^1]}\".");
        PopSourceFragment();
    }

    public void ShowHelp()
    {
        _out.WriteLine("""
            <decl>.            adds declaration to interactive buffer
            <clause>.          adds clause to interactive buffer, evaluates.
            ?<predicate>       looks up predicate name and queries all facts
            ?<goal>            queries all facts that match goal
            ::load <path>      pops interactive buffer and loads source file at <path>
            ::help             display this help text
            ::pop              reset state to before interactive defs. or last load command
            ::show <predicate> shows information about predicate
            ::show all         shows information about all available predicates
            <Ctrl-D>           quit
            """);
    }

    /// <summary>Reads commands until end of input.</summary>
    public void Loop()
    {
        ShowHelp();
        while (true)
        {
            string? line = ReadLineWithPrompt(NormalPrompt);
            if (line is null)
            {
                return;
            }
            try
            {
                if (line == "::help")
                {
                    ShowHelp();
                }
                else if (line.StartsWith("::load ", StringComparison.Ordinal))
                {
                    Load(line["::load ".Length..]);
                }
                else if (line == "::pop")
                {
                    Pop();
                }
                else if (line.StartsWith("::show ", StringComparison.Ordinal))
                {
                    Show(line["::show ".Length..]);
                }
                else if (line.StartsWith('?'))
                {
                    QueryInteractive(line[1..]);
                }
                else
                {
                    string savedBuffer = _buffer;
                    string clauseText = line;
                    while (!clauseText.EndsWith('.') && !clauseText.EndsWith('!'))
                    {
                        string? next = ReadLineWithPrompt(ContinuedPrompt);
                        if (next is null)
                        {
                            return;
                        }
                        clauseText = clauseText + "\n" + next;
                    }
                    try
                    {
                        Define(clauseText);
                    }
                    catch (MangleException e)
                    {
                        _out.WriteLine($"definition failed: {e.Message}");
                        _buffer = savedBuffer;
                    }
                }
            }
            catch (MangleException e)
            {
                _out.WriteLine(e.Message);
            }
        }
    }

    private string? ReadLineWithPrompt(string prompt)
    {
        _out.Write(prompt + " ");
        _out.Flush();
        string? line = ReadLine is not null ? ReadLine(prompt) : Console.ReadLine();
        return line?.Trim();
    }

    /// <summary>Preloads declarations and clauses before interactive evaluation.</summary>
    public bool Preload(IReadOnlyList<SourceUnit> units, IFactStoreWithRemove store, IReadOnlyDictionary<PredicateSym, Decl> knownPredicates)
    {
        _simpleStore = store;
        UpdateCombinedStore();
        foreach ((PredicateSym sym, Decl decl) in knownPredicates)
        {
            _knownPredicates[sym] = decl;
        }
        return PushLoadedFragment(PreloadPathset, units);
    }

    private void PushSourceFragment(string pathset, IReadOnlyList<SourceUnit> units, ProgramInfo programInfo)
    {
        _src.Add(pathset);
        _sourceFragments[pathset] = new SourceFragment(units, programInfo, _simpleStore, _temporalStore);
        foreach (Decl decl in programInfo.Decls.Values)
        {
            _knownPredicates[decl.DeclaredAtom.Predicate] = decl;
        }
        _simpleStore = TeeingStore.New(_simpleStore);
        _temporalStore = TeeingTemporalStore.New(_temporalStore);
        UpdateCombinedStore();
    }

    private bool EvalProgram(ProgramInfo programInfo)
    {
        Mangle.Engine.Stats stats = Mangle.Engine.Engine.EvalProgramWithStats(
            programInfo, _store, Mangle.Engine.Engine.WithTemporalStore(_temporalStore));
        if (_stats.Count > 0)
        {
            bool showAllStats = _stats.Count == 1 && _stats[0] == "all";
            foreach (string name in _stats)
            {
                foreach ((PredicateSym pred, int stratum) in stats.PredToStratum)
                {
                    if (pred.Symbol == name || showAllStats)
                    {
                        _out.WriteLine($"[{pred.Symbol} {stats.Duration[stratum]} (stratum {stratum})]");
                    }
                }
            }
        }
        foreach (Func<IFactStore, bool> p in _postProcessors)
        {
            p(_store);
        }
        return true;
    }

    private SourceFragment? PopSourceFragment()
    {
        int l = _src.Count;
        if (l <= 0)
        {
            return null;
        }
        string path = _src[l - 1];
        SourceFragment f = _sourceFragments[path];
        _src.RemoveAt(l - 1);
        _sourceFragments.Remove(path);
        foreach (Decl decl in f.Program.Decls.Values)
        {
            _knownPredicates.Remove(decl.DeclaredAtom.Predicate);
        }
        _simpleStore = f.SimpleCheckpoint;
        _temporalStore = f.TemporalCheckpoint;
        UpdateCombinedStore();
        return f;
    }

    private bool HasInteractiveDefs() => _src.Count > 0 && _src[^1] == InteractivePath;

    private void ResetInteractiveDefs(string buffer)
    {
        if (HasInteractiveDefs())
        {
            PopSourceFragment();
        }
        _buffer = buffer;
    }
}
