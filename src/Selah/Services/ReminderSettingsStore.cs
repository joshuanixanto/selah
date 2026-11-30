using System.IO;
using System.Text.Json;
using Selah.Models;

namespace Selah.Services;

/// <summary>
/// Loads and saves reminder preferences and reading streak in the user's local AppData.
/// </summary>
public sealed class ReminderSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Selah",
        "reminders.json");

    public ReminderSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return new ReminderSettings();
            var settings = JsonSerializer.Deserialize<ReminderSettings>(
                File.ReadAllText(_settingsPath), JsonOptions);
            return settings ?? new ReminderSettings();
        }
        catch (IOException) { return new ReminderSettings(); }
        catch (JsonException) { return new ReminderSettings(); }
        catch (UnauthorizedAccessException) { return new ReminderSettings(); }
    }

    public bool Save(ReminderSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions));
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
