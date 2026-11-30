using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NetGuard.Core;

namespace NetGuard.App;

/// <summary>
/// Головне вікно застосунку NetGuard для завантаження CSV-журналів,
/// налаштування порогів, асинхронного виявлення аномалій, візуалізації та експорту звітів.
/// </summary>
public partial class MainWindow : Window
{
    private sealed record DatasetOption(string DisplayName, string FileName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record PreviewConnectionRow(
        int LineNumber,
        string SourceIp,
        string DestinationIp,
        int Port,
        string Protocol,
        string TimestampText,
        string BytesFormatted);

    private sealed record IpSummaryDisplayRow(
        string SourceIp,
        int TotalConnections,
        int UniqueDestinationIps,
        int UniquePorts,
        string TotalBytesFormatted,
        string RiskLevelText,
        string ReasonsText);

    private sealed record FindingDisplayRow(
        RiskLevel RiskLevel,
        string AnomalyTypeText,
        string SourceIp,
        string TargetIpDisplay,
        string RiskLevelText,
        string WindowText,
        string EvidencePortsText,
        string Details);

    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    private bool _isDarkTheme;
    private bool _isUiInitialized;
    private CsvParseResult? _currentParseResult;
    private AnalysisResult? _lastAnalysisResult;
    private DetectionSettings? _lastSettings;
    private string? _activeSourceName;
    private CancellationTokenSource? _analysisCts;
    private readonly List<FindingDisplayRow> _allFindingRows = new();

    /// <summary>
    /// Ініціалізує головне вікно та початкові елементи керування.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        InitializeControls();
        _isUiInitialized = true;
        RenderChart();
    }

    private void InitializeControls()
    {
        DatasetComboBox.ItemsSource = new[]
        {
            new DatasetOption("Підозріла активність (suspicious_scans.csv)", "suspicious_scans.csv"),
            new DatasetOption("Звичайний трафік (normal_traffic.csv)", "normal_traffic.csv"),
            new DatasetOption("Граничні випадки (boundary_cases.csv)", "boundary_cases.csv"),
            new DatasetOption("Пошкоджені рядки (malformed_logs.csv)", "malformed_logs.csv")
        };
        DatasetComboBox.SelectedIndex = 0;

        RiskFilterComboBox.ItemsSource = new[]
        {
            "Усі",
            "Високий",
            "Середній",
            "Низький"
        };
        RiskFilterComboBox.SelectedIndex = 0;

        ChartModeComboBox.ItemsSource = new[]
        {
            "Топ IP за кількістю з'єднань",
            "Розподіл IP за рівнями ризику",
            "Топ IP за кількістю унікальних портів"
        };
        ChartModeComboBox.SelectedIndex = 0;
    }

    private async void LoadDatasetButton_Click(object sender, RoutedEventArgs e)
    {
        if (DatasetComboBox.SelectedItem is not DatasetOption selected)
        {
            ShowValidationBanner("Оберіть тестовий набір даних зі списку.", isError: true);
            return;
        }

        string filePath = Path.Combine(AppContext.BaseDirectory, "Data", selected.FileName);
        await LoadCsvFileAsync(filePath, selected.FileName);
    }

    private async void BrowseCsvButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Оберіть CSV-файл журналу мережевих з’єднань",
            Filter = "CSV файли (*.csv)|*.csv|Усі файли (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            await LoadCsvFileAsync(dialog.FileName, Path.GetFileName(dialog.FileName));
        }
    }

    private async Task<bool> LoadCsvFileAsync(string filePath, string displaySourceName)
    {
        HideValidationBanner();

        if (!File.Exists(filePath))
        {
            ShowValidationBanner($"Файл журналу не знайдено: {filePath}", isError: true);
            StatusText.Text = "Помилка: файл журналу не знайдено.";
            return false;
        }

        SetBusyState(isBusy: true, statusMessage: $"Завантаження {displaySourceName}...");
        _analysisCts = new CancellationTokenSource();

        try
        {
            CsvParseResult parseResult = await CsvLogParser.ParseFileAsync(filePath, _analysisCts.Token);
            _currentParseResult = parseResult;
            _activeSourceName = displaySourceName;
            _lastAnalysisResult = null;
            _allFindingRows.Clear();

            UpdatePreviewViews(parseResult, displaySourceName);
            ClearAnalysisViews(parseResult.ValidCount);

            if (parseResult.HasErrors)
            {
                ShowValidationBanner(
                    $"Увага: під час розбору {displaySourceName} відхилено {parseResult.ErrorCount} некоректних рядків (коректних записів: {parseResult.ValidCount}).",
                    isError: false);
            }

            StatusText.Text = $"Завантажено {displaySourceName}: коректних записів — {parseResult.ValidCount}, помилок — {parseResult.ErrorCount}.";
            AnalysisProgressBar.Value = 0;
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Завантаження CSV скасовано користувачем.";
            return false;
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Не вдалося зчитати CSV-файл: {ex.Message}", isError: true);
            StatusText.Text = "Помилка під час читання CSV-файлу.";
            return false;
        }
        finally
        {
            _analysisCts?.Dispose();
            _analysisCts = null;
            SetBusyState(isBusy: false, statusMessage: null);
        }
    }

    private async void AnalyzeButton_Click(object sender, RoutedEventArgs e)
    {
        HideValidationBanner();

        if (!TryBuildDetectionSettings(out DetectionSettings settings, out string validationError))
        {
            ShowValidationBanner(validationError, isError: true);
            StatusText.Text = "Перевірте коректність порогових параметрів.";
            return;
        }

        // Якщо файл ще не завантажено, автоматично завантажуємо вибраний вбудований набір даних
        if (_currentParseResult is null)
        {
            if (DatasetComboBox.SelectedItem is not DatasetOption selected)
            {
                ShowValidationBanner("Оберіть набір даних або відкрийте CSV-файл.", isError: true);
                return;
            }

            string defaultPath = Path.Combine(AppContext.BaseDirectory, "Data", selected.FileName);
            bool loaded = await LoadCsvFileAsync(defaultPath, selected.FileName);
            if (!loaded || _currentParseResult is null)
            {
                return;
            }
        }

        CsvParseResult parseResult = _currentParseResult;
        string sourceName = _activeSourceName ?? "CSV-журнал";

        SetBusyState(isBusy: true, statusMessage: "Виконується асинхронний аналіз мережевого трафіку...");
        AnalysisProgressBar.Value = 0;
        _analysisCts = new CancellationTokenSource();
        CancellationToken token = _analysisCts.Token;

        var progress = new Progress<int>(percent =>
        {
            AnalysisProgressBar.Value = percent;
        });

        try
        {
            AnalysisResult analysis = await Task.Run(
                () => TrafficAnalyzer.Analyze(parseResult.Records, settings, progress, token),
                token);

            _lastAnalysisResult = analysis;
            _lastSettings = settings;

            UpdateAnalysisViews(analysis, parseResult, settings, sourceName);

            if (parseResult.HasErrors)
            {
                ShowValidationBanner(
                    $"Аналіз виконано на {parseResult.ValidCount} коректних записах; {parseResult.ErrorCount} некоректних рядків виключено (див. вкладку «Дані та діагностика CSV»).",
                    isError: false);
            }

            StatusText.Text =
                $"Аналіз завершено: виявлено інцидентів — {analysis.Findings.Count}, IP високого ризику — {analysis.RiskSummary.High}, середнього — {analysis.RiskSummary.Medium}, низького — {analysis.RiskSummary.Low}.";
        }
        catch (OperationCanceledException)
        {
            AnalysisProgressBar.Value = 0;
            StatusText.Text = "Аналіз трафіку скасовано користувачем.";
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Помилка під час аналізу: {ex.Message}", isError: true);
            StatusText.Text = "Аналіз завершився з помилкою.";
        }
        finally
        {
            _analysisCts?.Dispose();
            _analysisCts = null;
            SetBusyState(isBusy: false, statusMessage: null);
        }
    }

    private void CancelAnalysisButton_Click(object sender, RoutedEventArgs e)
    {
        if (_analysisCts is not null && !_analysisCts.IsCancellationRequested)
        {
            _analysisCts.Cancel();
            StatusText.Text = "Надсилання запиту на скасування...";
        }
    }

    private void ResetThresholdsButton_Click(object sender, RoutedEventArgs e)
    {
        var defaults = DetectionSettings.CreateDefault();
        ThresholdHighConnectionsTextBox.Text = defaults.HighConnectionThreshold.ToString(CultureInfo.InvariantCulture);
        ThresholdDistinctPortsTextBox.Text = defaults.HighDistinctPortsThreshold.ToString(CultureInfo.InvariantCulture);
        ThresholdSequentialPortsTextBox.Text = defaults.SequentialPortMinLength.ToString(CultureInfo.InvariantCulture);
        ThresholdTimeWindowSecondsTextBox.Text = defaults.TimeWindowSeconds.ToString(CultureInfo.InvariantCulture);
        ThresholdTimeWindowPortsTextBox.Text = defaults.TimeWindowPortThreshold.ToString(CultureInfo.InvariantCulture);

        HideValidationBanner();
        StatusText.Text = "Порогові значення скинуто до типових параметрів.";
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;
        string themeRelativePath = _isDarkTheme
            ? "Themes/DarkGraphiteTheme.xaml"
            : "Themes/LightTheme.xaml";

        var merged = Application.Current.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(new ResourceDictionary
        {
            Source = new Uri(themeRelativePath, UriKind.Relative)
        });

        ThemeToggleButton.Content = _isDarkTheme ? "Світла тема" : "Темна тема";

        if (_lastAnalysisResult is not null)
        {
            RenderChart();
        }
        else
        {
            ApplyPlotTheme();
            TrafficPlot.Refresh();
        }
    }

    private void RiskFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUiInitialized)
        {
            ApplyFindingsFilter();
        }
    }

    private void ChartModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUiInitialized)
        {
            RenderChart();
        }
    }

    private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAnalysisResult is null)
        {
            ShowValidationBanner("Спочатку виконайте аналіз трафіку перед експортом у CSV.", isError: true);
            return;
        }

        bool exportIpSummaries = ReferenceEquals(MainTabControl.SelectedItem, TabIpStats) ||
                                 _lastAnalysisResult.Findings.Count == 0;

        var dialog = new SaveFileDialog
        {
            Title = "Експортувати результати в CSV",
            Filter = "CSV файли (*.csv)|*.csv",
            FileName = exportIpSummaries ? "netguard_ip_summary.csv" : "netguard_findings.csv"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            string csv = exportIpSummaries
                ? ReportBuilder.BuildIpSummariesCsv(_lastAnalysisResult)
                : ReportBuilder.BuildFindingsCsv(_lastAnalysisResult);

            File.WriteAllText(dialog.FileName, csv, Utf8WithBom);
            StatusText.Text = $"CSV-експорт збережено: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Помилка збереження CSV: {ex.Message}", isError: true);
        }
    }

    private void ExportTxtButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAnalysisResult is null || _lastSettings is null)
        {
            ShowValidationBanner("Спочатку виконайте аналіз трафіку перед збереженням текстового звіту.", isError: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Зберегти текстовий звіт про інциденти",
            Filter = "Текстові файли (*.txt)|*.txt",
            FileName = "netguard_incident_report.txt"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            string report = ReportBuilder.BuildTextReport(
                _lastAnalysisResult,
                _currentParseResult,
                _lastSettings,
                _activeSourceName);

            File.WriteAllText(dialog.FileName, report, Utf8WithBom);
            StatusText.Text = $"Текстовий звіт збережено: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Помилка збереження звіту TXT: {ex.Message}", isError: true);
        }
    }

    private void ExportMdButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAnalysisResult is null || _lastSettings is null)
        {
            ShowValidationBanner("Спочатку виконайте аналіз трафіку перед збереженням Markdown-звіту.", isError: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Зберегти звіт у форматі Markdown",
            Filter = "Markdown файли (*.md)|*.md",
            FileName = "netguard_incident_report.md"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            string markdown = ReportBuilder.BuildMarkdownReport(
                _lastAnalysisResult,
                _currentParseResult,
                _lastSettings,
                _activeSourceName);

            File.WriteAllText(dialog.FileName, markdown, Utf8WithBom);
            StatusText.Text = $"Markdown-звіт збережено: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Помилка збереження звіту MD: {ex.Message}", isError: true);
        }
    }

    private void ExportPngButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAnalysisResult is null)
        {
            ShowValidationBanner("Спочатку виконайте аналіз трафіку перед експортом графіка у PNG.", isError: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Зберегти діаграму у форматі PNG",
            Filter = "Зображення PNG (*.png)|*.png",
            FileName = "netguard_chart.png"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            RenderChart();
            TrafficPlot.Plot.SavePng(dialog.FileName, 1100, 620);
            StatusText.Text = $"Діаграму PNG збережено: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            ShowValidationBanner($"Помилка експорту PNG: {ex.Message}", isError: true);
        }
    }

    private bool TryBuildDetectionSettings(out DetectionSettings settings, out string errorMessage)
    {
        settings = DetectionSettings.CreateDefault();
        var parseErrors = new List<string>();

        if (!int.TryParse(ThresholdHighConnectionsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int highConn))
        {
            parseErrors.Add("«Поріг з'єднань (IP)» має бути цілим числом.");
        }

        if (!int.TryParse(ThresholdDistinctPortsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int distinctPorts))
        {
            parseErrors.Add("«Поріг різних портів» має бути цілим числом.");
        }

        if (!int.TryParse(ThresholdSequentialPortsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seqPorts))
        {
            parseErrors.Add("«Послідовні порти» має бути цілим числом.");
        }

        if (!int.TryParse(ThresholdTimeWindowSecondsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int winSec))
        {
            parseErrors.Add("«Вікно часу (сек)» має бути цілим числом.");
        }

        if (!int.TryParse(ThresholdTimeWindowPortsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int winPorts))
        {
            parseErrors.Add("«Порти у вікні часу» має бути цілим числом.");
        }

        if (parseErrors.Count > 0)
        {
            errorMessage = string.Join(" ", parseErrors);
            return false;
        }

        settings.HighConnectionThreshold = highConn;
        settings.HighDistinctPortsThreshold = distinctPorts;
        settings.SequentialPortMinLength = seqPorts;
        settings.TimeWindowSeconds = winSec;
        settings.TimeWindowPortThreshold = winPorts;

        List<string> domainErrors = settings.Validate();
        if (domainErrors.Count > 0)
        {
            errorMessage = string.Join(" ", domainErrors);
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private void UpdatePreviewViews(CsvParseResult parseResult, string sourceName)
    {
        LoadedFileText.Text = sourceName;
        ParseSummaryText.Text =
            $"Усього рядків: {parseResult.TotalRowsProcessed} | Коректних: {parseResult.ValidCount} | Помилок: {parseResult.ErrorCount}";

        var previewRows = new List<PreviewConnectionRow>(parseResult.Records.Count);
        foreach (ConnectionRecord rec in parseResult.Records)
        {
            previewRows.Add(new PreviewConnectionRow(
                rec.LineNumber,
                rec.SourceIp,
                rec.DestinationIp,
                rec.Port,
                rec.Protocol,
                rec.Timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture),
                rec.BytesTransferred.ToString("N0", CultureInfo.InvariantCulture)));
        }

        PreviewDataGrid.ItemsSource = previewRows;
        ParseErrorsDataGrid.ItemsSource = parseResult.Errors;
        KpiTotalRecordsText.Text = parseResult.ValidCount.ToString(CultureInfo.InvariantCulture);
    }

    private void ClearAnalysisViews(int validCount)
    {
        KpiTotalRecordsText.Text = validCount.ToString(CultureInfo.InvariantCulture);
        KpiHighCountText.Text = "0";
        KpiMediumCountText.Text = "0";
        KpiLowCountText.Text = "0";

        IpSummaryDataGrid.ItemsSource = null;
        FindingsDataGrid.ItemsSource = null;
        IncidentReportTextBox.Text = string.Empty;
        RenderChart();
    }

    private void UpdateAnalysisViews(
        AnalysisResult analysis,
        CsvParseResult parseResult,
        DetectionSettings settings,
        string sourceName)
    {
        KpiTotalRecordsText.Text = analysis.TotalConnections.ToString(CultureInfo.InvariantCulture);
        KpiHighCountText.Text = analysis.RiskSummary.High.ToString(CultureInfo.InvariantCulture);
        KpiMediumCountText.Text = analysis.RiskSummary.Medium.ToString(CultureInfo.InvariantCulture);
        KpiLowCountText.Text = analysis.RiskSummary.Low.ToString(CultureInfo.InvariantCulture);

        var ipRows = new List<IpSummaryDisplayRow>(analysis.IpSummaries.Count);
        foreach (IpConnectionSummary s in analysis.IpSummaries)
        {
            string reasons = s.Reasons.Count == 0 ? "Відхилень не виявлено" : string.Join("; ", s.Reasons);
            ipRows.Add(new IpSummaryDisplayRow(
                s.SourceIp,
                s.TotalConnections,
                s.UniqueDestinationIps,
                s.UniquePorts,
                s.TotalBytes.ToString("N0", CultureInfo.InvariantCulture),
                s.RiskLevel.ToUkrainian(),
                reasons));
        }
        IpSummaryDataGrid.ItemsSource = ipRows;

        _allFindingRows.Clear();
        foreach (SuspiciousActivity f in analysis.Findings)
        {
            string targetDisplay = string.IsNullOrEmpty(f.TargetIp) ? "Різні вузли" : f.TargetIp;
            string windowDisplay =
                $"{f.WindowStart.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} .. {f.WindowEnd.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
            string portsDisplay = f.EvidencePorts.Count <= 8
                ? string.Join(", ", f.EvidencePorts)
                : $"{string.Join(", ", f.EvidencePorts.Take(8))} ... ({f.EvidencePorts.Count})";

            _allFindingRows.Add(new FindingDisplayRow(
                f.RiskLevel,
                f.Type.ToUkrainian(),
                f.SourceIp,
                targetDisplay,
                f.RiskLevel.ToUkrainian(),
                windowDisplay,
                portsDisplay,
                f.Details));
        }

        ApplyFindingsFilter();

        IncidentReportTextBox.Text = ReportBuilder.BuildTextReport(analysis, parseResult, settings, sourceName);
        RenderChart();
    }

    private void ApplyFindingsFilter()
    {
        string? filter = RiskFilterComboBox.SelectedItem as string;
        if (string.IsNullOrEmpty(filter) || filter == "Усі")
        {
            FindingsDataGrid.ItemsSource = _allFindingRows.ToList();
            return;
        }

        FindingsDataGrid.ItemsSource = _allFindingRows
            .Where(r => string.Equals(r.RiskLevelText, filter, StringComparison.Ordinal))
            .ToList();
    }

    private void RenderChart()
    {
        var plot = TrafficPlot.Plot;
        plot.Clear();

        if (_lastAnalysisResult is null || _lastAnalysisResult.IpSummaries.Count == 0)
        {
            plot.Title(_lastAnalysisResult is null
                ? "Оберіть набір даних і натисніть «Аналізувати»"
                : "Немає коректних записів для побудови діаграми");
            plot.XLabel(string.Empty);
            plot.YLabel(string.Empty);
            ApplyPlotTheme();
            TrafficPlot.Refresh();
            return;
        }

        int mode = ChartModeComboBox.SelectedIndex;
        var bars = new List<ScottPlot.Bar>();
        var tickPositions = new List<double>();
        var tickLabels = new List<string>();
        string title;
        string xLabel;
        string yLabel;
        double maxValue = 0;

        if (mode == 1)
        {
            // Розподіл IP-адрес за рівнями ризику
            RiskSummary rs = _lastAnalysisResult.RiskSummary;
            var entries = new (string Label, int Count, RiskLevel Level)[]
            {
                ("Високий", rs.High, RiskLevel.High),
                ("Середній", rs.Medium, RiskLevel.Medium),
                ("Низький", rs.Low, RiskLevel.Low),
                ("Нормальний", rs.Normal, RiskLevel.Normal)
            };

            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                ScottPlot.Color barColor = GetRiskPlotColor(entry.Level, _isDarkTheme);
                bars.Add(new ScottPlot.Bar
                {
                    Position = i,
                    Value = entry.Count,
                    FillColor = barColor,
                    LineColor = barColor,
                    Size = 0.58,
                    Label = entry.Count.ToString(CultureInfo.InvariantCulture)
                });
                tickPositions.Add(i);
                tickLabels.Add(entry.Label);
                if (entry.Count > maxValue)
                {
                    maxValue = entry.Count;
                }
            }

            title = "Розподіл IP-адрес джерела за рівнями ризику";
            xLabel = "Рівень ризику";
            yLabel = "Кількість IP-адрес";
        }
        else if (mode == 2)
        {
            // Топ-10 IP за кількістю унікальних портів
            List<IpConnectionSummary> topIps = _lastAnalysisResult.IpSummaries
                .OrderByDescending(s => s.UniquePorts)
                .ThenByDescending(s => s.TotalConnections)
                .Take(10)
                .ToList();

            for (int i = 0; i < topIps.Count; i++)
            {
                IpConnectionSummary s = topIps[i];
                ScottPlot.Color barColor = GetRiskPlotColor(s.RiskLevel, _isDarkTheme);
                bars.Add(new ScottPlot.Bar
                {
                    Position = i,
                    Value = s.UniquePorts,
                    FillColor = barColor,
                    LineColor = barColor,
                    Size = 0.62,
                    Label = s.UniquePorts.ToString(CultureInfo.InvariantCulture)
                });
                tickPositions.Add(i);
                tickLabels.Add(s.SourceIp);
                if (s.UniquePorts > maxValue)
                {
                    maxValue = s.UniquePorts;
                }
            }

            title = "Топ IP-адрес за кількістю унікальних портів";
            xLabel = "IP-адреса джерела";
            yLabel = "Унікальні порти";
        }
        else
        {
            // Топ-10 IP за кількістю з'єднань (режим за замовчуванням)
            List<IpConnectionSummary> topIps = _lastAnalysisResult.IpSummaries
                .OrderByDescending(s => s.TotalConnections)
                .ThenByDescending(s => s.UniquePorts)
                .Take(10)
                .ToList();

            for (int i = 0; i < topIps.Count; i++)
            {
                IpConnectionSummary s = topIps[i];
                ScottPlot.Color barColor = GetRiskPlotColor(s.RiskLevel, _isDarkTheme);
                bars.Add(new ScottPlot.Bar
                {
                    Position = i,
                    Value = s.TotalConnections,
                    FillColor = barColor,
                    LineColor = barColor,
                    Size = 0.62,
                    Label = s.TotalConnections.ToString(CultureInfo.InvariantCulture)
                });
                tickPositions.Add(i);
                tickLabels.Add(s.SourceIp);
                if (s.TotalConnections > maxValue)
                {
                    maxValue = s.TotalConnections;
                }
            }

            title = "Топ IP-адрес за загальною кількістю з'єднань";
            xLabel = "IP-адреса джерела";
            yLabel = "Кількість з'єднань";
        }

        if (bars.Count > 0)
        {
            var barPlot = plot.Add.Bars(bars);
            barPlot.LabelsOnTop = true;
            barPlot.ValueLabelStyle.FontSize = 11;
            barPlot.ValueLabelStyle.Bold = true;

            plot.Axes.Bottom.SetTicks(tickPositions.ToArray(), tickLabels.ToArray());
            plot.Axes.Bottom.TickLabelStyle.Rotation = bars.Count > 5 ? -20f : 0f;
            plot.Axes.Margins(left: 0.06, right: 0.06, bottom: 0.0, top: 0.18);
            plot.Axes.AutoScale();
            plot.Axes.SetLimitsX(-0.6, bars.Count - 0.4);
            plot.Axes.SetLimitsY(0, Math.Max(1.0, maxValue * 1.18));
        }

        plot.Title(title);
        plot.XLabel(xLabel);
        plot.YLabel(yLabel);

        ApplyPlotTheme();
        TrafficPlot.Refresh();
    }

    private void ApplyPlotTheme()
    {
        var plot = TrafficPlot.Plot;
        var figBg = ScottPlot.Color.FromHex(_isDarkTheme ? "#21242B" : "#FFFFFF");
        var dataBg = ScottPlot.Color.FromHex(_isDarkTheme ? "#181A1F" : "#F9FAFB");
        var axisFg = ScottPlot.Color.FromHex(_isDarkTheme ? "#D1D5DB" : "#1F2937");
        var gridColor = ScottPlot.Color.FromHex(_isDarkTheme ? "#2E3440" : "#E5E7EB");

        plot.FigureBackground.Color = figBg;
        plot.DataBackground.Color = dataBg;
        plot.Axes.Color(axisFg);
        plot.Axes.Title.Label.ForeColor = axisFg;
        plot.Grid.MajorLineColor = gridColor;

        foreach (var barPlot in plot.GetPlottables<ScottPlot.Plottables.BarPlot>())
        {
            barPlot.ValueLabelStyle.ForeColor = axisFg;
        }
    }

    private static ScottPlot.Color GetRiskPlotColor(RiskLevel level, bool darkTheme) => level switch
    {
        RiskLevel.High => ScottPlot.Color.FromHex(darkTheme ? "#EF4444" : "#DC2626"),
        RiskLevel.Medium => ScottPlot.Color.FromHex(darkTheme ? "#F59E0B" : "#D97706"),
        RiskLevel.Low => ScottPlot.Color.FromHex(darkTheme ? "#38BDF8" : "#0284C7"),
        _ => ScottPlot.Color.FromHex(darkTheme ? "#22C55E" : "#16A34A")
    };

    private void ShowValidationBanner(string message, bool isError)
    {
        ValidationBannerText.Text = message;
        ValidationBannerBorder.SetResourceReference(
            Border.BackgroundProperty,
            isError ? "DangerBgBrush" : "WarningBgBrush");
        ValidationBannerBorder.SetResourceReference(
            Border.BorderBrushProperty,
            isError ? "DangerBrush" : "WarningBrush");
        ValidationBannerText.SetResourceReference(
            TextBlock.ForegroundProperty,
            isError ? "DangerBrush" : "WarningBrush");
        ValidationBannerBorder.Visibility = Visibility.Visible;
    }

    private void HideValidationBanner()
    {
        ValidationBannerText.Text = string.Empty;
        ValidationBannerBorder.Visibility = Visibility.Collapsed;
    }

    private void SetBusyState(bool isBusy, string? statusMessage)
    {
        DatasetComboBox.IsEnabled = !isBusy;
        LoadDatasetButton.IsEnabled = !isBusy;
        BrowseCsvButton.IsEnabled = !isBusy;
        AnalyzeButton.IsEnabled = !isBusy;
        ResetThresholdsButton.IsEnabled = !isBusy;
        CancelAnalysisButton.IsEnabled = isBusy;

        if (!string.IsNullOrEmpty(statusMessage))
        {
            StatusText.Text = statusMessage;
        }
    }

    /// <summary>
    /// Автоматичний пакетний запуск для збереження реальних експортів і скриншотів у теку документації.
    /// </summary>
    public async Task RunExportPackAsync(string docsDir)
    {
        string exportsDir = Path.Combine(docsDir, "exports");
        string screenshotsDir = Path.Combine(docsDir, "screenshots");
        Directory.CreateDirectory(exportsDir);
        Directory.CreateDirectory(screenshotsDir);

        await CaptureTabScreenshotAsync(TabDataPreview, Path.Combine(screenshotsDir, "netguard_01_main.png"));

        string suspiciousPath = Path.Combine(AppContext.BaseDirectory, "Data", "suspicious_scans.csv");
        await LoadCsvFileAsync(suspiciousPath, "suspicious_scans.csv");
        await CaptureTabScreenshotAsync(TabDataPreview, Path.Combine(screenshotsDir, "netguard_02_data_loaded.png"));

        if (!TryBuildDetectionSettings(out DetectionSettings settings, out string validationError) || _currentParseResult is null)
            throw new InvalidOperationException($"Не вдалося підготувати аналіз NetGuard: {validationError}");

        AnalysisResult analysis = await Task.Run(() => TrafficAnalyzer.Analyze(_currentParseResult.Records, settings));
        _lastAnalysisResult = analysis;
        _lastSettings = settings;
        UpdateAnalysisViews(analysis, _currentParseResult, settings, "suspicious_scans.csv");
        StatusText.Text =
            $"Аналіз завершено: виявлено інцидентів — {analysis.Findings.Count}, IP високого ризику — {analysis.RiskSummary.High}, середнього — {analysis.RiskSummary.Medium}, низького — {analysis.RiskSummary.Low}.";

        await CaptureTabScreenshotAsync(TabIpStats, Path.Combine(screenshotsDir, "netguard_03_ip_stats.png"));
        await CaptureTabScreenshotAsync(TabFindings, Path.Combine(screenshotsDir, "netguard_04_findings.png"));
        await CaptureTabScreenshotAsync(TabChart, Path.Combine(screenshotsDir, "netguard_04_chart.png"));
        await CaptureTabScreenshotAsync(TabReport, Path.Combine(screenshotsDir, "netguard_05_report.png"));

        File.WriteAllText(Path.Combine(exportsDir, "netguard_findings.csv"), ReportBuilder.BuildFindingsCsv(analysis), Utf8WithBom);
        File.WriteAllText(Path.Combine(exportsDir, "netguard_ip_summary.csv"), ReportBuilder.BuildIpSummariesCsv(analysis), Utf8WithBom);
        File.WriteAllText(Path.Combine(exportsDir, "netguard_incident_report.txt"), ReportBuilder.BuildTextReport(analysis, _currentParseResult, settings, "suspicious_scans.csv"), Utf8WithBom);
        File.WriteAllText(Path.Combine(exportsDir, "netguard_incident_report.md"), ReportBuilder.BuildMarkdownReport(analysis, _currentParseResult, settings, "suspicious_scans.csv"), Utf8WithBom);
        RenderChart();
        TrafficPlot.Plot.SavePng(Path.Combine(exportsDir, "netguard_chart.png"), 1100, 620);

        ThemeToggleButton_Click(this, new RoutedEventArgs());
        await CaptureTabScreenshotAsync(TabChart, Path.Combine(screenshotsDir, "netguard_dark_theme.png"));
        ThemeToggleButton_Click(this, new RoutedEventArgs());

        string malformedPath = Path.Combine(AppContext.BaseDirectory, "Data", "malformed_logs.csv");
        await LoadCsvFileAsync(malformedPath, "malformed_logs.csv");
        await CaptureTabScreenshotAsync(TabDataPreview, Path.Combine(screenshotsDir, "netguard_malformed_validation.png"));
    }

    private async Task CaptureTabScreenshotAsync(TabItem tab, string filePath)
    {
        MainTabControl.SelectedItem = tab;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        await Task.Delay(250);
        UpdateLayout();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        SaveWindowBitmap(filePath);
    }

    private void SaveWindowBitmap(string filePath)
    {
        if (Content is FrameworkElement rootElement)
        {
            int width = Math.Max(1, (int)Math.Ceiling(rootElement.ActualWidth));
            int height = Math.Max(1, (int)Math.Ceiling(rootElement.ActualHeight));
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                Brush bg = Background ?? (TryFindResource("WindowBackgroundBrush") as Brush) ?? Brushes.White;
                dc.DrawRectangle(bg, null, new Rect(0, 0, width, height));
                var vb = new VisualBrush(rootElement) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                dc.DrawRectangle(vb, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
            encoder.Save(fs);
            return;
        }

        int fallbackW = Math.Max(1, (int)Math.Ceiling(ActualWidth));
        int fallbackH = Math.Max(1, (int)Math.Ceiling(ActualHeight));
        var fallbackRtb = new RenderTargetBitmap(fallbackW, fallbackH, 96, 96, PixelFormats.Pbgra32);
        fallbackRtb.Render(this);
        var fallbackEnc = new PngBitmapEncoder();
        fallbackEnc.Frames.Add(BitmapFrame.Create(fallbackRtb));
        using var fallbackFs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        fallbackEnc.Save(fallbackFs);
    }
}
