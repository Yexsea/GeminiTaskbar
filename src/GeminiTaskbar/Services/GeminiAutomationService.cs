using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using Clipboard = System.Windows.Clipboard;
using IDataObject = System.Windows.IDataObject;

namespace GeminiTaskbar.Services;

public sealed record GeminiDeliveryResult(bool Success, string? ErrorMessage = null);

public sealed class GeminiAutomationService
{
    private const string OverlayWindowClass = "Chrome_WidgetWin_1";
    private const string OverlayWindowTitle = "Google Gemini";
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private readonly SemaphoreSlim _deliveryLock = new(1, 1);

    public async Task<GeminiDeliveryResult> SendPromptAsync(
        string? prompt,
        bool startNewChat,
        AppSettings settings,
        TaskbarSnapshot? taskbarSnapshot,
        CancellationToken cancellationToken = default)
    {
        if (!await _deliveryLock.WaitAsync(0, cancellationToken))
        {
            return new GeminiDeliveryResult(false, "Önceki gönderim henüz tamamlanmadı.");
        }

        try
        {
            await WaitForModifiersReleasedAsync(450, cancellationToken);

            var overlayHwnd = await EnsureOverlayVisibleAsync(settings, cancellationToken);
            if (overlayHwnd == IntPtr.Zero)
            {
                return new GeminiDeliveryResult(false, "Gemini Alt+G mini penceresi açılamadı.");
            }

            if (settings.AnchorOverlayAboveBar && taskbarSnapshot is not null)
            {
                PositionOverlayAboveBar(overlayHwnd, taskbarSnapshot, settings.OverlayGapPx);
            }

            FocusWindowReliably(overlayHwnd);

            // Wake Chromium UIA tree & wait briefly for DOM readiness
            await Task.Delay(140, cancellationToken);
            var editorElement = await WaitForPromptEditorAsync(overlayHwnd, TimeSpan.FromSeconds(4), cancellationToken);

            if (string.IsNullOrWhiteSpace(prompt))
            {
                if (editorElement is not null)
                {
                    await Task.Run(() => FocusAutomationElement(editorElement), cancellationToken);
                }
                return new GeminiDeliveryResult(true);
            }

            if (startNewChat)
            {
                bool startedNew = await TryStartNewChatAsync(overlayHwnd, cancellationToken);
                if (startedNew)
                {
                    await Task.Delay(220, cancellationToken);
                    if (settings.AnchorOverlayAboveBar && taskbarSnapshot is not null)
                    {
                        PositionOverlayAboveBar(overlayHwnd, taskbarSnapshot, settings.OverlayGapPx);
                    }
                    FocusWindowReliably(overlayHwnd);
                    editorElement = await WaitForPromptEditorAsync(overlayHwnd, TimeSpan.FromSeconds(3), cancellationToken);
                }
            }

            FocusWindowReliably(overlayHwnd);
            if (editorElement is not null)
            {
                await Task.Run(() => FocusAutomationElement(editorElement), cancellationToken);
                await Task.Delay(60, cancellationToken);
            }
            else
            {
                // Fallback click inside the lower prompt input region of the mini-overlay
                ClickOverlayInputFallback(overlayHwnd);
                await Task.Delay(80, cancellationToken);
            }

            await PasteAndSubmitPreservingClipboardAsync(prompt, cancellationToken);
            return new GeminiDeliveryResult(true);
        }
        catch (OperationCanceledException)
        {
            return new GeminiDeliveryResult(false, "İşlem iptal edildi.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GeminiAutomation] Error: {ex}");
            return new GeminiDeliveryResult(false, ex.Message);
        }
        finally
        {
            _deliveryLock.Release();
        }
    }

    public async Task<GeminiDeliveryResult> TriggerVoiceDictationAsync(
        AppSettings settings,
        TaskbarSnapshot? taskbarSnapshot,
        CancellationToken cancellationToken = default)
    {
        if (!await _deliveryLock.WaitAsync(0, cancellationToken))
        {
            return new GeminiDeliveryResult(false, "Önceki işlem henüz tamamlanmadı.");
        }

        try
        {
            await WaitForModifiersReleasedAsync(350, cancellationToken);

            var overlayHwnd = await EnsureOverlayVisibleAsync(settings, cancellationToken);
            if (overlayHwnd == IntPtr.Zero)
            {
                return new GeminiDeliveryResult(false, "Gemini Alt+G mini penceresi açılamadı.");
            }

            if (settings.AnchorOverlayAboveBar && taskbarSnapshot is not null)
            {
                PositionOverlayAboveBar(overlayHwnd, taskbarSnapshot, settings.OverlayGapPx);
            }

            FocusWindowReliably(overlayHwnd);
            await Task.Delay(180, cancellationToken);

            // Gemini mini-overlay built-in dictation shortcut (Ctrl+Shift+D)
            NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_SHIFT, NativeMethods.VK_D);
            return new GeminiDeliveryResult(true);
        }
        catch (OperationCanceledException)
        {
            return new GeminiDeliveryResult(false, "İşlem iptal edildi.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GeminiAutomation] Dictation error: {ex}");
            return new GeminiDeliveryResult(false, ex.Message);
        }
        finally
        {
            _deliveryLock.Release();
        }
    }

    public static IntPtr FindOverlayWindow()
    {
        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            string cls = NativeMethods.GetWindowClassName(hWnd);
            if (!string.Equals(cls, OverlayWindowClass, StringComparison.Ordinal))
            {
                return true;
            }

            string title = NativeMethods.GetWindowTitle(hWnd);
            if (string.Equals(title, OverlayWindowTitle, StringComparison.Ordinal))
            {
                found = hWnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static async Task<IntPtr> EnsureOverlayVisibleAsync(AppSettings settings, CancellationToken ct)
    {
        var overlayHwnd = await Task.Run(FindOverlayWindow, ct);

        if (overlayHwnd == IntPtr.Zero)
        {
            if (!TryLaunchGeminiApp(settings.GeminiExePath))
            {
                return IntPtr.Zero;
            }

            var launchDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
            while (DateTime.UtcNow < launchDeadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(200, ct);
                overlayHwnd = await Task.Run(FindOverlayWindow, ct);
                if (overlayHwnd != IntPtr.Zero) break;
            }

            if (overlayHwnd == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            // Let Electron finish registering global Alt+G shortcut
            await Task.Delay(450, ct);
        }

        if (NativeMethods.IsWindowVisible(overlayHwnd))
        {
            return overlayHwnd;
        }

        for (int attempt = 0; attempt < 2; attempt++)
        {
            NativeMethods.SendKeyUp(
                NativeMethods.VK_LCONTROL, NativeMethods.VK_RCONTROL, NativeMethods.VK_CONTROL,
                NativeMethods.VK_LSHIFT, NativeMethods.VK_RSHIFT, NativeMethods.VK_SHIFT,
                NativeMethods.VK_LMENU, NativeMethods.VK_RMENU, NativeMethods.VK_MENU);

            await Task.Delay(35, ct);
            NativeMethods.SendKeyChord(NativeMethods.VK_MENU, NativeMethods.VK_G);

            var waitDeadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(2200);
            while (DateTime.UtcNow < waitDeadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(45, ct);
                if (overlayHwnd == IntPtr.Zero || !NativeMethods.IsWindow(overlayHwnd))
                {
                    overlayHwnd = await Task.Run(FindOverlayWindow, ct);
                }

                if (overlayHwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(overlayHwnd))
                {
                    return overlayHwnd;
                }
            }
        }

        return overlayHwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(overlayHwnd)
            ? overlayHwnd
            : IntPtr.Zero;
    }

    private static bool TryLaunchGeminiApp(string configuredPath)
    {
        string? exePath = File.Exists(configuredPath)
            ? configuredPath
            : AppSettings.GetDefaultGeminiExePath();

        if (!File.Exists(exePath))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void PositionOverlayAboveBar(IntPtr overlayHwnd, TaskbarSnapshot snapshot, int gapPx)
    {
        if (!NativeMethods.GetWindowRect(overlayHwnd, out var rect))
        {
            return;
        }

        int width = Math.Max(320, rect.Right - rect.Left);
        int height = Math.Max(260, rect.Bottom - rect.Top);

        var target = OverlayLayoutCalculator.ComputeOverlayPosition(
            snapshot.BarRect,
            snapshot.TaskbarRect,
            snapshot.WorkArea,
            width,
            height,
            gapPx);

        NativeMethods.SetWindowPos(
            overlayHwnd,
            NativeMethods.HWND_TOP,
            target.Left,
            target.Top,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
    }

    private static void FocusWindowReliably(IntPtr hwnd)
    {
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        uint targetThread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        uint currentThread = NativeMethods.GetCurrentThreadId();
        var fg = NativeMethods.GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;

        bool attachedFg = false;
        bool attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != currentThread)
            {
                attachedFg = NativeMethods.AttachThreadInput(currentThread, fgThread, true);
            }
            if (targetThread != 0 && targetThread != currentThread)
            {
                attachedTarget = NativeMethods.AttachThreadInput(currentThread, targetThread, true);
            }

            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget) NativeMethods.AttachThreadInput(currentThread, targetThread, false);
            if (attachedFg) NativeMethods.AttachThreadInput(currentThread, fgThread, false);
        }
    }

    private static async Task<AutomationElement?> WaitForPromptEditorAsync(
        IntPtr overlayHwnd,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;

        // First touch wakes Chromium accessibility tree off the UI thread
        await Task.Run(() => TryGetOverlayRoot(overlayHwnd), ct);

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var editor = await Task.Run(() => FindPromptEditor(overlayHwnd), ct);
            if (editor is not null)
            {
                return editor;
            }

            await Task.Delay(110, ct);
        }

        return null;
    }

    private static AutomationElement? TryGetOverlayRoot(IntPtr overlayHwnd)
    {
        try
        {
            return AutomationElement.FromHandle(overlayHwnd);
        }
        catch
        {
            return null;
        }
    }

    private static AutomationElement? FindPromptEditor(IntPtr overlayHwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(overlayHwnd);
            if (root is null) return null;

            var editCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
            var edits = root.FindAll(TreeScope.Descendants, editCond);

            AutomationElement? fallback = null;
            foreach (AutomationElement el in edits)
            {
                try
                {
                    var cur = el.Current;
                    var rect = cur.BoundingRectangle;
                    if (rect.IsEmpty || double.IsInfinity(rect.Width) || rect.Width < 40)
                    {
                        continue;
                    }

                    if (cur.ClassName.Contains("ql-editor", StringComparison.OrdinalIgnoreCase) ||
                        cur.Name.Contains("Gemini", StringComparison.OrdinalIgnoreCase) ||
                        cur.Name.Contains("soru", StringComparison.OrdinalIgnoreCase) ||
                        cur.Name.Contains("prompt", StringComparison.OrdinalIgnoreCase))
                    {
                        return el;
                    }

                    fallback ??= el;
                }
                catch
                {
                    // Skip stale element
                }
            }

            return fallback;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> TryStartNewChatAsync(IntPtr overlayHwnd, CancellationToken ct)
    {
        try
        {
            bool triggered = await Task.Run(() =>
            {
                var root = AutomationElement.FromHandle(overlayHwnd);
                if (root is null) return false;

                if (!NativeMethods.GetWindowRect(overlayHwnd, out var overlayRect))
                {
                    return false;
                }

                var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
                var buttons = root.FindAll(TreeScope.Descendants, btnCond);

                AutomationElement? newChatButton = null;
                AutomationElement? headerCandidate = null;
                int headerTopLimit = overlayRect.Top + 72;

                foreach (AutomationElement btn in buttons)
                {
                    try
                    {
                        var cur = btn.Current;
                        if (!cur.IsEnabled) continue;

                        var r = cur.BoundingRectangle;
                        if (r.IsEmpty || double.IsInfinity(r.Width) || r.Width <= 0) continue;

                        string name = cur.Name ?? string.Empty;
                        string cls = cur.ClassName ?? string.Empty;

                        if (name.Contains("Yeni sohbet", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("New chat", StringComparison.OrdinalIgnoreCase) ||
                            cls.Contains("new-chat", StringComparison.OrdinalIgnoreCase) ||
                            cls.Contains("reset-chat", StringComparison.OrdinalIgnoreCase))
                        {
                            newChatButton = btn;
                            break;
                        }

                        // Fallback heuristic for localized header compose button (top-right, immediately left of Expand)
                        if (r.Top >= overlayRect.Top && r.Bottom <= headerTopLimit &&
                            r.Left > overlayRect.Left + (overlayRect.Right - overlayRect.Left) * 0.65 &&
                            r.Right < overlayRect.Right - 42 &&
                            !name.Contains("Kapat", StringComparison.OrdinalIgnoreCase) &&
                            !name.Contains("Close", StringComparison.OrdinalIgnoreCase) &&
                            !name.Contains("Genişlet", StringComparison.OrdinalIgnoreCase) &&
                            !name.Contains("Expand", StringComparison.OrdinalIgnoreCase))
                        {
                            headerCandidate ??= btn;
                        }
                    }
                    catch
                    {
                        // Skip stale element
                    }
                }

                var target = newChatButton ?? headerCandidate;
                if (target is null)
                {
                    return false;
                }

                if (target.TryGetCurrentPattern(InvokePattern.Pattern, out var patternObj) &&
                    patternObj is InvokePattern invokePattern)
                {
                    invokePattern.Invoke();
                    return true;
                }

                var tr = target.Current.BoundingRectangle;
                if (!tr.IsEmpty && tr.Width > 0 && tr.Height > 0)
                {
                    NativeMethods.LeftClickAt((int)(tr.Left + tr.Width / 2), (int)(tr.Top + tr.Height / 2));
                    return true;
                }

                return false;
            }, ct);

            if (triggered)
            {
                await Task.Delay(80, ct);
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void FocusAutomationElement(AutomationElement element)
    {
        try
        {
            element.SetFocus();
        }
        catch
        {
            // Continue with click fallback below
        }

        try
        {
            var r = element.Current.BoundingRectangle;
            if (!r.IsEmpty && !double.IsInfinity(r.Width) && r.Width > 4 && r.Height > 4)
            {
                int cx = (int)(r.Left + Math.Min(r.Width * 0.35, 80));
                int cy = (int)(r.Top + r.Height / 2);
                NativeMethods.LeftClickAt(cx, cy);
            }
        }
        catch
        {
            // Ignore if element moved
        }
    }

    private static void ClickOverlayInputFallback(IntPtr overlayHwnd)
    {
        if (!NativeMethods.GetWindowRect(overlayHwnd, out var rect))
        {
            return;
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        int cx = rect.Left + width / 2;
        int cy = rect.Bottom - Math.Min(110, height / 4);
        NativeMethods.LeftClickAt(cx, cy);
    }

    private static async Task WaitForModifiersReleasedAsync(int maxWaitMs, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(maxWaitMs);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            bool anyDown =
                NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LCONTROL) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RCONTROL) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_MENU) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LMENU) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RMENU) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LSHIFT) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT) ||
                NativeMethods.IsKeyDown(VK_LWIN) ||
                NativeMethods.IsKeyDown(VK_RWIN);

            if (!anyDown) return;
            await Task.Delay(25, ct);
        }
    }

    private static async Task PasteAndSubmitPreservingClipboardAsync(string prompt, CancellationToken ct)
    {
        string? backupText = null;
        System.Windows.DataObject? backupDataObject = null;
        bool hadText = false;
        bool hadNonText = false;
        bool hadUnreadableNonText = false;
        uint seqBefore = GetClipboardSequenceNumber();

        await RunOnStaAsync(() =>
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    backupText = Clipboard.GetText();
                    hadText = true;
                }
                else
                {
                    IDataObject? existing = Clipboard.GetDataObject();
                    var formats = existing?.GetFormats(autoConvert: false);
                    if (existing is not null && formats is { Length: > 0 })
                    {
                        var snapshot = new System.Windows.DataObject();
                        int copiedCount = 0;
                        foreach (var format in formats)
                        {
                            if (string.IsNullOrEmpty(format)) continue;
                            try
                            {
                                var data = existing.GetData(format, autoConvert: false);
                                if (data is not null)
                                {
                                    snapshot.SetData(format, data, autoConvert: false);
                                    copiedCount++;
                                }
                            }
                            catch
                            {
                                // Skip formats that cannot be copied out-of-process
                            }
                        }

                        if (copiedCount > 0)
                        {
                            backupDataObject = snapshot;
                            hadNonText = true;
                        }
                        else
                        {
                            hadUnreadableNonText = true;
                        }
                    }
                }
            }
            catch
            {
                // Avoid blindly clearing clipboard if backup could not be inspected
                hadUnreadableNonText = true;
            }
        });

        bool clipboardSet = await SetClipboardTextWithRetryAsync(prompt, ct);
        if (!clipboardSet)
        {
            throw new InvalidOperationException("Pano erişimi sağlanamadı.");
        }

        uint seqAfterSet = GetClipboardSequenceNumber();

        await Task.Delay(35, ct);
        NativeMethods.SendKeyChord(NativeMethods.VK_CONTROL, NativeMethods.VK_V);

        await Task.Delay(130, ct);
        NativeMethods.SendKeyChord(NativeMethods.VK_RETURN);

        // Restore synchronously inside _deliveryLock and only if nothing else changed the clipboard
        try
        {
            await Task.Delay(320, ct);
        }
        catch (OperationCanceledException)
        {
            // Still attempt safe restore below before releasing lock
        }

        if (GetClipboardSequenceNumber() != seqAfterSet)
        {
            return;
        }

        await RunOnStaAsync(() =>
        {
            try
            {
                if (GetClipboardSequenceNumber() != seqAfterSet)
                {
                    return;
                }

                if (hadText && backupText is not null)
                {
                    Clipboard.SetText(backupText);
                }
                else if (hadNonText && backupDataObject is not null)
                {
                    Clipboard.SetDataObject(backupDataObject, true);
                }
                else if (!hadUnreadableNonText && seqBefore != 0)
                {
                    Clipboard.Clear();
                }
            }
            catch
            {
                // Ignore clipboard restore failure if clipboard became locked
            }
        });
    }

    private static async Task<bool> SetClipboardTextWithRetryAsync(string text, CancellationToken ct)
    {
        for (int i = 0; i < 6; i++)
        {
            bool ok = false;
            await RunOnStaAsync(() =>
            {
                try
                {
                    Clipboard.SetText(text);
                    ok = true;
                }
                catch
                {
                    ok = false;
                }
            });

            if (ok) return true;
            await Task.Delay(35, ct);
        }

        return false;
    }

    private static Task RunOnStaAsync(Action action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return tcs.Task;
    }
}
