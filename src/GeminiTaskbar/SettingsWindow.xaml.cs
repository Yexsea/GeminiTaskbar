using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;

namespace GeminiTaskbar;

public partial class SettingsWindow : System.Windows.Window
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    private static readonly string[] CommonAgyModels =
    [
        "gemini-4-hydrogen-low",
        "gemini-helium-low",
        "gemini-4-hydrogen-medium",
        "gemini-helium-medium"
    ];

    private static readonly ProviderOption[] AvailableProviders =
    [
        new("Gemini", "Gemini (agy)"),
        new("Claude", "Claude (claude)"),
        new("ChatGpt", "ChatGPT (codex)")
    ];

    private static readonly ProviderOption[] AvailableProvidersWithYakishAi =
    [
        new("Gemini", "Gemini (agy)"),
        new("Claude", "Claude (claude)"),
        new("ChatGpt", "ChatGPT (codex)"),
        new("YakishAi", "YakishAI (Yerel Komut)")
    ];

    private static readonly string[] CommonClaudeModels =
    [
        "haiku",
        "sonnet",
        "opus"
    ];

    private static readonly string[] CommonChatGptModels =
    [
        "gpt-5.1-codex-mini",
        "gpt-5.4-mini",
        "gpt-5.3-codex",
        "o4-mini"
    ];

    private static readonly SolidColorBrush DarkStatusReadyBrush = CreateFrozenBrush(0x7E, 0xE7, 0x87);
    private static readonly SolidColorBrush DarkStatusMissingBrush = CreateFrozenBrush(0xF0, 0xB8, 0x62);
    private static readonly SolidColorBrush DarkStatusCheckingBrush = CreateFrozenBrush(0xA6, 0xAB, 0xB8);

    private static readonly SolidColorBrush LightStatusReadyBrush = CreateFrozenBrush(0x13, 0x73, 0x33);
    private static readonly SolidColorBrush LightStatusMissingBrush = CreateFrozenBrush(0xB4, 0x53, 0x09);
    private static readonly SolidColorBrush LightStatusCheckingBrush = CreateFrozenBrush(0x5A, 0x65, 0x77);

    private SolidColorBrush _statusReadyBrush = DarkStatusReadyBrush;
    private SolidColorBrush _statusMissingBrush = DarkStatusMissingBrush;
    private SolidColorBrush _statusCheckingBrush = DarkStatusCheckingBrush;

    private bool? _agyStatus;
    private bool? _claudeStatus;
    private bool? _chatGptStatus;
    private bool _suppressThemePreview;
    private bool _isClosed;

    private int _statusRefreshVersion;

    public sealed record ThemeOption(string Key, string Label);

    public sealed record ProviderOption(string Key, string Label);

    public sealed record HotkeyOption(string Key, string Label);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public AppSettings ResultSettings { get; private set; }

    public SettingsWindow(AppSettings currentSettings)
    {
        InitializeComponent();

        ThemeComboBox.ItemsSource = ThemeService.AvailableThemes
            .Select(static item => new ThemeOption(item.Key, item.Label))
            .ToList();

        ActiveProviderComboBox.ItemsSource = AvailableProviders;
        GlobalHotkeyPresetComboBox.ItemsSource = GlobalHotkeyService.AvailablePresets
            .Select(static item => new HotkeyOption(item.Key, item.Label))
            .ToList();
        AgyModelComboBox.ItemsSource = CommonAgyModels;
        ClaudeModelComboBox.ItemsSource = CommonClaudeModels;
        ChatGptModelComboBox.ItemsSource = CommonChatGptModels;

        ResultSettings = currentSettings?.Clone() ?? new AppSettings();
        ResultSettings.Normalize();
        PopulateFields(ResultSettings);
        ApplyWindowTheme(ResultSettings.ThemeName);

        Loaded += (_, _) => _ = RefreshProviderCliStatusesAsync();
        Closed += (_, _) => _isClosed = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWindowTheme(ThemeComboBox.SelectedValue as string ?? ResultSettings.ThemeName);
    }

    private void ThemeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_suppressThemePreview)
        {
            return;
        }

        if (ThemeComboBox.SelectedValue is string selectedTheme)
        {
            ApplyWindowTheme(selectedTheme);
        }
    }

    private void ApplyWindowTheme(string? themeName)
    {
        var palette = ThemeService.Resolve(themeName ?? "GeminiGlass");
        bool isDark = palette.IsDark;
        string key = palette.Name.ToLowerInvariant();

        if (isDark)
        {
            if (key == "oledblack")
            {
                SetResourceBrush("SurfaceBrush", 0x0A, 0x0A, 0x0C);
                SetResourceBrush("CardBrush", 0x13, 0x13, 0x17);
                SetResourceBrush("CardBorderBrush", 0x26, 0x26, 0x2E);
                SetResourceBrush("InputBackgroundBrush", 0x06, 0x06, 0x08);
                SetResourceBrush("InputBorderBrush", 0x2E, 0x2E, 0x38);
                SetResourceBrush("InputHoverBorderBrush", 0x46, 0x46, 0x55);
                SetResourceBrush("PopupBackgroundBrush", 0x11, 0x11, 0x15);
                SetResourceBrush("PopupBorderBrush", 0x30, 0x30, 0x3B);
                SetResourceBrush("SecondaryButtonBrush", 0x1C, 0x1C, 0x22);
                SetResourceBrush("SecondaryButtonHoverBrush", 0x27, 0x27, 0x30);
                SetResourceBrush("SecondaryButtonPressedBrush", 0x15, 0x15, 0x1A);
                SetResourceBrush("SecondaryButtonBorderBrush", 0x32, 0x32, 0x3E);
                SetResourceBrush("DividerBrush", 0x22, 0x22, 0x2A);
                SetResourceBrush("ArrowHoverBrush", 0x1D, 0x1D, 0x24);
                SetResourceBrush("ArrowPressedBrush", 0x26, 0x26, 0x30);
                SetResourceBrush("ItemHoverBrush", 0x24, 0x24, 0x2E);
                SetResourceBrush("CheckBorderBrush", 0x48, 0x48, 0x58);
                SetResourceBrush("CheckHoverBorderBrush", 0x70, 0x70, 0x85);
                SetResourceBrush("ScrollThumbBrush", 0x38, 0x38, 0x44);
                SetResourceBrush("ScrollThumbHoverBrush", 0x52, 0x52, 0x62);
                SetResourceBrush("KbdBackgroundBrush", 0x08, 0x08, 0x0A);
                SetResourceBrush("KbdBorderBrush", 0x2C, 0x2C, 0x36);
            }
            else if (key == "neonpurple")
            {
                SetResourceBrush("SurfaceBrush", 0x17, 0x11, 0x26);
                SetResourceBrush("CardBrush", 0x22, 0x18, 0x36);
                SetResourceBrush("CardBorderBrush", 0x43, 0x2E, 0x6B);
                SetResourceBrush("InputBackgroundBrush", 0x13, 0x0E, 0x20);
                SetResourceBrush("InputBorderBrush", 0x4E, 0x36, 0x7A);
                SetResourceBrush("InputHoverBorderBrush", 0x74, 0x50, 0xB2);
                SetResourceBrush("PopupBackgroundBrush", 0x1D, 0x15, 0x30);
                SetResourceBrush("PopupBorderBrush", 0x5C, 0x3C, 0x94);
                SetResourceBrush("SecondaryButtonBrush", 0x2E, 0x21, 0x47);
                SetResourceBrush("SecondaryButtonHoverBrush", 0x3B, 0x2B, 0x5A);
                SetResourceBrush("SecondaryButtonPressedBrush", 0x25, 0x1A, 0x3A);
                SetResourceBrush("SecondaryButtonBorderBrush", 0x52, 0x38, 0x82);
                SetResourceBrush("DividerBrush", 0x38, 0x27, 0x58);
                SetResourceBrush("ArrowHoverBrush", 0x2B, 0x1E, 0x42);
                SetResourceBrush("ArrowPressedBrush", 0x35, 0x26, 0x52);
                SetResourceBrush("ItemHoverBrush", 0x34, 0x25, 0x50);
                SetResourceBrush("CheckBorderBrush", 0x66, 0x48, 0x99);
                SetResourceBrush("CheckHoverBorderBrush", 0x92, 0x69, 0xD6);
                SetResourceBrush("ScrollThumbBrush", 0x4F, 0x38, 0x78);
                SetResourceBrush("ScrollThumbHoverBrush", 0x6B, 0x4B, 0xA2);
                SetResourceBrush("KbdBackgroundBrush", 0x13, 0x0E, 0x20);
                SetResourceBrush("KbdBorderBrush", 0x50, 0x38, 0x7C);
            }
            else
            {
                SetResourceBrush("SurfaceBrush", 0x1C, 0x1D, 0x22);
                SetResourceBrush("CardBrush", 0x26, 0x28, 0x30);
                SetResourceBrush("CardBorderBrush", 0x38, 0x3B, 0x47);
                SetResourceBrush("InputBackgroundBrush", 0x1A, 0x1B, 0x20);
                SetResourceBrush("InputBorderBrush", 0x40, 0x44, 0x52);
                SetResourceBrush("InputHoverBorderBrush", 0x58, 0x5D, 0x70);
                SetResourceBrush("PopupBackgroundBrush", 0x23, 0x25, 0x2D);
                SetResourceBrush("PopupBorderBrush", 0x43, 0x47, 0x56);
                SetResourceBrush("SecondaryButtonBrush", 0x31, 0x34, 0x3E);
                SetResourceBrush("SecondaryButtonHoverBrush", 0x3D, 0x41, 0x4E);
                SetResourceBrush("SecondaryButtonPressedBrush", 0x2A, 0x2C, 0x35);
                SetResourceBrush("SecondaryButtonBorderBrush", 0x45, 0x49, 0x57);
                SetResourceBrush("DividerBrush", 0x34, 0x37, 0x42);
                SetResourceBrush("ArrowHoverBrush", 0x2C, 0x2F, 0x3A);
                SetResourceBrush("ArrowPressedBrush", 0x32, 0x36, 0x44);
                SetResourceBrush("ItemHoverBrush", 0x34, 0x38, 0x45);
                SetResourceBrush("CheckBorderBrush", 0x5A, 0x5F, 0x70);
                SetResourceBrush("CheckHoverBorderBrush", 0x83, 0x89, 0x9D);
                SetResourceBrush("ScrollThumbBrush", 0x4D, 0x51, 0x61);
                SetResourceBrush("ScrollThumbHoverBrush", 0x66, 0x6B, 0x7F);
                SetResourceBrush("KbdBackgroundBrush", 0x1A, 0x1B, 0x20);
                SetResourceBrush("KbdBorderBrush", 0x40, 0x44, 0x52);
            }

            SetResourceBrush("PrimaryTextBrush", 0xF3, 0xF4, 0xF8);
            SetResourceBrush("MutedTextBrush", key == "neonpurple" ? (byte)0xC2 : (byte)0xA6, key == "neonpurple" ? (byte)0xB2 : (byte)0xAB, key == "neonpurple" ? (byte)0xE5 : (byte)0xB8);
            SetResourceBrush("ErrorTextBrush", 0xFF, 0x7B, 0x7B);
            SetResourceBrush("ItemSelectedTextBrush", 0xFF, 0xFF, 0xFF);

            if (key == "neonpurple")
            {
                SetAccentBrushes(System.Windows.Media.Color.FromRgb(0x93, 0x33, 0xEA), isDark: true);
            }
            else if (key == "systemaccent")
            {
                SetAccentBrushes(ThemeService.ReadWindowsAccentColor(), isDark: true);
            }
            else
            {
                SetAccentBrushes(System.Windows.Media.Color.FromRgb(0x4E, 0x7C, 0xF7), isDark: true);
            }

            _statusReadyBrush = DarkStatusReadyBrush;
            _statusMissingBrush = DarkStatusMissingBrush;
            _statusCheckingBrush = DarkStatusCheckingBrush;
        }
        else
        {
            SetResourceBrush("SurfaceBrush", 0xF3, 0xF6, 0xFA);
            SetResourceBrush("CardBrush", 0xFF, 0xFF, 0xFF);
            SetResourceBrush("CardBorderBrush", 0xD8, 0xE0, 0xEA);
            SetResourceBrush("InputBackgroundBrush", 0xF8, 0xFA, 0xFC);
            SetResourceBrush("InputBorderBrush", 0xCB, 0xD5, 0xE1);
            SetResourceBrush("InputHoverBorderBrush", 0x94, 0xA3, 0xB8);
            SetResourceBrush("PopupBackgroundBrush", 0xFF, 0xFF, 0xFF);
            SetResourceBrush("PopupBorderBrush", 0xCB, 0xD5, 0xE1);
            SetResourceBrush("SecondaryButtonBrush", 0xEC, 0xF0, 0xF5);
            SetResourceBrush("SecondaryButtonHoverBrush", 0xDF, 0xE6, 0xEE);
            SetResourceBrush("SecondaryButtonPressedBrush", 0xD1, 0xDA, 0xE5);
            SetResourceBrush("SecondaryButtonBorderBrush", 0xC6, 0xD0, 0xDD);
            SetResourceBrush("DividerBrush", 0xE2, 0xE8, 0xF0);
            SetResourceBrush("ArrowHoverBrush", 0xE8, 0xEE, 0xF5);
            SetResourceBrush("ArrowPressedBrush", 0xDC, 0xE4, 0xEE);
            SetResourceBrush("ItemHoverBrush", 0xEE, 0xF2, 0xF7);
            SetResourceBrush("CheckBorderBrush", 0x94, 0xA3, 0xB8);
            SetResourceBrush("CheckHoverBorderBrush", 0x64, 0x74, 0x8B);
            SetResourceBrush("ScrollThumbBrush", 0xC2, 0xCC, 0xD8);
            SetResourceBrush("ScrollThumbHoverBrush", 0x98, 0xA6, 0xB8);
            SetResourceBrush("KbdBackgroundBrush", 0xF1, 0xF5, 0xF9);
            SetResourceBrush("KbdBorderBrush", 0xCB, 0xD5, 0xE1);
            SetResourceBrush("PrimaryTextBrush", 0x14, 0x19, 0x23);
            SetResourceBrush("MutedTextBrush", 0x4A, 0x55, 0x68);
            SetResourceBrush("ErrorTextBrush", 0xB9, 0x1C, 0x1C);
            SetResourceBrush("ItemSelectedTextBrush", 0x0F, 0x17, 0x2A);

            var lightAccent = key == "systemaccent"
                ? ThemeService.ReadWindowsAccentColor()
                : System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB);
            SetAccentBrushes(lightAccent, isDark: false);

            _statusReadyBrush = LightStatusReadyBrush;
            _statusMissingBrush = LightStatusMissingBrush;
            _statusCheckingBrush = LightStatusCheckingBrush;
        }

        SetStatusBadge(AgyStatusText, _agyStatus);
        SetStatusBadge(ClaudeStatusText, _claudeStatus);
        SetStatusBadge(ChatGptStatusText, _chatGptStatus);
        TryApplyTitleBarTheme(isDark);
    }

    private void SetAccentBrushes(System.Windows.Media.Color accent, bool isDark)
    {
        var hover = System.Windows.Media.Color.FromRgb(
            MixChannel(accent.R, isDark ? (byte)0xFF : (byte)0x00, isDark ? 0.18 : 0.10),
            MixChannel(accent.G, isDark ? (byte)0xFF : (byte)0x00, isDark ? 0.18 : 0.10),
            MixChannel(accent.B, isDark ? (byte)0xFF : (byte)0x00, isDark ? 0.18 : 0.10));
        var pressed = System.Windows.Media.Color.FromRgb(
            MixChannel(accent.R, 0x00, 0.18),
            MixChannel(accent.G, 0x00, 0.18),
            MixChannel(accent.B, 0x00, 0.18));
        var soft = System.Windows.Media.Color.FromArgb(isDark ? (byte)0x38 : (byte)0x26, accent.R, accent.G, accent.B);
        var selectedHover = System.Windows.Media.Color.FromArgb(isDark ? (byte)0x55 : (byte)0x3B, accent.R, accent.G, accent.B);

        SetResourceBrush("AccentBrush", accent);
        SetResourceBrush("AccentHoverBrush", hover);
        SetResourceBrush("AccentPressedBrush", pressed);
        SetResourceBrush("AccentSoftBrush", soft);
        SetResourceBrush("ItemSelectedHoverBrush", selectedHover);
    }

    private void SetResourceBrush(string key, byte r, byte g, byte b) =>
        SetResourceBrush(key, System.Windows.Media.Color.FromRgb(r, g, b));

    private void SetResourceBrush(string key, System.Windows.Media.Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private static byte MixChannel(byte baseChannel, byte targetChannel, double ratio)
    {
        double value = baseChannel + ((targetChannel - baseChannel) * ratio);
        return (byte)Math.Clamp(Math.Round(value), 0, 255);
    }

    private void TryApplyTitleBarTheme(bool isDark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int useDark = isDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // Title bar theming is optional on older Windows builds.
        }
    }

    private void PopulateFields(AppSettings settings)
    {
        _suppressThemePreview = true;
        try
        {
            ThemeComboBox.SelectedValue = settings.ThemeName;
            if (ThemeComboBox.SelectedValue is null && ThemeComboBox.Items.Count > 0)
            {
                ThemeComboBox.SelectedIndex = 0;
            }
        }
        finally
        {
            _suppressThemePreview = false;
        }

        EnableAutoExpandCheckBox.IsChecked = settings.EnableAutoExpand;
        MaxExpandedWidthTextBox.Text = settings.MaxExpandedWidthPx.ToString(CultureInfo.InvariantCulture);
        EnableDynamicPlaceholdersCheckBox.IsChecked = settings.EnableDynamicPlaceholders;
        EnableVoiceButtonCheckBox.IsChecked = settings.EnableVoiceButton;
        EnableQuickPreviewBubbleCheckBox.IsChecked = settings.EnableQuickPreviewBubble;
        EnableExperimentalMultilineCheckBox.IsChecked = settings.EnableExperimentalMultiline;
        EnableExperimentalYakishAiCheckBox.IsChecked = settings.EnableExperimentalYakishAi;
        YakishAiAutoSendWhatsAppCheckBox.IsChecked = settings.YakishAiAutoSendWhatsApp;
        YakishAiAutoSendWhatsAppCheckBox.IsEnabled = settings.EnableExperimentalYakishAi;
        RefreshAvailableProvidersCombo(settings.EnableExperimentalYakishAi, settings.ActiveProvider);

        var lines = settings.Placeholders ?? [];
        PlaceholdersTextBox.Text = string.Join(Environment.NewLine, lines);
        DisplayDurationTextBox.Text = settings.DisplayDurationMs.ToString(CultureInfo.InvariantCulture);
        CharDropDelayTextBox.Text = settings.CharDropDelayMs.ToString(CultureInfo.InvariantCulture);
        CharTypeDelayTextBox.Text = settings.CharTypeDelayMs.ToString(CultureInfo.InvariantCulture);
        EnableTypingAnimationsCheckBox.IsChecked = settings.EnableTypingAnimations;
        EnableAuroraBorderCheckBox.IsChecked = settings.EnableAuroraBorder;
        EnableMagneticLogoCheckBox.IsChecked = settings.EnableMagneticLogo;
        EnableSmoothCaretCheckBox.IsChecked = settings.EnableSmoothCaret;
        EnableSparkleDissolveCheckBox.IsChecked = settings.EnableSparkleDissolve;

        PreferAgyQuickAnswerCheckBox.IsChecked = settings.PreferAgyQuickAnswer;
        ActiveProviderComboBox.SelectedValue = settings.ActiveProvider;
        if (ActiveProviderComboBox.SelectedValue is null && ActiveProviderComboBox.Items.Count > 0)
        {
            ActiveProviderComboBox.SelectedIndex = 0;
        }

        AgyModelComboBox.Text = settings.AgyModel ?? "gemini-4-hydrogen-low";
        AgyExePathTextBox.Text = settings.AgyExePath ?? "agy";
        ClaudeModelComboBox.Text = settings.ClaudeModel ?? "haiku";
        ClaudeExePathTextBox.Text = settings.ClaudeExePath ?? "claude";
        ChatGptModelComboBox.Text = settings.ChatGptModel ?? "gpt-5.1-codex-mini";
        ChatGptExePathTextBox.Text = settings.ChatGptExePath ?? "codex";
        DefaultNewChatCheckBox.IsChecked = settings.DefaultNewChat;
        AnchorOverlayAboveBarCheckBox.IsChecked = settings.AnchorOverlayAboveBar;
        OverlayGapTextBox.Text = settings.OverlayGapPx.ToString(CultureInfo.InvariantCulture);
        GeminiExePathTextBox.Text = settings.GeminiExePath ?? string.Empty;

        EnableGamePauseModeCheckBox.IsChecked = settings.EnableGamePauseMode;
        EnablePowerSaverOnBatteryCheckBox.IsChecked = settings.EnablePowerSaverOnBattery;
        EnableGlobalHotkeyCheckBox.IsChecked = settings.EnableGlobalHotkey;
        GlobalHotkeyPresetComboBox.SelectedValue = settings.GlobalHotkeyPreset;
        if (GlobalHotkeyPresetComboBox.SelectedValue is null && GlobalHotkeyPresetComboBox.Items.Count > 0)
        {
            GlobalHotkeyPresetComboBox.SelectedIndex = 0;
        }

        UpdateHotkeyShortcutBadge(settings.GlobalHotkeyPreset);
        StartWithWindowsCheckBox.IsChecked = settings.StartWithWindows;

        ClearValidationError();
        if (IsLoaded)
        {
            _ = RefreshProviderCliStatusesAsync();
        }
    }

    private void GlobalHotkeyPresetComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (GlobalHotkeyPresetComboBox.SelectedValue is string key)
        {
            UpdateHotkeyShortcutBadge(key);
        }
    }

    private void UpdateHotkeyShortcutBadge(string? presetKey)
    {
        if (HotkeyShortcutBadgeText is null) return;
        HotkeyShortcutBadgeText.Text = GlobalHotkeyService.NormalizePreset(presetKey).Replace("+", " + ");
    }

    private async Task RefreshProviderCliStatusesAsync()
    {
        int version = ++_statusRefreshVersion;
        string agyPath = AgyExePathTextBox.Text.Trim();
        string claudePath = ClaudeExePathTextBox.Text.Trim();
        string chatGptPath = ChatGptExePathTextBox.Text.Trim();

        _agyStatus = null;
        _claudeStatus = null;
        _chatGptStatus = null;
        SetStatusBadge(AgyStatusText, null);
        SetStatusBadge(ClaudeStatusText, null);
        SetStatusBadge(ChatGptStatusText, null);

        var agyTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.Gemini, agyPath));
        var claudeTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.Claude, claudePath));
        var chatGptTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.ChatGpt, chatGptPath));

        bool[] results = await Task.WhenAll(agyTask, claudeTask, chatGptTask);
        if (version != _statusRefreshVersion || _isClosed)
        {
            return;
        }

        _agyStatus = results[0];
        _claudeStatus = results[1];
        _chatGptStatus = results[2];
        SetStatusBadge(AgyStatusText, _agyStatus);
        SetStatusBadge(ClaudeStatusText, _claudeStatus);
        SetStatusBadge(ChatGptStatusText, _chatGptStatus);
    }

    private void SetStatusBadge(System.Windows.Controls.TextBlock target, bool? available)
    {
        if (available is null)
        {
            target.Text = "...";
            target.Foreground = _statusCheckingBrush;
        }
        else if (available.Value)
        {
            target.Text = "✓ Hazır";
            target.Foreground = _statusReadyBrush;
        }
        else
        {
            target.Text = "Bulunamadı";
            target.Foreground = _statusMissingBrush;
        }
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void BrowseAgyExeButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryBrowseExecutable("agy CLI Uygulamasını Seç", AgyExePathTextBox.Text, out string selectedPath))
        {
            AgyExePathTextBox.Text = selectedPath;
            _ = RefreshProviderCliStatusesAsync();
        }
    }

    private void BrowseClaudeExeButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryBrowseExecutable("Claude CLI Uygulamasını Seç", ClaudeExePathTextBox.Text, out string selectedPath))
        {
            ClaudeExePathTextBox.Text = selectedPath;
            _ = RefreshProviderCliStatusesAsync();
        }
    }

    private void BrowseChatGptExeButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryBrowseExecutable("ChatGPT / Codex CLI Uygulamasını Seç", ChatGptExePathTextBox.Text, out string selectedPath))
        {
            ChatGptExePathTextBox.Text = selectedPath;
            _ = RefreshProviderCliStatusesAsync();
        }
    }

    private void CliExePathTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _ = RefreshProviderCliStatusesAsync();
    }

    private void BrowseExeButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryBrowseExecutable("Gemini Uygulamasını Seç", GeminiExePathTextBox.Text, out string selectedPath))
        {
            GeminiExePathTextBox.Text = selectedPath;
        }
    }

    private bool TryBrowseExecutable(string title, string currentPathRaw, out string selectedPath)
    {
        selectedPath = string.Empty;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = "Uygulamalar (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|Tüm Dosyalar (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        var currentPath = currentPathRaw.Trim();
        if (!string.IsNullOrEmpty(currentPath))
        {
            try
            {
                var directory = Directory.Exists(currentPath)
                    ? currentPath
                    : Path.GetDirectoryName(currentPath);

                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    dialog.InitialDirectory = directory;
                }
            }
            catch
            {
                // Ignore malformed paths when opening the file picker.
            }
        }

        if (dialog.ShowDialog(this) == true)
        {
            selectedPath = dialog.FileName;
            return true;
        }

        return false;
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        defaults.Normalize();
        PopulateFields(defaults);
        ApplyWindowTheme(defaults.ThemeName);
    }

    private void EnableExperimentalYakishAiCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        bool enabled = EnableExperimentalYakishAiCheckBox.IsChecked == true;
        YakishAiAutoSendWhatsAppCheckBox.IsEnabled = enabled;
        string? currentSelection = ActiveProviderComboBox.SelectedValue as string;
        RefreshAvailableProvidersCombo(enabled, currentSelection);
    }

    private void RefreshAvailableProvidersCombo(bool includeYakishAi, string? desiredProvider)
    {
        ActiveProviderComboBox.ItemsSource = includeYakishAi ? AvailableProvidersWithYakishAi : AvailableProviders;
        string target = desiredProvider ?? "Gemini";
        if (!includeYakishAi && string.Equals(target, "YakishAi", StringComparison.OrdinalIgnoreCase))
        {
            target = "Gemini";
        }

        ActiveProviderComboBox.SelectedValue = target;
        if (ActiveProviderComboBox.SelectedValue is null && ActiveProviderComboBox.Items.Count > 0)
        {
            ActiveProviderComboBox.SelectedIndex = 0;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ClearValidationError();

        int maxExpandedWidthPx = ResultSettings.MaxExpandedWidthPx;
        if (EnableAutoExpandCheckBox.IsChecked == true
            && !TryParseIntInRange(MaxExpandedWidthTextBox.Text, 240, 680, out maxExpandedWidthPx))
        {
            ShowValidationError("Maks. genişlik 240 ile 680 px arasında geçerli bir tam sayı olmalıdır.", MaxExpandedWidthTextBox);
            return;
        }

        if (!TryParseIntInRange(DisplayDurationTextBox.Text, 1000, 600000, out int displayDurationMs))
        {
            ShowValidationError("Bekleme süresi 1000 ile 600000 ms arasında geçerli bir tam sayı olmalıdır.", DisplayDurationTextBox);
            return;
        }

        if (!TryParseIntInRange(CharDropDelayTextBox.Text, 10, 150, out int charDropDelayMs))
        {
            ShowValidationError("Harf düşüş aralığı 10 ile 150 ms arasında geçerli bir tam sayı olmalıdır.", CharDropDelayTextBox);
            return;
        }

        if (!TryParseIntInRange(CharTypeDelayTextBox.Text, 15, 180, out int charTypeDelayMs))
        {
            ShowValidationError("Yazım hızı aralığı 15 ile 180 ms arasında geçerli bir tam sayı olmalıdır.", CharTypeDelayTextBox);
            return;
        }

        int overlayGapPx = ResultSettings.OverlayGapPx;
        if (AnchorOverlayAboveBarCheckBox.IsChecked == true
            && !TryParseIntInRange(OverlayGapTextBox.Text, 0, 64, out overlayGapPx))
        {
            ShowValidationError("Dikey boşluk 0 ile 64 px arasında geçerli bir tam sayı olmalıdır.", OverlayGapTextBox);
            return;
        }

        var placeholders = PlaceholdersTextBox.Text
            .Split(["\r\n", "\n", "\r"], StringSplitOptions.None)
            .Select(static line => line.Trim())
            .Where(static line => line.Length > 0)
            .ToList();

        var selectedTheme = ThemeComboBox.SelectedValue as string ?? "GeminiGlass";
        var selectedProvider = ActiveProviderComboBox.SelectedValue as string ?? "Gemini";
        var agyModel = AgyModelComboBox.Text?.Trim();
        var agyExePath = AgyExePathTextBox.Text.Trim();
        var claudeModel = ClaudeModelComboBox.Text?.Trim();
        var claudeExePath = ClaudeExePathTextBox.Text.Trim();
        var chatGptModel = ChatGptModelComboBox.Text?.Trim();
        var chatGptExePath = ChatGptExePathTextBox.Text.Trim();

        var updated = ResultSettings.Clone();
        updated.ThemeName = selectedTheme;
        updated.EnableAutoExpand = EnableAutoExpandCheckBox.IsChecked == true;
        updated.MaxExpandedWidthPx = maxExpandedWidthPx;
        updated.EnableDynamicPlaceholders = EnableDynamicPlaceholdersCheckBox.IsChecked == true;
        updated.EnableVoiceButton = EnableVoiceButtonCheckBox.IsChecked == true;
        updated.EnableQuickPreviewBubble = EnableQuickPreviewBubbleCheckBox.IsChecked == true;
        updated.EnableExperimentalMultiline = EnableExperimentalMultilineCheckBox.IsChecked == true;
        updated.EnableExperimentalYakishAi = EnableExperimentalYakishAiCheckBox.IsChecked == true;
        updated.YakishAiAutoSendWhatsApp = YakishAiAutoSendWhatsAppCheckBox.IsChecked == true;

        updated.Placeholders = placeholders;
        updated.DisplayDurationMs = displayDurationMs;
        updated.CharDropDelayMs = charDropDelayMs;
        updated.CharTypeDelayMs = charTypeDelayMs;
        updated.EnableTypingAnimations = EnableTypingAnimationsCheckBox.IsChecked == true;
        updated.EnableAuroraBorder = EnableAuroraBorderCheckBox.IsChecked == true;
        updated.EnableMagneticLogo = EnableMagneticLogoCheckBox.IsChecked == true;
        updated.EnableSmoothCaret = EnableSmoothCaretCheckBox.IsChecked == true;
        updated.EnableSparkleDissolve = EnableSparkleDissolveCheckBox.IsChecked == true;

        updated.PreferAgyQuickAnswer = PreferAgyQuickAnswerCheckBox.IsChecked == true;
        updated.ActiveProvider = selectedProvider;
        updated.AgyModel = string.IsNullOrWhiteSpace(agyModel) ? "gemini-4-hydrogen-low" : agyModel;
        updated.AgyExePath = string.IsNullOrWhiteSpace(agyExePath) ? "agy" : agyExePath;
        updated.ClaudeModel = string.IsNullOrWhiteSpace(claudeModel) ? "haiku" : claudeModel;
        updated.ClaudeExePath = string.IsNullOrWhiteSpace(claudeExePath) ? "claude" : claudeExePath;
        updated.ChatGptModel = string.IsNullOrWhiteSpace(chatGptModel) ? "gpt-5.1-codex-mini" : chatGptModel;
        updated.ChatGptExePath = string.IsNullOrWhiteSpace(chatGptExePath) ? "codex" : chatGptExePath;
        updated.DefaultNewChat = DefaultNewChatCheckBox.IsChecked == true;
        updated.AnchorOverlayAboveBar = AnchorOverlayAboveBarCheckBox.IsChecked == true;
        updated.OverlayGapPx = overlayGapPx;
        updated.GeminiExePath = GeminiExePathTextBox.Text.Trim();

        updated.EnableGamePauseMode = EnableGamePauseModeCheckBox.IsChecked == true;
        updated.EnablePowerSaverOnBattery = EnablePowerSaverOnBatteryCheckBox.IsChecked == true;
        updated.EnableGlobalHotkey = EnableGlobalHotkeyCheckBox.IsChecked == true;
        updated.GlobalHotkeyPreset = GlobalHotkeyPresetComboBox.SelectedValue as string ?? "Ctrl+Alt+Space";
        updated.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        updated.Normalize();

        ResultSettings = updated;
        DialogResult = true;
        Close();
    }

    private static bool TryParseIntInRange(string? raw, int min, int max, out int value)
    {
        if (int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= min
            && value <= max)
        {
            return true;
        }

        value = 0;
        return false;
    }

    private void ShowValidationError(string message, System.Windows.Controls.TextBox targetControl)
    {
        ValidationTextBlock.Text = message;
        ValidationTextBlock.Visibility = Visibility.Visible;
        if (targetControl.IsEnabled)
        {
            targetControl.Focus();
            targetControl.SelectAll();
        }
    }

    private void ClearValidationError()
    {
        ValidationTextBlock.Text = string.Empty;
        ValidationTextBlock.Visibility = Visibility.Collapsed;
    }
}
