using System.Globalization;
using System.IO;
using System.Text;
using PrngLab.Core;
using ScottPlot.WPF;

namespace PrngLab.App;

/// <summary>
/// Сервіс експорту результатів дослідження ГПВЧ у форматах CSV (UTF-8 BOM), TXT та PNG.
/// </summary>
public static class ExportService
{
    private static readonly Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>
    /// Знімковий набір результатів поточного дослідження для формування звітів.
    /// </summary>
    public sealed record ResearchExportBundle(
        string ParametersSummary,
        int SampleLength,
        int MaxPeriodSteps,
        SequenceStatistics LcgStats,
        SequenceStatistics AdditiveStats,
        SequenceStatistics MiddleSquareStats,
        IReadOnlyList<PeriodResult> PeriodResults,
        IReadOnlyList<ParameterImpactRow> ParameterImpactRows,
        RunsTestResult LcgRuns,
        RunsTestResult AdditiveRuns,
        RunsTestResult MiddleSquareRuns,
        IReadOnlyList<BenchmarkEntry>? Benchmarks);

    /// <summary>
    /// Експортує всі доступні таблиці дослідження у єдиний структурований CSV-файл (UTF-8 з BOM).
    /// </summary>
    public static void ExportCsv(string filePath, ResearchExportBundle bundle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(bundle);

        var sb = new StringBuilder();

        AppendCsvRow(sb, ["Розділ", "Параметри / Метадані"]);
        AppendCsvRow(sb, ["Заголовок", "PrngLab — Варіант 15 (Степаник Михайло, КБ-26)"]);
        AppendCsvRow(sb, ["Дата експорту", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)]);
        AppendCsvRow(sb, ["Параметри", bundle.ParametersSummary]);
        sb.AppendLine();

        // Статистичні характеристики
        AppendCsvRow(sb, ["Статистичні характеристики", "ЛКГ", "Адитивний", "Середніх квадратів"]);
        AppendCsvRow(sb, ["Обсяг вибірки N", FmtInt(bundle.LcgStats.Count), FmtInt(bundle.AdditiveStats.Count), FmtInt(bundle.MiddleSquareStats.Count)]);
        AppendCsvRow(sb, ["Математичне сподівання", FmtDbl(bundle.LcgStats.Mean), FmtDbl(bundle.AdditiveStats.Mean), FmtDbl(bundle.MiddleSquareStats.Mean)]);
        AppendCsvRow(sb, ["Дисперсія (вибіркова)", FmtDbl(bundle.LcgStats.Variance), FmtDbl(bundle.AdditiveStats.Variance), FmtDbl(bundle.MiddleSquareStats.Variance)]);
        AppendCsvRow(sb, ["СКВ", FmtDbl(bundle.LcgStats.StandardDeviation), FmtDbl(bundle.AdditiveStats.StandardDeviation), FmtDbl(bundle.MiddleSquareStats.StandardDeviation)]);
        AppendCsvRow(sb, ["Мінімум", FmtDbl(bundle.LcgStats.Min), FmtDbl(bundle.AdditiveStats.Min), FmtDbl(bundle.MiddleSquareStats.Min)]);
        AppendCsvRow(sb, ["Максимум", FmtDbl(bundle.LcgStats.Max), FmtDbl(bundle.AdditiveStats.Max), FmtDbl(bundle.MiddleSquareStats.Max)]);
        AppendCsvRow(sb, ["Медіана", FmtDbl(bundle.LcgStats.Median), FmtDbl(bundle.AdditiveStats.Median), FmtDbl(bundle.MiddleSquareStats.Median)]);
        AppendCsvRow(sb, ["Коефіцієнт варіації (%)", FmtDbl(bundle.LcgStats.CoefficientOfVariationPercent, "F4"), FmtDbl(bundle.AdditiveStats.CoefficientOfVariationPercent, "F4"), FmtDbl(bundle.MiddleSquareStats.CoefficientOfVariationPercent, "F4")]);
        sb.AppendLine();

        // Аналіз періоду
        AppendCsvRow(sb, ["Генератор", "Початкові параметри", "Кроків перевірено", "Період стану", "Передперіод", "Унікальних станів", "1-й повтор виходу", "Унікальних виходів", "Макс. теор. період", "Примітка"]);
        foreach (var p in bundle.PeriodResults)
        {
            AppendCsvRow(sb,
            [
                p.GeneratorName,
                p.InitialValueText,
                FmtInt(p.SequenceLength),
                p.Period?.ToString(CultureInfo.InvariantCulture) ?? $">{bundle.MaxPeriodSteps}",
                p.PrePeriod?.ToString(CultureInfo.InvariantCulture) ?? "—",
                FmtInt(p.UniqueStatesBeforeRepeat),
                p.FirstOutputRepeatIndex?.ToString(CultureInfo.InvariantCulture) ?? "Не виявлено",
                FmtInt(p.UniqueOutputsBeforeRepeat),
                p.TheoreticalMaxPeriodText,
                p.Notes
            ]);
        }
        sb.AppendLine();

        // Вплив параметрів ЛКГ
        AppendCsvRow(sb, ["Конфігурація ЛКГ", "a", "c", "m", "Період", "Передперіод", "Унікальних станів", "Умови Галла–Добелла", "Висновок"]);
        foreach (var row in bundle.ParameterImpactRows)
        {
            AppendCsvRow(sb,
            [
                row.Label,
                FmtInt(row.A),
                FmtInt(row.C),
                FmtInt(row.M),
                row.Period?.ToString(CultureInfo.InvariantCulture) ?? "Перевищено межу",
                row.PrePeriod?.ToString(CultureInfo.InvariantCulture) ?? "—",
                FmtInt(row.UniqueStatesBeforeRepeat),
                row.SatisfiesHullDobell ? "Так" : "Ні",
                row.Conclusion
            ]);
        }
        sb.AppendLine();

        // Перевірка серій
        AppendCsvRow(sb, ["Перевірка серій", "ЛКГ", "Адитивний", "Середніх квадратів"]);
        AppendCsvRow(sb, ["Кількість елементів", FmtInt(bundle.LcgRuns.TotalCount), FmtInt(bundle.AdditiveRuns.TotalCount), FmtInt(bundle.MiddleSquareRuns.TotalCount)]);
        AppendCsvRow(sb, ["Загальна кількість серій", FmtInt(bundle.LcgRuns.TotalRuns), FmtInt(bundle.AdditiveRuns.TotalRuns), FmtInt(bundle.MiddleSquareRuns.TotalRuns)]);
        AppendCsvRow(sb, ["Середня довжина серії", FmtDbl(bundle.LcgRuns.AverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.AverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.AverageRunLength, "F4")]);
        AppendCsvRow(sb, ["Максимальна довжина серії", FmtInt(bundle.LcgRuns.MaxRunLength), FmtInt(bundle.AdditiveRuns.MaxRunLength), FmtInt(bundle.MiddleSquareRuns.MaxRunLength)]);
        AppendCsvRow(sb, ["Серій нулів (x < 0.5)", FmtInt(bundle.LcgRuns.ZeroRuns), FmtInt(bundle.AdditiveRuns.ZeroRuns), FmtInt(bundle.MiddleSquareRuns.ZeroRuns)]);
        AppendCsvRow(sb, ["Середня довжина серій 0", FmtDbl(bundle.LcgRuns.ZeroAverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.ZeroAverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.ZeroAverageRunLength, "F4")]);
        AppendCsvRow(sb, ["Макс. довжина серій 0", FmtInt(bundle.LcgRuns.ZeroMaxRunLength), FmtInt(bundle.AdditiveRuns.ZeroMaxRunLength), FmtInt(bundle.MiddleSquareRuns.ZeroMaxRunLength)]);
        AppendCsvRow(sb, ["Серій одиниць (x >= 0.5)", FmtInt(bundle.LcgRuns.OneRuns), FmtInt(bundle.AdditiveRuns.OneRuns), FmtInt(bundle.MiddleSquareRuns.OneRuns)]);
        AppendCsvRow(sb, ["Середня довжина серій 1", FmtDbl(bundle.LcgRuns.OneAverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.OneAverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.OneAverageRunLength, "F4")]);
        AppendCsvRow(sb, ["Макс. довжина серій 1", FmtInt(bundle.LcgRuns.OneMaxRunLength), FmtInt(bundle.AdditiveRuns.OneMaxRunLength), FmtInt(bundle.MiddleSquareRuns.OneMaxRunLength)]);

        if (bundle.Benchmarks is { Count: > 0 })
        {
            sb.AppendLine();
            AppendCsvRow(sb, ["Розмір N", "Генератор", "Час (мс)", "Швидкість (чисел/с)"]);
            foreach (var b in bundle.Benchmarks)
            {
                AppendCsvRow(sb,
                [
                    FmtInt(b.Count),
                    b.GeneratorName,
                    b.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture),
                    b.NumbersPerSecond.ToString("F0", CultureInfo.InvariantCulture)
                ]);
            }
        }

        File.WriteAllText(filePath, sb.ToString(), Utf8Bom);
    }

    /// <summary>
    /// Експортує текстовий звіт із вирівняними таблицями українською мовою (UTF-8 з BOM).
    /// </summary>
    public static void ExportTextReport(string filePath, ResearchExportBundle bundle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(bundle);

        var sb = new StringBuilder();
        sb.AppendLine("====================================================================================");
        sb.AppendLine("PrngLab — Звіт про дослідження генераторів псевдовипадкових чисел");
        sb.AppendLine("Варіант 15 (Степаник Михайло, КБ-26)");
        sb.AppendLine($"Час формування: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Параметри запуску: {bundle.ParametersSummary}");
        sb.AppendLine("====================================================================================");
        sb.AppendLine();

        sb.AppendLine("1. СТАТИСТИЧНІ ХАРАКТЕРИСТИКИ (N = " + bundle.SampleLength + ")");
        sb.AppendLine($"{"Показник",-38} | {"ЛКГ",14} | {"Адитивний",14} | {"Середніх кв.",14}");
        sb.AppendLine(new string('-', 88));
        AppendTxtRow(sb, "Математичне сподівання", FmtDbl(bundle.LcgStats.Mean), FmtDbl(bundle.AdditiveStats.Mean), FmtDbl(bundle.MiddleSquareStats.Mean));
        AppendTxtRow(sb, "Дисперсія (вибіркова)", FmtDbl(bundle.LcgStats.Variance), FmtDbl(bundle.AdditiveStats.Variance), FmtDbl(bundle.MiddleSquareStats.Variance));
        AppendTxtRow(sb, "СКВ", FmtDbl(bundle.LcgStats.StandardDeviation), FmtDbl(bundle.AdditiveStats.StandardDeviation), FmtDbl(bundle.MiddleSquareStats.StandardDeviation));
        AppendTxtRow(sb, "Мінімум", FmtDbl(bundle.LcgStats.Min), FmtDbl(bundle.AdditiveStats.Min), FmtDbl(bundle.MiddleSquareStats.Min));
        AppendTxtRow(sb, "Максимум", FmtDbl(bundle.LcgStats.Max), FmtDbl(bundle.AdditiveStats.Max), FmtDbl(bundle.MiddleSquareStats.Max));
        AppendTxtRow(sb, "Медіана", FmtDbl(bundle.LcgStats.Median), FmtDbl(bundle.AdditiveStats.Median), FmtDbl(bundle.MiddleSquareStats.Median));
        AppendTxtRow(sb, "Коефіцієнт варіації (%)", FmtDbl(bundle.LcgStats.CoefficientOfVariationPercent, "F4"), FmtDbl(bundle.AdditiveStats.CoefficientOfVariationPercent, "F4"), FmtDbl(bundle.MiddleSquareStats.CoefficientOfVariationPercent, "F4"));
        sb.AppendLine();

        sb.AppendLine("2. ДОСЛІДЖЕННЯ ПЕРІОДУ ВНУТРІШНЬОГО СТАНУ");
        foreach (var p in bundle.PeriodResults)
        {
            string perText = p.Period?.ToString(CultureInfo.InvariantCulture) ?? $">{bundle.MaxPeriodSteps}";
            string repText = p.FirstOutputRepeatIndex?.ToString(CultureInfo.InvariantCulture) ?? "не виявлено";
            sb.AppendLine($"- {p.GeneratorName}: період={perText}, передперіод={p.PrePeriod?.ToString(CultureInfo.InvariantCulture) ?? "—"}, унікальних станів={p.UniqueStatesBeforeRepeat}, 1-й повтор виходу={repText}, теор. макс.={p.TheoreticalMaxPeriodText}");
            sb.AppendLine($"  Примітка: {p.Notes}");
        }
        sb.AppendLine();

        sb.AppendLine("3. ВПЛИВ ПАРАМЕТРІВ ЛКГ НА ДОВЖИНУ ПЕРІОДУ");
        foreach (var r in bundle.ParameterImpactRows)
        {
            string perText = r.Period?.ToString(CultureInfo.InvariantCulture) ?? $">{bundle.MaxPeriodSteps}";
            sb.AppendLine($"- {r.Label} (a={r.A}, c={r.C}, m={r.M}): період={perText}, Галла–Добелла={(r.SatisfiesHullDobell ? "Так" : "Ні")} — {r.Conclusion}");
        }
        sb.AppendLine();

        sb.AppendLine("4. ПЕРЕВІРКА СЕРІЙ (x < 0.5 -> 0, x >= 0.5 -> 1)");
        sb.AppendLine($"{"Показник",-38} | {"ЛКГ",14} | {"Адитивний",14} | {"Середніх кв.",14}");
        sb.AppendLine(new string('-', 88));
        AppendTxtRow(sb, "Загальна кількість серій", FmtInt(bundle.LcgRuns.TotalRuns), FmtInt(bundle.AdditiveRuns.TotalRuns), FmtInt(bundle.MiddleSquareRuns.TotalRuns));
        AppendTxtRow(sb, "Середня довжина серії", FmtDbl(bundle.LcgRuns.AverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.AverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.AverageRunLength, "F4"));
        AppendTxtRow(sb, "Максимальна довжина серії", FmtInt(bundle.LcgRuns.MaxRunLength), FmtInt(bundle.AdditiveRuns.MaxRunLength), FmtInt(bundle.MiddleSquareRuns.MaxRunLength));
        AppendTxtRow(sb, "Кількість серій нулів (0)", FmtInt(bundle.LcgRuns.ZeroRuns), FmtInt(bundle.AdditiveRuns.ZeroRuns), FmtInt(bundle.MiddleSquareRuns.ZeroRuns));
        AppendTxtRow(sb, "Середня довжина серій 0", FmtDbl(bundle.LcgRuns.ZeroAverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.ZeroAverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.ZeroAverageRunLength, "F4"));
        AppendTxtRow(sb, "Макс. довжина серій 0", FmtInt(bundle.LcgRuns.ZeroMaxRunLength), FmtInt(bundle.AdditiveRuns.ZeroMaxRunLength), FmtInt(bundle.MiddleSquareRuns.ZeroMaxRunLength));
        AppendTxtRow(sb, "Кількість серій одиниць (1)", FmtInt(bundle.LcgRuns.OneRuns), FmtInt(bundle.AdditiveRuns.OneRuns), FmtInt(bundle.MiddleSquareRuns.OneRuns));
        AppendTxtRow(sb, "Середня довжина серій 1", FmtDbl(bundle.LcgRuns.OneAverageRunLength, "F4"), FmtDbl(bundle.AdditiveRuns.OneAverageRunLength, "F4"), FmtDbl(bundle.MiddleSquareRuns.OneAverageRunLength, "F4"));
        AppendTxtRow(sb, "Макс. довжина серій 1", FmtInt(bundle.LcgRuns.OneMaxRunLength), FmtInt(bundle.AdditiveRuns.OneMaxRunLength), FmtInt(bundle.MiddleSquareRuns.OneMaxRunLength));

        if (bundle.Benchmarks is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("5. ЗАМІРИ ШВИДКОДІЇ (10^3 - 10^7)");
            sb.AppendLine($"{"Розмір N",12} | {"Генератор",-20} | {"Час (мс)",12} | {"Швидкість (млн/с)",18}");
            sb.AppendLine(new string('-', 70));
            foreach (var b in bundle.Benchmarks)
            {
                sb.AppendLine($"{b.Count,12:N0} | {b.GeneratorName,-20} | {b.ElapsedMilliseconds,12:F3} | {b.NumbersPerSecond / 1_000_000.0,18:F2}");
            }
        }

        File.WriteAllText(filePath, sb.ToString(), Utf8Bom);
    }

    /// <summary>
    /// Зберігає окремий графік ScottPlot у PNG із роздільною здатністю 1200x720.
    /// </summary>
    public static void ExportPlotPng(WpfPlot wpfPlot, string filePath, int width = 1200, int height = 720)
    {
        ArgumentNullException.ThrowIfNull(wpfPlot);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        wpfPlot.Plot.SavePng(filePath, width, height);
    }

    /// <summary>
    /// Зберігає всі сформовані графіки дослідження у вказану теку у форматі PNG (1200x720).
    /// </summary>
    public static IReadOnlyList<string> ExportAllChartsPng(
        string folderPath,
        WpfPlot periodChart,
        WpfPlot pairsLcg,
        WpfPlot pairsAdditive,
        WpfPlot pairsMiddleSquare,
        WpfPlot benchmarkPlot,
        bool hasBenchmarkData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        Directory.CreateDirectory(folderPath);

        var saved = new List<string>();
        var items = new List<(string FileName, WpfPlot Plot)>
        {
            ("period_chart.png", periodChart),
            ("pairs_lcg.png", pairsLcg),
            ("pairs_additive.png", pairsAdditive),
            ("pairs_middlesquare.png", pairsMiddleSquare)
        };

        if (hasBenchmarkData)
            items.Add(("benchmark_chart.png", benchmarkPlot));

        foreach (var (fileName, plot) in items)
        {
            string fullPath = Path.Combine(folderPath, fileName);
            ExportPlotPng(plot, fullPath);
            saved.Add(fileName);
        }

        return saved;
    }

    private static void AppendCsvRow(StringBuilder sb, IReadOnlyList<string> cells)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(EscapeCsvCell(cells[i]));
        }
        sb.AppendLine();
    }

    private static void AppendTxtRow(StringBuilder sb, string label, string lcg, string add, string ms)
        => sb.AppendLine($"{label,-38} | {lcg,14} | {add,14} | {ms,14}");

    private static string EscapeCsvCell(string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
            return value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static string FmtInt(long val) => val.ToString(CultureInfo.InvariantCulture);

    private static string FmtDbl(double val, string fmt = "F6") => val.ToString(fmt, CultureInfo.InvariantCulture);
}
