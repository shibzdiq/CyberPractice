using PrngLab.Core;

namespace PrngLab.Tests;

/// <summary>
/// Модульні тести для асинхронного виконавця бенчмарків швидкодії.
/// </summary>
public class BenchmarkRunnerTests
{
    [Fact]
    public async Task RunBenchmarksAsync_ValidParameters_ReturnsAllEntriesAndReportsProgress()
    {
        var lcg = new LcgParams(42, 1103515245, 12345, 2147483648);
        var add = new AdditiveParams(null, 42, 24, 55, 2147483648);
        var ms = new MiddleSquareParams(57321849, 8);
        int[] sizes = [100, 500];

        var progressEvents = new List<BenchmarkProgress>();
        var progress = new Progress<BenchmarkProgress>(p =>
        {
            lock (progressEvents)
                progressEvents.Add(p);
        });

        List<BenchmarkEntry> entries = await BenchmarkRunner.RunBenchmarksAsync(lcg, add, ms, sizes, progress);

        Assert.Equal(6, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.True(e.ElapsedMilliseconds >= 0.0);
            Assert.True(e.NumbersPerSecond > 0.0);
        });
        Assert.Contains(entries, e => e.GeneratorName == "ЛКГ" && e.Count == 100);
        Assert.Contains(entries, e => e.GeneratorName == "Адитивний" && e.Count == 500);
        Assert.Contains(entries, e => e.GeneratorName == "Середніх квадратів" && e.Count == 500);
    }

    [Fact]
    public async Task RunBenchmarksAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        var lcg = new LcgParams(42, 1103515245, 12345, 2147483648);
        var add = new AdditiveParams(null, 42, 24, 55, 2147483648);
        var ms = new MiddleSquareParams(57321849, 8);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BenchmarkRunner.RunBenchmarksAsync(lcg, add, ms, [1000], ct: cts.Token));
    }

    [Fact]
    public async Task RunBenchmarksAsync_InvalidParameters_FailFastWithException()
    {
        var invalidLcg = new LcgParams(42, 1103515245, 12345, 0);
        var validAdd = new AdditiveParams(null, 42, 24, 55, 2147483648);
        var validMs = new MiddleSquareParams(57321849, 8);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            BenchmarkRunner.RunBenchmarksAsync(invalidLcg, validAdd, validMs, [100]));

        var validLcg = new LcgParams(42, 1103515245, 12345, 2147483648);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            BenchmarkRunner.RunBenchmarksAsync(validLcg, validAdd, validMs, []));
    }
}
