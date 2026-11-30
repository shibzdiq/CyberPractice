namespace NetGuard.Core;

/// <summary>
/// Представляє один коректний запис про мережеве з'єднання з CSV-журналу.
/// </summary>
/// <param name="LineNumber">Номер рядка у вихідному CSV-файлі (починаючи з 1).</param>
/// <param name="SourceIp">Нормалізована IP-адреса джерела.</param>
/// <param name="DestinationIp">Нормалізована IP-адреса призначення.</param>
/// <param name="Port">Номер порту призначення (0..65535).</param>
/// <param name="Protocol">Назва мережевого протоколу у верхньому регістрі (наприклад, TCP, UDP).</param>
/// <param name="Timestamp">Дата та час фіксації з'єднання.</param>
/// <param name="BytesTransferred">Кількість переданих байтів (невід'ємне ціле число).</param>
public sealed record ConnectionRecord(
    int LineNumber,
    string SourceIp,
    string DestinationIp,
    int Port,
    string Protocol,
    DateTime Timestamp,
    long BytesTransferred);

/// <summary>
/// Описує помилку розбору або валідації окремого рядка CSV-журналу.
/// </summary>
/// <param name="LineNumber">Номер рядка у вихідному файлі (починаючи з 1).</param>
/// <param name="RawLine">Вихідний текст рядка, який не пройшов перевірку.</param>
/// <param name="ErrorMessage">Повідомлення українською мовою з поясненням причини відхилення.</param>
public sealed record CsvRowError(
    int LineNumber,
    string RawLine,
    string ErrorMessage);

/// <summary>
/// Результат розбору CSV-журналу мережевих з'єднань з переліком валідних записів та діагностикою помилок.
/// </summary>
public sealed class CsvParseResult
{
    /// <summary>
    /// Ініціалізує результат розбору CSV-журналу.
    /// </summary>
    public CsvParseResult(
        List<ConnectionRecord> records,
        List<CsvRowError> errors,
        int totalRowsProcessed,
        bool headerSkipped = false,
        int blankLinesSkipped = 0)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(errors);

        Records = records;
        Errors = errors;
        TotalRowsProcessed = totalRowsProcessed;
        HeaderSkipped = headerSkipped;
        BlankLinesSkipped = blankLinesSkipped;
    }

    /// <summary>Список успішно розпізнаних і перевірених мережевих записів.</summary>
    public List<ConnectionRecord> Records { get; }

    /// <summary>Список некоректних рядків із детальним описом помилок.</summary>
    public List<CsvRowError> Errors { get; }

    /// <summary>Кількість оброблених рядків даних (без урахування заголовка та порожніх рядків).</summary>
    public int TotalRowsProcessed { get; }

    /// <summary>Чи було автоматично розпізнано та пропущено рядок заголовка.</summary>
    public bool HeaderSkipped { get; }

    /// <summary>Кількість пропущених порожніх рядків.</summary>
    public int BlankLinesSkipped { get; }

    /// <summary>Кількість коректних записів.</summary>
    public int ValidCount => Records.Count;

    /// <summary>Кількість рядків із помилками.</summary>
    public int ErrorCount => Errors.Count;

    /// <summary>Ознака наявності хоча б однієї помилки розбору.</summary>
    public bool HasErrors => Errors.Count > 0;
}
