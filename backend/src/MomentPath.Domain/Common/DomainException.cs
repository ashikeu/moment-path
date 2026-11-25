namespace MomentPath.Domain.Common;

/// <summary>
/// Raised when an attempt is made to put a domain entity into a state its invariants forbid.
/// This always indicates a programming error or an unvalidated input path, never an expected
/// user-facing outcome, so it is deliberately distinct from validation failures.
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }
}
