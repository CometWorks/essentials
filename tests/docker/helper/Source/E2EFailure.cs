using System;

namespace E2EHelper;

/// <summary>
/// A command that cannot run for a reason the caller can fix: a missing identity, a bad
/// argument, a world that is not loaded. It becomes an error reply and is not logged as a fault.
/// </summary>
internal sealed class E2EFailure : Exception
{
    public E2EFailure(string message)
        : base(message) { }
}
