using System.Numerics;
using PrngLab.Core;

namespace PrngLab.Tests;

/// <summary>
/// Модульні тести для трьох генераторів псевдовипадкових чисел: ЛКГ, адитивного та середніх квадратів.
/// </summary>
public class GeneratorsTests
{
    [Fact]
    public void LcgGenerator_HandComputedSequence_AndReset_WorkCorrectly()
    {
        var gen = new LcgGenerator(seed: 1, a: 5, c: 3, m: 16);

        long[] expectedRaw = [8, 11, 10, 5, 12];
        foreach (long expected in expectedRaw)
        {
            Assert.Equal(expected, gen.NextRaw());
        }

        gen.Reset();
        Assert.Equal(1, gen.CurrentState);
        double firstNorm = gen.NextDouble();
        Assert.InRange(firstNorm, 0.0, 1.0);
        Assert.True(firstNorm < 1.0);
        Assert.Equal(8.0 / 16.0, firstNorm, precision: 12);
    }

    [Fact]
    public void AdditiveGenerator_ArrayAndSingleSeed_ProduceDeterministicValidSequence()
    {
        var gen = new AdditiveGenerator([1L, 2L, 3L], lagJ: 1, lagK: 3, m: 10);

        // X_0 = (3 + 1) mod 10 = 4; X_1 = (4 + 2) mod 10 = 6; X_2 = (6 + 3) mod 10 = 9
        Assert.Equal(4, gen.NextRaw());
        Assert.Equal([2L, 3L, 4L], gen.GetStateSnapshot());
        Assert.Equal(6, gen.NextRaw());
        Assert.Equal([3L, 4L, 6L], gen.GetStateSnapshot());
        Assert.Equal(9, gen.NextRaw());
        Assert.Equal([4L, 6L, 9L], gen.GetStateSnapshot());

        gen.Reset();
        Assert.Equal([1L, 2L, 3L], gen.GetStateSnapshot());
        Assert.Equal(4, gen.NextRaw());

        // Одиничне зерно 0 має розгортатися у ненульовий стан при m > 1.
        var singleA = new AdditiveGenerator(singleSeed: 0, lagJ: 2, lagK: 5, m: 100);
        var singleB = new AdditiveGenerator(singleSeed: 0, lagJ: 2, lagK: 5, m: 100);
        for (int i = 0; i < 20; i++)
        {
            double valA = singleA.NextDouble();
            double valB = singleB.NextDouble();
            Assert.Equal(valA, valB);
            Assert.InRange(valA, 0.0, 1.0);
            Assert.True(valA < 1.0);
        }
    }

    [Fact]
    public void MiddleSquareGenerator_4And6Digits_MatchHandComputation()
    {
        var ms4 = new MiddleSquareGenerator(seed: 1234, digits: 4);
        // 1234^2 = 01522756 -> 5227; 5227^2 = 27321529 -> 3215; 3215^2 = 10336225 -> 3362
        Assert.Equal(5227UL, ms4.NextRaw());
        Assert.Equal(3215UL, ms4.NextRaw());
        Assert.Equal(3362UL, ms4.NextRaw());

        ms4.Reset();
        Assert.Equal(1234UL, ms4.CurrentState);
        Assert.Equal(5227.0 / 10000.0, ms4.NextDouble(), precision: 12);

        var ms6 = new MiddleSquareGenerator(seed: 654321, digits: 6);
        // 654321^2 = 428135971041 -> середні 6 цифр: 135971
        Assert.Equal(135971UL, ms6.NextRaw());
    }

    [Fact]
    public void Generators_BoundaryInputs_WorkWithoutDegeneracyOrOutOfRange()
    {
        var lcgUnit = new LcgGenerator(seed: 0, a: 0, c: 0, m: 1);
        Assert.Equal(0, lcgUnit.NextRaw());
        Assert.Equal(0.0, lcgUnit.NextDouble());

        // Перевірка верхньої межі [0, 1): при дуже великому m значення (m-1)/m не повинно округлюватися до 1.0.
        var lcgLarge = new LcgGenerator(seed: long.MaxValue - 1, a: 1, c: 0, m: long.MaxValue);
        double nearOne = lcgLarge.NextDouble();
        Assert.True(nearOne < 1.0);
        Assert.True(nearOne > 0.999999999999);

        // Адитивний генератор із довшим масивом (бере перші k) та від'ємними насіннями.
        var addNorm = new AdditiveGenerator([-1L, 12L, 99L], lagJ: 1, lagK: 2, m: 10);
        Assert.Equal([9L, 2L], addNorm.GetStateSnapshot());
        Assert.Equal(1, addNorm.NextRaw());

        // Середні квадрати для всіх допустимих парних розрядностей.
        foreach (int d in new[] { 4, 6, 8, 10, 12 })
        {
            var msZero = new MiddleSquareGenerator(seed: 0, digits: d);
            Assert.Equal(0UL, msZero.NextRaw());
        }
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 0, 0, -5)]
    [InlineData(0, -1, 0, 10)]
    [InlineData(0, 10, 0, 10)]
    [InlineData(0, 1, -1, 10)]
    [InlineData(0, 1, 10, 10)]
    [InlineData(-1, 1, 1, 10)]
    [InlineData(10, 1, 1, 10)]
    public void LcgGenerator_InvalidParameters_ThrowArgumentOutOfRangeException(long seed, long a, long c, long m)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LcgGenerator(seed, a, c, m));
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(10, 0, 2)]
    [InlineData(10, 2, 2)]
    [InlineData(10, 3, 2)]
    public void AdditiveGenerator_InvalidLagsOrModulus_ThrowArgumentOutOfRangeException(long m, int j, int k)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdditiveGenerator([1L, 2L, 3L], j, k, m));
    }

    [Fact]
    public void AdditiveGenerator_ShortOrAllZeroSeeds_HandledCorrectly()
    {
        Assert.Throws<ArgumentException>(() => new AdditiveGenerator([1L, 2L], lagJ: 1, lagK: 3, m: 10));

        // Повністю нульовий початковий вектор є математично допустимим виродженим станом (період = 1).
        var zeroGen = new AdditiveGenerator([0L, 0L, 0L], lagJ: 1, lagK: 3, m: 10);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(0L, zeroGen.NextRaw());
        }
    }

    [Theory]
    [InlineData(12UL, 2)]
    [InlineData(123UL, 3)]
    [InlineData(12345UL, 5)]
    [InlineData(1234UL, 14)]
    [InlineData(10000UL, 4)]
    public void MiddleSquareGenerator_InvalidDigitsOrSeed_ThrowArgumentOutOfRangeException(ulong seed, int digits)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MiddleSquareGenerator(seed, digits));
    }

    [Fact]
    public void Generators_LargeValues_AvoidOverflow_MatchingBigIntegerReference()
    {
        long m = long.MaxValue;
        long a = long.MaxValue - 1;
        long c = long.MaxValue - 2;
        long seed = long.MaxValue - 3;

        var lcg = new LcgGenerator(seed, a, c, m);
        BigInteger expectedLcg = ((BigInteger)a * seed + c) % m;
        Assert.Equal((long)expectedLcg, lcg.NextRaw());

        long[] addSeeds = [long.MaxValue - 1, long.MaxValue - 2];
        var add = new AdditiveGenerator(addSeeds, lagJ: 1, lagK: 2, m: m);
        BigInteger expectedAdd = ((BigInteger)addSeeds[0] + addSeeds[1]) % m;
        Assert.Equal((long)expectedAdd, add.NextRaw());

        // d = 12: 999_999_999_999^2 = 999999999998000000000001 -> середні 12 цифр: 999998000000
        ulong msSeed = 999_999_999_999UL;
        var ms = new MiddleSquareGenerator(seed: msSeed, digits: 12);
        BigInteger expectedMs = ((BigInteger)msSeed * msSeed / 1_000_000) % 1_000_000_000_000;
        Assert.Equal((ulong)expectedMs, ms.NextRaw());
        Assert.Equal(999_998_000_000UL, (ulong)expectedMs);
    }
}
