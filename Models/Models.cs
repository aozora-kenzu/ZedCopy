namespace ZedCopy.Models;

public sealed class StartupContext
{
    public string Mode { get; set; } = "normal"; // "normal" | "paste" | "delete"
    public List<string> Sources { get; set; } = new();
    public string Destination { get; set; } = string.Empty;
    public bool AutoStart { get; set; }
}

public sealed class PathItem
{
    public string Path { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDir { get; set; }
    public bool Exists { get; set; }
}

public sealed class CopyOptions
{
    public List<string> Sources { get; set; } = new();
    public string Destination { get; set; } = string.Empty;
    public int? MtThreads { get; set; } = 16;
    public bool Restartable { get; set; } = true;
    public bool Subdirs { get; set; } = true;
    public bool Mirror { get; set; }
    public string ConflictMode { get; set; } = "smart"; // "overwrite" | "skip" | "newer" | "smart"
}

public sealed class ConflictItem
{
    public string RelPath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public long SrcSize { get; set; }
    public long DestSize { get; set; }
    public long SrcModifiedMs { get; set; }
    public long DestModifiedMs { get; set; }
    public string Status { get; set; } = "same"; // "newer_source" | "older_source" | "different" | "same"
}

public sealed class ConflictReport
{
    public long TotalConflicts { get; set; }
    public long SameCount { get; set; }
    public long NewerSrcCount { get; set; }
    public long OlderSrcCount { get; set; }
    public long DiffSizeCount { get; set; }
    public long ExistingFolders { get; set; }
    public List<ConflictItem> Samples { get; set; } = new();
}

public sealed class CopyProgress
{
    public double Percent { get; set; }
    public long DoneFiles { get; set; }
    public long TotalFiles { get; set; }
    public long DoneBytes { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedMbs { get; set; }
    public double AvgSpeedMbs { get; set; }
    public string CurrentFile { get; set; } = string.Empty;
}

public sealed class RobocopyDone
{
    public int ExitCode { get; set; }
    public long DoneFiles { get; set; }
    public long TotalFiles { get; set; }
    public long DoneBytes { get; set; }
    public long ErrorCount { get; set; }
    public bool Cancelled { get; set; }
}

public sealed class DeleteProgress
{
    public double Percent { get; set; }
    public long DeletedItems { get; set; }
    public long TotalItems { get; set; }
    public double SpeedItemsSec { get; set; }
    public double AvgItemsSec { get; set; }
    public string CurrentPath { get; set; } = string.Empty;
}

public sealed class DeleteSummary
{
    public List<string> DeletedPaths { get; set; } = new();
    public List<string> SkippedPaths { get; set; } = new();
    public List<string> FailedPaths { get; set; } = new();
    public bool Cancelled { get; set; }
}

public sealed class ContextMenuStatus
{
    public bool PasteEnabled { get; set; }
    public bool DeleteEnabled { get; set; }
    public string? RegisteredExe { get; set; }
    public string CurrentExe { get; set; } = string.Empty;
    public bool PathMismatch { get; set; }
}

public sealed class UpdateCheckResult
{
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public bool UpdateAvailable { get; set; }
    public string? DownloadUrl { get; set; }
    public string? AssetName { get; set; }
    public string? Sha256Url { get; set; }
    public string ReleaseUrl { get; set; } = string.Empty;
    public string? ReleaseNotes { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class AppPrefs
{
    public int? MtThreads { get; set; } = 16;
    public bool FlagZ { get; set; } = true;
    public bool FlagE { get; set; } = true;
    public bool MiniAutoClose { get; set; }
    public string ConflictMode { get; set; } = "ask";

    // Window & workspace state restoration
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public bool WindowMaximized { get; set; }
    public string ActiveMode { get; set; } = "copy";
    public bool DrawerCollapsed { get; set; }
    public string ActiveDrawerTab { get; set; } = "speed";
    public bool SpeedStandardProfile { get; set; }
}

public sealed class SpeedTestMeta
{
    public string ClientIp { get; set; } = "—";
    public string Isp { get; set; } = "—";
    public string Location { get; set; } = "—";
    public string ServerColo { get; set; } = "Cloudflare Edge";
}

public sealed class SpeedTestProgress
{
    public string Phase { get; set; } = "ping"; // "meta" | "ping" | "download" | "upload"
    public double Percent { get; set; }
    public double? PingMs { get; set; }
    public double? JitterMs { get; set; }
    public double? DownloadMbps { get; set; }
    public double? UploadMbps { get; set; }
    public double InstantMbps { get; set; }
    public double AvgMbps { get; set; }
    public string StatusText { get; set; } = string.Empty;
}

public sealed class SpeedTestResult
{
    public double PingMs { get; set; }
    public double JitterMs { get; set; }
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double PeakDownloadMbps { get; set; }
    public double PeakUploadMbps { get; set; }
    public long DownloadedBytes { get; set; }
    public long UploadedBytes { get; set; }
    public SpeedTestMeta Meta { get; set; } = new();
    public bool Cancelled { get; set; }
    public string? ErrorMessage { get; set; }
}
