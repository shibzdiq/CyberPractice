using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PrngLab.Core;
using ScottPlot;
using ScottPlot.TickGenerators;
using ScottPlot.WPF;

namespace PrngLab.App;

/// <summary>
/// Головне вікно застосунку PrngLab (Завдання 1, Варіант 15).
/// Забезпечує дослідження трьох генераторів, аналіз періоду, статистики, серій, пар (x_i, x_{i+1}) та швидкодії.
/// </summary>
public partial class MainWindow : Window
{
    private const int MaxPlottedPairs = 10_000;

    private readonly PresetDefinition[] _presets =
    [
        new(
            Name: "Стандартний (Варіант 15: збалансовані параметри)",
            LcgSeed: 42, LcgA: 1103515245, LcgC: 12345, LcgM: 2147483648,
            AddSeed: "42", AddJ: 24, AddK: 55, AddM: 2147483648,
            MsSeed: 57321849, MsDigits: 8,
            SampleLength: 10_000, MaxPeriodSteps: 100_000),
        new(
            Name: "Малий LCG (a=25173, c=13849, m=65536)",
            LcgSeed: 7, LcgA: 25173, LcgC: 13849, LcgM: 65536,
            AddSeed: "17", AddJ: 5, AddK: 17, AddM: 65536,
            MsSeed: 482193, MsDigits: 6,
            SampleLength: 10_000, MaxPeriodSteps: 100_000),
        new(
            Name: "Короткий період (LCG m=16, MS d=4, seed=1234)",
            LcgSeed: 1, LcgA: 5, LcgC: 3, LcgM: 16,
            AddSeed: "1, 2", AddJ: 1, AddK: 2, AddM: 10,
            MsSeed: 1234, MsDigits: 4,
            SampleLength: 2_000, MaxPeriodSteps: 50_000)
    ];

    private readonly bool _autoRunOnLoad;
    private bool _isApplyingPreset;
    private bool _isDarkTheme;
    private CancellationTokenSource? _activeCts;
    private ResearchSnapshot? _lastResearch;
    private List<BenchmarkEntry>? _lastBenchmarks;

    public MainWindow() : this(autoRunOnLoad: true)
    {
    }

    public MainWindow(bool autoRunOnLoad)
    {
        _autoRunOnLoad = autoRunOnLoad;
        InitializeComponent();

        _isApplyingPreset = true;
        MiddleSquareDigitsComboBox.ItemsSource = new[] { 4, 6, 8, 10, 12 };
        MiddleSquareDigitsComboBox.SelectedItem = 8;

        PresetComboBox.ItemsSource = _presets.Select(p => p.Name).ToArray();
        PresetComboBox.SelectedIndex = 0;
        _isApplyingPreset = false;

        ApplyPreset(_presets[0]);
        InitializeEmptyPlots();

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_autoRunOnLoad)
            await RunResearchAsync();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        _activeCts?.Cancel();
    }

    private void PresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingPreset || PresetComboBox.SelectedIndex < 0 || PresetComboBox.SelectedIndex >= _presets.Length)
            return;

        ApplyPreset(_presets[PresetComboBox.SelectedIndex]);
        ClearValidationBanner();
        StatusTextBlock.Text = "Застосовано вибраний набір параметрів. Натисніть «Запустити дослідження».";
    }

    private void ApplyPreset(PresetDefinition preset)
    {
        _isApplyingPreset = true;
        LcgSeedTextBox.Text = preset.LcgSeed.ToString(CultureInfo.InvariantCulture);
        LcgATextBox.Text = preset.LcgA.ToString(CultureInfo.InvariantCulture);
        LcgCTextBox.Text = preset.LcgC.ToString(CultureInfo.InvariantCulture);
        LcgMTextBox.Text = preset.LcgM.ToString(CultureInfo.InvariantCulture);

        AdditiveSeedTextBox.Text = preset.AddSeed;
        AdditiveJTextBox.Text = preset.AddJ.ToString(CultureInfo.InvariantCulture);
        AdditiveKTextBox.Text = preset.AddK.ToString(CultureInfo.InvariantCulture);
        AdditiveMTextBox.Text = preset.AddM.ToString(CultureInfo.InvariantCulture);

        MiddleSquareSeedTextBox.Text = preset.MsSeed.ToString(CultureInfo.InvariantCulture);
        MiddleSquareDigitsComboBox.SelectedItem = preset.MsDigits;

        SampleLengthTextBox.Text = preset.SampleLength.ToString(CultureInfo.InvariantCulture);
        MaxPeriodStepsTextBox.Text = preset.MaxPeriodSteps.ToString(CultureInfo.InvariantCulture);
        _isApplyingPreset = false;
    }

    private async void RunResearchButton_Click(object sender, RoutedEventArgs e)
    {
        await RunResearchAsync();
    }

    private async void RunBenchmarkButton_Click(object sender, RoutedEventArgs e)
    {
        await RunBenchmarkAsync();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCts is null)
            return;

        CancelButton.IsEnabled = false;
        StatusTextBlock.Text = "Скасування поточної операції...";
        _activeCts.Cancel();
    }

    private void ThemeToggleButton_Changed(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = ThemeToggleButton.IsChecked == true;
        App.ApplyTheme(_isDarkTheme);
        RefreshAllPlotThemes();
    }

    private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source is not TabControl)
            return;

        // Гарантуємо актуальне перемалювання графіків після перемикання вкладки.
        PeriodChart.Refresh();
        PairsPlotLcg.Refresh();
        PairsPlotAdditive.Refresh();
        PairsPlotMiddleSquare.Refresh();
        BenchmarkPlot.Refresh();
    }

    private void BenchmarkLogScaleCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_lastBenchmarks is { Count: > 0 })
            RenderBenchmarkPlot(_lastBenchmarks);
        else
            InitializeEmptyBenchmarkPlot();
    }

    private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResearch is null)
        {
            MessageBox.Show(this, "Спочатку виконайте дослідження для формування таблиць.", "Експорт CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Зберегти результати дослідження у CSV",
            Filter = "CSV файли (*.csv)|*.csv",
            FileName = $"prnglab_results_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            ExportService.ExportCsv(dlg.FileName, BuildExportBundle(_lastResearch));
            StatusTextBlock.Text = $"Таблиці успішно експортовано у CSV: {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не вдалося зберегти CSV: {ex.Message}", "Помилка експорту", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportTxtButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResearch is null)
        {
            MessageBox.Show(this, "Спочатку виконайте дослідження для формування звіту.", "Експорт TXT", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Зберегти текстовий звіт дослідження",
            Filter = "Текстові файли (*.txt)|*.txt",
            FileName = $"prnglab_report_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            ExportService.ExportTextReport(dlg.FileName, BuildExportBundle(_lastResearch));
            StatusTextBlock.Text = $"Текстовий звіт успішно збережено: {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не вдалося зберегти TXT-звіт: {ex.Message}", "Помилка експорту", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportPngButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResearch is null)
        {
            MessageBox.Show(this, "Спочатку виконайте дослідження для побудови графіків.", "Експорт PNG", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Зберегти графіки дослідження у форматі PNG (1200×720)",
            Filter = "Зображення PNG (*.png)|*.png",
            FileName = $"prnglab_chart_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            WpfPlot primaryPlot = PairsPlotLcg;
            if (ReferenceEquals(MainTabControl.SelectedItem, TabPeriod))
                primaryPlot = PeriodChart;
            else if (ReferenceEquals(MainTabControl.SelectedItem, TabBenchmark) && _lastBenchmarks is { Count: > 0 })
                primaryPlot = BenchmarkPlot;

            ExportService.ExportPlotPng(primaryPlot, dlg.FileName);

            string folder = Path.GetDirectoryName(dlg.FileName) ?? AppContext.BaseDirectory;
            bool hasBench = _lastBenchmarks is { Count: > 0 };
            IReadOnlyList<string> saved = ExportService.ExportAllChartsPng(
                folder,
                PeriodChart,
                PairsPlotLcg,
                PairsPlotAdditive,
                PairsPlotMiddleSquare,
                BenchmarkPlot,
                hasBench);

            string benchNote = hasBench ? "" : " (графік бенчмарку пропущено, доки бенчмарк не запущено)";
            StatusTextBlock.Text = $"Збережено {Path.GetFileName(dlg.FileName)} та {saved.Count} PNG-графіків у «{folder}»{benchNote}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не вдалося зберегти PNG-графіки: {ex.Message}", "Помилка експорту", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Автоматичний пакетний запуск для збереження реальних експортів і скриншотів у теку документації.
    /// </summary>
    public async Task RunExportPackAsync(string docsDir)
    {
        string exportsDir = Path.Combine(docsDir, "exports");
        string chartsDir = Path.Combine(exportsDir, "prng_charts");
        string screenshotsDir = Path.Combine(docsDir, "screenshots");
        Directory.CreateDirectory(exportsDir);
        Directory.CreateDirectory(chartsDir);
        Directory.CreateDirectory(screenshotsDir);

        await RunResearchAsync();
        await RunBenchmarkAsync();

        if (_lastResearch is null)
            throw new InvalidOperationException("Не вдалося виконати дослідження PrngLab.");

        var bundle = BuildExportBundle(_lastResearch);
        ExportService.ExportCsv(Path.Combine(exportsDir, "prng_results.csv"), bundle);
        ExportService.ExportTextReport(Path.Combine(exportsDir, "prng_report.txt"), bundle);
        ExportService.ExportAllChartsPng(
            chartsDir,
            PeriodChart,
            PairsPlotLcg,
            PairsPlotAdditive,
            PairsPlotMiddleSquare,
            BenchmarkPlot,
            _lastBenchmarks is { Count: > 0 });

        await CaptureTabScreenshotAsync(TabStats, Path.Combine(screenshotsDir, "prng_tab1_stats.png"));
        await CaptureTabScreenshotAsync(TabPeriod, Path.Combine(screenshotsDir, "prng_tab2_period.png"));
        await CaptureTabScreenshotAsync(TabPairs, Path.Combine(screenshotsDir, "prng_tab3_pairs.png"));
        await CaptureTabScreenshotAsync(TabRuns, Path.Combine(screenshotsDir, "prng_tab4_runs.png"));
        await CaptureTabScreenshotAsync(TabBenchmark, Path.Combine(screenshotsDir, "prng_tab5_benchmark.png"));

        ThemeToggleButton.IsChecked = true;
        await CaptureTabScreenshotAsync(TabBenchmark, Path.Combine(screenshotsDir, "prng_dark_theme.png"));
        ThemeToggleButton.IsChecked = false;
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
                Brush bg = Background ?? Brushes.White;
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

    private async Task RunResearchAsync()
    {
        if (!TryReadParameters(out ValidatedParameters? parameters, out string validationError))
        {
            ShowValidationError(validationError);
            return;
        }

        ClearValidationBanner();
        SetBusyState(true, "Виконується генерація послідовностей та статистичний аналіз...");

        _activeCts = new CancellationTokenSource();
        CancellationToken ct = _activeCts.Token;

        var progress = new Progress<(int Percent, string Message)>(p =>
        {
            OperationProgressBar.Value = p.Percent;
            StatusTextBlock.Text = p.Message;
        });

        try
        {
            ResearchSnapshot snapshot = await Task.Run(() => ExecuteResearch(parameters!, progress, ct), ct);
            _lastResearch = snapshot;

            BindResearchResults(snapshot);
            OperationProgressBar.Value = 100;
            StatusTextBlock.Text = $"Дослідження завершено (N = {snapshot.SampleLength:N0}, межа періоду = {snapshot.MaxPeriodSteps:N0}).";
        }
        catch (OperationCanceledException)
        {
            OperationProgressBar.Value = 0;
            StatusTextBlock.Text = "Дослідження скасовано користувачем.";
        }
        catch (Exception ex)
        {
            OperationProgressBar.Value = 0;
            ShowValidationError($"Помилка під час обчислень: {ex.Message}");
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusyState(false, StatusTextBlock.Text);
        }
    }

    private async Task RunBenchmarkAsync()
    {
        if (!TryReadParameters(out ValidatedParameters? parameters, out string validationError))
        {
            ShowValidationError(validationError);
            return;
        }

        ClearValidationBanner();
        SetBusyState(true, "Виконується замір швидкодії (10³–10⁷)...");

        _activeCts = new CancellationTokenSource();
        CancellationToken ct = _activeCts.Token;

        var progress = new Progress<BenchmarkProgress>(p =>
        {
            double pct = p.TotalSteps > 0 ? (double)p.CompletedSteps / p.TotalSteps * 100.0 : 0.0;
            OperationProgressBar.Value = pct;
            StatusTextBlock.Text = $"Бенчмарк: {p.CurrentGenerator} — {p.CurrentCount:N0} чисел ({p.CompletedSteps}/{p.TotalSteps})...";
        });

        try
        {
            var lcg = new LcgParams(parameters!.LcgSeed, parameters.LcgA, parameters.LcgC, parameters.LcgM);
            var add = new AdditiveParams(parameters.AddSeeds, parameters.AddSingleSeed, parameters.AddJ, parameters.AddK, parameters.AddM);
            var ms = new MiddleSquareParams(parameters.MsSeed, parameters.MsDigits);

            List<BenchmarkEntry> entries = await BenchmarkRunner.RunBenchmarksAsync(lcg, add, ms, BenchmarkRunner.DefaultSizes, progress, ct);
            _lastBenchmarks = entries;

            BindBenchmarkResults(entries);
            OperationProgressBar.Value = 100;
            StatusTextBlock.Text = $"Замір швидкодії (10³–10⁷) завершено ({entries.Count} вимірювань).";
            MainTabControl.SelectedItem = TabBenchmark;
        }
        catch (OperationCanceledException)
        {
            OperationProgressBar.Value = 0;
            StatusTextBlock.Text = "Бенчмарк скасовано користувачем.";
        }
        catch (Exception ex)
        {
            OperationProgressBar.Value = 0;
            ShowValidationError($"Помилка виконання бенчмарку: {ex.Message}");
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusyState(false, StatusTextBlock.Text);
        }
    }

    private static ResearchSnapshot ExecuteResearch(
        ValidatedParameters p,
        IProgress<(int Percent, string Message)> progress,
        CancellationToken ct)
    {
        progress.Report((10, "Генерація послідовностей (ЛКГ, Адитивний, Середніх квадратів)..."));
        ct.ThrowIfCancellationRequested();

        var lcgGen = new LcgGenerator(p.LcgSeed, p.LcgA, p.LcgC, p.LcgM);
        var addGen = p.AddSeeds is not null
            ? new AdditiveGenerator(p.AddSeeds, p.AddJ, p.AddK, p.AddM)
            : new AdditiveGenerator(p.AddSingleSeed, p.AddJ, p.AddK, p.AddM);
        var msGen = new MiddleSquareGenerator(p.MsSeed, p.MsDigits);

        double[] lcgSeq = new double[p.SampleLength];
        double[] addSeq = new double[p.SampleLength];
        double[] msSeq = new double[p.SampleLength];

        for (int i = 0; i < p.SampleLength; i++)
        {
            if ((i & 0xFFFF) == 0)
                ct.ThrowIfCancellationRequested();
            lcgSeq[i] = lcgGen.NextDouble();
            addSeq[i] = addGen.NextDouble();
            msSeq[i] = msGen.NextDouble();
        }

        progress.Report((35, "Обчислення статистичних характеристик та перевірка серій..."));
        ct.ThrowIfCancellationRequested();

        SequenceStatistics lcgStats = StatisticsCalculator.ComputeStatistics(lcgSeq);
        SequenceStatistics addStats = StatisticsCalculator.ComputeStatistics(addSeq);
        SequenceStatistics msStats = StatisticsCalculator.ComputeStatistics(msSeq);

        RunsTestResult lcgRuns = StatisticsCalculator.ComputeRunsTest(lcgSeq);
        RunsTestResult addRuns = StatisticsCalculator.ComputeRunsTest(addSeq);
        RunsTestResult msRuns = StatisticsCalculator.ComputeRunsTest(msSeq);

        progress.Report((55, "Побудова послідовних пар (xᵢ, xᵢ₊₁)..."));
        ct.ThrowIfCancellationRequested();

        var lcgPairs = StatisticsCalculator.BuildConsecutivePairs(lcgSeq, MaxPlottedPairs);
        var addPairs = StatisticsCalculator.BuildConsecutivePairs(addSeq, MaxPlottedPairs);
        var msPairs = StatisticsCalculator.BuildConsecutivePairs(msSeq, MaxPlottedPairs);

        progress.Report((72, "Визначення періоду внутрішнього стану (ЛКГ та Середніх квадратів)..."));
        ct.ThrowIfCancellationRequested();

        PeriodResult lcgPeriod = PeriodAnalyzer.AnalyzeLcgPeriod(p.LcgSeed, p.LcgA, p.LcgC, p.LcgM, p.MaxPeriodSteps);
        PeriodResult msPeriod = PeriodAnalyzer.AnalyzeMiddleSquarePeriod(p.MsSeed, p.MsDigits, p.MaxPeriodSteps);

        progress.Report((85, "Визначення періоду адитивного генератора та дослідження впливу параметрів ЛКГ..."));
        ct.ThrowIfCancellationRequested();

        PeriodResult addPeriod = p.AddSeeds is not null
            ? PeriodAnalyzer.AnalyzeAdditivePeriod(p.AddSeeds, p.AddJ, p.AddK, p.AddM, p.MaxPeriodSteps)
            : PeriodAnalyzer.AnalyzeAdditivePeriod(p.AddSingleSeed, p.AddJ, p.AddK, p.AddM, p.MaxPeriodSteps);

        List<ParameterImpactRow> impactRows = PeriodAnalyzer.StudyLcgParameterImpact(
            p.LcgSeed,
            PeriodAnalyzer.GetDefaultLcgParameterStudySets(),
            Math.Max(p.MaxPeriodSteps, 10_000));

        int previewCount = Math.Min(25, p.SampleLength);
        var previewRows = new List<SamplePreviewRow>(previewCount);
        for (int i = 0; i < previewCount; i++)
        {
            previewRows.Add(new SamplePreviewRow(
                Index: i,
                Lcg: lcgSeq[i].ToString("F6", CultureInfo.InvariantCulture),
                Additive: addSeq[i].ToString("F6", CultureInfo.InvariantCulture),
                MiddleSquare: msSeq[i].ToString("F6", CultureInfo.InvariantCulture)));
        }

        string paramsSummary =
            $"ЛКГ(seed={p.LcgSeed}, a={p.LcgA}, c={p.LcgC}, m={p.LcgM}); " +
            $"Адитивний(j={p.AddJ}, k={p.AddK}, m={p.AddM}); " +
            $"СередніхКв(seed={p.MsSeed}, d={p.MsDigits}); N={p.SampleLength}; МаксКроків={p.MaxPeriodSteps}";

        return new ResearchSnapshot(
            ParametersSummary: paramsSummary,
            SampleLength: p.SampleLength,
            MaxPeriodSteps: p.MaxPeriodSteps,
            PreviewRows: previewRows,
            LcgStats: lcgStats,
            AdditiveStats: addStats,
            MiddleSquareStats: msStats,
            PeriodResults: [lcgPeriod, addPeriod, msPeriod],
            ParameterImpactRows: impactRows,
            LcgRuns: lcgRuns,
            AdditiveRuns: addRuns,
            MiddleSquareRuns: msRuns,
            LcgPairs: lcgPairs,
            AdditivePairs: addPairs,
            MiddleSquarePairs: msPairs);
    }

    private void BindResearchResults(ResearchSnapshot s)
    {
        SamplePreviewGrid.ItemsSource = s.PreviewRows;

        StatisticsGrid.ItemsSource = new ComparisonRow[]
        {
            new("Обсяг вибірки (N)", s.LcgStats.Count.ToString("N0", CultureInfo.InvariantCulture), s.AdditiveStats.Count.ToString("N0", CultureInfo.InvariantCulture), s.MiddleSquareStats.Count.ToString("N0", CultureInfo.InvariantCulture)),
            new("Математичне сподівання", Fmt6(s.LcgStats.Mean), Fmt6(s.AdditiveStats.Mean), Fmt6(s.MiddleSquareStats.Mean)),
            new("Дисперсія (вибіркова)", Fmt6(s.LcgStats.Variance), Fmt6(s.AdditiveStats.Variance), Fmt6(s.MiddleSquareStats.Variance)),
            new("Середньоквадратичне відхилення (СКВ)", Fmt6(s.LcgStats.StandardDeviation), Fmt6(s.AdditiveStats.StandardDeviation), Fmt6(s.MiddleSquareStats.StandardDeviation)),
            new("Мінімум", Fmt6(s.LcgStats.Min), Fmt6(s.AdditiveStats.Min), Fmt6(s.MiddleSquareStats.Min)),
            new("Максимум", Fmt6(s.LcgStats.Max), Fmt6(s.AdditiveStats.Max), Fmt6(s.MiddleSquareStats.Max)),
            new("Медіана", Fmt6(s.LcgStats.Median), Fmt6(s.AdditiveStats.Median), Fmt6(s.MiddleSquareStats.Median)),
            new("Коефіцієнт варіації (%)", Fmt2(s.LcgStats.CoefficientOfVariationPercent), Fmt2(s.AdditiveStats.CoefficientOfVariationPercent), Fmt2(s.MiddleSquareStats.CoefficientOfVariationPercent))
        };

        PeriodGrid.ItemsSource = s.PeriodResults.Select(p => new PeriodDisplayRow(
            GeneratorName: p.GeneratorName,
            InitialValueText: p.InitialValueText,
            SequenceLength: p.SequenceLength.ToString("N0", CultureInfo.InvariantCulture),
            PeriodText: p.Period?.ToString("N0", CultureInfo.InvariantCulture) ?? $">{s.MaxPeriodSteps:N0}",
            PrePeriodText: p.PrePeriod?.ToString("N0", CultureInfo.InvariantCulture) ?? "—",
            UniqueStatesText: p.UniqueStatesBeforeRepeat.ToString("N0", CultureInfo.InvariantCulture),
            FirstRepeatText: p.FirstOutputRepeatIndex?.ToString("N0", CultureInfo.InvariantCulture) ?? "Не виявлено",
            UniqueOutputsText: p.UniqueOutputsBeforeRepeat.ToString("N0", CultureInfo.InvariantCulture),
            TheoreticalMaxText: p.TheoreticalMaxPeriodText,
            Notes: p.Notes)).ToList();

        ParameterImpactGrid.ItemsSource = s.ParameterImpactRows.Select(r => new ImpactDisplayRow(
            Label: r.Label,
            A: r.A,
            C: r.C,
            M: r.M,
            PeriodText: r.Period?.ToString("N0", CultureInfo.InvariantCulture) ?? "Перевищ.",
            UniqueStates: r.UniqueStatesBeforeRepeat.ToString("N0", CultureInfo.InvariantCulture),
            HullDobellText: r.SatisfiesHullDobell ? "Так" : "Ні",
            Conclusion: r.Conclusion)).ToList();

        RunsGrid.ItemsSource = new ComparisonRow[]
        {
            new("Кількість перевірених значень", s.LcgRuns.TotalCount.ToString("N0", CultureInfo.InvariantCulture), s.AdditiveRuns.TotalCount.ToString("N0", CultureInfo.InvariantCulture), s.MiddleSquareRuns.TotalCount.ToString("N0", CultureInfo.InvariantCulture)),
            new("Загальна кількість серій", s.LcgRuns.TotalRuns.ToString("N0", CultureInfo.InvariantCulture), s.AdditiveRuns.TotalRuns.ToString("N0", CultureInfo.InvariantCulture), s.MiddleSquareRuns.TotalRuns.ToString("N0", CultureInfo.InvariantCulture)),
            new("Середня довжина серії", Fmt4(s.LcgRuns.AverageRunLength), Fmt4(s.AdditiveRuns.AverageRunLength), Fmt4(s.MiddleSquareRuns.AverageRunLength)),
            new("Максимальна довжина серії", s.LcgRuns.MaxRunLength.ToString(CultureInfo.InvariantCulture), s.AdditiveRuns.MaxRunLength.ToString(CultureInfo.InvariantCulture), s.MiddleSquareRuns.MaxRunLength.ToString(CultureInfo.InvariantCulture)),
            new("Кількість серій нулів (x < 0.5)", s.LcgRuns.ZeroRuns.ToString("N0", CultureInfo.InvariantCulture), s.AdditiveRuns.ZeroRuns.ToString("N0", CultureInfo.InvariantCulture), s.MiddleSquareRuns.ZeroRuns.ToString("N0", CultureInfo.InvariantCulture)),
            new("Середня довжина серій нулів", Fmt4(s.LcgRuns.ZeroAverageRunLength), Fmt4(s.AdditiveRuns.ZeroAverageRunLength), Fmt4(s.MiddleSquareRuns.ZeroAverageRunLength)),
            new("Макс. довжина серій нулів", s.LcgRuns.ZeroMaxRunLength.ToString(CultureInfo.InvariantCulture), s.AdditiveRuns.ZeroMaxRunLength.ToString(CultureInfo.InvariantCulture), s.MiddleSquareRuns.ZeroMaxRunLength.ToString(CultureInfo.InvariantCulture)),
            new("Кількість серій одиниць (x ≥ 0.5)", s.LcgRuns.OneRuns.ToString("N0", CultureInfo.InvariantCulture), s.AdditiveRuns.OneRuns.ToString("N0", CultureInfo.InvariantCulture), s.MiddleSquareRuns.OneRuns.ToString("N0", CultureInfo.InvariantCulture)),
            new("Середня довжина серій одиниць", Fmt4(s.LcgRuns.OneAverageRunLength), Fmt4(s.AdditiveRuns.OneAverageRunLength), Fmt4(s.MiddleSquareRuns.OneAverageRunLength)),
            new("Макс. довжина серій одиниць", s.LcgRuns.OneMaxRunLength.ToString(CultureInfo.InvariantCulture), s.AdditiveRuns.OneMaxRunLength.ToString(CultureInfo.InvariantCulture), s.MiddleSquareRuns.OneMaxRunLength.ToString(CultureInfo.InvariantCulture))
        };

        int shownPairs = s.LcgPairs.X.Length;
        int totalPairs = Math.Max(0, s.SampleLength - 1);
        PairsInfoText.Text = shownPairs < totalPairs
            ? $"Розподіл послідовних пар (xᵢ, xᵢ₊₁) на площині [0; 1] × [0; 1] (відображено {shownPairs:N0} рівномірно відібраних пар із {totalPairs:N0})"
            : $"Розподіл послідовних пар (xᵢ, xᵢ₊₁) на площині [0; 1] × [0; 1] (усі {shownPairs:N0} пар)";

        RenderPeriodChart(s.ParameterImpactRows);
        RenderPairsPlot(PairsPlotLcg, "ЛКГ: пари (xᵢ, xᵢ₊₁)", s.LcgPairs, GetSeriesColor(0));
        RenderPairsPlot(PairsPlotAdditive, "Адитивний: пари (xᵢ, xᵢ₊₁)", s.AdditivePairs, GetSeriesColor(1));
        RenderPairsPlot(PairsPlotMiddleSquare, "Середніх квадратів: пари (xᵢ, xᵢ₊₁)", s.MiddleSquarePairs, GetSeriesColor(2));
    }

    private void BindBenchmarkResults(List<BenchmarkEntry> entries)
    {
        BenchmarkGrid.ItemsSource = entries.Select(e => new BenchmarkDisplayRow(
            CountText: e.Count.ToString("N0", CultureInfo.InvariantCulture),
            GeneratorName: e.GeneratorName,
            ElapsedMsText: e.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture),
            SpeedText: (e.NumbersPerSecond / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture),
            Note: e.ElapsedMilliseconds < 1.0 ? "Субмілісекундний запуск" : "Стабільний замір")).ToList();

        RenderBenchmarkPlot(entries);
    }

    private void InitializeEmptyPlots()
    {
        PeriodChart.Plot.Clear();
        PeriodChart.Plot.Title("Вплив параметрів ЛКГ на період");
        ApplyPlotTheme(PeriodChart, _isDarkTheme);

        PairsPlotLcg.Plot.Clear();
        PairsPlotLcg.Plot.Title("ЛКГ: пари (xᵢ, xᵢ₊₁)");
        ApplyPlotTheme(PairsPlotLcg, _isDarkTheme);

        PairsPlotAdditive.Plot.Clear();
        PairsPlotAdditive.Plot.Title("Адитивний: пари (xᵢ, xᵢ₊₁)");
        ApplyPlotTheme(PairsPlotAdditive, _isDarkTheme);

        PairsPlotMiddleSquare.Plot.Clear();
        PairsPlotMiddleSquare.Plot.Title("Середніх квадратів: пари (xᵢ, xᵢ₊₁)");
        ApplyPlotTheme(PairsPlotMiddleSquare, _isDarkTheme);

        InitializeEmptyBenchmarkPlot();
    }

    private void InitializeEmptyBenchmarkPlot()
    {
        BenchmarkPlot.Plot.Clear();
        BenchmarkPlot.Plot.Title("Швидкодія генераторів (запустіть бенчмарк 10³–10⁷)");
        BenchmarkPlot.Plot.XLabel("Кількість згенерованих чисел N");
        BenchmarkPlot.Plot.YLabel(BenchmarkLogScaleCheckBox.IsChecked == true ? "log₁₀(Час, мс)" : "Час генерації (мс)");
        ApplyPlotTheme(BenchmarkPlot, _isDarkTheme);
    }

    private void RenderPeriodChart(IReadOnlyList<ParameterImpactRow> rows)
    {
        var plot = PeriodChart.Plot;
        plot.Clear();

        double[] positions = new double[rows.Count];
        double[] values = new double[rows.Count];
        string[] labels = new string[rows.Count];

        string[] shortNames = ["Повний", "a−1 mod 4≠0", "Парний c", "c = 0", "Виродж."];
        double maxVal = 1.0;

        for (int i = 0; i < rows.Count; i++)
        {
            positions[i] = i;
            double v = rows[i].Period ?? rows[i].UniqueStatesBeforeRepeat;
            values[i] = v;
            if (v > maxVal) maxVal = v;
            labels[i] = i < shortNames.Length ? shortNames[i] : $"Набір {i + 1}";
        }

        var bars = plot.Add.Bars(positions, values);
        bars.Color = GetSeriesColor(0);

        plot.Axes.Bottom.TickGenerator = new NumericManual(positions, labels);
        plot.Axes.SetLimits(-0.6, rows.Count - 0.4, 0, maxVal * 1.15);
        plot.Title("Період ЛКГ для різних параметрів (a, c, m)");
        plot.YLabel("Довжина періоду (станів)");
        plot.HideLegend();

        ApplyPlotTheme(PeriodChart, _isDarkTheme);
    }

    private void RenderPairsPlot(WpfPlot wpfPlot, string title, (double[] X, double[] Y) pairs, ScottPlot.Color seriesColor)
    {
        var plot = wpfPlot.Plot;
        plot.Clear();

        var markers = plot.Add.Markers(pairs.X, pairs.Y, MarkerShape.FilledCircle, 2.5f, seriesColor.WithAlpha(0.7));
        markers.LegendText = "Пари (xᵢ, xᵢ₊₁)";

        plot.Axes.SetLimits(-0.02, 1.02, -0.02, 1.02);
        plot.Title(title);
        plot.XLabel("xᵢ");
        plot.YLabel("xᵢ₊₁");
        plot.HideLegend();

        ApplyPlotTheme(wpfPlot, _isDarkTheme);
    }

    private void RenderBenchmarkPlot(List<BenchmarkEntry> entries)
    {
        var plot = BenchmarkPlot.Plot;
        plot.Clear();

        bool logScale = BenchmarkLogScaleCheckBox.IsChecked == true;
        int[] orderedSizes = BenchmarkRunner.DefaultSizes;
        double[] xPositions = [1, 2, 3, 4, 5];
        string[] xLabels = ["10³", "10⁴", "10⁵", "10⁶", "10⁷"];

        (string Name, int ColorIdx)[] generators =
        [
            ("ЛКГ", 0),
            ("Адитивний", 1),
            ("Середніх квадратів", 2)
        ];

        foreach (var (name, colorIdx) in generators)
        {
            var genEntries = entries.Where(e => e.GeneratorName == name).ToList();
            if (genEntries.Count == 0)
                continue;

            var xs = new List<double>();
            var ys = new List<double>();

            for (int i = 0; i < orderedSizes.Length; i++)
            {
                BenchmarkEntry? match = genEntries.FirstOrDefault(e => e.Count == orderedSizes[i]);
                if (match is null)
                    continue;

                xs.Add(xPositions[i]);
                double ms = Math.Max(match.ElapsedMilliseconds, 0.001);
                ys.Add(logScale ? Math.Log10(ms) : match.ElapsedMilliseconds);
            }

            if (xs.Count > 0)
            {
                var scatter = plot.Add.Scatter(xs.ToArray(), ys.ToArray(), GetSeriesColor(colorIdx));
                scatter.LegendText = name;
                scatter.LineWidth = 2.2f;
                scatter.MarkerSize = 6f;
            }
        }

        plot.Axes.Bottom.TickGenerator = new NumericManual(xPositions, xLabels);
        plot.Axes.AutoScale();
        plot.Title("Залежність часу генерації від обсягу вибірки (10³–10⁷)");
        plot.XLabel("Кількість згенерованих чисел N");
        plot.YLabel(logScale ? "log₁₀(Час, мс)" : "Час генерації (мс)");
        plot.ShowLegend(Alignment.UpperLeft);

        ApplyPlotTheme(BenchmarkPlot, _isDarkTheme);
    }

    private void RefreshAllPlotThemes()
    {
        if (_lastResearch is not null)
        {
            RenderPeriodChart(_lastResearch.ParameterImpactRows);
            RenderPairsPlot(PairsPlotLcg, "ЛКГ: пари (xᵢ, xᵢ₊₁)", _lastResearch.LcgPairs, GetSeriesColor(0));
            RenderPairsPlot(PairsPlotAdditive, "Адитивний: пари (xᵢ, xᵢ₊₁)", _lastResearch.AdditivePairs, GetSeriesColor(1));
            RenderPairsPlot(PairsPlotMiddleSquare, "Середніх квадратів: пари (xᵢ, xᵢ₊₁)", _lastResearch.MiddleSquarePairs, GetSeriesColor(2));
        }
        else
        {
            ApplyPlotTheme(PeriodChart, _isDarkTheme);
            ApplyPlotTheme(PairsPlotLcg, _isDarkTheme);
            ApplyPlotTheme(PairsPlotAdditive, _isDarkTheme);
            ApplyPlotTheme(PairsPlotMiddleSquare, _isDarkTheme);
        }

        if (_lastBenchmarks is { Count: > 0 })
            RenderBenchmarkPlot(_lastBenchmarks);
        else
            ApplyPlotTheme(BenchmarkPlot, _isDarkTheme);
    }

    private ScottPlot.Color GetSeriesColor(int index) => (index, _isDarkTheme) switch
    {
        (0, false) => ScottPlot.Color.FromHex("#2563EB"),
        (0, true) => ScottPlot.Color.FromHex("#60A5FA"),
        (1, false) => ScottPlot.Color.FromHex("#059669"),
        (1, true) => ScottPlot.Color.FromHex("#34D399"),
        (2, false) => ScottPlot.Color.FromHex("#D97706"),
        _ => ScottPlot.Color.FromHex("#FBBF24")
    };

    private static void ApplyPlotTheme(WpfPlot wpfPlot, bool isDark)
    {
        var plot = wpfPlot.Plot;
        string figHex = isDark ? "#22252A" : "#FFFFFF";
        string dataHex = isDark ? "#1B1E22" : "#FAFBFD";
        string fgHex = isDark ? "#E6E8EB" : "#1F2328";
        string gridHex = isDark ? "#333842" : "#E5E8EC";
        string legBgHex = isDark ? "#2A2E34" : "#FFFFFF";
        string legBorderHex = isDark ? "#454B56" : "#D0D7DE";

        plot.FigureBackground.Color = ScottPlot.Color.FromHex(figHex);
        plot.DataBackground.Color = ScottPlot.Color.FromHex(dataHex);
        plot.Axes.Color(ScottPlot.Color.FromHex(fgHex));
        plot.Grid.MajorLineColor = ScottPlot.Color.FromHex(gridHex);
        plot.Legend.BackgroundColor = ScottPlot.Color.FromHex(legBgHex);
        plot.Legend.FontColor = ScottPlot.Color.FromHex(fgHex);
        plot.Legend.OutlineColor = ScottPlot.Color.FromHex(legBorderHex);
        plot.Font.Set("Segoe UI");
        plot.Legend.FontName = "Segoe UI";
        wpfPlot.Refresh();
    }

    private bool TryReadParameters(out ValidatedParameters? result, out string errorMessage)
    {
        result = null;
        var errors = new List<string>();

        if (!long.TryParse(LcgMTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lcgM) || lcgM <= 0)
            errors.Add("ЛКГ: модуль m має бути додатним цілим числом (> 0).");
        if (!long.TryParse(LcgATextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lcgA) || (lcgM > 0 && (lcgA < 0 || lcgA >= lcgM)))
            errors.Add("ЛКГ: множник a має бути цілим числом у межах [0, m - 1].");
        if (!long.TryParse(LcgCTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lcgC) || (lcgM > 0 && (lcgC < 0 || lcgC >= lcgM)))
            errors.Add("ЛКГ: приріст c має бути цілим числом у межах [0, m - 1].");
        if (!long.TryParse(LcgSeedTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lcgSeed) || (lcgM > 0 && (lcgSeed < 0 || lcgSeed >= lcgM)))
            errors.Add("ЛКГ: початкове значення seed має належати діапазону [0, m - 1].");

        if (!long.TryParse(AdditiveMTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long addM) || addM <= 0)
            errors.Add("Адитивний: модуль m має бути додатним цілим числом (> 0).");
        if (!int.TryParse(AdditiveJTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int addJ) || addJ <= 0)
            errors.Add("Адитивний: лаг j має бути додатним цілим числом (> 0).");
        if (!int.TryParse(AdditiveKTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int addK) || addK <= addJ || addK > 5000)
            errors.Add("Адитивний: лаг k має задовольняти умову j < k <= 5000.");

        long[]? addSeeds = null;
        long addSingleSeed = 0;
        string rawAddSeed = AdditiveSeedTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawAddSeed))
        {
            errors.Add("Адитивний: введіть початкове значення seed або список чисел через кому.");
        }
        else if (rawAddSeed.Contains(','))
        {
            string[] parts = rawAddSeed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var parsed = new List<long>(parts.Length);
            bool parseOk = true;
            foreach (string part in parts)
            {
                if (!long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out long val))
                {
                    parseOk = false;
                    break;
                }
                parsed.Add(val);
            }

            if (!parseOk)
                errors.Add("Адитивний: некоректний формат списку початкових значень (використовуйте цілі числа через кому).");
            else if (addK > 0 && parsed.Count < addK)
                errors.Add($"Адитивний: кількість значень у списку ({parsed.Count}) має бути не меншою за лаг k ({addK}).");
            else if (addM > 1 && addK > 0 && parsed.Take(addK).All(v => v % addM == 0))
                errors.Add("Адитивний: усі початкові значення не можуть дорівнювати 0 за модулем m.");
            else
                addSeeds = parsed.ToArray();
        }
        else if (!long.TryParse(rawAddSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out addSingleSeed) || addSingleSeed < 0)
        {
            errors.Add("Адитивний: початкове значення seed має бути невід'ємним цілим числом.");
        }

        int msDigits = MiddleSquareDigitsComboBox.SelectedItem is int d ? d : 0;
        if (msDigits is not (4 or 6 or 8 or 10 or 12))
            errors.Add("Середніх квадратів: оберіть парну розрядність d із {4, 6, 8, 10, 12}.");

        ulong msModulus = 1;
        for (int i = 0; i < msDigits; i++)
            msModulus *= 10;

        if (!ulong.TryParse(MiddleSquareSeedTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong msSeed) ||
            (msDigits >= 4 && msSeed >= msModulus))
        {
            errors.Add($"Середніх квадратів: seed має бути невід'ємним цілим числом меншим за 10^{msDigits}.");
        }

        if (!int.TryParse(SampleLengthTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sampleLength) ||
            sampleLength < 10 || sampleLength > 10_000_000)
        {
            errors.Add("Довжина вибірки N має бути в діапазоні [10; 10 000 000].");
        }

        if (!int.TryParse(MaxPeriodStepsTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxPeriodSteps) ||
            maxPeriodSteps < 100 || maxPeriodSteps > 2_000_000)
        {
            errors.Add("Максимальна кількість кроків періоду має бути в діапазоні [100; 2 000 000].");
        }

        if (errors.Count > 0)
        {
            errorMessage = string.Join(" ", errors);
            return false;
        }

        result = new ValidatedParameters(
            lcgSeed, lcgA, lcgC, lcgM,
            addSeeds, addSingleSeed, addJ, addK, addM,
            msSeed, msDigits,
            sampleLength, maxPeriodSteps);
        errorMessage = string.Empty;
        return true;
    }

    private void ShowValidationError(string message)
    {
        ValidationErrorText.Text = message;
        ValidationBanner.Visibility = Visibility.Visible;
        StatusTextBlock.Text = "Помилка валідації параметрів.";
    }

    private void ClearValidationBanner()
    {
        ValidationErrorText.Text = string.Empty;
        ValidationBanner.Visibility = Visibility.Collapsed;
    }

    private void SetBusyState(bool isBusy, string statusText)
    {
        RunResearchButton.IsEnabled = !isBusy;
        RunBenchmarkButton.IsEnabled = !isBusy;
        PresetComboBox.IsEnabled = !isBusy;
        ExportCsvButton.IsEnabled = !isBusy;
        ExportTxtButton.IsEnabled = !isBusy;
        ExportPngButton.IsEnabled = !isBusy;
        CancelButton.IsEnabled = isBusy;
        StatusTextBlock.Text = statusText;
    }

    private ExportService.ResearchExportBundle BuildExportBundle(ResearchSnapshot s) => new(
        ParametersSummary: s.ParametersSummary,
        SampleLength: s.SampleLength,
        MaxPeriodSteps: s.MaxPeriodSteps,
        LcgStats: s.LcgStats,
        AdditiveStats: s.AdditiveStats,
        MiddleSquareStats: s.MiddleSquareStats,
        PeriodResults: s.PeriodResults,
        ParameterImpactRows: s.ParameterImpactRows,
        LcgRuns: s.LcgRuns,
        AdditiveRuns: s.AdditiveRuns,
        MiddleSquareRuns: s.MiddleSquareRuns,
        Benchmarks: _lastBenchmarks);

    private static string Fmt6(double val) => val.ToString("F6", CultureInfo.InvariantCulture);
    private static string Fmt4(double val) => val.ToString("F4", CultureInfo.InvariantCulture);
    private static string Fmt2(double val) => val.ToString("F2", CultureInfo.InvariantCulture);

    private sealed record PresetDefinition(
        string Name,
        long LcgSeed, long LcgA, long LcgC, long LcgM,
        string AddSeed, int AddJ, int AddK, long AddM,
        ulong MsSeed, int MsDigits,
        int SampleLength, int MaxPeriodSteps);

    private sealed record ValidatedParameters(
        long LcgSeed, long LcgA, long LcgC, long LcgM,
        long[]? AddSeeds, long AddSingleSeed, int AddJ, int AddK, long AddM,
        ulong MsSeed, int MsDigits,
        int SampleLength, int MaxPeriodSteps);

    private sealed record ResearchSnapshot(
        string ParametersSummary,
        int SampleLength,
        int MaxPeriodSteps,
        List<SamplePreviewRow> PreviewRows,
        SequenceStatistics LcgStats,
        SequenceStatistics AdditiveStats,
        SequenceStatistics MiddleSquareStats,
        List<PeriodResult> PeriodResults,
        List<ParameterImpactRow> ParameterImpactRows,
        RunsTestResult LcgRuns,
        RunsTestResult AdditiveRuns,
        RunsTestResult MiddleSquareRuns,
        (double[] X, double[] Y) LcgPairs,
        (double[] X, double[] Y) AdditivePairs,
        (double[] X, double[] Y) MiddleSquarePairs);

    private sealed record SamplePreviewRow(int Index, string Lcg, string Additive, string MiddleSquare);
    private sealed record ComparisonRow(string Metric, string Lcg, string Additive, string MiddleSquare);
    private sealed record PeriodDisplayRow(
        string GeneratorName,
        string InitialValueText,
        string SequenceLength,
        string PeriodText,
        string PrePeriodText,
        string UniqueStatesText,
        string FirstRepeatText,
        string UniqueOutputsText,
        string TheoreticalMaxText,
        string Notes);
    private sealed record ImpactDisplayRow(
        string Label,
        long A,
        long C,
        long M,
        string PeriodText,
        string UniqueStates,
        string HullDobellText,
        string Conclusion);
    private sealed record BenchmarkDisplayRow(
        string CountText,
        string GeneratorName,
        string ElapsedMsText,
        string SpeedText,
        string Note);
}
