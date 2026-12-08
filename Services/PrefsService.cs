using System.Text.Json;
using ZedCopy.Models;

namespace ZedCopy.Services;

public static class PrefsService
{
    private static readonly string[] ValidConflictModes = ["ask", "overwrite", "skip", "newer", "smart"];

    private static string GetPrefsPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "ZedCopy");
        return Path.Combine(dir, "prefs.json");
    }

    public static AppPrefs Load()
    {
        try
        {
            var path = GetPrefsPath();
            if (!File.Exists(path))
                return new AppPrefs();

            var json = File.ReadAllText(path);
            var prefs = JsonSerializer.Deserialize<AppPrefs>(json);
            if (prefs is null)
                return new AppPrefs();

            if (prefs.MtThreads is < 1 or > 128)
                prefs.MtThreads = 16;

            if (string.IsNullOrWhiteSpace(prefs.ConflictMode) || !ValidConflictModes.Contains(prefs.ConflictMode))
                prefs.ConflictMode = "ask";

            return prefs;
        }
        catch
        {
            return new AppPrefs();
        }
    }

    public static void Save(AppPrefs prefs)
    {
        try
        {
            var path = GetPrefsPath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(prefs, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Ignore storage errors
        }
    }
}
