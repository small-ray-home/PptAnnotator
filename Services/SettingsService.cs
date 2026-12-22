using System.IO;
using System.Text.Json;
using PptAnnotator.Models;

namespace PptAnnotator.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string SettingsPath { get; }

    public AppSettings Current { get; private set; } = new();

    public event Action<AppSettings>? SettingsChanged;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "PptAnnotator");
        Directory.CreateDirectory(dir);
        SettingsPath = Path.Combine(dir, "settings.json");
        Load();
    }

    public void Load()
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
                    return;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is corrupted.
        }

        Current = new AppSettings();
    }

    public void Save(AppSettings updated)
    {
        Current = updated.Clone();
        try
        {
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors on read-only environments.
        }

        SettingsChanged?.Invoke(Current);
    }

    public void SaveCurrent()
    {
        Save(Current);
    }
}
