using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using Clipboard = System.Windows.Clipboard;
using IDataObject = System.Windows.IDataObject;

namespace GeminiTaskbar.Services;

public sealed class WhatsAppAutomationService
{
    private static readonly Regex PhoneDigitsRegex = new(@"^\+?[\d\s\-()]{10,16}$", RegexOptions.Compiled);
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<YakishAiExecutionResult> SendOrDraftAsync(
        string contactOrPhone,
        string message,
        bool autoSend,
        CancellationToken cancellationToken = default)
    {
        string target = contactOrPhone.Trim();
        string text = message.Trim();
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(text))
        {
            return new YakishAiExecutionResult(false, "WhatsApp bilgisi eksik", "Kişi veya mesaj boş olamaz.");
        }

        if (!await _lock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new YakishAiExecutionResult(false, "WhatsApp işlemi sürüyor", "Lütfen önceki işlemin bitmesini bekleyin.");
        }

        try
        {
            // Direct URI path when target looks like a phone number.
            if (PhoneDigitsRegex.IsMatch(target))
            {
                string digits = Regex.Replace(target, @"\D", string.Empty);
                if (digits.StartsWith('0') && digits.Length == 11)
                {
                    digits = "90" + digits[1..];
                }

                string uri = $"whatsapp://send?phone={Uri.EscapeDataString(digits)}&text={Uri.EscapeDataString(text)}";
                LaunchUri(uri);

                if (autoSend)
                {
                    await Task.Delay(1200, cancellationToken).ConfigureAwait(false);
                    IntPtr waHwnd = FindWhatsAppWindow();
                    if (waHwnd != IntPtr.Zero && IsForegroundWindow(waHwnd))
                    {
                        NativeMethods.SendKeyChord(NativeMethods.VK_RETURN);
                        return new YakishAiExecutionResult(true, $"✓ WhatsApp → {target} gönderildi");
                    }
                }

                return new YakishAiExecutionResult(true, $"✓ WhatsApp → {target} taslağı hazır");
            }

            // Desktop UI flow: open/focus WhatsApp, search contact via Ctrl+F, open first match, paste message.
            IntPtr hwnd = FindWhatsAppWindow();
            if (hwnd == IntPtr.Zero)
            {
                LaunchUri("whatsapp:");
                for (int i = 0; i < 20; i++)
                {
                    await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                    hwnd = FindWhatsAppWindow();
                    if (hwnd != IntPtr.Zero) break;
                }
            }

            if (hwnd == IntPtr.Zero)
            {
                return new YakishAiExecutionResult(
                    false,
                    "WhatsApp penceresi bulunamadı",
                    "WhatsApp Desktop uygulaması açılamadı.");
            }

            FocusWindow(hwnd);
            await Task.Delay(220, cancellationToken).ConfigureAwait(false);

            if (!IsForegroundWindow(hwnd))
            {
                return new YakishAiExecutionResult(
                    false,
                    "WhatsApp odağa alınamadı",
                    "Güvenlik amacıyla yapıştırma iptal edildi.");
            }

            bool pasted = await RunWithPreservedClipboardAsync(async () =>
            {
                await SetClipboardExcludedFromHistoryAsync(target).ConfigureAwait(false);
                if (!IsForegroundWindow(hwnd)) return false;

                NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_F);
                await Task.Delay(180, cancellationToken).ConfigureAwait(false);
                if (!IsForegroundWindow(hwnd)) return false;

                NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_A);
                await Task.Delay(60, cancellationToken).ConfigureAwait(false);
                NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_V);
                await Task.Delay(480, cancellationToken).ConfigureAwait(false);
                if (!IsForegroundWindow(hwnd)) return false;

                NativeMethods.SendKeyChord(NativeMethods.VK_DOWN);
                await Task.Delay(90, cancellationToken).ConfigureAwait(false);
                NativeMethods.SendKeyChord(NativeMethods.VK_RETURN);
                await Task.Delay(260, cancellationToken).ConfigureAwait(false);
                if (!IsForegroundWindow(hwnd)) return false;

                await SetClipboardExcludedFromHistoryAsync(text).ConfigureAwait(false);
                if (!IsForegroundWindow(hwnd)) return false;

                NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_V);
                await Task.Delay(120, cancellationToken).ConfigureAwait(false);

                if (autoSend && IsForegroundWindow(hwnd))
                {
                    NativeMethods.SendKeyChord(NativeMethods.VK_RETURN);
                }

                return true;
            }, cancellationToken).ConfigureAwait(false);

            if (!pasted)
            {
                return new YakishAiExecutionResult(
                    false,
                    "WhatsApp odak kaybetti",
                    "Güvenlik amacıyla yapıştırma iptal edildi.");
            }

            return new YakishAiExecutionResult(
                true,
                autoSend
                    ? $"✓ WhatsApp → {target} gönderildi"
                    : $"✓ WhatsApp → {target} taslağı hazır");
        }
        catch (OperationCanceledException)
        {
            return new YakishAiExecutionResult(false, "WhatsApp işlemi iptal edildi");
        }
        catch (Exception ex)
        {
            return new YakishAiExecutionResult(false, "WhatsApp hatası", ex.Message);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static IntPtr FindWhatsAppWindow()
    {
        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
            {
                return true;
            }

            string title = NativeMethods.GetWindowTitle(hWnd);
            if (title.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
                title.StartsWith("WhatsApp ", StringComparison.OrdinalIgnoreCase))
            {
                found = hWnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static void FocusWindow(IntPtr hwnd)
    {
        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        NativeMethods.SetForegroundWindow(hwnd);
    }

    private static bool IsForegroundWindow(IntPtr hwnd) =>
        NativeMethods.GetForegroundWindow() == hwnd;

    private static void LaunchUri(string uri)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = uri,
            UseShellExecute = true
        });
    }

    private static async Task<bool> RunWithPreservedClipboardAsync(Func<Task<bool>> action, CancellationToken ct)
    {
        IDataObject? backup = null;
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                backup = SnapshotClipboard();
            }
            catch
            {
                backup = null;
            }
        });

        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            await Task.Delay(80, CancellationToken.None).ConfigureAwait(false);
            if (backup is not null)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        Clipboard.SetDataObject(backup, true);
                    }
                    catch
                    {
                        // Ignore transient clipboard lock on restore.
                    }
                });
            }

            _ = ct;
        }
    }

    private static async Task SetClipboardExcludedFromHistoryAsync(string text)
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var data = new System.Windows.DataObject();
            data.SetData(System.Windows.DataFormats.UnicodeText, text);
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", 0);
            data.SetData("CanIncludeInClipboardHistory", 0);
            Clipboard.SetDataObject(data, false);
        });
    }

    private static System.Windows.DataObject? SnapshotClipboard()
    {
        if (!Clipboard.ContainsText() && !Clipboard.ContainsImage() && !Clipboard.ContainsFileDropList())
        {
            return null;
        }

        IDataObject? existing = Clipboard.GetDataObject();
        if (existing is null)
        {
            return null;
        }

        var copy = new System.Windows.DataObject();
        foreach (string format in existing.GetFormats(false))
        {
            try
            {
                object? val = existing.GetData(format, false);
                if (val is not null)
                {
                    copy.SetData(format, val, false);
                }
            }
            catch
            {
                // Skip non-serializable transient clipboard formats.
            }
        }

        return copy;
    }
}
