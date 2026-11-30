using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Базові димові тести каркаса рішення для проєкту NetGuard (етап M1).
/// </summary>
public class FoundationTests
{
    [Fact]
    public void ModuleMetadata_HasExpectedVariantAndTitle()
    {
        Assert.Equal(15, NetGuardModule.VariantNumber);
        Assert.False(string.IsNullOrWhiteSpace(NetGuardModule.Title));
    }
}
