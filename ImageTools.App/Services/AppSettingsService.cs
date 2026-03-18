using System.IO;
using System.Text.Json;

namespace ImageTools.App.Services;

internal sealed class AppSettingsService
{
    public const string DefaultThumbnailExcludePattern = "(?:index|banner)|_proc\\.[^/]+$";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;

    public AppSettingsService()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageTools");
        _settingsFilePath = Path.Combine(directory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return AppSettings.Default;
            }

            var json = File.ReadAllText(_settingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? AppSettings.Default;
        }
        catch
        {
            return AppSettings.Default;
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsFilePath, json);
    }
}

internal sealed record AppSettings(
    string ThumbnailSize,
    string AvifQuality,
    string WebpQuality,
    string ThumbnailExcludePattern,
    string FormatExcludePattern,
    bool IncludeSubfolders,
    bool SkipExisting,
    string LastFolderPath)
{
    public static AppSettings Default { get; } = new(
        "512",
        "55",
        "82",
    AppSettingsService.DefaultThumbnailExcludePattern,
        string.Empty,
        false,
        true,
        string.Empty);
}