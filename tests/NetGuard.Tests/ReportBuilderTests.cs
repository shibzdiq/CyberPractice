using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Модульні тести генератора звітів та CSV-експорту ReportBuilder.
/// </summary>
public class ReportBuilderTests
{
    [Fact]
    public void BuildTextAndMarkdownReport_NoFindings_ProducesUkrainianSummary()
    {
        CsvParseResult parseResult = CsvLogParser.ParseText(
            "SourceIp,DestinationIp,Port,Protocol,Timestamp,BytesTransferred\n" +
            "192.168.1.1,10.0.0.1,443,TCP,2026-10-15 10:00:00,512\n" +
            "bad-ip,10.0.0.1,443,TCP,2026-10-15 10:01:00,512");

        DetectionSettings settings = DetectionSettings.CreateDefault();
        AnalysisResult analysis = TrafficAnalyzer.Analyze(parseResult.Records, settings);

        string text = ReportBuilder.BuildTextReport(analysis, parseResult, settings, "test.csv");
        string md = ReportBuilder.BuildMarkdownReport(analysis, parseResult, settings, "test.csv");

        Assert.Contains("ЗВІТ ПРО ПОТЕНЦІЙНО ПІДОЗРІЛІ МЕРЕЖЕВІ З'ЄДНАННЯ", text);
        Assert.Contains("Підозрілої активності за заданими порогами не виявлено.", text);
        Assert.Contains("Діагностика некоректних рядків CSV", text);
        Assert.Contains("test.csv", text);

        Assert.Contains("# Звіт про потенційно підозрілі мережеві з'єднання", md);
        Assert.Contains("Підозрілої активності за заданими порогами не виявлено.", md);
    }

    [Fact]
    public void BuildCsvExports_WithFindings_ProducesValidRfc4180Csv()
    {
        var baseTime = new DateTime(2026, 10, 15, 10, 0, 0);
        var records = Enumerable.Range(0, 6)
            .Select(i => new ConnectionRecord(
                i + 1,
                "185.220.101.5",
                "10.0.1.10",
                8080 + i,
                "TCP",
                baseTime.AddSeconds(i * 15),
                128))
            .ToList();

        AnalysisResult analysis = TrafficAnalyzer.Analyze(records);

        string findingsCsv = ReportBuilder.BuildFindingsCsv(analysis);
        string ipCsv = ReportBuilder.BuildIpSummariesCsv(analysis);

        string[] findingsLines = findingsCsv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, findingsLines.Length);
        Assert.StartsWith("SourceIp,TargetIp,AnomalyType,RiskLevel,", findingsLines[0]);
        Assert.Contains("185.220.101.5", findingsLines[1]);
        Assert.Contains("8080;8081;8082;8083;8084;8085", findingsLines[1]);

        string[] ipLines = ipCsv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, ipLines.Length);
        Assert.StartsWith("SourceIp,TotalConnections,UniqueDestinationIps,", ipLines[0]);
        Assert.Contains("185.220.101.5,6,1,6,768,", ipLines[1]);
    }
}
