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

    private static readonly SolidColorBrush StatusReadyBrush = CreateFrozenBrush(0x7E, 0xE7, 0x87);
    private static readonly SolidColorBrush StatusMissingBrush = CreateFrozenBrush(0xF0, 0xB8, 0x62);
    private static readonly SolidColorBrush StatusCheckingBrush = CreateFrozenBrush(0xA6, 0xAB, 0xB8);

    private int _statusRefreshVersion;

    public sealed record ThemeOption(string Key, string Label);

    public sealed record ProviderOption(string Key, string Label);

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
        AgyModelComboBox.ItemsSource = CommonAgyModels;
        ClaudeModelComboBox.ItemsSource = CommonClaudeModels;
        ChatGptModelComboBox.ItemsSource = CommonChatGptModels;

        ResultSettings = currentSettings?.Clone() ?? new AppSettings();
        ResultSettings.Normalize();
        PopulateFields(ResultSettings);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        TryEnableDarkTitleBar();
    }

    private void TryEnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int useDark = 1;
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
        ThemeComboBox.SelectedValue = settings.ThemeName;
        if (ThemeComboBox.SelectedValue is null && ThemeComboBox.Items.Count > 0)
        {
            ThemeComboBox.SelectedIndex = 0;
        }

        EnableAutoExpandCheckBox.IsChecked = settings.EnableAutoExpand;
        MaxExpandedWidthTextBox.Text = settings.MaxExpandedWidthPx.ToString(CultureInfo.InvariantCulture);
        EnableDynamicPlaceholdersCheckBox.IsChecked = settings.EnableDynamicPlaceholders;
        EnableVoiceButtonCheckBox.IsChecked = settings.EnableVoiceButton;
        EnableQuickPreviewBubbleCheckBox.IsChecked = settings.EnableQuickPreviewBubble;
        EnableExperimentalMultilineCheckBox.IsChecked = settings.EnableExperimentalMultiline;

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
        StartWithWindowsCheckBox.IsChecked = settings.StartWithWindows;

        ClearValidationError();
        _ = RefreshProviderCliStatusesAsync();
    }

    private async Task RefreshProviderCliStatusesAsync()
    {
        int version = ++_statusRefreshVersion;
        string agyPath = AgyExePathTextBox.Text.Trim();
        string claudePath = ClaudeExePathTextBox.Text.Trim();
        string chatGptPath = ChatGptExePathTextBox.Text.Trim();

        SetStatusBadge(AgyStatusText, null);
        SetStatusBadge(ClaudeStatusText, null);
        SetStatusBadge(ChatGptStatusText, null);

        var agyTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.Gemini, agyPath));
        var claudeTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.Claude, claudePath));
        var chatGptTask = Task.Run(() => AgyClientService.IsProviderCliAvailable(AiProvider.ChatGpt, chatGptPath));

        bool[] results = await Task.WhenAll(agyTask, claudeTask, chatGptTask);
        if (version != _statusRefreshVersion || !IsLoaded)
        {
            return;
        }

        SetStatusBadge(AgyStatusText, results[0]);
        SetStatusBadge(ClaudeStatusText, results[1]);
        SetStatusBadge(ChatGptStatusText, results[2]);
    }

    private static void SetStatusBadge(System.Windows.Controls.TextBlock target, bool? available)
    {
        if (available is null)
        {
            target.Text = "...";
            target.Foreground = StatusCheckingBrush;
        }
        else if (available.Value)
        {
            target.Text = "✓ Hazır";
            target.Foreground = StatusReadyBrush;
        }
        else
        {
            target.Text = "Bulunamadı";
            target.Foreground = StatusMissingBrush;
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
