using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetGuard.Core;

/// <summary>
/// Парсер CSV-журналів мережевих з'єднань із підтримкою лапок RFC-4180,
/// автоматичним визначенням заголовка та детальною посторінковою/порядковою валідацією.
/// </summary>
public static class CsvLogParser
{
    // Допустимі назви першого стовпця (IP джерела) у рядку заголовка
    private static readonly HashSet<string> SourceHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "sourceip", "source_ip", "src_ip", "src", "source",
        "ip-адреса джерела", "ip адреса джерела", "ip джерела", "джерело"
    };

    // Допустимі назви третього стовпця (порт) у рядку заголовка
    private static readonly HashSet<string> PortHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "port", "dst_port", "destination_port", "порт", "номер порту"
    };

    // Допустимі назви шостого стовпця (кількість байтів) у рядку заголовка
    private static readonly HashSet<string> BytesHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "bytestransferred", "bytes_transferred", "bytes",
        "байти", "кількість байтів", "кількість переданих байтів"
    };

    // Формати дати та часу без зміщення часового поясу
    private static readonly string[] WallClockDateFormats =
    [
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.fff",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ss.fff",
        "dd.MM.yyyy HH:mm:ss",
        "dd.MM.yyyy HH:mm",
        "dd/MM/yyyy HH:mm:ss"
    ];

    // Формати дати та часу з явним індикатором часового поясу / UTC (наприклад, суфікс Z)
    private static readonly string[] OffsetDateFormats =
    [
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.fffK",
        "yyyy-MM-dd HH:mm:ssK"
    ];

    private static readonly CultureInfo UkrainianCulture = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>
    /// Асинхронно зчитує та розбирає CSV-файл журналу з кодуванням UTF-8.
    /// </summary>
    public static async Task<CsvParseResult> ParseFileAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Шлях до CSV-файлу не може бути порожнім.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("CSV-файл журналу не знайдено.", filePath);
        }

        var lines = new List<string>();
        using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 4096,
            useAsync: true);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            lines.Add(line);
        }

        return ParseLines(lines, cancellationToken);
    }

    /// <summary>
    /// Розбирає текстовий вміст CSV-журналу.
    /// </summary>
    public static CsvParseResult ParseText(
        string csvContent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csvContent);

        var lines = new List<string>();
        using var reader = new StringReader(csvContent);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lines.Add(line);
        }

        return ParseLines(lines, cancellationToken);
    }

    /// <summary>
    /// Послідовно розбирає та валідує перелік рядків CSV-журналу.
    /// </summary>
    public static CsvParseResult ParseLines(
        IEnumerable<string> lines,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var records = new List<ConnectionRecord>();
        var errors = new List<CsvRowError>();
        int totalRowsProcessed = 0;
        bool headerSkipped = false;
        int blankLinesSkipped = 0;
        bool seenFirstNonBlank = false;
        int lineNumber = 0;

        foreach (string rawInput in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;

            string rawLine = rawInput ?? string.Empty;
            if (lineNumber == 1 && rawLine.Length > 0 && rawLine[0] == '\uFEFF')
            {
                // Видалення маркера порядку байтів UTF-8 (BOM) на початку першого рядка
                rawLine = rawLine[1..];
            }

            if (string.IsNullOrWhiteSpace(rawLine))
            {
                blankLinesSkipped++;
                continue;
            }

            if (!SplitCsvLine(rawLine, out List<string> fields, out string? quoteError))
            {
                seenFirstNonBlank = true;
                totalRowsProcessed++;
                errors.Add(new CsvRowError(lineNumber, rawLine, quoteError!));
                continue;
            }

            // Перевірка першого непорожнього рядка на наявність заголовка
            if (!seenFirstNonBlank)
            {
                seenFirstNonBlank = true;
                if (IsHeaderRow(fields))
                {
                    headerSkipped = true;
                    continue;
                }
            }

            totalRowsProcessed++;

            if (fields.Count != 6)
            {
                errors.Add(new CsvRowError(
                    lineNumber,
                    rawLine,
                    $"Очікується 6 стовпців (IP джерела, IP призначення, порт, протокол, дата/час, байти), отримано {fields.Count}."));
                continue;
            }

            var rowErrors = new List<string>();

            if (!TryNormalizeIp(fields[0], out string sourceIp))
            {
                rowErrors.Add($"Некоректна IP-адреса джерела '{fields[0]}'.");
            }

            if (!TryNormalizeIp(fields[1], out string destinationIp))
            {
                rowErrors.Add($"Некоректна IP-адреса призначення '{fields[1]}'.");
            }

            if (!int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ||
                port < 0 ||
                port > 65535)
            {
                rowErrors.Add($"Некоректний номер порту '{fields[2]}' (допустимо 0..65535).");
            }

            string protocolRaw = fields[3].Trim();
            if (string.IsNullOrEmpty(protocolRaw))
            {
                rowErrors.Add("Порожнє значення протоколу.");
            }

            if (!TryParseTimestamp(fields[4], out DateTime timestamp))
            {
                rowErrors.Add($"Некоректний формат дати та часу '{fields[4]}'.");
            }

            if (!long.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytesTransferred) ||
                bytesTransferred < 0)
            {
                rowErrors.Add($"Некоректна кількість байтів '{fields[5]}' (очікується невід'ємне ціле число).");
            }

            if (rowErrors.Count > 0)
            {
                errors.Add(new CsvRowError(lineNumber, rawLine, string.Join("; ", rowErrors)));
                continue;
            }

            records.Add(new ConnectionRecord(
                lineNumber,
                sourceIp,
                destinationIp,
                port,
                protocolRaw.ToUpperInvariant(),
                timestamp,
                bytesTransferred));
        }

        return new CsvParseResult(records, errors, totalRowsProcessed, headerSkipped, blankLinesSkipped);
    }

    /// <summary>
    /// Розбиває рядок CSV з урахуванням лапок RFC-4180 та обрізанням зайвих пробілів.
    /// </summary>
    private static bool SplitCsvLine(string line, out List<string> fields, out string? errorMessage)
    {
        fields = new List<string>();
        errorMessage = null;

        var current = new StringBuilder();
        bool inQuotes = false;
        bool expectingCommaOrEnd = false;
        bool fieldStarted = false;

        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        // Екранована подвійна лапка всередині поля
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                        expectingCommaOrEnd = true;
                    }
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (expectingCommaOrEnd)
            {
                if (ch == ',')
                {
                    fields.Add(current.ToString().Trim());
                    current.Clear();
                    expectingCommaOrEnd = false;
                    fieldStarted = false;
                }
                else if (char.IsWhiteSpace(ch))
                {
                    // Дозволяємо пробіли після закриття лапок перед комою
                }
                else
                {
                    errorMessage = "Некоректний символ після закриття лапок у рядку CSV.";
                    return false;
                }

                continue;
            }

            if (ch == ',')
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
                fieldStarted = false;
            }
            else if (ch == '"' && !fieldStarted)
            {
                // Початок поля у лапках (пробіли перед лапками ігноруються)
                current.Clear();
                inQuotes = true;
                fieldStarted = true;
            }
            else if (char.IsWhiteSpace(ch) && !fieldStarted)
            {
                current.Append(ch);
            }
            else
            {
                fieldStarted = true;
                current.Append(ch);
            }
        }

        if (inQuotes)
        {
            errorMessage = "Незакриті лапки в рядку CSV.";
            return false;
        }

        fields.Add(current.ToString().Trim());
        return true;
    }

    private static bool IsHeaderRow(IReadOnlyList<string> fields)
    {
        if (fields.Count != 6)
        {
            return false;
        }

        if (TryNormalizeIp(fields[0], out _))
        {
            return false;
        }

        string col0 = fields[0].Trim();
        string col2 = fields[2].Trim();
        string col5 = fields[5].Trim();

        return SourceHeaderTokens.Contains(col0) &&
               (PortHeaderTokens.Contains(col2) || BytesHeaderTokens.Contains(col5));
    }

    /// <summary>
    /// Перевіряє строгий 4-октетний формат IPv4 або коректний формат IPv6.
    /// </summary>
    private static bool TryNormalizeIp(string raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            if (IPAddress.TryParse(trimmed, out IPAddress? ip6) &&
                ip6.AddressFamily == AddressFamily.InterNetworkV6)
            {
                normalized = ip6.ToString();
                return true;
            }

            return false;
        }

        // Сувора перевірка 4 октетів IPv4 (відхиляє скорочені записи на кшталт "12345" чи "10.1")
        string[] segments = trimmed.Split('.');
        if (segments.Length != 4)
        {
            return false;
        }

        for (int i = 0; i < 4; i++)
        {
            if (!byte.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return false;
            }
        }

        if (IPAddress.TryParse(trimmed, out IPAddress? ip4) &&
            ip4.AddressFamily == AddressFamily.InterNetwork)
        {
            normalized = ip4.ToString();
            return true;
        }

        return false;
    }

    private static bool TryParseTimestamp(string raw, out DateTime timestamp)
    {
        string trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            timestamp = default;
            return false;
        }

        if (DateTime.TryParseExact(
                trimmed,
                WallClockDateFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out timestamp))
        {
            return true;
        }

        if (DateTime.TryParseExact(
                trimmed,
                OffsetDateFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal,
                out timestamp))
        {
            return true;
        }

        if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp))
        {
            return true;
        }

        return DateTime.TryParse(trimmed, UkrainianCulture, DateTimeStyles.None, out timestamp);
    }
}
