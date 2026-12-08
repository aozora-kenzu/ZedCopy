using Avalonia;
using ZedCopy.Models;
using ZedCopy.Services;

namespace ZedCopy;

internal sealed class Program
{
    public static StartupContext StartupContext { get; private set; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        StartupContext = ParseStartupContext(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static string NormalizeCliPath(string raw)
    {
        var s = raw.Trim().Trim('"');
        if (s.Length == 2 && s[1] == ':')
            s += "\\";
        return s;
    }

    private static StartupContext ParseStartupContext(string[] args)
    {
        if (args.Length >= 2 && string.Equals(args[0], "--paste", StringComparison.OrdinalIgnoreCase))
        {
            var dest = NormalizeCliPath(args[1]);
            var sources = Win32Interop.ReadClipboardFilePaths();
            return new StartupContext
            {
                Mode = "paste",
                Sources = sources,
                Destination = dest,
                AutoStart = sources.Count > 0 && !string.IsNullOrEmpty(dest)
            };
        }

        if (args.Length >= 2 && string.Equals(args[0], "--delete", StringComparison.OrdinalIgnoreCase))
        {
            var target = NormalizeCliPath(args[1]);
            var sources = string.IsNullOrEmpty(target) ? new List<string>() : new List<string> { target };
            return new StartupContext
            {
                Mode = "delete",
                Sources = sources,
                Destination = string.Empty,
                AutoStart = false
            };
        }

        return new StartupContext { Mode = "normal" };
    }
}
