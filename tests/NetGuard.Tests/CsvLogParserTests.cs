using System.Text;
using NetGuard.Core;

namespace NetGuard.Tests;

/// <summary>
/// Модульні тести парсера CSV-журналів мережевих з'єднань CsvLogParser.
/// </summary>
public class CsvLogParserTests
{
    [Fact]
    public void ParseText_ValidRowsWithEnglishHeaderAndBom_ParsesCorrectly()
    {
        string csv = "\uFEFFSourceIp,DestinationIp,Port,Protocol,Timestamp,BytesTransferred\n" +
                     "192.168.1.10,10.0.0.1,443,tcp,2026-10-15 12:00:00,1024\n" +
                     "\n" +
                     "\"2001:db8::1\", \"2001:db8::2\", 0, udp, 15.10.2026 12:01:00, 0\n" +
                     "10.0.0.2,10.0.0.3,65535,ICMP,2026-10-15T12:02:00Z,9223372036854775807\n";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.True(result.HeaderSkipped);
        Assert.Equal(1, result.BlankLinesSkipped);
        Assert.Equal(3, result.TotalRowsProcessed);
        Assert.Equal(3, result.ValidCount);
        Assert.Equal(0, result.ErrorCount);
        Assert.False(result.HasErrors);

        Assert.Equal(2, result.Records[0].LineNumber);
        Assert.Equal("192.168.1.10", result.Records[0].SourceIp);
        Assert.Equal("TCP", result.Records[0].Protocol);
        Assert.Equal(1024L, result.Records[0].BytesTransferred);

        Assert.Equal(4, result.Records[1].LineNumber);
        Assert.Equal("2001:db8::1", result.Records[1].SourceIp);
        Assert.Equal(0, result.Records[1].Port);
        Assert.Equal(0L, result.Records[1].BytesTransferred);

        Assert.Equal(5, result.Records[2].LineNumber);
        Assert.Equal(65535, result.Records[2].Port);
        Assert.Equal(long.MaxValue, result.Records[2].BytesTransferred);
        Assert.Equal(new DateTime(2026, 10, 15, 12, 2, 0, DateTimeKind.Utc), result.Records[2].Timestamp);
    }

    [Fact]
    public void ParseText_UkrainianHeaderWithoutBom_SkipsHeader()
    {
        string csv = "IP джерела,IP призначення,Порт,Протокол,Дата,Байти\n" +
                     "192.168.0.1,192.168.0.2,80,tcp,2026-10-15 08:30:00,512";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.True(result.HeaderSkipped);
        Assert.Equal(1, result.ValidCount);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(2, result.Records[0].LineNumber);
    }

    [Fact]
    public void ParseText_WithoutHeader_ParsesFirstLineAsData()
    {
        string csv = "192.168.0.1,192.168.0.2,80,tcp,2026-10-15 08:30:00,512";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.False(result.HeaderSkipped);
        Assert.Equal(1, result.ValidCount);
        Assert.Equal(1, result.Records[0].LineNumber);
    }

    [Theory]
    [InlineData("999.168.1.1")]
    [InlineData("12345")]
    [InlineData("10.1")]
    [InlineData("-1.0.0.1")]
    [InlineData("abc")]
    [InlineData("")]
    public void ParseText_InvalidSourceIp_RecordsRowError(string badIp)
    {
        string csv = $"{badIp},10.0.0.1,80,TCP,2026-10-15 10:00:00,100";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.Equal(0, result.ValidCount);
        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(1, result.Errors[0].LineNumber);
        Assert.Contains("IP-адреса джерела", result.Errors[0].ErrorMessage);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("http")]
    [InlineData("")]
    public void ParseText_InvalidPort_RecordsRowError(string badPort)
    {
        string csv = $"192.168.1.1,10.0.0.1,{badPort},TCP,2026-10-15 10:00:00,100";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.Equal(0, result.ValidCount);
        Assert.Equal(1, result.ErrorCount);
        Assert.Contains("порту", result.Errors[0].ErrorMessage);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("12.5")]
    [InlineData("abc")]
    [InlineData("")]
    public void ParseText_InvalidBytes_RecordsRowError(string badBytes)
    {
        string csv = $"192.168.1.1,10.0.0.1,80,TCP,2026-10-15 10:00:00,{badBytes}";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.Equal(0, result.ValidCount);
        Assert.Equal(1, result.ErrorCount);
        Assert.Contains("байтів", result.Errors[0].ErrorMessage);
    }

    [Fact]
    public void ParseText_StructuralAndFieldErrors_ReportsLineNumbersAndRecoversValidRows()
    {
        string csv =
            "192.168.1.1,10.0.0.1,80,TCP,2026-10-15 10:00:00,100\n" +
            "192.168.1.2,10.0.0.1\n" +
            "192.168.1.3,10.0.0.1,80,TCP,2026-10-15 10:01:00,100,extra\n" +
            "192.168.1.4,10.0.0.1,80,   ,2026-10-15 10:02:00,100\n" +
            "192.168.1.5,10.0.0.1,80,TCP,2026-99-99 99:00:00,100\n" +
            "\"192.168.1.6,10.0.0.1,80,TCP,2026-10-15 10:03:00,100\n" +
            "\"192.168.1.7\"x,10.0.0.1,80,TCP,2026-10-15 10:04:00,100\n" +
            "192.168.1.8,10.0.0.1,443,TCP,2026-10-15 10:05:00,256";

        CsvParseResult result = CsvLogParser.ParseText(csv);

        Assert.Equal(2, result.ValidCount);
        Assert.Equal(6, result.ErrorCount);
        Assert.Equal(8, result.TotalRowsProcessed);

        Assert.Equal(2, result.Errors[0].LineNumber);
        Assert.Contains("6 стовпців", result.Errors[0].ErrorMessage);

        Assert.Equal(3, result.Errors[1].LineNumber);
        Assert.Contains("6 стовпців", result.Errors[1].ErrorMessage);

        Assert.Equal(4, result.Errors[2].LineNumber);
        Assert.Contains("протоколу", result.Errors[2].ErrorMessage);

        Assert.Equal(5, result.Errors[3].LineNumber);
        Assert.Contains("дати та часу", result.Errors[3].ErrorMessage);

        Assert.Equal(6, result.Errors[4].LineNumber);
        Assert.Contains("Незакриті лапки", result.Errors[4].ErrorMessage);

        Assert.Equal(7, result.Errors[5].LineNumber);
        Assert.Contains("після закриття лапок", result.Errors[5].ErrorMessage);

        Assert.Equal(8, result.Records[1].LineNumber);
    }

    [Fact]
    public async Task ParseFileAsync_ValidFileAndCancellation_WorksAsExpected()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"netguard_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "sample.csv");

        try
        {
            await File.WriteAllTextAsync(
                filePath,
                "SourceIp,DestinationIp,Port,Protocol,Timestamp,BytesTransferred\n" +
                "10.1.1.1,10.1.1.2,22,TCP,2026-10-15 09:00:00,512\n",
                Encoding.UTF8);

            CsvParseResult parsed = await CsvLogParser.ParseFileAsync(filePath);
            Assert.Equal(1, parsed.ValidCount);
            Assert.Equal(0, parsed.ErrorCount);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => CsvLogParser.ParseFileAsync(filePath, cts.Token));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
