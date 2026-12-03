using System.IO;
using System.Text.Json;
using Selah.Models;

namespace Selah.Services;

public sealed class TaskService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _storageDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Selah");

    private string StoragePath => Path.Combine(_storageDirectory, "tasks.json");

    public IReadOnlyList<TaskItem> Load()
    {
        try
        {
            if (!File.Exists(StoragePath))
                return Array.Empty<TaskItem>();

            var json = File.ReadAllText(StoragePath);
            return JsonSerializer.Deserialize<List<TaskItem>>(json, JsonOptions)
                   ?? new List<TaskItem>();
        }
        catch
        {
            // A malformed or inaccessible task file should not prevent the
            // music player from starting. Keep the current session usable.
            return Array.Empty<TaskItem>();
        }
    }

    public void Save(IEnumerable<TaskItem> tasks)
    {
        Directory.CreateDirectory(_storageDirectory);
        var json = JsonSerializer.Serialize(tasks, JsonOptions);
        var temporaryPath = StoragePath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, StoragePath, overwrite: true);
    }
}
