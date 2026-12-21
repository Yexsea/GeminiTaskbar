using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GeminiTaskbar.Models;

namespace GeminiTaskbar;

public partial class SettingsWindow : System.Windows.Window
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public AppSettings ResultSettings { get; private set; }

    public SettingsWindow(AppSettings currentSettings)
    {
        InitializeComponent();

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
        var lines = settings.Placeholders ?? [];
        PlaceholdersTextBox.Text = string.Join(Environment.NewLine, lines);

        DisplayDurationTextBox.Text = settings.DisplayDurationMs.ToString(CultureInfo.InvariantCulture);
        CharDropDelayTextBox.Text = settings.CharDropDelayMs.ToString(CultureInfo.InvariantCulture);
        CharTypeDelayTextBox.Text = settings.CharTypeDelayMs.ToString(CultureInfo.InvariantCulture);
        EnableTypingAnimationsCheckBox.IsChecked = settings.EnableTypingAnimations;

        DefaultNewChatCheckBox.IsChecked = settings.DefaultNewChat;
        AnchorOverlayAboveBarCheckBox.IsChecked = settings.AnchorOverlayAboveBar;
        OverlayGapTextBox.Text = settings.OverlayGapPx.ToString(CultureInfo.InvariantCulture);
        GeminiExePathTextBox.Text = settings.GeminiExePath ?? string.Empty;

        StartWithWindowsCheckBox.IsChecked = settings.StartWithWindows;
        ClearValidationError();
    }

    private void BrowseExeButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Gemini Uygulamasını Seç",
            Filter = "Uygulamalar (*.exe)|*.exe|Tüm Dosyalar (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        var currentPath = GeminiExePathTextBox.Text.Trim();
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
            GeminiExePathTextBox.Text = dialog.FileName;
        }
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

        if (!TryParseNonNegativeInt(DisplayDurationTextBox.Text, out int displayDurationMs))
        {
            ShowValidationError("Bekleme süresi geçerli bir tam sayı (ms) olmalıdır.", DisplayDurationTextBox);
            return;
        }

        if (!TryParseNonNegativeInt(CharDropDelayTextBox.Text, out int charDropDelayMs))
        {
            ShowValidationError("Harf düşüş aralığı geçerli bir tam sayı (ms) olmalıdır.", CharDropDelayTextBox);
            return;
        }

        if (!TryParseNonNegativeInt(CharTypeDelayTextBox.Text, out int charTypeDelayMs))
        {
            ShowValidationError("Yazım hızı aralığı geçerli bir tam sayı (ms) olmalıdır.", CharTypeDelayTextBox);
            return;
        }

        if (!TryParseNonNegativeInt(OverlayGapTextBox.Text, out int overlayGapPx))
        {
            ShowValidationError("Dikey boşluk geçerli bir tam sayı (px) olmalıdır.", OverlayGapTextBox);
            return;
        }

        var placeholders = PlaceholdersTextBox.Text
            .Split(["\r\n", "\n", "\r"], StringSplitOptions.None)
            .Select(static line => line.Trim())
            .Where(static line => line.Length > 0)
            .ToList();

        var updated = ResultSettings.Clone();
        updated.Placeholders = placeholders;
        updated.DisplayDurationMs = displayDurationMs;
        updated.CharDropDelayMs = charDropDelayMs;
        updated.CharTypeDelayMs = charTypeDelayMs;
        updated.EnableTypingAnimations = EnableTypingAnimationsCheckBox.IsChecked == true;
        updated.DefaultNewChat = DefaultNewChatCheckBox.IsChecked == true;
        updated.AnchorOverlayAboveBar = AnchorOverlayAboveBarCheckBox.IsChecked == true;
        updated.OverlayGapPx = overlayGapPx;
        updated.GeminiExePath = GeminiExePathTextBox.Text.Trim();
        updated.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        updated.Normalize();

        ResultSettings = updated;
        DialogResult = true;
        Close();
    }

    private static bool TryParseNonNegativeInt(string? raw, out int value)
    {
        if (int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0)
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
        targetControl.Focus();
        targetControl.SelectAll();
    }

    private void ClearValidationError()
    {
        ValidationTextBlock.Text = string.Empty;
        ValidationTextBlock.Visibility = Visibility.Collapsed;
    }
}
