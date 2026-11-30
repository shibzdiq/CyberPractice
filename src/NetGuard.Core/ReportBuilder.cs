using System.Globalization;
using System.Text;

namespace NetGuard.Core;

/// <summary>
/// Формує текстові та Markdown-звіти про підозрілі мережеві інциденти,
/// а також CSV-експорт виявлених подій та зведеної статистики по IP.
/// </summary>
public static class ReportBuilder
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>
    /// Формує структурований текстовий звіт українською мовою.
    /// </summary>
    public static string BuildTextReport(
        AnalysisResult result,
        CsvParseResult parseResult,
        DetectionSettings settings) =>
        BuildTextReport(result, parseResult, settings, null);

    /// <summary>
    /// Формує структурований текстовий звіт українською мовою із зазначенням джерела даних.
    /// </summary>
    public static string BuildTextReport(
        AnalysisResult result,
        CsvParseResult? parseResult,
        DetectionSettings settings,
        string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(settings);

        var sb = new StringBuilder();
        string generatedAt = DateTime.Now.ToString(TimestampFormat, CultureInfo.InvariantCulture);

        sb.AppendLine("================================================================================");
        sb.AppendLine("ЗВІТ ПРО ПОТЕНЦІЙНО ПІДОЗРІЛІ МЕРЕЖЕВІ З'ЄДНАННЯ — NetGuard");
        sb.AppendLine("================================================================================");
        sb.AppendLine($"Дата формування: {generatedAt}");
        if (!string.IsNullOrWhiteSpace(sourceName))
        {
            sb.AppendLine($"Джерело журналу: {sourceName}");
        }

        sb.AppendLine();
        sb.AppendLine("1. Загальна статистика журналу");
        sb.AppendLine("--------------------------------------------------------------------------------");
        if (parseResult is not null)
        {
            sb.AppendLine($"- Оброблено рядків даних: {parseResult.TotalRowsProcessed}");
            sb.AppendLine($"- Коректних записів: {parseResult.ValidCount}");
            sb.AppendLine($"- Відхилено помилкових рядків: {parseResult.ErrorCount}");
            sb.AppendLine($"- Пропущено порожніх рядків: {parseResult.BlankLinesSkipped}");
        }
        else
        {
            sb.AppendLine($"- Проаналізовано з'єднань: {result.TotalConnections}");
        }

        sb.AppendLine($"- Унікальних IP-адрес джерела: {result.UniqueSourceIps}");
        sb.AppendLine($"- Унікальних IP-адрес призначення: {result.UniqueDestinationIps}");
        sb.AppendLine($"- Унікальних портів призначення: {result.UniquePorts}");
        sb.AppendLine($"- Загальний обсяг трафіку: {result.TotalBytes.ToString("N0", CultureInfo.InvariantCulture)} байт");

        if (result.EarliestTimestamp.HasValue && result.LatestTimestamp.HasValue)
        {
            sb.AppendLine(
                $"- Часовий діапазон: {result.EarliestTimestamp.Value.ToString(TimestampFormat, CultureInfo.InvariantCulture)} .. {result.LatestTimestamp.Value.ToString(TimestampFormat, CultureInfo.InvariantCulture)}");
        }

        sb.AppendLine();
        sb.AppendLine("2. Порогові параметри аналізу");
        sb.AppendLine("--------------------------------------------------------------------------------");
        sb.AppendLine($"- Поріг високої кількості з'єднань (на IP): {settings.HighConnectionThreshold}");
        sb.AppendLine($"- Поріг кількості різних портів (на IP): {settings.HighDistinctPortsThreshold}");
        sb.AppendLine($"- Мін. довжина послідовного сканування портів (на вузол): {settings.SequentialPortMinLength}");
        sb.AppendLine($"- Тривалість часового вікна: {settings.TimeWindowSeconds} с");
        sb.AppendLine($"- Поріг різних портів у часовому вікні: {settings.TimeWindowPortThreshold}");

        sb.AppendLine();
        sb.AppendLine("3. Розподіл IP-адрес за рівнями ризику");
        sb.AppendLine("--------------------------------------------------------------------------------");
        sb.AppendLine($"- Високий ризик:    {result.RiskSummary.High}");
        sb.AppendLine($"- Середній ризик:   {result.RiskSummary.Medium}");
        sb.AppendLine($"- Низький ризик:    {result.RiskSummary.Low}");
        sb.AppendLine($"- Нормальний стан:  {result.RiskSummary.Normal}");
        sb.AppendLine($"- Загальна кількість зафіксованих інцидентів: {result.Findings.Count}");

        sb.AppendLine();
        sb.AppendLine("4. Виявлені підозрілі події");
        sb.AppendLine("--------------------------------------------------------------------------------");
        if (result.Findings.Count == 0)
        {
            sb.AppendLine("Підозрілої активності за заданими порогами не виявлено.");
        }
        else
        {
            for (int i = 0; i < result.Findings.Count; i++)
            {
                SuspiciousActivity f = result.Findings[i];
                string target = string.IsNullOrEmpty(f.TargetIp) ? "різні вузли" : f.TargetIp;
                string portsPreview = FormatPortsPreview(f.EvidencePorts);
                sb.AppendLine(
                    $"[{i + 1}] [{f.RiskLevel.ToUkrainian()}] {f.Type.ToUkrainian()} | Джерело: {f.SourceIp} -> {target}");
                sb.AppendLine(
                    $"    Часове вікно: {f.WindowStart.ToString(TimestampFormat, CultureInfo.InvariantCulture)} .. {f.WindowEnd.ToString(TimestampFormat, CultureInfo.InvariantCulture)} | З'єднань: {f.ConnectionCount} | Портів: {f.DistinctPortCount}");
                sb.AppendLine($"    Порти-докази: {portsPreview}");
                sb.AppendLine($"    Опис: {f.Details}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("5. Зведена статистика за IP-адресами джерела");
        sb.AppendLine("--------------------------------------------------------------------------------");
        if (result.IpSummaries.Count == 0)
        {
            sb.AppendLine("Записи для зведення відсутні.");
        }
        else
        {
            for (int i = 0; i < result.IpSummaries.Count; i++)
            {
                IpConnectionSummary s = result.IpSummaries[i];
                string reasonsText = s.Reasons.Count == 0 ? "без зауважень" : string.Join(", ", s.Reasons);
                sb.AppendLine(
                    $"- {s.SourceIp,-18} | Ризик: {s.RiskLevel.ToUkrainian(),-10} | З'єднань: {s.TotalConnections,4} | Портів: {s.UniquePorts,3} | Цілей: {s.UniqueDestinationIps,3} | Байтів: {s.TotalBytes.ToString(CultureInfo.InvariantCulture)} | Ознаки: {reasonsText}");
            }
        }

        if (parseResult is not null && parseResult.Errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("6. Діагностика некоректних рядків CSV");
            sb.AppendLine("--------------------------------------------------------------------------------");
            for (int i = 0; i < parseResult.Errors.Count; i++)
            {
                CsvRowError err = parseResult.Errors[i];
                sb.AppendLine($"- Рядок {err.LineNumber}: {err.ErrorMessage}");
                sb.AppendLine($"  Вміст: {err.RawLine}");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Формує звіт про інциденти у форматі Markdown українською мовою.
    /// </summary>
    public static string BuildMarkdownReport(
        AnalysisResult result,
        CsvParseResult? parseResult,
        DetectionSettings settings,
        string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(settings);

        var sb = new StringBuilder();
        string generatedAt = DateTime.Now.ToString(TimestampFormat, CultureInfo.InvariantCulture);

        sb.AppendLine("# Звіт про потенційно підозрілі мережеві з'єднання — NetGuard");
        sb.AppendLine();
        sb.AppendLine($"- **Дата формування:** `{generatedAt}`");
        if (!string.IsNullOrWhiteSpace(sourceName))
        {
            sb.AppendLine($"- **Джерело журналу:** `{sourceName}`");
        }

        sb.AppendLine();
        sb.AppendLine("## 1. Загальна статистика журналу");
        sb.AppendLine();
        if (parseResult is not null)
        {
            sb.AppendLine($"- Оброблено рядків даних: **{parseResult.TotalRowsProcessed}**");
            sb.AppendLine($"- Коректних записів: **{parseResult.ValidCount}**");
            sb.AppendLine($"- Помилкових рядків: **{parseResult.ErrorCount}**");
        }
        else
        {
            sb.AppendLine($"- Проаналізовано з'єднань: **{result.TotalConnections}**");
        }

        sb.AppendLine($"- Унікальних IP джерела: **{result.UniqueSourceIps}**");
        sb.AppendLine($"- Унікальних IP призначення: **{result.UniqueDestinationIps}**");
        sb.AppendLine($"- Унікальних портів: **{result.UniquePorts}**");
        sb.AppendLine($"- Загальний обсяг трафіку: **{result.TotalBytes.ToString(CultureInfo.InvariantCulture)} байт**");

        sb.AppendLine();
        sb.AppendLine("## 2. Порогові параметри аналізу");
        sb.AppendLine();
        sb.AppendLine("| Параметр | Значення |");
        sb.AppendLine("|---|---:|");
        sb.AppendLine($"| Поріг з'єднань з однієї IP | {settings.HighConnectionThreshold} |");
        sb.AppendLine($"| Поріг унікальних портів | {settings.HighDistinctPortsThreshold} |");
        sb.AppendLine($"| Мін. послідовних портів (1 вузол) | {settings.SequentialPortMinLength} |");
        sb.AppendLine($"| Тривалість часового вікна (с) | {settings.TimeWindowSeconds} |");
        sb.AppendLine($"| Поріг портів у часовому вікні | {settings.TimeWindowPortThreshold} |");

        sb.AppendLine();
        sb.AppendLine("## 3. Розподіл IP-адрес за рівнями ризику");
        sb.AppendLine();
        sb.AppendLine($"- **Високий:** {result.RiskSummary.High}");
        sb.AppendLine($"- **Середній:** {result.RiskSummary.Medium}");
        sb.AppendLine($"- **Низький:** {result.RiskSummary.Low}");
        sb.AppendLine($"- **Нормальний:** {result.RiskSummary.Normal}");

        sb.AppendLine();
        sb.AppendLine("## 4. Виявлені підозрілі події");
        sb.AppendLine();
        if (result.Findings.Count == 0)
        {
            sb.AppendLine("Підозрілої активності за заданими порогами не виявлено.");
        }
        else
        {
            sb.AppendLine("| Рівень ризику | Тип аномалії | IP джерела | Цільовий IP | Вікно | Опис |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (SuspiciousActivity f in result.Findings)
            {
                string target = string.IsNullOrEmpty(f.TargetIp) ? "—" : f.TargetIp;
                string window = $"{f.WindowStart.ToString(TimestampFormat, CultureInfo.InvariantCulture)} .. {f.WindowEnd.ToString(TimestampFormat, CultureInfo.InvariantCulture)}";
                sb.AppendLine($"| {f.RiskLevel.ToUkrainian()} | {f.Type.ToUkrainian()} | `{f.SourceIp}` | `{target}` | {window} | {f.Details} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 5. Зведена статистика за IP-адресами джерела");
        sb.AppendLine();
        sb.AppendLine("| IP джерела | З'єднань | Унікальних цілей | Унікальних портів | Байтів | Ризик | Ознаки |");
        sb.AppendLine("|---|---:|---:|---:|---:|---|---|");
        foreach (IpConnectionSummary s in result.IpSummaries)
        {
            string reasonsText = s.Reasons.Count == 0 ? "—" : string.Join(", ", s.Reasons);
            sb.AppendLine($"| `{s.SourceIp}` | {s.TotalConnections} | {s.UniqueDestinationIps} | {s.UniquePorts} | {s.TotalBytes.ToString(CultureInfo.InvariantCulture)} | {s.RiskLevel.ToUkrainian()} | {reasonsText} |");
        }

        if (parseResult is not null && parseResult.Errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 6. Діагностика некоректних рядків CSV");
            sb.AppendLine();
            sb.AppendLine("| Рядок | Помилка |");
            sb.AppendLine("|---:|---|");
            foreach (CsvRowError err in parseResult.Errors)
            {
                sb.AppendLine($"| {err.LineNumber} | {err.ErrorMessage} |");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Формує CSV-таблицю виявлених підозрілих подій у форматі RFC-4180.
    /// </summary>
    public static string BuildFindingsCsv(AnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var sb = new StringBuilder();
        sb.AppendLine("SourceIp,TargetIp,AnomalyType,RiskLevel,ConnectionCount,DistinctPortCount,WindowStart,WindowEnd,EvidencePorts,Details");

        foreach (SuspiciousActivity f in result.Findings)
        {
            string ports = string.Join(';', f.EvidencePorts.Select(p => p.ToString(CultureInfo.InvariantCulture)));
            sb.Append(EscapeCsvField(f.SourceIp)).Append(',');
            sb.Append(EscapeCsvField(f.TargetIp ?? string.Empty)).Append(',');
            sb.Append(EscapeCsvField(f.Type.ToUkrainian())).Append(',');
            sb.Append(EscapeCsvField(f.RiskLevel.ToUkrainian())).Append(',');
            sb.Append(f.ConnectionCount.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(f.DistinctPortCount.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsvField(f.WindowStart.ToString(TimestampFormat, CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsvField(f.WindowEnd.ToString(TimestampFormat, CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsvField(ports)).Append(',');
            sb.AppendLine(EscapeCsvField(f.Details));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Формує CSV-таблицю зведеної статистики по IP-адресах джерела у форматі RFC-4180.
    /// </summary>
    public static string BuildIpSummariesCsv(AnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var sb = new StringBuilder();
        sb.AppendLine("SourceIp,TotalConnections,UniqueDestinationIps,UniquePorts,TotalBytes,RiskLevel,FirstSeen,LastSeen,Reasons");

        foreach (IpConnectionSummary s in result.IpSummaries)
        {
            string reasons = string.Join("; ", s.Reasons);
            sb.Append(EscapeCsvField(s.SourceIp)).Append(',');
            sb.Append(s.TotalConnections.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.UniqueDestinationIps.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.UniquePorts.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(s.TotalBytes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsvField(s.RiskLevel.ToUkrainian())).Append(',');
            sb.Append(EscapeCsvField(s.FirstSeen.ToString(TimestampFormat, CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsvField(s.LastSeen.ToString(TimestampFormat, CultureInfo.InvariantCulture))).Append(',');
            sb.AppendLine(EscapeCsvField(reasons));
        }

        return sb.ToString();
    }

    private static string EscapeCsvField(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    private static string FormatPortsPreview(IReadOnlyList<int> ports)
    {
        if (ports.Count == 0)
        {
            return "—";
        }

        const int maxShown = 20;
        if (ports.Count <= maxShown)
        {
            return string.Join(", ", ports);
        }

        string prefix = string.Join(", ", ports.Take(maxShown));
        return $"{prefix} ... (усього {ports.Count})";
    }
}
