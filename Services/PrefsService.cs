using System.Text.Json;
using ZedCopy.Models;

namespace ZedCopy.Services;

public static class PrefsService
{
    private static readonly string[] ValidConflictModes = ["ask", "overwrite", "skip", "newer", "smart"];
    private static readonly string[] ValidAppModes = ["copy", "delete", "speed"];
    private static readonly string[] ValidDrawerTabs = ["speed", "log"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DataFolder => Path.Combine(UpdaterService.AppFolder, "data");

    public static string GetPrefsPath() => Path.Combine(DataFolder, "prefs.json");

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

            if (string.IsNullOrWhiteSpace(prefs.ActiveMode) || !ValidAppModes.Contains(prefs.ActiveMode))
                prefs.ActiveMode = "copy";

            if (string.IsNullOrWhiteSpace(prefs.ActiveDrawerTab) || !ValidDrawerTabs.Contains(prefs.ActiveDrawerTab))
                prefs.ActiveDrawerTab = "speed";

            if (prefs.WindowWidth is < 720 or > 10000)
                prefs.WindowWidth = null;

            if (prefs.WindowHeight is < 460 or > 10000)
                prefs.WindowHeight = null;

            return prefs;
        }
        catch
        {
            return new AppPrefs();
        }
    }

    public static void Save(AppPrefs prefs)
    {
        string? tempPath = null;
        try
        {
            var path = GetPrefsPath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(prefs, JsonOptions);
            // Tulis secara atomik ke file sementara lalu pindahkan untuk mencegah korup saat multi-instance
            tempPath = $"{path}.tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
            tempPath = null;
        }
        catch
        {
            // Abaikan error penyimpanan agar tidak mengganggu alur UI
        }
        finally
        {
            if (tempPath is not null)
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
