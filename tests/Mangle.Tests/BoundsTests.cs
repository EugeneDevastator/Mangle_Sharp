using Mangle.Analysis;
using Mangle.Parse;
using Xunit;
using P = Mangle.Parse.Parser;

namespace Mangle.Tests;

public class BoundsTests
{
    private static ProgramInfo Analyze(string source, BoundsCheckingMode mode) =>
        Analyzer.AnalyzeAndCheckBounds([P.Unit(source)], null, mode);

    [Fact]
    public void AcceptsConformingProgram()
    {
        ProgramInfo info = Analyze("""
            Decl foo(X) bound [/string].
            foo("a").
            Decl bar(X) bound [/string].
            Decl baz(X) bound [/string].
            bar(X) :- baz(X).
            """, BoundsCheckingMode.ErrorForBoundsMismatch);
        Assert.NotEmpty(info.InitialFacts);
    }

    [Fact]
    public void RejectsNonConformingUnitClause()
    {
        Assert.Throws<MangleException>(() => Analyze("""
            Decl foo(X) bound [/string].
            foo(123).
            """, BoundsCheckingMode.ErrorForBoundsMismatch));
    }

    [Fact]
    public void RejectsNonConformingRule()
    {
        Assert.Throws<MangleException>(() => Analyze("""
            Decl foo(X) bound [/number].
            Decl bar(X) bound [/string].
            foo(X) :- bar(X).
            """, BoundsCheckingMode.ErrorForBoundsMismatch));
    }

    [Fact]
    public void AcceptsStringConcatenation()
    {
        Analyze("""
            Decl bar(T) bound [/string].
            bar(T) :- T = fn:string:concat("A", 123).
            """, BoundsCheckingMode.ErrorForBoundsMismatch);
    }

    [Fact]
    public void RejectsArithmeticOnStrings()
    {
        Assert.Throws<MangleException>(() => Analyze("""
            Decl foo(X) bound [/number].
            Decl bar(X) bound [/string].
            foo(X) :- bar(X), X = fn:plus(X, 1).
            """, BoundsCheckingMode.ErrorForBoundsMismatch));
    }

    [Fact]
    public void RejectsMatchFieldOnMissingField()
    {
        Assert.Throws<MangleException>(() => Analyze("""
            Decl foo(X) bound [/string].
            foo(X) :- Z = { /a: "s" }, :match_field(Z, /b, X).
            """, BoundsCheckingMode.ErrorForBoundsMismatch));
    }

    [Fact]
    public void NoBoundsCheckingIgnoresMismatch()
    {
        ProgramInfo info = Analyze("""
            Decl foo(X) bound [/string].
            foo(123).
            """, BoundsCheckingMode.NoBoundsChecking);
        Assert.NotEmpty(info.InitialFacts);
    }

    [Fact]
    public void LogModeDoesNotThrow()
    {
        ProgramInfo info = Analyze("""
            Decl foo(X) bound [/string].
            foo(123).
            """, BoundsCheckingMode.LogBoundsMismatch);
        Assert.NotEmpty(info.InitialFacts);
    }
}
