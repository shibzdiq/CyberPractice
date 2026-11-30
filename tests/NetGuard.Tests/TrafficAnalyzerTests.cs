using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Модульні тести аналізатора мережевого трафіку TrafficAnalyzer
/// для нормальних, граничних і аномальних сценаріїв.
/// </summary>
public class TrafficAnalyzerTests
{
    private static readonly DateTime BaseTime = new(2026, 10, 15, 12, 0, 0);

    private static ConnectionRecord MakeRecord(
        int line,
        string src,
        string dst,
        int port,
        int offsetSeconds,
        long bytes = 100,
        string protocol = "TCP") =>
        new(line, src, dst, port, protocol, BaseTime.AddSeconds(offsetSeconds), bytes);

    [Fact]
    public void Analyze_EmptyRecords_ReturnsEmptyResult()
    {
        var result = TrafficAnalyzer.Analyze(Array.Empty<ConnectionRecord>());

        Assert.Empty(result.IpSummaries);
        Assert.Empty(result.Findings);
        Assert.Equal(0, result.TotalConnections);
        Assert.Equal(0L, result.TotalBytes);
        Assert.Equal(0, result.RiskSummary.TotalIps);
        Assert.Null(result.EarliestTimestamp);
        Assert.Null(result.LatestTimestamp);
    }

    [Fact]
    public void Analyze_InvalidSettingsOrCancelled_ThrowsExpectedExceptions()
    {
        var invalidSettings = new DetectionSettings { HighConnectionThreshold = 0 };
        Assert.Throws<ArgumentException>(() =>
            TrafficAnalyzer.Analyze(Array.Empty<ConnectionRecord>(), invalidSettings));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var records = new[] { MakeRecord(1, "192.168.1.1", "10.0.0.1", 443, 0) };
        Assert.Throws<OperationCanceledException>(() =>
            TrafficAnalyzer.Analyze(records, DetectionSettings.CreateDefault(), null, cts.Token));
    }

    [Fact]
    public void Analyze_PerIpCountsAndByteSums_MatchHandComputedReference()
    {
        var records = new[]
        {
            MakeRecord(1, "192.168.1.10", "10.0.0.1", 443, 0, 1200, "TCP"),
            MakeRecord(2, "192.168.1.10", "10.0.0.2", 80, 10, 800, "TCP"),
            MakeRecord(3, "192.168.1.10", "10.0.0.2", 53, 25, 250, "UDP"),
            MakeRecord(4, "192.168.1.20", "10.0.0.1", 443, 5, 5000, "TCP")
        };

        AnalysisResult result = TrafficAnalyzer.Analyze(records);

        Assert.Equal(4, result.TotalConnections);
        Assert.Equal(7250L, result.TotalBytes);
        Assert.Equal(2, result.UniqueSourceIps);
        Assert.Equal(2, result.UniqueDestinationIps);
        Assert.Equal(3, result.UniquePorts);
        Assert.Equal(BaseTime, result.EarliestTimestamp);
        Assert.Equal(BaseTime.AddSeconds(25), result.LatestTimestamp);

        IpConnectionSummary ip10 = result.IpSummaries.Single(s => s.SourceIp == "192.168.1.10");
        Assert.Equal(3, ip10.TotalConnections);
        Assert.Equal(2, ip10.UniqueDestinationIps);
        Assert.Equal(3, ip10.UniquePorts);
        Assert.Equal(2250L, ip10.TotalBytes);
        Assert.Equal(RiskLevel.Normal, ip10.RiskLevel);
        Assert.Equal(new[] { "TCP", "UDP" }, ip10.Protocols);
    }

    [Theory]
    [InlineData(49, false, RiskLevel.Normal)]
    [InlineData(50, true, RiskLevel.Low)]
    [InlineData(75, true, RiskLevel.Medium)]
    [InlineData(100, true, RiskLevel.High)]
    public void Analyze_HighConnectionThreshold_RespectsExactBoundaries(
        int count,
        bool shouldTrigger,
        RiskLevel expectedRisk)
    {
        var records = Enumerable.Range(0, count)
            .Select(i => MakeRecord(i + 1, "10.10.10.1", "10.0.0.1", 443, i * 5))
            .ToList();

        AnalysisResult result = TrafficAnalyzer.Analyze(records);

        if (!shouldTrigger)
        {
            Assert.Empty(result.Findings);
            Assert.Equal(RiskLevel.Normal, result.IpSummaries.Single().RiskLevel);
        }
        else
        {
            SuspiciousActivity finding = Assert.Single(result.Findings);
            Assert.Equal(AnomalyType.HighConnectionCount, finding.Type);
            Assert.Equal(expectedRisk, finding.RiskLevel);
            Assert.Equal(expectedRisk, result.IpSummaries.Single().RiskLevel);
        }
    }

    [Theory]
    [InlineData(14, false, RiskLevel.Normal)]
    [InlineData(15, true, RiskLevel.Low)]
    [InlineData(23, true, RiskLevel.Medium)]
    [InlineData(30, true, RiskLevel.High)]
    public void Analyze_ManyDistinctPorts_RespectsExactBoundaries(
        int distinctPorts,
        bool shouldTrigger,
        RiskLevel expectedRisk)
    {
        // Використовуємо парні порти (крок 2) та інтервал 20с, щоб не спрацьовували D3 і D4
        var records = Enumerable.Range(0, distinctPorts)
            .Select(i => MakeRecord(i + 1, "10.10.10.2", "10.0.0.1", 1000 + i * 2, i * 20))
            .ToList();

        AnalysisResult result = TrafficAnalyzer.Analyze(records);

        if (!shouldTrigger)
        {
            Assert.Empty(result.Findings);
        }
        else
        {
            SuspiciousActivity finding = Assert.Single(result.Findings);
            Assert.Equal(AnomalyType.ManyDistinctPorts, finding.Type);
            Assert.Equal(expectedRisk, finding.RiskLevel);
        }
    }

    [Fact]
    public void Analyze_SequentialPortScan_HandlesUnsortedDuplicatesDescendingAndTargets()
    {
        // 1) Несортовані мітки часу + повтор порту 21 -> послідовність 20..24 (довжина 5 -> Medium)
        var unsortedWithDuplicates = new[]
        {
            MakeRecord(1, "198.51.100.1", "10.0.0.5", 24, 50),
            MakeRecord(2, "198.51.100.1", "10.0.0.5", 21, 10),
            MakeRecord(3, "198.51.100.1", "10.0.0.5", 20, 0),
            MakeRecord(4, "198.51.100.1", "10.0.0.5", 21, 15),
            MakeRecord(5, "198.51.100.1", "10.0.0.5", 23, 40),
            MakeRecord(6, "198.51.100.1", "10.0.0.5", 22, 20)
        };

        AnalysisResult res1 = TrafficAnalyzer.Analyze(unsortedWithDuplicates);
        SuspiciousActivity seq1 = Assert.Single(res1.Findings);
        Assert.Equal(AnomalyType.SequentialPortScan, seq1.Type);
        Assert.Equal(RiskLevel.Medium, seq1.RiskLevel);
        Assert.Equal("10.0.0.5", seq1.TargetIp);
        Assert.Equal(new[] { 20, 21, 22, 23, 24 }, seq1.EvidencePorts);
        Assert.Equal(6, seq1.ConnectionCount);

        // 2) Спадне сканування довжиною 10 (50..41) з кроком 20с -> High
        var descending10 = Enumerable.Range(0, 10)
            .Select(i => MakeRecord(i + 1, "198.51.100.2", "10.0.0.9", 50 - i, i * 20))
            .ToList();

        AnalysisResult res2 = TrafficAnalyzer.Analyze(descending10);
        SuspiciousActivity seq2 = Assert.Single(res2.Findings);
        Assert.Equal(AnomalyType.SequentialPortScan, seq2.Type);
        Assert.Equal(RiskLevel.High, seq2.RiskLevel);
        Assert.Equal(10, seq2.DistinctPortCount);

        // 3) Порти 20..22 на вузол А та 23..24 на вузол Б не об'єднуються в одне сканування
        var splitTargets = new[]
        {
            MakeRecord(1, "198.51.100.3", "10.0.0.1", 20, 0),
            MakeRecord(2, "198.51.100.3", "10.0.0.1", 21, 20),
            MakeRecord(3, "198.51.100.3", "10.0.0.1", 22, 40),
            MakeRecord(4, "198.51.100.3", "10.0.0.2", 23, 60),
            MakeRecord(5, "198.51.100.3", "10.0.0.2", 24, 80)
        };

        AnalysisResult res3 = TrafficAnalyzer.Analyze(splitTargets);
        Assert.Empty(res3.Findings);
    }

    [Fact]
    public void Analyze_TimeWindowPortScan_VerifiesExactWindowAndCoalescing()
    {
        int[] nonSeqPorts = [21, 53, 80, 110, 143, 443, 445, 993, 3306, 5432, 6379, 8080, 8443, 9000, 9200];

        // 1) 10 портів рівно за 60 секунд -> спрацьовує (Medium)
        var exact60 = Enumerable.Range(0, 10)
            .Select(i => MakeRecord(i + 1, "203.0.113.10", "10.0.0.1", nonSeqPorts[i], i == 9 ? 60 : i * 6))
            .ToList();
        AnalysisResult resExact = TrafficAnalyzer.Analyze(exact60);
        SuspiciousActivity winExact = Assert.Single(resExact.Findings);
        Assert.Equal(AnomalyType.TimeWindowPortScan, winExact.Type);
        Assert.Equal(RiskLevel.Medium, winExact.RiskLevel);
        Assert.Equal(10, winExact.DistinctPortCount);

        // 2) 10 портів за 61 секунду (при порозі 60с, де 9 інших портів у вікні < 10) -> не спрацьовує
        var over61 = Enumerable.Range(0, 10)
            .Select(i => MakeRecord(i + 1, "203.0.113.11", "10.0.0.1", nonSeqPorts[i], i * 7)) // 0..63с: макс 9 портів у 60с
            .ToList();
        AnalysisResult resOver = TrafficAnalyzer.Analyze(over61);
        Assert.Empty(resOver.Findings);

        // 3) 10 звернень до лише 9 унікальних портів за 20с -> не спрацьовує
        var duplicatePortsInWindow = new List<ConnectionRecord>();
        for (int i = 0; i < 9; i++)
        {
            duplicatePortsInWindow.Add(MakeRecord(i + 1, "203.0.113.12", "10.0.0.1", nonSeqPorts[i], i * 2));
        }
        duplicatePortsInWindow.Add(MakeRecord(10, "203.0.113.12", "10.0.0.1", nonSeqPorts[0], 18));
        AnalysisResult resDup = TrafficAnalyzer.Analyze(duplicatePortsInWindow);
        Assert.Empty(resDup.Findings);

        // 4) Два розділені сплески в межах налаштованих порогів породжують 2 окремі події
        var settings = new DetectionSettings
        {
            HighConnectionThreshold = 100,
            HighDistinctPortsThreshold = 50,
            SequentialPortMinLength = 5,
            TimeWindowSeconds = 60,
            TimeWindowPortThreshold = 10
        };
        var twoBursts = new List<ConnectionRecord>();
        for (int i = 0; i < 12; i++)
        {
            twoBursts.Add(MakeRecord(i + 1, "203.0.113.13", "10.0.0.1", nonSeqPorts[i], i * 3));
        }
        for (int i = 0; i < 10; i++)
        {
            twoBursts.Add(MakeRecord(20 + i, "203.0.113.13", "10.0.0.1", nonSeqPorts[i], 200 + i * 3));
        }
        AnalysisResult resBursts = TrafficAnalyzer.Analyze(twoBursts, settings);
        Assert.Equal(2, resBursts.Findings.Count);
        Assert.All(resBursts.Findings, f => Assert.Equal(AnomalyType.TimeWindowPortScan, f.Type));
    }

    [Fact]
    public void Analyze_RiskEscalation_CombinesMultipleLowOrThreeAnomalies()
    {
        // Налаштовуємо пороги так, щоб IP1 дав 2 Low (D1 + D2 -> IP Medium), а IP2 дав 3 типи (D1 + D2 + D3 -> IP High)
        var settings = new DetectionSettings
        {
            HighConnectionThreshold = 10,
            HighDistinctPortsThreshold = 6,
            SequentialPortMinLength = 5,
            TimeWindowSeconds = 5,
            TimeWindowPortThreshold = 10
        };

        var records = new List<ConnectionRecord>();
        int[] safePorts = [21, 53, 80, 110, 143, 443];

        // IP1: 10 з'єднань, 6 портів (крок 20с -> без D4, без послідовності) -> D1 Low + D2 Low => Medium
        for (int i = 0; i < 10; i++)
        {
            records.Add(MakeRecord(i + 1, "192.0.2.50", "10.0.0.1", safePorts[i % safePorts.Length], i * 20));
        }

        // IP2: 10 з'єднань, 6 портів, включаючи 20..24 з кроком 20с -> D1 Low + D2 Low + D3 Medium (3 різні типи) => High
        int[] ip2Ports = [20, 21, 22, 23, 24, 443, 443, 443, 443, 443];
        for (int i = 0; i < ip2Ports.Length; i++)
        {
            records.Add(MakeRecord(100 + i, "192.0.2.51", "10.0.0.1", ip2Ports[i], i * 20));
        }

        AnalysisResult result = TrafficAnalyzer.Analyze(records, settings);

        IpConnectionSummary ip1 = result.IpSummaries.Single(s => s.SourceIp == "192.0.2.50");
        IpConnectionSummary ip2 = result.IpSummaries.Single(s => s.SourceIp == "192.0.2.51");

        Assert.Equal(RiskLevel.Medium, ip1.RiskLevel);
        Assert.Equal(RiskLevel.High, ip2.RiskLevel);
    }
}
