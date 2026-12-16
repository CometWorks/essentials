using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The tests that change process-wide state: the Essentials ports, the command permission config
/// provider and the step director. They share one collection so they never run at the same time.
/// </summary>
[CollectionDefinition("EssentialsStatics", DisableParallelization = true)]
public sealed class EssentialsStaticsCollection
{
    /// <summary>The collection name a test class puts in its Collection attribute.</summary>
    public const string Name = "EssentialsStatics";
}
