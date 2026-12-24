using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GeminiTaskbar.Controls;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace GeminiTaskbar;

public partial class MainWindow : Window
{
    private static readonly ConcurrentDictionary<string, BitmapImage> LogoCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SolidColorBrush HoverActionBgDark = CreateFrozenBrush(0x36, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush HoverActionBgLight = CreateFrozenBrush(0x18, 0x00, 0x00, 0x00);
    private static readonly TimeSpan UnfocusedClearDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DissolvePlaceholderResumeDelay = TimeSpan.FromMilliseconds(700);

    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly TaskbarTrackerService _taskbarTracker;
    private readonly GeminiAutomationService _geminiService;
    private readonly AgyClientService _agyService;
    private readonly PowerAndGameMonitorService _perfMonitor;
    private readonly GlobalHotkeyService _globalHotkey = new();
    private readonly PromptHistoryService _promptHistory = new();
    private readonly AppCatalogService _appCatalog = new();
    private readonly LocalTimerService _localTimers = new();
    private readonly WhatsAppAutomationService _whatsAppService = new();
    private readonly YakishAiExecutorService _yakishAiExecutor;

    private AppSettings _settings;
    private BarThemePalette _theme;
    private AiProvider _activeProvider = AiProvider.Gemini;
    private AnimatedInputOverlay? _typingOverlay;
    private BarAutoExpandController? _expandController;
    private BarVisualEffectsController? _effectsController;
    private PopupWindowCoordinator? _popups;
    private TrayIconService? _trayService;

    private IntPtr _hwnd;
    private IntPtr _currentTaskbarHwnd;
    private DispatcherTimer? _zOrderWatchdog;
    private DispatcherTimer? _environmentTimer;
    private DispatcherTimer? _debouncedSaveTimer;
    private DispatcherTimer? _unfocusedClearTimer;
    private DispatcherTimer? _dissolveResumeTimer;
    private DispatcherTimer? _yakishAiAutoTimer;
    private DispatcherTimer? _yakishAiStatusHideTimer;
    private YakishAiParsedCommand? _pendingYakishAiCommand;
    private string? _pendingYakishAiRawText;
    private bool _showingYakishAiStatus;
    private bool _isExecutingYakishAi;
    private uint _taskbarCreatedMsg;
    private uint _focusInstanceMsg;

    private TaskbarSnapshot? _lastBaseSnapshot;
    private PixelRect _currentBarRect;

    private bool _isHovered;
    private bool _isFocused;
    private bool _isDissolvingUnfocused;
    private bool _isSending;
    private bool _isShuttingDown;
    private bool _isSettingsOpen;
    private bool _hasActiveQuickConversation;
    private bool _isNavigatingHistory;
    private string? _preservedMultilineDraft;
    private string? _preservedMultilineSingleLineKey;
    private bool _animationsSuspended;
    private bool _animationsThrottled;
    private int _lastPlaceholderHour = -1;
    private string? _lastPlaceholderProcess;

    public MainWindow(
        SettingsService settingsService,
        StartupService startupService,
        TaskbarTrackerService taskbarTracker,
        GeminiAutomationService geminiService,
        AgyClientService agyService,
        PowerAndGameMonitorService perfMonitor,
        AppSettings settings)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _startupService = startupService;
        _taskbarTracker = taskbarTracker;
        _geminiService = geminiService;
        _agyService = agyService;
        _perfMonitor = perfMonitor;
        _settings = settings;
        _theme = ThemeService.Resolve(settings.ThemeName);
        _yakishAiExecutor = new YakishAiExecutorService(_appCatalog, _localTimers, _whatsAppService);

        SizeChanged += (_, _) => UpdatePillCornerRadius();
        Loaded += OnWindowLoaded;
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        _focusInstanceMsg = NativeMethods.RegisterWindowMessage(App.FocusRunningInstanceMessageName);

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        HwndSource? source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        _globalHotkey.HotkeyPressed += OnGlobalHotkeyPressed;
        if (!_globalHotkey.Attach(_hwnd, _settings.EnableGlobalHotkey, _settings.GlobalHotkeyPreset) && _settings.EnableGlobalHotkey)
        {
            App.LogEvent($"Global hotkey '{_settings.GlobalHotkeyPreset}' could not be registered (in use by another app).");
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _typingOverlay = new AnimatedInputOverlay(
            PromptTextBox,
            TypingFxCanvas,
            _theme.PillFocusBackground,
            _theme.SparkBrush,
            _theme.CaretBrush);

        _expandController = new BarAutoExpandController(PromptTextBox, Dispatcher, ApplyBarBounds);
        _effectsController = new BarVisualEffectsController(
            AuroraBorderOverlay,
            AuroraBrushRotate,
            SuccessShimmerLayer,
            ShimmerTranslate,
            IconScaleTransform,
            IconRotateTransform,
            IconTranslateTransform,
            IconHost,
            MicButton,
            MicScaleTransform,
            MicRotateTransform,
            MicTranslateTransform,
            SendButton,
            SendScaleTransform,
            SendRotateTransform,
            SendTranslateTransform);

        _popups = new PopupWindowCoordinator(_agyService, Dispatcher, _theme);
        _popups.SetPartnerBarHandle(_hwnd);
        _popups.OpenInGeminiAppRequested += prompt => _ = TriggerGeminiAppAsync(prompt, startNewChat: _settings.DefaultNewChat);
        _popups.OpenSettingsRequested += OpenSettingsDialog;
        _popups.FocusBarRequested += FocusSearchInput;
        _popups.QuickAnswerStateChanged += OnQuickAnswerStateChanged;
        _popups.PreviewActionPromptRequested += OnPreviewActionPromptSelected;
        _popups.PreviewUrlActionRequested += (url, isTranslate) => _ = HandleUrlPreviewActionAsync(url, isTranslate);
        _popups.MultilineSubmitRequested += OnMultilineSubmitRequested;
        _popups.MultilineCancelledWithDraft += OnMultilineCancelledWithDraft;

        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _typingOverlay.TypingPulse += () =>
            _effectsController.PlayTypingPulse(_settings.EnableAuroraBorder, _animationsSuspended, _animationsThrottled, _isFocused);
        PlaceholderControl.PhraseTransitionStarted += () =>
            _effectsController.PlayLogoBreath(_animationsSuspended, _isSending);

        BuildProviderSubmenu();
        BuildThemeSubmenu();
        ApplySettings(_settings, forceRestartPlaceholders: false);
        InitializeTrayIcon();

        _taskbarTracker.LayoutChanged += OnTaskbarLayoutChanged;
        _taskbarTracker.TaskbarActivated += OnTaskbarActivated;
        _taskbarTracker.ActiveAppChanged += OnActiveAppChanged;
        _taskbarTracker.Start(_hwnd);

        // Event-driven Z-order is primary; low-frequency timer is a lightweight safety net only when visible.
        _zOrderWatchdog = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1500)
        };
        _zOrderWatchdog.Tick += (_, _) => EnforceZOrderAboveTaskbarIfNeeded();
        _zOrderWatchdog.Start();

        _environmentTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _environmentTimer.Tick += (_, _) => RefreshEnvironmentAndPlaceholders();
        _environmentTimer.Start();

        _debouncedSaveTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _debouncedSaveTimer.Tick += (_, _) =>
        {
            _debouncedSaveTimer.Stop();
            TrySaveSettings(_settings);
        };

        _unfocusedClearTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = UnfocusedClearDelay
        };
        _unfocusedClearTimer.Tick += OnUnfocusedClearTimerTick;

        _dissolveResumeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = DissolvePlaceholderResumeDelay
        };
        _dissolveResumeTimer.Tick += OnDissolveResumeTimerTick;

        _yakishAiAutoTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _yakishAiAutoTimer.Tick += OnYakishAiAutoTimerTick;

        _yakishAiStatusHideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1850)
        };
        _yakishAiStatusHideTimer.Tick += OnYakishAiStatusHideTick;

        _localTimers.TimerCompleted += label =>
            Dispatcher.BeginInvoke(() =>
            {
                if (_isShuttingDown) return;
                _trayService?.ShowBalloonTip("YakishAI Sayaç", label, 5000);
                ShowYakishAiStatusBadge($"⏰ {label}", isError: false, durationMs: 3200);
            });

        RefreshEnvironmentAndPlaceholders();

        _ = Task.Run(async () =>
        {
            foreach (int delayMs in new[] { 250, 800, 1600, 3200 })
            {
                await Task.Delay(delayMs);
                if (_isShuttingDown) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    _taskbarTracker.ResetCacheAndRefresh();
                    EnforceZOrderAboveTaskbarIfNeeded(force: true);
                });
            }
        });
    }

    public void RequestGracefulShutdown()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _popups?.ForceCloseAll();
        Close();
        Application.Current.Shutdown();
    }

    public void FocusSearchInput()
    {
        if (Visibility != Visibility.Visible)
        {
            Show();
        }

        EnsureTopmostAboveTaskbar();
        Activate();
        PromptTextBox.Focus();
        Keyboard.Focus(PromptTextBox);
    }

    private void OnGlobalHotkeyPressed()
    {
        if (_isShuttingDown) return;

        if (_isFocused && IsActive)
        {
            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();
        }
        else
        {
            FocusSearchInput();
        }
    }

    private void InitializeTrayIcon()
    {
        _trayService = new TrayIconService(_settings.StartWithWindows);
        _trayService.ApplyTheme(_theme);
        _trayService.OpenMiniOverlayRequested += () => Dispatcher.BeginInvoke(() => _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false));
        _trayService.OpenSettingsRequested += () => Dispatcher.BeginInvoke(OpenSettingsDialog);
        _trayService.RefreshPositionRequested += () => Dispatcher.BeginInvoke(() => _taskbarTracker.ResetCacheAndRefresh());
        _trayService.StartWithWindowsToggled += enabled => Dispatcher.BeginInvoke(() => SetStartWithWindows(enabled));
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(RequestGracefulShutdown);
    }

    private void BuildProviderSubmenu()
    {
        MenuProviderSubmenu.Items.Clear();
        var itemStyle = (Style)FindResource("DarkMenuItemStyle");

        var providers = new List<(AiProvider, string)>
        {
            (AiProvider.Gemini, "Gemini (agy)"),
            (AiProvider.Claude, "Claude (claude)"),
            (AiProvider.ChatGpt, "ChatGPT (codex)")
        };

        if (_settings.EnableExperimentalYakishAi)
        {
            providers.Add((AiProvider.YakishAi, "YakishAI (Yerel Komut)"));
        }

        foreach (var (provider, label) in providers)
        {
            var item = new MenuItem
            {
                Header = label,
                Tag = provider,
                IsCheckable = true,
                IsChecked = _activeProvider == provider,
                Style = itemStyle
            };
            item.Click += (_, _) => SwitchProvider(provider, animateLogo: true);
            MenuProviderSubmenu.Items.Add(item);
        }
    }

    private void SyncProviderSubmenuChecks()
    {
        foreach (object obj in MenuProviderSubmenu.Items)
        {
            if (obj is MenuItem item && item.Tag is AiProvider provider)
            {
                item.IsChecked = provider == _activeProvider;
            }
        }
    }

    private void SwitchProvider(AiProvider provider, bool animateLogo, bool debounceSave = false)
    {
        if (_activeProvider == provider && !animateLogo)
        {
            ApplyProviderVisuals();
            return;
        }

        _activeProvider = provider;
        _settings.ActiveProvider = AiProviderMetadata.ToKey(provider);
        CancelYakishAiAutoExecute();
        if (provider != AiProvider.Gemini)
        {
            _agyService.ResetWarmGeminiConversation(onlyIfUsed: false);
        }

        if (provider == AiProvider.YakishAi)
        {
            _ = Task.Run(() => _appCatalog.GetEntries());
        }

        ApplyProviderVisuals();
        SyncProviderSubmenuChecks();
        _popups?.ApplyProvider(provider);
        UpdateDynamicPlaceholders(force: true, forceRestart: true);

        if (animateLogo && !_animationsSuspended)
        {
            _effectsController?.PlayLogoSwapAnimation();
        }

        if (debounceSave)
        {
            ScheduleDebouncedSettingsSave();
        }
        else
        {
            TrySaveSettings(_settings);
        }
    }

    private void ScheduleDebouncedSettingsSave()
    {
        _debouncedSaveTimer?.Stop();
        _debouncedSaveTimer?.Start();
    }

    private bool TrySaveSettings(AppSettings settings)
    {
        try
        {
            _settingsService.Save(settings);
            return true;
        }
        catch (Exception ex)
        {
            App.LogEvent($"Settings save failed: {ex.Message}");
            return false;
        }
    }

    private void ApplyProviderVisuals()
    {
        try
        {
            string uri = AiProviderMetadata.LogoPackUri(_activeProvider, _theme.IsDark);
            GeminiLogoImage.Source = LogoCache.GetOrAdd(uri, static key =>
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(key);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            });
        }
        catch
        {
            // Keep existing logo if pack URI cannot be loaded.
        }

        var (c0, c1, c2, c3) = AiProviderMetadata.AuroraColors(_activeProvider);
        AuroraStop0.Color = c0;
        AuroraStop1.Color = c1;
        AuroraStop2.Color = c2;
        AuroraStop3.Color = c3;

        string activeModel = GetActiveProviderModel();
        IconHost.ToolTip = $"{AiProviderMetadata.DisplayName(_activeProvider)} ({activeModel}) • Tıkla veya tekerlek ile değiştir";
    }

    private string GetActiveProviderModel() => _activeProvider switch
    {
        AiProvider.Claude => _settings.ClaudeModel,
        AiProvider.ChatGpt => _settings.ChatGptModel,
        AiProvider.YakishAi => "0 MB Yerel",
        _ => _settings.AgyModel
    };

    private string GetActiveProviderExePath() => _activeProvider switch
    {
        AiProvider.Claude => _settings.ClaudeExePath,
        AiProvider.ChatGpt => _settings.ChatGptExePath,
        _ => _settings.AgyExePath
    };

    private void BuildThemeSubmenu()
    {
        MenuThemeSubmenu.Items.Clear();
        var itemStyle = (Style)FindResource("DarkMenuItemStyle");

        foreach (var (key, label) in ThemeService.AvailableThemes)
        {
            var item = new MenuItem
            {
                Header = label,
                Tag = key,
                IsCheckable = true,
                IsChecked = string.Equals(_settings.ThemeName, key, StringComparison.OrdinalIgnoreCase),
                Style = itemStyle
            };
            item.Click += (_, _) =>
            {
                _settings.ThemeName = key;
                ApplyThemePalette();
                SyncThemeSubmenuChecks();
                TrySaveSettings(_settings);
            };
            MenuThemeSubmenu.Items.Add(item);
        }
    }

    private void SyncThemeSubmenuChecks()
    {
        foreach (object obj in MenuThemeSubmenu.Items)
        {
            if (obj is MenuItem item && item.Tag is string key)
            {
                item.IsChecked = string.Equals(_settings.ThemeName, key, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_focusInstanceMsg != 0 && (uint)msg == _focusInstanceMsg)
        {
            handled = true;
            Dispatcher.BeginInvoke(FocusSearchInput);
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _currentTaskbarHwnd = IntPtr.Zero;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isShuttingDown) return;
                _trayService?.Dispose();
                InitializeTrayIcon();
                _taskbarTracker.ResetCacheAndRefresh();
            });
        }
        else if (msg == NativeMethods.WM_SETTINGCHANGE)
        {
            string? area = lParam != IntPtr.Zero ? Marshal.PtrToStringUni(lParam) : null;
            if (string.IsNullOrEmpty(area) || string.Equals(area, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.BeginInvoke(ApplyThemePalette);
            }

            _taskbarTracker.RequestRefresh();
        }
        else if (msg == NativeMethods.WM_DISPLAYCHANGE || msg == NativeMethods.WM_DPICHANGED)
        {
            _taskbarTracker.ResetCacheAndRefresh();
        }

        return IntPtr.Zero;
    }

    private void OnTaskbarLayoutChanged(TaskbarSnapshot snapshot)
    {
        if (_isShuttingDown) return;

        _lastBaseSnapshot = snapshot;

        if (!snapshot.ShouldBeVisible)
        {
            if (Visibility == Visibility.Visible)
            {
                _expandController?.Stop();
                _zOrderWatchdog?.Stop();
                _popups?.HideAllPopups();
                Hide();
            }

            return;
        }

        _currentTaskbarHwnd = snapshot.TaskbarHwnd;
        if (!_animationsSuspended && _zOrderWatchdog is { IsEnabled: false })
        {
            _zOrderWatchdog.Start();
        }

        _expandController?.OnLayoutChanged(snapshot, _settings, _isFocused);
    }

    private void ApplyBarBounds(TaskbarSnapshot snapshot, int widthPx, int heightPx)
    {
        int baseHeight = snapshot.UsingNativeSearchSlot && snapshot.BarRect.Height == 31
            ? 32
            : snapshot.BarRect.Height;

        int clampedHeight = Math.Max(baseHeight, heightPx);
        int anchorBottom = snapshot.BarRect.Top + baseHeight;
        int topPx = Math.Max(snapshot.WorkArea.Top + 12, anchorBottom - clampedHeight);

        int maxAllowedRight = snapshot.MonitorBounds.Right - 12;
        int clampedWidth = Math.Clamp(widthPx, snapshot.BarRect.Width, Math.Max(snapshot.BarRect.Width, maxAllowedRight - snapshot.BarRect.Left));

        var coverRect = new PixelRect(
            snapshot.BarRect.Left,
            topPx,
            snapshot.BarRect.Left + clampedWidth,
            anchorBottom);

        bool heightChanged = _currentBarRect.Top != coverRect.Top;
        _currentBarRect = coverRect;

        var (leftDip, topDip, widthDip, heightDip) = OverlayLayoutCalculator.PixelsToDips(coverRect, snapshot.DpiScale);
        Width = Math.Max(100, widthDip);
        Height = Math.Max(24, heightDip);
        Left = leftDip;
        Top = topDip;

        if (Visibility != Visibility.Visible)
        {
            Show();
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                coverRect.Left,
                coverRect.Top,
                coverRect.Width,
                coverRect.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        if (heightChanged)
        {
            _popups?.RepositionVisiblePopups(snapshot, _settings.OverlayGapPx, _currentBarRect, _settings.AnchorOverlayAboveBar);
        }

        UpdatePillCornerRadius();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _popups?.HidePreview();
        _popups?.CheckQuickAnswerOutsideFocus();
        StartUnfocusedClearTimerIfNeeded();
        OnTaskbarActivated();
    }

    private void OnTaskbarActivated()
    {
        if (_isShuttingDown || Visibility != Visibility.Visible) return;

        EnforceZOrderAboveTaskbarIfNeeded(force: true);

        _ = Task.Delay(60).ContinueWith(_ =>
        {
            if (!_isShuttingDown)
            {
                Dispatcher.BeginInvoke(() => EnforceZOrderAboveTaskbarIfNeeded(force: true));
            }
        });
    }

    private void EnforceZOrderAboveTaskbarIfNeeded(bool force = false)
    {
        if (_isShuttingDown || _hwnd == IntPtr.Zero || Visibility != Visibility.Visible)
        {
            return;
        }

        IntPtr taskbarHwnd = _currentTaskbarHwnd != IntPtr.Zero && NativeMethods.IsWindow(_currentTaskbarHwnd)
            ? _currentTaskbarHwnd
            : NativeMethods.FindWindow("Shell_TrayWnd", null);

        bool taskbarAbove = taskbarHwnd != IntPtr.Zero && NativeMethods.IsWindowAbove(taskbarHwnd, _hwnd);
        if (force || taskbarAbove)
        {
            EnsureTopmostAboveTaskbar(hardRaise: taskbarAbove);
        }
    }

    private void EnsureTopmostAboveTaskbar(bool hardRaise = false)
    {
        if (_hwnd == IntPtr.Zero || Visibility != Visibility.Visible) return;

        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
        if (hardRaise)
        {
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, flags);
        }

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, flags);
    }

    private void ApplySettings(AppSettings settings, bool forceRestartPlaceholders = true)
    {
        _settings = settings.Clone();
        _settings.Normalize();
        _activeProvider = AiProviderMetadata.Parse(_settings.ActiveProvider);

        ApplyThemePalette();
        ApplyProviderVisuals();
        BuildProviderSubmenu();
        SyncProviderSubmenuChecks();
        SyncThemeSubmenuChecks();
        _popups?.ApplyProvider(_activeProvider);

        MenuStartWithWindows.IsChecked = _settings.StartWithWindows;
        MenuPreferAgy.IsChecked = _settings.PreferAgyQuickAnswer;
        _trayService?.UpdateStartWithWindowsState(_settings.StartWithWindows);

        bool hotkeyOk = _globalHotkey.SetEnabled(_settings.EnableGlobalHotkey, _settings.GlobalHotkeyPreset);
        if (_settings.EnableGlobalHotkey && !hotkeyOk)
        {
            App.LogEvent($"Global hotkey '{_settings.GlobalHotkeyPreset}' registration failed.");
            _trayService?.ShowBalloonTip(
                "GeminiTaskbar",
                $"'{_settings.GlobalHotkeyPreset}' kısayolu başka bir uygulama tarafından kullanılıyor. Ayarlar'dan farklı bir kısayol seçebilirsiniz.");
        }

        _typingOverlay?.Configure(
            _settings.EnableTypingAnimations && !_animationsSuspended,
            _settings.EnableSmoothCaret && !_animationsSuspended && !_animationsThrottled,
            _settings.EnableSparkleDissolve && !_animationsSuspended);

        UpdateDynamicPlaceholders(force: true, forceRestart: forceRestartPlaceholders);
        UpdateInputUiState();
        UpdateAuroraState();
    }

    private void ApplyThemePalette()
    {
        _theme = ThemeService.Resolve(_settings.ThemeName);
        Resources["MenuSurfaceBrush"] = _theme.PopupSurface;
        Resources["MenuBorderBrush"] = _theme.PopupBorder;
        Resources["MenuTextBrush"] = _theme.TextForeground;
        Resources["MenuHighlightBrush"] = _theme.PopupButtonHoverBackground;
        Resources["MenuSeparatorBrush"] = _theme.PopupDivider;
        PromptTextBox.Foreground = _theme.TextForeground;
        PlaceholderControl.ApplyTheme(_theme.PlaceholderForeground, _theme.CaretBrush);
        FollowUpHintText.Foreground = _theme.PlaceholderForeground;
        TopHighlightRim.Background = _theme.TopHighlightBrush;
        MicIconPath.Fill = _theme.PlaceholderForeground;
        SendArrowPath.Fill = _theme.CaretBrush;
        _popups?.ApplyTheme(_theme);
        _trayService?.ApplyTheme(_theme);
        ApplyProviderVisuals();
        UpdatePillVisualState();
    }

    private void UpdatePillVisualState()
    {
        Brush bg = _isFocused ? _theme.PillFocusBackground : (_isHovered ? _theme.PillHoverBackground : _theme.PillBackground);
        Brush border = _isFocused ? _theme.PillFocusBorder : (_isHovered ? _theme.PillHoverBorder : _theme.PillBorder);

        PillBorder.Background = bg;
        PillBorder.BorderBrush = border;
        _typingOverlay?.UpdateThemeBrushes(bg, _theme.SparkBrush, _theme.CaretBrush);
        UpdateAuroraState();
    }

    private void UpdatePillCornerRadius()
    {
        double radius = Math.Min(16.0, Math.Max(8.0, PillBorder.ActualHeight / 2.0));
        if (radius <= 0) radius = 16;
        var cr = new CornerRadius(radius);
        PillBorder.CornerRadius = cr;
        AuroraBorderOverlay.CornerRadius = cr;
    }

    private void UpdateAuroraState() =>
        _effectsController?.UpdateAuroraState(_settings.EnableAuroraBorder, _animationsSuspended, _animationsThrottled, _isFocused, _isSending);

    private void OnQuickAnswerStateChanged(bool hasActiveConversation)
    {
        _hasActiveQuickConversation = hasActiveConversation;
        UpdateInputUiState();
    }

    private void UpdateInputUiState()
    {
        bool hasText = !string.IsNullOrEmpty(PromptTextBox.Text);
        bool showFollowUpHint = _hasActiveQuickConversation && !hasText;
        FollowUpHintText.Visibility = showFollowUpHint ? Visibility.Visible : Visibility.Collapsed;

        bool pausePlaceholder = hasText || _isFocused || showFollowUpHint || _isDissolvingUnfocused;
        PlaceholderControl.SetPaused(pausePlaceholder, instant: hasText || showFollowUpHint || _isDissolvingUnfocused);

        bool showSend = hasText;
        bool showMic = !hasText && _settings.EnableVoiceButton;
        _effectsController?.AnimateActionButtonMorph(showMic, showSend, _animationsSuspended);

        _expandController?.UpdateTarget(_lastBaseSnapshot, _settings, _isFocused, _animationsSuspended);
        UpdateQuickPreviewBubble();
    }

    private void UpdateQuickPreviewBubble()
    {
        if (_activeProvider == AiProvider.YakishAi && _settings.EnableExperimentalYakishAi)
        {
            UpdateYakishAiPreviewBubble();
            return;
        }

        CancelYakishAiAutoExecute();

        if (!_settings.EnableQuickPreviewBubble || !_isFocused)
        {
            _popups?.HidePreview();
            return;
        }

        QuickPreviewResult? result = QuickEvaluatorService.TryEvaluate(PromptTextBox.Text);
        if (result is null)
        {
            _popups?.HidePreview();
            return;
        }

        _popups?.ShowPreview(result, _lastBaseSnapshot, _settings.OverlayGapPx, _settings.AnchorOverlayAboveBar, _currentBarRect);
    }

    private void UpdateYakishAiPreviewBubble()
    {
        string raw = PromptTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            CancelYakishAiAutoExecute();
            if (!_showingYakishAiStatus)
            {
                _popups?.HidePreview();
            }

            return;
        }

        // User started typing a fresh command — dismiss any previous status badge.
        if (_showingYakishAiStatus)
        {
            _yakishAiStatusHideTimer?.Stop();
            _showingYakishAiStatus = false;
        }

        if (!_isFocused)
        {
            CancelYakishAiAutoExecute();
            _popups?.HidePreview();
            return;
        }

        // Keep local calculator / unit converter / URL preview active in YakishAI mode too.
        QuickPreviewResult? evalResult = QuickEvaluatorService.TryEvaluate(raw);
        if (evalResult is not null)
        {
            CancelYakishAiAutoExecute();
            if (_settings.EnableQuickPreviewBubble)
            {
                _popups?.ShowPreview(evalResult, _lastBaseSnapshot, _settings.OverlayGapPx, _settings.AnchorOverlayAboveBar, _currentBarRect);
            }

            return;
        }

        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(raw);
        if (cmd is not null)
        {
            CancelYakishAiAutoExecute();

            var preview = new QuickPreviewResult(
                Kind: QuickPreviewKind.LocalCommand,
                PrimaryText: cmd.Title,
                SecondaryHint: cmd.Subtitle,
                CopyText: string.Empty,
                AutoExecuteDelayMs: 0);
            _popups?.ShowPreview(preview, _lastBaseSnapshot, _settings.OverlayGapPx, _settings.AnchorOverlayAboveBar, _currentBarRect);
            return;
        }

        CancelYakishAiAutoExecute();
        if (raw.Trim().Length >= 3)
        {
            var fallback = new QuickPreviewResult(
                Kind: QuickPreviewKind.LocalUnrecognized,
                PrimaryText: "Komut tanınmadı",
                SecondaryHint: "Uygulama aç/kapat, ses %, arama, sayaç veya WhatsApp yazın",
                CopyText: string.Empty,
                SuggestedPrompt: raw.Trim());
            _popups?.ShowPreview(fallback, _lastBaseSnapshot, _settings.OverlayGapPx, _settings.AnchorOverlayAboveBar, _currentBarRect);
        }
        else
        {
            _popups?.HidePreview();
        }
    }

    private void CancelYakishAiAutoExecute()
    {
        _yakishAiAutoTimer?.Stop();
        _pendingYakishAiCommand = null;
        _pendingYakishAiRawText = null;
    }

    private void OnYakishAiAutoTimerTick(object? sender, EventArgs e)
    {
        _yakishAiAutoTimer?.Stop();
        YakishAiParsedCommand? cmd = _pendingYakishAiCommand;
        string? rawText = _pendingYakishAiRawText;
        _pendingYakishAiCommand = null;
        _pendingYakishAiRawText = null;

        if (_isShuttingDown || _isExecutingYakishAi || cmd is null || _activeProvider != AiProvider.YakishAi || !_settings.EnableExperimentalYakishAi)
        {
            return;
        }

        if (!string.Equals(PromptTextBox.Text, rawText, StringComparison.Ordinal))
        {
            return;
        }

        _ = ExecuteYakishAiCommandAsync(cmd, rawText ?? PromptTextBox.Text);
    }

    private async Task ExecuteYakishAiCommandAsync(YakishAiParsedCommand command, string originalInput)
    {
        if (_isExecutingYakishAi)
        {
            return;
        }

        _isExecutingYakishAi = true;
        CancelYakishAiAutoExecute();

        try
        {
            if (!string.IsNullOrWhiteSpace(originalInput))
            {
                _promptHistory.Add(originalInput.Trim());
            }

            _isDissolvingUnfocused = true;
            _dissolveResumeTimer?.Stop();
            _typingOverlay?.ClearWithSparkleDissolve();
            _dissolveResumeTimer?.Start();
            _effectsController?.PlaySuccessShimmer(ActualWidth, _animationsSuspended);
            UpdateInputUiState();

            YakishAiExecutionResult result = await _yakishAiExecutor.ExecuteAsync(command, _settings);
            if (_isShuttingDown)
            {
                return;
            }

            ShowYakishAiStatusBadge(
                result.StatusBadgeText,
                isError: !result.Success,
                durationMs: result.Success ? Math.Max(1850, result.DisplayDurationMs) : Math.Max(2800, result.DisplayDurationMs),
                subtitle: result.ErrorMessage);
        }
        finally
        {
            _isExecutingYakishAi = false;
        }
    }

    private void ShowYakishAiStatusBadge(string title, bool isError, int durationMs = 1850, string? subtitle = null)
    {
        _showingYakishAiStatus = true;
        _yakishAiStatusHideTimer?.Stop();
        if (_yakishAiStatusHideTimer is not null)
        {
            _yakishAiStatusHideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 800, 6000));
            _yakishAiStatusHideTimer.Start();
        }

        var statusResult = new QuickPreviewResult(
            Kind: QuickPreviewKind.LocalStatus,
            PrimaryText: title,
            SecondaryHint: subtitle ?? string.Empty,
            CopyText: string.Empty,
            IsErrorStatus: isError);

        _popups?.ShowPreview(statusResult, _lastBaseSnapshot, _settings.OverlayGapPx, _settings.AnchorOverlayAboveBar, _currentBarRect);
    }

    private void OnYakishAiStatusHideTick(object? sender, EventArgs e)
    {
        _yakishAiStatusHideTimer?.Stop();
        _showingYakishAiStatus = false;
        if (string.IsNullOrEmpty(PromptTextBox.Text))
        {
            _popups?.HidePreview();
        }
    }

    private void RefreshEnvironmentAndPlaceholders()
    {
        if (_isShuttingDown) return;

        bool enableGame = _settings.EnableGamePauseMode;
        bool enableBattery = _settings.EnablePowerSaverOnBattery;

        _ = Task.Run(() => _perfMonitor.Evaluate(enableGame, enableBattery))
            .ContinueWith(task =>
            {
                if (_isShuttingDown || task.IsFaulted || task.IsCanceled) return;
                var perf = task.Result;

                Dispatcher.BeginInvoke(() =>
                {
                    if (_isShuttingDown) return;

                    if (perf.ShouldSuspendAnimations != _animationsSuspended || perf.ShouldThrottleAnimations != _animationsThrottled)
                    {
                        _animationsSuspended = perf.ShouldSuspendAnimations;
                        _animationsThrottled = perf.ShouldThrottleAnimations;

                        if (_animationsSuspended)
                        {
                            _zOrderWatchdog?.Stop();
                        }
                        else if (Visibility == Visibility.Visible && _zOrderWatchdog is { IsEnabled: false })
                        {
                            _zOrderWatchdog.Start();
                        }

                        PlaceholderControl.SetPerformanceMode(_animationsSuspended, _animationsThrottled);
                        _typingOverlay?.Configure(
                            _settings.EnableTypingAnimations && !_animationsSuspended,
                            _settings.EnableSmoothCaret && !_animationsSuspended && !_animationsThrottled,
                            _settings.EnableSparkleDissolve && !_animationsSuspended);
                        UpdateAuroraState();
                    }

                    UpdateDynamicPlaceholders(force: false);
                });
            }, TaskScheduler.Default);
    }

    private void OnActiveAppChanged(string? processName)
    {
        if (!_settings.EnableDynamicPlaceholders) return;
        UpdateDynamicPlaceholders(force: false);
    }

    private void UpdateDynamicPlaceholders(bool force, bool forceRestart = false)
    {
        int hour = DateTime.Now.Hour;
        string? proc = _taskbarTracker.LastActiveAppProcessName;

        if (!force && hour == _lastPlaceholderHour && string.Equals(proc, _lastPlaceholderProcess, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _lastPlaceholderHour = hour;
        _lastPlaceholderProcess = proc;

        string leadPhrase = AiProviderMetadata.LeadPlaceholder(_activeProvider);
        IReadOnlyList<string> phrases = DynamicPlaceholderService.BuildContextualPlaceholders(
            _settings.Placeholders,
            DateTime.Now,
            proc,
            _settings.EnableDynamicPlaceholders,
            providerLeadPhrase: leadPhrase);

        PlaceholderControl.Configure(
            phrases,
            _settings.DisplayDurationMs,
            _settings.CharDropDelayMs,
            _settings.CharTypeDelayMs,
            forceRestart: forceRestart);
    }

    private void OnPreviewActionPromptSelected(string suggestedPrompt)
    {
        CancelYakishAiAutoExecute();
        _popups?.HidePreview();
        _typingOverlay?.ClearWithLaunchWarp();
        if (_activeProvider == AiProvider.YakishAi)
        {
            SwitchProvider(AiProvider.Gemini, animateLogo: true);
        }

        if (_settings.PreferAgyQuickAnswer)
        {
            TriggerAgyQuickAnswer(suggestedPrompt);
        }
        else
        {
            _ = TriggerGeminiAppAsync(suggestedPrompt, startNewChat: _settings.DefaultNewChat);
        }
    }

    private async Task HandleUrlPreviewActionAsync(string url, bool isTranslate)
    {
        try
        {
            _popups?.HidePreview();
            _typingOverlay?.ClearWithLaunchWarp();

            string displayLabel = QuickAnswerWindow.BuildUrlDisplayLabel(url, isTranslate);
            _promptHistory.Add(displayLabel);

            if (_settings.PreferAgyQuickAnswer)
            {
                _isFocused = true;
                UpdatePillVisualState();
                UpdateInputUiState();
                _effectsController?.PlaySuccessShimmer(ActualWidth, _animationsSuspended);

                _popups?.ShowUrlQuickAnswer(
                    _activeProvider == AiProvider.YakishAi ? AiProvider.Gemini : _activeProvider,
                    url,
                    isTranslate,
                    _activeProvider == AiProvider.YakishAi ? _settings.AgyModel : GetActiveProviderModel(),
                    _activeProvider == AiProvider.YakishAi ? _settings.AgyExePath : GetActiveProviderExePath(),
                    _lastBaseSnapshot,
                    _settings.OverlayGapPx,
                    _currentBarRect.IsEmpty ? _lastBaseSnapshot?.BarRect : _currentBarRect,
                    _settings.AnchorOverlayAboveBar);

                if (!PromptTextBox.IsKeyboardFocusWithin)
                {
                    PromptTextBox.Focus();
                    Keyboard.Focus(PromptTextBox);
                }

                return;
            }

            WebPageFetchResult fetched = await WebPageContentFetcher.FetchReadableTextAsync(url);
            string prompt = QuickAnswerWindow.BuildSafeWebContentPrompt(
                url,
                fetched.Title,
                fetched.Success ? fetched.PlainText : null,
                isTranslate);
            _ = TriggerGeminiAppAsync(prompt, startNewChat: _settings.DefaultNewChat);
        }
        catch (Exception ex)
        {
            App.LogEvent($"URL action error: {ex.Message}");
            _trayService?.ShowBalloonTip("GeminiTaskbar", $"Bağlantı işlenemedi: {ex.Message}");
        }
    }

    private void OnMultilineSubmitRequested(string text, bool altPressed, bool startNewChat)
    {
        _preservedMultilineDraft = null;
        _preservedMultilineSingleLineKey = null;
        _typingOverlay?.SetTextSilently(string.Empty);
        UpdateInputUiState();

        // Keep Alt+Enter semantics identical to DispatchSubmit in the taskbar bar.
        bool useQuickAnswer = altPressed ? !_settings.PreferAgyQuickAnswer : _settings.PreferAgyQuickAnswer;
        if (useQuickAnswer)
        {
            TriggerAgyQuickAnswer(text);
        }
        else
        {
            _ = TriggerGeminiAppAsync(text, startNewChat);
        }
    }

    private void OnMultilineCancelledWithDraft(string draft, bool restoreFocus)
    {
        string flattened = draft.Replace("\r\n", " ").Replace("\n", " ");
        _preservedMultilineDraft = draft.Contains('\n') ? draft : null;
        _preservedMultilineSingleLineKey = _preservedMultilineDraft is not null ? flattened : null;

        _typingOverlay?.SetTextSilently(flattened);
        if (restoreFocus)
        {
            FocusSearchInput();
        }

        UpdateInputUiState();
    }

    private void TriggerAgyQuickAnswer(string prompt)
    {
        string trimmed = prompt.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);
            return;
        }

        _promptHistory.Add(trimmed);
        _popups?.HidePreview();
        _typingOverlay?.ClearWithLaunchWarp();

        // Keep keyboard focus firmly in the taskbar bar so follow-up prompts are typed right here!
        _isFocused = true;
        UpdatePillVisualState();
        UpdateInputUiState();

        _effectsController?.PlaySuccessShimmer(ActualWidth, _animationsSuspended);

        _popups?.ShowQuickAnswer(
            _activeProvider == AiProvider.YakishAi ? AiProvider.Gemini : _activeProvider,
            trimmed,
            _activeProvider == AiProvider.YakishAi ? _settings.AgyModel : GetActiveProviderModel(),
            _activeProvider == AiProvider.YakishAi ? _settings.AgyExePath : GetActiveProviderExePath(),
            _lastBaseSnapshot,
            _settings.OverlayGapPx,
            _currentBarRect.IsEmpty ? _lastBaseSnapshot?.BarRect : _currentBarRect,
            _settings.AnchorOverlayAboveBar);

        if (!PromptTextBox.IsKeyboardFocusWithin)
        {
            PromptTextBox.Focus();
            Keyboard.Focus(PromptTextBox);
        }
    }

    private async Task TriggerGeminiAppAsync(string prompt, bool startNewChat)
    {
        if (_isSending) return;

        _isSending = true;
        _popups?.HidePreview();
        UpdateAuroraState();
        _effectsController?.StartSendingIconSpin();

        try
        {
            string trimmed = prompt.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                _promptHistory.Add(trimmed);
                _typingOverlay?.ClearWithLaunchWarp();
            }

            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();

            TaskbarSnapshot? snapshot = _taskbarTracker.CurrentSnapshot;
            var result = await _geminiService.SendPromptAsync(trimmed, startNewChat, _settings, snapshot);

            if (result.Success)
            {
                _effectsController?.PlaySuccessShimmer(ActualWidth, _animationsSuspended);
            }
            else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                _trayService?.ShowBalloonTip("GeminiTaskbar", result.ErrorMessage);
            }
        }
        finally
        {
            _isSending = false;
            _effectsController?.StopSendingIconSpin();
            UpdateAuroraState();
            EnsureTopmostAboveTaskbar();
        }
    }

    private async Task TriggerVoiceDictationAsync()
    {
        // Provider-agnostic Windows 11 Voice Typing (Win + H) directly inside the taskbar input box.
        FocusSearchInput();
        await Task.Delay(75);
        NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_H);
    }

    private void SetStartWithWindows(bool enabled)
    {
        _settings.StartWithWindows = enabled;
        _startupService.SetEnabled(enabled);

        MenuStartWithWindows.IsChecked = enabled;
        _trayService?.UpdateStartWithWindowsState(enabled);
        TrySaveSettings(_settings);
    }

    private void OpenSettingsDialog()
    {
        if (_isSettingsOpen) return;
        _isSettingsOpen = true;

        try
        {
            var dialog = new SettingsWindow(_settings)
            {
                Owner = this,
                Topmost = true
            };
            if (dialog.ShowDialog() == true)
            {
                AppSettings updated = dialog.ResultSettings;
                _startupService.SetEnabled(updated.StartWithWindows);
                ApplySettings(updated, forceRestartPlaceholders: true);
                TrySaveSettings(updated);
            }
        }
        finally
        {
            _isSettingsOpen = false;
            EnsureTopmostAboveTaskbar();
        }
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume || _isShuttingDown)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_isShuttingDown) return;
            _taskbarTracker.ResetCacheAndRefresh();
            EnforceZOrderAboveTaskbarIfNeeded(force: true);
        });
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isShuttingDown = true;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _zOrderWatchdog?.Stop();
        _environmentTimer?.Stop();
        _unfocusedClearTimer?.Stop();
        _dissolveResumeTimer?.Stop();
        _yakishAiAutoTimer?.Stop();
        _yakishAiStatusHideTimer?.Stop();
        _expandController?.Stop();
        if (_debouncedSaveTimer is { IsEnabled: true })
        {
            _debouncedSaveTimer.Stop();
            TrySaveSettings(_settings);
        }

        _popups?.ForceCloseAll();
        _globalHotkey.Dispose();
        _taskbarTracker.Dispose();
        _perfMonitor.Dispose();
        _trayService?.Dispose();
        _localTimers.Dispose();
        _agyService.Dispose();

        // Ensure external WM_CLOSE (e.g., Inno Setup upgrade/uninstall) exits cleanly with no zombie process.
        Application.Current.Shutdown();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
        {
            // Prevent Alt+F4 from closing the taskbar pill accidentally; simply unfocus it.
            e.Handled = true;
            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();
        }
    }

    private void RootPillGrid_MouseMove(object sender, MouseEventArgs e) =>
        _effectsController?.UpdateMagneticLogo(e.GetPosition(IconHost), _settings.EnableMagneticLogo, _animationsSuspended, _isSending);

    private void PillBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        UpdatePillVisualState();
    }

    private void PillBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        UpdatePillVisualState();
        _effectsController?.ResetMagneticLogo();
    }

    private void IconHost_MouseEnter(object sender, MouseEventArgs e) =>
        _effectsController?.OnIconHoverEnter(_settings.EnableMagneticLogo, _animationsSuspended, _isSending);

    private void IconHost_MouseLeave(object sender, MouseEventArgs e) =>
        _effectsController?.OnIconHoverLeave(_isSending);

    private void PillBorder_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == IconHost || e.OriginalSource == GeminiLogoImage)
        {
            return;
        }

        if (!IsActive)
        {
            Activate();
        }

        if (!PromptTextBox.IsKeyboardFocusWithin)
        {
            PromptTextBox.Focus();
            Keyboard.Focus(PromptTextBox);
        }
    }

    private void IconHost_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        AiProvider next = e.Delta < 0
            ? AiProviderMetadata.Next(_activeProvider, _settings.EnableExperimentalYakishAi)
            : AiProviderMetadata.Previous(_activeProvider, _settings.EnableExperimentalYakishAi);
        SwitchProvider(next, animateLogo: true, debounceSave: true);
    }

    private void IconHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SwitchProvider(AiProviderMetadata.Next(_activeProvider, _settings.EnableExperimentalYakishAi), animateLogo: true);
    }

    private void MicButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _ = TriggerVoiceDictationAsync();
    }

    private void SendButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        bool altDown = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
        bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        DispatchSubmit(PromptTextBox.Text, altDown, ctrlDown);
    }

    private void ActionButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Border b)
        {
            b.Background = _theme.IsDark ? HoverActionBgDark : HoverActionBgLight;
        }
    }

    private void ActionButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Border b)
        {
            b.Background = Brushes.Transparent;
        }
    }

    private void PromptTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = true;
        CancelUnfocusedClearTimer();
        CancelDissolvePlaceholderHold();
        UpdatePillVisualState();
        UpdateInputUiState();

        // Pre-warm Gemini worker in parallel while the user types so Enter delivers near-instant replies.
        if (_activeProvider == AiProvider.Gemini && _settings.PreferAgyQuickAnswer && !_hasActiveQuickConversation)
        {
            _agyService.WarmUpGemini(GetActiveProviderModel(), GetActiveProviderExePath());
        }
    }

    private void PromptTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = false;
        UpdatePillVisualState();
        UpdateInputUiState();
        StartUnfocusedClearTimerIfNeeded();
    }

    private void StartUnfocusedClearTimerIfNeeded()
    {
        if (_unfocusedClearTimer is null)
        {
            return;
        }

        if (_isShuttingDown ||
            _isFocused ||
            _isSending ||
            _isSettingsOpen ||
            _popups?.IsMultilineVisible == true ||
            string.IsNullOrEmpty(PromptTextBox.Text))
        {
            _unfocusedClearTimer.Stop();
            return;
        }

        _unfocusedClearTimer.Stop();
        _unfocusedClearTimer.Start();
    }

    private void CancelUnfocusedClearTimer() =>
        _unfocusedClearTimer?.Stop();

    private void CancelDissolvePlaceholderHold()
    {
        _dissolveResumeTimer?.Stop();
        _isDissolvingUnfocused = false;
    }

    private void OnDissolveResumeTimerTick(object? sender, EventArgs e)
    {
        _dissolveResumeTimer?.Stop();
        if (!_isDissolvingUnfocused)
        {
            return;
        }

        _isDissolvingUnfocused = false;
        if (!_isShuttingDown)
        {
            UpdateInputUiState();
        }
    }

    private void OnUnfocusedClearTimerTick(object? sender, EventArgs e)
    {
        _unfocusedClearTimer?.Stop();

        if (_isShuttingDown ||
            _isFocused ||
            _isSending ||
            _isSettingsOpen ||
            _popups?.IsMultilineVisible == true ||
            string.IsNullOrEmpty(PromptTextBox.Text))
        {
            return;
        }

        _promptHistory.Add(PromptTextBox.Text);
        _preservedMultilineDraft = null;
        _preservedMultilineSingleLineKey = null;
        _popups?.HidePreview();

        // Hold placeholder paused while SparkleDissolve plays so the burst matches Esc cleanly
        // and leaves a brief visual beat before the next placeholder phrase begins typing.
        _isDissolvingUnfocused = true;
        _dissolveResumeTimer?.Stop();
        _typingOverlay?.ClearWithSparkleDissolve();
        UpdateInputUiState();
        _dissolveResumeTimer?.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            _expandController?.UpdateTarget(_lastBaseSnapshot, _settings, _isFocused, _animationsSuspended));
    }

    private void PromptTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isNavigatingHistory)
        {
            _promptHistory.ResetNavigation();
        }

        if (_preservedMultilineSingleLineKey is not null &&
            !string.Equals(PromptTextBox.Text, _preservedMultilineSingleLineKey, StringComparison.Ordinal))
        {
            _preservedMultilineDraft = null;
            _preservedMultilineSingleLineKey = null;
        }

        if (string.IsNullOrEmpty(PromptTextBox.Text))
        {
            CancelUnfocusedClearTimer();
        }
        else if (!_isFocused)
        {
            StartUnfocusedClearTimerIfNeeded();
        }

        UpdateInputUiState();
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            _expandController?.UpdateTarget(_lastBaseSnapshot, _settings, _isFocused, _animationsSuspended));
    }

    private void PromptTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool shiftDown = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        bool altDown = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
        bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        if (key == Key.Enter)
        {
            if (shiftDown && !altDown && !ctrlDown)
            {
                e.Handled = true;
                if (_settings.EnableExperimentalMultiline)
                {
                    _popups?.HidePreview();
                    string draftToEdit = _preservedMultilineDraft ?? PromptTextBox.Text;
                    _popups?.OpenMultiline(
                        draftToEdit,
                        _lastBaseSnapshot,
                        _settings.OverlayGapPx,
                        _settings.AnchorOverlayAboveBar,
                        _currentBarRect.IsEmpty ? _lastBaseSnapshot?.BarRect : _currentBarRect);
                }

                return;
            }

            e.Handled = true;
            DispatchSubmit(PromptTextBox.Text, altDown, ctrlDown);
        }
        else if (key == Key.Up && !shiftDown && !altDown && !ctrlDown && PromptTextBox.LineCount <= 1)
        {
            if (_promptHistory.TryNavigatePrevious(PromptTextBox.Text, out string prev))
            {
                _isNavigatingHistory = true;
                try
                {
                    _typingOverlay?.SetTextSilently(prev);
                    PromptTextBox.CaretIndex = prev.Length;
                    UpdateInputUiState();
                }
                finally
                {
                    _isNavigatingHistory = false;
                }

                e.Handled = true;
            }
        }
        else if (key == Key.Down && !shiftDown && !altDown && !ctrlDown && PromptTextBox.LineCount <= 1)
        {
            if (_promptHistory.TryNavigateNext(PromptTextBox.Text, out string next))
            {
                _isNavigatingHistory = true;
                try
                {
                    _typingOverlay?.SetTextSilently(next);
                    PromptTextBox.CaretIndex = next.Length;
                    UpdateInputUiState();
                }
                finally
                {
                    _isNavigatingHistory = false;
                }

                e.Handled = true;
            }
        }
        else if (key == Key.Tab && !altDown && !ctrlDown && string.IsNullOrEmpty(PromptTextBox.Text))
        {
            SwitchProvider(
                shiftDown
                    ? AiProviderMetadata.Previous(_activeProvider, _settings.EnableExperimentalYakishAi)
                    : AiProviderMetadata.Next(_activeProvider, _settings.EnableExperimentalYakishAi),
                animateLogo: true);
            e.Handled = true;
        }
        else if (ctrlDown && !altDown && key is Key.D1 or Key.D2 or Key.D3 or Key.D4)
        {
            if (key == Key.D4 && !_settings.EnableExperimentalYakishAi)
            {
                return;
            }

            AiProvider target = key switch
            {
                Key.D1 => AiProvider.Gemini,
                Key.D2 => AiProvider.Claude,
                Key.D4 => AiProvider.YakishAi,
                _ => AiProvider.ChatGpt
            };
            SwitchProvider(target, animateLogo: true);
            e.Handled = true;
        }
        else if (ctrlDown && shiftDown && !altDown && key == Key.C && _popups?.IsQuickAnswerVisible == true)
        {
            _popups.CopyLatestQuickAnswer();
            e.Handled = true;
        }
        else if (key == Key.Escape)
        {
            e.Handled = true;
            CancelYakishAiAutoExecute();
            _showingYakishAiStatus = false;
            _yakishAiStatusHideTimer?.Stop();
            _popups?.HidePreview();
            if (!string.IsNullOrEmpty(PromptTextBox.Text))
            {
                // Keep cleared draft recoverable via Up arrow so accidental Esc never destroys typed text.
                _promptHistory.Add(PromptTextBox.Text);
                _typingOverlay?.ClearWithSparkleDissolve();
                UpdateInputUiState();
                return;
            }

            if (_popups?.IsQuickAnswerVisible == true)
            {
                _popups.HideQuickAnswer();
            }

            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();
        }
    }

    private void DispatchSubmit(string text, bool altPressed, bool ctrlPressed)
    {
        if (_activeProvider == AiProvider.YakishAi && _settings.EnableExperimentalYakishAi)
        {
            CancelYakishAiAutoExecute();
            string trimmed = text.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return;
            }

            YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(trimmed);
            if (cmd is not null)
            {
                _ = ExecuteYakishAiCommandAsync(cmd, trimmed);
                return;
            }

            if (altPressed)
            {
                OnPreviewActionPromptSelected(trimmed);
                return;
            }

            ShowYakishAiStatusBadge("Komut tanınmadı", isError: true, durationMs: 2200, subtitle: "Alt+Enter veya butonla Gemini'ye sorabilirsiniz");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);
            return;
        }

        bool useAgy = altPressed ? !_settings.PreferAgyQuickAnswer : _settings.PreferAgyQuickAnswer;

        if (useAgy && !ctrlPressed)
        {
            TriggerAgyQuickAnswer(text);
        }
        else
        {
            bool startNewChat = ctrlPressed ? !_settings.DefaultNewChat : _settings.DefaultNewChat;
            _ = TriggerGeminiAppAsync(text, startNewChat);
        }
    }

    private void BarContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool canReopen = _popups is { HasPreservedQuickAnswer: true, IsQuickAnswerVisible: false };
        MenuReopenLastChat.Visibility = canReopen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MenuReopenLastChat_Click(object sender, RoutedEventArgs e)
    {
        if (_popups?.ReopenPreservedQuickAnswer(
                _lastBaseSnapshot,
                _settings.OverlayGapPx,
                _currentBarRect.IsEmpty ? _lastBaseSnapshot?.BarRect : _currentBarRect,
                _settings.AnchorOverlayAboveBar) == true)
        {
            FocusSearchInput();
        }
    }

    private void MenuOpenMiniOverlay_Click(object sender, RoutedEventArgs e) =>
        _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);

    private void MenuPreferAgy_Click(object sender, RoutedEventArgs e)
    {
        _settings.PreferAgyQuickAnswer = MenuPreferAgy.IsChecked;
        TrySaveSettings(_settings);
    }

    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) =>
        OpenSettingsDialog();

    private void MenuStartWithWindows_Click(object sender, RoutedEventArgs e) =>
        SetStartWithWindows(MenuStartWithWindows.IsChecked);

    private void MenuRefreshPosition_Click(object sender, RoutedEventArgs e) =>
        _taskbarTracker.ResetCacheAndRefresh();

    private void MenuExit_Click(object sender, RoutedEventArgs e) =>
        RequestGracefulShutdown();

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
