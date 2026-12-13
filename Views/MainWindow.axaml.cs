using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ZedCopy.Controls;
using ZedCopy.Models;
using ZedCopy.Services;

namespace ZedCopy.Views;

public sealed partial class MainWindow : Window
{
    private const int MaxLogLines = 600;
    private const int MaxSpeedHistoryRows = 50;

    private readonly StartupContext _startupContext;
    private readonly List<PathItem> _sourceItems = new();
    private readonly List<PathItem> _deleteItems = new();
    private readonly List<string> _logLines = new(MaxLogLines + 64);

    private string _activeMode = "copy"; // "copy" | "delete" | "speed"
    private bool _isMiniMode;
    private string _miniViewType = "none"; // "none" | "copy" | "delete"
    private string _activeDrawerTab = "speed"; // "speed" | "log"
    private bool _drawerCollapsed;

    private int? _mtThreads = 16;
    private string _conflictMode = "ask";
    private string _destPath = string.Empty;
    private bool _speedStandardProfile;

    // Saved Full-UI window geometry & state
    private double _savedNormalWidth = 920;
    private double _savedNormalHeight = 610;
    private int? _savedNormalX;
    private int? _savedNormalY;
    private bool _savedMaximized;
    private bool _isInitializing = true;

    private bool _isRunning;
    private bool _isCheckingConflicts;
    private bool _isDeleting;
    private bool _isTestingSpeed;
    private bool _isCheckingUpdate;
    private bool _isApplyingUpdate;
    private int _droppedLogLines;

    private CancellationTokenSource? _copyCts;
    private CancellationTokenSource? _deleteCts;
    private CancellationTokenSource? _speedCts;
    private bool IsAnyOperationActive => _isRunning || _isCheckingConflicts || _isDeleting || _isTestingSpeed;
    private CancellationTokenSource? _miniAutoCloseCts;
    private TaskCompletionSource<string?>? _conflictTcs;
    private UpdateCheckResult? _pendingUpdate;
    private SpeedTestResult? _lastSpeedResult;

    private static readonly Regex SummarySpeedRegex = new(@"([0-9.,]+)\s*MegaBytes/min", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public MainWindow() : this(new StartupContext()) { }

    public MainWindow(StartupContext startupContext)
    {
        _startupContext = startupContext;
        InitializeComponent();

        // Avalonia 12.2 native frameless chrome without system titlebar buttons
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);
        TryLoadWindowIcon();

        WireDragDrop();
        KeyDown += MainWindow_KeyDown;
        Opened += MainWindow_Opened;
        Closing += MainWindow_Closing;
        SizeChanged += MainWindow_SizeChanged;
        PositionChanged += MainWindow_PositionChanged;

        LoadPreferences();
        InitAppMetadata();
        ApplyInitialStartupMode();
        _isInitializing = false;
    }

    private void TryLoadWindowIcon()
    {
        try
        {
            var uri = new Uri("avares://ZedCopy/Assets/icon.ico");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                Icon = new WindowIcon(stream);
            }
        }
        catch
        {
            // Optional embedded asset
        }
    }

    private void WireDragDrop()
    {
        PaneSource.AddHandler(DragDrop.DragOverEvent, (s, e) => OnPaneDragOver(PaneSource, e, "#1461afef"));
        PaneSource.AddHandler(DragDrop.DragLeaveEvent, (s, e) => PaneSource.Background = Brushes.Transparent);
        PaneSource.AddHandler(DragDrop.DropEvent, OnSourceDrop);

        PaneDest.AddHandler(DragDrop.DragOverEvent, (s, e) => OnPaneDragOver(PaneDest, e, "#1498c379"));
        PaneDest.AddHandler(DragDrop.DragLeaveEvent, (s, e) => PaneDest.Background = Brushes.Transparent);
        PaneDest.AddHandler(DragDrop.DropEvent, OnDestDrop);

        PaneDelete.AddHandler(DragDrop.DragOverEvent, (s, e) => OnPaneDragOver(PaneDelete, e, "#17e06c75"));
        PaneDelete.AddHandler(DragDrop.DragLeaveEvent, (s, e) => PaneDelete.Background = SolidColorBrush.Parse("#1e2025"));
        PaneDelete.AddHandler(DragDrop.DropEvent, OnDeleteDrop);
    }

    private static void OnPaneDragOver(Border pane, DragEventArgs e, string highlightHex)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files is not null && files.Length > 0)
        {
            e.DragEffects = DragDropEffects.Copy;
            pane.Background = SolidColorBrush.Parse(highlightHex);
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
    }

    private static List<string> ExtractDroppedPaths(DragEventArgs e)
    {
        var result = new List<string>();
        var files = e.DataTransfer.TryGetFiles();
        if (files is null)
            return result;

        foreach (var item in files)
        {
            var local = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(local))
                result.Add(local);
        }
        return result;
    }

    private void OnSourceDrop(object? sender, DragEventArgs e)
    {
        PaneSource.Background = Brushes.Transparent;
        var paths = ExtractDroppedPaths(e);
        if (paths.Count > 0)
            AddSourcePaths(paths);
    }

    private void OnDestDrop(object? sender, DragEventArgs e)
    {
        PaneDest.Background = Brushes.Transparent;
        var paths = ExtractDroppedPaths(e);
        if (paths.Count > 0)
            SetDestination(ResolveDirectory(paths[0]));
    }

    private void OnDeleteDrop(object? sender, DragEventArgs e)
    {
        PaneDelete.Background = SolidColorBrush.Parse("#1e2025");
        var paths = ExtractDroppedPaths(e);
        if (paths.Count > 0)
            AddDeletePaths(paths);
    }

    private void InitAppMetadata()
    {
        var ver = $"v{UpdaterService.CurrentVersion}";
        AboutVersionPill.Text = ver;
        AboutMetaVersion.Text = ver;
        AboutMetaRepo.Text = UpdaterService.GitHubUrl;
        AboutUpdateStatus.Text = $"ZedCopy {ver} is up to date";
        AboutAppFolder.Text = UpdaterService.AppFolder;
        RefreshContextMenuStatus(updateCheckboxes: false);
    }

    private void ApplyInitialStartupMode()
    {
        if (_startupContext.Mode == "paste")
        {
            if (!string.IsNullOrEmpty(_startupContext.Destination))
                SetDestination(_startupContext.Destination);
            if (_startupContext.Sources.Count > 0)
                AddSourcePaths(_startupContext.Sources);
            EnterMiniCopyMode();
        }
        else if (_startupContext.Mode == "delete")
        {
            SwitchMode("delete");
            if (_startupContext.Sources.Count > 0)
                AddDeletePaths(_startupContext.Sources);
            EnterMiniDeleteMode();
        }
        else
        {
            RestoreFullWindowState();
        }
    }

    private void RestoreFullWindowState()
    {
        Width = Math.Max(MinWidth, _savedNormalWidth);
        Height = Math.Max(MinHeight, _savedNormalHeight);

        if (_savedNormalX.HasValue && _savedNormalY.HasValue && IsPositionOnAnyScreen(_savedNormalX.Value, _savedNormalY.Value))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(_savedNormalX.Value, _savedNormalY.Value);
        }

        if (_savedMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private bool IsPositionOnAnyScreen(int x, int y)
    {
        try
        {
            var probe = new PixelPoint(x + 60, y + 30);
            foreach (var screen in Screens.All)
            {
                if (screen.WorkingArea.Contains(probe))
                    return true;
            }
        }
        catch
        {
            // Fall back to CenterScreen if screens cannot be queried
        }
        return false;
    }

    private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_isInitializing || _isMiniMode) return;
        if (WindowState == WindowState.Normal && e.NewSize.Width >= MinWidth && e.NewSize.Height >= MinHeight)
        {
            _savedNormalWidth = e.NewSize.Width;
            _savedNormalHeight = e.NewSize.Height;
        }
    }

    private void MainWindow_PositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (_isInitializing || _isMiniMode) return;
        if (WindowState == WindowState.Normal)
        {
            _savedNormalX = e.Point.X;
            _savedNormalY = e.Point.Y;
        }
    }

    private void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        // Pastikan proses anak (robocopy.exe), penghapusan, speed test, dan modal konflik berhenti bersih saat keluar
        _copyCts?.Cancel();
        _deleteCts?.Cancel();
        _speedCts?.Cancel();
        _conflictTcs?.TrySetResult(null);
        CancelMiniAutoClose();

        if (!_isMiniMode)
        {
            if (WindowState == WindowState.Maximized)
            {
                _savedMaximized = true;
            }
            else if (WindowState == WindowState.Normal)
            {
                _savedMaximized = false;
                if (ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight)
                {
                    _savedNormalWidth = ClientSize.Width;
                    _savedNormalHeight = ClientSize.Height;
                }
                _savedNormalX = Position.X;
                _savedNormalY = Position.Y;
            }
        }

        SavePreferences();
    }

    private async void MainWindow_Opened(object? sender, EventArgs e)
    {
        try
        {
            if (!_isMiniMode)
            {
                // Validasi ulang koordinat layar setelah window terbuka (beberapa konfigurasi multi-monitor belum siap di konstruktor)
                if (!_savedMaximized && WindowStartupLocation != WindowStartupLocation.Manual
                    && _savedNormalX.HasValue && _savedNormalY.HasValue
                    && IsPositionOnAnyScreen(_savedNormalX.Value, _savedNormalY.Value))
                {
                    Position = new PixelPoint(_savedNormalX.Value, _savedNormalY.Value);
                }

                if (_savedMaximized && WindowState != WindowState.Maximized)
                {
                    WindowState = WindowState.Maximized;
                }
            }

            if (_startupContext.Mode == "paste")
            {
                if (_startupContext.AutoStart && _sourceItems.Count > 0 && !string.IsNullOrEmpty(_destPath))
                {
                    await StartCopyOperationAsync();
                }
                else
                {
                    MiniStatusText.Text = "Clipboard has no files/folders — copy with Ctrl+C first";
                    BtnMiniRetry.Content = "Read Clipboard";
                    BtnMiniRetry.IsVisible = true;
                    BtnMiniDone.IsVisible = true;
                }
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1500);
                    await Dispatcher.UIThread.InvokeAsync(() => RunUpdateCheckAsync(isAuto: true));
                }
                catch { }
            });
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] Startup error: {ex.Message}");
        }
    }

    // ==================== WINDOW CONTROLS & MODES ====================

    private void Titlebar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void Titlebar_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (!_isMiniMode)
            ToggleMaximize();
    }

    private void WinMin_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void WinMax_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();
    private void WinClose_Click(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void ApplyWindowMode(string mode)
    {
        switch (mode)
        {
            case "paste":
                WindowState = WindowState.Normal;
                MinWidth = 420;
                MinHeight = 220;
                Width = 490;
                Height = 250;
                Topmost = true;
                break;
            case "delete":
                WindowState = WindowState.Normal;
                MinWidth = 420;
                MinHeight = 245;
                Width = 490;
                Height = 275;
                Topmost = true;
                break;
            case "conflict":
                WindowState = WindowState.Normal;
                MinWidth = 520;
                MinHeight = 420;
                Width = 600;
                Height = 510;
                Topmost = true;
                break;
            default:
                Topmost = false;
                MinWidth = 720;
                MinHeight = 460;
                Width = Math.Max(720, _savedNormalWidth);
                Height = Math.Max(460, _savedNormalHeight);
                if (_savedMaximized)
                    WindowState = WindowState.Maximized;
                break;
        }
    }

    private void EnterMiniCopyMode()
    {
        _isMiniMode = true;
        _miniViewType = "copy";
        AppShell.IsVisible = false;
        MiniDeleteShell.IsVisible = false;
        MiniCopyShell.IsVisible = true;
        UpdateMiniHeaderAndRoute();
        ApplyWindowMode("paste");
    }

    private void EnterMiniDeleteMode()
    {
        _isMiniMode = true;
        _miniViewType = "delete";
        AppShell.IsVisible = false;
        MiniCopyShell.IsVisible = false;
        MiniDeleteShell.IsVisible = true;
        UpdateMiniDeleteTargetUI();
        ApplyWindowMode("delete");
        ResetSpeedCharts(SpeedChartMode.Delete);
    }

    private void ExitMiniMode()
    {
        CancelMiniAutoClose();
        var wasDelete = _miniViewType == "delete";
        _isMiniMode = false;
        _miniViewType = "none";
        MiniCopyShell.IsVisible = false;
        MiniDeleteShell.IsVisible = false;
        AppShell.IsVisible = true;
        if (wasDelete)
            SwitchMode("delete");
        ApplyWindowMode("normal");
    }

    private void BtnMiniExpand_Click(object? sender, RoutedEventArgs e) => ExitMiniMode();

    private void MiniResultBadge_Click(object? sender, RoutedEventArgs e)
    {
        ExitMiniMode();
        ExpandAndShowLog();
    }

    private void SwitchMode(string mode)
    {
        _activeMode = mode;
        var isCopy = mode == "copy";
        var isDelete = mode == "delete";
        var isSpeed = mode == "speed";

        TabCopy.Classes.Set("active", isCopy);
        TabDelete.Classes.Set("active", isDelete);
        TabSpeed.Classes.Set("active", isSpeed);

        ViewCopy.IsVisible = isCopy;
        ViewDelete.IsVisible = isDelete;
        ViewSpeed.IsVisible = isSpeed;

        if (!_isRunning && !_isDeleting && !_isTestingSpeed && MainSpeedChart.PointCount == 0)
        {
            var chartMode = isDelete
                ? SpeedChartMode.Delete
                : isSpeed
                    ? SpeedChartMode.Network
                    : SpeedChartMode.Copy;
            ResetSpeedCharts(chartMode);
        }

        if (!_isInitializing && !_isMiniMode)
            SavePreferences();
    }

    private void TabCopy_Click(object? sender, RoutedEventArgs e) => SwitchMode("copy");
    private void TabDelete_Click(object? sender, RoutedEventArgs e) => SwitchMode("delete");
    private void TabSpeed_Click(object? sender, RoutedEventArgs e) => SwitchMode("speed");

    // ==================== PREFERENCES & OPTIONS ====================

    private void LoadPreferences()
    {
        var prefs = PrefsService.Load();
        _mtThreads = prefs.MtThreads;
        FlagZ.IsChecked = prefs.FlagZ;
        FlagE.IsChecked = prefs.FlagE;
        ChkMiniAutoClose.IsChecked = prefs.MiniAutoClose;
        ChkMiniDelAutoClose.IsChecked = prefs.MiniAutoClose;
        _conflictMode = prefs.ConflictMode;

        _savedNormalWidth = prefs.WindowWidth ?? 920;
        _savedNormalHeight = prefs.WindowHeight ?? 610;
        _savedNormalX = prefs.WindowX;
        _savedNormalY = prefs.WindowY;
        _savedMaximized = prefs.WindowMaximized;

        _speedStandardProfile = prefs.SpeedStandardProfile;
        BtnProfileQuick.Classes.Set("active", !_speedStandardProfile);
        BtnProfileStandard.Classes.Set("active", _speedStandardProfile);

        _drawerCollapsed = prefs.DrawerCollapsed;
        TerminalDrawer.Height = _drawerCollapsed ? 26 : 152;
        BtnToggleDrawer.Content = _drawerCollapsed ? "Expand" : "Minimize";
        SwitchDrawerTab(prefs.ActiveDrawerTab);

        if (_startupContext.Mode == "normal")
            SwitchMode(prefs.ActiveMode);

        SyncMtUI();
        for (int i = 0; i < SelectConflictMode.Items.Count; i++)
        {
            if (SelectConflictMode.Items[i] is ComboBoxItem item && (item.Tag as string) == _conflictMode)
            {
                SelectConflictMode.SelectedIndex = i;
                break;
            }
        }
    }

    private void SavePreferences()
    {
        PrefsService.Save(new AppPrefs
        {
            MtThreads = _mtThreads,
            FlagZ = FlagZ.IsChecked == true,
            FlagE = FlagE.IsChecked == true,
            MiniAutoClose = ChkMiniAutoClose.IsChecked == true,
            ConflictMode = _conflictMode,
            WindowWidth = _savedNormalWidth,
            WindowHeight = _savedNormalHeight,
            WindowX = _savedNormalX,
            WindowY = _savedNormalY,
            WindowMaximized = _savedMaximized,
            ActiveMode = _activeMode,
            DrawerCollapsed = _drawerCollapsed,
            ActiveDrawerTab = _activeDrawerTab,
            SpeedStandardProfile = _speedStandardProfile
        });
    }

    private void SyncMtUI()
    {
        foreach (var child in MtPresetsPanel.Children)
        {
            if (child is Button btn && int.TryParse(btn.Tag as string, out var val))
            {
                var match = _mtThreads is null ? val == 0 : val == _mtThreads.Value;
                btn.Classes.Set("active", match);
            }
        }
        InputMtCustom.Text = _mtThreads?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private void MtPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag as string, out var val))
        {
            _mtThreads = val == 0 ? null : val;
            SyncMtUI();
            SavePreferences();
        }
    }

    private void ApplyCustomMtInput()
    {
        var raw = (InputMtCustom.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _mtThreads = null;
        }
        else if (int.TryParse(raw, out var parsed))
        {
            _mtThreads = Math.Clamp(parsed, 1, 128);
        }
        SyncMtUI();
        SavePreferences();
    }

    private void InputMtCustom_LostFocus(object? sender, RoutedEventArgs e) => ApplyCustomMtInput();

    private void InputMtCustom_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ApplyCustomMtInput();
    }

    private void FlagOption_Changed(object? sender, RoutedEventArgs e) => SavePreferences();

    private void SelectConflictMode_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (SelectConflictMode?.SelectedItem is ComboBoxItem item && item.Tag is string mode)
        {
            _conflictMode = mode;
            SavePreferences();
        }
    }

    private void ChkMiniAutoClose_Click(object? sender, RoutedEventArgs e)
    {
        ChkMiniDelAutoClose.IsChecked = ChkMiniAutoClose.IsChecked;
        SavePreferences();
    }

    private void ChkMiniDelAutoClose_Click(object? sender, RoutedEventArgs e)
    {
        ChkMiniAutoClose.IsChecked = ChkMiniDelAutoClose.IsChecked;
        SavePreferences();
    }

    // ==================== PATH HELPERS & QUEUE UI ====================

    private static string CleanInputPath(string raw)
    {
        var s = raw.Trim().Trim('"').Trim();
        if (s.Length == 2 && s[1] == ':')
            s += "\\";
        return s;
    }

    private static string ResolveDirectory(string path)
    {
        var clean = CleanInputPath(path);
        if (File.Exists(clean))
            return Path.GetDirectoryName(clean) ?? clean;
        return clean;
    }

    private static PathItem InspectPath(string rawPath)
    {
        var p = CleanInputPath(rawPath);
        var isDir = Directory.Exists(p);
        var exists = isDir || File.Exists(p);
        var trimmed = p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name))
            name = p;

        return new PathItem { Path = p, Name = name, IsDir = isDir, Exists = exists };
    }

    private void AddSourcePaths(IEnumerable<string> paths)
    {
        foreach (var raw in paths)
        {
            var clean = CleanInputPath(raw);
            if (string.IsNullOrEmpty(clean))
                continue;
            var info = InspectPath(clean);
            if (!info.Exists)
            {
                CopyStatusText.Text = $"Path not found: {clean}";
                continue;
            }
            if (!_sourceItems.Any(i => string.Equals(i.Path, info.Path, StringComparison.OrdinalIgnoreCase)))
                _sourceItems.Add(info);
        }
        RenderSources();
    }

    private void RenderSources()
    {
        SourceListPanel.Children.Clear();
        if (_sourceItems.Count == 0)
        {
            SourceEmpty.IsVisible = true;
            SourceListScroll.IsVisible = false;
            SourceCountPill.IsVisible = false;
            return;
        }

        SourceEmpty.IsVisible = false;
        SourceListScroll.IsVisible = true;
        SourceCountPill.IsVisible = true;
        SourceCountText.Text = _sourceItems.Count.ToString(CultureInfo.InvariantCulture);

        for (int i = 0; i < _sourceItems.Count; i++)
        {
            var idx = i;
            SourceListPanel.Children.Add(BuildQueueRow(_sourceItems[i], isDeleteMode: false, () =>
            {
                _sourceItems.RemoveAt(idx);
                RenderSources();
            }));
        }
    }

    private void SetDestination(string path)
    {
        _destPath = CleanInputPath(path);
        InputDest.Text = _destPath;
        if (!string.IsNullOrEmpty(_destPath))
        {
            DestEmpty.IsVisible = false;
            DestCard.IsVisible = true;
            DestPathDisplay.Text = _destPath;
        }
        else
        {
            DestEmpty.IsVisible = true;
            DestCard.IsVisible = false;
            DestPathDisplay.Text = string.Empty;
        }
    }

    private void AddDeletePaths(IEnumerable<string> paths)
    {
        foreach (var raw in paths)
        {
            var clean = CleanInputPath(raw);
            if (string.IsNullOrEmpty(clean))
                continue;
            var info = InspectPath(clean);
            if (!info.Exists)
            {
                DeleteStatusText.Text = $"Path not found: {clean}";
                continue;
            }
            if (!_deleteItems.Any(i => string.Equals(i.Path, info.Path, StringComparison.OrdinalIgnoreCase)))
                _deleteItems.Add(info);
        }
        RenderDeleteQueue();
        UpdateMiniDeleteTargetUI();
    }

    private void RenderDeleteQueue()
    {
        DeleteListPanel.Children.Clear();
        var total = _deleteItems.Count;

        if (total == 0)
        {
            DeleteEmpty.IsVisible = true;
            DeleteListScroll.IsVisible = false;
            DeleteCountPill.IsVisible = false;
            DeleteTabBadge.IsVisible = false;
            BtnApplyDelete.IsEnabled = false;
            if (!_isDeleting)
                DeleteStatusText.Text = "Ready — Drop files or folders into the delete queue";
            return;
        }

        DeleteEmpty.IsVisible = false;
        DeleteListScroll.IsVisible = true;
        DeleteCountPill.IsVisible = true;
        DeleteTabBadge.IsVisible = true;

        var dirCount = _deleteItems.Count(i => i.IsDir);
        var fileCount = total - dirCount;
        DeleteCountText.Text = Pluralize(total, "item");
        DeleteTabBadgeText.Text = total.ToString(CultureInfo.InvariantCulture);
        BtnApplyDelete.IsEnabled = !_isDeleting;

        if (!_isDeleting)
            DeleteStatusText.Text = $"Staged: {Pluralize(dirCount, "folder")} (+ all contents) & {Pluralize(fileCount, "file")} — Click Apply Delete to confirm";

        for (int i = 0; i < _deleteItems.Count; i++)
        {
            var idx = i;
            DeleteListPanel.Children.Add(BuildQueueRow(_deleteItems[i], isDeleteMode: true, () =>
            {
                if (_isDeleting) return;
                _deleteItems.RemoveAt(idx);
                RenderDeleteQueue();
                UpdateMiniDeleteTargetUI();
            }));
        }
    }

    private void UpdateMiniDeleteTargetUI()
    {
        if (_deleteItems.Count == 0)
        {
            MiniDelTargetBadge.Text = "NONE";
            MiniDelTargetPath.Text = "No item selected";
            MiniDelTargetWarn.IsVisible = false;
            BtnMiniDelApply.IsEnabled = false;
            return;
        }

        var first = _deleteItems[0];
        MiniDelTargetBadge.Text = first.IsDir ? "FOLDER" : "FILE";
        MiniDelTargetPath.Text = _deleteItems.Count == 1 ? first.Path : $"{_deleteItems.Count} items ({first.Path} ...)";
        MiniDelTargetWarn.IsVisible = _deleteItems.Any(i => i.IsDir);
        BtnMiniDelApply.IsEnabled = !_isDeleting;
    }

    private Border BuildQueueRow(PathItem item, bool isDeleteMode, Action onRemove)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };

        var badgeBg = isDeleteMode && item.IsDir ? "#24e06c75" : item.IsDir ? "#2461afef" : "#24848b98";
        var badgeFg = isDeleteMode && item.IsDir ? "#e06c75" : item.IsDir ? "#61afef" : "#848b98";
        var badgeText = isDeleteMode ? (item.IsDir ? "FOLDER" : "FILE") : (item.IsDir ? "DIR" : "FILE");

        var badge = new Border
        {
            Background = SolidColorBrush.Parse(badgeBg),
            BorderBrush = SolidColorBrush.Parse("#333842"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 1),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = badgeText,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 9.5,
                FontWeight = FontWeight.Bold,
                Foreground = SolidColorBrush.Parse(badgeFg)
            }
        };
        Grid.SetColumn(badge, 0);
        grid.Children.Add(badge);

        var pathTb = new TextBlock
        {
            Text = item.Path,
            FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
            FontSize = 11.5,
            Foreground = SolidColorBrush.Parse("#dcdfe4"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(pathTb, item.Path);
        Grid.SetColumn(pathTb, 1);
        grid.Children.Add(pathTb);

        if (isDeleteMode && item.IsDir)
        {
            var warn = new TextBlock
            {
                Text = "+ all contents",
                FontSize = 10,
                Foreground = SolidColorBrush.Parse("#e5c07b"),
                Margin = new Thickness(6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(warn, 2);
            grid.Children.Add(warn);
        }

        var rmBtn = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = SolidColorBrush.Parse("#848b98"),
            Padding = new Thickness(6, 1),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        rmBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            onRemove();
        };
        Grid.SetColumn(rmBtn, 3);
        grid.Children.Add(rmBtn);

        return new Border
        {
            Background = SolidColorBrush.Parse("#2b2f38"),
            BorderBrush = SolidColorBrush.Parse("#333842"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 5),
            Child = grid
        };
    }

    // ==================== INPUT & NATIVE PICKER HANDLERS ====================

    private void InputSource_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var val = InputSource.Text ?? string.Empty;
            InputSource.Text = string.Empty;
            if (!string.IsNullOrWhiteSpace(val))
                AddSourcePaths([val]);
        }
    }

    private void InputDest_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(InputDest.Text))
            SetDestination(InputDest.Text);
    }

    private void InputDest_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            SetDestination(InputDest.Text ?? string.Empty);
    }

    private void InputDelete_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            BtnAddDelete_Click(sender, e);
    }

    private void BtnAddDelete_Click(object? sender, RoutedEventArgs e)
    {
        var val = InputDelete.Text ?? string.Empty;
        InputDelete.Text = string.Empty;
        if (!string.IsNullOrWhiteSpace(val))
            AddDeletePaths([val]);
    }

    private void BtnClearSrc_Click(object? sender, RoutedEventArgs e)
    {
        _sourceItems.Clear();
        InputSource.Text = string.Empty;
        RenderSources();
    }

    private void BtnClearDest_Click(object? sender, RoutedEventArgs e) => SetDestination(string.Empty);

    private void BtnClearDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (_isDeleting) return;
        _deleteItems.Clear();
        RenderDeleteQueue();
        UpdateMiniDeleteTargetUI();
    }

    private void BtnSwap_Click(object? sender, RoutedEventArgs e)
    {
        if (_sourceItems.Count == 1 && !string.IsNullOrEmpty(_destPath))
        {
            var prevSrc = _sourceItems[0].Path;
            var newSrc = _destPath;
            _sourceItems.Clear();
            AddSourcePaths([newSrc]);
            SetDestination(ResolveDirectory(prevSrc));
        }
    }

    private async Task BrowseFilesAsync(string title, Action<List<string>> onPicked)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = true
            });
            var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
            if (paths.Count > 0)
                onPicked(paths);
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] File picker failed: {ex.Message}");
        }
    }

    private async Task BrowseFoldersAsync(string title, bool multiple, Action<List<string>> onPicked)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = multiple
            });
            var paths = folders.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
            if (paths.Count > 0)
                onPicked(paths);
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] Folder picker failed: {ex.Message}");
        }
    }

    private async void BtnBrowseSrcFiles_Click(object? sender, RoutedEventArgs e) => await BrowseFilesAsync("Select Source Files", AddSourcePaths);
    private async void BtnBrowseSrcFolders_Click(object? sender, RoutedEventArgs e) => await BrowseFoldersAsync("Select Source Folders", true, AddSourcePaths);
    private async void BtnBrowseDest_Click(object? sender, RoutedEventArgs e) => await BrowseFoldersAsync("Select Destination Folder", false, p => SetDestination(p[0]));
    private async void BtnBrowseDelFiles_Click(object? sender, RoutedEventArgs e) => await BrowseFilesAsync("Select Files to Delete", AddDeletePaths);
    private async void BtnBrowseDelFolders_Click(object? sender, RoutedEventArgs e) => await BrowseFoldersAsync("Select Folders to Delete", true, AddDeletePaths);

    private async void DropAreaSource_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Control c && IsInsideButtonOrRow(c)) return;
        await BrowseFilesAsync("Select Source Files", AddSourcePaths);
    }

    private async void DropAreaDest_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Control c && IsInsideButtonOrRow(c)) return;
        await BrowseFoldersAsync("Select Destination Folder", false, p => SetDestination(p[0]));
    }

    private async void DropAreaDelete_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Control c && IsInsideButtonOrRow(c)) return;
        await BrowseFilesAsync("Select Files to Delete", AddDeletePaths);
    }

    private static bool IsInsideButtonOrRow(Control? c)
    {
        while (c is not null)
        {
            if (c is Button) return true;
            c = c.Parent as Control;
        }
        return false;
    }

    // ==================== SPEED CHART & RING-BUFFER LOG ====================

    private void ResetSpeedCharts(SpeedChartMode mode)
    {
        MainSpeedChart.Reset(mode);
        MiniCopySpeedChart.Reset(SpeedChartMode.Copy);
        MiniDelSpeedChart.Reset(SpeedChartMode.Delete);
        UpdateChartStatsLabels();
    }

    private void RecordSpeedSample(double pct, double instantSpeed, double avgSpeed)
    {
        MainSpeedChart.RecordSample(pct, instantSpeed, avgSpeed);
        if (_miniViewType == "copy")
            MiniCopySpeedChart.RecordSample(pct, instantSpeed, avgSpeed);
        else if (_miniViewType == "delete")
            MiniDelSpeedChart.RecordSample(pct, instantSpeed, avgSpeed);

        UpdateChartStatsLabels();
    }

    private void UpdateChartStatsLabels()
    {
        ChartSpeedCurrent.Text = MainSpeedChart.FormatSpeed(MainSpeedChart.CurrentSpeed);
        ChartSpeedAvg.Text = MainSpeedChart.FormatSpeed(MainSpeedChart.AverageSpeed);
        ChartSpeedPeak.Text = MainSpeedChart.FormatSpeed(MainSpeedChart.PeakSpeed);
    }

    private void SwitchDrawerTab(string tab)
    {
        _activeDrawerTab = tab;
        var isSpeed = tab == "speed";
        TabDrawerSpeed.Classes.Set("active", isSpeed);
        TabDrawerLog.Classes.Set("active", !isSpeed);
        SpeedPanel.IsVisible = isSpeed;
        LogOutputBox.IsVisible = !isSpeed;

        if (!_drawerCollapsed && !isSpeed)
            FlushLogToUi();

        if (!_isInitializing)
            SavePreferences();
    }

    private void ExpandAndShowLog()
    {
        if (_drawerCollapsed)
        {
            _drawerCollapsed = false;
            TerminalDrawer.Height = 152;
            BtnToggleDrawer.Content = "Minimize";
        }
        SwitchDrawerTab("log");
    }

    private void TabDrawerSpeed_Click(object? sender, RoutedEventArgs e)
    {
        if (_drawerCollapsed) BtnToggleDrawer_Click(sender, e);
        SwitchDrawerTab("speed");
    }

    private void TabDrawerLog_Click(object? sender, RoutedEventArgs e)
    {
        if (_drawerCollapsed) BtnToggleDrawer_Click(sender, e);
        SwitchDrawerTab("log");
    }

    private void BtnToggleDrawer_Click(object? sender, RoutedEventArgs e)
    {
        _drawerCollapsed = !_drawerCollapsed;
        TerminalDrawer.Height = _drawerCollapsed ? 26 : 152;
        BtnToggleDrawer.Content = _drawerCollapsed ? "Expand" : "Minimize";
        if (!_drawerCollapsed && _activeDrawerTab == "log")
            FlushLogToUi();
        SavePreferences();
    }

    private void BtnClearLog_Click(object? sender, RoutedEventArgs e) => ClearLogs();

    private void ResultBadge_Click(object? sender, RoutedEventArgs e) => ExpandAndShowLog();

    private void ClearLogs()
    {
        _logLines.Clear();
        _droppedLogLines = 0;
        LogOutputBox.Text = string.Empty;
    }

    private void AppendLogs(IEnumerable<string> lines)
    {
        foreach (var line in lines)
            _logLines.Add(line);

        if (_logLines.Count > MaxLogLines)
        {
            var excess = _logLines.Count - MaxLogLines;
            _logLines.RemoveRange(0, excess);
            _droppedLogLines += excess;
        }

        if (!_drawerCollapsed && _activeDrawerTab == "log")
            FlushLogToUi();
    }

    private void AppendLog(string line) => AppendLogs([line]);

    private void FlushLogToUi()
    {
        var prefix = _droppedLogLines > 0
            ? $"[... {_droppedLogLines:N0} earlier lines trimmed for performance ...]\n"
            : string.Empty;
        LogOutputBox.Text = prefix + string.Join('\n', _logLines);
        LogOutputBox.CaretIndex = LogOutputBox.Text.Length;
    }

    // ==================== TAB 1: ROBOCOPY EXECUTION & CONFLICTS ====================

    private void UpdateMiniHeaderAndRoute()
    {
        MiniMtBadge.Text = _mtThreads.HasValue ? $"/MT:{_mtThreads.Value}" : "1-THREAD";
        if (_sourceItems.Count > 0 && !string.IsNullOrEmpty(_destPath))
        {
            var label = _sourceItems.Count == 1 ? _sourceItems[0].Path : $"{_sourceItems.Count} items";
            MiniRouteText.Text = $"{label} → {_destPath}";
        }
        else if (!string.IsNullOrEmpty(_destPath))
        {
            MiniRouteText.Text = $"Destination: {_destPath}";
        }
        else
        {
            MiniRouteText.Text = "Preparing transfer...";
        }
    }

    private async void BtnStart_Click(object? sender, RoutedEventArgs e)
    {
        try { await StartCopyOperationAsync(); }
        catch (Exception ex) { AppendLog($"[ERROR] {ex.Message}"); }
    }

    private async void BtnMiniRetry_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (IsAnyOperationActive) return;
            if (_sourceItems.Count == 0)
            {
                var clipPaths = Win32Interop.ReadClipboardFilePaths();
                if (clipPaths.Count > 0)
                {
                    AddSourcePaths(clipPaths);
                }
                else
                {
                    MiniStatusText.Text = "Clipboard still has no files or folders.";
                    return;
                }
            }
            await StartCopyOperationAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] {ex.Message}");
        }
    }

    private void BtnCancel_Click(object? sender, RoutedEventArgs e)
    {
        _copyCts?.Cancel();
        AppendLog("[SYSTEM] Process cancelled by user.");
    }

    private async Task StartCopyOperationAsync()
    {
        if (_isRunning || _isCheckingConflicts) return;
        if (_isDeleting || _isTestingSpeed)
        {
            CopyStatusText.Text = "Busy: wait for the active Delete or Speed Test operation to finish.";
            if (_isMiniMode)
                MiniStatusText.Text = CopyStatusText.Text;
            return;
        }

        // Commit teks path yang diketik meskipun daftar sumber/tujuan sudah terisi sebelumnya
        if (!string.IsNullOrWhiteSpace(InputSource.Text))
        {
            var pendingSrc = InputSource.Text;
            InputSource.Text = string.Empty;
            AddSourcePaths([pendingSrc]);
        }
        if (!string.IsNullOrWhiteSpace(InputDest.Text) &&
            !string.Equals(CleanInputPath(InputDest.Text), _destPath, StringComparison.OrdinalIgnoreCase))
        {
            SetDestination(InputDest.Text);
        }

        if (_sourceItems.Count == 0 || string.IsNullOrEmpty(_destPath))
        {
            CopyStatusText.Text = "Error: Please specify both Source and Destination first.";
            if (_isMiniMode)
                MiniStatusText.Text = "Error: Missing Source or Destination.";
            return;
        }

        CancelMiniAutoClose();

        var restartable = FlagZ.IsChecked == true;
        var subdirs = FlagE.IsChecked == true;
        var mirror = FlagMir.IsChecked == true;
        var recursive = subdirs || mirror;
        var sourcePaths = _sourceItems.Select(i => i.Path).ToList();
        var effectiveConflictMode = _conflictMode;

        if (_conflictMode == "ask")
        {
            _isCheckingConflicts = true;
            BtnStart.IsEnabled = false;
            CopyProgressBar.IsIndeterminate = true;
            CopyProgressBar.Foreground = SolidColorBrush.Parse("#61afef");
            CopyStatusText.Text = "Checking destination for duplicate files...";

            if (_isMiniMode)
            {
                UpdateMiniHeaderAndRoute();
                MiniCopyProgressBar.IsIndeterminate = true;
                MiniStatusText.Text = "Checking destination for duplicate files...";
                BtnMiniRetry.IsVisible = false;
                BtnMiniDone.IsVisible = false;
            }

            ConflictReport? report = null;
            try
            {
                report = await ConflictScanner.ScanAsync(sourcePaths, _destPath, recursive);
            }
            catch
            {
                report = null;
            }
            finally
            {
                _isCheckingConflicts = false;
            }

            if (report is not null && report.TotalConflicts > 0)
            {
                CopyProgressBar.IsIndeterminate = false;
                CopyStatusText.Text = $"Waiting for conflict decision ({Pluralize(report.TotalConflicts, "duplicate file")})...";
                if (_isMiniMode)
                {
                    MiniCopyProgressBar.IsIndeterminate = false;
                    MiniStatusText.Text = $"Found {Pluralize(report.TotalConflicts, "duplicate file")} — choose action...";
                }

                var chosen = await PromptConflictResolutionAsync(report);
                if (string.IsNullOrEmpty(chosen))
                {
                    BtnStart.IsEnabled = true;
                    CopyStatusText.Text = "Copy cancelled — duplicate files were not modified.";
                    if (_isMiniMode)
                    {
                        MiniStatusText.Text = "Copy cancelled — duplicate files were not modified.";
                        BtnMiniStop.IsVisible = false;
                        BtnMiniRetry.Content = "Start";
                        BtnMiniRetry.IsVisible = true;
                        BtnMiniDone.IsVisible = true;
                    }
                    return;
                }
                effectiveConflictMode = chosen;
            }
            else
            {
                effectiveConflictMode = "smart";
            }
        }

        _isRunning = true;
        BtnStart.IsEnabled = false;
        BtnCancel.IsVisible = true;
        CopyResultBadge.IsVisible = false;
        CopyProgressBar.Foreground = SolidColorBrush.Parse("#61afef");
        CopyProgressBar.Value = 0;
        CopyProgressBar.IsIndeterminate = true;
        CopyPercentText.Text = "0%";
        CopySpeedText.Text = "0.0 MB/s";
        CopyStatusText.Text = "Calculating total files & size...";

        if (_isMiniMode)
        {
            UpdateMiniHeaderAndRoute();
            MiniCopyResultBadge.IsVisible = false;
            MiniCopyProgressBar.Foreground = SolidColorBrush.Parse("#61afef");
            MiniCopyProgressBar.Value = 0;
            MiniCopyProgressBar.IsIndeterminate = true;
            MiniPercentText.Text = "0%";
            MiniSpeedText.Text = "0.0 MB/s";
            MiniStatusText.Text = "Calculating total files & size...";
            BtnMiniStop.IsVisible = true;
            BtnMiniRetry.IsVisible = false;
            BtnMiniDone.IsVisible = false;
        }

        ClearLogs();
        AppendLog($"[CONFLICT] Mode: {DescribeConflictMode(effectiveConflictMode)}");
        ResetSpeedCharts(SpeedChartMode.Copy);

        var options = new CopyOptions
        {
            Sources = sourcePaths,
            Destination = _destPath,
            MtThreads = _mtThreads,
            Restartable = restartable,
            Subdirs = subdirs,
            Mirror = mirror,
            ConflictMode = effectiveConflictMode
        };

        _copyCts?.Dispose();
        _copyCts = new CancellationTokenSource();

        var engine = new RobocopyEngine();
        engine.ProgressChanged += p => Dispatcher.UIThread.Post(() => HandleCopyProgress(p));
        engine.LogBatchReceived += lines => Dispatcher.UIThread.Post(() =>
        {
            AppendLogs(lines);
            CheckSummarySpeed(lines);
        });
        engine.Completed += done => Dispatcher.UIThread.Post(() => HandleCopyDone(done));

        try
        {
            await engine.RunAsync(options, _copyCts.Token);
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] {ex.Message}");
            SetCopyResultBadge("error", "✕ ERROR", $"Failed to launch Robocopy: {ex.Message}");
            ResetCopyRunState("Failed to launch Robocopy.", "error");
        }
    }

    private void HandleCopyProgress(CopyProgress p)
    {
        if (!_isRunning) return;

        var pct = Math.Clamp(p.Percent, 0, 100);
        var pctText = $"{Math.Round(pct)}%";
        var speedStr = $"{p.SpeedMbs:0.0} MB/s";

        CopyProgressBar.IsIndeterminate = false;
        CopyProgressBar.Value = pct;
        CopyPercentText.Text = pctText;
        CopySpeedText.Text = speedStr;

        var filePart = p.TotalFiles > 0 ? $"{p.DoneFiles}/{p.TotalFiles} files" : $"{p.DoneFiles} files";
        var sizePart = p.TotalBytes > 0 ? $" • {FormatBytes(p.DoneBytes)} / {FormatBytes(p.TotalBytes)}" : "";
        var curPart = !string.IsNullOrEmpty(p.CurrentFile) ? $" — {p.CurrentFile}" : "";
        var statusLine = $"Copying ({filePart}{sizePart}){curPart}";
        CopyStatusText.Text = statusLine;

        if (_isMiniMode)
        {
            MiniCopyProgressBar.IsIndeterminate = false;
            MiniCopyProgressBar.Value = pct;
            MiniPercentText.Text = pctText;
            MiniSpeedText.Text = speedStr;
            MiniStatusText.Text = statusLine;
        }

        RecordSpeedSample(pct, p.SpeedMbs, p.AvgSpeedMbs);
    }

    private void CheckSummarySpeed(IReadOnlyList<string> lines)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var m = SummarySpeedRegex.Match(lines[i]);
            if (m.Success && double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var mbMin))
            {
                var speedText = $"{mbMin / 60.0:0.0} MB/s";
                CopySpeedText.Text = speedText;
                if (_isMiniMode)
                    MiniSpeedText.Text = speedText;
                break;
            }
        }
    }

    private void HandleCopyDone(RobocopyDone res)
    {
        if (res.Cancelled || res.ExitCode < 0)
        {
            SetCopyResultBadge("stopped", "■ STOPPED", "Copy operation cancelled by user");
            ResetCopyRunState("Cancelled by user.", "stopped");
            return;
        }

        if (res.ExitCode is >= 0 and <= 3 && res.ErrorCount == 0)
        {
            var detail = res.ExitCode == 0 ? "Already in sync" : $"{Pluralize(res.DoneFiles, "file")} copied";
            SetCopyResultBadge("success", "✓ SUCCESS", $"Exit Code {res.ExitCode} — {detail}");
            ResetCopyRunState($"Completed — {detail} (Exit Code: {res.ExitCode})", "success");
        }
        else if (res.ExitCode is >= 0 and <= 7)
        {
            var errText = res.ErrorCount > 0 ? $" ({Pluralize(res.ErrorCount, "error")})" : "";
            SetCopyResultBadge("warn", $"⚠ WARNING{errText}", $"Exit Code {res.ExitCode}{errText}");
            ResetCopyRunState($"Completed with warnings (Exit Code: {res.ExitCode}{errText})", "warn");
        }
        else
        {
            var errText = res.ErrorCount > 0 ? Pluralize(res.ErrorCount, "error") : $"Code {res.ExitCode}";
            SetCopyResultBadge("error", $"✕ ERROR ({errText})", $"Robocopy failed with Exit Code {res.ExitCode}");
            ResetCopyRunState($"Failed with errors (Exit Code: {res.ExitCode})", "error");
        }
    }

    private void ResetCopyRunState(string message, string outcome)
    {
        _isRunning = false;
        BtnStart.IsEnabled = true;
        BtnCancel.IsVisible = false;
        CopyProgressBar.IsIndeterminate = false;
        MiniCopyProgressBar.IsIndeterminate = false;

        switch (outcome)
        {
            case "success":
                MainSpeedChart.SetTheme(SpeedChartTheme.Green, 100);
                MiniCopySpeedChart.SetTheme(SpeedChartTheme.Green, 100);
                CopyProgressBar.Foreground = SolidColorBrush.Parse("#98c379");
                CopyProgressBar.Value = 100;
                CopyPercentText.Text = "100%";
                MiniCopyProgressBar.Foreground = SolidColorBrush.Parse("#98c379");
                MiniCopyProgressBar.Value = 100;
                MiniPercentText.Text = "100%";
                break;
            case "warn":
                MainSpeedChart.SetTheme(SpeedChartTheme.Amber, 100);
                MiniCopySpeedChart.SetTheme(SpeedChartTheme.Amber, 100);
                CopyProgressBar.Foreground = SolidColorBrush.Parse("#e5c07b");
                CopyProgressBar.Value = 100;
                CopyPercentText.Text = "100%";
                MiniCopyProgressBar.Foreground = SolidColorBrush.Parse("#e5c07b");
                MiniCopyProgressBar.Value = 100;
                MiniPercentText.Text = "100%";
                break;
            case "error":
                MainSpeedChart.SetTheme(SpeedChartTheme.Red);
                MiniCopySpeedChart.SetTheme(SpeedChartTheme.Red);
                CopyProgressBar.Foreground = SolidColorBrush.Parse("#e06c75");
                MiniCopyProgressBar.Foreground = SolidColorBrush.Parse("#e06c75");
                break;
            default:
                MainSpeedChart.SetTheme(SpeedChartTheme.Muted);
                MiniCopySpeedChart.SetTheme(SpeedChartTheme.Muted);
                break;
        }

        CopyStatusText.Text = message;
        MiniStatusText.Text = message;

        BtnMiniStop.IsVisible = false;
        BtnMiniDone.IsVisible = true;
        if (outcome is "error" or "stopped")
        {
            BtnMiniRetry.Content = "Retry";
            BtnMiniRetry.IsVisible = true;
        }
        else
        {
            BtnMiniRetry.IsVisible = false;
        }

        if (_isMiniMode && outcome == "success" && ChkMiniAutoClose.IsChecked == true)
            ScheduleMiniAutoClose();
    }

    private void SetCopyResultBadge(string variant, string label, string tooltip)
    {
        StyleResultBadge(CopyResultBadge, variant, label, $"{tooltip} (Click to view Output Log)");
        StyleResultBadge(MiniCopyResultBadge, variant, label, $"{tooltip} (Click to open Full UI & Output Log)");
    }

    private void SetDeleteResultBadge(string variant, string label, string tooltip)
    {
        StyleResultBadge(DeleteResultBadge, variant, label, $"{tooltip} (Click to view Output Log)");
        StyleResultBadge(MiniDelResultBadge, variant, label, $"{tooltip} (Click to open Full UI & Output Log)");
    }

    private static void StyleResultBadge(Button btn, string variant, string label, string tooltip)
    {
        var (fg, bg, border) = variant switch
        {
            "success" => ("#98c379", "#2498c379", "#7398c379"),
            "warn" => ("#e5c07b", "#24e5c07b", "#73e5c07b"),
            "error" => ("#e06c75", "#24e06c75", "#73e06c75"),
            _ => ("#848b98", "#2b2f38", "#333842")
        };

        btn.Content = label;
        btn.Foreground = SolidColorBrush.Parse(fg);
        btn.Background = SolidColorBrush.Parse(bg);
        btn.BorderBrush = SolidColorBrush.Parse(border);
        btn.BorderThickness = new Thickness(1);
        ToolTip.SetTip(btn, tooltip);
        btn.IsVisible = true;
    }

    // ==================== CONFLICT MODAL ====================

    private Task<string?> PromptConflictResolutionAsync(ConflictReport report)
    {
        RenderConflictModal(report);
        ConflictModal.IsVisible = true;
        if (_isMiniMode && _miniViewType == "copy")
            ApplyWindowMode("conflict");

        _conflictTcs = new TaskCompletionSource<string?>();
        return _conflictTcs.Task;
    }

    private void ResolveConflictModal(string? action)
    {
        ConflictModal.IsVisible = false;
        if (_isMiniMode && _miniViewType == "copy")
            ApplyWindowMode("paste");

        var tcs = _conflictTcs;
        _conflictTcs = null;
        tcs?.TrySetResult(action);
    }

    private void ConflictAction_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string action)
            ResolveConflictModal(action);
    }

    private void BtnConflictCancel_Click(object? sender, RoutedEventArgs e) => ResolveConflictModal(null);
    private void BtnConflictHelp_Click(object? sender, RoutedEventArgs e) => ConflictHelpModal.IsVisible = true;
    private void BtnConflictHelpClose_Click(object? sender, RoutedEventArgs e) => ConflictHelpModal.IsVisible = false;

    private void RenderConflictModal(ConflictReport report)
    {
        ConflictSummary.Text = $"The destination already has {Pluralize(report.TotalConflicts, "file")} with the same names:";
        ConflictStatsPanel.Children.Clear();

        void AddPill(string text, string fg, string bg)
        {
            ConflictStatsPanel.Children.Add(new Border
            {
                Background = SolidColorBrush.Parse(bg),
                BorderBrush = SolidColorBrush.Parse("#333842"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2),
                Child = new TextBlock
                {
                    Text = text,
                    FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                    FontSize = 10.5,
                    Foreground = SolidColorBrush.Parse(fg)
                }
            });
        }

        if (report.NewerSrcCount > 0) AddPill($"{report.NewerSrcCount} newer in source", "#98c379", "#2498c379");
        if (report.OlderSrcCount > 0) AddPill($"{report.OlderSrcCount} older in source", "#e5c07b", "#1ae5c07b");
        if (report.DiffSizeCount > 0) AddPill($"{report.DiffSizeCount} different size", "#61afef", "#2461afef");
        if (report.SameCount > 0) AddPill($"{report.SameCount} identical", "#848b98", "#1e2025");
        if (report.ExistingFolders > 0) AddPill($"{Pluralize(report.ExistingFolders, "folder")} to merge", "#56b6c2", "#1a56b6c2");

        ConflictMirWarning.IsVisible = FlagMir.IsChecked == true;
        ConflictSampleCount.Text = report.TotalConflicts > report.Samples.Count
            ? $"Showing {report.Samples.Count} of {report.TotalConflicts}"
            : Pluralize(report.Samples.Count, "file");

        ConflictListPanel.Children.Clear();
        foreach (var item in report.Samples)
        {
            var (statusText, fg) = item.Status switch
            {
                "newer_source" => ("Source Newer", "#98c379"),
                "older_source" => ("Dest Newer", "#e5c07b"),
                "different" => ("Different Size", "#61afef"),
                _ => ("Identical", "#848b98")
            };

            var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var pathTb = new TextBlock
            {
                Text = string.IsNullOrEmpty(item.RelPath) ? item.Name : item.RelPath,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = SolidColorBrush.Parse("#dcdfe4"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(pathTb, 0);
            topGrid.Children.Add(pathTb);

            var badgePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            badgePanel.Children.Add(new TextBlock
            {
                Text = statusText,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 9.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = SolidColorBrush.Parse(fg)
            });

            if (item.SrcSize != item.DestSize)
            {
                var diff = item.SrcSize - item.DestSize;
                var delta = $"{(diff > 0 ? "+" : "-")}{FormatBytes(Math.Abs(diff))}";
                badgePanel.Children.Add(new TextBlock
                {
                    Text = delta,
                    FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                    FontSize = 9.5,
                    Foreground = SolidColorBrush.Parse("#56b6c2")
                });
            }
            Grid.SetColumn(badgePanel, 1);
            topGrid.Children.Add(badgePanel);

            var metaGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            var srcMeta = new TextBlock
            {
                Text = $"SRC: {FormatBytes(item.SrcSize)} · {FormatDateTime(item.SrcModifiedMs)}",
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 10,
                Foreground = SolidColorBrush.Parse("#848b98")
            };
            var dstMeta = new TextBlock
            {
                Text = $"DST: {FormatBytes(item.DestSize)} · {FormatDateTime(item.DestModifiedMs)}",
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 10,
                Foreground = SolidColorBrush.Parse("#848b98")
            };
            Grid.SetColumn(srcMeta, 0);
            Grid.SetColumn(dstMeta, 1);
            metaGrid.Children.Add(srcMeta);
            metaGrid.Children.Add(dstMeta);

            ConflictListPanel.Children.Add(new Border
            {
                Background = SolidColorBrush.Parse("#24272e"),
                BorderBrush = SolidColorBrush.Parse("#333842"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 5),
                Child = new StackPanel { Spacing = 3, Children = { topGrid, metaGrid } }
            });
        }

        var rem = report.TotalConflicts - report.Samples.Count;
        ConflictMoreBorder.IsVisible = rem > 0;
        if (rem > 0)
            ConflictMoreNote.Text = $"+ {Pluralize(rem, "more conflicting file")} not shown (your chosen action applies to all {report.TotalConflicts} files).";
    }

    // ==================== TAB 2: FAST DELETE EXECUTION ====================

    private void BtnApplyDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(InputDelete.Text))
        {
            var pendingDel = InputDelete.Text;
            InputDelete.Text = string.Empty;
            AddDeletePaths([pendingDel]);
        }

        if (_deleteItems.Count == 0 || _isDeleting) return;
        if (_isRunning || _isCheckingConflicts || _isTestingSpeed)
        {
            DeleteStatusText.Text = "Busy: wait for the active Copy or Speed Test operation to finish.";
            return;
        }

        var dirCount = _deleteItems.Count(i => i.IsDir);
        var fileCount = _deleteItems.Count - dirCount;
        ConfirmSummary.Text = $"You are about to permanently delete {Pluralize(dirCount, "folder")} (including all contents) and {Pluralize(fileCount, "file")}:";

        ConfirmListPanel.Children.Clear();
        foreach (var item in _deleteItems)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            row.Children.Add(new TextBlock
            {
                Text = item.IsDir ? "[FOLDER]" : "[FILE]",
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 10.5,
                FontWeight = FontWeight.Bold,
                Foreground = SolidColorBrush.Parse(item.IsDir ? "#e06c75" : "#848b98")
            });
            row.Children.Add(new TextBlock
            {
                Text = item.Path,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 11,
                Foreground = SolidColorBrush.Parse("#dcdfe4"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            ConfirmListPanel.Children.Add(row);
        }

        DeleteConfirmModal.IsVisible = true;
    }

    private void BtnConfirmCancel_Click(object? sender, RoutedEventArgs e) => DeleteConfirmModal.IsVisible = false;

    private async void BtnConfirmExecute_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_isDeleting || _deleteItems.Count == 0) return;
            DeleteConfirmModal.IsVisible = false;
            await ExecuteDeleteOperationAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] {ex.Message}");
        }
    }

    private async void BtnMiniDelApply_Click(object? sender, RoutedEventArgs e)
    {
        try { await ExecuteDeleteOperationAsync(); }
        catch (Exception ex) { AppendLog($"[ERROR] {ex.Message}"); }
    }

    private void BtnStopDelete_Click(object? sender, RoutedEventArgs e)
    {
        _deleteCts?.Cancel();
        AppendLog("[SYSTEM] Delete operation cancelled by user.");
    }

    private async Task ExecuteDeleteOperationAsync()
    {
        if (_isDeleting || _deleteItems.Count == 0) return;
        if (_isRunning || _isCheckingConflicts || _isTestingSpeed)
        {
            DeleteStatusText.Text = "Busy: wait for the active Copy or Speed Test operation to finish.";
            if (_miniViewType == "delete")
                MiniDelStatusText.Text = DeleteStatusText.Text;
            return;
        }

        CancelMiniAutoClose();
        _isDeleting = true;
        BtnApplyDelete.IsEnabled = false;
        BtnStopDelete.IsVisible = true;
        DeleteResultBadge.IsVisible = false;
        DeletePercentText.Text = "0%";
        DeleteSpeedText.Text = "0 items/s";
        DeleteProgressBar.Value = 0;
        DeleteProgressBar.IsIndeterminate = true;
        DeleteStatusText.Text = "Calculating folder contents...";
        ResetSpeedCharts(SpeedChartMode.Delete);

        if (_miniViewType == "delete")
        {
            BtnMiniDelApply.IsEnabled = false;
            BtnMiniDelCancel.IsEnabled = false;
            MiniDelResultBadge.IsVisible = false;
            MiniDelPercentText.Text = "0%";
            MiniDelProgressBar.Value = 0;
            MiniDelProgressBar.IsIndeterminate = true;
            MiniDelStatusText.Text = "Calculating folder contents...";
        }

        AppendLog($"[DELETE] Starting deletion of {Pluralize(_deleteItems.Count, "item")}...");

        _deleteCts?.Dispose();
        _deleteCts = new CancellationTokenSource();

        var engine = new FastDeleteEngine();
        engine.ProgressChanged += p => Dispatcher.UIThread.Post(() => HandleDeleteProgress(p));
        engine.LogReceived += line => Dispatcher.UIThread.Post(() => AppendLog(line));
        engine.Completed += summary => Dispatcher.UIThread.Post(() => HandleDeleteDone(summary));

        try
        {
            await engine.RunAsync(_deleteItems.Select(i => i.Path).ToList(), _deleteCts.Token);
        }
        catch (Exception ex)
        {
            _isDeleting = false;
            BtnStopDelete.IsVisible = false;
            BtnApplyDelete.IsEnabled = _deleteItems.Count > 0;
            DeleteProgressBar.IsIndeterminate = false;
            DeleteStatusText.Text = $"Error: {ex.Message}";
            if (_miniViewType == "delete")
            {
                BtnMiniDelApply.IsEnabled = _deleteItems.Count > 0;
                BtnMiniDelCancel.IsEnabled = true;
                MiniDelProgressBar.IsIndeterminate = false;
                MiniDelStatusText.Text = $"Error: {ex.Message}";
            }
            AppendLog($"[ERROR] {ex.Message}");
        }
    }

    private void HandleDeleteProgress(DeleteProgress p)
    {
        if (!_isDeleting) return;
        var pct = Math.Clamp(p.Percent, 0, 100);
        var pctText = $"{Math.Round(pct)}%";
        var speedText = p.SpeedItemsSec >= 10 ? $"{Math.Round(p.SpeedItemsSec):N0} items/s" : $"{p.SpeedItemsSec:0.0} items/s";

        DeleteProgressBar.IsIndeterminate = false;
        DeleteProgressBar.Value = pct;
        DeletePercentText.Text = pctText;
        DeleteSpeedText.Text = speedText;

        var curPart = !string.IsNullOrEmpty(p.CurrentPath) ? $" — {p.CurrentPath}" : "";
        var statusLine = $"Deleting ({p.DeletedItems}/{p.TotalItems} items){curPart}";
        DeleteStatusText.Text = statusLine;

        if (_miniViewType == "delete")
        {
            MiniDelProgressBar.IsIndeterminate = false;
            MiniDelProgressBar.Value = pct;
            MiniDelPercentText.Text = pctText;
            MiniDelStatusText.Text = statusLine;
        }

        RecordSpeedSample(pct, p.SpeedItemsSec, p.AvgItemsSec);
    }

    private void HandleDeleteDone(DeleteSummary summary)
    {
        var removeSet = new HashSet<string>(summary.DeletedPaths, StringComparer.OrdinalIgnoreCase);
        foreach (var skipped in summary.SkippedPaths)
            removeSet.Add(skipped);
        _deleteItems.RemoveAll(i => removeSet.Contains(i.Path));

        _isDeleting = false;
        BtnStopDelete.IsVisible = false;
        DeleteProgressBar.IsIndeterminate = false;

        var okCount = summary.DeletedPaths.Count;
        var skipCount = summary.SkippedPaths.Count;
        var errCount = summary.FailedPaths.Count;
        var allClean = !summary.Cancelled && errCount == 0;

        if (allClean)
        {
            DeleteProgressBar.Value = 100;
            DeletePercentText.Text = "100%";
        }

        RenderDeleteQueue();

        if (_miniViewType == "delete")
        {
            MiniDelProgressBar.IsIndeterminate = false;
            if (allClean)
            {
                MiniDelProgressBar.Value = 100;
                MiniDelPercentText.Text = "100%";
            }
            BtnMiniDelCancel.IsVisible = false;
            BtnMiniDelApply.IsVisible = false;
            BtnMiniDelDone.IsVisible = true;
        }

        string finalMsg;
        if (summary.Cancelled)
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Muted);
            MiniDelSpeedChart.SetTheme(SpeedChartTheme.Muted);
            SetDeleteResultBadge("stopped", "■ STOPPED", $"{okCount} deleted before cancellation");
            finalMsg = $"Cancelled by user ({okCount} deleted, {_deleteItems.Count} remaining).";
        }
        else if (errCount == 0 && okCount == 0 && skipCount > 0)
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Muted, 100);
            MiniDelSpeedChart.SetTheme(SpeedChartTheme.Muted, 100);
            SetDeleteResultBadge("stopped", $"SKIPPED ({skipCount})", $"{Pluralize(skipCount, "item")} not found on disk");
            finalMsg = $"Done: {Pluralize(skipCount, "item")} not found (skipped).";
        }
        else if (errCount == 0)
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Green, 100);
            MiniDelSpeedChart.SetTheme(SpeedChartTheme.Green, 100);
            var skipSuffix = skipCount > 0 ? $", {skipCount} skipped" : string.Empty;
            SetDeleteResultBadge("success", $"✓ DELETED ({okCount})", $"{Pluralize(okCount, "item")} permanently deleted{skipSuffix}");
            finalMsg = $"Done: {Pluralize(okCount, "item")} permanently deleted{skipSuffix}.";
        }
        else if (okCount > 0)
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Amber);
            MiniDelSpeedChart.SetTheme(SpeedChartTheme.Amber);
            SetDeleteResultBadge("warn", $"⚠ PARTIAL ({errCount} err)", $"{okCount} deleted, {errCount} failed");
            finalMsg = $"Done: {okCount} deleted, {errCount} failed (check Output Log).";
        }
        else
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Red);
            MiniDelSpeedChart.SetTheme(SpeedChartTheme.Red);
            SetDeleteResultBadge("error", $"✕ FAILED ({errCount})", $"All {errCount} items failed to delete");
            finalMsg = $"Done: {okCount} deleted, {errCount} failed (check Output Log).";
        }

        DeleteStatusText.Text = finalMsg;
        if (_miniViewType == "delete")
        {
            MiniDelStatusText.Text = finalMsg;
            if (allClean && ChkMiniDelAutoClose.IsChecked == true)
                ScheduleMiniAutoClose();
        }
    }

    // ==================== TAB 3: INTERNET SPEED TEST ====================

    private void BtnProfileQuick_Click(object? sender, RoutedEventArgs e)
    {
        if (_isTestingSpeed) return;
        _speedStandardProfile = false;
        BtnProfileQuick.Classes.Set("active", true);
        BtnProfileStandard.Classes.Set("active", false);
        SavePreferences();
    }

    private void BtnProfileStandard_Click(object? sender, RoutedEventArgs e)
    {
        if (_isTestingSpeed) return;
        _speedStandardProfile = true;
        BtnProfileQuick.Classes.Set("active", false);
        BtnProfileStandard.Classes.Set("active", true);
        SavePreferences();
    }

    private void BtnClearSpeedHistory_Click(object? sender, RoutedEventArgs e)
    {
        SpeedHistoryPanel.Children.Clear();
        SpeedHistoryScroll.IsVisible = false;
        SpeedHistoryEmpty.IsVisible = true;
    }

    private void AddSpeedHistoryRow(SpeedTestResult res)
    {
        SpeedHistoryEmpty.IsVisible = false;
        SpeedHistoryScroll.IsVisible = true;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*,*") };

        void AddCol(int col, string text, string colorHex, FontWeight weight = FontWeight.Normal)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, monospace"),
                FontSize = 11,
                FontWeight = weight,
                Foreground = SolidColorBrush.Parse(colorHex),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        AddCol(0, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), "#848b98");
        AddCol(1, $"↓ {res.DownloadMbps:0.0} Mbps", "#61afef", FontWeight.SemiBold);
        AddCol(2, $"↑ {res.UploadMbps:0.0} Mbps", "#56b6c2", FontWeight.SemiBold);
        AddCol(3, $"Ping {res.PingMs:0.0} ms", "#e5c07b");
        AddCol(4, $"Jitter {res.JitterMs:0.0} ms", "#dcdfe4");
        AddCol(5, res.Meta.ServerColo, "#98c379");

        var row = new Border
        {
            Background = SolidColorBrush.Parse("#2b2f38"),
            BorderBrush = SolidColorBrush.Parse("#333842"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6),
            Child = grid
        };

        SpeedHistoryPanel.Children.Insert(0, row);
        while (SpeedHistoryPanel.Children.Count > MaxSpeedHistoryRows)
            SpeedHistoryPanel.Children.RemoveAt(SpeedHistoryPanel.Children.Count - 1);
    }

    private async void BtnStartSpeedTest_Click(object? sender, RoutedEventArgs e)
    {
        if (_isTestingSpeed) return;
        if (_isRunning || _isCheckingConflicts || _isDeleting)
        {
            SpeedTestStatusText.Text = "Busy: wait for the active Copy or Delete operation to finish.";
            return;
        }

        _isTestingSpeed = true;
        _lastSpeedResult = null;
        BtnStartSpeedTest.IsEnabled = false;
        BtnStopSpeedTest.IsVisible = true;
        BtnCopySpeedResult.IsEnabled = false;
        SpeedTestResultBadge.IsVisible = false;

        SpeedPingValue.Text = "—";
        SpeedJitterValue.Text = "—";
        SpeedDownloadValue.Text = "—";
        SpeedUploadValue.Text = "—";
        SpeedDownloadSub.Text = "Peak: —";
        SpeedUploadSub.Text = "Peak: —";

        SpeedTestProgressBar.Foreground = SolidColorBrush.Parse("#56b6c2");
        SpeedTestProgressBar.Value = 0;
        SpeedTestProgressBar.IsIndeterminate = true;
        SpeedTestPercentText.Text = "0%";
        SpeedTestLiveMbpsText.Text = "0.0 Mbps";
        SpeedTestStatusText.Text = "Connecting to speed.cloudflare.com...";

        ResetSpeedCharts(SpeedChartMode.Network);

        _speedCts?.Dispose();
        _speedCts = new CancellationTokenSource();

        var engine = new SpeedTestEngine();
        engine.MetaLoaded += meta => Dispatcher.UIThread.Post(() =>
        {
            SpeedMetaIsp.Text = meta.Isp;
            SpeedMetaIp.Text = meta.ClientIp;
            SpeedMetaLocation.Text = meta.Location;
            SpeedMetaEdge.Text = meta.ServerColo;
            SpeedServerPill.Text = $"speed.cloudflare.com · {meta.ServerColo}";
        });
        engine.ProgressChanged += p => Dispatcher.UIThread.Post(() => HandleSpeedTestProgress(p));
        engine.LogReceived += line => Dispatcher.UIThread.Post(() => AppendLog(line));
        engine.Completed += res => Dispatcher.UIThread.Post(() => HandleSpeedTestDone(res));

        try
        {
            await engine.RunAsync(_speedStandardProfile, _speedCts.Token);
        }
        catch (Exception ex)
        {
            HandleSpeedTestDone(new SpeedTestResult { ErrorMessage = ex.Message });
        }
    }

    private void BtnStopSpeedTest_Click(object? sender, RoutedEventArgs e)
    {
        _speedCts?.Cancel();
    }

    private void HandleSpeedTestProgress(SpeedTestProgress p)
    {
        if (!_isTestingSpeed) return;

        var pct = Math.Clamp(p.Percent, 0, 100);
        SpeedTestProgressBar.IsIndeterminate = false;
        SpeedTestProgressBar.Value = pct;
        SpeedTestPercentText.Text = $"{Math.Round(pct)}%";
        SpeedTestStatusText.Text = p.StatusText;

        if (p.PingMs.HasValue)
            SpeedPingValue.Text = p.PingMs.Value.ToString("0.0", CultureInfo.InvariantCulture);
        if (p.JitterMs.HasValue)
            SpeedJitterValue.Text = p.JitterMs.Value.ToString("0.0", CultureInfo.InvariantCulture);
        if (p.DownloadMbps.HasValue)
            SpeedDownloadValue.Text = p.DownloadMbps.Value.ToString("0.0", CultureInfo.InvariantCulture);
        if (p.UploadMbps.HasValue)
            SpeedUploadValue.Text = p.UploadMbps.Value.ToString("0.0", CultureInfo.InvariantCulture);

        if (p.Phase == "download")
        {
            SpeedTestProgressBar.Foreground = SolidColorBrush.Parse("#61afef");
            SpeedTestLiveMbpsText.Text = $"{p.InstantMbps:0.0} Mbps";
            MainSpeedChart.SetTheme(SpeedChartTheme.Blue);
            RecordSpeedSample(pct, p.InstantMbps, p.AvgMbps);
        }
        else if (p.Phase == "upload")
        {
            SpeedTestProgressBar.Foreground = SolidColorBrush.Parse("#56b6c2");
            SpeedTestLiveMbpsText.Text = $"{p.InstantMbps:0.0} Mbps";
            MainSpeedChart.SetTheme(SpeedChartTheme.Teal);
            RecordSpeedSample(pct, p.InstantMbps, p.AvgMbps);
        }
    }

    private void HandleSpeedTestDone(SpeedTestResult res)
    {
        _isTestingSpeed = false;
        BtnStartSpeedTest.IsEnabled = true;
        BtnStopSpeedTest.IsVisible = false;
        SpeedTestProgressBar.IsIndeterminate = false;

        if (res.Cancelled)
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Muted);
            StyleResultBadge(SpeedTestResultBadge, "stopped", "■ STOPPED", "Speed test cancelled by user (Click to view Output Log)");
            SpeedTestStatusText.Text = "Speed test cancelled by user.";
            return;
        }

        if (!string.IsNullOrEmpty(res.ErrorMessage))
        {
            MainSpeedChart.SetTheme(SpeedChartTheme.Red);
            SpeedTestProgressBar.Foreground = SolidColorBrush.Parse("#e06c75");
            StyleResultBadge(SpeedTestResultBadge, "error", "✕ ERROR", $"{res.ErrorMessage} (Click to view Output Log)");
            SpeedTestStatusText.Text = $"Speed test failed: {res.ErrorMessage}";
            return;
        }

        _lastSpeedResult = res;
        BtnCopySpeedResult.IsEnabled = true;

        SpeedPingValue.Text = res.PingMs.ToString("0.0", CultureInfo.InvariantCulture);
        SpeedJitterValue.Text = res.JitterMs.ToString("0.0", CultureInfo.InvariantCulture);
        SpeedDownloadValue.Text = res.DownloadMbps.ToString("0.0", CultureInfo.InvariantCulture);
        SpeedUploadValue.Text = res.UploadMbps.ToString("0.0", CultureInfo.InvariantCulture);
        SpeedDownloadSub.Text = $"Peak: {res.PeakDownloadMbps:0.0} Mbps · {FormatBytes(res.DownloadedBytes)}";
        SpeedUploadSub.Text = $"Peak: {res.PeakUploadMbps:0.0} Mbps · {FormatBytes(res.UploadedBytes)}";

        AddSpeedHistoryRow(res);

        SpeedTestProgressBar.Foreground = SolidColorBrush.Parse("#98c379");
        SpeedTestProgressBar.Value = 100;
        SpeedTestPercentText.Text = "100%";
        SpeedTestLiveMbpsText.Text = $"{res.DownloadMbps:0.0} ↓ / {res.UploadMbps:0.0} ↑ Mbps";
        SpeedTestStatusText.Text = $"Done — {res.DownloadMbps:0.0} Mbps Down · {res.UploadMbps:0.0} Mbps Up · {res.PingMs:0.0} ms Ping";

        MainSpeedChart.SetTheme(SpeedChartTheme.Green, 100);
        StyleResultBadge(SpeedTestResultBadge, "success", "✓ DONE", "Internet speed test completed (Click to view Output Log)");
    }

    private async void BtnCopySpeedResult_Click(object? sender, RoutedEventArgs e)
    {
        if (_lastSpeedResult is null || Clipboard is null) return;
        var r = _lastSpeedResult;
        var summary =
            $"ZedCopy Speed Test ({DateTime.Now:yyyy-MM-dd HH:mm})\n" +
            $"Download : {r.DownloadMbps:0.00} Mbps (Peak: {r.PeakDownloadMbps:0.00} Mbps)\n" +
            $"Upload   : {r.UploadMbps:0.00} Mbps (Peak: {r.PeakUploadMbps:0.00} Mbps)\n" +
            $"Ping     : {r.PingMs:0.0} ms (Jitter: {r.JitterMs:0.0} ms)\n" +
            $"ISP      : {r.Meta.Isp} ({r.Meta.ClientIp})\n" +
            $"Server   : {r.Meta.ServerColo} — {r.Meta.Location}";

        try
        {
            await Clipboard.SetTextAsync(summary);
            SpeedTestStatusText.Text = "Speed test result copied to clipboard.";
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] Failed to copy result: {ex.Message}");
        }
    }

    private void ScheduleMiniAutoClose()
    {
        CancelMiniAutoClose();
        _miniAutoCloseCts = new CancellationTokenSource();
        var token = _miniAutoCloseCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, token);
                await Dispatcher.UIThread.InvokeAsync(Close);
            }
            catch { }
        });
    }

    private void CancelMiniAutoClose()
    {
        _miniAutoCloseCts?.Cancel();
        _miniAutoCloseCts?.Dispose();
        _miniAutoCloseCts = null;
    }

    // ==================== EXPLORER, TUTORIAL, ABOUT & UPDATER ====================

    private void RefreshContextMenuStatus(bool updateCheckboxes)
    {
        var status = ContextMenuService.GetStatus();
        var anyEnabled = status.PasteEnabled || status.DeleteEnabled;
        ExplorerMenuDot.IsVisible = anyEnabled;

        if (updateCheckboxes)
        {
            ChkCtxPaste.IsChecked = status.PasteEnabled;
            ChkCtxDelete.IsChecked = status.DeleteEnabled;
            CtxPathWarning.IsVisible = status.PathMismatch;

            if (anyEnabled)
            {
                var list = new List<string>();
                if (status.PasteEnabled) list.Add("Paste");
                if (status.DeleteEnabled) list.Add("Delete");
                CtxStatusText.Text = $"Enabled ({string.Join(" & ", list)}) for {status.RegisteredExe ?? status.CurrentExe}";
            }
            else
            {
                CtxStatusText.Text = "Not registered in Explorer right-click menu.";
            }
        }
    }

    private void BtnExplorerMenu_Click(object? sender, RoutedEventArgs e)
    {
        ExplorerModal.IsVisible = true;
        RefreshContextMenuStatus(updateCheckboxes: true);
    }

    private void BtnCtxClose_Click(object? sender, RoutedEventArgs e) => ExplorerModal.IsVisible = false;

    private void BtnCtxSave_Click(object? sender, RoutedEventArgs e)
    {
        BtnCtxSave.IsEnabled = false;
        BtnCtxSave.Content = "Applying...";
        try
        {
            var status = ContextMenuService.Apply(ChkCtxPaste.IsChecked == true, ChkCtxDelete.IsChecked == true);
            var anyEnabled = status.PasteEnabled || status.DeleteEnabled;
            ExplorerMenuDot.IsVisible = anyEnabled;
            CtxPathWarning.IsVisible = status.PathMismatch;
            CtxStatusText.Text = anyEnabled
                ? $"Saved! Active for {status.CurrentExe}"
                : "Removed ZedCopy entries from Explorer right-click menu.";
        }
        catch (Exception ex)
        {
            CtxStatusText.Text = $"Error: {ex.Message}";
        }
        finally
        {
            BtnCtxSave.IsEnabled = true;
            BtnCtxSave.Content = "Apply Changes";
        }
    }

    private void BtnTutorial_Click(object? sender, RoutedEventArgs e) => TutorialModal.IsVisible = true;
    private void BtnTutorialClose_Click(object? sender, RoutedEventArgs e) => TutorialModal.IsVisible = false;
    private void BtnAbout_Click(object? sender, RoutedEventArgs e) => AboutModal.IsVisible = true;
    private void BtnAboutClose_Click(object? sender, RoutedEventArgs e) => AboutModal.IsVisible = false;
    private void BtnBannerDismiss_Click(object? sender, RoutedEventArgs e) => UpdateBanner.IsVisible = false;

    private void BtnOpenGithub_Click(object? sender, RoutedEventArgs e) => SafeOpenUrl(UpdaterService.GitHubUrl);
    private void BtnOpenTelegram_Click(object? sender, RoutedEventArgs e) => SafeOpenUrl("https://t.me/AozoraKZ");

    private void SafeOpenUrl(string url)
    {
        try { UpdaterService.OpenExternalUrl(url); }
        catch (Exception ex) { AppendLog($"[ERROR] {ex.Message}"); }
    }

    private async void BtnCheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        try { await RunUpdateCheckAsync(isAuto: false); }
        catch (Exception ex) { AppendLog($"[UPDATE ERROR] {ex.Message}"); }
    }

    private async Task RunUpdateCheckAsync(bool isAuto)
    {
        if (_isCheckingUpdate || _isApplyingUpdate) return;
        _isCheckingUpdate = true;
        BtnCheckUpdate.IsEnabled = false;
        BtnCheckUpdate.Content = "Checking...";
        if (!isAuto)
            AboutUpdateStatus.Text = "Checking GitHub releases...";

        try
        {
            var result = await UpdaterService.CheckForUpdateAsync();
            var checkedTime = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

            if (result.UpdateAvailable)
            {
                _pendingUpdate = result;
                AboutUpdateDot.IsVisible = true;
                UpdateBannerText.Text = $"New version {result.LatestVersion} is available! (Current: {result.CurrentVersion})";
                UpdateBanner.IsVisible = true;
                BtnApplyUpdate.IsVisible = true;
                AboutUpdateStatus.Text = $"Update available: {result.LatestVersion} · Last checked: {checkedTime}";
            }
            else
            {
                _pendingUpdate = null;
                AboutUpdateDot.IsVisible = false;
                UpdateBanner.IsVisible = false;
                BtnApplyUpdate.IsVisible = false;
                AboutUpdateStatus.Text = $"{result.Message} · Last checked: {checkedTime}";
            }
        }
        catch (Exception ex)
        {
            if (!isAuto)
                AboutUpdateStatus.Text = $"Update check failed: {ex.Message}";
        }
        finally
        {
            _isCheckingUpdate = false;
            BtnCheckUpdate.IsEnabled = true;
            BtnCheckUpdate.Content = "Check App Update";
        }
    }

    private async void BtnApplyUpdate_Click(object? sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is null || _isApplyingUpdate) return;
        if (string.IsNullOrEmpty(_pendingUpdate.DownloadUrl))
        {
            SafeOpenUrl(_pendingUpdate.ReleaseUrl);
            return;
        }

        _isApplyingUpdate = true;
        BtnCheckUpdate.IsEnabled = false;
        BtnApplyUpdate.IsEnabled = false;
        BtnBannerUpdate.IsEnabled = false;
        BtnApplyUpdate.Content = "Updating...";
        BtnBannerUpdate.Content = "Updating...";

        try
        {
            await UpdaterService.ApplyPortableUpdateAsync(
                _pendingUpdate.DownloadUrl,
                _pendingUpdate.Sha256Url,
                _pendingUpdate.AssetName,
                status =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        AboutUpdateStatus.Text = status;
                        UpdateBannerText.Text = status;
                    });
                });
            Close();
        }
        catch (Exception ex)
        {
            _isApplyingUpdate = false;
            BtnCheckUpdate.IsEnabled = true;
            BtnApplyUpdate.IsEnabled = true;
            BtnBannerUpdate.IsEnabled = true;
            BtnApplyUpdate.Content = "Update & Restart";
            BtnBannerUpdate.Content = "Update & Restart";
            AboutUpdateStatus.Text = $"Update failed: {ex.Message}";
            UpdateBannerText.Text = $"Update failed: {ex.Message}";
            AppendLog($"[UPDATE ERROR] {ex.Message}");
        }
    }

    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;

        if (ConflictHelpModal.IsVisible)
            ConflictHelpModal.IsVisible = false;
        else if (ConflictModal.IsVisible)
            ResolveConflictModal(null);
        else if (DeleteConfirmModal.IsVisible)
            DeleteConfirmModal.IsVisible = false;
        else if (ExplorerModal.IsVisible)
            ExplorerModal.IsVisible = false;
        else if (TutorialModal.IsVisible)
            TutorialModal.IsVisible = false;
        else if (AboutModal.IsVisible)
            AboutModal.IsVisible = false;
    }

    // ==================== FORMATTING HELPERS ====================

    private static string DescribeConflictMode(string mode) => mode switch
    {
        "overwrite" => "Replace All (/IS /IT)",
        "skip" => "Skip Existing (/XC /XN /XO)",
        "newer" => "Replace If Newer (/XO)",
        _ => "Smart Sync (Robocopy Default)"
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var idx = Math.Min((int)Math.Floor(Math.Log(bytes) / Math.Log(1024)), units.Length - 1);
        var val = bytes / Math.Pow(1024, idx);
        return idx == 0 ? $"{val:0} {units[idx]}" : $"{val:0.0} {units[idx]}";
    }

    private static string FormatDateTime(long epochMs)
    {
        if (epochMs <= 0) return "Unknown";
        return DateTimeOffset.FromUnixTimeMilliseconds(epochMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Pluralize(long count, string singular, string? plural = null)
        => $"{count} {(count == 1 ? singular : plural ?? singular + "s")}";
}
