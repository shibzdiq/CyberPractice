using System.Diagnostics;
using PrngLab.Core;

namespace PrngLab.Tests;

/// <summary>
/// Модульні тести для аналізатора періоду внутрішнього стану, передперіоду та впливу параметрів.
/// </summary>
public class PeriodAnalyzerTests
{
    [Fact]
    public void AnalyzeLcgPeriod_FullPeriodHullDobell_DetectsExactPeriodWithoutPrePeriod()
    {
        PeriodResult res = PeriodAnalyzer.AnalyzeLcgPeriod(seed: 1, a: 5, c: 3, m: 16, maxSteps: 100);

        Assert.False(res.ReachedCap);
        Assert.Equal(0, res.PrePeriod);
        Assert.Equal(16, res.Period);
        Assert.Equal(16, res.UniqueStatesBeforeRepeat);
        Assert.Equal(16, res.FirstOutputRepeatIndex);
        Assert.Equal(16, res.UniqueOutputsBeforeRepeat);
    }

    [Fact]
    public void AnalyzeLcgPeriod_WithPrePeriodTail_SeparatesPrePeriodAndCycle()
    {
        // 1 -> 2 -> 4 -> 0 -> 0
        PeriodResult res = PeriodAnalyzer.AnalyzeLcgPeriod(seed: 1, a: 2, c: 0, m: 8, maxSteps: 100);

        Assert.False(res.ReachedCap);
        Assert.Equal(3, res.PrePeriod);
        Assert.Equal(1, res.Period);
        Assert.Equal(4, res.UniqueStatesBeforeRepeat);
        Assert.Equal(4, res.FirstOutputRepeatIndex);
        Assert.Equal(4, res.UniqueOutputsBeforeRepeat);
    }

    [Fact]
    public void AnalyzeMiddleSquarePeriod_CycleAndZeroSink_DetectedAccurately()
    {
        // 6100 -> 2100 -> 4100 -> 8100 -> 6100 (цикл довжини 4)
        PeriodResult cycle = PeriodAnalyzer.AnalyzeMiddleSquarePeriod(seed: 6100, digits: 4, maxSteps: 100);
        Assert.False(cycle.ReachedCap);
        Assert.Equal(0, cycle.PrePeriod);
        Assert.Equal(4, cycle.Period);
        Assert.Equal(4, cycle.UniqueStatesBeforeRepeat);

        // 1000 -> 0 -> 0 (виродження в нуль)
        PeriodResult sink = PeriodAnalyzer.AnalyzeMiddleSquarePeriod(seed: 1000, digits: 4, maxSteps: 100);
        Assert.False(sink.ReachedCap);
        Assert.Equal(1, sink.PrePeriod);
        Assert.Equal(1, sink.Period);
        Assert.Equal(2, sink.UniqueStatesBeforeRepeat);
        Assert.Equal(2, sink.FirstOutputRepeatIndex);
        Assert.Equal(2, sink.UniqueOutputsBeforeRepeat);
    }

    [Fact]
    public void AnalyzeAdditivePeriod_DistinguishesScalarRepeatFromInternalStatePeriod()
    {
        // Фібоначчі mod 10: [1, 2] -> виходи 3, 5, 8, 3... (перший повтор виходу на індексі 3),
        // тоді як повний двохелементний стан має період 60 (період Пізано pi(10) = 60).
        PeriodResult res = PeriodAnalyzer.AnalyzeAdditivePeriod([1L, 2L], lagJ: 1, lagK: 2, m: 10, maxSteps: 500);

        Assert.False(res.ReachedCap);
        Assert.Equal(0, res.PrePeriod);
        Assert.Equal(60, res.Period);
        Assert.Equal(60, res.UniqueStatesBeforeRepeat);
        Assert.Equal(3, res.FirstOutputRepeatIndex);
        Assert.Equal(3, res.UniqueOutputsBeforeRepeat);
    }

    [Fact]
    public void AnalyzeLcgPeriod_TightMaxStepsBoundary_HonorsExactStepBudget()
    {
        PeriodResult exact = PeriodAnalyzer.AnalyzeLcgPeriod(seed: 1, a: 5, c: 3, m: 16, maxSteps: 16);
        Assert.False(exact.ReachedCap);
        Assert.Equal(16, exact.Period);

        PeriodResult capped = PeriodAnalyzer.AnalyzeLcgPeriod(seed: 1, a: 5, c: 3, m: 16, maxSteps: 15);
        Assert.True(capped.ReachedCap);
        Assert.Null(capped.Period);
        Assert.Null(capped.PrePeriod);
        Assert.Equal(16, capped.UniqueStatesBeforeRepeat);
    }

    [Fact]
    public void StudyLcgParameterImpact_DefaultSets_ReflectHullDobellTheory()
    {
        var sets = PeriodAnalyzer.GetDefaultLcgParameterStudySets();
        List<ParameterImpactRow> rows = PeriodAnalyzer.StudyLcgParameterImpact(seed: 42, sets, maxSteps: 20_000);

        Assert.Equal(sets.Length, rows.Count);
        Assert.True(rows[0].SatisfiesHullDobell);
        Assert.Equal(4096, rows[0].Period);

        for (int i = 1; i < rows.Count; i++)
        {
            Assert.False(rows[i].SatisfiesHullDobell);
            Assert.NotNull(rows[i].Period);
            Assert.True(rows[i].Period < 4096);
        }
    }

    [Fact]
    public void PeriodAnalyzer_InvalidMaxSteps_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodAnalyzer.AnalyzeLcgPeriod(1, 5, 3, 16, maxSteps: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodAnalyzer.AnalyzeAdditivePeriod(1, 1, 2, 10, maxSteps: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodAnalyzer.AnalyzeMiddleSquarePeriod(1234, 4, maxSteps: 0));
    }

    [Fact]
    public void CheckHullDobell_LargestSigned64BitPrime_CompletesImmediatelyWithoutOverflow()
    {
        const long largestSigned64Prime = 9_223_372_036_854_775_783L;

        var sw = Stopwatch.StartNew();
        bool full = PeriodAnalyzer.CheckHullDobell(a: 1, c: 1, m: largestSigned64Prime);
        bool notFull = PeriodAnalyzer.CheckHullDobell(a: 5, c: 1, m: largestSigned64Prime);
        sw.Stop();

        Assert.True(full);
        Assert.False(notFull);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Перевірка зайняла {sw.Elapsed.TotalMilliseconds:F1} мс.");
    }

    [Fact]
    public void CheckHullDobell_CompositeLargeAndMediumCases_EvaluatesAllThreeConditionsAccurately()
    {
        const long largeHalf = 4_611_686_018_427_387_847L;
        long composite2p = 2L * largeHalf;

        Assert.True(PeriodAnalyzer.CheckHullDobell(a: 1, c: 1, m: composite2p));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 3, c: 1, m: composite2p));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 1, c: 2, m: composite2p));

        const long oddFactor = 1_152_921_504_606_846_883L;
        long composite8p = 8L * oddFactor;
        Assert.True(PeriodAnalyzer.CheckHullDobell(a: 4L * oddFactor + 1, c: 1, m: composite8p));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 2L * oddFactor + 1, c: 1, m: composite8p));

        Assert.True(PeriodAnalyzer.CheckHullDobell(a: 257, c: 139, m: 4096));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 259, c: 139, m: 4096));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 257, c: 138, m: 4096));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 257, c: 0, m: 4096));

        // Граничні випадки m <= 1 та a = 0 / long.MinValue
        Assert.True(PeriodAnalyzer.CheckHullDobell(a: 0, c: 0, m: 1));
        Assert.True(PeriodAnalyzer.CheckHullDobell(a: 1, c: 0, m: 1));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 1, c: 1, m: 0));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 1, c: 1, m: -16));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: 0, c: 1, m: 16));
        Assert.False(PeriodAnalyzer.CheckHullDobell(a: long.MinValue, c: 1, m: 16));
    }

    [Fact]
    public void AnalyzeLcgPeriod_LargestSigned64BitPrimeWithSmallCap_CompletesRapidlyWithReachedCap()
    {
        const long largestSigned64Prime = 9_223_372_036_854_775_783L;

        var sw = Stopwatch.StartNew();
        PeriodResult res = PeriodAnalyzer.AnalyzeLcgPeriod(
            seed: 1,
            a: 1,
            c: 1,
            m: largestSigned64Prime,
            maxSteps: 100);
        sw.Stop();

        Assert.True(res.ReachedCap);
        Assert.Null(res.Period);
        Assert.Equal(100, res.SequenceLength);
        Assert.Contains("умови Галла–Добелла виконано", res.TheoreticalMaxPeriodText);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Аналіз зайняв {sw.Elapsed.TotalMilliseconds:F1} мс.");
    }
}
