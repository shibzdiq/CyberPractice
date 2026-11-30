using System.Diagnostics;

namespace PrngLab.Core;

/// <summary>
/// Параметри лінійного конгруентного генератора для бенчмарку.
/// </summary>
public sealed record LcgParams(long Seed, long A, long C, long M);

/// <summary>
/// Параметри адитивного генератора для бенчмарку.
/// </summary>
public sealed record AdditiveParams(long[]? InitialSeeds, long SingleSeed, int LagJ, int LagK, long M)
{
    /// <summary>Спрощений конструктор із єдиного початкового зерна.</summary>
    public AdditiveParams(long singleSeed, int lagJ, int lagK, long m)
        : this(null, singleSeed, lagJ, lagK, m)
    {
    }

    /// <summary>Спрощений конструктор із масиву початкових станів.</summary>
    public AdditiveParams(long[] initialSeeds, int lagJ, int lagK, long m)
        : this(initialSeeds, 0, lagJ, lagK, m)
    {
    }

    /// <summary>
    /// Створює екземпляр адитивного генератора з масиву насіння або єдиного зерна.
    /// </summary>
    public AdditiveGenerator CreateGenerator() =>
        InitialSeeds is not null
            ? new AdditiveGenerator(InitialSeeds, LagJ, LagK, M)
            : new AdditiveGenerator(SingleSeed, LagJ, LagK, M);
}

/// <summary>
/// Параметри генератора середніх квадратів для бенчмарку.
/// </summary>
public sealed record MiddleSquareParams(ulong Seed, int Digits);

/// <summary>
/// Результат вимірювання швидкодії одного генератора на заданій кількості чисел.
/// </summary>
public sealed record BenchmarkEntry(
    string GeneratorName,
    int Count,
    double ElapsedMilliseconds,
    double NumbersPerSecond);

/// <summary>
/// Відомості про поточний прогрес виконання бенчмарку.
/// </summary>
public sealed record BenchmarkProgress(
    int CompletedSteps,
    int TotalSteps,
    string CurrentGenerator,
    int CurrentCount);

/// <summary>
/// Асинхронний виконавець замірів швидкодії генераторів без виділення великих масивів у пам'яті.
/// </summary>
public static class BenchmarkRunner
{
    /// <summary>Стандартні розміри вибірок для дослідження швидкодії: 10^3..10^7.</summary>
    public static readonly int[] DefaultSizes = [1_000, 10_000, 100_000, 1_000_000, 10_000_000];

    /// <summary>
    /// Послідовно вимірює час генерації для трьох генераторів на заданих обсягах вибірок.
    /// Підтримує звітування прогресу та коректне скасування через CancellationToken.
    /// </summary>
    public static async Task<List<BenchmarkEntry>> RunBenchmarksAsync(
        LcgParams lcg,
        AdditiveParams add,
        MiddleSquareParams ms,
        int[]? sizes = null,
        IProgress<BenchmarkProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lcg);
        ArgumentNullException.ThrowIfNull(add);
        ArgumentNullException.ThrowIfNull(ms);

        ArgumentNullException.ThrowIfNull(sizes);

        int[] effectiveSizes = sizes;
        if (effectiveSizes.Length == 0)
            throw new ArgumentException("Масив розмірів вибірок для бенчмарку не може бути порожнім.", nameof(sizes));
        foreach (int size in effectiveSizes)
        {
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(sizes), "Кожен розмір вибірки для бенчмарку має бути додатним (> 0).");
        }

        // Синхронна валідація параметрів до запуску фонової задачі.
        var lcgGen = new LcgGenerator(lcg.Seed, lcg.A, lcg.C, lcg.M);
        var addGen = add.CreateGenerator();
        var msGen = new MiddleSquareGenerator(ms.Seed, ms.Digits);

        ct.ThrowIfCancellationRequested();

        return await Task.Run(() =>
        {
            var results = new List<BenchmarkEntry>(3 * effectiveSizes.Length);
            int totalSteps = 3 * effectiveSizes.Length;
            int completed = 0;

            // Прогрів JIT-компілятора перед вимірами.
            WarmUp(() => lcgGen.NextDouble(), lcgGen.Reset);
            WarmUp(() => addGen.NextDouble(), addGen.Reset);
            WarmUp(() => msGen.NextDouble(), msGen.Reset);

            (string Name, Func<double> Next, Action Reset)[] generators =
            [
                ("ЛКГ", () => lcgGen.NextDouble(), lcgGen.Reset),
                ("Адитивний", () => addGen.NextDouble(), addGen.Reset),
                ("Середніх квадратів", () => msGen.NextDouble(), msGen.Reset)
            ];

            foreach (var (name, next, reset) in generators)
            {
                foreach (int count in effectiveSizes)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new BenchmarkProgress(completed, totalSteps, name, count));

                    reset();
                    double sink = 0.0;
                    var sw = Stopwatch.StartNew();

                    for (int i = 0; i < count; i++)
                    {
                        if ((i & 0xFFFF) == 0)
                            ct.ThrowIfCancellationRequested();
                        sink += next();
                    }

                    sw.Stop();
                    GC.KeepAlive(sink);

                    double elapsedMs = sw.Elapsed.TotalMilliseconds;
                    double speed = elapsedMs > 0.0 ? count / (elapsedMs / 1000.0) : 0.0;
                    results.Add(new BenchmarkEntry(name, count, elapsedMs, speed));

                    completed++;
                    progress?.Report(new BenchmarkProgress(completed, totalSteps, name, count));
                }
            }

            return results;
        }, ct);
    }

    private static void WarmUp(Func<double> next, Action reset)
    {
        double sink = 0.0;
        for (int i = 0; i < 128; i++)
            sink += next();
        GC.KeepAlive(sink);
        reset();
    }
}
