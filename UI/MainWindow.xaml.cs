using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Peel.Core;

namespace Peel.UI;

public sealed class TimelineBarItem
{
    public string Label { get; init; } = "";
    public string FreeLabel { get; init; } = "";
    public double BarHeightPixels { get; init; }
    public bool IsLowest { get; init; }
    public bool IsBelowSafety { get; init; }
}

public sealed class ThemeCardVm
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string FullToolTip { get; init; } = "";
    public bool IsSelected { get; init; }
    public Brush WindowBgBrush { get; init; } = Brushes.Black;
    public Brush SidebarBgBrush { get; init; } = Brushes.Black;
    public Brush Surface1BrushPreview { get; init; } = Brushes.Black;
    public Brush BorderBrushPreview { get; init; } = Brushes.Gray;
    public Brush AccentBrushPreview { get; init; } = Brushes.White;
    public Brush TextPrimaryPreview { get; init; } = Brushes.White;
    public Brush TextMutedPreview { get; init; } = Brushes.Gray;
}

public sealed class AccentChipVm
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsSelected { get; init; }
    public Brush SwatchBrush { get; init; } = Brushes.White;
}

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DriveSpaceItem> _drives = new();
    private readonly ObservableCollection<ArchiveEntry> _filteredEntries = new();
    private readonly ObservableCollection<QueueItem> _queue = new();
    private readonly ObservableCollection<QuickPlaceItem> _quickPlaces = new();
    private readonly ObservableCollection<LocalBrowserItem> _visibleBrowserItems = new();
    private readonly List<LocalBrowserItem> _allBrowserItems = new();
    private readonly Stack<string> _homeBackStack = new();
    private readonly Stack<string> _homeForwardStack = new();

    private readonly DispatcherTimer _driveTimer;
    private readonly DispatcherTimer _filterDebounceTimer;
    private readonly DispatcherTimer _homeFilterDebounceTimer;
    private readonly DispatcherTimer _ipcDebounceTimer;
    private readonly List<LaunchPayload> _pendingIpcPayloads = new();

    private AppSettings _settings = new();
    private UpdateCheckResult? _availableUpdate;
    private ArchiveInfo? _currentArchive;
    private ArchiveInfo? _virtualArchive;
    private string _virtualSubPath = "";
    private string? _virtualArchivePassword;
    private SpacePlan? _currentPlan;
    private ExtractionSummary? _lastSummary;
    private string? _currentPassword;
    private string _currentBrowsePath = "__DETECTED__";
    private CancellationTokenSource? _activeCts;
    private CancellationTokenSource? _homeScanCts;
    private bool _isBusy;
    private bool _suppressDestEvents;
    private bool _suppressSelectionRecalc;
    private bool _suppressHomeFilter;
    private bool _userToggledDeleteManually;
    private string _baseDestFolder = "";
    private int _logLineCount;

    private bool IsInVirtualArchive => _virtualArchive != null;

    private readonly LaunchPayload _startupPayload;

    public MainWindow(LaunchPayload? startupPayload = null)
    {
        InitializeComponent();

        _startupPayload = startupPayload ?? new LaunchPayload("open", new List<string>());

        DriveSpaceList.ItemsSource = _drives;
        QuickPlacesList.ItemsSource = _quickPlaces;
        HomeBrowserGrid.ItemsSource = _visibleBrowserItems;
        EntriesGrid.ItemsSource = _filteredEntries;
        QueueGrid.ItemsSource = _queue;
        _queue.CollectionChanged += (_, _) => UpdateQueueBadge();

        _driveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _driveTimer.Tick += async (_, _) => await RefreshDriveSpacesAsync();

        _filterDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _filterDebounceTimer.Tick += (_, _) => { _filterDebounceTimer.Stop(); ApplyEntryFilter(); };

        _homeFilterDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _homeFilterDebounceTimer.Tick += (_, _) => { _homeFilterDebounceTimer.Stop(); ApplyHomeFilter(); };

        _ipcDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _ipcDebounceTimer.Tick += async (_, _) =>
        {
            _ipcDebounceTimer.Stop();
            await ProcessMergedIpcPayloadsAsync();
        };

        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;
        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
    }

    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (_settings.AccentId.Equals("system", StringComparison.OrdinalIgnoreCase))
                {
                    ThemeManager.Apply(_settings);
                    RefreshAppearanceStudioUi();
                }
            });
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        LoadAndApplySettings();
        await RefreshDriveSpacesAsync();
        PopulateOverflowDriveCombo();
        InitializeEngineStatuses();
        RefreshContextMenuStatus();
        RefreshRecentArchivesUi();
        PopulateQuickPlaces();

        if (_startupPayload.Mode.Equals("themes", StringComparison.OrdinalIgnoreCase))
        {
            NavAppearance.IsChecked = true;
            _ = WarmDetectedCountBadgeAsync();
        }
        else if (_startupPayload.Mode.Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            NavSettings.IsChecked = true;
            _ = WarmDetectedCountBadgeAsync();
        }
        else if (_startupPayload.Mode.Equals("queue", StringComparison.OrdinalIgnoreCase))
        {
            NavQueue.IsChecked = true;
            if (_startupPayload.Files.Count > 0)
                await AddFilesToQueueAsync(_startupPayload.Files);
            _ = WarmDetectedCountBadgeAsync();
        }
        else if (_startupPayload.Files.Count > 0)
        {
            await HandleLaunchPayloadAsync(_startupPayload);
            // Still warm detected badge silently in background
            _ = WarmDetectedCountBadgeAsync();
        }
        else
        {
            await InitializeHomeBrowserStartupAsync();
        }

        if (_settings.AutoCheckUpdates)
            _ = CheckForUpdatesSilentOnStartupAsync();
    }

    private void LoadAndApplySettings()
    {
        _settings = AppSettings.Load();
        SevenZipEngine.CustomSevenZipPath = _settings.CustomSevenZipPath;
        FileManagerIntegration.CustomRustyFilesPath = _settings.CustomRustyFilesPath;
        QueueDestBox.Text = _settings.DefaultOutputRoot;
        AutoSubfolderCheck.IsChecked = _settings.CreateSubfolder;
        ConflictModeCombo.SelectedIndex = (int)_settings.ConflictMode;
        PostActionCombo.SelectedIndex = (int)_settings.PostAction;
        DoubleClickModeCombo.SelectedIndex = (int)_settings.ArchiveDoubleClickAction;
        FileManagerCombo.SelectedIndex = (int)_settings.PreferredFileManager;
        AutoTryVaultCheck.IsChecked = _settings.AutoTryPasswordVault;
        AutoCheckUpdatesToggle.IsChecked = _settings.AutoCheckUpdates;
        ConsoleDrawer.Visibility = _settings.ConsoleVisible ? Visibility.Visible : Visibility.Collapsed;
        ThemeManager.Apply(_settings);
        RefreshAppearanceStudioUi();
        RefreshFileManagerStatus();
        RefreshPasswordVaultUi();
        RefreshUpdateSettingsUi();

        // Restore window size/position clamped safely to virtual screen bounds
        Width = Math.Clamp(_settings.WindowWidth, MinWidth, SystemParameters.VirtualScreenWidth);
        Height = Math.Clamp(_settings.WindowHeight, MinHeight, SystemParameters.VirtualScreenHeight);
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue)
        {
            double l = _settings.WindowLeft.Value;
            double t = _settings.WindowTop.Value;
            if (l >= SystemParameters.VirtualScreenLeft - 50
                && t >= SystemParameters.VirtualScreenTop - 50
                && l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 150
                && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l;
                Top = t;
            }
        }
        if (_settings.WindowMaximized)
            WindowState = WindowState.Maximized;
    }

    private void SaveSettingsNow()
    {
        _settings.CustomSevenZipPath = SevenZipEngine.CustomSevenZipPath;
        _settings.CustomRustyFilesPath = FileManagerIntegration.CustomRustyFilesPath;
        _settings.PreferredFileManager = (PreferredFileManager)Math.Clamp(FileManagerCombo.SelectedIndex, 0, 2);
        _settings.ArchiveDoubleClickAction = (ArchiveDoubleClickAction)Math.Clamp(DoubleClickModeCombo.SelectedIndex, 0, 1);
        _settings.AutoTryPasswordVault = AutoTryVaultCheck.IsChecked == true;
        _settings.AutoCheckUpdates = AutoCheckUpdatesToggle.IsChecked == true;
        if (!string.IsNullOrWhiteSpace(QueueDestBox.Text))
            _settings.DefaultOutputRoot = QueueDestBox.Text.Trim();
        _settings.PreferredOverflowDrive = GetSelectedOverflowDrive();
        _settings.CreateSubfolder = AutoSubfolderCheck.IsChecked == true;
        _settings.ConflictMode = GetSelectedConflictMode();
        _settings.PostAction = GetSelectedPostAction();
        _settings.ConsoleVisible = ConsoleDrawer.Visibility == Visibility.Visible;
        _settings.WindowMaximized = WindowState == WindowState.Maximized;

        if (WindowState == WindowState.Normal)
        {
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
        }
        _settings.Save();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            // DPI-safe maximize inset matching Windows borderless chrome padding
            var pad = SystemParameters.WindowResizeBorderThickness;
            RootFrame.Margin = new Thickness(pad.Left + 2, pad.Top + 2, pad.Right + 2, pad.Bottom + 2);
            RootFrame.BorderThickness = new Thickness(0);
            MaxRestoreIcon.Data = (Geometry)FindResource("IconRestore");
            MaxRestoreBtn.ToolTip = "Restore";
        }
        else
        {
            RootFrame.Margin = new Thickness(0);
            RootFrame.BorderThickness = new Thickness(1);
            MaxRestoreIcon.Data = (Geometry)FindResource("IconMaximize");
            MaxRestoreBtn.ToolTip = "Maximize";
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isBusy)
        {
            bool abort = ConfirmDialog.Confirm(
                this,
                "Operation Running",
                "An extraction or verification is currently active. Stopping mid-run may leave partial files, and already-peeled RAR volumes cannot be restored.",
                confirmLabel: "Abort & Close",
                tone: DialogTone.Danger);
            if (!abort)
            {
                e.Cancel = true;
                return;
            }
            _activeCts?.Cancel();
        }
        _driveTimer.Stop();
        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        SaveSettingsNow();
    }

    // ==================== SINGLE-INSTANCE IPC RECEIVER ====================

    public void EnqueueExternalLaunch(LaunchPayload payload)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _pendingIpcPayloads.Add(payload);
            _ipcDebounceTimer.Stop();
            _ipcDebounceTimer.Start();

            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        });
    }

    private async Task ProcessMergedIpcPayloadsAsync()
    {
        if (_pendingIpcPayloads.Count == 0) return;
        string mode = _pendingIpcPayloads.Last().Mode;
        var allFiles = _pendingIpcPayloads.SelectMany(p => p.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _pendingIpcPayloads.Clear();
        await HandleLaunchPayloadAsync(new LaunchPayload(mode, allFiles));
    }

    private async Task HandleLaunchPayloadAsync(LaunchPayload payload)
    {
        if (payload.Files.Count == 0) return;

        if (payload.Mode.Equals("compress", StringComparison.OrdinalIgnoreCase))
        {
            await RunCreateArchiveWorkflowAsync(payload.Files);
            return;
        }

        // If launched or dropped with a folder, open it straight in Browse PC!
        if (payload.Files.Count == 1 && Directory.Exists(payload.Files[0]))
        {
            NavHome.IsChecked = true;
            await NavigateHomeAsync(payload.Files[0], pushHistory: false);
            return;
        }

        // Deduplicate sibling volume sets (e.g. user selected part1..part4 in Explorer!)
        var distinctPrimaries = payload.Files
            .Where(File.Exists)
            .Select(f => FormatHelper.DiscoverVolumeSet(f).PrimaryVolume)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctPrimaries.Count > 1)
        {
            await AddFilesToQueueAsync(distinctPrimaries);
            NavQueue.IsChecked = true;
            ShowToast($"Added {distinctPrimaries.Count} archives to Batch Queue");
            return;
        }

        if (distinctPrimaries.Count == 0) return;
        string target = distinctPrimaries[0];

        if (payload.Mode.Equals("explore", StringComparison.OrdinalIgnoreCase))
        {
            NavHome.IsChecked = true;
            await EnterVirtualArchiveAsync(target, pushHistory: false);
            return;
        }

        if (payload.Mode.Equals("browse", StringComparison.OrdinalIgnoreCase))
            NavBrowse.IsChecked = true;
        else
            NavExtract.IsChecked = true;

        await LoadArchiveAsync(target);
        if (_currentArchive == null) return;

        if (payload.Mode.Equals("stream-delete", StringComparison.OrdinalIgnoreCase))
        {
            _userToggledDeleteManually = true;
            DeletePartsCheck.IsChecked = true;
            VerifyFirstCheck.IsChecked = true;
            AutoOverflowCheck.IsChecked = true;
            ShowToast("Peel & Delete mode enabled — review Space Plan and start.");
        }
        else if (payload.Mode.Equals("verify", StringComparison.OrdinalIgnoreCase))
        {
            VerifyOnly_Click(this, new RoutedEventArgs());
        }
        else if (payload.Mode.Equals("smart-extract", StringComparison.OrdinalIgnoreCase))
        {
            // Anti-folder-bomb & anti-double-nesting Smart Extract
            bool needsSub = FormatHelper.ShouldCreateSmartSubfolder(_currentArchive);
            AutoSubfolderCheck.IsChecked = needsSub;
            UpdateDestBoxFromBase();
            RecalculateSpacePlan();
            StartExtract_Click(this, new RoutedEventArgs());
        }
    }

    // ==================== AMOLED TOAST NOTIFICATIONS ====================

    private void ShowToast(string message, DialogTone tone = DialogTone.Neutral)
    {
        Dispatcher.InvokeAsync(() =>
        {
            var dotColor = tone switch
            {
                DialogTone.Success => (Brush)FindResource("StatusOkBrush"),
                DialogTone.Warning => (Brush)FindResource("StatusWarnBrush"),
                DialogTone.Danger => (Brush)FindResource("StatusDangerBrush"),
                _ => (Brush)FindResource("PureWhiteBrush")
            };

            var toast = new Border
            {
                Background = (Brush)FindResource("PopupBgBrush"),
                BorderBrush = (Brush)FindResource("BorderSubtleBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 8, 0, 0),
                MaxWidth = 380,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 16, ShadowDepth = 4, Opacity = 0.55
                }
            };

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7, Height = 7, Fill = dotColor,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            });
            sp.Children.Add(new TextBlock
            {
                Text = message, Foreground = (Brush)FindResource("PureWhiteBrush"), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, MaxWidth = 320
            });
            toast.Child = sp;

            if (ToastHost.Children.Count >= 3)
                ToastHost.Children.RemoveAt(0);
            ToastHost.Children.Add(toast);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ToastHost.Children.Remove(toast);
            };
            timer.Start();
        });
    }

    // ==================== CHROME & NAVIGATION ====================

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaxRestoreWindow_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ViewHome == null || ViewExtract == null || ViewAppearance == null) return;
        ViewHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewExtract.Visibility = NavExtract.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewBrowse.Visibility = NavBrowse.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewQueue.Visibility = NavQueue.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewAppearance.Visibility = NavAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NavToHome_Click(object sender, RoutedEventArgs e) => NavHome.IsChecked = true;
    private void NavToExtract_Click(object sender, RoutedEventArgs e) => NavExtract.IsChecked = true;
    private void NavToBrowse_Click(object sender, RoutedEventArgs e) => NavBrowse.IsChecked = true;
    private void NavToQueue_Click(object sender, RoutedEventArgs e) => NavQueue.IsChecked = true;
    private void NavToAppearance_Click(object sender, RoutedEventArgs e) => NavAppearance.IsChecked = true;
    private void NavToSettings_Click(object sender, RoutedEventArgs e) => NavSettings.IsChecked = true;

    private void ChangeArchive_Click(object sender, RoutedEventArgs e) => NavHome.IsChecked = true;

    private void FocusPathBar_Click(object sender, RoutedEventArgs e)
    {
        NavHome.IsChecked = true;
        EnterPathEditMode();
    }

    private void ToggleConsole_Click(object sender, RoutedEventArgs e)
    {
        ConsoleDrawer.Visibility = ConsoleDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        SaveSettingsNow();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.O: OpenArchive_Click(sender, e); e.Handled = true; break;
                case Key.N: CreateArchive_Click(sender, e); e.Handled = true; break;
                case Key.H: OpenHashTool_Click(sender, e); e.Handled = true; break;
                case Key.T: VerifyOnly_Click(sender, e); e.Handled = true; break;
                case Key.E: StartExtract_Click(sender, e); e.Handled = true; break;
                case Key.L: FocusPathBar_Click(sender, e); e.Handled = true; break;
                case Key.J: ToggleConsole_Click(sender, e); e.Handled = true; break;
                case Key.F:
                    if (NavHome.IsChecked == true)
                    {
                        HomeFilterBox.Focus();
                        HomeFilterBox.SelectAll();
                        e.Handled = true;
                    }
                    else if (NavBrowse.IsChecked == true && BrowseGridHost.Visibility == Visibility.Visible)
                    {
                        FilterBox.Focus();
                        FilterBox.SelectAll();
                        e.Handled = true;
                    }
                    break;
            }
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && NavHome.IsChecked == true && Keyboard.FocusedElement is not TextBox)
        {
            if (!string.IsNullOrEmpty(HomeFilterBox.Text))
            {
                HomeFilterBox.Text = "";
                e.Handled = true;
            }
            else if (IsInVirtualArchive)
            {
                ExitVirtualArchive_Click(sender, e);
                e.Handled = true;
            }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && NavHome.IsChecked == true)
        {
            if (e.SystemKey == Key.Left) { HomeBack_Click(sender, e); e.Handled = true; }
            else if (e.SystemKey == Key.Right) { HomeForward_Click(sender, e); e.Handled = true; }
        }
        else if (e.Key == Key.F5)
        {
            RefreshDrives_Click(sender, e);
            if (NavHome.IsChecked == true) HomeRefresh_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.OemQuestion && Keyboard.Modifiers == ModifierKeys.None
                 && NavHome.IsChecked == true && Keyboard.FocusedElement is not TextBox)
        {
            HomeFilterBox.Focus();
            HomeFilterBox.SelectAll();
            e.Handled = true;
        }
    }

    // ==================== BROWSE PC (LIVE EXPLORER + VIRTUAL ARCHIVE BROWSING) ====================

    private string CurrentHistoryToken => IsInVirtualArchive
        ? $"__ARCH__|{_virtualArchive!.PrimaryPath}|{_virtualSubPath}"
        : _currentBrowsePath;

    private void PopulateQuickPlaces()
    {
        _quickPlaces.Clear();
        foreach (var place in LocalFileBrowser.GetQuickAccessPlaces())
            _quickPlaces.Add(place);
    }

    private async Task WarmDetectedCountBadgeAsync()
    {
        try
        {
            var detected = await LocalFileBrowser.ScanDetectedArchivesAsync(CancellationToken.None);
            UpdateDetectedBadge(detected.Count);
        }
        catch { }
    }

    private void UpdateDetectedBadge(int count)
    {
        NavHomeBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavHomeBadgeText.Text = count.ToString();
        NavHomeBadge.ToolTip = count == 1
            ? "1 archive set detected across Quick Access folders"
            : $"{count:N0} archive sets detected across Quick Access folders";
    }

    private async Task InitializeHomeBrowserStartupAsync()
    {
        try
        {
            HomeLoadingOverlay.Visibility = Visibility.Visible;
            var detected = await LocalFileBrowser.ScanDetectedArchivesAsync(CancellationToken.None);
            UpdateDetectedBadge(detected.Count);

            if (detected.Count > 0)
            {
                _virtualArchive = null;
                _virtualSubPath = "";
                _currentBrowsePath = "__DETECTED__";
                UpdateHomeChromeForDiskPath("__DETECTED__");
                BindHomeItems(detected);
                HomeLoadingOverlay.Visibility = Visibility.Collapsed;
                return;
            }
        }
        catch { }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string downloads = Path.Combine(userProfile, "Downloads");
        string fallback = Directory.Exists(downloads)
            ? downloads
            : (_drives.FirstOrDefault()?.DriveRoot ?? @"C:\");
        await NavigateHomeAsync(fallback, pushHistory: false);
    }

    private async Task NavigateByHistoryTokenAsync(string token)
    {
        if (token.StartsWith("__ARCH__|", StringComparison.Ordinal))
        {
            var parts = token.Split('|', 3);
            if (parts.Length >= 2 && File.Exists(parts[1]))
            {
                await EnterVirtualArchiveAsync(parts[1], parts.Length == 3 ? parts[2] : "", pushHistory: false);
                return;
            }
            string fallbackDir = parts.Length >= 2 ? (Path.GetDirectoryName(parts[1]) ?? "__DETECTED__") : "__DETECTED__";
            await NavigateHomeAsync(fallbackDir, pushHistory: false);
            return;
        }
        await NavigateHomeAsync(token, pushHistory: false);
    }

    private async Task NavigateHomeAsync(string targetPath, bool pushHistory = true)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return;

        bool isSpecial = targetPath is "__DETECTED__" or "__RECENT__";
        if (!isSpecial)
        {
            try { targetPath = Path.GetFullPath(targetPath); } catch { }
            if (!Directory.Exists(targetPath))
            {
                ShowToast($"Folder not found: {targetPath}", DialogTone.Warning);
                return;
            }
        }

        string curTok = CurrentHistoryToken;
        if (pushHistory && !string.IsNullOrWhiteSpace(curTok)
            && !string.Equals(curTok, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            _homeBackStack.Push(curTok);
            _homeForwardStack.Clear();
        }

        _virtualArchive = null;
        _virtualSubPath = "";
        _virtualArchivePassword = null;
        _currentBrowsePath = targetPath;
        ExitPathEditMode();
        UpdateHomeChromeForDiskPath(targetPath);

        _suppressHomeFilter = true;
        HomeFilterBox.Text = "";
        HomeFilterPlaceholder.Visibility = Visibility.Visible;
        _suppressHomeFilter = false;

        _homeScanCts?.Cancel();
        _homeScanCts?.Dispose();
        _homeScanCts = new CancellationTokenSource();
        var ct = _homeScanCts.Token;

        HomeLoadingOverlay.Visibility = Visibility.Visible;
        try
        {
            List<LocalBrowserItem> items;
            if (targetPath == "__DETECTED__")
            {
                items = await LocalFileBrowser.ScanDetectedArchivesAsync(ct);
                UpdateDetectedBadge(items.Count);
            }
            else if (targetPath == "__RECENT__")
            {
                items = await Task.Run(() => LocalFileBrowser.BuildRecentBrowserItems(_settings.RecentArchives), ct);
            }
            else
            {
                bool archivesOnly = HomeArchivesOnlyToggle.IsChecked == true;
                items = await LocalFileBrowser.EnumerateDirectoryAsync(targetPath, archivesOnly, ct);
            }

            if (ct.IsCancellationRequested) return;
            BindHomeItems(items);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppendLog($"Browse error ({targetPath}): {ex.Message}");
            BindHomeItems(new List<LocalBrowserItem>());
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                HomeLoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async Task EnterVirtualArchiveAsync(string archivePath, string subPath = "", bool pushHistory = true)
    {
        if (!File.Exists(archivePath))
        {
            ShowToast("Archive no longer exists.", DialogTone.Warning);
            return;
        }

        string targetTok = $"__ARCH__|{Path.GetFullPath(archivePath)}|{LocalFileBrowser.NormalizeVirtualPath(subPath)}";
        string curTok = CurrentHistoryToken;
        if (pushHistory && !string.IsNullOrWhiteSpace(curTok)
            && !string.Equals(curTok, targetTok, StringComparison.OrdinalIgnoreCase))
        {
            _homeBackStack.Push(curTok);
            _homeForwardStack.Clear();
        }

        string normSub = LocalFileBrowser.NormalizeVirtualPath(subPath);
        if (_virtualArchive != null
            && string.Equals(_virtualArchive.PrimaryPath, FormatHelper.DiscoverVolumeSet(archivePath).PrimaryVolume, StringComparison.OrdinalIgnoreCase))
        {
            _virtualSubPath = normSub;
            UpdateHomeChromeForVirtualArchive();
            ClearHomeFilterBox();
            BindHomeItems(LocalFileBrowser.ListVirtualArchiveFolder(_virtualArchive, _virtualSubPath));
            return;
        }

        _homeScanCts?.Cancel();
        _homeScanCts?.Dispose();
        _homeScanCts = new CancellationTokenSource();
        var ct = _homeScanCts.Token;

        HomeLoadingOverlay.Visibility = Visibility.Visible;
        try
        {
            var (info, pwd) = await InspectWithVaultAsync(archivePath, ct);
            if (info == null || ct.IsCancellationRequested) return;

            _virtualArchive = info;
            _virtualArchivePassword = pwd;
            _virtualSubPath = normSub;
            _settings.RecordRecentArchive(info);
            SaveSettingsNow();
            RefreshRecentArchivesUi();

            ExitPathEditMode();
            UpdateHomeChromeForVirtualArchive();
            ClearHomeFilterBox();
            BindHomeItems(LocalFileBrowser.ListVirtualArchiveFolder(info, _virtualSubPath));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppendLog($"Could not explore archive: {ex.Message}");
            ConfirmDialog.Alert(this, "Could Not Explore Archive", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                HomeLoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void ClearHomeFilterBox()
    {
        _suppressHomeFilter = true;
        HomeFilterBox.Text = "";
        HomeFilterPlaceholder.Visibility = Visibility.Visible;
        _suppressHomeFilter = false;
    }

    private void UpdateHomeChromeForDiskPath(string path)
    {
        bool isSpecial = path is "__DETECTED__" or "__RECENT__";
        HomeQuickPlacesBar.Visibility = Visibility.Visible;
        HomeArchiveRibbon.Visibility = Visibility.Collapsed;
        HomeDiskBottomPanel.Visibility = Visibility.Visible;
        HomeVirtualOverviewPanel.Visibility = Visibility.Collapsed;
        HomeBackBtn.IsEnabled = _homeBackStack.Count > 0;
        HomeForwardBtn.IsEnabled = _homeForwardStack.Count > 0;
        HomeArchivesOnlyToggle.Visibility = isSpecial ? Visibility.Collapsed : Visibility.Visible;

        bool canGoUp = false;
        if (!isSpecial)
        {
            try { canGoUp = Directory.GetParent(path.TrimEnd('\\')) != null; } catch { }
        }
        HomeUpBtn.IsEnabled = canGoUp;

        HomeBreadcrumbList.ItemsSource = LocalFileBrowser.BuildBreadcrumbs(path);
        HomeBreadcrumbScroll.ScrollToRightEnd();

        foreach (var p in _quickPlaces)
        {
            string normP = p.IsSpecial ? p.TargetPath : p.TargetPath.TrimEnd('\\');
            string normCur = isSpecial ? path : path.TrimEnd('\\');
            p.IsActive = string.Equals(normP, normCur, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void UpdateHomeChromeForVirtualArchive()
    {
        if (_virtualArchive == null) return;
        HomeQuickPlacesBar.Visibility = Visibility.Collapsed;
        HomeArchiveRibbon.Visibility = Visibility.Visible;
        HomeDiskBottomPanel.Visibility = Visibility.Collapsed;
        HomeVirtualOverviewPanel.Visibility = Visibility.Visible;
        HomeArchivesOnlyToggle.Visibility = Visibility.Collapsed;
        HomeBackBtn.IsEnabled = _homeBackStack.Count > 0;
        HomeForwardBtn.IsEnabled = _homeForwardStack.Count > 0;
        HomeUpBtn.IsEnabled = true; // Up from archive root exits back to parent folder!

        string fmtUpper = _virtualArchive.FormatLabel.ToUpperInvariant();
        VirtualArchiveFormatText.Text = fmtUpper;
        VirtualArchiveInfoText.Text = $"{_virtualArchive.FileCount:N0} files · {FormatHelper.FormatBytes(_virtualArchive.TotalUncompressedBytes)} unpacked"
            + (_virtualArchive.IsMultiVolume ? $" · {_virtualArchive.Volumes.Count} parts" : "");

        // Populate docked Archive Overview summary bar
        VirtualOverviewCompressed.Text = FormatHelper.FormatBytes(_virtualArchive.TotalCompressedBytes);
        VirtualOverviewVolumes.Text = _virtualArchive.IsMultiVolume
            ? $"{_virtualArchive.Volumes.Count} multi-part volumes"
            : "Single volume";
        VirtualOverviewUnpacked.Text = _virtualArchive.HasUnknownUncompressedSize
            ? "Unknown"
            : FormatHelper.FormatBytes(_virtualArchive.TotalUncompressedBytes);
        if (!_virtualArchive.HasUnknownUncompressedSize && _virtualArchive.TotalUncompressedBytes > 0)
        {
            double pct = Math.Clamp((double)_virtualArchive.TotalCompressedBytes / _virtualArchive.TotalUncompressedBytes * 100.0, 0, 999);
            VirtualOverviewRatio.Text = $"{pct:0.#}% of unpacked size";
        }
        else
        {
            VirtualOverviewRatio.Text = "Compressed stream";
        }
        int effectiveFolders = CountEffectiveFolders(_virtualArchive);
        VirtualOverviewCounts.Text = $"{_virtualArchive.FileCount:N0} files · {effectiveFolders:N0} folders";
        var largest = _virtualArchive.LargestFile;
        VirtualOverviewLargest.Text = largest != null
            ? $"Largest: {Path.GetFileName(largest.RelativePath)} ({FormatHelper.FormatBytes(largest.UncompressedSize)})"
            : "No nested files";
        var propTags = new List<string> { fmtUpper };
        if (_virtualArchive.IsSolid) propTags.Add("Solid");
        if (_virtualArchive.IsEncrypted) propTags.Add("Encrypted");
        if (propTags.Count == 1) propTags.Add("Standard");
        VirtualOverviewProps.Text = string.Join(" · ", propTags);

        HomeBreadcrumbList.ItemsSource = LocalFileBrowser.BuildVirtualArchiveBreadcrumbs(_virtualArchive.PrimaryPath, _virtualSubPath);
        HomeBreadcrumbScroll.ScrollToRightEnd();
    }

    private static int CountEffectiveFolders(ArchiveInfo info)
    {
        if (info.FolderCount > 0) return info.FolderCount;
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in info.Entries)
        {
            string norm = e.RelativePath.Replace('/', '\\').Trim('\\');
            int idx = norm.LastIndexOf('\\');
            while (idx > 0)
            {
                string parent = norm[..idx];
                if (!dirs.Add(parent)) break;
                idx = parent.LastIndexOf('\\');
            }
        }
        return dirs.Count;
    }

    private void BindHomeItems(List<LocalBrowserItem> items)
    {
        _allBrowserItems.Clear();
        _allBrowserItems.AddRange(items);
        ApplyHomeFilter();
    }

    private void ApplyHomeFilter()
    {
        _visibleBrowserItems.Clear();
        string q = HomeFilterBox.Text?.Trim() ?? "";
        HomeFilterPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        int archives = 0;
        int folders = 0;
        int files = 0;
        foreach (var item in _allBrowserItems)
        {
            if (string.IsNullOrEmpty(q)
                || item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.FormatBadge.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.LocationHint.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _visibleBrowserItems.Add(item);
                if (item.IsDirectory) folders++;
                else if (item.IsArchive) archives++;
                else files++;
            }
        }

        UpdateHomeSelectionSummary();

        if (_visibleBrowserItems.Count == 0)
        {
            HomeEmptyState.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(q))
            {
                HomeEmptyTitle.Text = $"No matches for \"{q}\"";
                HomeEmptyDesc.Text = "Try clearing the filter or browsing a different folder.";
                HomeEmptyActionBtn.Content = "Clear Filter";
            }
            else if (IsInVirtualArchive)
            {
                HomeEmptyTitle.Text = "This archive folder is empty";
                HomeEmptyDesc.Text = "Click Exit Archive or use the breadcrumbs above to return.";
                HomeEmptyActionBtn.Content = "Exit Archive";
            }
            else if (_currentBrowsePath == "__DETECTED__")
            {
                HomeEmptyTitle.Text = "No archives detected in Quick Access folders";
                HomeEmptyDesc.Text = "Browse your drives above or drop any archive onto this window.";
                HomeEmptyActionBtn.Content = "Browse Downloads";
            }
            else if (_currentBrowsePath == "__RECENT__")
            {
                HomeEmptyTitle.Text = "No recent archives yet";
                HomeEmptyDesc.Text = "Archives you inspect or unpack appear here for 1-click access.";
                HomeEmptyActionBtn.Content = "Browse Downloads";
            }
            else if (HomeArchivesOnlyToggle.IsChecked == true)
            {
                HomeEmptyTitle.Text = "No archives in this folder";
                HomeEmptyDesc.Text = "Toggle off 'Archives only' to see all files, or pick another folder.";
                HomeEmptyActionBtn.Content = "Show All Files";
            }
            else
            {
                HomeEmptyTitle.Text = "This folder is empty";
                HomeEmptyDesc.Text = "Drop archive files anywhere or navigate to another drive.";
                HomeEmptyActionBtn.Content = "Go Up One Folder";
            }
        }
        else
        {
            HomeEmptyState.Visibility = Visibility.Collapsed;
        }

        if (IsInVirtualArchive)
        {
            string loc = string.IsNullOrEmpty(_virtualSubPath)
                ? $"in {Path.GetFileName(_virtualArchive!.PrimaryPath)}"
                : $"in {_virtualSubPath}";
            HomeSummaryText.Text = $"{files} file(s) · {folders} folder(s) {loc}";
        }
        else
        {
            HomeSummaryText.Text = _currentBrowsePath switch
            {
                "__DETECTED__" => $"{archives} archive set(s) auto-detected across Quick Access",
                "__RECENT__" => $"{archives} recent archive(s)",
                _ => archives > 0 || files == 0
                    ? $"{archives} archive set(s) · {folders} folder(s)"
                    : $"{files} file(s) · {folders} folder(s)"
            };
        }
    }

    private void UpdateHomeSelectionSummary()
    {
        if (IsInVirtualArchive)
        {
            int sel = _allBrowserItems.Count(i => i.IsSelected);
            HomeQueueSelectedBtn.Visibility = Visibility.Collapsed;
            HomeCompressSelectedBtn.Visibility = Visibility.Collapsed;
            HomeExtractSelectedBtn.Visibility = sel > 0 ? Visibility.Visible : Visibility.Collapsed;
            HomeExtractSelectedLabel.Text = $"Extract Selected ({sel})";
            return;
        }

        HomeExtractSelectedBtn.Visibility = Visibility.Collapsed;
        int selAny = _allBrowserItems.Count(i => i.IsSelected);
        int selArcs = _allBrowserItems.Count(i => i.IsArchive && i.IsSelected);

        HomeCompressSelectedBtn.Visibility = selAny > 0 ? Visibility.Visible : Visibility.Collapsed;
        HomeCompressSelectedLabel.Text = $"Compress ({selAny})";

        HomeQueueSelectedBtn.Visibility = selArcs > 0 ? Visibility.Visible : Visibility.Collapsed;
        HomeQueueSelectedLabel.Text = $"Queue ({selArcs})";
    }

    private async Task ActivateBrowserItemAsync(LocalBrowserItem item, bool forcePlanner = false, bool forceExplore = false)
    {
        if (item.IsArchiveEntry)
        {
            if (item.IsDirectory)
            {
                await EnterVirtualArchiveAsync(item.PrimaryPath, item.VirtualRelativePath);
            }
            else
            {
                await QuickLookBrowserItemAsync(item);
            }
            return;
        }

        if (item.IsDirectory)
        {
            await NavigateHomeAsync(item.PrimaryPath);
            return;
        }

        if (!File.Exists(item.PrimaryPath))
        {
            ShowToast("File no longer exists — refreshing folder.", DialogTone.Warning);
            await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
            return;
        }

        if (item.IsArchive)
        {
            bool explore = forceExplore || (!forcePlanner && _settings.ArchiveDoubleClickAction == ArchiveDoubleClickAction.ExploreInside);
            if (explore)
            {
                await EnterVirtualArchiveAsync(item.PrimaryPath);
            }
            else
            {
                NavExtract.IsChecked = true;
                await LoadArchiveAsync(item.PrimaryPath);
            }
            return;
        }

        // Plain disk file -> Quick Look!
        await QuickLookBrowserItemAsync(item);
    }

    private async Task QuickLookBrowserItemAsync(LocalBrowserItem item)
    {
        if (item.IsDirectory) return;

        if (!item.IsArchiveEntry)
        {
            if (!File.Exists(item.PrimaryPath)) return;
            var dlg = new QuickLookDialog(item.PrimaryPath) { Owner = this };
            dlg.ShowDialog();
            return;
        }

        if (_isBusy || _virtualArchive == null) return;
        if (item.TotalSizeBytes > 50L * 1024 * 1024)
        {
            ShowToast("File is over 50 MiB — check it and click Extract Selected instead.", DialogTone.Warning);
            return;
        }

        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Preparing Quick Look for {item.DisplayName}...");
        try
        {
            string tempFile = await ArchiveInspector.ExtractSingleForPreviewAsync(
                _virtualArchive, item.VirtualRelativePath, _virtualArchivePassword, _activeCts.Token);
            var dlg = new QuickLookDialog(tempFile, item.DisplayName) { Owner = this };
            dlg.ShowDialog();
        }
        catch (Exception ex)
        {
            AppendLog($"Quick Look failed: {ex.Message}");
            ConfirmDialog.Alert(this, "Quick Look Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private async void HomeBack_Click(object sender, RoutedEventArgs e)
    {
        if (_homeBackStack.Count == 0) return;
        string prev = _homeBackStack.Pop();
        _homeForwardStack.Push(CurrentHistoryToken);
        await NavigateByHistoryTokenAsync(prev);
    }

    private async void HomeForward_Click(object sender, RoutedEventArgs e)
    {
        if (_homeForwardStack.Count == 0) return;
        string next = _homeForwardStack.Pop();
        _homeBackStack.Push(CurrentHistoryToken);
        await NavigateByHistoryTokenAsync(next);
    }

    private async void HomeUp_Click(object sender, RoutedEventArgs e)
    {
        if (IsInVirtualArchive)
        {
            if (string.IsNullOrEmpty(_virtualSubPath))
            {
                string parentDir = Path.GetDirectoryName(_virtualArchive!.PrimaryPath) ?? "__DETECTED__";
                await NavigateHomeAsync(parentDir);
            }
            else
            {
                int idx = _virtualSubPath.LastIndexOf('\\');
                string parentSub = idx > 0 ? _virtualSubPath[..idx] : "";
                await EnterVirtualArchiveAsync(_virtualArchive!.PrimaryPath, parentSub);
            }
            return;
        }

        if (_currentBrowsePath is "__DETECTED__" or "__RECENT__") return;
        try
        {
            var parent = Directory.GetParent(_currentBrowsePath.TrimEnd('\\'));
            if (parent != null) await NavigateHomeAsync(parent.FullName);
        }
        catch { }
    }

    private async void HomeRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (IsInVirtualArchive && _virtualArchive != null)
        {
            string path = _virtualArchive.PrimaryPath;
            string sub = _virtualSubPath;
            _virtualArchive = null;
            await EnterVirtualArchiveAsync(path, sub, pushHistory: false);
            return;
        }
        PopulateQuickPlaces();
        await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
    }

    private async void QuickPlace_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string target)
            await NavigateHomeAsync(target);
    }

    private async void HomeBreadcrumb_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is BreadcrumbSegment seg)
        {
            if (seg.IsInsideArchive)
                await EnterVirtualArchiveAsync(seg.FullPath, seg.VirtualSubPath);
            else
                await NavigateHomeAsync(seg.FullPath);
        }
    }

    private async void ExitVirtualArchive_Click(object sender, RoutedEventArgs e)
    {
        string dir = _virtualArchive != null
            ? (Path.GetDirectoryName(_virtualArchive.PrimaryPath) ?? _currentBrowsePath)
            : _currentBrowsePath;
        await NavigateHomeAsync(dir);
    }

    private async void VirtualArchiveOpenPlanner_Click(object sender, RoutedEventArgs e)
    {
        if (_virtualArchive == null) return;
        string path = _virtualArchive.PrimaryPath;
        NavExtract.IsChecked = true;
        await LoadArchiveAsync(path);
    }

    private async void VirtualArchivePeel_Click(object sender, RoutedEventArgs e)
    {
        if (_virtualArchive == null) return;
        await OpenArchiveInPeelModeAsync(_virtualArchive.PrimaryPath);
    }

    private async void VirtualArchiveSmartExtract_Click(object sender, RoutedEventArgs e)
    {
        if (_virtualArchive == null) return;
        await SmartExtractArchiveInPlaceAsync(_virtualArchive.PrimaryPath);
    }

    private void VirtualArchiveMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || _virtualArchive == null) return;
        string path = _virtualArchive.PrimaryPath;

        var menu = new ContextMenu();
        void AddItem(string header, Action clickAction)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => clickAction();
            menu.Items.Add(mi);
        }

        AddItem("Peel & Delete Parts...", () => _ = OpenArchiveInPeelModeAsync(path));
        AddItem("Verify Integrity (CRC32)", () => _ = VerifyArchiveFromHomeAsync(path));
        menu.Items.Add(new Separator());
        AddItem("Archive Explorer (Flat List)", () => _ = OpenInArchiveExplorerAsync(path));
        AddItem("Add to Batch Queue", () => _ = QueueSingleFromHomeAsync(path));
        menu.Items.Add(new Separator());
        AddItem("Compute Checksums (SHA-256 / MD5)...", () => OpenHashDialogFor(path));

        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async Task OpenInArchiveExplorerAsync(string path)
    {
        NavBrowse.IsChecked = true;
        await LoadArchiveAsync(path);
    }

    private async void HomeRecentChip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path && File.Exists(path))
            await EnterVirtualArchiveAsync(path);
        else
            ShowToast("Archive file was moved or deleted.", DialogTone.Warning);
    }

    private async void VirtualArchiveVerify_Click(object sender, RoutedEventArgs e)
    {
        if (_virtualArchive == null) return;
        string path = _virtualArchive.PrimaryPath;
        NavExtract.IsChecked = true;
        await LoadArchiveAsync(path);
        if (_currentArchive != null) VerifyOnly_Click(this, new RoutedEventArgs());
    }

    private async Task OpenArchiveInPeelModeAsync(string archivePath)
    {
        NavExtract.IsChecked = true;
        await LoadArchiveAsync(archivePath);
        if (_currentArchive != null)
        {
            _userToggledDeleteManually = true;
            DeletePartsCheck.IsChecked = true;
            VerifyFirstCheck.IsChecked = true;
            AutoOverflowCheck.IsChecked = true;
            ShowToast("Peel & Delete armed — review Space Plan and click Start.");
        }
    }

    private async Task SmartExtractArchiveInPlaceAsync(string archivePath)
    {
        if (_isBusy || !File.Exists(archivePath)) return;
        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Smart extracting {Path.GetFileName(archivePath)}...");
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            var (info, pwd) = await InspectWithVaultAsync(archivePath, _activeCts.Token);
            if (info == null) return;

            string baseDir = Path.GetDirectoryName(info.PrimaryPath) ?? _settings.DefaultOutputRoot;
            bool needsSub = FormatHelper.ShouldCreateSmartSubfolder(info);
            string dest = needsSub ? Path.Combine(baseDir, info.SuggestedFolderName) : baseDir;

            var plan = SpacePlanner.Analyze(info, dest, GetSelectedOverflowDrive());
            if (plan.Verdict != SpaceVerdict.FitsNormally)
            {
                // Tight space — safely route to Extract & Plan so user reviews Space Plan first!
                SetBusy(false, "Ready");
                NavExtract.IsChecked = true;
                await LoadArchiveAsync(info.PrimaryPath);
                ShowToast("Tight disk space — review Space Planner before extracting.", DialogTone.Warning);
                return;
            }

            var opts = new ExtractionOptions
            {
                DestinationFolder = dest,
                DeletePartsWhileExtracting = false,
                VerifyBeforeDelete = false,
                Password = pwd,
                AutoSubfolder = needsSub,
                ConflictMode = GetSelectedConflictMode()
            };

            var summary = await ArchiveInspector.ExtractAsync(info, opts, plan, progress, _activeCts.Token);
            _lastSummary = summary;
            ShowToast($"Extracted {summary.FilesExtracted:N0} files → {Path.GetFileName(dest)}", DialogTone.Success);
            if (!IsInVirtualArchive && NavHome.IsChecked == true)
                await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
        }
        catch (OperationCanceledException)
        {
            ShowToast("Smart extraction cancelled", DialogTone.Warning);
        }
        catch (Exception ex)
        {
            AppendLog($"Smart extract failed: {ex.Message}");
            ConfirmDialog.Alert(this, "Smart Extract Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private void RustyFilesPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        var menu = new ContextMenu();

        var openCur = new MenuItem { Header = "Open Current Folder in RustyFiles" };
        openCur.Click += OpenCurrentFolderInFm_Click;
        menu.Items.Add(openCur);

        var recents = FileManagerIntegration.ReadRustyFilesRecentFolders(6);
        if (recents.Count > 0)
        {
            menu.Items.Add(new Separator());
            var hdr = new MenuItem { Header = "RUSTYFILES RECENT FOLDERS", IsEnabled = false };
            menu.Items.Add(hdr);
            foreach (string dir in recents)
            {
                string label = Path.GetFileName(dir.TrimEnd('\\'));
                if (string.IsNullOrEmpty(label)) label = dir;
                var mi = new MenuItem { Header = label, InputGestureText = dir, Tag = dir };
                mi.Click += async (_, _) => await NavigateHomeAsync(dir);
                menu.Items.Add(mi);
            }
        }

        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async void DriveSidebar_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string root)
        {
            NavHome.IsChecked = true;
            await NavigateHomeAsync(root);
        }
    }

    private void HomePathBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d)
        {
            var cur = d;
            while (cur != null && cur != HomePathBarBorder)
            {
                if (cur is Button) return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        EnterPathEditMode();
    }

    private void EnterPathEditMode()
    {
        HomePathInput.Text = IsInVirtualArchive
            ? _virtualArchive!.PrimaryPath
            : (_currentBrowsePath is "__DETECTED__" or "__RECENT__"
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : _currentBrowsePath);
        HomeBreadcrumbScroll.Visibility = Visibility.Collapsed;
        HomePathInput.Visibility = Visibility.Visible;
        HomePathInput.Focus();
        HomePathInput.SelectAll();
    }

    private void ExitPathEditMode()
    {
        HomePathInput.Visibility = Visibility.Collapsed;
        HomeBreadcrumbScroll.Visibility = Visibility.Visible;
    }

    private async void HomePathInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            string raw = HomePathInput.Text.Trim().Trim('"');
            ExitPathEditMode();
            if (File.Exists(raw))
            {
                await EnterVirtualArchiveAsync(raw);
            }
            else if (Directory.Exists(raw))
            {
                await NavigateHomeAsync(raw);
            }
            else
            {
                ShowToast($"Path not found: {raw}", DialogTone.Warning);
            }
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ExitPathEditMode();
        }
    }

    private void HomePathInput_LostFocus(object sender, RoutedEventArgs e) => ExitPathEditMode();

    private void HomeFilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressHomeFilter) return;
        HomeFilterPlaceholder.Visibility = string.IsNullOrEmpty(HomeFilterBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _homeFilterDebounceTimer.Stop();
        _homeFilterDebounceTimer.Start();
    }

    private void HomeFilterBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HomeFilterBox.Text = "";
            HomeBrowserGrid.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _visibleBrowserItems.Count > 0)
        {
            HomeBrowserGrid.SelectedIndex = 0;
            HomeBrowserGrid.Focus();
            e.Handled = true;
        }
    }

    private async void HomeArchivesOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || IsInVirtualArchive) return;
        if (_currentBrowsePath is not ("__DETECTED__" or "__RECENT__"))
            await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
    }

    private void HomeRowCheck_Click(object sender, RoutedEventArgs e) => UpdateHomeSelectionSummary();

    private async void HomeRowExplore_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is LocalBrowserItem item)
            await ActivateBrowserItemAsync(item, forceExplore: true);
    }

    private async void HomeRowQuickLook_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is LocalBrowserItem item)
            await QuickLookBrowserItemAsync(item);
    }

    private void HomeRowDropdown_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not LocalBrowserItem item) return;

        var menu = new ContextMenu();
        void AddItem(string header, Action clickAction, string gesture = "")
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture };
            mi.Click += (_, _) => clickAction();
            menu.Items.Add(mi);
        }

        AddItem("Explore Folders", () => _ = EnterVirtualArchiveAsync(item.PrimaryPath), "Enter");
        AddItem("Archive Explorer (Flat List)", () => _ = OpenInArchiveExplorerAsync(item.PrimaryPath));
        AddItem("Extract & Plan...", () => { NavExtract.IsChecked = true; _ = LoadArchiveAsync(item.PrimaryPath); });
        AddItem("Extract Here", () => _ = SmartExtractArchiveInPlaceAsync(item.PrimaryPath));
        AddItem("Peel & Delete Parts...", () => _ = OpenArchiveInPeelModeAsync(item.PrimaryPath));
        AddItem("Verify Integrity (CRC32)", () => _ = VerifyArchiveFromHomeAsync(item.PrimaryPath));
        AddItem("Add to Batch Queue", () => _ = QueueSingleFromHomeAsync(item.PrimaryPath));
        menu.Items.Add(new Separator());
        AddItem("Compute Checksums (SHA-256 / MD5)...", () => OpenHashDialogFor(item.PrimaryPath));
        AddItem($"Show in {FileManagerIntegration.ActiveFileManagerLabel(_settings.PreferredFileManager)}",
            () => FileManagerIntegration.RevealItem(item.PrimaryPath, _settings.PreferredFileManager));
        AddItem("Copy Full Path", () => { Clipboard.SetText(item.PrimaryPath); ShowToast("Copied full path"); });

        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async Task VerifyArchiveFromHomeAsync(string path)
    {
        NavExtract.IsChecked = true;
        await LoadArchiveAsync(path);
        if (_currentArchive != null) VerifyOnly_Click(this, new RoutedEventArgs());
    }

    private async Task QueueSingleFromHomeAsync(string path)
    {
        await AddFilesToQueueAsync(new[] { path });
        NavQueue.IsChecked = true;
        ShowToast($"Added {Path.GetFileName(path)} to Batch Queue", DialogTone.Success);
    }

    private async void HomeBrowserGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d)
        {
            var cur = d;
            while (cur != null && cur != HomeBrowserGrid)
            {
                if (cur is CheckBox or Button) return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item)
            await ActivateBrowserItemAsync(item);
    }

    private async void HomeBrowserGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && HomeBrowserGrid.SelectedItem is LocalBrowserItem item)
        {
            e.Handled = true;
            await ActivateBrowserItemAsync(item);
        }
        else if (e.Key == Key.Space && HomeBrowserGrid.SelectedItem is LocalBrowserItem qlItem && !qlItem.IsDirectory)
        {
            e.Handled = true;
            await QuickLookBrowserItemAsync(qlItem);
        }
        else if (e.Key == Key.Back)
        {
            e.Handled = true;
            HomeUp_Click(sender, e);
        }
    }

    private async void HomeQueueSelected_Click(object sender, RoutedEventArgs e)
    {
        var paths = _allBrowserItems.Where(i => i.IsArchive && i.IsSelected).Select(i => i.PrimaryPath).ToList();
        if (paths.Count == 0) return;

        foreach (var item in _allBrowserItems) item.IsSelected = false;
        UpdateHomeSelectionSummary();

        await AddFilesToQueueAsync(paths);
        NavQueue.IsChecked = true;
        ShowToast($"Added {paths.Count} archive(s) to Batch Queue", DialogTone.Success);
    }

    private async void HomeCompressSelected_Click(object sender, RoutedEventArgs e)
    {
        var paths = _allBrowserItems.Where(i => i.IsSelected && !i.IsArchiveEntry).Select(i => i.PrimaryPath).ToList();
        foreach (var item in _allBrowserItems) item.IsSelected = false;
        UpdateHomeSelectionSummary();
        await RunCreateArchiveWorkflowAsync(paths);
    }

    private async void HomeExtractSelectedEntries_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _virtualArchive == null) return;
        var checkedItems = _allBrowserItems.Where(i => i.IsSelected && i.IsArchiveEntry).ToList();
        if (checkedItems.Count == 0 && HomeBrowserGrid.SelectedItem is LocalBrowserItem sel && sel.IsArchiveEntry)
            checkedItems.Add(sel);
        if (checkedItems.Count == 0)
        {
            ShowToast("Select at least one file or folder inside the archive first.", DialogTone.Warning);
            return;
        }

        var relPaths = LocalFileBrowser.CollectSubtreeRelativePaths(_virtualArchive, checkedItems);
        var dlg = new OpenFolderDialog { Title = "Extract Selected Items To Folder" };
        if (dlg.ShowDialog(this) != true) return;

        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Extracting {relPaths.Count:N0} selected item(s)...");
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            var summary = await ArchiveInspector.ExtractSelectedAsync(
                _virtualArchive, relPaths, dlg.FolderName, _virtualArchivePassword, GetSelectedConflictMode(), progress, _activeCts.Token);
            _lastSummary = summary;
            foreach (var item in _allBrowserItems) item.IsSelected = false;
            UpdateHomeSelectionSummary();
            ShowToast($"Extracted {summary.FilesExtracted:N0} item(s) → {Path.GetFileName(dlg.FolderName)}", DialogTone.Success);
        }
        catch (OperationCanceledException)
        {
            ShowToast("Selective extraction cancelled", DialogTone.Warning);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR extracting selected: {ex.Message}");
            ConfirmDialog.Alert(this, "Selective Extraction Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private async void HomeEmptyAction_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(HomeFilterBox.Text))
        {
            HomeFilterBox.Text = "";
            ApplyHomeFilter();
            return;
        }
        if (IsInVirtualArchive)
        {
            ExitVirtualArchive_Click(sender, e);
            return;
        }
        if (_currentBrowsePath is "__DETECTED__" or "__RECENT__")
        {
            string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            await NavigateHomeAsync(Directory.Exists(dl) ? dl : (_drives.FirstOrDefault()?.DriveRoot ?? @"C:\"));
            return;
        }
        if (HomeArchivesOnlyToggle.IsChecked == true)
        {
            HomeArchivesOnlyToggle.IsChecked = false;
            return;
        }
        HomeUp_Click(sender, e);
    }

    private void HomeContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var item = HomeBrowserGrid.SelectedItem as LocalBrowserItem;
        bool inArc = IsInVirtualArchive;
        bool isDiskArc = !inArc && item is { IsArchive: true };
        bool isDiskFile = !inArc && item is { IsDirectory: false };
        bool isArcFile = inArc && item is { IsDirectory: false };

        HomeCtxExplore.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxArchiveExplorer.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxPlanner.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxSmartExtract.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxPeel.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxVerify.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxQueue.Visibility = isDiskArc ? Visibility.Visible : Visibility.Collapsed;

        HomeCtxQuickLook.Visibility = (isDiskFile || isArcFile) ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxExtractEntry.Visibility = inArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxCompress.Visibility = (!inArc && item != null) ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxHash.Visibility = isDiskFile ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxReveal.Visibility = !inArc ? Visibility.Visible : Visibility.Collapsed;
        HomeCtxReveal.Header = $"Show in {FileManagerIntegration.ActiveFileManagerLabel(_settings.PreferredFileManager)}";
    }

    private async void HomeCtxExplore_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && item.IsArchive)
            await EnterVirtualArchiveAsync(item.PrimaryPath);
    }

    private async void HomeCtxArchiveExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && item.IsArchive)
            await OpenInArchiveExplorerAsync(item.PrimaryPath);
    }

    private async void HomeCtxOpen_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item)
            await ActivateBrowserItemAsync(item, forcePlanner: true);
    }

    private async void HomeCtxSmartExtract_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && item.IsArchive)
            await SmartExtractArchiveInPlaceAsync(item.PrimaryPath);
    }

    private async void HomeCtxPeel_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && item.IsArchive)
            await OpenArchiveInPeelModeAsync(item.PrimaryPath);
    }

    private async void HomeCtxVerify_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && item.IsArchive)
            await VerifyArchiveFromHomeAsync(item.PrimaryPath);
    }

    private async void HomeCtxQuickLook_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item)
            await QuickLookBrowserItemAsync(item);
    }

    private async void HomeCtxCompress_Click(object sender, RoutedEventArgs e)
    {
        var targets = HomeBrowserGrid.SelectedItems.OfType<LocalBrowserItem>()
            .Where(i => !i.IsArchiveEntry).Select(i => i.PrimaryPath).ToList();
        if (targets.Count > 0) await RunCreateArchiveWorkflowAsync(targets);
    }

    private void HomeCtxHash_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && !item.IsDirectory && !item.IsArchiveEntry)
            OpenHashDialogFor(item.PrimaryPath);
    }

    private async void HomeCtxQueue_Click(object sender, RoutedEventArgs e)
    {
        var targets = HomeBrowserGrid.SelectedItems.OfType<LocalBrowserItem>()
            .Where(i => i.IsArchive).Select(i => i.PrimaryPath).ToList();
        if (targets.Count == 0) return;
        await AddFilesToQueueAsync(targets);
        NavQueue.IsChecked = true;
        ShowToast($"Added {targets.Count} archive(s) to Batch Queue", DialogTone.Success);
    }

    private void HomeCtxReveal_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item && !item.IsArchiveEntry)
            FileManagerIntegration.RevealItem(item.PrimaryPath, _settings.PreferredFileManager);
    }

    private void HomeCtxCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (HomeBrowserGrid.SelectedItem is LocalBrowserItem item)
        {
            string copy = item.IsArchiveEntry ? item.VirtualRelativePath : item.PrimaryPath;
            Clipboard.SetText(copy);
            ShowToast(item.IsArchiveEntry ? "Copied archive relative path" : "Copied full path");
        }
    }

    private async void ExploreCurrentArchive_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive == null)
        {
            ShowToast("Load or pick an archive first.", DialogTone.Warning);
            return;
        }
        NavHome.IsChecked = true;
        await EnterVirtualArchiveAsync(_currentArchive.PrimaryPath);
    }

    private void OpenCurrentFolderInFm_Click(object sender, RoutedEventArgs e)
    {
        string dir = IsInVirtualArchive
            ? (Path.GetDirectoryName(_virtualArchive!.PrimaryPath) ?? "")
            : (_currentBrowsePath is "__DETECTED__" or "__RECENT__"
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                : _currentBrowsePath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            FileManagerIntegration.OpenFolder(dir, _settings.PreferredFileManager);
    }

    // ==================== POWER TOOLS: CREATE ARCHIVE, HASH CALCULATOR, VAULT, RUSTYFILES ====================

    private async void CreateArchive_Click(object sender, RoutedEventArgs e) =>
        await RunCreateArchiveWorkflowAsync(null);

    private async Task RunCreateArchiveWorkflowAsync(IEnumerable<string>? initialSources)
    {
        if (_isBusy) return;
        string? defaultDir = !IsInVirtualArchive && _currentBrowsePath is not ("__DETECTED__" or "__RECENT__") && Directory.Exists(_currentBrowsePath)
            ? _currentBrowsePath
            : _settings.DefaultOutputRoot;

        var dlg = new CreateArchiveDialog(initialSources, defaultDir) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.ResultOptions == null) return;

        var opts = dlg.ResultOptions;
        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Creating {Path.GetFileName(opts.OutputPath)}...");
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            var summary = await ArchiveCreator.CreateAsync(opts, progress, _activeCts.Token);
            ShowToast($"Created {Path.GetFileName(summary.OutputPath)} ({FormatHelper.FormatBytes(summary.OutputBytes)})", DialogTone.Success);
            if (NavHome.IsChecked == true && !IsInVirtualArchive)
                await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Archive creation cancelled.");
            ShowToast("Archive creation cancelled", DialogTone.Warning);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR creating archive: {ex.Message}");
            ConsoleDrawer.Visibility = Visibility.Visible;
            ConfirmDialog.Alert(this, "Create Archive Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private void OpenHashTool_Click(object sender, RoutedEventArgs e)
    {
        string? target = null;
        if (NavHome.IsChecked == true && !IsInVirtualArchive && HomeBrowserGrid.SelectedItem is LocalBrowserItem item && !item.IsDirectory && File.Exists(item.PrimaryPath))
            target = item.PrimaryPath;
        else if (_currentArchive != null && File.Exists(_currentArchive.PrimaryPath))
            target = _currentArchive.PrimaryPath;

        if (target == null)
        {
            var dlg = new OpenFileDialog { Title = "Select File to Compute Checksums", Filter = "All Files|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            target = dlg.FileName;
        }
        OpenHashDialogFor(target);
    }

    private void OpenHashDialogFor(string filePath)
    {
        if (!File.Exists(filePath)) return;
        var dlg = new HashDialog(filePath) { Owner = this };
        dlg.ShowDialog();
    }

    private void RefreshAppearanceStudioUi()
    {
        var activeTheme = ThemeManager.GetTheme(_settings.ThemeId);
        ActiveThemeCaption.Text = activeTheme.Name + (activeTheme.IsLight ? " (Light)" : " (Dark)");

        static SolidColorBrush Mk(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        ThemeCardsList.ItemsSource = ThemeManager.Themes.Select(t => new ThemeCardVm
        {
            Id = t.Id,
            Name = t.Name,
            Description = t.Description,
            FullToolTip = $"{t.Name} ({(t.IsLight ? "Light" : "Dark")}) — {t.Description}",
            IsSelected = t.Id.Equals(activeTheme.Id, StringComparison.OrdinalIgnoreCase),
            WindowBgBrush = Mk(t.ContentCanvas),
            SidebarBgBrush = Mk(t.SidebarBg),
            Surface1BrushPreview = Mk(t.Surface1),
            BorderBrushPreview = Mk(t.BorderSubtle),
            AccentBrushPreview = Mk(t.Accent),
            TextPrimaryPreview = Mk(t.TextPrimary),
            TextMutedPreview = Mk(t.TextMuted)
        }).ToList();

        var activeAccent = ThemeManager.GetAccent(_settings.AccentId);
        AccentSwatchesList.ItemsSource = ThemeManager.Accents.Select(a => new AccentChipVm
        {
            Id = a.Id,
            Name = a.Name,
            IsSelected = a.Id.Equals(activeAccent.Id, StringComparison.OrdinalIgnoreCase),
            SwatchBrush = Mk(a.Id switch
            {
                "default" => activeTheme.Accent,
                "system" => ThemeManager.GetWindowsAccentHex(activeTheme.IsLight),
                _ => a.SwatchHex
            })
        }).ToList();

        var activeFont = ThemeManager.GetFont(_settings.UiFontId);
        UiFontCalSans.IsChecked = activeFont.Id == "calsans";
        UiFontInter.IsChecked = activeFont.Id == "inter";
        UiFontSegoe.IsChecked = activeFont.Id == "segoe";

        DensityCompact.IsChecked = _settings.UiDensity == UiDensity.Compact;
        DensityComfortable.IsChecked = _settings.UiDensity == UiDensity.Comfortable;
        DensitySpacious.IsChecked = _settings.UiDensity == UiDensity.Spacious;

        CornerSharp.IsChecked = _settings.CornerStyle == CornerStyle.Sharp;
        CornerRounded.IsChecked = _settings.CornerStyle == CornerStyle.Rounded;
        CornerSoft.IsChecked = _settings.CornerStyle == CornerStyle.Soft;

        BorderSubtle.IsChecked = _settings.BorderContrast == BorderContrast.Subtle;
        BorderStandard.IsChecked = _settings.BorderContrast == BorderContrast.Standard;
        BorderHigh.IsChecked = _settings.BorderContrast == BorderContrast.High;

        Font90.IsChecked = _settings.FontScalePercent == 90;
        Font100.IsChecked = _settings.FontScalePercent == 100;
        Font110.IsChecked = _settings.FontScalePercent == 110;
        Font120.IsChecked = _settings.FontScalePercent == 120;
    }

    private void ApplyAndSaveAppearance(string? toastMsg = null)
    {
        ThemeManager.Apply(_settings);
        RefreshAppearanceStudioUi();
        SaveSettingsNow();
        if (!string.IsNullOrEmpty(toastMsg)) ShowToast(toastMsg);
    }

    private void ThemeCard_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id)
        {
            _settings.ThemeId = id;
            ApplyAndSaveAppearance($"Theme: {ThemeManager.GetTheme(id).Name}");
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id)
        {
            _settings.AccentId = id;
            ApplyAndSaveAppearance($"Accent: {ThemeManager.GetAccent(id).Name}");
        }
    }

    private void DensityOption_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out int v))
        {
            _settings.UiDensity = (UiDensity)v;
            ApplyAndSaveAppearance();
        }
    }

    private void CornerOption_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out int v))
        {
            _settings.CornerStyle = (CornerStyle)v;
            ApplyAndSaveAppearance();
        }
    }

    private void BorderOption_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out int v))
        {
            _settings.BorderContrast = (BorderContrast)v;
            ApplyAndSaveAppearance();
        }
    }

    private void FontScaleOption_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out int v))
        {
            _settings.FontScalePercent = v;
            ApplyAndSaveAppearance();
        }
    }

    private void UiFontOption_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id)
        {
            _settings.UiFontId = id;
            ApplyAndSaveAppearance($"Font: {ThemeManager.GetFont(id).Name}");
        }
    }

    private void ResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        _settings.ThemeId = "fluent-dark";
        _settings.AccentId = "default";
        _settings.UiFontId = "calsans";
        _settings.UiDensity = UiDensity.Comfortable;
        _settings.CornerStyle = CornerStyle.Rounded;
        _settings.BorderContrast = BorderContrast.Standard;
        _settings.FontScalePercent = 100;
        ApplyAndSaveAppearance("Reset to Fluent Dark defaults");
    }

    // ==================== AUTO-UPDATER & NEW VERSION DETECTOR ====================

    private void RefreshUpdateSettingsUi()
    {
        string cur = UpdateChecker.GetCurrentVersionString();
        var mode = UpdateChecker.DetectInstallMode();
        UpdateVersionPillText.Text = $"v{cur}";
        UpdateInstallModeText.Text = $"Install mode: {UpdateChecker.FormatInstallMode(mode)}";

        if (_availableUpdate is { IsUpdateAvailable: true, LatestRelease: not null })
        {
            UpdateStatusSummaryText.Text = $"New version available: {_availableUpdate.LatestRelease.TagName} (installed: v{cur}). Click Update to download & verify SHA-256.";
        }
        else if (_settings.LastUpdateCheckUtc.HasValue)
        {
            UpdateStatusSummaryText.Text = $"Up to date (v{cur}) · Last checked {_settings.LastUpdateCheckUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}";
        }
    }

    private async Task CheckForUpdatesSilentOnStartupAsync()
    {
        try
        {
            await Task.Delay(2500);
            var res = await UpdateChecker.CheckForUpdateAsync(CancellationToken.None);
            if (!string.IsNullOrEmpty(res.ErrorMessage)) return;

            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            SaveSettingsNow();

            if (res.IsUpdateAvailable && res.LatestRelease != null)
            {
                _availableUpdate = res;
                bool skipped = string.Equals(_settings.SkippedUpdateVersion, res.LatestRelease.VersionText, StringComparison.OrdinalIgnoreCase);
                await Dispatcher.InvokeAsync(() =>
                {
                    RefreshUpdateSettingsUi();
                    if (!skipped)
                    {
                        TitleUpdateText.Text = $"Update {res.LatestRelease.TagName}";
                        TitleUpdateBtn.Visibility = Visibility.Visible;
                        ShowToast($"Peel {res.LatestRelease.TagName} is available — click Update in the title bar.", DialogTone.Success);
                    }
                });
            }
            else
            {
                await Dispatcher.InvokeAsync(RefreshUpdateSettingsUi);
            }
        }
        catch { }
    }

    private async void CheckUpdatesNow_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesNowBtn.IsEnabled = false;
        CheckUpdatesBtnText.Text = "Checking...";
        UpdateStatusSummaryText.Text = "Checking GitHub Releases for a new version...";

        try
        {
            var res = await UpdateChecker.CheckForUpdateAsync(CancellationToken.None);
            if (!string.IsNullOrEmpty(res.ErrorMessage))
            {
                UpdateStatusSummaryText.Text = res.ErrorMessage;
                ShowToast(res.ErrorMessage, DialogTone.Warning);
                return;
            }

            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            SaveSettingsNow();

            if (res.IsUpdateAvailable && res.LatestRelease != null)
            {
                _availableUpdate = res;
                TitleUpdateText.Text = $"Update {res.LatestRelease.TagName}";
                TitleUpdateBtn.Visibility = Visibility.Visible;
                RefreshUpdateSettingsUi();
                ShowUpdateDialogFor(res);
            }
            else
            {
                _availableUpdate = null;
                TitleUpdateBtn.Visibility = Visibility.Collapsed;
                RefreshUpdateSettingsUi();
                ShowToast($"Peel v{res.CurrentVersion} is up to date!", DialogTone.Success);
            }
        }
        finally
        {
            CheckUpdatesNowBtn.IsEnabled = true;
            CheckUpdatesBtnText.Text = "Check for Updates Now";
        }
    }

    private void OpenAvailableUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is { IsUpdateAvailable: true, LatestRelease: not null })
            ShowUpdateDialogFor(_availableUpdate);
        else
            CheckUpdatesNow_Click(sender, e);
    }

    private void ShowUpdateDialogFor(UpdateCheckResult res)
    {
        bool isDark = !ThemeManager.GetTheme(_settings.ThemeId).IsLight;
        var dlg = new UpdateDialog(res, isDark) { Owner = this };
        dlg.ShowDialog();

        if (dlg.SkippedVersion && res.LatestRelease != null)
        {
            _settings.SkippedUpdateVersion = res.LatestRelease.VersionText;
            TitleUpdateBtn.Visibility = Visibility.Collapsed;
            SaveSettingsNow();
            ShowToast($"Skipped Peel {res.LatestRelease.TagName}");
        }
        else if (dlg.UpdateAppliedAndRestarting)
        {
            SaveSettingsNow();
            Application.Current.Shutdown();
        }
    }

    private void AutoCheckUpdatesToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) SaveSettingsNow();
    }

    private void OpenGitHubReleases_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(UpdateChecker.ReleasesPageUrl) { UseShellExecute = true });
    }

    private void RefreshFileManagerStatus()
    {
        string? rf = FileManagerIntegration.FindRustyFilesExe();
        bool useRf = FileManagerIntegration.ShouldUseRustyFiles(_settings.PreferredFileManager);
        if (rf != null)
        {
            RustyFilesPathBox.Text = rf;
            RustyStatusPillText.Text = useRf ? "RustyFiles Active" : "RustyFiles Ready";
            RustyStatusPillText.Foreground = useRf ? (Brush)FindResource("StatusOkBrush") : (Brush)FindResource("TextSecondaryBrush");
            RustyFilesPillBtn.Visibility = Visibility.Visible;
        }
        else
        {
            RustyFilesPathBox.Text = "(RustyFiles not detected — using Windows Explorer)";
            RustyStatusPillText.Text = "Windows Explorer";
            RustyStatusPillText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            RustyFilesPillBtn.Visibility = Visibility.Collapsed;
        }
        MenuOpenInFm.Header = $"Open Current Folder in {FileManagerIntegration.ActiveFileManagerLabel(_settings.PreferredFileManager)}";
    }

    private void DoubleClickModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) SaveSettingsNow();
    }

    private void FileManagerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        SaveSettingsNow();
        RefreshFileManagerStatus();
    }

    private void BrowseRustyFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Locate rustyfiles.exe", Filter = "RustyFiles|rustyfiles.exe|Executables|*.exe" };
        if (dlg.ShowDialog(this) == true)
        {
            FileManagerIntegration.CustomRustyFilesPath = dlg.FileName;
            SaveSettingsNow();
            RefreshFileManagerStatus();
            ShowToast("Saved RustyFiles companion path", DialogTone.Success);
        }
    }

    private void AutoTryVaultCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) SaveSettingsNow();
    }

    private void VaultInputs_Changed(object sender, RoutedEventArgs e)
    {
        if (VaultLabelPlaceholder != null)
            VaultLabelPlaceholder.Visibility = string.IsNullOrEmpty(VaultLabelBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (VaultPwdPlaceholder != null)
            VaultPwdPlaceholder.Visibility = string.IsNullOrEmpty(VaultPwdBox.Password) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void VaultPwdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddVaultPassword_Click(sender, e);
        }
    }

    private void RefreshPasswordVaultUi()
    {
        var items = PasswordStore.Load();
        VaultPasswordList.ItemsSource = items;
        if (VaultEmptyHint != null)
            VaultEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        VaultInputs_Changed(this, new RoutedEventArgs());
    }

    private void AddVaultPassword_Click(object sender, RoutedEventArgs e)
    {
        string pwd = VaultPwdBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            ShowToast("Enter a password to save to the DPAPI vault.", DialogTone.Warning);
            return;
        }
        PasswordStore.AddIfMissing(pwd, VaultLabelBox.Text.Trim());
        VaultLabelBox.Text = "";
        VaultPwdBox.Clear();
        RefreshPasswordVaultUi();
        ShowToast("Password encrypted & saved to Windows DPAPI vault", DialogTone.Success);
    }

    private void RemoveVaultPassword_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string pwd)
        {
            PasswordStore.Remove(pwd);
            RefreshPasswordVaultUi();
            ShowToast("Removed password from vault");
        }
    }

    // ==================== ENGINES, DRIVES & SETTINGS UI ====================

    private void InitializeEngineStatuses()
    {
        string appVer = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "2.0.0";
        try
        {
            string dllPath = UnrarNative.EnsureLoaded();
            int ver = UnrarNative.RARGetDllVersion();
            UnrarDot.Fill = (Brush)FindResource("StatusOkBrush");
            UnrarMiniStatus.Text = $"UnRAR v{ver}";
            UnrarInfoText.Text = $"Peel Version: v{appVer}\nUnRAR64 Status: Loaded & EV-Verified (API v{ver})\nBinary Path: {dllPath}\nSettings File: {AppSettings.GetSettingsFilePath()}";
            AppendLog($"Peel v{appVer} initialized · UnRAR64 API v{ver}");
        }
        catch (Exception ex)
        {
            UnrarDot.Fill = (Brush)FindResource("StatusDangerBrush");
            UnrarMiniStatus.Text = "UnRAR Err";
            UnrarInfoText.Text = $"Peel Version: v{appVer}\nERROR loading UnRAR64.dll: {ex.Message}";
            AppendLog($"ERROR: {ex.Message}");
        }

        RefreshSevenZipStatus();
    }

    private void RefreshSevenZipStatus()
    {
        string? sz = SevenZipEngine.FindSevenZipExe();
        if (sz != null)
        {
            SevenZipPathBox.Text = sz;
            SevenZipDot.Fill = (Brush)FindResource("StatusOkBrush");
            SevenZipMiniStatus.Text = "7-Zip";
        }
        else
        {
            SevenZipPathBox.Text = "(Not found — RAR & single ZIP archives still work built-in)";
            SevenZipDot.Fill = (Brush)FindResource("StatusWarnBrush");
            SevenZipMiniStatus.Text = "Built-in";
        }
    }

    private async Task RefreshDriveSpacesAsync()
    {
        var current = await Task.Run(() => SpacePlanner.GetFixedDrives());
        if (_drives.Count != current.Count || !_drives.Select(d => d.DriveRoot).SequenceEqual(current.Select(c => c.DriveRoot)))
        {
            _drives.Clear();
            foreach (var d in current) _drives.Add(d);
        }
        else
        {
            for (int i = 0; i < current.Count; i++)
            {
                _drives[i].TotalBytes = current[i].TotalBytes;
                _drives[i].FreeBytes = current[i].FreeBytes;
            }
        }
    }

    private void PopulateOverflowDriveCombo()
    {
        string? desired = _settings.PreferredOverflowDrive ?? GetSelectedOverflowDrive();
        OverflowDriveCombo.Items.Clear();
        OverflowDriveCombo.Items.Add("Auto (Best Available Drive)");
        foreach (var d in _drives)
        {
            string fsNote = d.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase) ? " · FAT32" : "";
            OverflowDriveCombo.Items.Add($"{d.DriveRoot} ({FormatHelper.FormatBytes(d.FreeBytes)} free{fsNote})");
        }
        OverflowDriveCombo.SelectedIndex = 0;
        if (!string.IsNullOrWhiteSpace(desired))
        {
            for (int i = 1; i < OverflowDriveCombo.Items.Count; i++)
            {
                if (OverflowDriveCombo.Items[i]?.ToString()?.StartsWith(desired, StringComparison.OrdinalIgnoreCase) == true)
                {
                    OverflowDriveCombo.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private string? GetSelectedOverflowDrive()
    {
        if (OverflowDriveCombo.SelectedIndex <= 0) return null;
        string? text = OverflowDriveCombo.SelectedItem?.ToString();
        return string.IsNullOrWhiteSpace(text) || text.Length < 3 ? null : text[..3];
    }

    private FileConflictMode GetSelectedConflictMode() => ConflictModeCombo.SelectedIndex switch
    {
        1 => FileConflictMode.Skip,
        2 => FileConflictMode.AutoRename,
        _ => FileConflictMode.Overwrite
    };

    private PostCompletionAction GetSelectedPostAction() => PostActionCombo.SelectedIndex switch
    {
        1 => PostCompletionAction.OpenOutputFolder,
        2 => PostCompletionAction.SleepPc,
        _ => PostCompletionAction.None
    };

    private void RefreshContextMenuStatus()
    {
        var (installed, count, regPath) = ContextMenuManager.GetStatus();
        string curExe = ContextMenuManager.GetCurrentExePath();

        if (!installed)
        {
            CtxDot.Fill = Brushes.Transparent;
            CtxDot.Stroke = (Brush)FindResource("BorderStrongBrush");
            CtxDot.StrokeThickness = 1.3;
            CtxMiniStatus.Foreground = (Brush)FindResource("TextMutedBrush");
            CtxSettingsPillText.Text = "Not Installed";
            CtxSettingsPillText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            CtxMenuDetailText.Text = $"Status: Not installed\nCurrent executable: {curExe}";
        }
        else
        {
            bool pathMatches = false;
            try
            {
                pathMatches = !string.IsNullOrWhiteSpace(regPath)
                    && string.Equals(Path.GetFullPath(regPath), Path.GetFullPath(curExe), StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            CtxDot.StrokeThickness = 0;
            CtxDot.Fill = pathMatches
                ? (Brush)FindResource("StatusOkBrush")
                : (Brush)FindResource("StatusWarnBrush");
            CtxMiniStatus.Foreground = (Brush)FindResource("TextSecondaryBrush");
            CtxSettingsPillText.Text = pathMatches ? $"Installed ({count} types)" : "Needs Update";
            CtxSettingsPillText.Foreground = pathMatches
                ? (Brush)FindResource("PureWhiteBrush")
                : (Brush)FindResource("StatusWarnBrush");

            CtxMenuDetailText.Text =
                $"Status: Installed ({count} archive extensions)\n" +
                $"Registered executable: {regPath}\n" +
                $"Current executable:    {curExe}" +
                (pathMatches ? "" : "\nNOTE: Executable path moved — click 'Install / Update Menu' to refresh.");
        }
    }

    private void RefreshRecentArchivesUi()
    {
        var existing = _settings.RecentArchives.Where(r => File.Exists(r.FullPath)).ToList();
        RecentArchivesList.ItemsSource = existing;
        RecentArchivesSection.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        HomeRecentChipsList.ItemsSource = existing.Take(4).ToList();
        HomeRecentChipsSection.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        RecentFilesMenu.Items.Clear();
        RecentFilesMenu.IsEnabled = existing.Count > 0;
        foreach (var r in existing)
        {
            var mi = new MenuItem { Header = r.FileName, InputGestureText = FormatHelper.FormatBytes(r.CompressedBytes), Tag = r.FullPath };
            mi.Click += RecentArchiveCard_Click;
            RecentFilesMenu.Items.Add(mi);
        }
    }

    private void UpdateQueueBadge()
    {
        int pending = _queue.Count(i => i.Status != QueueItemStatus.Completed);
        bool hasAny = _queue.Count > 0;
        bool hasDone = _queue.Any(i => i.Status == QueueItemStatus.Completed);
        NavQueueBadge.Visibility = pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavQueueBadgeText.Text = pending.ToString();
        NavQueueBadge.ToolTip = pending == 1
            ? "1 archive waiting in Batch Queue"
            : $"{pending:N0} archives waiting in Batch Queue";
        QueueEmptyState.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
        QueueMoveUpBtn.IsEnabled = hasAny;
        QueueMoveDownBtn.IsEnabled = hasAny;
        QueueRemoveBtn.IsEnabled = hasAny;
        QueueClearDoneBtn.IsEnabled = hasDone;
        long totalUnp = _queue.Where(i => i.Status != QueueItemStatus.Completed).Sum(i => i.UncompressedBytes);
        QueueSubtitle.Text = pending > 0
            ? $"{pending} archive(s) queued (~{FormatHelper.FormatBytes(totalUnp)} uncompressed). Double-click any row to inspect."
            : "Drop multiple archives to unpack sequentially. Multi-part sets are auto-grouped.";
    }

    private void UpdateOutputButtonState()
    {
        string dir = !string.IsNullOrWhiteSpace(DestPathBox.Text) ? DestPathBox.Text.Trim() : (_lastSummary?.DestinationFolder ?? "");
        bool exists = !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);
        OpenDestFolderBtn.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
        OpenDestFolderBtn.IsEnabled = exists;
    }

    private void AppendLog(string message)
    {
        void Write()
        {
            _logLineCount++;
            ConsoleToggleLabel.Text = $"Console ({_logLineCount})";
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            if (LogBox.Text.Length > 120_000) LogBox.Text = LogBox.Text[^60_000..];
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        }
        if (Dispatcher.CheckAccess()) Write();
        else Dispatcher.InvokeAsync(Write);
    }

    private void SetBusy(bool busy, string? status = null, bool showMissionControl = false)
    {
        _isBusy = busy;
        bool hasArchive = _currentArchive != null;
        StartExtractBtn.IsEnabled = !busy && hasArchive;
        VerifyOnlyBtn.IsEnabled = !busy && hasArchive;
        BrowseVerifyBtn.IsEnabled = !busy && hasArchive;
        AddCurrentToQueueBtn.IsEnabled = !busy && hasArchive;
        ExtractSelectedBtn.IsEnabled = !busy && hasArchive;
        StartQueueBtn.IsEnabled = !busy;

        DockCancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DockCancelBtn.IsEnabled = busy;
        FooterProgressHost.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        ActivityDot.Fill = busy
            ? (Brush)FindResource("PureWhiteBrush")
            : (hasArchive
                ? (Brush)FindResource("StatusOkBrush")
                : new SolidColorBrush(Color.FromRgb(82, 82, 91)));

        TaskbarProgress.ProgressState = busy ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.None;
        if (!busy) TaskbarProgress.ProgressValue = 0;

        if (busy && showMissionControl)
        {
            DropZoneHero.Visibility = Visibility.Collapsed;
            LoadedWorkspace.Visibility = Visibility.Collapsed;
            CompletionCard.Visibility = Visibility.Collapsed;
            LiveMissionControl.Visibility = Visibility.Visible;
            LiveVolumeList.ItemsSource = _currentArchive?.Volumes;
            UpdateStepperVisual(0);
        }

        if (busy)
        {
            _driveTimer.Start();
            if (!string.IsNullOrWhiteSpace(status)) ProgressStatusText.Text = status;
        }
        else
        {
            _driveTimer.Stop();
            _ = RefreshDriveSpacesAsync();
            UpdateOutputButtonState();
            if (!string.IsNullOrWhiteSpace(status)) ProgressStatusText.Text = status;
        }
    }

    private void UpdateStepperVisual(int activeStep)
    {
        var badges = new[] { StepBadge0, StepBadge1, StepBadge2, StepBadge3 };
        var labels = new[] { StepLabel0, StepLabel1, StepLabel2, StepLabel3 };
        for (int i = 0; i < 4; i++)
        {
            if (i < activeStep)
            {
                badges[i].BorderBrush = (Brush)FindResource("StatusOkBrush");
                labels[i].Foreground = (Brush)FindResource("StatusOkBrush");
            }
            else if (i == activeStep)
            {
                badges[i].BorderBrush = (Brush)FindResource("PureWhiteBrush");
                labels[i].Foreground = (Brush)FindResource("PureWhiteBrush");
            }
            else
            {
                badges[i].BorderBrush = (Brush)FindResource("BorderHairlineBrush");
                labels[i].Foreground = (Brush)FindResource("TextMutedBrush");
            }
        }
    }

    private void ApplyProgress(ProgressSnapshot snap)
    {
        void Update()
        {
            double pct = Math.Clamp(snap.Percent, 0, 100);
            MainProgressBar.Value = pct;
            LiveProgressBar.Value = pct;
            TaskbarProgress.ProgressValue = pct / 100.0;

            LiveBigPercent.Text = $"{pct:0.0}%";
            LivePhaseTitle.Text = snap.Phase;
            LiveCurrentItemText.Text = !string.IsNullOrWhiteSpace(snap.CurrentVolume)
                ? $"{snap.CurrentVolume}" + (!string.IsNullOrWhiteSpace(snap.CurrentItem) ? $"  ·  {snap.CurrentItem}" : "")
                : snap.CurrentItem;

            if (snap.SpeedBytesPerSec > 0) LiveSpeedText.Text = FormatHelper.FormatSpeed(snap.SpeedBytesPerSec);
            LiveEtaText.Text = FormatHelper.FormatEta(snap.Eta);
            if (snap.TotalBytes > 0)
                LiveBytesText.Text = $"{FormatHelper.FormatBytes(snap.BytesProcessed)} / {FormatHelper.FormatBytes(snap.TotalBytes)}";
            if (snap.SpaceReclaimedBytes > 0)
                LiveReclaimedText.Text = $"+{FormatHelper.FormatBytes(snap.SpaceReclaimedBytes)}";

            UpdateStepperVisual(snap.StepIndex);

            string volPart = string.IsNullOrWhiteSpace(snap.CurrentVolume) ? "" : $" [{snap.CurrentVolume}]";
            string itemPart = string.IsNullOrWhiteSpace(snap.CurrentItem) ? "" : $" — {snap.CurrentItem}";
            ProgressStatusText.Text = $"{snap.Phase}{volPart}{itemPart}";

            var sb = new StringBuilder();
            sb.Append($"{pct:0.0}%");
            if (snap.SpeedBytesPerSec > 0) sb.Append($" · {FormatHelper.FormatSpeed(snap.SpeedBytesPerSec)}");
            if (snap.Eta.HasValue) sb.Append($" · ETA {FormatHelper.FormatEta(snap.Eta)}");
            ProgressMetricsText.Text = sb.ToString();

            if (!string.IsNullOrWhiteSpace(snap.LogLine)) AppendLog(snap.LogLine);
        }

        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.InvokeAsync(Update);
    }

    private async Task<(string? Password, bool SaveToVault)> PromptPasswordWithVaultOptionAsync(string archiveName, string? errorHint = null)
    {
        return await Dispatcher.InvokeAsync(() =>
        {
            var dlg = new PasswordDialog(archiveName, errorHint) { Owner = this };
            return dlg.ShowDialog() == true ? (dlg.EnteredPassword, dlg.SaveToVault) : (null, false);
        });
    }

    private async Task<string?> PromptPasswordAsync(string archiveName, string? errorHint = null)
    {
        var (pwd, save) = await PromptPasswordWithVaultOptionAsync(archiveName, errorHint);
        if (!string.IsNullOrEmpty(pwd) && save)
        {
            PasswordStore.AddIfMissing(pwd, archiveName);
            _ = Dispatcher.InvokeAsync(RefreshPasswordVaultUi);
        }
        return pwd;
    }

    private async Task<(ArchiveInfo? Info, string? Password)> InspectWithVaultAsync(string selectedPath, CancellationToken ct)
    {
        try
        {
            var plain = await ArchiveInspector.InspectAsync(selectedPath, null, ct);
            return (plain, null);
        }
        catch (UnauthorizedAccessException)
        {
            // Silently try DPAPI encrypted password vault first when enabled!
            if (_settings.AutoTryPasswordVault)
            {
                foreach (var saved in PasswordStore.Load())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var unlocked = await ArchiveInspector.InspectAsync(selectedPath, saved.Password, ct);
                        ShowToast("Unlocked automatically via Password Vault", DialogTone.Success);
                        return (unlocked, saved.Password);
                    }
                    catch (UnauthorizedAccessException) { }
                }
            }

            string? pwdError = null;
            while (true)
            {
                var (entered, save) = await PromptPasswordWithVaultOptionAsync(Path.GetFileName(selectedPath), pwdError);
                if (string.IsNullOrEmpty(entered))
                {
                    AppendLog("Password entry cancelled.");
                    return (null, null);
                }

                try
                {
                    var unlocked = await ArchiveInspector.InspectAsync(selectedPath, entered, ct);
                    if (save)
                    {
                        PasswordStore.AddIfMissing(entered, Path.GetFileNameWithoutExtension(selectedPath));
                        RefreshPasswordVaultUi();
                    }
                    return (unlocked, entered);
                }
                catch (UnauthorizedAccessException)
                {
                    pwdError = "Incorrect password — please try again.";
                }
            }
        }
    }

    // ==================== ARCHIVE LOADING & SPACE PLANNER ====================

    private async Task LoadArchiveAsync(string selectedPath)
    {
        if (_isBusy) return;
        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Inspecting {Path.GetFileName(selectedPath)}...");
        MainProgressBar.Value = 0;
        ProgressMetricsText.Text = "Inspecting...";

        try
        {
            _currentPassword = null;
            _userToggledDeleteManually = false;

            var (info, usedPwd) = await InspectWithVaultAsync(selectedPath, _activeCts.Token);
            if (info == null) return;
            _currentPassword = usedPwd;

            _currentArchive = info;
            foreach (var entry in info.Entries)
            {
                entry.PropertyChanged += (_, args) =>
                {
                    if (!_suppressSelectionRecalc && args.PropertyName == nameof(ArchiveEntry.IsSelected))
                        Dispatcher.InvokeAsync(UpdateSelectedSummary);
                };
            }

            // Record in Recent Archives & persist
            _settings.RecordRecentArchive(info);
            SaveSettingsNow();
            RefreshRecentArchivesUi();

            // Show loaded Bento Workspace
            DropZoneHero.Visibility = Visibility.Collapsed;
            LiveMissionControl.Visibility = Visibility.Collapsed;
            CompletionCard.Visibility = Visibility.Collapsed;
            LoadedWorkspace.Visibility = Visibility.Visible;

            BrowseEmptyState.Visibility = Visibility.Collapsed;
            BrowseGridHost.Visibility = Visibility.Visible;

            ArchiveTitleText.Text = Path.GetFileName(info.PrimaryPath);
            ArchivePathSubText.Text = Path.GetDirectoryName(info.PrimaryPath) ?? "";
            TitleArchiveText.Text = Path.GetFileName(info.PrimaryPath);
            TitleArchivePill.Visibility = Visibility.Visible;

            if (!string.IsNullOrEmpty(info.SequenceWarning))
            {
                SequenceWarningBanner.Visibility = Visibility.Visible;
                SequenceWarningText.Text = info.SequenceWarning;
            }
            else
            {
                SequenceWarningBanner.Visibility = Visibility.Collapsed;
            }

            StatCompressed.Text = FormatHelper.FormatBytes(info.TotalCompressedBytes);
            StatVolumes.Text = info.Volumes.Count > 1 ? $"{info.Volumes.Count} volume parts" : "Single volume";
            StatVolumes.ToolTip = info.Volumes.Count > 0
                ? string.Join(Environment.NewLine, info.Volumes.Select((v, idx) => $"{idx + 1}. {v.FileName} ({FormatHelper.FormatBytes(v.CompressedBytes)})"))
                : null;
            StatUncompressed.Text = info.HasUnknownUncompressedSize ? "Unknown" : FormatHelper.FormatBytes(info.TotalUncompressedBytes);
            StatFormat.Text = info.FormatLabel.ToUpperInvariant() + (info.IsEncrypted ? " · Encrypted" : "") + (info.IsSolid ? " · Solid" : "");
            StatFileCount.Text = $"{info.FileCount:N0} files";
            var largest = info.LargestFile;
            int effFolders = CountEffectiveFolders(info);
            StatLargest.Text = largest != null
                ? $"Largest file: {FormatHelper.FormatBytes(largest.UncompressedSize)}"
                : $"{effFolders:N0} folders";

            BrowseSubtitle.Text = $"{Path.GetFileName(info.PrimaryPath)} — {info.FileCount:N0} files, {effFolders:N0} folders ({FormatHelper.FormatBytes(info.TotalUncompressedBytes)})";
            NavBrowseBadge.Visibility = Visibility.Visible;
            NavBrowseBadgeText.Text = info.FileCount.ToString("N0");
            NavBrowseBadge.ToolTip = $"{info.FileCount:N0} file(s) inside {Path.GetFileName(info.PrimaryPath)}";

            _baseDestFolder = Path.GetDirectoryName(info.PrimaryPath) ?? _settings.DefaultOutputRoot;
            UpdateDestBoxFromBase();

            ApplyEntryFilter();
            UpdateSelectedSummary();
            await RefreshDriveSpacesAsync();
            RecalculateSpacePlan();

            AppendLog($"Loaded {Path.GetFileName(info.PrimaryPath)} ({info.FormatLabel}, {info.FileCount:N0} files, {FormatHelper.FormatBytes(info.TotalUncompressedBytes)}).");
            ProgressMetricsText.Text = "";
        }
        catch (OperationCanceledException)
        {
            AppendLog("Inspection cancelled.");
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR inspecting archive: {ex.Message}");
            ConsoleDrawer.Visibility = Visibility.Visible;
            ConfirmDialog.Alert(this, "Could Not Open Archive", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, _currentArchive != null ? $"Loaded {Path.GetFileName(_currentArchive.PrimaryPath)}" : "Ready — drop any archive to begin");
        }
    }

    private void UpdateDestBoxFromBase()
    {
        if (_currentArchive == null) return;
        _suppressDestEvents = true;
        try
        {
            string full = AutoSubfolderCheck.IsChecked == true
                ? Path.Combine(_baseDestFolder, _currentArchive.SuggestedFolderName)
                : _baseDestFolder;
            DestPathBox.Text = full;
            DestPathBox.ToolTip = full;
            DestPathBox.CaretIndex = full.Length;
            DestPathBox.ScrollToEnd();
        }
        finally
        {
            _suppressDestEvents = false;
        }
        UpdateOutputButtonState();
    }

    private void RecalculateSpacePlan()
    {
        if (_currentArchive == null || string.IsNullOrWhiteSpace(DestPathBox.Text))
            return;

        try
        {
            string dest = DestPathBox.Text.Trim();
            DestPathBox.ToolTip = dest;
            UpdateOutputButtonState();

            var plan = SpacePlanner.Analyze(_currentArchive, dest, GetSelectedOverflowDrive());
            _currentPlan = plan;

            SpacePlanHeadline.Text = plan.Headline;
            SpacePlanDetails.Text = plan.UsesMeasuredVolumeSizes
                ? plan.Details + " (Exact verified per-volume sizing.)"
                : plan.Details;

            KpiFreeNow.Text = FormatHelper.FormatBytes(plan.DestFreeNow);
            KpiFreeNowSub.Text = $"on {plan.DestinationDrive}";

            long shownMin = plan.Verdict == SpaceVerdict.NeedsOverflowStaging
                ? plan.MinFreeWithOverflowOnDest
                : plan.MinFreeDuringStreamDelete;

            bool singleSimpleFit = plan.Verdict == SpaceVerdict.FitsNormally && _currentArchive.Volumes.Count <= 1;
            if (singleSimpleFit)
            {
                KpiSecondLabel.Text = "DISK NEEDED";
                KpiMinFree.Text = FormatHelper.FormatBytes(plan.EstimatedDiskBytes);
                KpiMinFreeSub.Text = "incl. cluster slack";
                KpiMinFree.Foreground = (Brush)FindResource("PureWhiteBrush");
            }
            else
            {
                KpiSecondLabel.Text = "LOWEST POINT";
                KpiMinFree.Text = FormatHelper.FormatBytes(shownMin);
                KpiMinFreeSub.Text = plan.Verdict == SpaceVerdict.NeedsOverflowStaging ? "with overflow staging" : "during peel";
                KpiMinFree.Foreground = shownMin >= 0
                    ? (Brush)FindResource("PureWhiteBrush")
                    : (Brush)FindResource("StatusDangerBrush");
            }

            KpiFinalKeep.Text = FormatHelper.FormatBytes(plan.FinalFreeIfKept);
            KpiFinalKeepDelta.Text = $"{FormatHelper.FormatSignedDelta(plan.FinalFreeIfKept - plan.DestFreeNow)} net";

            KpiFinalDelete.Text = FormatHelper.FormatBytes(plan.FinalFreeIfDeleted);
            KpiFinalDeleteDelta.Text = $"{FormatHelper.FormatSignedDelta(plan.FinalFreeIfDeleted - plan.DestFreeNow)} net";

            KpiFinalKeep.Foreground = plan.FinalFreeIfKept >= 0
                ? (Brush)FindResource("PureWhiteBrush")
                : (Brush)FindResource("StatusDangerBrush");
            KpiFinalDelete.Foreground = plan.FinalFreeIfDeleted >= 0
                ? (Brush)FindResource("PureWhiteBrush")
                : (Brush)FindResource("StatusDangerBrush");

            // Adaptive Disk Headroom Visual: Horizontal Impact Bar for single-vol / <1% swing; Slim Timeline for multi-vol!
            long maxPt = plan.TimelinePoints.Count > 0 ? plan.TimelinePoints.Max(p => p.FreeBytes) : plan.DestFreeNow;
            long minPt = plan.TimelinePoints.Count > 0 ? plan.TimelinePoints.Min(p => p.FreeBytes) : plan.DestFreeNow;
            bool tinyDelta = _currentArchive.Volumes.Count <= 1
                || plan.DestFreeNow <= 0
                || (double)(maxPt - minPt) / plan.DestFreeNow < 0.01;

            if (tinyDelta)
            {
                SpaceChartLabel.Text = $"DRIVE IMPACT ({plan.DestinationDrive})";
                DriveImpactBarHost.Visibility = Visibility.Visible;
                SpaceTimelineHost.Visibility = Visibility.Collapsed;

                double usedPct = plan.DestFreeNow > 0
                    ? Math.Clamp((double)plan.EstimatedDiskBytes / plan.DestFreeNow * 100.0, 2.0, 100.0)
                    : 100.0;
                DriveImpactBar.Value = usedPct;
                DriveImpactBar.Foreground = plan.FinalFreeIfKept >= 0
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("StatusDangerBrush");
                DriveImpactUsedText.Text = $"Needs {FormatHelper.FormatBytes(plan.EstimatedDiskBytes)} of {FormatHelper.FormatBytes(plan.DestFreeNow)} free";
                DriveImpactAfterText.Text = plan.FinalFreeIfKept >= 0
                    ? $"{FormatHelper.FormatBytes(plan.FinalFreeIfKept)} remaining"
                    : "Exceeds free space";
                DriveImpactAfterText.Foreground = plan.FinalFreeIfKept >= 0
                    ? (Brush)FindResource("StatusOkBrush")
                    : (Brush)FindResource("StatusDangerBrush");
            }
            else
            {
                SpaceChartLabel.Text = "PROJECTED FREE-SPACE TIMELINE";
                DriveImpactBarHost.Visibility = Visibility.Collapsed;
                SpaceTimelineHost.Visibility = Visibility.Visible;

                SpaceTimelineChart.ItemsSource = plan.TimelinePoints.Select(p => new TimelineBarItem
                {
                    Label = p.Label,
                    FreeLabel = p.FreeLabel,
                    BarHeightPixels = Math.Max(6, p.BarHeightFraction * 52.0),
                    IsLowest = p.IsLowest && p.FreeBytes < plan.DestFreeNow,
                    IsBelowSafety = p.IsBelowSafety
                }).ToList();
            }

            if (plan.Verdict == SpaceVerdict.NeedsOverflowStaging && plan.VolumesToStage.Count > 0)
            {
                OverflowCallout.Visibility = Visibility.Visible;
                OverflowCalloutText.Text =
                    $"Temporarily stages {string.Join(", ", plan.VolumesToStage.Select(v => v.FileName))} " +
                    $"({FormatHelper.FormatBytes(plan.VolumesToStage.Sum(v => v.CompressedBytes))}) → {plan.RecommendedOverflowDrive} " +
                    $"(keeps ≥ {FormatHelper.FormatBytes(plan.MinFreeWithOverflowOnDest)} free on {plan.DestinationDrive} and ≥ {FormatHelper.FormatBytes(plan.MinFreeWithOverflowOnStage)} free on {plan.RecommendedOverflowDrive}).";
            }
            else
            {
                OverflowCallout.Visibility = Visibility.Collapsed;
            }

            // Smart, safe DeleteParts default!
            switch (plan.Verdict)
            {
                case SpaceVerdict.FitsNormally:
                    VerdictBadgeText.Text = "FITS NORMALLY";
                    VerdictDot.Fill = (Brush)FindResource("StatusOkBrush");
                    SpacePlanCard.BorderBrush = (Brush)FindResource("BorderHairlineBrush");
                    AutoPeelBadge.Visibility = Visibility.Collapsed;
                    if (!_userToggledDeleteManually) DeletePartsCheck.IsChecked = false;
                    break;

                case SpaceVerdict.NeedsStreamDelete:
                    VerdictBadgeText.Text = "PEEL-IN-PLACE";
                    VerdictDot.Fill = (Brush)FindResource("PureWhiteBrush");
                    SpacePlanCard.BorderBrush = new SolidColorBrush(Color.FromRgb(82, 82, 91));
                    AutoPeelBadge.Visibility = Visibility.Visible;
                    if (!_userToggledDeleteManually) { DeletePartsCheck.IsChecked = true; VerifyFirstCheck.IsChecked = true; }
                    break;

                case SpaceVerdict.NeedsOverflowStaging:
                    VerdictBadgeText.Text = $"OVERFLOW → {plan.RecommendedOverflowDrive}";
                    VerdictDot.Fill = (Brush)FindResource("StatusWarnBrush");
                    SpacePlanCard.BorderBrush = new SolidColorBrush(Color.FromRgb(113, 86, 26));
                    AutoPeelBadge.Visibility = Visibility.Visible;
                    if (!_userToggledDeleteManually) { DeletePartsCheck.IsChecked = true; VerifyFirstCheck.IsChecked = true; AutoOverflowCheck.IsChecked = true; }
                    break;

                case SpaceVerdict.InsufficientSpace:
                    VerdictBadgeText.Text = "INSUFFICIENT SPACE";
                    VerdictDot.Fill = (Brush)FindResource("StatusDangerBrush");
                    SpacePlanCard.BorderBrush = new SolidColorBrush(Color.FromRgb(127, 29, 29));
                    AutoPeelBadge.Visibility = Visibility.Collapsed;
                    break;
            }

            bool deleteOn = DeletePartsCheck.IsChecked == true;
            UpdateVerifyRowState(deleteOn);
            StartExtractLabel.Text = deleteOn ? "Start Peel & Delete" : "Start Extraction";
        }
        catch { }
    }

    private void UpdateVerifyRowState(bool deleteOn)
    {
        VerifyRowTitle.SetResourceReference(TextBlock.ForegroundProperty, deleteOn ? "TextPrimaryBrush" : "TextSecondaryBrush");
        VerifyFirstCheck.IsEnabled = deleteOn;
        VerifyModePill.Visibility = deleteOn ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DeletePartsCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _userToggledDeleteManually = true;
        bool deleteOn = DeletePartsCheck.IsChecked == true;
        if (deleteOn)
            VerifyFirstCheck.IsChecked = true;
        UpdateVerifyRowState(deleteOn);
        StartExtractLabel.Text = deleteOn ? "Start Peel & Delete" : "Start Extraction";
    }

    // ==================== EXTRACTION & VERIFICATION ACTIONS ====================

    private async void StartExtract_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentArchive == null) return;
        string dest = DestPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dest))
        {
            ConfirmDialog.Alert(this, "Destination Missing", "Please choose a destination folder before extracting.", tone: DialogTone.Warning);
            return;
        }

        RecalculateSpacePlan();
        bool deleteParts = DeletePartsCheck.IsChecked == true;
        bool verifyFirst = VerifyFirstCheck.IsChecked == true;
        bool useOverflow = AutoOverflowCheck.IsChecked == true;

        if (_currentPlan?.Verdict == SpaceVerdict.InsufficientSpace)
        {
            ConfirmDialog.Alert(this, "Insufficient Disk Space", _currentPlan.Headline, _currentPlan.Details, DialogTone.Danger);
            return;
        }

        if (_currentPlan?.Verdict is SpaceVerdict.NeedsStreamDelete or SpaceVerdict.NeedsOverflowStaging && !deleteParts)
        {
            bool enable = ConfirmDialog.Confirm(
                this,
                "Tight Disk Space",
                $"Destination {_currentPlan.DestinationDrive} does not have enough free space to keep the archive parts.\n\nEnable 'Peel & Delete Parts On The Fly' so the extraction can fit?",
                _currentPlan.Headline,
                confirmLabel: "Enable & Continue",
                tone: DialogTone.Warning);
            if (!enable) return;
            DeletePartsCheck.IsChecked = true;
            VerifyFirstCheck.IsChecked = true;
            deleteParts = true;
            verifyFirst = true;
        }

        if (deleteParts)
        {
            string details =
                $"Destination:  {dest}\n" +
                $"Files:        {_currentArchive.FileCount:N0} ({FormatHelper.FormatBytes(_currentArchive.TotalUncompressedBytes)})\n" +
                $"Parts peeled: {_currentArchive.Volumes.Count} file(s) ({FormatHelper.FormatBytes(_currentArchive.TotalCompressedBytes)})\n" +
                $"CRC32 verify: {(verifyFirst ? "Enabled (before deleting)" : "SKIPPED")}" +
                (useOverflow && _currentPlan is { Verdict: SpaceVerdict.NeedsOverflowStaging, RecommendedOverflowDrive: not null }
                    ? $"\nOverflow:     {_currentPlan.VolumesToStage.Count} part(s) → {_currentPlan.RecommendedOverflowDrive}"
                    : "");

            bool ok = ConfirmDialog.Confirm(
                this,
                "Confirm Peel & Permanent Delete",
                "Peel will permanently delete each archive part as it finishes extracting. Already-deleted parts cannot be restored.",
                details,
                confirmLabel: "Start Peel & Delete",
                tone: DialogTone.Warning);
            if (!ok) return;
        }

        if (_currentArchive.IsEncrypted && string.IsNullOrEmpty(_currentPassword))
        {
            _currentPassword = await PromptPasswordAsync(Path.GetFileName(_currentArchive.PrimaryPath));
            if (string.IsNullOrEmpty(_currentPassword)) return;
        }

        NavExtract.IsChecked = true;
        _activeCts = new CancellationTokenSource();
        SetBusy(true, "Starting extraction...", showMissionControl: true);
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            var opts = new ExtractionOptions
            {
                DestinationFolder = dest,
                VerifyBeforeDelete = verifyFirst,
                DeletePartsWhileExtracting = deleteParts,
                UseOverflowStagingIfNeeded = useOverflow,
                ExplicitOverflowDrive = GetSelectedOverflowDrive(),
                Password = _currentPassword,
                AutoSubfolder = AutoSubfolderCheck.IsChecked == true,
                ConflictMode = GetSelectedConflictMode()
            };

            var summary = await ArchiveInspector.ExtractAsync(_currentArchive, opts, _currentPlan, progress, _activeCts.Token);
            _lastSummary = summary;

            ShowCompletionSummary(summary, deleteParts);
            ShowToast($"Extracted {summary.FilesExtracted:N0} files ({FormatHelper.FormatBytes(summary.BytesWritten)})", DialogTone.Success);

            var postAction = GetSelectedPostAction();
            if (postAction == PostCompletionAction.OpenOutputFolder && Directory.Exists(summary.DestinationFolder))
                FileManagerIntegration.OpenFolder(summary.DestinationFolder, _settings.PreferredFileManager);
            else if (postAction == PostCompletionAction.SleepPc)
                PowerHelper.SleepPc();
        }
        catch (OperationCanceledException)
        {
            AppendLog("Operation cancelled by user.");
            ShowToast("Operation cancelled", DialogTone.Warning);
            ReturnToLoadedOrHero();
        }
        catch (Exception ex)
        {
            TaskbarProgress.ProgressState = TaskbarItemProgressState.Error;
            AppendLog($"ERROR: {ex.Message}");
            ConsoleDrawer.Visibility = Visibility.Visible;
            ReturnToLoadedOrHero();
            ConfirmDialog.Alert(this, "Extraction Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private void ShowCompletionSummary(ExtractionSummary summary, bool partsDeleted)
    {
        LiveMissionControl.Visibility = Visibility.Collapsed;
        LoadedWorkspace.Visibility = Visibility.Collapsed;
        DropZoneHero.Visibility = Visibility.Collapsed;
        CompletionCard.Visibility = Visibility.Visible;

        CompleteSubtitle.Text = $"{summary.ArchiveName} → {summary.DestinationFolder}";
        CompleteFilesText.Text = $"{summary.FilesExtracted:N0} ({FormatHelper.FormatBytes(summary.BytesWritten)})";
        CompleteSpeedText.Text = $"{FormatHelper.FormatSpeed(summary.AvgSpeedBytesPerSec)} · {summary.Elapsed.TotalSeconds:0.1}s";
        CompleteReclaimedText.Text = summary.SpaceReclaimedBytes > 0
            ? $"+{FormatHelper.FormatBytes(summary.SpaceReclaimedBytes)} ({summary.VolumesDeleted} vol)"
            : "Kept archives";

        if (partsDeleted)
        {
            _currentArchive = null;
            _currentPlan = null;
            _filteredEntries.Clear();
            NavBrowseBadge.Visibility = Visibility.Collapsed;
            TitleArchivePill.Visibility = Visibility.Collapsed;
            BrowseEmptyState.Visibility = Visibility.Visible;
            BrowseGridHost.Visibility = Visibility.Collapsed;
        }
    }

    private void ReturnToLoadedOrHero()
    {
        LiveMissionControl.Visibility = Visibility.Collapsed;
        CompletionCard.Visibility = Visibility.Collapsed;
        if (_currentArchive != null)
        {
            LoadedWorkspace.Visibility = Visibility.Visible;
            DropZoneHero.Visibility = Visibility.Collapsed;
            RecalculateSpacePlan();
        }
        else
        {
            LoadedWorkspace.Visibility = Visibility.Collapsed;
            DropZoneHero.Visibility = Visibility.Visible;
        }
    }

    private void OpenCompletedFolder_Click(object sender, RoutedEventArgs e)
    {
        string? dir = _lastSummary?.DestinationFolder;
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            FileManagerIntegration.OpenFolder(dir, _settings.PreferredFileManager);
    }

    private async void DismissCompletion_Click(object sender, RoutedEventArgs e)
    {
        CompletionCard.Visibility = Visibility.Collapsed;
        if (_currentArchive != null)
        {
            LoadedWorkspace.Visibility = Visibility.Visible;
        }
        else
        {
            DropZoneHero.Visibility = Visibility.Visible;
            NavHome.IsChecked = true;
            await NavigateHomeAsync(_currentBrowsePath, pushHistory: false);
        }
    }

    private async void VerifyOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentArchive == null) return;

        if (_currentArchive.IsEncrypted && string.IsNullOrEmpty(_currentPassword))
        {
            _currentPassword = await PromptPasswordAsync(Path.GetFileName(_currentArchive.PrimaryPath));
            if (string.IsNullOrEmpty(_currentPassword)) return;
        }

        _activeCts = new CancellationTokenSource();
        SetBusy(true, "Verifying archive integrity (read-only)...", showMissionControl: NavExtract.IsChecked == true);
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            await ArchiveInspector.VerifyAsync(_currentArchive, _currentPassword, progress, _activeCts.Token);
            ReturnToLoadedOrHero();
            RecalculateSpacePlan();
            ShowToast($"CRC32 PASSED: {_currentArchive.FileCount:N0} files verified (0 errors)", DialogTone.Success);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Verification cancelled.");
            ReturnToLoadedOrHero();
            ShowToast("Verification cancelled", DialogTone.Warning);
        }
        catch (Exception ex)
        {
            TaskbarProgress.ProgressState = TaskbarItemProgressState.Error;
            AppendLog($"VERIFICATION FAILED: {ex.Message}");
            ConsoleDrawer.Visibility = Visibility.Visible;
            ReturnToLoadedOrHero();
            ConfirmDialog.Alert(this, "Integrity Verification Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private void CancelOp_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCts == null) return;
        DockCancelBtn.IsEnabled = false;
        ProgressStatusText.Text = "Stopping operation...";
        _activeCts.Cancel();
    }

    // ==================== ARCHIVE EXPLORER (DEBOUNCED, O(1) BULK SELECT, QUICK PREVIEW) ====================

    private void ApplyEntryFilter()
    {
        _filteredEntries.Clear();
        string q = FilterBox.Text?.Trim() ?? "";
        FilterPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        if (_currentArchive == null) return;
        foreach (var entry in _currentArchive.Entries)
        {
            if (string.IsNullOrEmpty(q) || entry.RelativePath.Contains(q, StringComparison.OrdinalIgnoreCase))
                _filteredEntries.Add(entry);
        }
        UpdateSelectedSummary();
    }

    private void UpdateSelectedSummary()
    {
        if (_currentArchive == null)
        {
            SelectedSummaryText.Text = "0 files selected";
            return;
        }
        int count = 0;
        long bytes = 0;
        foreach (var e in _currentArchive.Entries)
        {
            if (e.IsSelected && !e.IsDirectory) { count++; bytes += e.UncompressedSize; }
        }
        SelectedSummaryText.Text = $"{count:N0} file(s) selected ({FormatHelper.FormatBytes(bytes)})";
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterPlaceholder.Visibility = string.IsNullOrEmpty(FilterBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _filterDebounceTimer.Stop();
        _filterDebounceTimer.Start();
    }

    private void MasterSelectAll_Click(object sender, RoutedEventArgs e)
    {
        bool check = (sender as CheckBox)?.IsChecked == true;
        _suppressSelectionRecalc = true;
        try { foreach (var item in _filteredEntries) item.SetSelectedSilent(check); }
        finally { _suppressSelectionRecalc = false; }
        UpdateSelectedSummary();
    }

    private void SelectAllEntries_Click(object sender, RoutedEventArgs e)
    {
        _suppressSelectionRecalc = true;
        try { foreach (var item in _filteredEntries) item.SetSelectedSilent(true); }
        finally { _suppressSelectionRecalc = false; }
        UpdateSelectedSummary();
    }

    private void ClearEntries_Click(object sender, RoutedEventArgs e)
    {
        _suppressSelectionRecalc = true;
        try { foreach (var item in _filteredEntries) item.SetSelectedSilent(false); }
        finally { _suppressSelectionRecalc = false; }
        UpdateSelectedSummary();
    }

    private void InvertEntries_Click(object sender, RoutedEventArgs e)
    {
        _suppressSelectionRecalc = true;
        try { foreach (var item in _filteredEntries) item.SetSelectedSilent(!item.IsSelected); }
        finally { _suppressSelectionRecalc = false; }
        UpdateSelectedSummary();
    }

    private async void EntriesGrid_DoubleClick(object sender, MouseButtonEventArgs e) => await PreviewSelectedEntryAsync();
    private async void PreviewSelectedRow_Click(object sender, RoutedEventArgs e) => await PreviewSelectedEntryAsync();

    private async void EntriesGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            e.Handled = true;
            await PreviewSelectedEntryAsync();
        }
    }

    private async Task PreviewSelectedEntryAsync()
    {
        if (_isBusy || _currentArchive == null || EntriesGrid.SelectedItem is not ArchiveEntry entry || entry.IsDirectory)
            return;

        if (entry.UncompressedSize > 50L * 1024 * 1024)
        {
            ShowToast("File is over 50 MiB — use Extract Selected instead.", DialogTone.Warning);
            return;
        }

        if (_currentArchive.IsEncrypted && string.IsNullOrEmpty(_currentPassword))
        {
            _currentPassword = await PromptPasswordAsync(Path.GetFileName(_currentArchive.PrimaryPath));
            if (string.IsNullOrEmpty(_currentPassword)) return;
        }

        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Preparing Quick Look of {Path.GetFileName(entry.RelativePath)}...");
        try
        {
            string tempFile = await ArchiveInspector.ExtractSingleForPreviewAsync(_currentArchive, entry.RelativePath, _currentPassword, _activeCts.Token);
            var dlg = new QuickLookDialog(tempFile, Path.GetFileName(entry.RelativePath)) { Owner = this };
            dlg.ShowDialog();
        }
        catch (Exception ex)
        {
            AppendLog($"Preview failed: {ex.Message}");
            ConfirmDialog.Alert(this, "Preview Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    private void CopyEntryPath_Click(object sender, RoutedEventArgs e)
    {
        if (EntriesGrid.SelectedItem is ArchiveEntry entry)
        {
            Clipboard.SetText(entry.RelativePath);
            ShowToast("Copied relative path");
        }
    }

    private void CopyEntryCrc_Click(object sender, RoutedEventArgs e)
    {
        if (EntriesGrid.SelectedItem is ArchiveEntry entry && !string.IsNullOrEmpty(entry.CrcDisplay))
        {
            Clipboard.SetText(entry.CrcDisplay);
            ShowToast($"Copied CRC32: {entry.CrcDisplay}");
        }
    }

    private async void ExtractSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentArchive == null) return;
        var selected = _currentArchive.Entries.Where(x => x.IsSelected).Select(x => x.RelativePath).ToList();
        if (selected.Count == 0)
        {
            ShowToast("Select at least one file or folder first", DialogTone.Warning);
            return;
        }

        var dlg = new OpenFolderDialog { Title = "Select destination folder for selected items" };
        if (dlg.ShowDialog(this) != true) return;

        if (_currentArchive.IsEncrypted && string.IsNullOrEmpty(_currentPassword))
        {
            _currentPassword = await PromptPasswordAsync(Path.GetFileName(_currentArchive.PrimaryPath));
            if (string.IsNullOrEmpty(_currentPassword)) return;
        }

        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Extracting {selected.Count:N0} selected item(s)...");
        var progress = new Progress<ProgressSnapshot>(ApplyProgress);

        try
        {
            var summary = await ArchiveInspector.ExtractSelectedAsync(_currentArchive, selected, dlg.FolderName, _currentPassword, GetSelectedConflictMode(), progress, _activeCts.Token);
            _lastSummary = summary;
            ShowToast($"Extracted {summary.FilesExtracted:N0} selected file(s) to {Path.GetFileName(dlg.FolderName)}", DialogTone.Success);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Selective extraction cancelled.");
            ShowToast("Selective extraction cancelled", DialogTone.Warning);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR extracting selected: {ex.Message}");
            ConsoleDrawer.Visibility = Visibility.Visible;
            ConfirmDialog.Alert(this, "Selective Extraction Failed", ex.Message, tone: DialogTone.Danger);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
        }
    }

    // ==================== BATCH QUEUE ====================

    private async Task AddFilesToQueueAsync(IEnumerable<string> paths)
    {
        string baseOut = string.IsNullOrWhiteSpace(QueueDestBox.Text) ? _settings.DefaultOutputRoot : QueueDestBox.Text.Trim();
        bool makeSub = QueueSubfolderCheck.IsChecked == true;
        bool del = QueueDeleteCheck.IsChecked == true;
        bool verify = QueueVerifyCheck.IsChecked == true;

        var seenPrimary = new HashSet<string>(_queue.Select(q => q.PrimaryPath), StringComparer.OrdinalIgnoreCase);

        foreach (string p in paths)
        {
            if (!File.Exists(p)) continue;
            var (primary, vols, _) = FormatHelper.DiscoverVolumeSet(p);
            if (!seenPrimary.Add(primary)) continue;

            long comp = vols.Sum(v => v.CompressedBytes);
            long unp = 0;
            ArchiveEngineType engine = FormatHelper.IsRarPath(primary) ? ArchiveEngineType.Rar : ArchiveEngineType.SevenZip;

            try
            {
                var info = await ArchiveInspector.InspectAsync(primary, null, CancellationToken.None);
                unp = info.TotalUncompressedBytes;
                engine = info.Engine;
            }
            catch { }

            string dst = makeSub ? Path.Combine(baseOut, FormatHelper.GetSuggestedSubfolderName(primary)) : baseOut;
            _queue.Add(new QueueItem
            {
                PrimaryPath = primary,
                Engine = engine,
                VolumeCount = vols.Count,
                CompressedBytes = comp,
                UncompressedBytes = unp,
                DestinationFolder = dst,
                DeleteAfterOrDuring = del,
                VerifyFirst = verify
            });
            AppendLog($"Queued: {Path.GetFileName(primary)} ({vols.Count} part(s)) → {dst}");
        }
        UpdateQueueBadge();
    }

    private void AddCurrentToQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_currentArchive == null) return;
        string dst = string.IsNullOrWhiteSpace(DestPathBox.Text)
            ? Path.Combine(QueueDestBox.Text.Trim(), _currentArchive.SuggestedFolderName)
            : DestPathBox.Text.Trim();

        if (!_queue.Any(q => q.PrimaryPath.Equals(_currentArchive.PrimaryPath, StringComparison.OrdinalIgnoreCase)))
        {
            _queue.Add(new QueueItem
            {
                PrimaryPath = _currentArchive.PrimaryPath,
                Engine = _currentArchive.Engine,
                VolumeCount = _currentArchive.Volumes.Count,
                CompressedBytes = _currentArchive.TotalCompressedBytes,
                UncompressedBytes = _currentArchive.TotalUncompressedBytes,
                DestinationFolder = dst,
                DeleteAfterOrDuring = DeletePartsCheck.IsChecked == true,
                VerifyFirst = VerifyFirstCheck.IsChecked == true
            });
            AppendLog($"Added {Path.GetFileName(_currentArchive.PrimaryPath)} to Batch Queue.");
            UpdateQueueBadge();
        }
        NavQueue.IsChecked = true;
    }

    private void QueueDeleteCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (QueueVerifyCheck != null)
            QueueVerifyCheck.IsEnabled = QueueDeleteCheck.IsChecked == true;
    }

    private async void QueueGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (QueueGrid.SelectedItem is QueueItem item && File.Exists(item.PrimaryPath))
        {
            NavExtract.IsChecked = true;
            await LoadArchiveAsync(item.PrimaryPath);
        }
    }

    private async void AddQueueFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Archives to Queue",
            Multiselect = true,
            Filter = "Archives|*.rar;*.r00;*.zip;*.z01;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.xz;*.iso;*.cab;*.wim;*.001|All Files|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            await AddFilesToQueueAsync(dlg.FileNames);
            NavQueue.IsChecked = true;
        }
    }

    private async void StartQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var runnable = _queue.Where(i => i.Status != QueueItemStatus.Completed).ToList();
        if (runnable.Count == 0)
        {
            ShowToast("No pending archives in Batch Queue", DialogTone.Warning);
            return;
        }

        int deletingCount = runnable.Count(i => i.DeleteAfterOrDuring);
        if (deletingCount > 0)
        {
            bool ok = ConfirmDialog.Confirm(
                this,
                "Confirm Batch Queue",
                $"Run batch queue ({runnable.Count} archive(s))?\n\n{deletingCount} item(s) are configured to PERMANENTLY DELETE their archive files during/after extraction.",
                confirmLabel: "Run Queue",
                tone: DialogTone.Warning);
            if (!ok) return;
        }

        _activeCts = new CancellationTokenSource();
        SetBusy(true, $"Running batch queue ({runnable.Count} item(s))...");

        try
        {
            var summary = await BatchQueueRunner.RunQueueAsync(
                _queue.ToList(),
                useOverflowStaging: AutoOverflowCheck.IsChecked == true,
                explicitOverflowDrive: GetSelectedOverflowDrive(),
                conflictMode: GetSelectedConflictMode(),
                passwordPrompter: name => PromptPasswordAsync(name),
                onItemProgress: (_, snap) => ApplyProgress(snap),
                onLog: AppendLog,
                ct: _activeCts.Token);

            _lastSummary = summary;
            UpdateQueueBadge();
            ShowToast($"Batch queue complete: {summary.FilesExtracted:N0} files extracted", DialogTone.Success);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Batch queue cancelled.");
            ShowToast("Batch queue cancelled", DialogTone.Warning);
        }
        finally
        {
            _activeCts?.Dispose();
            _activeCts = null;
            SetBusy(false, "Ready");
            UpdateQueueBadge();
        }
    }

    private void QueueMoveUp_Click(object sender, RoutedEventArgs e)
    {
        int idx = QueueGrid.SelectedIndex;
        if (idx > 0 && !_isBusy) { _queue.Move(idx, idx - 1); QueueGrid.SelectedIndex = idx - 1; }
    }

    private void QueueMoveDown_Click(object sender, RoutedEventArgs e)
    {
        int idx = QueueGrid.SelectedIndex;
        if (idx >= 0 && idx < _queue.Count - 1 && !_isBusy) { _queue.Move(idx, idx + 1); QueueGrid.SelectedIndex = idx + 1; }
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        if (QueueGrid.SelectedItem is QueueItem item && !_isBusy) { _queue.Remove(item); UpdateQueueBadge(); }
    }

    private void QueueClearDone_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        foreach (var done in _queue.Where(i => i.Status == QueueItemStatus.Completed).ToList())
            _queue.Remove(done);
        UpdateQueueBadge();
    }

    // ==================== DIALOGS, DRAG-DROP & SETTINGS ====================

    private async void RecentArchiveCard_Click(object sender, RoutedEventArgs e)
    {
        string? path = (sender as FrameworkElement)?.Tag as string;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            NavExtract.IsChecked = true;
            await LoadArchiveAsync(path);
        }
    }

    private async void OpenArchive_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Archive (any part of a multi-part archive works)",
            Filter = "Supported Archives|*.rar;*.r00;*.zip;*.z01;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.xz;*.iso;*.cab;*.wim;*.001|All Files|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            if (NavHome.IsChecked == true || NavSettings.IsChecked == true || NavQueue.IsChecked == true)
                NavExtract.IsChecked = true;
            await LoadArchiveAsync(dlg.FileName);
        }
    }

    private void BrowseDest_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Extraction Destination Folder" };
        if (dlg.ShowDialog(this) == true)
        {
            _baseDestFolder = dlg.FolderName;
            UpdateDestBoxFromBase();
            if (_currentArchive == null) DestPathBox.Text = dlg.FolderName;
            RecalculateSpacePlan();
        }
    }

    private void BrowseQueueDest_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Default Batch Queue Output Folder" };
        if (dlg.ShowDialog(this) == true)
        {
            QueueDestBox.Text = dlg.FolderName;
            SaveSettingsNow();
        }
    }

    private void DestPathBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressDestEvents) return;
        RecalculateSpacePlan();
    }

    private void AutoSubfolderCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (_currentArchive != null)
        {
            UpdateDestBoxFromBase();
            RecalculateSpacePlan();
        }
        SaveSettingsNow();
    }

    private void OverflowDriveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RecalculateSpacePlan();
        SaveSettingsNow();
    }

    private void ConflictModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) SaveSettingsNow();
    }

    private void PostActionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) SaveSettingsNow();
    }

    private async void RefreshDrives_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDriveSpacesAsync();
        PopulateOverflowDriveCombo();
        RecalculateSpacePlan();
        ShowToast("Storage drives refreshed");
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlayScrim.Visibility = Visibility.Visible;
            DropZoneDash.Stroke = (Brush)FindResource("PureWhiteBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        DropOverlayScrim.Visibility = Visibility.Collapsed;
        DropZoneDash.Stroke = new SolidColorBrush(Color.FromRgb(42, 42, 50));
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        DropOverlayScrim.Visibility = Visibility.Collapsed;
        DropZoneDash.Stroke = new SolidColorBrush(Color.FromRgb(42, 42, 50));
        if (_isBusy || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        if (NavQueue.IsChecked == true)
        {
            await AddFilesToQueueAsync(files);
            return;
        }

        await HandleLaunchPayloadAsync(new LaunchPayload("open", files.ToList()));
    }

    private void InstallCtxMenu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            bool includeOptional = IncludeOptionalExtCheck.IsChecked == true;
            ContextMenuManager.Install(includeOptionalIsoAnd001: includeOptional);
            RefreshContextMenuStatus();
            AppendLog($"Installed Windows Explorer 'Peel' right-click menu (HKCU, optional ISO/001={includeOptional}).");
            ShowToast("Windows Explorer right-click menu installed!", DialogTone.Success);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR installing context menu: {ex.Message}");
            ConfirmDialog.Alert(this, "Context Menu Error", ex.Message, tone: DialogTone.Danger);
        }
    }

    private void RemoveCtxMenu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ContextMenuManager.Uninstall();
            RefreshContextMenuStatus();
            AppendLog("Removed Windows Explorer 'Peel' right-click menu.");
            ShowToast("Windows Explorer right-click menu removed");
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR removing context menu: {ex.Message}");
            ConfirmDialog.Alert(this, "Context Menu Error", ex.Message, tone: DialogTone.Danger);
        }
    }

    private void Browse7z_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Locate 7z.exe", Filter = "7z.exe|7z.exe|Executables|*.exe" };
        if (dlg.ShowDialog(this) == true)
        {
            SevenZipEngine.CustomSevenZipPath = dlg.FileName;
            RefreshSevenZipStatus();
            SaveSettingsNow();
            AppendLog($"Configured 7z.exe: {dlg.FileName}");
            ShowToast("Saved custom 7z.exe path", DialogTone.Success);
        }
    }

    private void AutoDetect7z_Click(object sender, RoutedEventArgs e)
    {
        SevenZipEngine.CustomSevenZipPath = null;
        RefreshSevenZipStatus();
        SaveSettingsNow();
        ShowToast("Re-scanned for 7-Zip");
    }

    private void OpenExeFolder_Click(object sender, RoutedEventArgs e)
    {
        string dir = Path.GetDirectoryName(ContextMenuManager.GetCurrentExePath()) ?? AppContext.BaseDirectory;
        if (Directory.Exists(dir))
            FileManagerIntegration.OpenFolder(dir, _settings.PreferredFileManager);
    }

    private void OpenDestFolder_Click(object sender, RoutedEventArgs e)
    {
        string dir = !string.IsNullOrWhiteSpace(DestPathBox.Text) ? DestPathBox.Text.Trim() : (_lastSummary?.DestinationFolder ?? "");
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            FileManagerIntegration.OpenFolder(dir, _settings.PreferredFileManager);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        _logLineCount = 0;
        ConsoleToggleLabel.Text = "Console";
    }
}
