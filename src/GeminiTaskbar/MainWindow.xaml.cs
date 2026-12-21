using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GeminiTaskbar.Controls;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace GeminiTaskbar;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly TaskbarTrackerService _taskbarTracker;
    private readonly GeminiAutomationService _geminiService;

    private AppSettings _settings;
    private AnimatedInputOverlay? _typingOverlay;
    private TrayIconService? _trayService;

    private IntPtr _hwnd;
    private uint _taskbarCreatedMsg;
    private bool _isDarkTheme = true;
    private bool _isHovered;
    private bool _isFocused;
    private bool _isSending;
    private bool _isShuttingDown;

    // Theme palettes matching Windows 11 Search Box
    private static readonly SolidColorBrush DarkPillBg = CreateFrozenBrush(0x33, 0x33, 0x33);
    private static readonly SolidColorBrush DarkPillHoverBg = CreateFrozenBrush(0x3D, 0x3D, 0x3D);
    private static readonly SolidColorBrush DarkPillFocusBg = CreateFrozenBrush(0x2B, 0x2B, 0x2B);
    private static readonly SolidColorBrush DarkPillBorder = CreateFrozenBrush(0x48, 0x48, 0x48);
    private static readonly SolidColorBrush DarkPillHoverBorder = CreateFrozenBrush(0x5A, 0x5A, 0x5A);
    private static readonly SolidColorBrush DarkTextFg = CreateFrozenBrush(0xF3, 0xF3, 0xF3);
    private static readonly SolidColorBrush DarkPlaceholderFg = CreateFrozenBrush(0xB8, 0xB8, 0xB8);

    private static readonly SolidColorBrush LightPillBg = CreateFrozenBrush(0xF6, 0xF6, 0xF6);
    private static readonly SolidColorBrush LightPillHoverBg = CreateFrozenBrush(0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightPillFocusBg = CreateFrozenBrush(0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush LightPillBorder = CreateFrozenBrush(0xD2, 0xD2, 0xD2);
    private static readonly SolidColorBrush LightPillHoverBorder = CreateFrozenBrush(0xBC, 0xBC, 0xBC);
    private static readonly SolidColorBrush LightTextFg = CreateFrozenBrush(0x1A, 0x1A, 0x1A);
    private static readonly SolidColorBrush LightPlaceholderFg = CreateFrozenBrush(0x60, 0x60, 0x60);

    private static readonly SolidColorBrush FocusAccentBorder = CreateFrozenBrush(0x7A, 0xA2, 0xF7);
    private static readonly SolidColorBrush AccentCaretBrush = CreateFrozenBrush(0x8A, 0xB4, 0xF8);
    private static readonly SolidColorBrush TypingSparkBrush = CreateFrozenBrush(0x6C, 0x9C, 0xFF);

    public MainWindow(
        SettingsService settingsService,
        StartupService startupService,
        TaskbarTrackerService taskbarTracker,
        GeminiAutomationService geminiService,
        AppSettings settings)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _startupService = startupService;
        _taskbarTracker = taskbarTracker;
        _geminiService = geminiService;
        _settings = settings;

        SizeChanged += (_, _) => UpdatePillCornerRadius();
        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // Hide from Alt+Tab and Win+Tab switcher
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _typingOverlay = new AnimatedInputOverlay(PromptTextBox, TypingFxCanvas, DarkPillFocusBg, TypingSparkBrush);

        ApplySettings(_settings);
        ApplySystemTheme();
        InitializeTrayIcon();

        _taskbarTracker.LayoutChanged += OnTaskbarLayoutChanged;
        _taskbarTracker.TaskbarActivated += OnTaskbarActivated;
        _taskbarTracker.Start(_hwnd);

        // Re-sync shortly after startup in case Explorer just created SearchButton
        _ = Task.Delay(750).ContinueWith(_ =>
        {
            if (!_isShuttingDown)
            {
                Dispatcher.BeginInvoke(() => _taskbarTracker.ResetCacheAndRefresh());
            }
        });
    }

    private void InitializeTrayIcon()
    {
        _trayService = new TrayIconService(_settings.StartWithWindows);
        _trayService.OpenMiniOverlayRequested += () => Dispatcher.BeginInvoke(() => _ = TriggerGeminiAsync(string.Empty, startNewChat: false));
        _trayService.OpenSettingsRequested += () => Dispatcher.BeginInvoke(OpenSettingsDialog);
        _trayService.RefreshPositionRequested += () => Dispatcher.BeginInvoke(() => _taskbarTracker.ResetCacheAndRefresh());
        _trayService.StartWithWindowsToggled += enabled => Dispatcher.BeginInvoke(() => SetStartWithWindows(enabled));
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(ShutdownApplication);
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
            _taskbarTracker.ResetCacheAndRefresh();
        }
        else if (msg == NativeMethods.WM_SETTINGCHANGE)
        {
            Dispatcher.BeginInvoke(ApplySystemTheme);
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

        if (!snapshot.ShouldBeVisible)
        {
            if (Visibility == Visibility.Visible)
            {
                Hide();
            }
            return;
        }

        // Expand by 1px vertically when Windows reports 31px to cover the native pill border seamlessly
        int coverHeight = snapshot.UsingNativeSearchSlot && snapshot.BarRect.Height == 31
            ? 32
            : snapshot.BarRect.Height;
        var coverRect = new PixelRect(
            snapshot.BarRect.Left,
            snapshot.BarRect.Top,
            snapshot.BarRect.Right,
            snapshot.BarRect.Top + coverHeight);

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

        UpdatePillCornerRadius();
    }

    private void OnTaskbarActivated()
    {
        if (_isShuttingDown || Visibility != Visibility.Visible) return;

        EnsureTopmostAboveTaskbar();

        // Re-assert shortly after Windows completes taskbar click Z-order transition
        _ = Task.Delay(55).ContinueWith(_ =>
        {
            if (!_isShuttingDown)
            {
                Dispatcher.BeginInvoke(EnsureTopmostAboveTaskbar);
            }
        });
    }

    private void EnsureTopmostAboveTaskbar()
    {
        if (_hwnd == IntPtr.Zero || Visibility != Visibility.Visible) return;

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private void ApplySettings(AppSettings settings)
    {
        _settings = settings.Clone();
        _settings.Normalize();

        PlaceholderControl.Configure(
            _settings.Placeholders,
            _settings.DisplayDurationMs,
            _settings.CharDropDelayMs,
            _settings.CharTypeDelayMs);

        _typingOverlay?.SetEnabled(_settings.EnableTypingAnimations);

        MenuStartWithWindows.IsChecked = _settings.StartWithWindows;
        _trayService?.UpdateStartWithWindowsState(_settings.StartWithWindows);
    }

    private void ApplySystemTheme()
    {
        _isDarkTheme = ReadSystemUsesDarkTheme();
        PromptTextBox.Foreground = _isDarkTheme ? DarkTextFg : LightTextFg;
        PlaceholderControl.ApplyTheme(_isDarkTheme ? DarkPlaceholderFg : LightPlaceholderFg, AccentCaretBrush);
        UpdatePillVisualState();
    }

    private void UpdatePillVisualState()
    {
        Brush bg;
        Brush border;

        if (_isDarkTheme)
        {
            bg = _isFocused ? DarkPillFocusBg : (_isHovered ? DarkPillHoverBg : DarkPillBg);
            border = _isFocused ? FocusAccentBorder : (_isHovered ? DarkPillHoverBorder : DarkPillBorder);
        }
        else
        {
            bg = _isFocused ? LightPillFocusBg : (_isHovered ? LightPillHoverBg : LightPillBg);
            border = _isFocused ? FocusAccentBorder : (_isHovered ? LightPillHoverBorder : LightPillBorder);
        }

        PillBorder.Background = bg;
        PillBorder.BorderBrush = border;
        _typingOverlay?.UpdateThemeBrushes(bg, TypingSparkBrush);
    }

    private void UpdatePillCornerRadius()
    {
        double radius = Math.Max(8, PillBorder.ActualHeight / 2.0);
        if (radius <= 0) radius = 16;
        PillBorder.CornerRadius = new CornerRadius(radius);
    }

    private void UpdatePlaceholderAndSendButton()
    {
        bool hasText = !string.IsNullOrEmpty(PromptTextBox.Text);
        bool pausePlaceholder = hasText || _isFocused;
        PlaceholderControl.SetPaused(pausePlaceholder);
        SendButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task TriggerGeminiAsync(string prompt, bool startNewChat)
    {
        if (_isSending) return;

        _isSending = true;
        StartSendingIconAnimation();

        try
        {
            var trimmed = prompt.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                _typingOverlay?.ClearWithDropAnimation();
            }

            // Release keyboard focus from taskbar pill before focusing Gemini overlay
            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdatePlaceholderAndSendButton();

            var snapshot = _taskbarTracker.CurrentSnapshot;
            var result = await _geminiService.SendPromptAsync(trimmed, startNewChat, _settings, snapshot);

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
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isShuttingDown = true;
        _taskbarTracker.Dispose();
        _trayService?.Dispose();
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
    }

    private void PillBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == IconHost || e.OriginalSource == GeminiSparklePath)
        {
            return;
        }

        Activate();
        PromptTextBox.Focus();
        Keyboard.Focus(PromptTextBox);
    }

    private void IconHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var text = PromptTextBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            _ = TriggerGeminiAsync(string.Empty, startNewChat: false);
        }
        else
        {
            bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool startNewChat = ctrlDown ? !_settings.DefaultNewChat : _settings.DefaultNewChat;
            _ = TriggerGeminiAsync(text, startNewChat);
        }
    }

    private void PromptTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = true;
        UpdatePillVisualState();
        UpdatePlaceholderAndSendButton();
    }

    private void PromptTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _isFocused = false;
        UpdatePillVisualState();
        UpdatePlaceholderAndSendButton();
    }

    private void PromptTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        UpdatePlaceholderAndSendButton();
    }

    private void PromptTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool startNewChat = ctrlDown ? !_settings.DefaultNewChat : _settings.DefaultNewChat;
            _ = TriggerGeminiAsync(PromptTextBox.Text, startNewChat);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(PromptTextBox.Text))
            {
                _typingOverlay?.ClearWithDropAnimation();
            }
            Keyboard.ClearFocus();
            _isFocused = false;
            UpdatePillVisualState();
            UpdatePlaceholderAndSendButton();
        }
    }

    private void SendButton_MouseEnter(object sender, MouseEventArgs e)
    {
        SendButton.Background = _isDarkTheme ? DarkPillHoverBorder : LightPillBorder;
    }

    private void SendButton_MouseLeave(object sender, MouseEventArgs e)
    {
        SendButton.Background = Brushes.Transparent;
    }

    private void SendButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool startNewChat = ctrlDown ? !_settings.DefaultNewChat : _settings.DefaultNewChat;
        _ = TriggerGeminiAsync(PromptTextBox.Text, startNewChat);
    }

    private void MenuOpenMiniOverlay_Click(object sender, RoutedEventArgs e) =>
        _ = TriggerGeminiAsync(string.Empty, startNewChat: false);

    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) =>
        OpenSettingsDialog();

    private void MenuStartWithWindows_Click(object sender, RoutedEventArgs e) =>
        SetStartWithWindows(MenuStartWithWindows.IsChecked);

    private void MenuRefreshPosition_Click(object sender, RoutedEventArgs e) =>
        _taskbarTracker.ResetCacheAndRefresh();

    private void MenuExit_Click(object sender, RoutedEventArgs e) =>
        ShutdownApplication();

    private static bool ReadSystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int lightValue)
            {
                return lightValue == 0;
            }
        }
        catch
        {
            // Default to dark theme
        }

        return true;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
