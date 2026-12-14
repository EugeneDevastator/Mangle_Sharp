using Mangle.Analysis;
using Mangle.Ast;
using Mangle.Builtin;
using Mangle.Factstore;
using Mangle.Parse;
using Mangle.UnionFind;
using Xunit;
using B = Mangle.Builtin.Builtin;
using P = Mangle.Parse.Parser;
using RW = Mangle.Rewrite.Rewrite;
using S = Mangle.Symbols.Symbols;

namespace Mangle.Tests;

/// <summary>
/// Ports of:
/// mangle_GO/analysis/unify_typeexpr_test.go,
/// mangle_GO/rewrite/rewrite_test.go,
/// mangle_GO/factstore/collision_test.go,
/// mangle_GO/builtin/stringmatches_test.go,
/// mangle_GO/functional/temporal_test.go and
/// mangle_GO/parse/parse_strings_test.go.
/// </summary>
public class MiscFullTests
{
    // ------------------------------------------------------------------
    // Helpers.
    // ------------------------------------------------------------------

    private static Clause MiscFullClause(string source) => P.ParseClause(source);

    private static void MiscFullCheckBounds(string source, bool wantErr)
    {
        SourceUnit unit = P.Unit(source);
        if (wantErr)
        {
            Assert.Throws<MangleException>(() =>
                Analyzer.AnalyzeAndCheckBounds(
                    [unit], null, BoundsCheckingMode.ErrorForBoundsMismatch));
            return;
        }
        Analyzer.AnalyzeAndCheckBounds([unit], null, BoundsCheckingMode.ErrorForBoundsMismatch);
    }

    // Returns true if the predicates of the premises are as expected.
    // This is necessary since we cannot predict the order of predicates.
    private static bool MiscFullSamePremiseSyms(
        IReadOnlyList<Term> premises, PredicateSym[] expectedSyms)
    {
        for (int i = 0; i < premises.Count; i++)
        {
            if (premises[i] is not Atom atom)
            {
                continue;
            }
            if (i >= expectedSyms.Length)
            {
                return false;
            }
            if (!atom.Predicate.Equals(expectedSyms[i]))
            {
                return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------------
    // analysis/unify_typeexpr_test.go
    // ------------------------------------------------------------------

    // Regression tests for type expression unification in bounds checking
    // (unionfind.UnifyTypeExpr via checkFunApply).
    [Fact]
    public void MiscFullUnifyTypeExprChecking()
    {
        (string Name, string Src, bool WantErr)[] tests =
        [
            // fn:float:sum over floats works (its signature relates the
            // result to the element type of the list argument).
            ("float:sum of floats", "result(X) :- X = fn:float:sum([1.5, 2.5]).", false),
            ("float:max of floats", "result(X) :- X = fn:float:max([1.5, 2.5]).", false),
            // The runtime rejects number elements in float reducers, so
            // the type checker must reject them as well.
            ("float:sum of numbers", "result(X) :- X = fn:float:sum([1, 2]).", true),
            ("float:max of numbers", "result(X) :- X = fn:float:max([1, 2]).", true),
            // Mismatching element types are rejected (the unification
            // error used to be dropped inside the unifier).
            ("list:contains over mismatched element type",
                "result(X) :- X = fn:list:contains([1, 2], 'a').", true),
        ];

        foreach ((string _, string src, bool wantErr) in tests)
        {
            MiscFullCheckBounds(src, wantErr);
        }
    }

    // The /any bound must not conflict with concrete types: a variable
    // holding a value of an /any-typed predicate can be passed to a
    // function whose other argument fixes the type variable.
    [Fact]
    public void MiscFullUnifyTypeExprCheckingAnyBound()
    {
        const string src = """
            Decl p(X)
              bound [/any].

            result(X) :- p(Y), X = fn:list:contains([1, 2], Y).
            """;
        MiscFullCheckBounds(src, false);
    }

    // ------------------------------------------------------------------
    // rewrite/rewrite_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void MiscFullRewrite()
    {
        StratifiableProgram got = RW.RewriteProgram(new StratifiableProgram
        {
            EdbPredicates = new HashSet<PredicateSym>
            {
                new("num", 1),
                new("succ", 2),
            },
            IdbPredicates = new HashSet<PredicateSym>
            {
                new("odd", 1),
            },
            Rules =
            [
                MiscFullClause("count(A) :- odd(X), succ(Y, Z) |> do fn:group_by(), let Z = fn:count()."),
            ],
        });

        (PredicateSym HeadSym, PredicateSym[] PremiseSyms)[] want =
        [
            (
                new PredicateSym("count1__tmp", 3),
                [new PredicateSym("odd", 1), new PredicateSym("succ", 2)]
            ),
            (
                new PredicateSym("count", 1),
                [new PredicateSym("count1__tmp", 3)]
            ),
        ];

        foreach ((PredicateSym headSym, PredicateSym[] premiseSyms) in want)
        {
            bool found = got.Rules.Any(actual =>
                actual.Head.Predicate.Equals(headSym) &&
                MiscFullSamePremiseSyms(actual.Premises ?? [], premiseSyms));
            Assert.True(found,
                $"expected to find {headSym} with premises [{string.Join(", ", premiseSyms)}] " +
                $"actual clauses [{string.Join(", ", got.Rules)}]");
        }
    }

    [Fact]
    public void MiscFullRewriteOdd()
    {
        StratifiableProgram got = RW.RewriteProgram(new StratifiableProgram
        {
            EdbPredicates = new HashSet<PredicateSym>(),
            IdbPredicates = new HashSet<PredicateSym>(),
            Rules =
            [
                MiscFullClause("count(A) :- X = 3 |> do fn:group_by(X), let A = fn:count()."),
            ],
        });

        (PredicateSym HeadSym, PredicateSym[] PremiseSyms)[] want =
        [
            (
                new PredicateSym("count1__tmp", 1),
                []
            ),
            (
                new PredicateSym("count", 1),
                [new PredicateSym("count1__tmp", 1)]
            ),
        ];

        foreach ((PredicateSym headSym, PredicateSym[] premiseSyms) in want)
        {
            bool found = got.Rules.Any(actual =>
                actual.Head.Predicate.Equals(headSym) &&
                MiscFullSamePremiseSyms(actual.Premises ?? [], premiseSyms));
            Assert.True(found,
                $"expected to find {headSym} with premises [{string.Join(", ", premiseSyms)}] " +
                $"actual clauses [{string.Join(", ", got.Rules)}]");
        }
    }

    // ------------------------------------------------------------------
    // factstore/collision_test.go
    // ------------------------------------------------------------------

    // A constant's hash does not include its type, so p(/abc), p("/abc") and
    // p(b"/abc") share a hash, and so do a number, a time and a duration with
    // the same value. Every store must keep such facts apart: add each one,
    // find each one, and not report one that was never added.
    [Fact]
    public void MiscFullFactsThatShareAHashAreKeptApart()
    {
        Constant name = Constant.Name("/abc");
        (string Name, Atom[] Atoms)[] groups =
        [
            ("name/string/bytes",
                [
                    Atom.New("p", name),
                    Atom.New("p", Constant.String("/abc")),
                    Atom.New("p", Constant.Bytes("/abc")),
                ]),
            ("number/time/duration",
                [
                    Atom.New("p", Constant.Number(5)),
                    Atom.New("p", Constant.Time(5)),
                    Atom.New("p", Constant.Duration(5)),
                ]),
            ("two arguments",
                [
                    Atom.New("q", name, Constant.Number(5)),
                    Atom.New("q", Constant.String("/abc"), Constant.Time(5)),
                ]),
        ];

        (string Name, Func<IFactStore> Create)[] stores =
        [
            ("SimpleInMemoryStore", () => new SimpleInMemoryStore()),
            ("IndexedInMemoryStore", () => new IndexedInMemoryStore()),
            ("MultiIndexedInMemoryStore", () => new MultiIndexedInMemoryStore()),
            ("MultiIndexedArrayInMemoryStore", () => new MultiIndexedArrayInMemoryStore()),
            ("MergedStore", () =>
                MergedStore.New([new SimpleInMemoryStore()], new SimpleInMemoryStore())),
            ("ConcurrentFactStore", () => new ConcurrentFactStore(new SimpleInMemoryStore())),
        ];

        foreach ((string storeName, Func<IFactStore> create) in stores)
        {
            foreach ((string groupName, Atom[] group) in groups)
            {
                string caseName = $"{storeName}/{groupName}";
                IFactStore fs = create();

                for (int i = 0; i < group.Length; i++)
                {
                    Atom a = group[i];
                    for (int j = i; j < group.Length; j++)
                    {
                        Atom later = group[j];
                        Assert.False(fs.Contains(later),
                            $"{caseName}: Contains({later})=true before it was added");
                    }
                    Assert.True(fs.Add(a), $"{caseName}: Add({a})=false want true");
                    Assert.False(fs.Add(a), $"{caseName}: 2nd Add({a})=true want false");
                }

                var got = new List<string>();
                foreach (Atom fact in fs.GetFacts(Atom.NewQuery(group[0].Predicate)))
                {
                    got.Add(fact.ToString());
                }
                Assert.True(got.Count == group.Length,
                    $"{caseName}: GetFacts found [{string.Join(", ", got)}], " +
                    $"want all of [{string.Join(", ", group.Select(a => a.ToString()))}]");

                Assert.True(fs.EstimateFactCount() == group.Length,
                    $"{caseName}: EstimateFactCount()={fs.EstimateFactCount()} want {group.Length}");

                if (fs is not IFactStoreWithRemove fsr)
                {
                    continue;
                }
                Assert.True(fsr.Remove(group[0]),
                    $"{caseName}: Remove({group[0]})=false want true");
                Assert.False(fsr.Contains(group[0]),
                    $"{caseName}: Contains({group[0]})=true after Remove");
                for (int i = 1; i < group.Length; i++)
                {
                    Assert.True(fsr.Contains(group[i]),
                        $"{caseName}: Remove({group[0]}) also removed {group[i]}");
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // builtin/stringmatches_test.go
    // ------------------------------------------------------------------

    private static bool MiscFullDecideMatches(Constant subject, Constant pattern)
    {
        Atom atom = Atom.New(S.StringMatches.Symbol, subject, pattern);
        MangleUnionFind subst = MangleUnionFind.New();
        DecideResult result = B.Decide(atom, subst);
        return result.Ok;
    }

    [Fact]
    public void MiscFullStringMatches()
    {
        (string Name, string Subject, string Pattern, bool Want)[] tests =
        [
            ("anchored, matching", "dev", "^[a-z-]+$", true),
            ("anchored, not matching", "Dev1", "^[a-z-]+$", false),
            ("unanchored matches a substring", "a-migration-file", "migration", true),
            ("a pattern matching nothing in the subject", "abc", "xyz", false),
            ("the empty pattern matches everything", "anything", "", true),
            ("the empty subject matches an anchored empty pattern", "", "^$", true),
            ("alternation", "stg", "^(dev|qa|stg|prd)$", true),
            ("alternation, absent branch", "sandbox", "^(dev|qa|stg|prd)$", false),
        ];

        foreach ((string name, string subject, string pattern, bool want) in tests)
        {
            bool got = MiscFullDecideMatches(Constant.String(subject), Constant.String(pattern));
            Assert.True(got == want,
                $"{name}: :string:matches(\"{subject}\", \"{pattern}\") = {got}, want {want}");
        }
    }

    // AN INVALID PATTERN IS AN ERROR, NOT A FALSE.
    [Fact]
    public void MiscFullStringMatchesRefusesAnInvalidPattern()
    {
        MangleException err = Assert.Throws<MangleException>(() =>
            MiscFullDecideMatches(Constant.String("anything"), Constant.String("([unclosed")));
        Assert.Contains("does not compile", err.Message, StringComparison.Ordinal);
    }

    // A NON-STRING SUBJECT IS A SILENT false, like :string:contains,
    // :string:starts_with and :string:ends_with.
    [Fact]
    public void MiscFullStringMatchesFiltersANonStringSubject()
    {
        bool ok = MiscFullDecideMatches(Constant.Number(42), Constant.String("^[0-9]+$"));
        Assert.False(ok, "a non-string subject matched");
    }

    [Fact]
    public void MiscFullStringMatchesRefusesANonStringPattern()
    {
        MangleException err = Assert.Throws<MangleException>(() =>
            MiscFullDecideMatches(Constant.String("42"), Constant.Number(42)));
        Assert.Contains("2nd argument", err.Message, StringComparison.Ordinal);
    }

    // THE CACHE MUST NOT CHANGE AN ANSWER.
    [Fact]
    public void MiscFullTheCompiledPatternCacheDoesNotConfuseTwoPatterns()
    {
        for (int i = 0; i < 3; i++)
        {
            bool ok1 = MiscFullDecideMatches(Constant.String("dev"), Constant.String("^dev$"));
            Assert.True(ok1, $"round {i}: ^dev$ against \"dev\" = {ok1}, want true");
            bool ok2 = MiscFullDecideMatches(Constant.String("dev"), Constant.String("^prd$"));
            Assert.False(ok2,
                $"round {i}: ^prd$ against \"dev\" = {ok2} — the cache returned another pattern");
        }
    }

    // AND AN INVALID PATTERN IS NOT CACHED AS A FAILURE.
    [Fact]
    public void MiscFullAnInvalidPatternRefusesEveryTime()
    {
        for (int i = 0; i < 3; i++)
        {
            Assert.Throws<MangleException>(() =>
                MiscFullDecideMatches(Constant.String("x"), Constant.String("([unclosed")));
        }
    }

    // ------------------------------------------------------------------
    // functional/temporal_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void MiscFullIntervalStart()
    {
        (string Name, long Start, long End, long Want)[] tests =
        [
            ("simple interval", 1000, 2000, 1000),
            ("point interval", 1500, 1500, 1500),
            ("negative start", -1000, 1000, -1000),
        ];

        foreach ((string name, long start, long end, long want) in tests)
        {
            Constant interval = Constant.Pair(Constant.Time(start), Constant.Time(end));
            Constant result = Functional.Eval.EvalApplyFn(
                new ApplyFn(S.IntervalStart, [interval]), null);
            long got = result.TimeValue();
            Assert.True(got == want, $"{name}: fn:interval:start got {got}, want {want}");
        }
    }

    [Fact]
    public void MiscFullIntervalEnd()
    {
        (string Name, long Start, long End, long Want)[] tests =
        [
            ("simple interval", 1000, 2000, 2000),
            ("point interval", 1500, 1500, 1500),
        ];

        foreach ((string name, long start, long end, long want) in tests)
        {
            Constant interval = Constant.Pair(Constant.Time(start), Constant.Time(end));
            Constant result = Functional.Eval.EvalApplyFn(
                new ApplyFn(S.IntervalEnd, [interval]), null);
            long got = result.TimeValue();
            Assert.True(got == want, $"{name}: fn:interval:end got {got}, want {want}");
        }
    }

    [Fact]
    public void MiscFullIntervalDuration()
    {
        (string Name, long Start, long End, long Want)[] tests =
        [
            ("simple interval", 1000, 2000, 1000),
            ("point interval", 1500, 1500, 0),
            ("large duration", 0, 1000000000, 1000000000),
        ];

        foreach ((string name, long start, long end, long want) in tests)
        {
            Constant interval = Constant.Pair(Constant.Time(start), Constant.Time(end));
            Constant result = Functional.Eval.EvalApplyFn(
                new ApplyFn(S.IntervalDuration, [interval]), null);
            long got = result.DurationValue();
            Assert.True(got == want, $"{name}: fn:interval:duration got {got}, want {want}");
        }
    }

    [Fact]
    public void MiscFullIntervalFunctionsErrors()
    {
        // Wrong argument count.
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(
            new ApplyFn(S.IntervalStart, [Constant.Time(1), Constant.Time(2)]), null));

        // Wrong type (not a pair).
        Assert.Throws<MangleException>(() => Functional.Eval.EvalApplyFn(
            new ApplyFn(S.IntervalStart, [Constant.Time(1)]), null));
    }

    // ------------------------------------------------------------------
    // parse/parse_strings_test.go
    // ------------------------------------------------------------------

    [Fact]
    public void MiscFullParseStringConstant()
    {
        (string Name, string Str, BaseTerm Want)[] tests =
        [
            ("string with newline", "\"hello\\\n\nworld\"", Constant.String("hello\n\nworld")),
            ("string constant, double quote", "\"hello\"", Constant.String("hello")),
            ("bytestring constant, double quote", "b\"hello\"", Constant.Bytes("hello")),
            ("string constant, single quote", "'hello'", Constant.String("hello")),
            ("string constant, single quote containing double quote",
                "'he\"llo'", Constant.String("he\"llo")),
            ("string constant escaped",
                "\"he\\\\ll\\\"o\"", Constant.String("he\\ll\"o")),
            ("string byte and unicode escape",
                "\"\\x68\\u{0065}ll\\\"o\"", Constant.String("hell\"o")),
            ("byte string byte escape",
                "b\"\\x80\\x81\\x82\\n\"", Constant.Bytes(new byte[] { 0x80, 0x81, 0x82, 0x0A })),
            ("string emoji", "\"\\u{01f624}\"", Constant.String("\U0001f624")),
        ];

        foreach ((string name, string str, BaseTerm want) in tests)
        {
            Term term = P.ParseTerm(str);
            Assert.True(term.Equals(want), $"{name}: ParseTerm({str}) = {term} want {want}");

            Constant c = Assert.IsType<Constant>(term);

            // Convert to a (possibly different, but equivalent) string representation.
            string tmp = c.ToString();
            Term newterm = P.ParseTerm(tmp);
            Assert.True(term.Equals(newterm),
                $"{name}: ParseTerm({str}) = {term} differs from " +
                $"ParseTerm({tmp}) = {newterm}");
        }
    }

    // Byte strings hold raw UTF-8 bytes in Go, so the emoji contributes the
    // bytes f0 9f 98 a4. The C# parser maps non-Latin-1 source characters
    // through Latin-1, which turns the emoji into '?' characters.
    [Fact]
    public void MiscFullParseByteStringWithEmoji()
    {
        Term term = P.ParseTerm("b\"\\x80\\x81\\x82\U0001f624\"");
        Constant want = Constant.Bytes(new byte[] { 0x80, 0x81, 0x82, 0xf0, 0x9f, 0x98, 0xa4 });
        Assert.True(term.Equals(want), $"ParseTerm = {term} want {want}");

        string tmp = ((Constant)term).ToString();
        Term newterm = P.ParseTerm(tmp);
        Assert.True(term.Equals(newterm), $"roundtrip {term} vs {newterm}");
    }
}
