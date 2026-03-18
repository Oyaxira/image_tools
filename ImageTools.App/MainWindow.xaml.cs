using ImageTools.App.Services;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ImageTools.App;

public partial class MainWindow : Window
{
    private readonly AppSettingsService _appSettingsService = new();
    private readonly ImageProcessingService _imageProcessingService = new();
    private IReadOnlyList<string> _scannedFiles = Array.Empty<string>();
    private CancellationTokenSource? _processingCancellationTokenSource;

    public MainWindow()
    {
        InitializeComponent();
        Closing += MainWindow_Closing;
        RestoreSettings();
        UpdateSummary();
    }

    private async void ThumbnailButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetSettings(out var settings))
        {
            return;
        }

        if (!TryRefreshScannedFilesBeforeProcessing())
        {
            return;
        }

        var targetFiles = _imageProcessingService.FilterThumbnailTargetFiles(
            FilterFiles(_scannedFiles, settings.ThumbnailExcludeRegex),
            settings.SkipExisting);
        if (targetFiles.Count == 0)
        {
            AddLog("缩略图任务没有可处理文件，可能已被过滤规则排除，或因跳过已存在输出而无需处理。", isError: true);
            return;
        }

        await RunProcessingAsync(
            "缩略图任务",
            settings.ThumbnailExcludePattern,
            targetFiles.Count,
            progress => _imageProcessingService.GenerateThumbnailsAsync(
                targetFiles,
                settings.ThumbnailSize,
                settings.SkipExisting,
                progress,
                _processingCancellationTokenSource!.Token));
    }

    private async void FormatButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetSettings(out var settings))
        {
            return;
        }

        if (!TryRefreshScannedFilesBeforeProcessing())
        {
            return;
        }

        var targetFiles = _imageProcessingService.FilterFormatTargetFiles(
            FilterFiles(_scannedFiles, settings.FormatExcludeRegex),
            settings.SkipExisting);
        if (targetFiles.Count == 0)
        {
            AddLog("AVIF / WebP 任务没有可处理源文件，可能已被过滤规则排除，或目录内只剩 avif/webp 成品。", isError: true);
            return;
        }

        await RunProcessingAsync(
            "AVIF / WebP 任务",
            settings.FormatExcludePattern,
            targetFiles.Count,
            progress => _imageProcessingService.GenerateFormatsAsync(
                targetFiles,
                settings.AvifQuality,
                settings.WebpQuality,
                settings.SkipExisting,
                progress,
                _processingCancellationTokenSource!.Token));
    }

    private void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "选择要处理的图片文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            SetFolder(dialog.SelectedPath);
        }
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void CloseSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsOverlay.Visibility = Visibility.Collapsed;
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseSettingsValues(out _, showFolderValidation: false))
        {
            return;
        }

        PersistCurrentSettings();
        SettingsOverlay.Visibility = Visibility.Collapsed;
        FooterTextBlock.Text = "设置已保存";
        AddLog("设置已保存，下次启动会自动恢复。", prepend: true);

        if (HasFolderSelection())
        {
            ScanSelectedFolder(writeLog: false);
        }
        else
        {
            UpdateSummary();
        }
    }

    private void RestoreDefaultsButton_Click(object sender, RoutedEventArgs e)
    {
        ApplySettingsToInputs(AppSettings.Default);
        FooterTextBlock.Text = "已恢复默认，等待保存";
        AddLog("设置项已恢复为默认值，点击“保存设置”后生效。", prepend: true);
    }

    private void RescanButton_Click(object sender, RoutedEventArgs e)
    {
        if (!HasFolderSelection())
        {
            AddLog("请先选择一个文件夹。", isError: true);
            return;
        }

        ScanSelectedFolder();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _processingCancellationTokenSource?.Cancel();
        AddLog("已请求停止当前任务。", isError: true);
    }

    private async Task RunProcessingAsync(
        string operationName,
        string excludePattern,
        int targetFileCount,
        Func<IProgress<ProcessingUpdate>, Task<ProcessingSummary>> operation)
    {
        if (targetFileCount == 0)
        {
            AddLog("当前目录没有可处理的静态图片。", isError: true);
            return;
        }

        SetBusyState(true, $"{operationName}进行中...");
        ResetCounters(targetFileCount);

        _processingCancellationTokenSource = new CancellationTokenSource();
        var progress = new Progress<ProcessingUpdate>(update =>
        {
            var percentage = update.TotalCount == 0 ? 0 : update.CompletedCount * 100d / update.TotalCount;
            ProgressBar.Value = percentage;
            PendingCountTextBlock.Text = Math.Max(0, update.TotalCount - update.CompletedCount).ToString();
            SuccessCountTextBlock.Text = update.SuccessCount.ToString();
            FailureCountTextBlock.Text = update.FailureOrSkippedCount.ToString();
            StatusTextBlock.Text = $"{update.CompletedCount}/{update.TotalCount} - {update.LatestMessage}";
            FooterTextBlock.Text = $"处理中 {update.CompletedCount}/{update.TotalCount}";

            if (!string.IsNullOrWhiteSpace(update.LatestMessage))
            {
                AddLog(update.LatestMessage, prepend: true);
            }
        });

        try
        {
            var summary = await operation(progress);
            StatusTextBlock.Text = $"{operationName}完成。成功 {summary.SuccessCount}，失败/跳过 {summary.FailureOrSkippedCount}。";
            FooterTextBlock.Text = "完成";
            if (!string.IsNullOrWhiteSpace(excludePattern))
            {
                AddLog($"{operationName}使用过滤正则: {excludePattern}", prepend: true);
            }
            AddLog(StatusTextBlock.Text, prepend: true);
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = $"{operationName}已取消。";
            FooterTextBlock.Text = "已取消";
            AddLog(StatusTextBlock.Text, isError: true, prepend: true);
        }
        finally
        {
            _processingCancellationTokenSource.Dispose();
            _processingCancellationTokenSource = null;
            SetBusyState(false, "等待任务开始。");
        }
    }

    private bool TryGetSettings(out ProcessingSettings settings)
    {
        return TryParseSettingsValues(out settings, showFolderValidation: true);
    }

    private bool TryParseSettingsValues(out ProcessingSettings settings, bool showFolderValidation)
    {
        settings = default;

        if (showFolderValidation && !HasFolderSelection())
        {
            AddLog("请先选择一个文件夹。", isError: true);
            return false;
        }

        if (!int.TryParse(ThumbnailSizeTextBox.Text, out var thumbnailSize) || thumbnailSize < 8 || thumbnailSize > 4096)
        {
            AddLog("缩略图最长边请输入 8 到 4096 之间的整数。", isError: true);
            return false;
        }

        if (!int.TryParse(AvifQualityTextBox.Text, out var avifQuality) || avifQuality < 1 || avifQuality > 100)
        {
            AddLog("AVIF 质量请输入 1 到 100 之间的整数。", isError: true);
            return false;
        }

        if (!int.TryParse(WebpQualityTextBox.Text, out var webpQuality) || webpQuality < 1 || webpQuality > 100)
        {
            AddLog("WebP 质量请输入 1 到 100 之间的整数。", isError: true);
            return false;
        }

        var thumbnailExcludePattern = ThumbnailExcludePatternTextBox.Text.Trim();
        var formatExcludePattern = FormatExcludePatternTextBox.Text.Trim();

        if (!TryCreateRegex(thumbnailExcludePattern, "缩略图过滤正则", out var thumbnailExcludeRegex))
        {
            return false;
        }

        if (!TryCreateRegex(formatExcludePattern, "AVIF / WebP 过滤正则", out var formatExcludeRegex))
        {
            return false;
        }

        settings = new ProcessingSettings(
            thumbnailSize,
            avifQuality,
            webpQuality,
            thumbnailExcludePattern,
            formatExcludePattern,
            thumbnailExcludeRegex,
            formatExcludeRegex,
            SkipExistingCheckBox.IsChecked == true);

        return true;
    }

    private IReadOnlyList<string> FilterFiles(IReadOnlyList<string> inputFiles, Regex? excludeRegex)
    {
        if (excludeRegex is null)
        {
            return inputFiles;
        }

        var rootPath = SelectedFolderTextBlock.Text;
        if (!Directory.Exists(rootPath))
        {
            return inputFiles;
        }

        return inputFiles
            .Where(file => !excludeRegex.IsMatch(GetRelativeMatchPath(rootPath, file)))
            .ToArray();
    }

    private static string GetRelativeMatchPath(string rootPath, string filePath)
    {
        var relativePath = Path.GetRelativePath(rootPath, filePath);
        return relativePath.Replace('\\', '/');
    }

    private bool TryCreateRegex(string pattern, string label, out Regex? regex)
    {
        regex = null;

        if (string.IsNullOrWhiteSpace(pattern))
        {
            return true;
        }

        try
        {
            regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
            return true;
        }
        catch (ArgumentException exception)
        {
            AddLog($"{label}无效：{exception.Message}", isError: true);
            return false;
        }
    }

    private void SetFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            AddLog("选择的文件夹不存在。", isError: true);
            return;
        }

        SelectedFolderTextBlock.Text = folderPath;
        ScanSelectedFolder();
    }

    private void ScanSelectedFolder(bool writeLog = true)
    {
        try
        {
            _scannedFiles = _imageProcessingService.ScanFiles(
                SelectedFolderTextBlock.Text,
                IncludeSubfoldersCheckBox.IsChecked == true);

            UpdateSummary();
            if (writeLog)
            {
                var previewCounts = GetPreviewCounts();
                AddLog($"扫描完成：静态图片 {_scannedFiles.Count} 个，缩略图待处理 {previewCounts.ThumbnailPendingCount} 个，格式转换待处理 {previewCounts.FormatPendingCount} 个。", prepend: true);
            }
        }
        catch (Exception exception)
        {
            AddLog($"扫描失败：{exception.Message}", isError: true);
        }
    }

    private bool TryRefreshScannedFilesBeforeProcessing()
    {
        if (!HasFolderSelection())
        {
            AddLog("请先选择一个文件夹。", isError: true);
            return false;
        }

        try
        {
            _scannedFiles = _imageProcessingService.ScanFiles(
                SelectedFolderTextBlock.Text,
                IncludeSubfoldersCheckBox.IsChecked == true);

            UpdateSummary();
            var previewCounts = GetPreviewCounts();
            AddLog($"执行前已刷新文件列表：静态图片 {_scannedFiles.Count} 个，缩略图待处理 {previewCounts.ThumbnailPendingCount} 个，格式转换待处理 {previewCounts.FormatPendingCount} 个。", prepend: true);
            return true;
        }
        catch (Exception exception)
        {
            AddLog($"执行前刷新失败：{exception.Message}", isError: true);
            return false;
        }
    }

    private void UpdateSummary()
    {
        SummaryTextBlock.Text = _scannedFiles.Count == 0
            ? "请选择一个文件夹开始。"
            : BuildSummaryText();

        PendingCountTextBlock.Text = _scannedFiles.Count == 0
            ? "0"
            : GetPreviewCounts().ThumbnailPendingCount.ToString();
        SuccessCountTextBlock.Text = "0";
        FailureCountTextBlock.Text = "0";
        ProgressBar.Value = 0;
    }

    private string BuildSummaryText()
    {
        var previewCounts = GetPreviewCounts();
        return $"已扫描 {_scannedFiles.Count} 个静态图片文件。缩略图待处理 {previewCounts.ThumbnailPendingCount} 个，格式转换待处理 {previewCounts.FormatPendingCount} 个。";
    }

    private PreviewCounts GetPreviewCounts()
    {
        var thumbnailRegex = CreatePreviewRegex(ThumbnailExcludePatternTextBox.Text);
        var formatRegex = CreatePreviewRegex(FormatExcludePatternTextBox.Text);
        var skipExisting = SkipExistingCheckBox.IsChecked == true;

        var thumbnailPendingCount = _imageProcessingService.FilterThumbnailTargetFiles(
            FilterFiles(_scannedFiles, thumbnailRegex),
            skipExisting).Count;

        var formatPendingCount = _imageProcessingService.FilterFormatTargetFiles(
            FilterFiles(_scannedFiles, formatRegex),
            skipExisting).Count;

        return new PreviewCounts(thumbnailPendingCount, formatPendingCount);
    }

    private static Regex? CreatePreviewRegex(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            return new Regex(pattern.Trim(), RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void ResetCounters(int pendingCount)
    {
        PendingCountTextBlock.Text = pendingCount.ToString();
        SuccessCountTextBlock.Text = "0";
        FailureCountTextBlock.Text = "0";
        ProgressBar.Value = 0;
    }

    private bool HasFolderSelection()
    {
        return Directory.Exists(SelectedFolderTextBlock.Text);
    }

    private void SetBusyState(bool isBusy, string status)
    {
        ThumbnailButton.IsEnabled = !isBusy;
        FormatButton.IsEnabled = !isBusy;
        BrowseFolderButton.IsEnabled = !isBusy;
        RescanButton.IsEnabled = !isBusy;
        OpenSettingsButton.IsEnabled = !isBusy;
        StopButton.IsEnabled = isBusy;
        IncludeSubfoldersCheckBox.IsEnabled = !isBusy;
        SkipExistingCheckBox.IsEnabled = !isBusy;
        ThumbnailSizeTextBox.IsEnabled = !isBusy;
        AvifQualityTextBox.IsEnabled = !isBusy;
        WebpQualityTextBox.IsEnabled = !isBusy;
        ThumbnailExcludePatternTextBox.IsEnabled = !isBusy;
        FormatExcludePatternTextBox.IsEnabled = !isBusy;
        StatusTextBlock.Text = status;
        FooterTextBlock.Text = isBusy ? "处理中" : "空闲";
    }

    private void AddLog(string message, bool isError = false, bool prepend = false)
    {
        var prefix = isError ? "[!]" : "[+]";
        var line = $"{DateTime.Now:HH:mm:ss} {prefix} {message}";

        if (prepend)
        {
            LogListBox.Items.Insert(0, line);
            return;
        }

        LogListBox.Items.Add(line);
    }

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            return;
        }

        var entries = (string[])e.Data.GetData(System.Windows.DataFormats.FileDrop);
        var folder = entries.FirstOrDefault(Directory.Exists);

        if (folder is null)
        {
            AddLog("拖入内容里没有文件夹。", isError: true);
            return;
        }

        SetFolder(folder);
    }

    private void RestoreSettings()
    {
        var settings = _appSettingsService.Load();

        ApplySettingsToInputs(settings);

        if (!string.IsNullOrWhiteSpace(settings.LastFolderPath) && Directory.Exists(settings.LastFolderPath))
        {
            SelectedFolderTextBlock.Text = settings.LastFolderPath;
            ScanSelectedFolder(writeLog: false);
            FooterTextBlock.Text = "已恢复上次配置";
            return;
        }

        SelectedFolderTextBlock.Text = "尚未选择文件夹";
    }

    private void ApplySettingsToInputs(AppSettings settings)
    {
        ThumbnailSizeTextBox.Text = settings.ThumbnailSize;
        AvifQualityTextBox.Text = settings.AvifQuality;
        WebpQualityTextBox.Text = settings.WebpQuality;
        ThumbnailExcludePatternTextBox.Text = settings.ThumbnailExcludePattern;
        FormatExcludePatternTextBox.Text = settings.FormatExcludePattern;
        IncludeSubfoldersCheckBox.IsChecked = settings.IncludeSubfolders;
        SkipExistingCheckBox.IsChecked = settings.SkipExisting;
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        PersistCurrentSettings();
    }

    private void PersistCurrentSettings()
    {
        _appSettingsService.Save(new AppSettings(
            ThumbnailSizeTextBox.Text,
            AvifQualityTextBox.Text,
            WebpQualityTextBox.Text,
            ThumbnailExcludePatternTextBox.Text.Trim(),
            FormatExcludePatternTextBox.Text.Trim(),
            IncludeSubfoldersCheckBox.IsChecked == true,
            SkipExistingCheckBox.IsChecked == true,
            HasFolderSelection() ? SelectedFolderTextBlock.Text : string.Empty));
    }

    private readonly record struct ProcessingSettings(
        int ThumbnailSize,
        int AvifQuality,
        int WebpQuality,
        string ThumbnailExcludePattern,
        string FormatExcludePattern,
        Regex? ThumbnailExcludeRegex,
        Regex? FormatExcludeRegex,
        bool SkipExisting);

    private readonly record struct PreviewCounts(
        int ThumbnailPendingCount,
        int FormatPendingCount);
}
