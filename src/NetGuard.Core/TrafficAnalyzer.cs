namespace NetGuard.Core;

/// <summary>
/// Рівень ризику для IP-адреси або окремої виявленої підозрілої події.
/// </summary>
public enum RiskLevel
{
    Normal = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

/// <summary>
/// Тип виявленої мережевої аномалії.
/// </summary>
public enum AnomalyType
{
    HighConnectionCount,
    ManyDistinctPorts,
    SequentialPortScan,
    TimeWindowPortScan
}

/// <summary>
/// Методи розширення для відображення переліків ризиків і типів аномалій українською мовою.
/// </summary>
public static class NetGuardDisplayExtensions
{
    /// <summary>
    /// Повертає локалізовану назву рівня ризику українською мовою.
    /// </summary>
    public static string ToUkrainian(this RiskLevel level) => level switch
    {
        RiskLevel.Normal => "Нормальний",
        RiskLevel.Low => "Низький",
        RiskLevel.Medium => "Середній",
        RiskLevel.High => "Високий",
        _ => level.ToString()
    };

    /// <summary>
    /// Повертає локалізовану назву типу аномалії українською мовою.
    /// </summary>
    public static string ToUkrainian(this AnomalyType type) => type switch
    {
        AnomalyType.HighConnectionCount => "Надмірна кількість з'єднань",
        AnomalyType.ManyDistinctPorts => "Велика кількість різних портів",
        AnomalyType.SequentialPortScan => "Послідовне сканування портів",
        AnomalyType.TimeWindowPortScan => "Багатопортове сканування в часовому вікні",
        _ => type.ToString()
    };
}

/// <summary>
/// Зведена статистика активності та класифікація ризику для однієї IP-адреси джерела.
/// </summary>
public sealed record IpConnectionSummary(
    string SourceIp,
    int TotalConnections,
    int UniqueDestinationIps,
    int UniquePorts,
    long TotalBytes,
    RiskLevel RiskLevel,
    IReadOnlyList<string> Reasons,
    DateTime FirstSeen,
    DateTime LastSeen,
    IReadOnlyList<string> Protocols);

/// <summary>
/// Зафіксована підозріла мережева подія з доказами портів та часовими межами.
/// </summary>
public sealed record SuspiciousActivity(
    AnomalyType Type,
    string SourceIp,
    string? TargetIp,
    RiskLevel RiskLevel,
    string Details,
    IReadOnlyList<int> EvidencePorts,
    DateTime WindowStart,
    DateTime WindowEnd,
    int ConnectionCount,
    int DistinctPortCount);

/// <summary>
/// Кількісний розподіл IP-адрес джерела за рівнями ризику.
/// </summary>
public sealed record RiskSummary(
    int High,
    int Medium,
    int Low,
    int Normal)
{
    /// <summary>Загальна кількість унікальних IP-адрес джерела.</summary>
    public int TotalIps => High + Medium + Low + Normal;

    /// <summary>Кількість підозрілих IP-адрес (високий, середній або низький ризик).</summary>
    public int TotalSuspicious => High + Medium + Low;
}

/// <summary>
/// Повний результат аналізу мережевого трафіку.
/// </summary>
public sealed record AnalysisResult(
    List<IpConnectionSummary> IpSummaries,
    List<SuspiciousActivity> Findings,
    RiskSummary RiskSummary,
    int TotalConnections,
    long TotalBytes,
    int UniqueSourceIps,
    int UniqueDestinationIps,
    int UniquePorts,
    DateTime? EarliestTimestamp,
    DateTime? LatestTimestamp);

/// <summary>
/// Виконує агрегацію з'єднань за IP-адресами та виявляє 4 типи мережевих аномалій
/// із класифікацією рівня ризику.
/// </summary>
public static class TrafficAnalyzer
{
    private readonly record struct PortStep(
        int Port,
        DateTime FirstTimestamp,
        DateTime LastTimestamp,
        int HitCount);

    private sealed class WindowBurst
    {
        public DateTime MergedEnd { get; set; }
        public SuspiciousActivity PeakFinding { get; set; }

        public WindowBurst(DateTime mergedEnd, SuspiciousActivity peakFinding)
        {
            MergedEnd = mergedEnd;
            PeakFinding = peakFinding;
        }
    }

    /// <summary>
    /// Аналізує список мережевих з'єднань згідно з пороговими налаштуваннями.
    /// </summary>
    public static AnalysisResult Analyze(
        IReadOnlyList<ConnectionRecord> records,
        DetectionSettings? settings = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        settings ??= DetectionSettings.CreateDefault();
        List<string> validationErrors = settings.Validate();
        if (validationErrors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", validationErrors), nameof(settings));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (records.Count == 0)
        {
            progress?.Report(100);
            return new AnalysisResult(
                new List<IpConnectionSummary>(),
                new List<SuspiciousActivity>(),
                new RiskSummary(0, 0, 0, 0),
                0,
                0,
                0,
                0,
                0,
                null,
                null);
        }

        progress?.Report(10);

        // Групування записів за IP-адресою джерела та обчислення глобальної статистики
        var bySourceIp = new Dictionary<string, List<ConnectionRecord>>(StringComparer.OrdinalIgnoreCase);
        var globalDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var globalPorts = new HashSet<int>();
        long totalBytes = 0;
        DateTime earliest = records[0].Timestamp;
        DateTime latest = records[0].Timestamp;

        for (int i = 0; i < records.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectionRecord rec = records[i];

            if (!bySourceIp.TryGetValue(rec.SourceIp, out List<ConnectionRecord>? list))
            {
                list = new List<ConnectionRecord>();
                bySourceIp[rec.SourceIp] = list;
            }

            list.Add(rec);
            globalDestinations.Add(rec.DestinationIp);
            globalPorts.Add(rec.Port);
            totalBytes += rec.BytesTransferred;

            if (rec.Timestamp < earliest)
            {
                earliest = rec.Timestamp;
            }

            if (rec.Timestamp > latest)
            {
                latest = rec.Timestamp;
            }
        }

        progress?.Report(30);

        var findings = new List<SuspiciousActivity>();
        var ipSummaries = new List<IpConnectionSummary>(bySourceIp.Count);

        int highCount = 0;
        int mediumCount = 0;
        int lowCount = 0;
        int normalCount = 0;

        int processedIps = 0;
        int totalIps = bySourceIp.Count;

        foreach (KeyValuePair<string, List<ConnectionRecord>> entry in bySourceIp)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string sourceIp = entry.Key;
            List<ConnectionRecord> ipRecords = entry.Value;

            var ipFindings = new List<SuspiciousActivity>();
            var destIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var distinctPorts = new HashSet<int>();
            var protocols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long ipBytes = 0;
            DateTime firstSeen = ipRecords[0].Timestamp;
            DateTime lastSeen = ipRecords[0].Timestamp;

            for (int i = 0; i < ipRecords.Count; i++)
            {
                ConnectionRecord rec = ipRecords[i];
                destIps.Add(rec.DestinationIp);
                distinctPorts.Add(rec.Port);
                protocols.Add(rec.Protocol);
                ipBytes += rec.BytesTransferred;

                if (rec.Timestamp < firstSeen)
                {
                    firstSeen = rec.Timestamp;
                }

                if (rec.Timestamp > lastSeen)
                {
                    lastSeen = rec.Timestamp;
                }
            }

            int[] sortedDistinctPorts = distinctPorts.OrderBy(p => p).ToArray();
            string[] sortedProtocols = protocols.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

            // Виявлення 1: Надмірна кількість з'єднань
            if (ipRecords.Count >= settings.HighConnectionThreshold)
            {
                RiskLevel findingRisk = ClassifyCountRisk(ipRecords.Count, settings.HighConnectionThreshold);
                ipFindings.Add(new SuspiciousActivity(
                    AnomalyType.HighConnectionCount,
                    sourceIp,
                    null,
                    findingRisk,
                    $"Зафіксовано {ipRecords.Count} з'єднань (поріг: {settings.HighConnectionThreshold}).",
                    sortedDistinctPorts,
                    firstSeen,
                    lastSeen,
                    ipRecords.Count,
                    distinctPorts.Count));
            }

            // Виявлення 2: Велика кількість різних портів
            if (distinctPorts.Count >= settings.HighDistinctPortsThreshold)
            {
                RiskLevel findingRisk = ClassifyCountRisk(distinctPorts.Count, settings.HighDistinctPortsThreshold);
                ipFindings.Add(new SuspiciousActivity(
                    AnomalyType.ManyDistinctPorts,
                    sourceIp,
                    null,
                    findingRisk,
                    $"Звернення до {distinctPorts.Count} унікальних портів (поріг: {settings.HighDistinctPortsThreshold}).",
                    sortedDistinctPorts,
                    firstSeen,
                    lastSeen,
                    ipRecords.Count,
                    distinctPorts.Count));
            }

            // Виявлення 3: Послідовне сканування портів на одному цільовому вузлі
            DetectSequentialPortScans(sourceIp, ipRecords, settings, ipFindings, cancellationToken);

            // Виявлення 4 (Ускладнення): Багатопортове сканування у заданому часовому вікні
            DetectTimeWindowPortScans(sourceIp, ipRecords, settings, ipFindings, cancellationToken);

            findings.AddRange(ipFindings);

            // Класифікація підсумкового ризику для IP-адреси
            RiskLevel ipRisk = ClassifyIpRisk(ipFindings);
            switch (ipRisk)
            {
                case RiskLevel.High:
                    highCount++;
                    break;
                case RiskLevel.Medium:
                    mediumCount++;
                    break;
                case RiskLevel.Low:
                    lowCount++;
                    break;
                default:
                    normalCount++;
                    break;
            }

            var reasons = ipFindings
                .Select(f => f.Type.ToUkrainian())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            ipSummaries.Add(new IpConnectionSummary(
                sourceIp,
                ipRecords.Count,
                destIps.Count,
                distinctPorts.Count,
                ipBytes,
                ipRisk,
                reasons,
                firstSeen,
                lastSeen,
                sortedProtocols));

            processedIps++;
            int pct = 30 + (int)Math.Round(65.0 * processedIps / totalIps);
            progress?.Report(Math.Min(pct, 95));
        }

        // Детерміноване сортування результатів
        ipSummaries.Sort((a, b) =>
        {
            int cmp = b.RiskLevel.CompareTo(a.RiskLevel);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = b.TotalConnections.CompareTo(a.TotalConnections);
            if (cmp != 0)
            {
                return cmp;
            }

            return StringComparer.OrdinalIgnoreCase.Compare(a.SourceIp, b.SourceIp);
        });

        findings.Sort((a, b) =>
        {
            int cmp = b.RiskLevel.CompareTo(a.RiskLevel);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.WindowStart.CompareTo(b.WindowStart);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = StringComparer.OrdinalIgnoreCase.Compare(a.SourceIp, b.SourceIp);
            if (cmp != 0)
            {
                return cmp;
            }

            return a.Type.CompareTo(b.Type);
        });

        progress?.Report(100);

        return new AnalysisResult(
            ipSummaries,
            findings,
            new RiskSummary(highCount, mediumCount, lowCount, normalCount),
            records.Count,
            totalBytes,
            bySourceIp.Count,
            globalDestinations.Count,
            globalPorts.Count,
            earliest,
            latest);
    }

    private static RiskLevel ClassifyCountRisk(int actual, int threshold)
    {
        if (actual >= threshold * 2)
        {
            return RiskLevel.High;
        }

        int mediumCutoff = (int)Math.Ceiling(threshold * 1.5);
        return actual >= mediumCutoff ? RiskLevel.Medium : RiskLevel.Low;
    }

    private static RiskLevel ClassifyIpRisk(IReadOnlyList<SuspiciousActivity> ipFindings)
    {
        if (ipFindings.Count == 0)
        {
            return RiskLevel.Normal;
        }

        RiskLevel maxFindingRisk = RiskLevel.Low;
        var distinctTypes = new HashSet<AnomalyType>();

        for (int i = 0; i < ipFindings.Count; i++)
        {
            SuspiciousActivity finding = ipFindings[i];
            if (finding.RiskLevel > maxFindingRisk)
            {
                maxFindingRisk = finding.RiskLevel;
            }

            distinctTypes.Add(finding.Type);
        }

        if (maxFindingRisk == RiskLevel.High || distinctTypes.Count >= 3)
        {
            return RiskLevel.High;
        }

        if (maxFindingRisk == RiskLevel.Medium || distinctTypes.Count == 2)
        {
            return RiskLevel.Medium;
        }

        return RiskLevel.Low;
    }

    private static void DetectSequentialPortScans(
        string sourceIp,
        List<ConnectionRecord> ipRecords,
        DetectionSettings settings,
        List<SuspiciousActivity> ipFindings,
        CancellationToken cancellationToken)
    {
        var byDestination = new Dictionary<string, List<ConnectionRecord>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < ipRecords.Count; i++)
        {
            ConnectionRecord rec = ipRecords[i];
            if (!byDestination.TryGetValue(rec.DestinationIp, out List<ConnectionRecord>? list))
            {
                list = new List<ConnectionRecord>();
                byDestination[rec.DestinationIp] = list;
            }

            list.Add(rec);
        }

        foreach (KeyValuePair<string, List<ConnectionRecord>> destEntry in byDestination)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string destinationIp = destEntry.Key;
            List<ConnectionRecord> group = destEntry.Value;
            if (group.Count < settings.SequentialPortMinLength)
            {
                continue;
            }

            // Хронологічне сортування усуває чутливість до невпорядкованих рядків CSV
            group.Sort((a, b) =>
            {
                int cmp = a.Timestamp.CompareTo(b.Timestamp);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.Port.CompareTo(b.Port);
                return cmp != 0 ? cmp : a.LineNumber.CompareTo(b.LineNumber);
            });

            // Згортання послідовних дублікатів одного порту (повторні TCP-спроби не розривають сканування)
            var steps = new List<PortStep>();
            for (int i = 0; i < group.Count; i++)
            {
                ConnectionRecord rec = group[i];
                if (steps.Count > 0 && steps[^1].Port == rec.Port)
                {
                    PortStep last = steps[^1];
                    steps[^1] = last with
                    {
                        LastTimestamp = rec.Timestamp,
                        HitCount = last.HitCount + 1
                    };
                }
                else
                {
                    steps.Add(new PortStep(rec.Port, rec.Timestamp, rec.Timestamp, 1));
                }
            }

            if (steps.Count < settings.SequentialPortMinLength)
            {
                continue;
            }

            int runStartIndex = 0;
            int direction = 0; // +1 зростаюча послідовність, -1 спадна послідовність

            for (int i = 1; i < steps.Count; i++)
            {
                int diff = steps[i].Port - steps[i - 1].Port;

                if (diff == 1 || diff == -1)
                {
                    if (direction == 0)
                    {
                        direction = diff;
                        continue;
                    }

                    if (diff == direction)
                    {
                        continue;
                    }

                    // Напрямок змінився з +1 на -1 або навпаки: завершуємо попередню серію
                    EmitSequentialRunIfQualifies(
                        sourceIp,
                        destinationIp,
                        steps,
                        runStartIndex,
                        i - 1,
                        settings,
                        ipFindings);

                    runStartIndex = i - 1;
                    direction = diff;
                }
                else
                {
                    EmitSequentialRunIfQualifies(
                        sourceIp,
                        destinationIp,
                        steps,
                        runStartIndex,
                        i - 1,
                        settings,
                        ipFindings);

                    runStartIndex = i;
                    direction = 0;
                }
            }

            EmitSequentialRunIfQualifies(
                sourceIp,
                destinationIp,
                steps,
                runStartIndex,
                steps.Count - 1,
                settings,
                ipFindings);
        }
    }

    private static void EmitSequentialRunIfQualifies(
        string sourceIp,
        string destinationIp,
        List<PortStep> steps,
        int startIndex,
        int endIndex,
        DetectionSettings settings,
        List<SuspiciousActivity> ipFindings)
    {
        int runLength = endIndex - startIndex + 1;
        if (runLength < settings.SequentialPortMinLength)
        {
            return;
        }

        var ports = new int[runLength];
        int totalHits = 0;
        for (int i = 0; i < runLength; i++)
        {
            PortStep step = steps[startIndex + i];
            ports[i] = step.Port;
            totalHits += step.HitCount;
        }

        RiskLevel risk = runLength >= settings.SequentialPortMinLength * 2
            ? RiskLevel.High
            : RiskLevel.Medium;

        string directionText = ports[1] > ports[0] ? "зростаючих" : "спадних";
        ipFindings.Add(new SuspiciousActivity(
            AnomalyType.SequentialPortScan,
            sourceIp,
            destinationIp,
            risk,
            $"Послідовне сканування {runLength} {directionText} портів ({ports[0]}..{ports[^1]}) вузла {destinationIp}.",
            ports,
            steps[startIndex].FirstTimestamp,
            steps[endIndex].LastTimestamp,
            totalHits,
            runLength));
    }

    private static void DetectTimeWindowPortScans(
        string sourceIp,
        List<ConnectionRecord> ipRecords,
        DetectionSettings settings,
        List<SuspiciousActivity> ipFindings,
        CancellationToken cancellationToken)
    {
        if (ipRecords.Count < settings.TimeWindowPortThreshold)
        {
            return;
        }

        // Копія для сортування в хронологічному порядку без мутації вхідних масивів
        var sorted = new List<ConnectionRecord>(ipRecords);
        sorted.Sort((a, b) =>
        {
            int cmp = a.Timestamp.CompareTo(b.Timestamp);
            return cmp != 0 ? cmp : a.LineNumber.CompareTo(b.LineNumber);
        });

        TimeSpan maxWindow = TimeSpan.FromSeconds(settings.TimeWindowSeconds);
        var portCounts = new Dictionary<int, int>();
        var bursts = new List<WindowBurst>();
        int left = 0;

        for (int right = 0; right < sorted.Count; right++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int rightPort = sorted[right].Port;
            portCounts[rightPort] = portCounts.TryGetValue(rightPort, out int c) ? c + 1 : 1;

            while (sorted[right].Timestamp - sorted[left].Timestamp > maxWindow)
            {
                int leftPort = sorted[left].Port;
                int updatedCount = portCounts[leftPort] - 1;
                if (updatedCount <= 0)
                {
                    portCounts.Remove(leftPort);
                }
                else
                {
                    portCounts[leftPort] = updatedCount;
                }

                left++;
            }

            if (portCounts.Count < settings.TimeWindowPortThreshold)
            {
                continue;
            }

            DateTime winStart = sorted[left].Timestamp;
            DateTime winEnd = sorted[right].Timestamp;
            int distinctCount = portCounts.Count;
            int connCount = right - left + 1;
            int[] evidencePorts = portCounts.Keys.OrderBy(p => p).ToArray();

            int highCutoff = (int)Math.Ceiling(settings.TimeWindowPortThreshold * 1.5);
            RiskLevel risk = distinctCount >= highCutoff ? RiskLevel.High : RiskLevel.Medium;

            var candidate = new SuspiciousActivity(
                AnomalyType.TimeWindowPortScan,
                sourceIp,
                null,
                risk,
                $"Звернення до {distinctCount} різних портів за {(winEnd - winStart).TotalSeconds:F0} с (вікно ≤ {settings.TimeWindowSeconds} с, поріг: {settings.TimeWindowPortThreshold}).",
                evidencePorts,
                winStart,
                winEnd,
                connCount,
                distinctCount);

            if (bursts.Count > 0 && candidate.WindowStart <= bursts[^1].MergedEnd)
            {
                // Об'єднання перетинних вікон одного епізоду сканування зі збереженням пікового вікна
                WindowBurst active = bursts[^1];
                if (candidate.WindowEnd > active.MergedEnd)
                {
                    active.MergedEnd = candidate.WindowEnd;
                }

                if (IsBetterWindowCandidate(candidate, active.PeakFinding))
                {
                    active.PeakFinding = candidate;
                }
            }
            else
            {
                bursts.Add(new WindowBurst(candidate.WindowEnd, candidate));
            }
        }

        for (int i = 0; i < bursts.Count; i++)
        {
            ipFindings.Add(bursts[i].PeakFinding);
        }
    }

    private static bool IsBetterWindowCandidate(SuspiciousActivity candidate, SuspiciousActivity currentBest)
    {
        if (candidate.DistinctPortCount != currentBest.DistinctPortCount)
        {
            return candidate.DistinctPortCount > currentBest.DistinctPortCount;
        }

        TimeSpan candidateDuration = candidate.WindowEnd - candidate.WindowStart;
        TimeSpan bestDuration = currentBest.WindowEnd - currentBest.WindowStart;
        if (candidateDuration != bestDuration)
        {
            return candidateDuration < bestDuration;
        }

        return candidate.WindowStart < currentBest.WindowStart;
    }
}
