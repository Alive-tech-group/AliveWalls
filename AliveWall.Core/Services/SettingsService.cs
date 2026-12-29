using System.Text.Json;
using System.Text.Json.Serialization;
using AliveWall.Core.Models;

namespace AliveWall.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string AppDataDirectory { get; }
    public string SettingsPath { get; }
    public AppSettings Current { get; private set; } = new();

    public SettingsService(string? baseDirectory = null)
    {
        AppDataDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AliveWall");
        Directory.CreateDirectory(AppDataDirectory);
        SettingsPath = Path.Combine(AppDataDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Current = loaded;
                    return Current;
                }
            }
        }
        catch
        {
            // Fall back to defaults if corrupted
        }

        Current = new AppSettings();
        return Current;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch
        {
            // Non-fatal
        }
    }

    public string GetLibraryDirectory()
    {
        if (!string.IsNullOrWhiteSpace(Current.CustomLibraryPath) && Directory.Exists(Current.CustomLibraryPath))
            return Current.CustomLibraryPath;
        var dir = Path.Combine(AppDataDirectory, "Library");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
