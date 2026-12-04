using System.IO;
using System.Text.Json;
using Selah.Models;

namespace Selah.Services;

public sealed class FocusSessionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Selah");

    private string MethodsPath => Path.Combine(_directory, "focus-methods.json");
    private string SessionsPath => Path.Combine(_directory, "focus-sessions.json");

    public IReadOnlyList<FocusMethod> LoadMethods()
    {
        try
        {
            if (!File.Exists(MethodsPath))
                return Array.Empty<FocusMethod>();

            return JsonSerializer.Deserialize<List<FocusMethod>>(
                File.ReadAllText(MethodsPath), JsonOptions) ?? new List<FocusMethod>();
        }
        catch
        {
            return Array.Empty<FocusMethod>();
        }
    }

    public void SaveMethods(IEnumerable<FocusMethod> methods)
    {
        Directory.CreateDirectory(_directory);
        WriteAtomically(MethodsPath, JsonSerializer.Serialize(methods, JsonOptions));
    }

    public IReadOnlyList<FocusSessionRecord> LoadSessions()
    {
        try
        {
            if (!File.Exists(SessionsPath))
                return Array.Empty<FocusSessionRecord>();

            return JsonSerializer.Deserialize<List<FocusSessionRecord>>(
                File.ReadAllText(SessionsPath), JsonOptions) ?? new List<FocusSessionRecord>();
        }
        catch
        {
            return Array.Empty<FocusSessionRecord>();
        }
    }

    public void SaveSession(FocusSessionRecord session)
    {
        var sessions = LoadSessions().ToList();
        sessions.Insert(0, session);
        Directory.CreateDirectory(_directory);
        WriteAtomically(SessionsPath, JsonSerializer.Serialize(sessions, JsonOptions));
    }

    private static void WriteAtomically(string path, string content)
    {
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, content);
        File.Move(temporaryPath, path, overwrite: true);
    }
}