namespace NetGuard.Core;

/// <summary>
/// Налаштування порогових значень для виявлення підозрілої мережевої активності.
/// </summary>
public sealed class DetectionSettings
{
    /// <summary>Поріг кількості з'єднань з однієї IP-адреси.</summary>
    public int HighConnectionThreshold { get; set; } = 50;

    /// <summary>Поріг кількості унікальних портів, до яких звертається одна IP-адреса.</summary>
    public int HighDistinctPortsThreshold { get; set; } = 15;

    /// <summary>Мінімальна довжина послідовного сканування портів одного вузла призначення.</summary>
    public int SequentialPortMinLength { get; set; } = 5;

    /// <summary>Тривалість ковзного часового вікна для багатопортового сканування (у секундах).</summary>
    public int TimeWindowSeconds { get; set; } = 60;

    /// <summary>Поріг кількості унікальних портів у межах заданого часового вікна.</summary>
    public int TimeWindowPortThreshold { get; set; } = 10;

    /// <summary>
    /// Створює екземпляр налаштувань зі стандартними пороговими значеннями.
    /// </summary>
    public static DetectionSettings CreateDefault() => new();

    /// <summary>
    /// Перевіряє коректність усіх порогових значень і повертає перелік помилок українською мовою.
    /// </summary>
    public List<string> Validate()
    {
        var errors = new List<string>();

        if (HighConnectionThreshold <= 0)
        {
            errors.Add("Поріг високої кількості з'єднань має бути більшим за 0.");
        }

        if (HighDistinctPortsThreshold <= 0)
        {
            errors.Add("Поріг кількості різних портів має бути більшим за 0.");
        }

        if (SequentialPortMinLength < 2)
        {
            errors.Add("Мінімальна довжина послідовного сканування портів має становити щонайменше 2.");
        }

        if (TimeWindowSeconds <= 0)
        {
            errors.Add("Тривалість часового вікна (у секундах) має бути більшою за 0.");
        }

        if (TimeWindowPortThreshold <= 0)
        {
            errors.Add("Поріг портів у часовому вікні має бути більшим за 0.");
        }

        return errors;
    }

    /// <summary>Ознака того, що всі параметри налаштування є коректними.</summary>
    public bool IsValid => Validate().Count == 0;
}
