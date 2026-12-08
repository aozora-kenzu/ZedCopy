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
    public List<string> FailedPaths { get; set; } = new();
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
}
