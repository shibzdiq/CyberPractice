using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Інтеграційні модульні тести на чотирьох вбудованих синтетичних наборах CSV-даних.
/// </summary>
public class BundledDatasetsTests
{
    private static string GetDataFilePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "NetGuard.App", "Data", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Не знайдено вбудований набір даних '{fileName}'.");
    }

    [Fact]
    public async Task NormalTrafficDataset_HasZeroErrorsAndZeroFindings()
    {
        CsvParseResult parsed = await CsvLogParser.ParseFileAsync(GetDataFilePath("normal_traffic.csv"));
        AnalysisResult analysis = TrafficAnalyzer.Analyze(parsed.Records);

        Assert.True(parsed.HeaderSkipped);
        Assert.Equal(25, parsed.ValidCount);
        Assert.Equal(0, parsed.ErrorCount);
        Assert.Equal(5, analysis.UniqueSourceIps);
        Assert.Equal(54_416L, analysis.TotalBytes);
        Assert.Empty(analysis.Findings);
        Assert.Equal(new RiskSummary(0, 0, 0, 5), analysis.RiskSummary);
    }

    [Fact]
    public async Task SuspiciousScansDataset_TriggersAllFourDetectionsAndAllRiskLevels()
    {
        CsvParseResult parsed = await CsvLogParser.ParseFileAsync(GetDataFilePath("suspicious_scans.csv"));
        AnalysisResult analysis = TrafficAnalyzer.Analyze(parsed.Records);

        Assert.Equal(128, parsed.ValidCount);
        Assert.Equal(0, parsed.ErrorCount);
        Assert.Equal(5, analysis.UniqueSourceIps);
        Assert.Equal(7, analysis.Findings.Count);
        Assert.Equal(new RiskSummary(1, 2, 1, 1), analysis.RiskSummary);

        Assert.Equal(RiskLevel.High, analysis.IpSummaries.Single(s => s.SourceIp == "185.220.101.5").RiskLevel);
        Assert.Equal(RiskLevel.Medium, analysis.IpSummaries.Single(s => s.SourceIp == "203.0.113.44").RiskLevel);
        Assert.Equal(RiskLevel.Medium, analysis.IpSummaries.Single(s => s.SourceIp == "198.51.100.77").RiskLevel);
        Assert.Equal(RiskLevel.Low, analysis.IpSummaries.Single(s => s.SourceIp == "172.16.5.99").RiskLevel);
        Assert.Equal(RiskLevel.Normal, analysis.IpSummaries.Single(s => s.SourceIp == "10.0.5.12").RiskLevel);
    }

    [Fact]
    public async Task BoundaryCasesDataset_HandlesIpv6UnsortedAndExactWindowBoundaries()
    {
        CsvParseResult parsed = await CsvLogParser.ParseFileAsync(GetDataFilePath("boundary_cases.csv"));
        AnalysisResult analysis = TrafficAnalyzer.Analyze(parsed.Records);

        Assert.Equal(80, parsed.ValidCount);
        Assert.Equal(0, parsed.ErrorCount);
        Assert.Equal(4, analysis.UniqueSourceIps);
        Assert.Equal(3, analysis.Findings.Count);
        Assert.Equal(new RiskSummary(0, 2, 1, 1), analysis.RiskSummary);

        Assert.Equal(RiskLevel.Normal, analysis.IpSummaries.Single(s => s.SourceIp == "192.0.2.10").RiskLevel);
        Assert.Equal(RiskLevel.Medium, analysis.IpSummaries.Single(s => s.SourceIp == "192.0.2.20").RiskLevel);
        Assert.Equal(RiskLevel.Medium, analysis.IpSummaries.Single(s => s.SourceIp == "192.0.2.30").RiskLevel);
        Assert.Equal(RiskLevel.Low, analysis.IpSummaries.Single(s => s.SourceIp == "2001:db8::1").RiskLevel);
    }

    [Fact]
    public async Task MalformedLogsDataset_SafelyRejectsAllMalformedRowsAndRecoversValidOnes()
    {
        CsvParseResult parsed = await CsvLogParser.ParseFileAsync(GetDataFilePath("malformed_logs.csv"));
        AnalysisResult analysis = TrafficAnalyzer.Analyze(parsed.Records);

        Assert.True(parsed.HeaderSkipped);
        Assert.Equal(1, parsed.BlankLinesSkipped);
        Assert.Equal(3, parsed.ValidCount);
        Assert.Equal(11, parsed.ErrorCount);
        Assert.Equal(14, parsed.TotalRowsProcessed);
        Assert.Equal(2_688L, analysis.TotalBytes);
        Assert.Equal(3, analysis.UniqueSourceIps);
        Assert.Empty(analysis.Findings);
        Assert.Equal(new RiskSummary(0, 0, 0, 3), analysis.RiskSummary);
    }
}
