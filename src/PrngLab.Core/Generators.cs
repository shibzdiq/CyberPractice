namespace PrngLab.Core;

/// <summary>
/// Лінійний конгруентний генератор (ЛКГ): X_{n+1} = (a * X_n + c) mod m.
/// </summary>
public sealed class LcgGenerator
{
    /// <summary>Початкове значення (зерно) генератора.</summary>
    public long Seed { get; }

    /// <summary>Множник a.</summary>
    public long A { get; }

    /// <summary>Приріст c.</summary>
    public long C { get; }

    /// <summary>Модуль m.</summary>
    public long M { get; }

    /// <summary>Поточний внутрішній стан генератора.</summary>
    public long CurrentState { get; private set; }

    /// <summary>
    /// Ініціалізує новий екземпляр лінійного конгруентного генератора з перевіркою діапазонів параметрів.
    /// </summary>
    public LcgGenerator(long seed, long a, long c, long m)
    {
        if (m <= 0)
            throw new ArgumentOutOfRangeException(nameof(m), "Модуль m має бути додатним (> 0).");
        if (a < 0 || a >= m)
            throw new ArgumentOutOfRangeException(nameof(a), "Множник a має належати діапазону [0, m - 1].");
        if (c < 0 || c >= m)
            throw new ArgumentOutOfRangeException(nameof(c), "Приріст c має належати діапазону [0, m - 1].");
        if (seed < 0 || seed >= m)
            throw new ArgumentOutOfRangeException(nameof(seed), "Початкове значення seed має належати діапазону [0, m - 1].");

        Seed = seed;
        A = a;
        C = c;
        M = m;
        CurrentState = seed;
    }

    /// <summary>
    /// Генерує наступне ціле псевдовипадкове число у діапазоні [0, m - 1].
    /// Використовує 128-бітну арифметику Int128 для захисту від переповнення.
    /// </summary>
    public long NextRaw()
    {
        Int128 next = ((Int128)A * CurrentState + C) % M;
        CurrentState = (long)next;
        return CurrentState;
    }

    /// <summary>
    /// Генерує наступне нормалізоване число з плаваючою точкою у напівінтервалі [0, 1).
    /// </summary>
    public double NextDouble()
    {
        double value = (double)NextRaw() / M;
        // Захист від округлення IEEE-754 до 1.0 при великих модулях m > 2^53.
        return value >= 1.0 ? Math.BitDecrement(1.0) : value;
    }

    /// <summary>
    /// Скидає стан генератора до початкового значення Seed.
    /// </summary>
    public void Reset() => CurrentState = Seed;
}

/// <summary>
/// Адитивний генератор (метод Фібоначчі із запізненнями): X_n = (X_{n-j} + X_{n-k}) mod m, 0 &lt; j &lt; k.
/// </summary>
public sealed class AdditiveGenerator
{
    private readonly long[] _initialBuffer;
    private readonly long[] _buffer;
    private int _head;

    /// <summary>Менший лаг j.</summary>
    public int LagJ { get; }

    /// <summary>Більший лаг k (розмір вікна внутрішнього стану).</summary>
    public int LagK { get; }

    /// <summary>Модуль m.</summary>
    public long M { get; }

    /// <summary>
    /// Ініціалізує адитивний генератор масивом початкових станів довжиною не менше k.
    /// </summary>
    public AdditiveGenerator(long[] initialSeeds, int lagJ, int lagK, long m)
    {
        if (m <= 0)
            throw new ArgumentOutOfRangeException(nameof(m), "Модуль m має бути додатним (> 0).");
        if (lagJ <= 0)
            throw new ArgumentOutOfRangeException(nameof(lagJ), "Лаг j має бути додатним (> 0).");
        if (lagK <= lagJ)
            throw new ArgumentOutOfRangeException(nameof(lagK), "Лаг k має бути строго більшим за j (0 < j < k).");
        ArgumentNullException.ThrowIfNull(initialSeeds);
        if (initialSeeds.Length < lagK)
            throw new ArgumentException($"Кількість початкових значень ({initialSeeds.Length}) має бути не меншою за лаг k ({lagK}).", nameof(initialSeeds));

        LagJ = lagJ;
        LagK = lagK;
        M = m;

        _initialBuffer = new long[lagK];

        for (int i = 0; i < lagK; i++)
        {
            long rem = initialSeeds[i] % m;
            _initialBuffer[i] = rem < 0 ? rem + m : rem;
        }

        _buffer = new long[lagK];
        Array.Copy(_initialBuffer, _buffer, lagK);
        _head = 0;
    }

    /// <summary>
    /// Ініціалізує адитивний генератор з одного початкового значення шляхом детермінованого розгортання вектора стану.
    /// </summary>
    public AdditiveGenerator(long singleSeed, int lagJ, int lagK, long m)
        : this(ExpandSeed(singleSeed, lagJ, lagK, m), lagJ, lagK, m)
    {
    }

    /// <summary>
    /// Детерміновано формує початковий масив станів довжини k із єдиного зерна.
    /// </summary>
    private static long[] ExpandSeed(long singleSeed, int lagJ, int lagK, long m)
    {
        if (m <= 0)
            throw new ArgumentOutOfRangeException(nameof(m), "Модуль m має бути додатним (> 0).");
        if (lagJ <= 0)
            throw new ArgumentOutOfRangeException(nameof(lagJ), "Лаг j має бути додатним (> 0).");
        if (lagK <= lagJ)
            throw new ArgumentOutOfRangeException(nameof(lagK), "Лаг k має бути строго більшим за j (0 < j < k).");

        long[] seeds = new long[lagK];
        long rem = singleSeed % m;
        long state = rem < 0 ? rem + m : rem;
        bool allZero = true;

        for (int i = 0; i < lagK; i++)
        {
            // Лінійний розширювач із приростом +1 (взаємно простий із будь-яким m >= 2).
            state = (long)(((Int128)6364136223846793005L * state + 1) % m);
            seeds[i] = state;
            if (state != 0)
                allZero = false;
        }

        if (m > 1 && allZero)
            seeds[0] = 1;

        return seeds;
    }

    /// <summary>
    /// Генерує наступне ціле значення у діапазоні [0, m - 1] без переповнення завдяки Int128.
    /// </summary>
    public long NextRaw()
    {
        int idxJ = (_head + LagK - LagJ) % LagK;
        Int128 sum = (Int128)_buffer[idxJ] + _buffer[_head];
        long next = (long)(sum % M);

        // Записуємо нове значення поверх найстарішого елемента X_{n-k} і зсуваємо вказівник.
        _buffer[_head] = next;
        _head = (_head + 1) % LagK;
        return next;
    }

    /// <summary>
    /// Генерує наступне нормалізоване число з плаваючою точкою у напівінтервалі [0, 1).
    /// </summary>
    public double NextDouble()
    {
        double value = (double)NextRaw() / M;
        return value >= 1.0 ? Math.BitDecrement(1.0) : value;
    }

    /// <summary>
    /// Повертає копію поточного вікна внутрішнього стану в хронологічному порядку [X_{n-k}, ..., X_{n-1}].
    /// </summary>
    public long[] GetStateSnapshot()
    {
        long[] snapshot = new long[LagK];
        int tailLen = LagK - _head;
        Array.Copy(_buffer, _head, snapshot, 0, tailLen);
        if (_head > 0)
            Array.Copy(_buffer, 0, snapshot, tailLen, _head);
        return snapshot;
    }

    /// <summary>
    /// Повертає генератор у початковий стан.
    /// </summary>
    public void Reset()
    {
        Array.Copy(_initialBuffer, _buffer, LagK);
        _head = 0;
    }
}

/// <summary>
/// Генератор середніх квадратів (метод фон Неймана): X_{n+1} = floor(X_n^2 / 10^(d/2)) mod 10^d.
/// </summary>
public sealed class MiddleSquareGenerator
{
    private readonly ulong _halfDivisor;

    /// <summary>Початкове значення (зерно).</summary>
    public ulong Seed { get; }

    /// <summary>Розрядність d (парне число від 4 до 12).</summary>
    public int Digits { get; }

    /// <summary>Модуль генератора 10^d.</summary>
    public ulong Modulus { get; }

    /// <summary>Поточний внутрішній стан генератора.</summary>
    public ulong CurrentState { get; private set; }

    /// <summary>
    /// Ініціалізує генератор середніх квадратів із заданою парною кількістю розрядів d ∈ {4, 6, 8, 10, 12}.
    /// </summary>
    public MiddleSquareGenerator(ulong seed, int digits)
    {
        if (digits < 4 || digits > 12 || digits % 2 != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(digits),
                "Кількість розрядів d має бути парним числом у діапазоні від 4 до 12 (4, 6, 8, 10, 12).");
        }

        ulong modulus = Pow10(digits);
        if (seed >= modulus)
        {
            throw new ArgumentOutOfRangeException(
                nameof(seed),
                $"Початкове значення seed має бути меншим за 10^{digits} ({modulus}).");
        }

        Seed = seed;
        Digits = digits;
        Modulus = modulus;
        _halfDivisor = Pow10(digits / 2);
        CurrentState = seed;
    }

    /// <summary>
    /// Генерує наступне d-розрядне ціле число.
    /// Використовує 128-бітне беззнакове множення UInt128 для безпечного піднесення до квадрата при d до 12.
    /// </summary>
    public ulong NextRaw()
    {
        UInt128 square = (UInt128)CurrentState * CurrentState;
        CurrentState = (ulong)((square / _halfDivisor) % Modulus);
        return CurrentState;
    }

    /// <summary>
    /// Генерує наступне нормалізоване число з плаваючою точкою у напівінтервалі [0, 1).
    /// </summary>
    public double NextDouble()
    {
        double value = (double)NextRaw() / Modulus;
        return value >= 1.0 ? Math.BitDecrement(1.0) : value;
    }

    /// <summary>
    /// Скидає поточний стан генератора до початкового значення Seed.
    /// </summary>
    public void Reset() => CurrentState = Seed;

    private static ulong Pow10(int exp)
    {
        ulong result = 1;
        for (int i = 0; i < exp; i++)
            result *= 10;
        return result;
    }
}
