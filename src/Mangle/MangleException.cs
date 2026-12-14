namespace Mangle;

/// <summary>
/// Exception thrown for Mangle domain errors (invalid programs, type mismatches,
/// malformed constants, and so on).
/// </summary>
public class MangleException : Exception
{
    public MangleException(string message) : base(message) { }
    public MangleException(string message, Exception inner) : base(message, inner) { }
}
