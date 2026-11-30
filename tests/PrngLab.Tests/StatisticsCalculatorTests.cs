using PrngLab.Core;

namespace PrngLab.Tests;

/// <summary>
/// Модульні тести для статистичних характеристик, перевірки серій та побудови пар (x_i, x_{i+1}).
/// </summary>
public class StatisticsCalculatorTests
{
    [Fact]
    public void ComputeStatistics_IndependentReferenceExample_MatchesExactFormulas()
    {
        // Незалежний контрольний приклад: [0.1, 0.2, 0.4, 0.5, 0.8]
        // Mean = 2.0 / 5 = 0.4
        // Sum((x - 0.4)^2) = 0.09 + 0.04 + 0 + 0.01 + 0.16 = 0.30 -> Sample Variance = 0.30 / 4 = 0.075
        double[] sample = [0.1, 0.2, 0.4, 0.5, 0.8];
        SequenceStatistics stats = StatisticsCalculator.ComputeStatistics(sample);

        double expectedStdDev = Math.Sqrt(0.075);
        double expectedCv = (expectedStdDev / 0.4) * 100.0;

        Assert.Equal(5, stats.Count);
        Assert.Equal(0.4, stats.Mean, precision: 12);
        Assert.Equal(0.075, stats.Variance, precision: 12);
        Assert.Equal(expectedStdDev, stats.StandardDeviation, precision: 12);
        Assert.Equal(0.1, stats.Min, precision: 12);
        Assert.Equal(0.8, stats.Max, precision: 12);
        Assert.Equal(0.4, stats.Median, precision: 12);
        Assert.Equal(expectedCv, stats.CoefficientOfVariationPercent, precision: 10);
    }

    [Fact]
    public void ComputeStatistics_EvenLengthUnsorted_ComputesMedianWithoutMutatingInput()
    {
        double[] original = [0.8, 0.1, 0.6, 0.3];
        double[] snapshot = [0.8, 0.1, 0.6, 0.3];

        SequenceStatistics stats = StatisticsCalculator.ComputeStatistics(original);

        // Відсортовано: [0.1, 0.3, 0.6, 0.8] -> медіана = (0.3 + 0.6) / 2 = 0.45
        Assert.Equal(0.45, stats.Median, precision: 12);
        Assert.Equal(snapshot, original);
    }

    [Fact]
    public void ComputeStatistics_BoundaryCases_SingleElementAndAllZeros()
    {
        SequenceStatistics single = StatisticsCalculator.ComputeStatistics([0.37]);
        Assert.Equal(1, single.Count);
        Assert.Equal(0.37, single.Mean, precision: 12);
        Assert.Equal(0.0, single.Variance);
        Assert.Equal(0.0, single.StandardDeviation);
        Assert.Equal(0.37, single.Min, precision: 12);
        Assert.Equal(0.37, single.Max, precision: 12);
        Assert.Equal(0.37, single.Median, precision: 12);

        SequenceStatistics zeros = StatisticsCalculator.ComputeStatistics([0.0, 0.0, 0.0]);
        Assert.Equal(0.0, zeros.Mean);
        Assert.Equal(0.0, zeros.CoefficientOfVariationPercent);
        Assert.False(double.IsNaN(zeros.CoefficientOfVariationPercent));
        Assert.False(double.IsInfinity(zeros.CoefficientOfVariationPercent));
    }

    [Fact]
    public void ComputeRunsTest_ReferenceAndBoundarySequences_ReturnExactRunMetrics()
    {
        // 0, 0, 1, 1, 1, 0 -> TotalRuns=3, ZeroRuns=2 (довжини 2 і 1), OneRuns=1 (довжина 3)
        double[] values = [0.1, 0.2, 0.5, 0.7, 0.9, 0.3];
        RunsTestResult runs = StatisticsCalculator.ComputeRunsTest(values);

        Assert.Equal(6, runs.TotalCount);
        Assert.Equal(3, runs.TotalRuns);
        Assert.Equal(2, runs.ZeroRuns);
        Assert.Equal(1, runs.OneRuns);
        Assert.Equal(3, runs.MaxRunLength);
        Assert.Equal(2.0, runs.AverageRunLength, precision: 12);
        Assert.Equal(1.5, runs.ZeroAverageRunLength, precision: 12);
        Assert.Equal(2, runs.ZeroMaxRunLength);
        Assert.Equal(3.0, runs.OneAverageRunLength, precision: 12);
        Assert.Equal(3, runs.OneMaxRunLength);

        RunsTestResult allOnes = StatisticsCalculator.ComputeRunsTest([0.5, 0.8, 0.9]);
        Assert.Equal(1, allOnes.TotalRuns);
        Assert.Equal(0, allOnes.ZeroRuns);
        Assert.Equal(1, allOnes.OneRuns);
        Assert.Equal(3, allOnes.MaxRunLength);
    }

    [Fact]
    public void BuildConsecutivePairs_FullAndCapped_WorkDeterministically()
    {
        var (x, y) = StatisticsCalculator.BuildConsecutivePairs([0.1, 0.2, 0.3, 0.4]);
        Assert.Equal([0.1, 0.2, 0.3], x);
        Assert.Equal([0.2, 0.3, 0.4], y);

        double[] large = Enumerable.Range(0, 101).Select(i => i / 101.0).ToArray();
        var (sx, sy) = StatisticsCalculator.BuildConsecutivePairs(large, maxPairs: 2);
        Assert.Equal(2, sx.Length);
        Assert.Equal(2, sy.Length);
    }

    [Fact]
    public void StatisticsCalculator_InvalidInputs_ThrowExpectedExceptions()
    {
        Assert.Throws<ArgumentException>(() => StatisticsCalculator.ComputeStatistics(ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentException>(() => StatisticsCalculator.ComputeRunsTest(ReadOnlySpan<double>.Empty));
        Assert.Throws<ArgumentException>(() => StatisticsCalculator.BuildConsecutivePairs([0.5]));
        Assert.Throws<ArgumentOutOfRangeException>(() => StatisticsCalculator.BuildConsecutivePairs([0.1, 0.2], maxPairs: 0));
    }
}
