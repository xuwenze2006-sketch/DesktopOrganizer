namespace DesktopOrganizer
{
    public partial class MainWindow : Window
    {
        private const double IconCellWidth = 90;
        private const double IconCellHeight = 90;
        private const double GridOriginX = 20;
        private const double GridOriginY = 70;
        private const double GroupMinWidth = 180;
        private const double GroupMinHeight = 130;
        private const double GroupHeaderHeight = 38;
        private const double GroupPreferredWidth = 280;
        private const double GroupUniformTrackWidth = 352;
        private const double GroupMaxAutoWidth = 360;
        private const double IconLabelLineHeight = 16;
        private const double IconLabelHeight = IconLabelLineHeight * 2;
        // 42 图标 + 32 双行文字 + 2 文字内边距 + 4 图标内边距 + 4 投放边框。
        private const double IconTileMinHeight = 84;
        private const double GroupedIconRowHeight = IconTileMinHeight + 6;
        private const int GroupMaxAutoRows = 3;
        private const double RecycleBinWidgetWidth = 210;
        private const double RecycleBinWidgetHeight = 76;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_TIMECHANGE = 0x001E;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int HTTRANSPARENT = -1;
        private const int HTCLIENT = 1;
        private const int MA_NOACTIVATE = 3;
        private static readonly Duration PushAnimationDuration = new(TimeSpan.FromMilliseconds(120));
        private static readonly Brush IconHoverBrush = CreateFrozenBrush(Color.FromArgb(38, 255, 255, 255));
        private static readonly Brush IconLabelBackgroundBrush = CreateFrozenBrush(Color.FromArgb(105, 0, 0, 0));
        private static readonly Brush FolderDropHighlightBrush = CreateFrozenBrush(Color.FromArgb(72, 67, 214, 135));
        private static readonly Brush FolderDropBorderBrush = CreateFrozenBrush(Color.FromArgb(245, 83, 224, 151));
        private static readonly Brush GroupDropHighlightBrush = CreateFrozenBrush(Color.FromArgb(58, 111, 150, 116));
        private static readonly Brush GroupDropBorderBrush = CreateFrozenBrush(Color.FromArgb(238, 124, 165, 130));
        private static readonly Brush SelectedIconBackgroundBrush = CreateFrozenBrush(Color.FromArgb(82, 111, 150, 116));
        private static readonly Brush SelectedIconBorderBrush = CreateFrozenBrush(Color.FromArgb(238, 124, 165, 130));
        private static readonly Brush RecycleBinUnavailableBrush = CreateFrozenBrush(Color.FromRgb(150, 142, 132));
        private static readonly Brush RecycleBinEmptyBrush = CreateFrozenBrush(Color.FromRgb(111, 150, 116));
        private static readonly Brush RecycleBinOccupiedBrush = CreateFrozenBrush(Color.FromRgb(190, 142, 55));

        private readonly DesktopPathResolver _desktopPathResolver;
        private DesktopPathSnapshot? _desktopPaths;
        private int _desktopPathCheckRunning;
        private bool _desktopScanUnavailable;

        private readonly string _layoutFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopOrganizer",
            "layout.json");

        private readonly string _layoutExitRecoveryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopOrganizer",
            "layout.pending-exit.json");

        private readonly string _sessionMarkerPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopOrganizer",
            "restore-native-icons.flag");

        private readonly string _fileOperationJournalPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopOrganizer",
            "operation-journal.json");

        private readonly DispatcherTimer _layoutSaveTimer;
        private readonly DispatcherTimer _nativeIconGuardTimer;
        private readonly DispatcherTimer _controlPanelAutoCollapseTimer;
        private readonly DispatcherTimer _healthMonitorTimer;
        private readonly DispatcherTimer _recycleBinStatusTimer;
        private readonly DispatcherTimer _groupPeekOpenTimer;
        private readonly DispatcherTimer _groupPeekCloseTimer;
        private readonly AppDiagnostics _diagnostics = new();
        private readonly CancellationTokenSource _lifetimeCts = new();
        private readonly RefreshCancellationEpoch _refreshCancellationEpoch = new();
        private readonly FileOperationService _fileOperationService;
        private readonly FileOperationJournalStore _fileOperationJournalStore;
        private readonly object _fileOperationJournalGate = new();
        private readonly object _refreshStatusLock = new();
        private readonly object _desktopRenameLock = new();
        private readonly object _externalEventLock = new();
        private readonly HashSet<IntPtr> _pendingDesktopCompanionWindows = new();
        private readonly object _layoutWriteLock = new();
        private readonly SemaphoreSlim _layoutWriteGate = new(1, 1);
        private readonly Action<string> _backgroundLayoutWriter;
        private volatile bool _preservePendingExitRecovery;
        private readonly List<FileSystemWatcher> _watchers = new();
        private readonly List<DesktopRenameOperation> _pendingDesktopRenames = new();
        private readonly Dictionary<string, BitmapSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _iconCacheVersions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _freeIconVisuals = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _allIconVisuals = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _selectedItemNames = new(StringComparer.OrdinalIgnoreCase);
        private GroupRangeSelectionAnchor? _groupRangeSelectionAnchor;
        private bool _pendingGroupedShiftRangeSelection;
        private bool _pendingSingleItemSelection;
        private readonly HashSet<string> _pendingAutoClassificationCandidates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _groupDropTargets = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _groupVisuals = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, VirtualizingGroupPanel> _groupItemPanels = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _groupVisualFingerprints = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, double> _groupScrollOffsets => _appLayout.GroupScrollOffsets;
        private readonly Dictionary<string, FreeIconVisualState> _freeIconVisualStates = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<FileMoveUndoRecord> _fileMoveHistory = new();
        private readonly HashSet<string> _pendingFileOperationPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _canceledAutoCategoryGroupIds = new(StringComparer.OrdinalIgnoreCase);
        private FileOperationJournalData _fileOperationJournal = new();
        private volatile IReadOnlyList<FileOperationJournalEntry> _fileOperationJournalDisplayEntries =
            Array.Empty<FileOperationJournalEntry>();
        private volatile bool _fileOperationJournalProtected;
        private string? _fileOperationJournalError;
        private DesktopGeometry _desktopGeometry = new([]);
        private Dictionary<string, string> _desktopItems = new(StringComparer.OrdinalIgnoreCase);
        private readonly DesktopItemTypeLookup _desktopItemTypes = new();
        private Dictionary<string, DesktopCategoryDefinition> _desktopCategories = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _reliableDesktopCategoryNames = new(StringComparer.OrdinalIgnoreCase);
        private bool _desktopSnapshotInitialized;
        private readonly DesktopRefreshDebouncer _refreshDebouncer;
        private string? _pendingRefreshStatus;
        private int _refreshWorkerRunning;
        private int _refreshRequested;
        private int _clearIconCacheRequested;
        private bool _layoutDirty;
        private string? _pendingLayoutJson;
        private int _layoutWriterRunning;
        private bool _isRebuildingVisualTree;
        private bool _rebuildRequested;
        private int _visualRebuildQueued;
        private int _fileOperationCount;
        private int _iconVisualGeneration;
        private bool _commandsExpanded;
        private bool _panelToggleInProgress;
        private bool _autoClassifyInProgress;
        private int _desktopSearchDialogReservation;
        private int _displayUpdateQueued;
        private int _desktopLayerGuardFailures;
        private int _watcherRestartQueued;
        private int _incompleteScanRetryQueued;
        private int _consecutiveIncompleteScans;
        private int _staleCaptureRecoveryQueued;
        private DispatcherOperation? _pendingPanelClampOperation;
        private int _recycleBinStatusRefreshRunning;
        private RecycleBinStatus _recycleBinStatus;
        private bool _isRecycleBinEmptying;
        private bool _isRecycleBinWidgetDragging;
        private bool _recycleBinWidgetDragMoved;
        private Point _recycleBinWidgetDragStartMousePoint;
        private Point _recycleBinWidgetDragStartPosition;

        private AppLayoutData _appLayout = new();
        private long _layoutSaveGeneration;
        private UIElement? _draggedElement;
        private FrameworkElement? _pendingIconDragElement;
        private Point _pendingIconMouseDownCanvasPoint;
        private Point _dragStartOffset;
        private bool _draggedIsGroup;
        private GroupInfo? _draggedGroup;
        private FrameworkElement? _groupDragCaptureElement;
        private Point _groupDragStartPosition;
        private Point _groupDragMouseDownCanvasPoint;
        private bool _groupDragMoved;
        private bool _isCompletingGroupDrag;
        private readonly NativeIconGuard _nativeIconGuard;
        private int _desktopStateRestoreStarted;
        private bool _organizerPaused;
        private volatile bool _isClosing;
        private bool _isCompletingIconDrop;
        private GroupInfo? _groupedIconDragSourceGroup;
        private IconPosition? _dragOriginalPosition;
        private bool _dragAllowsLayoutMove;
        private readonly Dictionary<string, FrameworkElement> _physicalFolderDropTargets = new(StringComparer.OrdinalIgnoreCase);
        private FrameworkElement? _activePhysicalFolderDropVisual;
        private string? _activePhysicalFolderDropPath;
        private FrameworkElement? _activeGroupDropVisual;
        private GroupInfo? _activeGroupDropTarget;
        private DateTime _lastHealthTickUtc = DateTime.UtcNow;
        private int _consecutiveHealthWarnings;
        private bool _safeModeTriggeredThisSession;
        // 安全模式只属于当前进程，不写入 layout.json，也不覆盖用户偏好。
        // volatile 确保 FileSystemWatcher 的后台回调能及时看到状态变化。
        private volatile bool _isSafeModeActive;
        private bool IsPushReflowActive =>
            PushReflowPolicy.IsActive(
                _isSafeModeActive,
                _appLayout.SnapToGrid,
                _appLayout.IsEditMode,
                _appLayout.PushReflowEnabled);
        private bool IsAutoClassificationActive =>
            !_isSafeModeActive && _appLayout.AutoClassifyNewItems;
        private bool _isControlPanelDragging;
        private bool _controlPanelDragMoved;
        private Point _controlPanelDragStartMousePoint;
        private Point _controlPanelDragStartPosition;
        private readonly bool _startQuietly;
        private HwndSource? _hwndSource;
        private TrayIconService? _trayIcon;
        private IDisposable? _externalWindowMonitor;
        private IDisposable? _desktopKeyboardMonitor;
        private int _externalLayerCorrectionQueued;
        private int _desktopCompanionLayerCorrectionQueued;
        private int _externalLayerGeneration;
        private int _desktopShellMenuActive;
        private int _shellMenuCloseGeneration;
        // 普通前台窗口与桌面伴随窗口分别合并；Shell 菜单打开期间暂停普通窗口
        // 的 Z 序校正，避免全屏 layered window 因 SetWindowPos 重绘而闪烁。
        private IntPtr _pendingExternalWindowHandle;
        private bool _pendingExternalWindowShouldActivate;
        private IntPtr _desktopHostHandle;
        private IntPtr _desktopWindowHandle;
        private bool _isAttachedToDesktop;
        private Dictionary<string, GroupLayoutSnapshot>? _lastSmartLayoutSnapshot;
        private bool _lastSmartLayoutPreservedWorkspace;

        // 挤压排列仅在一次拖动会话中保存预览快照；未松开鼠标前不会写入布局。
        private Dictionary<string, IconPosition>? _pushPreviewOriginalPositions;
        private Dictionary<string, IconPosition>? _pushPreviewPositions;
        private string? _pushPreviewDraggedName;
        private string? _pushPreviewTargetName;

        private sealed record DesktopScanSnapshot(
            Dictionary<string, string> Items,
            Dictionary<string, DesktopCategoryDefinition> Categories,
            HashSet<string> ReliableCategoryNames,
            Dictionary<string, DesktopItemIdentityInfo> Identities,
            bool PhysicalScanComplete,
            bool ShellScanComplete,
            DesktopPathSnapshot Paths)
        {
            public Dictionary<string, bool> KnownFileSystemTypes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private sealed record DesktopRenameOperation(
            string OldFullPath,
            string NewFullPath);

        private sealed record GroupLayoutSnapshot(
            double X,
            double Y,
            double Width,
            double Height,
            bool IsCollapsed,
            bool IsSizeLocked,
            bool UseUniformTrackWidth,
            DesktopZoneRole DesktopRole);

        private readonly record struct FreeIconVisualState(
            string VisualKind,
            bool IsEditMode,
            bool FileOperationPending,
            int IconGeneration,
            int IconCacheVersion);

        private sealed record FreeIconVisualTarget(
            string FullPath,
            IconPosition Position,
            FreeIconVisualState State);

        private sealed record FileMoveUndoRecord(
            string DisplayName,
            string SourcePath,
            string DestinationPath,
            string? SourceWorkspaceId,
            string? SourceGroupId,
            GroupInfo? SourceGroupSnapshot,
            int SourceGroupItemIndex,
            IconPosition? FreePosition,
            IconPosition? AutoClassificationOriginalPosition,
            string ItemIdentity,
            DateTime CreatedUtc,
            string? JournalEntryId);

        private enum PhysicalFolderMoveResult
        {
            NotHandled,
            Queued,
            Rejected
        }

        public MainWindow() : this(startQuietly: false, new FocusSoundPlayer())
        {
        }

        internal static MainWindow CreateForStartup(bool startQuietly, IFocusWorkspaceStore? focusWorkspaceStore = null) =>
            new(startQuietly, new FocusSoundPlayer(), focusWorkspaceStore);

        private MainWindow(bool startQuietly, FocusSoundPlayer player, IFocusWorkspaceStore? focusWorkspaceStore = null)
            : this(startQuietly, focusWorkspaceStore: focusWorkspaceStore)
        {
            _focusSoundPlayer = player;
            _playFocusSound = player.Play;
        }

        internal MainWindow(bool startQuietly, Action<string>? backgroundLayoutWriter = null,
            DesktopPathResolver? desktopPathResolver = null, IDesktopFileClipboard? desktopFileClipboard = null,
            TimeProvider? focusTimeProvider = null, Action<string>? writeClipboardText = null,
            Action? playFocusSound = null, Action<FocusSoundKind>? playSelectedFocusSound = null,
            IFocusWorkspaceStore? focusWorkspaceStore = null)
        {
            _startQuietly = startQuietly;
            _refreshDebouncer = new DesktopRefreshDebouncer(
                allowInSafeMode => !_isClosing && !_lifetimeCts.IsCancellationRequested &&
                    (!_isSafeModeActive || allowInSafeMode),
                () => RequestDesktopRefresh(clearIconCache: false, statusMessage: null));
            _desktopPathResolver = desktopPathResolver ?? new DesktopPathResolver();
            _desktopFileClipboard = desktopFileClipboard ?? new DesktopFileClipboard();
            _writeClipboardText = writeClipboardText ?? Clipboard.SetText;
            _playFocusSound = playSelectedFocusSound ?? (_ => playFocusSound?.Invoke());
            _backgroundLayoutWriter = backgroundLayoutWriter ?? WriteLayoutJsonAtomically;
            _nativeIconGuard = new NativeIconGuard(
                beforeHide =>
                {
                    var started = Stopwatch.GetTimestamp();
                    try { return NativeMethods.HideNativeDesktopIcons(beforeHide); }
                    finally { _diagnostics.LogSlowOperation("desktop-icon-guard", Stopwatch.GetElapsedTime(started)); }
                },
                NativeMethods.TryRestoreNativeDesktopIcons, WriteSessionMarker, DeleteSessionMarker,
                error => _diagnostics.Log($"WARN desktop-icon-guard: {error.Message}"));
            InitializeComponent();
            InitializeRecycleBinContextMenu();
            DesktopPet.ContextMenu = CreateDesktopPetMenu();
            DesktopPetToggle.ContextMenu = CreateDesktopPetMenu();
            PetSpeech.ReplyRequested += ReplyToPetSpeech;
            _fileOperationService = new FileOperationService();
            _fileOperationJournalStore = new FileOperationJournalStore(
                _fileOperationJournalPath);
            _folderPortalWatcherCoordinator = new FolderPortalWatcherCoordinator(
                FolderPortalWatcherRefreshRequested);
            if (_startQuietly)
            {
                ControlPanel.Visibility = Visibility.Collapsed;
            }

            ConfigureDesktopBounds();

            _layoutSaveTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                // 合并拖动、收起、排列等连续保存，避免在 UI 线程上反复写 layout.json。
                Interval = TimeSpan.FromMilliseconds(650)
            };
            _layoutSaveTimer.Tick += LayoutSaveTimer_Tick;

            _nativeIconGuardTimer = new DispatcherTimer(DispatcherPriority.ContextIdle)
            {
                // 桌面宿主和原生图标只需低频巡检。频繁调整 HWND Z 序会打断鼠标交互。
                Interval = TimeSpan.FromSeconds(15)
            };
            _nativeIconGuardTimer.Tick += NativeIconGuardTimer_Tick;

            _controlPanelAutoCollapseTimer = new DispatcherTimer(DispatcherPriority.ContextIdle)
            {
                Interval = TimeSpan.FromSeconds(6)
            };
            _controlPanelAutoCollapseTimer.Tick += ControlPanelAutoCollapseTimer_Tick;

            _healthMonitorTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _healthMonitorTimer.Tick += HealthMonitorTimer_Tick;

            _recycleBinStatusTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromSeconds(4)
            };
            _recycleBinStatusTimer.Tick += RecycleBinStatusTimer_Tick;

            _groupPeekOpenTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(450)
            };
            _groupPeekOpenTimer.Tick += GroupPeekOpenTimer_Tick;

            _groupPeekCloseTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _groupPeekCloseTimer.Tick += GroupPeekCloseTimer_Tick;

            _focusCountdown = new FocusCountdown(focusTimeProvider);
            _focusWorkspace = new FocusWorkspaceController(_focusCountdown,
                focusWorkspaceStore ?? new MemoryFocusWorkspaceStore(), focusTimeProvider,
                new DispatcherSynchronizationContext(Dispatcher));
            _focusClock = focusTimeProvider ?? TimeProvider.System;
            string? studyRoot = (focusWorkspaceStore as FocusWorkspaceStore)?.RootDirectory;
            _studySettings = new StudyAssistantSettings(studyRoot is null ? null : Path.Combine(studyRoot, "Assistant"));
            _studyClient = new StudyAssistantClient(_studySettings, clock: _focusClock);
            _studyDay = new StudyDayCoordinator(_focusWorkspace,
                new DailyStudyPlanStore(studyRoot is null ? null : Path.Combine(studyRoot, "Plans")),
                _studyClient, _studySettings, _focusClock, new StudyReminderChoiceStore(studyRoot));
            _studyDay.Changed += RenderStudyNext;
            _focusWorkspace.RoundStarted += StudyRoundStarted;
            _focusCountdown.Completed += FocusCountdown_Completed;
            _focusTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _focusTimer.Tick += FocusTimer_Tick;
            InitializeFocusWorkspace();
            FocusDurationSlider.ValueChanged += FocusDurationSlider_ValueChanged;
            UpdateFocusDurationSelection();
            RefreshFocusCountdown();

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }
    }
}
