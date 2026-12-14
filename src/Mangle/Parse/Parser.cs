using System.Globalization;
using System.Text;
using Antlr4.Runtime;
using Antlr4.Runtime.Tree;
using Mangle.Ast;
using Mangle.Parse.Gen;
using Mangle.Symbols;

namespace Mangle.Parse;

/// <summary>One parser error with source location.</summary>
public sealed record ParseError(string Message, int Line, int Column);

/// <summary>The result of parsing a source unit.</summary>
public sealed record SourceUnit(IReadOnlyList<Decl> Decls, IReadOnlyList<Clause> Clauses);

/// <summary>
/// Parses Mangle source into the AST. The ANTLR grammar is shared with the Go
/// implementation; this class mirrors the Go visitor.
/// </summary>
public sealed class Parser : MangleBaseVisitor<object?>, IAntlrErrorListener<IToken>, IAntlrErrorListener<int>
{
    private static readonly Atom PackageSym = new(Symbols.Symbols.Package, []);
    private static readonly Atom UseSym = new(Symbols.Symbols.Use, []);
    private static readonly Decl EmptyPackage = new(PackageSym, [NameAtom("")], []);

    private readonly string _input;
    private readonly List<ParseError> _errors = [];
    private MangleLexer? _lexer;
    private MangleParser? _parser;

    private Parser(string input) => _input = input;

    private void Init()
    {
        _lexer = new MangleLexer(new AntlrInputStream(_input), TextWriter.Null, TextWriter.Null);
        _lexer.RemoveErrorListeners();
        _lexer.AddErrorListener(this);
        _parser = new MangleParser(new CommonTokenStream(_lexer), TextWriter.Null, TextWriter.Null);
        _parser.RemoveErrorListeners();
        _parser.AddErrorListener(this);
    }

    /// <summary>Parses a complete source unit.</summary>
    public static SourceUnit Unit(string input)
    {
        var p = new Parser(input);
        p.Init();
        MangleParser.StartContext tree = p._parser!.start();
        p.CheckErrors();
        object? result = p.VisitStart(tree);
        p.CheckErrors();
        return (SourceUnit)result!;
    }

    /// <summary>Parses a complete source unit from a reader.</summary>
    public static SourceUnit Unit(TextReader reader) => Unit(reader.ReadToEnd());

    private void CheckErrors()
    {
        if (_errors.Count == 0)
        {
            return;
        }
        var sb = new StringBuilder();
        foreach (ParseError e in _errors)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{e.Line}:{e.Column} {e.Message}\n");
        }
        throw new MangleException(sb.ToString());
    }

    public override object? Visit(IParseTree tree) => tree.Accept(this);

    public override object? VisitStart(MangleParser.StartContext context) =>
        Visit(context.program()!);

    public override object? VisitProgram(MangleParser.ProgramContext context)
    {
        var decls = new List<Decl>();
        MangleParser.PackageDeclContext? packageDecl = context.packageDecl();
        decls.Add(packageDecl is not null ? (Decl)Visit(packageDecl)! : EmptyPackage);
        foreach (MangleParser.UseDeclContext u in context.useDecl())
        {
            decls.Add((Decl)Visit(u)!);
        }
        foreach (MangleParser.DeclContext d in context.decl())
        {
            decls.Add((Decl)Visit(d)!);
        }
        var clauses = new List<Clause>();
        foreach (MangleParser.ClauseContext c in context.clause())
        {
            clauses.Add((Clause)Visit(c)!);
        }
        return new SourceUnit(decls, clauses);
    }

    public override object? VisitPackageDecl(MangleParser.PackageDeclContext context)
    {
        string text = context.NAME().GetText();
        if (text != text.ToLowerInvariant())
        {
            AddError($"package names have to be lower-case: {text}", context.Start);
        }
        var descr = new List<Atom> { NameAtom(text) };
        if (context.atoms() is { } atoms)
        {
            descr.AddRange(((IReadOnlyList<Atom>)Visit(atoms)!));
        }
        return new Decl(PackageSym, descr, []);
    }

    public override object? VisitUseDecl(MangleParser.UseDeclContext context)
    {
        var descr = new List<Atom> { NameAtom(context.NAME().GetText()) };
        if (context.atoms() is { } atoms)
        {
            descr.AddRange(((IReadOnlyList<Atom>)Visit(atoms)!));
        }
        return new Decl(UseSym, descr, []);
    }

    public override object? VisitDecl(MangleParser.DeclContext context)
    {
        Atom atom = (Atom)Visit(context.atom())!;
        List<Atom>? descrAtoms = null;
        if (context.descrBlock() is { } descrBlock)
        {
            descrAtoms = [.. (IReadOnlyList<Atom>)Visit(descrBlock)!];
        }
        // 'temporal' is token T__0.
        if (context.GetToken(MangleParser.T__0, 0) is not null)
        {
            descrAtoms ??= [];
            descrAtoms.Add(Atom.New(DescrNames.Temporal));
        }
        var bounds = new List<BoundDecl>();
        foreach (MangleParser.BoundsBlockContext b in context.boundsBlock())
        {
            bounds.Add((BoundDecl)Visit(b)!);
        }
        InclusionConstraint? incl = null;
        if (context.constraintsBlock() is { } constraintsBlock)
        {
            incl = (InclusionConstraint)Visit(constraintsBlock)!;
        }
        try
        {
            return Decl.New(atom, descrAtoms, bounds, incl);
        }
        catch (MangleException e)
        {
            AddError(e.Message, context.Start);
            return new Decl(atom, [], []);
        }
    }

    public override object? VisitDescrBlock(MangleParser.DescrBlockContext context) =>
        Visit(context.atoms()!);

    public override object? VisitBoundsBlock(MangleParser.BoundsBlockContext context)
    {
        var baseTerms = new List<BaseTerm>();
        foreach (MangleParser.TermContext t in context.term())
        {
            object? term = Visit(t);
            if (term is BaseTerm baseTerm)
            {
                baseTerms.Add(baseTerm);
            }
            else
            {
                AddError($"expected base term got {term}", context.Start);
                baseTerms.Add(Constant.AnyBound);
            }
        }
        return new BoundDecl(baseTerms);
    }

    public override object? VisitConstraintsBlock(MangleParser.ConstraintsBlockContext context) =>
        new InclusionConstraint((IReadOnlyList<Atom>)Visit(context.atoms()!)!);

    public override object? VisitClause(MangleParser.ClauseContext context)
    {
        Atom head = (Atom)Visit(context.atom())!;
        Interval? headTime = null;
        if (context.temporalAnnotation() is { } tempAnnot)
        {
            headTime = (Interval?)Visit(tempAnnot);
        }

        if (context.COLONDASH() is not null || context.LONGLEFTDOUBLEARROW() is not null)
        {
            Body body = (Body)Visit(context.clauseBody()!)!;
            return new Clause(head, headTime, body.Premises, body.Transform);
        }
        return new Clause(head, headTime, null);
    }

    private sealed record Body(IReadOnlyList<Term> Premises, Transform? Transform);

    public override object? VisitClauseBody(MangleParser.ClauseBodyContext context)
    {
        var premises = new List<Term>();
        foreach (MangleParser.LiteralOrFmlContext litOrFml in context.literalOrFml())
        {
            if (Visit(litOrFml) is Term term)
            {
                premises.Add(term);
            }
        }

        var transforms = new List<Transform>();
        foreach (MangleParser.TransformContext t in context.transform())
        {
            transforms.Add((Transform)Visit(t)!);
        }
        Transform? head = null;
        for (int i = transforms.Count - 1; i >= 0; i--)
        {
            head = transforms[i].Statements.Count == 0 && transforms[i].Next is null
                ? head
                : new Transform(transforms[i].Statements, head);
        }
        return new Body(premises, head);
    }

    public override object? VisitTransform(MangleParser.TransformContext context)
    {
        var stmts = new List<TransformStmt>();
        if (context.DO() is not null)
        {
            object? term = Visit(context.term()!);
            if (term is not ApplyFn apply)
            {
                AddError($"expected fn application got {term}", context.term()!.Start);
                return new Transform([]);
            }
            stmts.Add(new TransformStmt(null, apply));
        }
        foreach (MangleParser.LetStmtContext l in context.letStmt())
        {
            stmts.Add((TransformStmt)Visit(l)!);
        }
        return new Transform(stmts);
    }

    public override object? VisitLetStmt(MangleParser.LetStmtContext context)
    {
        var v = new Variable(context.VARIABLE().GetText());
        object? rhs = Visit(context.term()!);
        if (rhs is not ApplyFn apply)
        {
            AddError($"expected fn application got {rhs}", context.term()!.Start);
            return new TransformStmt(v, new ApplyFn(new FunctionSym("fn:b0rk", 0), []));
        }
        return new TransformStmt(v, apply);
    }

    public override object? VisitLiteralOrFml(MangleParser.LiteralOrFmlContext context)
    {
        object? first = Visit(context.term(0)!);
        Term term = first as Term ?? Atom.New("br0ken");

        if (context.BANG() is not null)
        {
            if (term is not Atom negatedAtom)
            {
                AddError($"not a literal or fml: {context.term(0)!.GetText()}", context.term(0)!.Start);
                return new NegAtom(Atom.New("br0ken"));
            }
            return new NegAtom(negatedAtom);
        }

        TemporalOperator? tempOp = null;
        if (context.temporalOperator() is { } tempOpCtx)
        {
            tempOp = (TemporalOperator?)Visit(tempOpCtx);
        }

        Interval? tempAnnot = null;
        if (context.temporalAnnotation() is { } tempAnnotCtx)
        {
            tempAnnot = (Interval?)Visit(tempAnnotCtx);
        }

        if (context.EQ() is null && context.BANGEQ() is null && context.LESS() is null &&
            context.LESSEQ() is null && context.GREATER() is null && context.GREATEREQ() is null)
        {
            if (term is Atom atom)
            {
                if (tempOp is not null || tempAnnot is not null)
                {
                    return new TemporalLiteral(atom, tempOp, tempAnnot);
                }
                return atom;
            }
            AddError($"parse error: {context.GetText()}", context.Start);
            return Atom.New("br0ken");
        }

        BaseTerm left = term as BaseTerm ?? Constant.AnyBound;
        if (term is not BaseTerm)
        {
            AddError($"not a base term: {context.term(0)!.GetText()}", context.term(0)!.Start);
        }
        object? second = Visit(context.term(1)!);
        BaseTerm right = second as BaseTerm ?? Constant.AnyBound;
        if (second is not BaseTerm)
        {
            AddError($"not a base term: {context.term(1)!.GetText()}", context.term(1)!.Start);
        }

        if (context.EQ() is not null)
        {
            return new Eq(left, right);
        }
        if (context.BANGEQ() is not null)
        {
            return new Ineq(left, right);
        }
        if (context.LESS() is not null)
        {
            return Atom.New(":lt", left, right);
        }
        if (context.LESSEQ() is not null)
        {
            return Atom.New(":le", left, right);
        }
        if (context.GREATER() is not null)
        {
            return Atom.New(":gt", left, right);
        }
        return Atom.New(":ge", left, right);
    }

    public override object? VisitVar(MangleParser.VarContext context) =>
        new Variable(context.VARIABLE().GetText());

    public override object? VisitConst(MangleParser.ConstContext context)
    {
        try
        {
            return Constant.Name(context.CONSTANT().GetText());
        }
        catch (MangleException e)
        {
            AddError(e.Message, context.Start);
            return Constant.AnyBound;
        }
    }

    public override object? VisitNum(MangleParser.NumContext context)
    {
        if (!long.TryParse(context.NUMBER().GetText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long num))
        {
            AddError($"invalid number: {context.NUMBER().GetText()}", context.Start);
            return Constant.Number(-1);
        }
        return Constant.Number(num);
    }

    public override object? VisitFloat(MangleParser.FloatContext context)
    {
        if (!double.TryParse(context.FLOAT().GetText(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            AddError($"invalid float: {context.FLOAT().GetText()}", context.Start);
            return Constant.Float64(-1);
        }
        return Constant.Float64(value);
    }

    public override object? VisitStr(MangleParser.StrContext context)
    {
        string text = context.STRING().GetText();
        text = text[1..^1];
        try
        {
            return Constant.String(Serde.Unescape(text, false));
        }
        catch (MangleException e)
        {
            AddError(e.Message, context.Start);
            return Constant.String("<BAD>");
        }
    }

    public override object? VisitBStr(MangleParser.BStrContext context)
    {
        string text = context.BYTESTRING().GetText();
        text = text[2..^1];
        try
        {
            return Constant.Bytes(Serde.Unescape(text, true));
        }
        catch (MangleException e)
        {
            AddError(e.Message, context.Start);
            return Constant.Bytes("<BAD>");
        }
    }

    public override object? VisitAppl(MangleParser.ApplContext context)
    {
        string name = context.NAME().GetText();
        var args = new List<BaseTerm>();
        foreach (MangleParser.TermContext e in context.term())
        {
            object? arg = Visit(e);
            if (arg is BaseTerm baseTerm)
            {
                args.Add(baseTerm);
            }
            else
            {
                AddError($"expected base term got {arg}", e.Start);
                if (!name.StartsWith("fn:", StringComparison.Ordinal))
                {
                    args.Add(Constant.AnyBound);
                }
            }
        }
        if (name.StartsWith("fn:", StringComparison.Ordinal))
        {
            return new ApplyFn(new FunctionSym(name, args.Count), args);
        }
        return new Atom(new PredicateSym(name, args.Count), args);
    }

    public override object? VisitMap(MangleParser.MapContext context) =>
        new ApplyFn(new FunctionSym("fn:map", -1), CollectBaseTerms(context.term(), context));

    public override object? VisitStruct(MangleParser.StructContext context) =>
        new ApplyFn(new FunctionSym("fn:struct", -1), CollectBaseTerms(context.term(), context));

    public override object? VisitList(MangleParser.ListContext context) =>
        new ApplyFn(new FunctionSym("fn:list", -1), CollectBaseTerms(context.term(), context));

    private List<BaseTerm> CollectBaseTerms(MangleParser.TermContext[] terms, ParserRuleContext context)
    {
        var args = new List<BaseTerm>();
        foreach (MangleParser.TermContext e in terms)
        {
            object? arg = Visit(e);
            if (arg is BaseTerm baseTerm)
            {
                args.Add(baseTerm);
            }
            else
            {
                AddError($"expected base term got {arg}", e.Start);
                args.Add(Constant.AnyBound);
            }
        }
        return args;
    }

    public override object? VisitAtom(MangleParser.AtomContext context)
    {
        object? term = Visit(context.term()!);
        if (term is Atom atom)
        {
            return atom;
        }
        AddError($"expected atom got {term}", context.Start);
        return Atom.New("b0rken");
    }

    public override object? VisitAtoms(MangleParser.AtomsContext context)
    {
        var atoms = new List<Atom>();
        foreach (MangleParser.AtomContext e in context.atom())
        {
            atoms.Add((Atom)Visit(e)!);
        }
        return atoms;
    }

    public override object? VisitDotType(MangleParser.DotTypeContext context)
    {
        string typename = context.DOT_TYPE().GetText()[1..];
        var baseterms = new List<BaseTerm>();
        foreach (MangleParser.MemberContext e in context.member())
        {
            baseterms.AddRange((IReadOnlyList<BaseTerm>)Visit(e)!);
        }
        return new ApplyFn(new FunctionSym("fn:" + typename, -1), baseterms);
    }

    public override object? VisitMember(MangleParser.MemberContext context)
    {
        var baseterms = new List<BaseTerm>();
        foreach (MangleParser.TermContext e in context.term())
        {
            object? term = Visit(e);
            if (term is BaseTerm baseTerm)
            {
                baseterms.Add(baseTerm);
            }
            else
            {
                AddError($"expected base term got {term}", e.Start);
                baseterms.Add(Constant.AnyBound);
            }
        }
        if (context.GetText().StartsWith("opt", StringComparison.Ordinal))
        {
            return new List<BaseTerm> { new ApplyFn(new FunctionSym("fn:opt", -1), baseterms) };
        }
        return baseterms;
    }

    public override object? VisitTemporalAnnotation(MangleParser.TemporalAnnotationContext context)
    {
        MangleParser.TemporalBoundContext[] bounds = context.temporalBound();
        if (bounds.Length == 0)
        {
            AddError("temporal annotation requires at least one bound", context.Start);
            return null;
        }

        var start = (TemporalBound)Visit(bounds[0])!;
        TemporalBound end = bounds.Length > 1 ? (TemporalBound)Visit(bounds[1])! : start;

        if (start.Type == TemporalBoundType.VariableBound && start.Variable.Symbol == "_")
        {
            start = TemporalBound.NegativeInfinity();
        }
        if (end.Type == TemporalBoundType.VariableBound && end.Variable.Symbol == "_")
        {
            end = TemporalBound.PositiveInfinity();
        }

        return Mangle.Ast.Interval.New(start, end);
    }

    public override object? VisitTemporalBound(MangleParser.TemporalBoundContext context)
    {
        if (context.TIMESTAMP() is { } ts)
        {
            string text = ts.GetText();
            try
            {
                return TemporalBound.FromTimestamp(DurationParser.ParseTimestamp(text));
            }
            catch (MangleException e)
            {
                AddError($"invalid timestamp \"{text}\": {e.Message}", context.Start);
                return default(TemporalBound);
            }
        }

        if (context.DURATION() is { } dur)
        {
            string text = dur.GetText();
            try
            {
                return TemporalBound.FromDuration(TimeSpan.FromTicks(DurationParser.ParseWithDays(text) / 100));
            }
            catch (MangleException e)
            {
                AddError($"invalid duration \"{text}\": {e.Message}", context.Start);
                return default(TemporalBound);
            }
        }

        if (context.VARIABLE() is { } v)
        {
            return TemporalBound.NewVariableBound(new Variable(v.GetText()));
        }

        if (context.GetText() == "now")
        {
            return TemporalBound.Now();
        }

        AddError("unknown temporal bound", context.Start);
        return default(TemporalBound);
    }

    public override object? VisitTemporalOperator(MangleParser.TemporalOperatorContext context)
    {
        MangleParser.TemporalBoundContext[] bounds = context.temporalBound();
        if (bounds.Length != 2)
        {
            AddError("temporal operator requires exactly two bounds", context.Start);
            return null;
        }

        // Negative durations are rejected: direction comes from the operator.
        foreach (MangleParser.TemporalBoundContext boundCtx in bounds)
        {
            if (boundCtx.DURATION() is { } dur)
            {
                string text = dur.GetText();
                if (text.StartsWith('-'))
                {
                    AddError(
                        $"negative duration \"{text}\" not allowed in temporal operator; use the operator type to indicate direction (e.g., <-[...] for past, <+[...] for future)",
                        boundCtx.Start);
                }
            }
        }

        var start = (TemporalBound)Visit(bounds[0])!;
        var end = (TemporalBound)Visit(bounds[1])!;
        Interval interval = Mangle.Ast.Interval.New(start, end);

        TemporalOperatorType opType;
        if (context.DIAMONDMINUS() is not null)
        {
            opType = TemporalOperatorType.DiamondMinus;
        }
        else if (context.BOXMINUS() is not null)
        {
            opType = TemporalOperatorType.BoxMinus;
        }
        else if (context.DIAMONDPLUS() is not null)
        {
            opType = TemporalOperatorType.DiamondPlus;
        }
        else if (context.BOXPLUS() is not null)
        {
            opType = TemporalOperatorType.BoxPlus;
        }
        else
        {
            AddError("unknown temporal operator", context.Start);
            return null;
        }

        return new TemporalOperator(opType, interval);
    }

    private void AddError(string message, IToken token) => _errors.Add(new ParseError(message, token.Line, token.Column));

    private void AddError(string message, ParserRuleContext context) => AddError(message, context.Start);

    public void SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol, int line, int charPositionInLine, string msg, RecognitionException e) =>
        _errors.Add(new ParseError(msg, line, charPositionInLine));

    void IAntlrErrorListener<int>.SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol, int line, int charPositionInLine, string msg, RecognitionException e) =>
        _errors.Add(new ParseError(msg, line, charPositionInLine));

    private static Atom NameAtom(string name) => Atom.New("name", Constant.String(name));

    /// <summary>Parses a predicate name. Returns an empty string if the input is not a name.</summary>
    public static string PredicateName(string s)
    {
        var p = new Parser(s);
        p.Init();
        IToken tok = p._lexer!.NextToken();
        p.CheckErrors();
        return tok.Type == MangleLexer.NAME ? tok.Text : string.Empty;
    }

    /// <summary>Parses a single clause.</summary>
    public static Mangle.Ast.Clause ParseClause(string s)
    {
        var p = new Parser(s);
        p.Init();
        MangleParser.ClauseContext tree = p._parser!.clause();
        p.CheckErrors();
        var clause = (Mangle.Ast.Clause)p.VisitClause(tree)!;
        p.CheckErrors();
        return clause;
    }

    /// <summary>Parses a term, equality or inequality.</summary>
    public static Mangle.Ast.Term ParseLiteralOrFormula(string s)
    {
        var p = new Parser(s);
        p.Init();
        MangleParser.LiteralOrFmlContext tree = p._parser!.literalOrFml();
        p.CheckErrors();
        var term = (Mangle.Ast.Term)p.VisitLiteralOrFml(tree)!;
        p.CheckErrors();
        return term;
    }

    /// <summary>Parses a term.</summary>
    public static Mangle.Ast.Term ParseTerm(string s)
    {
        var p = new Parser(s);
        p.Init();
        MangleParser.TermContext tree = p._parser!.term();
        p.CheckErrors();
        var term = (Mangle.Ast.Term)p.Visit(tree)!;
        p.CheckErrors();
        return term;
    }

    /// <summary>Parses a base term.</summary>
    public static Mangle.Ast.BaseTerm ParseBaseTerm(string s)
    {
        Mangle.Ast.Term term = ParseTerm(s);
        if (term is Mangle.Ast.BaseTerm baseTerm)
        {
            return baseTerm;
        }
        throw new MangleException($"not a base term: {term} ({term.GetType()})");
    }

    /// <summary>Parses an atom.</summary>
    public static Mangle.Ast.Atom ParseAtom(string s)
    {
        Mangle.Ast.Term term = ParseTerm(s);
        if (term is Mangle.Ast.Atom atom)
        {
            return atom;
        }
        throw new MangleException($"not an atom: {term} ({term.GetType()})");
    }
}
