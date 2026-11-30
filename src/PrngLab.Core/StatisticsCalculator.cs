using System.Buffers;

namespace PrngLab.Core;

/// <summary>
/// Сім основних статистичних характеристик досліджуваної вибірки чисел.
/// </summary>
public sealed record SequenceStatistics(
    int Count,
    double Mean,
    double Variance,
    double StandardDeviation,
    double Min,
    double Max,
    double Median,
    double CoefficientOfVariationPercent);

/// <summary>
/// Результати перевірки бінарних серій (x &lt; threshold — 0, x &gt;= threshold — 1).
/// </summary>
public sealed record RunsTestResult(
    int TotalRuns,
    int ZeroRuns,
    int OneRuns,
    double AverageRunLength,
    int MaxRunLength,
    int TotalCount,
    double ZeroAverageRunLength = 0.0,
    int ZeroMaxRunLength = 0,
    double OneAverageRunLength = 0.0,
    int OneMaxRunLength = 0);

/// <summary>
/// Калькулятор статистичних характеристик, тесту серій та послідовних пар (x_i, x_{i+1}).
/// </summary>
public static class StatisticsCalculator
{
    /// <summary>
    /// Обчислює 7 статистичних показників вибірки за алгоритмом Велфорда за один прохід
    /// та знаходить медіану через тимчасовий буфер із ArrayPool&lt;double&gt;.Shared.
    /// </summary>
    public static SequenceStatistics ComputeStatistics(ReadOnlySpan<double> values)
    {
        if (values.IsEmpty)
            throw new ArgumentException("Послідовність для статистичного аналізу не може бути порожньою.", nameof(values));

        int n = values.Length;
        double mean = 0.0;
        double m2 = 0.0;
        double min = values[0];
        double max = values[0];

        for (int i = 0; i < n; i++)
        {
            double x = values[i];
            if (x < min) min = x;
            if (x > max) max = x;

            double delta = x - mean;
            mean += delta / (i + 1);
            double delta2 = x - mean;
            m2 += delta * delta2;
        }

        // Вибіркова дисперсія з діленням на (n - 1); для n = 1 дисперсія дорівнює 0.
        double variance = n < 2 ? 0.0 : m2 / (n - 1);
        if (variance < 0.0) variance = 0.0;
        double stdDev = Math.Sqrt(variance);

        double median;
        double[] buffer = ArrayPool<double>.Shared.Rent(n);
        try
        {
            values.CopyTo(buffer);
            Array.Sort(buffer, 0, n);
            median = n % 2 == 1
                ? buffer[n / 2]
                : (buffer[(n / 2) - 1] + buffer[n / 2]) * 0.5;
        }
        finally
        {
            ArrayPool<double>.Shared.Return(buffer);
        }

        // Коефіцієнт варіації захищено від ділення на 0 при нульовому середньому.
        double cvPercent = Math.Abs(mean) < 1e-15 ? 0.0 : (stdDev / Math.Abs(mean)) * 100.0;

        return new SequenceStatistics(
            Count: n,
            Mean: mean,
            Variance: variance,
            StandardDeviation: stdDev,
            Min: min,
            Max: max,
            Median: median,
            CoefficientOfVariationPercent: cvPercent);
    }

    /// <summary>
    /// Виконує перевірку серій нулів (x &lt; threshold) та одиниць (x &gt;= threshold).
    /// </summary>
    public static RunsTestResult ComputeRunsTest(ReadOnlySpan<double> values, double threshold = 0.5)
    {
        if (values.IsEmpty)
            throw new ArgumentException("Послідовність для перевірки серій не може бути порожньою.", nameof(values));

        int totalRuns = 0;
        int zeroRuns = 0;
        int oneRuns = 0;
        int maxRunLength = 0;
        int zeroMaxRun = 0;
        int oneMaxRun = 0;
        long zeroTotalElements = 0;
        long oneTotalElements = 0;

        int currentBit = values[0] >= threshold ? 1 : 0;
        int currentRunLength = 1;

        for (int i = 1; i < values.Length; i++)
        {
            int bit = values[i] >= threshold ? 1 : 0;
            if (bit == currentBit)
            {
                currentRunLength++;
            }
            else
            {
                RecordRun(
                    currentBit,
                    currentRunLength,
                    ref totalRuns,
                    ref zeroRuns,
                    ref oneRuns,
                    ref maxRunLength,
                    ref zeroMaxRun,
                    ref oneMaxRun,
                    ref zeroTotalElements,
                    ref oneTotalElements);
                currentBit = bit;
                currentRunLength = 1;
            }
        }

        RecordRun(
            currentBit,
            currentRunLength,
            ref totalRuns,
            ref zeroRuns,
            ref oneRuns,
            ref maxRunLength,
            ref zeroMaxRun,
            ref oneMaxRun,
            ref zeroTotalElements,
            ref oneTotalElements);

        double avgRunLength = (double)values.Length / totalRuns;
        double zeroAvg = zeroRuns > 0 ? (double)zeroTotalElements / zeroRuns : 0.0;
        double oneAvg = oneRuns > 0 ? (double)oneTotalElements / oneRuns : 0.0;

        return new RunsTestResult(
            TotalRuns: totalRuns,
            ZeroRuns: zeroRuns,
            OneRuns: oneRuns,
            AverageRunLength: avgRunLength,
            MaxRunLength: maxRunLength,
            TotalCount: values.Length,
            ZeroAverageRunLength: zeroAvg,
            ZeroMaxRunLength: zeroMaxRun,
            OneAverageRunLength: oneAvg,
            OneMaxRunLength: oneMaxRun);
    }

    /// <summary>
    /// Формує масиви координат послідовних пар (x_i, x_{i+1}) для візуалізації розподілу.
    /// </summary>
    public static (double[] X, double[] Y) BuildConsecutivePairs(ReadOnlySpan<double> values, int maxPairs = int.MaxValue)
    {
        if (values.Length < 2)
            throw new ArgumentException("Для формування пар (x_i, x_{i+1}) потрібно принаймні 2 значення.", nameof(values));
        if (maxPairs <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxPairs), "Максимальна кількість пар має бути додатною (> 0).");

        int totalPairs = values.Length - 1;
        if (totalPairs <= maxPairs)
        {
            double[] xs = new double[totalPairs];
            double[] ys = new double[totalPairs];
            for (int i = 0; i < totalPairs; i++)
            {
                xs[i] = values[i];
                ys[i] = values[i + 1];
            }
            return (xs, ys);
        }

        double[] sampledX = new double[maxPairs];
        double[] sampledY = new double[maxPairs];
        for (int k = 0; k < maxPairs; k++)
        {
            int srcIndex = (int)((long)k * totalPairs / maxPairs);
            sampledX[k] = values[srcIndex];
            sampledY[k] = values[srcIndex + 1];
        }

        return (sampledX, sampledY);
    }

    private static void RecordRun(
        int bit,
        int length,
        ref int totalRuns,
        ref int zeroRuns,
        ref int oneRuns,
        ref int maxRunLength,
        ref int zeroMaxRun,
        ref int oneMaxRun,
        ref long zeroTotalElements,
        ref long oneTotalElements)
    {
        totalRuns++;
        if (length > maxRunLength)
            maxRunLength = length;

        if (bit == 0)
        {
            zeroRuns++;
            zeroTotalElements += length;
            if (length > zeroMaxRun)
                zeroMaxRun = length;
        }
        else
        {
            oneRuns++;
            oneTotalElements += length;
            if (length > oneMaxRun)
                oneMaxRun = length;
        }
    }
}
