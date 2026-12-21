using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
using Point = System.Windows.Point;

namespace GeminiTaskbar;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly TaskbarTrackerService _taskbarTracker;
    private readonly GeminiAutomationService _geminiService;
    private readonly AgyClientService _agyService;
    private readonly PowerAndGameMonitorService _perfMonitor;

    private AppSettings _settings;
    private BarThemePalette _theme;
    private AiProvider _activeProvider = AiProvider.Gemini;
    private AnimatedInputOverlay? _typingOverlay;
    private TrayIconService? _trayService;
    private QuickAnswerWindow? _quickAnswerWindow;
    private PreviewBubbleWindow? _previewBubbleWindow;
    private MultilineInputWindow? _multilineWindow;

    private IntPtr _hwnd;
    private IntPtr _currentTaskbarHwnd;
    private DispatcherTimer? _zOrderWatchdog;
    private DispatcherTimer? _environmentTimer;
    private DispatcherTimer? _draftAutoClearTimer;
    private uint _taskbarCreatedMsg;

    private TaskbarSnapshot? _lastBaseSnapshot;
    private int _currentWidthPx = 220;
    private int _targetWidthPx = 220;
    private int _currentHeightPx = 32;
    private int _targetHeightPx = 32;
    private PixelRect _currentBarRect;
    private DispatcherTimer? _expandAnimTimer;

    private bool _isHovered;
    private bool _isFocused;
    private bool _isSending;
    private bool _isShuttingDown;
    private bool _auroraRunning;
    private bool _animationsSuspended;
    private bool _animationsThrottled;
    private bool? _lastMicVisibleState;
    private bool? _lastSendVisibleState;
    private int _lastPlaceholderHour = -1;
    private string? _lastPlaceholderProcess;

    private static readonly SolidColorBrush HoverActionBgDark = CreateFrozenBrush(0x36, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush HoverActionBgLight = CreateFrozenBrush(0x18, 0x00, 0x00, 0x00);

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

        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _typingOverlay = new AnimatedInputOverlay(
            PromptTextBox,
            TypingFxCanvas,
            _theme.PillFocusBackground,
            _theme.SparkBrush,
            _theme.CaretBrush);

        _typingOverlay.TypingPulse += OnTypingPulse;
        PlaceholderControl.PhraseTransitionStarted += OnPlaceholderPhraseTransitionStarted;

        BuildProviderSubmenu();
        BuildThemeSubmenu();
        ApplySettings(_settings);
        InitializeAuxWindows();
        InitializeTrayIcon();

        _taskbarTracker.LayoutChanged += OnTaskbarLayoutChanged;
        _taskbarTracker.TaskbarActivated += OnTaskbarActivated;
        _taskbarTracker.ActiveAppChanged += OnActiveAppChanged;
        _taskbarTracker.Start(_hwnd);

        // Lightweight Win32 Z-order watchdog (microseconds, zero UIA)
        _zOrderWatchdog = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _zOrderWatchdog.Tick += (_, _) => EnforceZOrderAboveTaskbarIfNeeded();
        _zOrderWatchdog.Start();

        // Environment monitor (battery, running games, hourly placeholder refresh)
        _environmentTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _environmentTimer.Tick += (_, _) => RefreshEnvironmentAndPlaceholders();
        _environmentTimer.Start();

        // Smooth auto-expand width interpolator
        _expandAnimTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _expandAnimTimer.Tick += OnExpandAnimTick;

        // Auto-clear unfocused leftover draft text after 10 seconds with 4-color sparkle burst
        _draftAutoClearTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        _draftAutoClearTimer.Tick += OnDraftAutoClearTick;

        RefreshEnvironmentAndPlaceholders();

        // Boot-time resilience as Explorer finishes creating SearchButton and raises Shell_TrayWnd
        _ = Task.Run(async () =>
        {
            foreach (int delayMs in new[] { 250, 700, 1300, 2200, 4200 })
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

    private void InitializeAuxWindows()
    {
        _quickAnswerWindow = new QuickAnswerWindow(_agyService)
        {
            PartnerBarHwnd = _hwnd
        };
        _quickAnswerWindow.OpenInGeminiAppRequested += prompt =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _quickAnswerWindow?.HideAndCancel();
                _ = TriggerGeminiAppAsync(prompt, startNewChat: _settings.DefaultNewChat);
            });
        };
        _quickAnswerWindow.NewChatRequested += () =>
        {
            Dispatcher.BeginInvoke(FocusSearchInput);
        };

        _previewBubbleWindow = new PreviewBubbleWindow();
        _previewBubbleWindow.ActionPromptSelected += suggestedPrompt =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _previewBubbleWindow?.HidePreview();
                _typingOverlay?.ClearWithLaunchWarp();
                if (_settings.PreferAgyQuickAnswer)
                {
                    TriggerAgyQuickAnswer(suggestedPrompt);
                }
                else
                {
                    _ = TriggerGeminiAppAsync(suggestedPrompt, startNewChat: _settings.DefaultNewChat);
                }
            });
        };

        _multilineWindow = new MultilineInputWindow();
        _multilineWindow.SubmitRequested += (text, useGeminiApp, startNewChat) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _typingOverlay?.SetTextSilently(string.Empty);
                UpdateInputUiState();
                if (useGeminiApp || !_settings.PreferAgyQuickAnswer)
                {
                    _ = TriggerGeminiAppAsync(text, startNewChat);
                }
                else
                {
                    TriggerAgyQuickAnswer(text);
                }
            });
        };
        _multilineWindow.CancelledWithDraft += draft =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _typingOverlay?.SetTextSilently(draft.Replace("\r\n", " ").Replace("\n", " "));
                FocusSearchInput();
                UpdateInputUiState();
            });
        };
    }

    private void InitializeTrayIcon()
    {
        _trayService = new TrayIconService(_settings.StartWithWindows);
        _trayService.OpenMiniOverlayRequested += () => Dispatcher.BeginInvoke(() => _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false));
        _trayService.OpenSettingsRequested += () => Dispatcher.BeginInvoke(OpenSettingsDialog);
        _trayService.RefreshPositionRequested += () => Dispatcher.BeginInvoke(() => _taskbarTracker.ResetCacheAndRefresh());
        _trayService.StartWithWindowsToggled += enabled => Dispatcher.BeginInvoke(() => SetStartWithWindows(enabled));
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(ShutdownApplication);
    }

    private void BuildProviderSubmenu()
    {
        MenuProviderSubmenu.Items.Clear();
        var itemStyle = (Style)FindResource("DarkMenuItemStyle");

        var providers = new[]
        {
            (AiProvider.Gemini, "Gemini (agy)"),
            (AiProvider.Claude, "Claude (claude)"),
            (AiProvider.ChatGpt, "ChatGPT (codex)")
        };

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
        foreach (var obj in MenuProviderSubmenu.Items)
        {
            if (obj is MenuItem item && item.Tag is AiProvider provider)
            {
                item.IsChecked = provider == _activeProvider;
            }
        }
    }

    private void SwitchProvider(AiProvider provider, bool animateLogo)
    {
        if (_activeProvider == provider && !animateLogo)
        {
            ApplyProviderVisuals();
            return;
        }

        _activeProvider = provider;
        _settings.ActiveProvider = AiProviderMetadata.ToKey(provider);
        _settingsService.Save(_settings);

        ApplyProviderVisuals();
        SyncProviderSubmenuChecks();
        UpdateDynamicPlaceholders(force: true, forceRestart: true);

        if (animateLogo && !_animationsSuspended)
        {
            PlayLogoSwapAnimation();
        }
    }

    private void ApplyProviderVisuals()
    {
        try
        {
            string uri = AiProviderMetadata.LogoPackUri(_activeProvider, _theme.IsDark);
            GeminiLogoImage.Source = new BitmapImage(new Uri(uri));
        }
        catch
        {
            // Keep existing logo if pack URI cannot be loaded
        }

        var (c0, c1, c2, c3) = AiProviderMetadata.AuroraColors(_activeProvider);
        AuroraStop0.Color = c0;
        AuroraStop1.Color = c1;
        AuroraStop2.Color = c2;
        AuroraStop3.Color = c3;

        string activeModel = GetActiveProviderModel();
        IconHost.ToolTip = $"{AiProviderMetadata.DisplayName(_activeProvider)} ({activeModel}) • Tıkla veya tekerlek ile değiştir";
    }

    private void PlayLogoSwapAnimation()
    {
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.55, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210)), ease));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var spinAnim = new DoubleAnimation(-35, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = ease
        };

        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, spinAnim);
    }

    private string GetActiveProviderModel() => _activeProvider switch
    {
        AiProvider.Claude => _settings.ClaudeModel,
        AiProvider.ChatGpt => _settings.ChatGptModel,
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
                _settingsService.Save(_settings);
                ApplyThemePalette();
                SyncThemeSubmenuChecks();
            };
            MenuThemeSubmenu.Items.Add(item);
        }
    }

    private void SyncThemeSubmenuChecks()
    {
        foreach (var obj in MenuThemeSubmenu.Items)
        {
            if (obj is MenuItem item && item.Tag is string key)
            {
                item.IsChecked = string.Equals(_settings.ThemeName, key, StringComparison.OrdinalIgnoreCase);
            }
        }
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

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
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
            Dispatcher.BeginInvoke(ApplyThemePalette);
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
                _previewBubbleWindow?.HidePreview();
                Hide();
            }
            return;
        }

        _currentTaskbarHwnd = snapshot.TaskbarHwnd;

        int desiredWidthPx = ComputeDesiredWidthPx(snapshot);
        int desiredHeightPx = ComputeDesiredHeightPx(snapshot, desiredWidthPx);
        _targetWidthPx = desiredWidthPx;
        _targetHeightPx = desiredHeightPx;

        if (_currentWidthPx < 100 || !_settings.EnableAutoExpand)
        {
            _currentWidthPx = desiredWidthPx;
        }
        if (_currentHeightPx < 24)
        {
            _currentHeightPx = desiredHeightPx;
        }

        ApplyBarBounds(snapshot, _currentWidthPx, _currentHeightPx);
        if (_currentWidthPx != _targetWidthPx || _currentHeightPx != _targetHeightPx)
        {
            _expandAnimTimer?.Start();
        }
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

        if (heightChanged && _quickAnswerWindow is { Visibility: Visibility.Visible })
        {
            _quickAnswerWindow.PositionAboveBar(snapshot, _settings.OverlayGapPx, _currentBarRect);
        }

        UpdatePillCornerRadius();
    }

    private int ComputeDesiredWidthPx(TaskbarSnapshot snapshot)
    {
        int baseWidth = snapshot.BarRect.Width;
        if (!_settings.EnableAutoExpand || (!_isFocused && string.IsNullOrEmpty(PromptTextBox.Text)))
        {
            return baseWidth;
        }

        string text = PromptTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return baseWidth;
        }

        double charPx = 7.4 * snapshot.DpiScale;
        int chromePx = (int)Math.Round(76 * snapshot.DpiScale);
        int needed = chromePx + (int)Math.Ceiling(text.Length * charPx);
        int maxPx = (int)Math.Round(_settings.MaxExpandedWidthPx * snapshot.DpiScale);
        return Math.Clamp(needed, baseWidth, Math.Max(baseWidth, maxPx));
    }

    private int ComputeDesiredHeightPx(TaskbarSnapshot snapshot, int widthPx)
    {
        int baseHeight = snapshot.UsingNativeSearchSlot && snapshot.BarRect.Height == 31
            ? 32
            : snapshot.BarRect.Height;

        string text = PromptTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return baseHeight;
        }

        double dpi = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int maxPx = (int)Math.Round(_settings.MaxExpandedWidthPx * dpi);
        bool atMaxWidth = !_settings.EnableAutoExpand || widthPx >= maxPx - 4;

        // Use real WPF TextBox.LineCount (handles unspaced long words like "aaaaa..." accurately!)
        int actualLines = PromptTextBox.IsLoaded ? Math.Max(1, PromptTextBox.LineCount) : 1;
        int estimatedLines = 1;

        if (atMaxWidth)
        {
            double textAreaWidthDip = Math.Max(80.0, (widthPx / dpi) - 66.0);
            var formatted = new FormattedText(
                text,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface(PromptTextBox.FontFamily, PromptTextBox.FontStyle, PromptTextBox.FontWeight, PromptTextBox.FontStretch),
                PromptTextBox.FontSize,
                Brushes.White,
                dpi)
            {
                MaxTextWidth = textAreaWidthDip
            };

            double singleLineHeightDip = Math.Max(17.5, PromptTextBox.FontSize * 1.35);
            estimatedLines = Math.Max(1, (int)Math.Ceiling(formatted.Height / singleLineHeightDip));

            // Also account for unspaced long words where FormattedText doesn't break mid-word until overflow
            double totalWidthDip = formatted.WidthIncludingTrailingWhitespace;
            int charWrapLines = (int)Math.Ceiling(totalWidthDip / Math.Max(60.0, textAreaWidthDip - 4.0));
            estimatedLines = Math.Max(estimatedLines, charWrapLines);
        }

        int lines = Math.Clamp(Math.Max(actualLines, estimatedLines), 1, 5);
        if (lines <= 1)
        {
            return baseHeight;
        }

        int extraLinePx = (int)Math.Round(19.0 * dpi);
        int maxHeightPx = (int)Math.Round(118.0 * dpi);
        return Math.Clamp(baseHeight + ((lines - 1) * extraLinePx), baseHeight, maxHeightPx);
    }

    private void UpdateAutoExpandTarget()
    {
        if (_lastBaseSnapshot is null) return;
        int nextWidth = ComputeDesiredWidthPx(_lastBaseSnapshot);
        int nextHeight = ComputeDesiredHeightPx(_lastBaseSnapshot, nextWidth);

        if (nextWidth == _targetWidthPx && nextHeight == _targetHeightPx) return;

        _targetWidthPx = nextWidth;
        _targetHeightPx = nextHeight;

        if (_animationsSuspended)
        {
            _currentWidthPx = _targetWidthPx;
            _currentHeightPx = _targetHeightPx;
            ApplyBarBounds(_lastBaseSnapshot, _currentWidthPx, _currentHeightPx);
        }
        else
        {
            _expandAnimTimer?.Start();
        }
    }

    private void OnExpandAnimTick(object? sender, EventArgs e)
    {
        if (_lastBaseSnapshot is null || _isShuttingDown)
        {
            _expandAnimTimer?.Stop();
            return;
        }

        int wDiff = _targetWidthPx - _currentWidthPx;
        int hDiff = _targetHeightPx - _currentHeightPx;

        if (Math.Abs(wDiff) <= 2 && Math.Abs(hDiff) <= 2)
        {
            _currentWidthPx = _targetWidthPx;
            _currentHeightPx = _targetHeightPx;
            ApplyBarBounds(_lastBaseSnapshot, _currentWidthPx, _currentHeightPx);
            _expandAnimTimer?.Stop();
            return;
        }

        if (Math.Abs(wDiff) > 2)
        {
            int wStep = (int)Math.Round(wDiff * 0.28);
            _currentWidthPx += wStep == 0 ? Math.Sign(wDiff) : wStep;
        }
        else
        {
            _currentWidthPx = _targetWidthPx;
        }

        if (Math.Abs(hDiff) > 2)
        {
            int hStep = (int)Math.Round(hDiff * 0.30);
            _currentHeightPx += hStep == 0 ? Math.Sign(hDiff) : hStep;
        }
        else
        {
            _currentHeightPx = _targetHeightPx;
        }

        ApplyBarBounds(_lastBaseSnapshot, _currentWidthPx, _currentHeightPx);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _previewBubbleWindow?.HidePreview();
        _quickAnswerWindow?.CheckDismissIfOutsideFocus();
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

        var taskbarHwnd = _currentTaskbarHwnd != IntPtr.Zero && NativeMethods.IsWindow(_currentTaskbarHwnd)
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
            // Two-step NOTOPMOST -> TOPMOST forces Windows 11 DWM to promote above Shell_TrayWnd cleanly
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, flags);
        }

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, flags);
    }

    private void ApplySettings(AppSettings settings)
    {
        _settings = settings.Clone();
        _settings.Normalize();
        _activeProvider = AiProviderMetadata.Parse(_settings.ActiveProvider);

        ApplyThemePalette();
        ApplyProviderVisuals();
        SyncProviderSubmenuChecks();
        SyncThemeSubmenuChecks();

        MenuStartWithWindows.IsChecked = _settings.StartWithWindows;
        MenuPreferAgy.IsChecked = _settings.PreferAgyQuickAnswer;
        _trayService?.UpdateStartWithWindowsState(_settings.StartWithWindows);

        _typingOverlay?.Configure(
            _settings.EnableTypingAnimations && !_animationsSuspended,
            _settings.EnableSmoothCaret && !_animationsSuspended,
            _settings.EnableSparkleDissolve && !_animationsSuspended);

        UpdateDynamicPlaceholders(force: true);
        UpdateInputUiState();
        UpdateAuroraState();
    }

    private void ApplyThemePalette()
    {
        _theme = ThemeService.Resolve(_settings.ThemeName);
        PromptTextBox.Foreground = _theme.TextForeground;
        PlaceholderControl.ApplyTheme(_theme.PlaceholderForeground, _theme.CaretBrush);
        TopHighlightRim.Background = _theme.TopHighlightBrush;
        MicIconPath.Fill = _theme.PlaceholderForeground;
        SendArrowPath.Fill = _theme.CaretBrush;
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
        // Keep a consistent 16px radius so single-line is a perfect pill and multi-line becomes a sleek rounded card
        double radius = Math.Min(16.0, Math.Max(8.0, PillBorder.ActualHeight / 2.0));
        if (radius <= 0) radius = 16;
        var cr = new CornerRadius(radius);
        PillBorder.CornerRadius = cr;
        AuroraBorderOverlay.CornerRadius = cr;
    }

    private void UpdateInputUiState()
    {
        bool hasText = !string.IsNullOrEmpty(PromptTextBox.Text);
        bool pausePlaceholder = hasText || _isFocused;

        // Smooth graceful dismiss when clicked while empty; instant collapse if text was typed
        PlaceholderControl.SetPaused(pausePlaceholder, instant: hasText);

        bool showSend = hasText;
        bool showMic = !hasText && _settings.EnableVoiceButton;
        AnimateActionButtonMorph(showMic, showSend);

        UpdateAutoExpandTarget();
        UpdateQuickPreviewBubble();
    }

    private void AnimateActionButtonMorph(bool showMic, bool showSend)
    {
        bool immediate = _animationsSuspended || _lastMicVisibleState is null;

        if (_lastMicVisibleState != showMic)
        {
            _lastMicVisibleState = showMic;
            MicButton.IsHitTestVisible = showMic;

            if (immediate)
            {
                MicButton.BeginAnimation(OpacityProperty, null);
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                MicRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
                MicTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);

                MicButton.Opacity = showMic ? 1.0 : 0.0;
                MicScaleTransform.ScaleX = showMic ? 1.0 : 0.35;
                MicScaleTransform.ScaleY = showMic ? 1.0 : 0.35;
                MicRotateTransform.Angle = showMic ? 0.0 : -28.0;
                MicTranslateTransform.Y = showMic ? 0.0 : 5.0;
            }
            else if (showMic)
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 };
                var dur = TimeSpan.FromMilliseconds(220);
                MicButton.BeginAnimation(OpacityProperty, new DoubleAnimation(MicButton.Opacity, 1.0, TimeSpan.FromMilliseconds(170)));
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                MicRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(25.0, 0.0, dur) { EasingFunction = ease });
                MicTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5.0, 0.0, dur) { EasingFunction = ease });
            }
            else
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var dur = TimeSpan.FromMilliseconds(170);
                MicButton.BeginAnimation(OpacityProperty, new DoubleAnimation(MicButton.Opacity, 0.0, dur) { EasingFunction = ease });
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(MicScaleTransform.ScaleX, 0.35, dur) { EasingFunction = ease });
                MicScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(MicScaleTransform.ScaleY, 0.35, dur) { EasingFunction = ease });
                MicRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(MicRotateTransform.Angle, -30.0, dur) { EasingFunction = ease });
                MicTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(MicTranslateTransform.Y, 5.0, dur) { EasingFunction = ease });
            }
        }

        if (_lastSendVisibleState != showSend)
        {
            _lastSendVisibleState = showSend;
            SendButton.IsHitTestVisible = showSend;

            if (immediate)
            {
                SendButton.BeginAnimation(OpacityProperty, null);
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                SendRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
                SendTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);

                SendButton.Opacity = showSend ? 1.0 : 0.0;
                SendScaleTransform.ScaleX = showSend ? 1.0 : 0.4;
                SendScaleTransform.ScaleY = showSend ? 1.0 : 0.4;
                SendRotateTransform.Angle = showSend ? 0.0 : -20.0;
                SendTranslateTransform.X = showSend ? 0.0 : -6.0;
            }
            else if (showSend)
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
                var dur = TimeSpan.FromMilliseconds(210);
                SendButton.BeginAnimation(OpacityProperty, new DoubleAnimation(SendButton.Opacity, 1.0, TimeSpan.FromMilliseconds(160)));
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.0, dur) { EasingFunction = ease });
                SendRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-20.0, 0.0, dur) { EasingFunction = ease });
                SendTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-6.0, 0.0, dur) { EasingFunction = ease });
            }
            else
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                var dur = TimeSpan.FromMilliseconds(160);
                SendButton.BeginAnimation(OpacityProperty, new DoubleAnimation(SendButton.Opacity, 0.0, dur) { EasingFunction = ease });
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(SendScaleTransform.ScaleX, 0.4, dur) { EasingFunction = ease });
                SendScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(SendScaleTransform.ScaleY, 0.4, dur) { EasingFunction = ease });
                SendTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(SendTranslateTransform.X, 8.0, dur) { EasingFunction = ease });
            }
        }
    }

    private void UpdateQuickPreviewBubble()
    {
        if (!_settings.EnableQuickPreviewBubble || !_isFocused)
        {
            _previewBubbleWindow?.HidePreview();
            return;
        }

        var result = QuickEvaluatorService.TryEvaluate(PromptTextBox.Text);
        if (result is null)
        {
            _previewBubbleWindow?.HidePreview();
            return;
        }

        _previewBubbleWindow?.ShowPreview(result, _lastBaseSnapshot, _settings.OverlayGapPx);
    }

    private void RefreshEnvironmentAndPlaceholders()
    {
        if (_isShuttingDown) return;

        var perf = _perfMonitor.Evaluate(_settings.EnableGamePauseMode, _settings.EnablePowerSaverOnBattery);
        if (perf.ShouldSuspendAnimations != _animationsSuspended || perf.ShouldThrottleAnimations != _animationsThrottled)
        {
            _animationsSuspended = perf.ShouldSuspendAnimations;
            _animationsThrottled = perf.ShouldThrottleAnimations;

            PlaceholderControl.SetPerformanceMode(_animationsSuspended, _animationsThrottled);
            _typingOverlay?.Configure(
                _settings.EnableTypingAnimations && !_animationsSuspended,
                _settings.EnableSmoothCaret && !_animationsSuspended && !_animationsThrottled,
                _settings.EnableSparkleDissolve && !_animationsSuspended);
            UpdateAuroraState();
        }

        UpdateDynamicPlaceholders(force: false);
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

        var phrases = DynamicPlaceholderService.BuildContextualPlaceholders(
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

    // Animation #1: Aurora 4-Color Rotating Border
    private void UpdateAuroraState()
    {
        bool showAurora = _settings.EnableAuroraBorder && !_animationsSuspended && (_isFocused || _isSending);

        if (showAurora)
        {
            double targetOpacity = _isSending ? 0.95 : (_animationsThrottled ? 0.55 : 0.82);
            AuroraBorderOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(220)));

            if (!_auroraRunning && !_animationsThrottled)
            {
                _auroraRunning = true;
                var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(_isSending ? 1.8 : 4.6))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                AuroraBrushRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
        }
        else
        {
            AuroraBorderOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
            if (_auroraRunning)
            {
                _auroraRunning = false;
                AuroraBrushRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            }
        }
    }

    // Animation #4: Rhythmic Typing Pulse on border intensity
    private void OnTypingPulse()
    {
        if (_animationsSuspended || _animationsThrottled || !_settings.EnableAuroraBorder || !_isFocused) return;

        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.78, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)),
            new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        AuroraBorderOverlay.BeginAnimation(OpacityProperty, pulse);
    }

    // Animation #8: Subtle Logo Breathing ONLY when placeholder changes to a new phrase
    private void OnPlaceholderPhraseTransitionStarted()
    {
        if (_animationsSuspended || _isSending) return;

        var breath = new DoubleAnimationUsingKeyFrames();
        breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));

        var gentleTilt = new DoubleAnimationUsingKeyFrames();
        gentleTilt.KeyFrames.Add(new EasingDoubleKeyFrame(22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        gentleTilt.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));

        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, breath);
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, breath);
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, gentleTilt);
    }

    // Animation #10: Success Shimmer sweep across the pill
    private void PlaySuccessShimmer()
    {
        if (_animationsSuspended) return;

        double endX = Math.Max(ActualWidth, 240) + 40;
        var sweep = new DoubleAnimation(-120, endX, TimeSpan.FromMilliseconds(540))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(540))));

        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, sweep);
        SuccessShimmerLayer.BeginAnimation(OpacityProperty, fade);
    }

    private void TriggerAgyQuickAnswer(string prompt)
    {
        var trimmed = prompt.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);
            return;
        }

        _previewBubbleWindow?.HidePreview();
        _typingOverlay?.ClearWithLaunchWarp();

        Keyboard.ClearFocus();
        _isFocused = false;
        UpdatePillVisualState();
        UpdateInputUiState();

        PlaySuccessShimmer();

        if (_quickAnswerWindow is null) return;

        string model = GetActiveProviderModel();
        string exePath = GetActiveProviderExePath();

        bool continueExisting = _quickAnswerWindow.HasActiveConversation && _quickAnswerWindow.CurrentProvider == _activeProvider;
        if (continueExisting)
        {
            _quickAnswerWindow.ContinuePrompt(
                _activeProvider,
                trimmed,
                model,
                exePath,
                _lastBaseSnapshot,
                _settings.OverlayGapPx,
                _lastBaseSnapshot?.BarRect);
        }
        else
        {
            _quickAnswerWindow.StartPrompt(
                _activeProvider,
                trimmed,
                model,
                exePath,
                _lastBaseSnapshot,
                _settings.OverlayGapPx,
                _lastBaseSnapshot?.BarRect);
        }
    }

    private async Task TriggerGeminiAppAsync(string prompt, bool startNewChat)
    {
        if (_isSending) return;

        _isSending = true;
        _previewBubbleWindow?.HidePreview();
        UpdateAuroraState();
        StartSendingIconAnimation();

        try
        {
            var trimmed = prompt.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                _typingOverlay?.ClearWithLaunchWarp();
            }

            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();

            var snapshot = _taskbarTracker.CurrentSnapshot;
            var result = await _geminiService.SendPromptAsync(trimmed, startNewChat, _settings, snapshot);

            if (result.Success)
            {
                PlaySuccessShimmer();
            }
            else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                _trayService?.ShowBalloonTip("GeminiTaskbar", result.ErrorMessage);
            }
        }
        finally
        {
            _isSending = false;
            StopSendingIconAnimation();
            UpdateAuroraState();
            EnsureTopmostAboveTaskbar();
        }
    }

    private async Task TriggerVoiceDictationAsync()
    {
        if (_isSending) return;

        _isSending = true;
        StartSendingIconAnimation();
        try
        {
            var result = await _geminiService.TriggerVoiceDictationAsync(_settings, _taskbarTracker.CurrentSnapshot);
            if (!result.Success && !string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                _trayService?.ShowBalloonTip("GeminiTaskbar", result.ErrorMessage);
            }
        }
        finally
        {
            _isSending = false;
            StopSendingIconAnimation();
            EnsureTopmostAboveTaskbar();
        }
    }

    private void StartSendingIconAnimation()
    {
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
        };
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    private void StopSendingIconAnimation()
    {
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        IconRotateTransform.Angle = 0;
    }

    private void SetStartWithWindows(bool enabled)
    {
        _settings.StartWithWindows = enabled;
        _startupService.SetEnabled(enabled);
        _settingsService.Save(_settings);

        MenuStartWithWindows.IsChecked = enabled;
        _trayService?.UpdateStartWithWindowsState(enabled);
    }

    private void OpenSettingsDialog()
    {
        var dialog = new SettingsWindow(_settings);
        if (dialog.ShowDialog() == true)
        {
            var updated = dialog.ResultSettings;
            _settingsService.Save(updated);
            _startupService.SetEnabled(updated.StartWithWindows);
            ApplySettings(updated);
        }

        EnsureTopmostAboveTaskbar();
    }

    private void ShutdownApplication()
    {
        _isShuttingDown = true;
        _quickAnswerWindow?.Close();
        _previewBubbleWindow?.Close();
        _multilineWindow?.Close();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isShuttingDown = true;
        _zOrderWatchdog?.Stop();
        _environmentTimer?.Stop();
        _expandAnimTimer?.Stop();
        _draftAutoClearTimer?.Stop();
        _taskbarTracker.Dispose();
        _perfMonitor.Dispose();
        _trayService?.Dispose();
    }

    // Animation #3: Magnetic 4-Color Logo Hover tracking mouse across pill
    private void RootPillGrid_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_settings.EnableMagneticLogo || _animationsSuspended || _isSending) return;

        Point pos = e.GetPosition(IconHost);
        double dx = pos.X - (IconHost.ActualWidth / 2.0);
        double dy = pos.Y - (IconHost.ActualHeight / 2.0);
        double dist = Math.Sqrt(dx * dx + dy * dy);

        const double maxRadius = 110.0;
        if (dist < maxRadius)
        {
            double strength = (1.0 - dist / maxRadius);
            double pullX = Math.Clamp(dx * 0.045 * strength, -2.4, 2.4);
            double pullY = Math.Clamp(dy * 0.09 * strength, -2.0, 2.0);

            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(120);
            IconTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(pullX, dur) { EasingFunction = ease });
            IconTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(pullY, dur) { EasingFunction = ease });
        }
    }

    private void PillBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        UpdatePillVisualState();
    }

    private void PillBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        UpdatePillVisualState();

        // Smoothly spring magnetic logo back to center
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var dur = TimeSpan.FromMilliseconds(240);
        IconTranslateTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        IconTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
    }

    private void IconHost_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_settings.EnableMagneticLogo || _animationsSuspended || _isSending) return;

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        var dur = TimeSpan.FromMilliseconds(220);
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.16, dur) { EasingFunction = ease });
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.16, dur) { EasingFunction = ease });
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(45, dur) { EasingFunction = ease });
    }

    private void IconHost_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isSending) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        IconScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        IconRotateTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
    }

    private void PillBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == IconHost || e.OriginalSource == GeminiLogoImage)
        {
            return;
        }

        Activate();
        PromptTextBox.Focus();
        Keyboard.Focus(PromptTextBox);
    }

    private void IconHost_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var next = e.Delta < 0
            ? AiProviderMetadata.Next(_activeProvider)
            : AiProviderMetadata.Previous(_activeProvider);
        SwitchProvider(next, animateLogo: true);
    }

    private void IconHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var text = PromptTextBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            // Click logo while empty -> smoothly switch active provider (Gemini -> Claude -> ChatGPT)
            SwitchProvider(AiProviderMetadata.Next(_activeProvider), animateLogo: true);
        }
        else
        {
            DispatchSubmit(text, altPressed: false, ctrlPressed: (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control);
        }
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

    private void OnDraftAutoClearTick(object? sender, EventArgs e)
    {
        _draftAutoClearTimer?.Stop();
        if (_isShuttingDown || _isFocused || string.IsNullOrEmpty(PromptTextBox.Text))
        {
            return;
        }

        _previewBubbleWindow?.HidePreview();
        _typingOverlay?.ClearWithSparkleDissolve();
        UpdatePillVisualState();
        UpdateInputUiState();
    }

    private void PromptTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = true;
        _draftAutoClearTimer?.Stop();
        UpdatePillVisualState();
        UpdateInputUiState();
    }

    private void PromptTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = false;
        if (!string.IsNullOrEmpty(PromptTextBox.Text))
        {
            _draftAutoClearTimer?.Stop();
            _draftAutoClearTimer?.Start();
        }
        else
        {
            _draftAutoClearTimer?.Stop();
        }

        UpdatePillVisualState();
        UpdateInputUiState();
    }

    private void PromptTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFocused || string.IsNullOrEmpty(PromptTextBox.Text))
        {
            _draftAutoClearTimer?.Stop();
        }

        UpdateInputUiState();
        // Re-check line count after WPF finishes wrapping layout
        Dispatcher.BeginInvoke(DispatcherPriority.Render, UpdateAutoExpandTarget);
    }

    private void PromptTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Enter)
        {
            bool shiftDown = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            bool altDown = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
            bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

            // Feature #18: Experimental Shift+Enter multiline mini-editor
            if (shiftDown && _settings.EnableExperimentalMultiline)
            {
                e.Handled = true;
                _previewBubbleWindow?.HidePreview();
                _multilineWindow?.OpenWithDraft(PromptTextBox.Text, _lastBaseSnapshot, _settings.OverlayGapPx);
                return;
            }

            e.Handled = true;
            DispatchSubmit(PromptTextBox.Text, altDown, ctrlDown);
        }
        else if (key == Key.Escape)
        {
            e.Handled = true;
            _previewBubbleWindow?.HidePreview();
            if (!string.IsNullOrEmpty(PromptTextBox.Text))
            {
                _typingOverlay?.ClearWithSparkleDissolve();
            }
            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdateInputUiState();
        }
    }

    private void DispatchSubmit(string text, bool altPressed, bool ctrlPressed)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);
            return;
        }

        // Hybrid routing:
        // PreferAgyQuickAnswer == true  -> Enter = agy popup, Alt+Enter = Gemini Alt+G app
        // PreferAgyQuickAnswer == false -> Enter = Gemini Alt+G app, Alt+Enter = agy popup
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

    private void MenuOpenMiniOverlay_Click(object sender, RoutedEventArgs e) =>
        _ = TriggerGeminiAppAsync(string.Empty, startNewChat: false);

    private void MenuPreferAgy_Click(object sender, RoutedEventArgs e)
    {
        _settings.PreferAgyQuickAnswer = MenuPreferAgy.IsChecked;
        _settingsService.Save(_settings);
    }

    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) =>
        OpenSettingsDialog();

    private void MenuStartWithWindows_Click(object sender, RoutedEventArgs e) =>
        SetStartWithWindows(MenuStartWithWindows.IsChecked);

    private void MenuRefreshPosition_Click(object sender, RoutedEventArgs e) =>
        _taskbarTracker.ResetCacheAndRefresh();

    private void MenuExit_Click(object sender, RoutedEventArgs e) =>
        ShutdownApplication();

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
