using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Модульні тести налаштувань порогових значень DetectionSettings.
/// </summary>
public class DetectionSettingsTests
{
    [Fact]
    public void CreateDefault_HasExpectedValuesAndPassesValidation()
    {
        DetectionSettings settings = DetectionSettings.CreateDefault();

        Assert.Equal(50, settings.HighConnectionThreshold);
        Assert.Equal(15, settings.HighDistinctPortsThreshold);
        Assert.Equal(5, settings.SequentialPortMinLength);
        Assert.Equal(60, settings.TimeWindowSeconds);
        Assert.Equal(10, settings.TimeWindowPortThreshold);
        Assert.True(settings.IsValid);
        Assert.Empty(settings.Validate());
    }

    [Fact]
    public void Validate_InvalidThresholds_ReturnsUkrainianErrors()
    {
        var settings = new DetectionSettings
        {
            HighConnectionThreshold = 0,
            HighDistinctPortsThreshold = -3,
            SequentialPortMinLength = 1,
            TimeWindowSeconds = 0,
            TimeWindowPortThreshold = -1
        };

        List<string> errors = settings.Validate();

        Assert.False(settings.IsValid);
        Assert.Equal(5, errors.Count);
        Assert.Contains(errors, e => e.Contains("кількості з'єднань", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("різних портів", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("послідовного сканування", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("часового вікна", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("портів у часовому вікні", StringComparison.Ordinal));
    }
}
