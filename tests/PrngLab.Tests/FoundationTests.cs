using PrngLab.Core;

namespace PrngLab.Tests;

/// <summary>
/// Базові димові тести каркаса рішення для проєкту PrngLab (етап M1).
/// </summary>
public class FoundationTests
{
    [Fact]
    public void ModuleMetadata_HasExpectedVariantAndTitle()
    {
        Assert.Equal(15, PrngLabModule.VariantNumber);
        Assert.False(string.IsNullOrWhiteSpace(PrngLabModule.Title));
    }
}
