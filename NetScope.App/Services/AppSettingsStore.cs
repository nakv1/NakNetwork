using System.IO;
using System.Text.Json;

namespace NetScope.App.Services;

public sealed class AppSettings
{
    public string Theme { get; set; } = "dark";          // "dark" | "light"
    public string Palette { get; set; } = "champagne";   // "champagne" | "emerald" | "mono"
    public string Mode { get; set; } = "simple";         // "simple" | "engineer"
    public string Language { get; set; } = "ru";         // "ru" | "en"
    public bool SmartHomeNoDfs { get; set; } = true;
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _storageDirectory;
    private readonly string _settingsPath;

    public AppSettingsStore(string? storageDirectory = null)
    {
        _storageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetScope")
            : storageDirectory;
        _settingsPath = Path.Combine(_storageDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
            return new AppSettings();

        try
        {
            string json = File.ReadAllText(_settingsPath);
            var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Normalize(parsed ?? new AppSettings());
        }
        catch
        {
            return new AppSettings();
        }
    }

    public AppSettings Save(AppSettings settings)
    {
        var clean = Normalize(settings);
        Directory.CreateDirectory(_storageDirectory);
        string tmp = _settingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(clean, JsonOptions));
        File.Move(tmp, _settingsPath, overwrite: true);
        return clean;
    }

    private static AppSettings Normalize(AppSettings s) => new()
    {
        Theme = string.Equals(s.Theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark",
        Palette = s.Palette?.ToLowerInvariant() switch
        {
            "emerald" => "emerald",
            "mono" => "mono",
            _ => "champagne"
        },
        Mode = string.Equals(s.Mode, "engineer", StringComparison.OrdinalIgnoreCase) ? "engineer" : "simple",
        Language = string.Equals(s.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru",
        SmartHomeNoDfs = s.SmartHomeNoDfs
    };
}
