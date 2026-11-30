using System.Numerics;

namespace PrngLab.Core;

/// <summary>
/// Результат аналізу періоду внутрішнього стану та повторень вихідних значень генератора.
/// </summary>
public sealed record PeriodResult(
    string GeneratorName,
    string InitialValueText,
    int SequenceLength,
    int? Period,
    int? PrePeriod,
    int UniqueStatesBeforeRepeat,
    int? FirstOutputRepeatIndex,
    int UniqueOutputsBeforeRepeat,
    string TheoreticalMaxPeriodText,
    bool ReachedCap,
    string Notes);

/// <summary>
/// Рядок таблиці дослідження впливу параметрів ЛКГ (a, c, m) на довжину періоду.
/// </summary>
public sealed record ParameterImpactRow(
    string Label,
    long Seed,
    long A,
    long C,
    long M,
    int? Period,
    int? PrePeriod,
    int UniqueStatesBeforeRepeat,
    int? FirstOutputRepeatIndex,
    int UniqueOutputsBeforeRepeat,
    bool SatisfiesHullDobell,
    bool ReachedCap,
    string Conclusion)
{
    /// <summary>Теоретична оцінка максимального періоду для даного набору параметрів.</summary>
    public string TheoreticalMaxPeriodText => SatisfiesHullDobell
        ? $"{M} (умови Галла–Добелла виконано)"
        : $"До {M} (умови Галла–Добелла не виконано)";

    /// <summary>Короткий висновок-примітка щодо результату дослідження.</summary>
    public string Notes => Conclusion;
}

/// <summary>
/// Аналізатор періоду внутрішнього стану, передперіоду, перших повторів та впливу параметрів генераторів.
/// </summary>
public static class PeriodAnalyzer
{
    /// <summary>
    /// Аналізує період лінійного конгруентного генератора шляхом точного відстеження пройдених станів.
    /// Початкове значення seed розглядається як x_0.
    /// </summary>
    public static PeriodResult AnalyzeLcgPeriod(long seed, long a, long c, long m, int maxSteps = 1_000_000)
    {
        if (maxSteps <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), "Максимальна кількість кроків має бути додатною (> 0).");

        var gen = new LcgGenerator(seed, a, c, m);
        var seenStates = new Dictionary<long, int> { [seed] = 0 };
        var seenOutputs = new HashSet<long> { seed };

        int? period = null;
        int? prePeriod = null;
        int? firstOutputRepeat = null;
        int stepsExecuted = 0;

        for (int t = 1; t <= maxSteps; t++)
        {
            long x = gen.NextRaw();
            stepsExecuted = t;

            if (firstOutputRepeat is null && !seenOutputs.Add(x))
                firstOutputRepeat = t;

            if (seenStates.TryGetValue(x, out int prevStep))
            {
                prePeriod = prevStep;
                period = t - prevStep;
                break;
            }

            seenStates[x] = t;
        }

        bool reachedCap = period is null;
        bool hullDobell = CheckHullDobell(a, c, m);
        string maxPeriodText = hullDobell
            ? $"{m} (умови Галла–Добелла виконано)"
            : $"До {m} (умови Галла–Добелла не виконано)";

        string notes = reachedCap
            ? $"Період перевищує межу аналізу ({maxSteps:N0} кроків)."
            : prePeriod == 0 && period == m
                ? "Досягнуто повний теоретичний період m."
                : $"Виявлено цикл довжини {period} (передперіод {prePeriod}).";

        return new PeriodResult(
            GeneratorName: "ЛКГ",
            InitialValueText: $"seed={seed}, a={a}, c={c}, m={m}",
            SequenceLength: stepsExecuted,
            Period: period,
            PrePeriod: prePeriod,
            UniqueStatesBeforeRepeat: seenStates.Count,
            FirstOutputRepeatIndex: firstOutputRepeat,
            UniqueOutputsBeforeRepeat: seenOutputs.Count,
            TheoreticalMaxPeriodText: maxPeriodText,
            ReachedCap: reachedCap,
            Notes: notes);
    }

    /// <summary>
    /// Аналізує період генератора середніх квадратів шляхом точного відстеження станів.
    /// Початкове значення seed розглядається як x_0.
    /// </summary>
    public static PeriodResult AnalyzeMiddleSquarePeriod(ulong seed, int digits, int maxSteps = 1_000_000)
    {
        if (maxSteps <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), "Максимальна кількість кроків має бути додатною (> 0).");

        var gen = new MiddleSquareGenerator(seed, digits);
        var seenStates = new Dictionary<ulong, int> { [seed] = 0 };
        var seenOutputs = new HashSet<ulong> { seed };

        int? period = null;
        int? prePeriod = null;
        int? firstOutputRepeat = null;
        int stepsExecuted = 0;
        ulong cycleState = seed;

        for (int t = 1; t <= maxSteps; t++)
        {
            ulong x = gen.NextRaw();
            stepsExecuted = t;

            if (firstOutputRepeat is null && !seenOutputs.Add(x))
                firstOutputRepeat = t;

            if (seenStates.TryGetValue(x, out int prevStep))
            {
                prePeriod = prevStep;
                period = t - prevStep;
                cycleState = x;
                break;
            }

            seenStates[x] = t;
        }

        bool reachedCap = period is null;
        string maxPeriodText = $"До 10^{digits} = {gen.Modulus} станів";
        string notes;
        if (reachedCap)
        {
            notes = $"Період перевищує межу аналізу ({maxSteps:N0} кроків).";
        }
        else if (period == 1 && cycleState == 0)
        {
            notes = $"Послідовність виродилась у поглинаючий стан 0 після {prePeriod} кроків.";
        }
        else
        {
            notes = $"Виявлено цикл довжини {period} (передперіод {prePeriod}).";
        }

        return new PeriodResult(
            GeneratorName: "Середніх квадратів",
            InitialValueText: $"seed={seed}, d={digits}",
            SequenceLength: stepsExecuted,
            Period: period,
            PrePeriod: prePeriod,
            UniqueStatesBeforeRepeat: seenStates.Count,
            FirstOutputRepeatIndex: firstOutputRepeat,
            UniqueOutputsBeforeRepeat: seenOutputs.Count,
            TheoreticalMaxPeriodText: maxPeriodText,
            ReachedCap: reachedCap,
            Notes: notes);
    }

    /// <summary>
    /// Аналізує період адитивного генератора за масивом початкових станів.
    /// Відстежує як повний k-елементний внутрішній стан (без виділень пам'яті на крок),
    /// так і перший повтор окремого скалярного виходу x_0, x_1, ...
    /// </summary>
    public static PeriodResult AnalyzeAdditivePeriod(long[] seeds, int lagJ, int lagK, long m, int maxSteps = 1_000_000)
    {
        if (maxSteps <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), "Максимальна кількість кроків має бути додатною (> 0).");

        var gen = new AdditiveGenerator(seeds, lagJ, lagK, m);
        long[] initialWindow = gen.GetStateSnapshot();
        return AnalyzeAdditiveInternal(gen, initialWindow, $"[{string.Join(", ", initialWindow.Take(Math.Min(4, initialWindow.Length)))}{(initialWindow.Length > 4 ? ", ..." : "")}], j={lagJ}, k={lagK}, m={m}", maxSteps);
    }

    /// <summary>
    /// Аналізує період адитивного генератора з одним початковим зерном.
    /// </summary>
    public static PeriodResult AnalyzeAdditivePeriod(long singleSeed, int lagJ, int lagK, long m, int maxSteps = 1_000_000)
    {
        if (maxSteps <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), "Максимальна кількість кроків має бути додатною (> 0).");

        var gen = new AdditiveGenerator(singleSeed, lagJ, lagK, m);
        long[] initialWindow = gen.GetStateSnapshot();
        return AnalyzeAdditiveInternal(gen, initialWindow, $"seed={singleSeed}, j={lagJ}, k={lagK}, m={m}", maxSteps);
    }

    private static PeriodResult AnalyzeAdditiveInternal(AdditiveGenerator gen, long[] initialWindow, string initialText, int maxSteps)
    {
        int lagK = gen.LagK;
        long m = gen.M;

        var stateTable = new AdditiveStateHistoryTable(initialWindow, lagK, maxSteps);
        var seenOutputs = new HashSet<long>();

        int? period = null;
        int? prePeriod = null;
        int? firstOutputRepeat = null;
        int stepsExecuted = 0;

        for (int t = 1; t <= maxSteps; t++)
        {
            long x = gen.NextRaw();
            stepsExecuted = t;

            // Скалярні виходи x_0, x_1, ... нумеруються з 0 (= t - 1).
            if (firstOutputRepeat is null && !seenOutputs.Add(x))
                firstOutputRepeat = t - 1;

            int existingStep = stateTable.AppendAndFindDuplicate(t, x);
            if (existingStep >= 0)
            {
                prePeriod = existingStep;
                period = t - existingStep;
                break;
            }
        }

        bool reachedCap = period is null;
        int uniqueStates = reachedCap ? maxSteps + 1 : stepsExecuted;

        string maxPeriodText;
        if (lagK <= 16 && m <= 100_000)
        {
            BigInteger statesTotal = BigInteger.Pow(m, lagK);
            maxPeriodText = statesTotal > 1
                ? $"До m^k - 1 = {statesTotal - 1}"
                : "1";
        }
        else
        {
            maxPeriodText = $"До {m}^{lagK} - 1 станів";
        }

        string notes;
        if (reachedCap)
        {
            notes = $"Період вектора стану (k={lagK}) перевищує межу аналізу ({maxSteps:N0} кроків).";
        }
        else if (firstOutputRepeat is not null && firstOutputRepeat < uniqueStates)
        {
            notes = $"Період вектора стану = {period}, хоча скалярний вихід повторився на індексі {firstOutputRepeat}.";
        }
        else
        {
            notes = $"Виявлено цикл стану довжини {period} (передперіод {prePeriod}).";
        }

        return new PeriodResult(
            GeneratorName: "Адитивний",
            InitialValueText: initialText,
            SequenceLength: stepsExecuted,
            Period: period,
            PrePeriod: prePeriod,
            UniqueStatesBeforeRepeat: uniqueStates,
            FirstOutputRepeatIndex: firstOutputRepeat,
            UniqueOutputsBeforeRepeat: seenOutputs.Count,
            TheoreticalMaxPeriodText: maxPeriodText,
            ReachedCap: reachedCap,
            Notes: notes);
    }

    /// <summary>
    /// Досліджує вплив параметрів (a, c, m) лінійного конгруентного генератора на довжину періоду.
    /// </summary>
    public static List<ParameterImpactRow> StudyLcgParameterImpact(
        long seed,
        (long a, long c, long m, string label)[] parameterSets,
        int maxSteps = 200_000)
    {
        if (seed < 0)
            throw new ArgumentOutOfRangeException(nameof(seed), "Початкове значення seed не може бути від'ємним.");
        ArgumentNullException.ThrowIfNull(parameterSets);
        if (parameterSets.Length == 0)
            throw new ArgumentException("Потрібно передати принаймні один набір параметрів.", nameof(parameterSets));
        if (maxSteps <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), "Максимальна кількість кроків має бути додатною (> 0).");

        var rows = new List<ParameterImpactRow>(parameterSets.Length);
        foreach (var item in parameterSets)
        {
            if (item.m <= 0)
                throw new ArgumentOutOfRangeException(nameof(parameterSets), "Модуль m у кожному наборі має бути додатним (> 0).");

            long effectiveSeed = seed < item.m ? seed : seed % item.m;
            PeriodResult res = AnalyzeLcgPeriod(effectiveSeed, item.a, item.c, item.m, maxSteps);
            bool hullDobell = CheckHullDobell(item.a, item.c, item.m);

            string conclusion = res.ReachedCap
                ? $"Період > {maxSteps:N0}"
                : hullDobell && res.Period == item.m
                    ? $"Повний період (T = m = {item.m})"
                    : $"Скорочений період T = {res.Period} ({(double)res.Period!.Value / item.m * 100.0:F1}% від m)";

            rows.Add(new ParameterImpactRow(
                Label: item.label,
                Seed: effectiveSeed,
                A: item.a,
                C: item.c,
                M: item.m,
                Period: res.Period,
                PrePeriod: res.PrePeriod,
                UniqueStatesBeforeRepeat: res.UniqueStatesBeforeRepeat,
                FirstOutputRepeatIndex: res.FirstOutputRepeatIndex,
                UniqueOutputsBeforeRepeat: res.UniqueOutputsBeforeRepeat,
                SatisfiesHullDobell: hullDobell,
                ReachedCap: res.ReachedCap,
                Conclusion: conclusion));
        }

        return rows;
    }

    /// <summary>
    /// Повертає базові дослідницькі конфігурації параметрів ЛКГ для порівняння впливу на період.
    /// </summary>
    public static (long a, long c, long m, string label)[] GetDefaultLcgParameterStudySets() =>
    [
        (257, 139, 4096, "Повний період (умови Галла–Добелла)"),
        (259, 139, 4096, "Порушено кратність 4 (a − 1 не кратне 4)"),
        (257, 138, 4096, "Парний приріст c (НСД(c, m) > 1)"),
        (257, 0, 4096, "Мультиплікативний ЛКГ (c = 0)"),
        (16, 4, 4096, "Невдалі параметри (швидке виродження)")
    ];

    /// <summary>
    /// Перевіряє три умови теореми Галла–Добелла для досягнення повного періоду m у ЛКГ.
    /// Використовує точну перевірку покриття простих дільників через НСД без перебору дільників
    /// та без ризику переповнення 64-бітних чисел (складність O(log^2 m)).
    /// </summary>
    public static bool CheckHullDobell(long a, long c, long m)
    {
        if (m <= 0)
            return false;
        if (m == 1)
            return true;

        // 1. НСД(c, m) = 1 (при c = 0 і m > 1 умова не виконується).
        if (c == 0 || Gcd(m, c) != 1)
            return false;

        // Використовуємо Int128 для (a - 1), щоб уникнути переповнення навіть при a = long.MinValue.
        Int128 aMinus1 = (Int128)a - 1;

        // При a = 1 (a - 1 = 0) кожен простий дільник m і число 4 ділять 0, тож умови 2 і 3 виконані автоматично.
        if (aMinus1 == 0)
            return true;

        // 3. Якщо m кратне 4, то (a - 1) також має бути кратним 4.
        if (m % 4 == 0 && aMinus1 % 4 != 0)
            return false;

        // 2. (a - 1) ділиться на кожен простий дільник p числа m.
        // Доведення коректності алгоритму відсікання через НСД (O(log^2 m)):
        // Починаємо з rem = m. На кожній ітерації обчислюємо g = НСД(rem, a - 1).
        // Оскільки g | rem, після ділення rem /= g залишається коректне ціле число.
        // Якщо кожен простий дільник p поточного rem ділить (a - 1), то кожен такий p ділить і g,
        // тобто g > 1 і rem зменшується щонайменше вдвічі за ітерацію (щонайбільше 63 ітерації для 64-бітного m).
        // Якщо ж існує простий p | rem, що не ділить (a - 1), то p не ділить g і залишається у rem / g,
        // доки не буде вичерпано всі спільні з (a - 1) прості множники і не настане g = 1 при rem > 1.
        // Отже, цикл зводиться до rem == 1 тоді й лише тоді, коли кожен простий дільник m ділить (a - 1).
        long rem = m;
        while (rem > 1)
        {
            long g = Gcd(rem, aMinus1);
            if (g == 1)
                return false;

            rem /= g;
        }

        return true;
    }

    private static long Gcd(long positiveOrZeroA, Int128 b)
    {
        Int128 x = positiveOrZeroA < 0 ? -(Int128)positiveOrZeroA : positiveOrZeroA;
        Int128 y = b < 0 ? -b : b;
        while (y != 0)
        {
            Int128 t = x % y;
            x = y;
            y = t;
        }
        return (long)x;
    }

    /// <summary>
    /// Спеціалізована хеш-таблиця ковзного вікна для відстеження станів адитивного генератора
    /// без жодних виділень об'єктів у купі на кожному кроці генерації.
    /// </summary>
    private sealed class AdditiveStateHistoryTable
    {
        private readonly int _lagK;
        private long[] _history;
        private int[] _buckets;
        private int[] _next;
        private ulong[] _hashes;
        private int _count;

        public AdditiveStateHistoryTable(long[] initialWindow, int lagK, int maxSteps)
        {
            _lagK = lagK;
            int initialHistoryCap = Math.Min(lagK + maxSteps, lagK + Math.Min(maxSteps, 8192));
            _history = new long[initialHistoryCap];
            Array.Copy(initialWindow, _history, lagK);

            int initialEntryCap = Math.Min(maxSteps + 1, 8192);
            int bucketSize = NextPowerOfTwo(Math.Max(16, initialEntryCap * 2));
            _buckets = new int[bucketSize];
            Array.Fill(_buckets, -1);
            _next = new int[initialEntryCap];
            _hashes = new ulong[initialEntryCap];
            _count = 0;

            InsertNewStep(0, ComputeWindowHash(0));
        }

        public int AppendAndFindDuplicate(int step, long newValue)
        {
            int writeIdx = _lagK + step - 1;
            if (writeIdx >= _history.Length)
            {
                int newLen = Math.Max(_history.Length * 2, writeIdx + 1);
                Array.Resize(ref _history, newLen);
            }

            _history[writeIdx] = newValue;

            ulong hash = ComputeWindowHash(step);
            int bucketMask = _buckets.Length - 1;
            int bucket = (int)(hash & (ulong)bucketMask);

            ReadOnlySpan<long> currentWindow = _history.AsSpan(step, _lagK);
            for (int candidate = _buckets[bucket]; candidate != -1; candidate = _next[candidate])
            {
                if (_hashes[candidate] == hash &&
                    _history.AsSpan(candidate, _lagK).SequenceEqual(currentWindow))
                {
                    return candidate;
                }
            }

            InsertNewStep(step, hash);
            return -1;
        }

        private void InsertNewStep(int step, ulong hash)
        {
            if (step >= _next.Length)
            {
                int newCap = Math.Max(_next.Length * 2, step + 1);
                Array.Resize(ref _next, newCap);
                Array.Resize(ref _hashes, newCap);
            }

            if ((_count + 1) * 10 >= _buckets.Length * 7)
                Rehash(_buckets.Length * 2);

            int bucket = (int)(hash & (ulong)(_buckets.Length - 1));
            _hashes[step] = hash;
            _next[step] = _buckets[bucket];
            _buckets[bucket] = step;
            _count++;
        }

        private void Rehash(int newBucketSize)
        {
            int[] newBuckets = new int[newBucketSize];
            Array.Fill(newBuckets, -1);
            int mask = newBucketSize - 1;

            for (int i = 0; i < _count; i++)
            {
                int bucket = (int)(_hashes[i] & (ulong)mask);
                _next[i] = newBuckets[bucket];
                newBuckets[bucket] = i;
            }

            _buckets = newBuckets;
        }

        private ulong ComputeWindowHash(int start)
        {
            ulong h = 14695981039346656037UL;
            ReadOnlySpan<long> window = _history.AsSpan(start, _lagK);
            for (int i = 0; i < window.Length; i++)
            {
                ulong z = unchecked((ulong)window[i]) + 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                h = (h ^ z) * 1099511628211UL;
            }
            return h;
        }

        private static int NextPowerOfTwo(int value)
        {
            int p = 1;
            while (p < value)
                p <<= 1;
            return p;
        }
    }
}
