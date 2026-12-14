namespace Mangle.Ast;

/// <summary>
/// A stored fact returned by the interpreter: either a plain (timeless) atom
/// or a temporal atom carrying a validity interval.
/// </summary>
public union QueryFact(Atom, TemporalAtom);
