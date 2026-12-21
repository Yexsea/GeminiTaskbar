using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Clipboard = System.Windows.Clipboard;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace GeminiTaskbar;

public partial class QuickAnswerWindow : Window
{
    private static readonly ConcurrentDictionary<string, BitmapImage> LogoCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly AgyClientService _agyService;
    private readonly TerminalSessionLauncher _terminalLauncher = new();
    private readonly StringBuilder _responseBuilder = new();
    private readonly List<ConversationTurn> _completedTurns = [];
    private readonly DispatcherTimer _copyResetTimer;
    private readonly DispatcherTimer _streamRenderTimer;
    private readonly DispatcherTimer _elapsedTimer;
    private readonly Stopwatch _turnStopwatch = new();
    private readonly Storyboard? _loadingStoryboard;

    private BarThemePalette _theme = ThemeService.Resolve("GeminiGlass");
    private CancellationTokenSource? _streamCts;
    private TaskbarSnapshot? _lastSnapshot;
    private PixelRect? _lastBarOverride;
    private int _lastGapPx = 8;
    private bool _anchorAboveBar = true;
    private long _requestGeneration;
    private long _visibilityGeneration;
    private long _dismissCheckGeneration;
    private bool _isHiding;
    private bool _isPinned;
    private bool _wasManuallyDragged;
    private bool _allowClose;
    private bool _renderDirty;
    private DateTime _suppressOutsideDismissUntilUtc = DateTime.MinValue;
    private string? _conversationId;
    private string _currentPrompt = string.Empty;
    private string _baseLoadingLabel = "Yanıt hazırlanıyor...";
    private AiProvider _currentProvider = AiProvider.Gemini;
    private string _currentModel = "gemini-4-hydrogen-low";
    private string _currentExePath = "agy";
    private bool _isLoadingAnimationRunning;

    public IntPtr WindowHandle { get; private set; }
    public IntPtr PartnerBarHwnd { get; set; }
    public AiProvider CurrentProvider => _currentProvider;
    public bool HasActiveConversation => Visibility == Visibility.Visible
        && (!string.IsNullOrWhiteSpace(_conversationId) || _completedTurns.Count > 0 || !string.IsNullOrWhiteSpace(_currentPrompt));

    public event Action<string>? OpenInGeminiAppRequested;
    public event Action? OpenSettingsRequested;

    public QuickAnswerWindow(AgyClientService agyService)
    {
        ArgumentNullException.ThrowIfNull(agyService);

        InitializeComponent();
        _agyService = agyService;

        _loadingStoryboard = TryFindResource("LoadingDotsStoryboard") as Storyboard;

        _copyResetTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1600)
        };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            CopyButton.Content = "Kopyala";
        };

        // Batch streaming Markdown rebuilds at ~30 FPS to avoid O(N^2) layout churn per token.
        _streamRenderTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _streamRenderTimer.Tick += (_, _) =>
        {
            if (!_renderDirty)
            {
                _streamRenderTimer.Stop();
                return;
            }

            _renderDirty = false;
            RenderConversationDocument(autoScrollIfNearBottom: true);
        };

        _elapsedTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _elapsedTimer.Tick += (_, _) =>
        {
            if (!_turnStopwatch.IsRunning || LoadingPanel.Visibility != Visibility.Visible)
            {
                _elapsedTimer.Stop();
                return;
            }

            double elapsedSec = _turnStopwatch.Elapsed.TotalSeconds;
            if (elapsedSec >= 0.8)
            {
                LoadingStatusText.Text = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{_baseLoadingLabel} ({elapsedSec:0.0} sn)");
            }
        };

        SizeChanged += OnPopupSizeChanged;
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;

        ApplyTheme(_theme);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        WindowHandle = new WindowInteropHelper(this).Handle;
        long exStyle = NativeMethods.GetWindowLongPtr(WindowHandle, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(WindowHandle, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    public void ApplyTheme(BarThemePalette palette)
    {
        _theme = palette;
        Resources["CardSurfaceBrush"] = palette.PopupSurface;
        Resources["CardBorderBrush"] = palette.PopupBorder;
        Resources["DividerBrush"] = palette.PopupDivider;
        Resources["PromptChipBrush"] = palette.PopupChipBackground;
        Resources["PromptChipBorderBrush"] = palette.PopupChipBorder;
        Resources["PrimaryTextBrush"] = palette.TextForeground;
        Resources["SecondaryTextBrush"] = palette.PopupSecondaryText;
        Resources["MutedTextBrush"] = palette.PopupMutedText;
        Resources["AccentBrush"] = palette.PopupAccentBrush;

        if (palette.IsDark)
        {
            Resources["ErrorBannerBackground"] = CreateFrozenBrush(0x33, 0xFF, 0x5C, 0x5C);
            Resources["ErrorBannerBorder"] = CreateFrozenBrush(0x66, 0xFF, 0x6B, 0x6B);
            Resources["ErrorTextForeground"] = CreateFrozenBrush(0xFF, 0xFF, 0xB8, 0xB8);
            Resources["StopButtonBackground"] = CreateFrozenBrush(0x2B, 0xFF, 0x6B, 0x6B);
            Resources["StopButtonBorder"] = CreateFrozenBrush(0x5C, 0xFF, 0x6B, 0x6B);
            Resources["StopButtonForeground"] = CreateFrozenBrush(0xFF, 0xFF, 0xC9, 0xC9);
        }
        else
        {
            Resources["ErrorBannerBackground"] = CreateFrozenBrush(0x1E, 0xDC, 0x26, 0x26);
            Resources["ErrorBannerBorder"] = CreateFrozenBrush(0x58, 0xDC, 0x26, 0x26);
            Resources["ErrorTextForeground"] = CreateFrozenBrush(0xFF, 0x99, 0x1B, 0x1B);
            Resources["StopButtonBackground"] = CreateFrozenBrush(0x1C, 0xDC, 0x26, 0x26);
            Resources["StopButtonBorder"] = CreateFrozenBrush(0x55, 0xDC, 0x26, 0x26);
            Resources["StopButtonForeground"] = CreateFrozenBrush(0xFF, 0x99, 0x1B, 0x1B);
        }

        UpdateProviderLogo();
        ApplyProviderAccent();
        UpdateFollowUpBorderAccent();
        UpdatePinVisual();

        if (_completedTurns.Count > 0 || _responseBuilder.Length > 0)
        {
            RenderConversationDocument(autoScrollIfNearBottom: false);
        }
    }

    public void PositionAboveBar(TaskbarSnapshot? snapshot, int gapPx, PixelRect? liveBarRect = null, bool anchorAboveBar = true)
    {
        _lastSnapshot = snapshot;
        _lastBarOverride = liveBarRect;
        _lastGapPx = Math.Max(0, gapPx);
        _anchorAboveBar = anchorAboveBar;
        ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride, _anchorAboveBar);
    }

    public void StartPrompt(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect = null,
        bool anchorAboveBar = true)
    {
        RunPromptInternal(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, anchorAboveBar, keepConversation: false);
    }

    public void ContinuePrompt(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect = null,
        bool anchorAboveBar = true)
    {
        bool sameProvider = provider == _currentProvider;
        RunPromptInternal(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, anchorAboveBar, keepConversation: sameProvider);
    }

    private void RunPromptInternal(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect,
        bool anchorAboveBar,
        bool keepConversation)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        CancelActiveStream();

        if (keepConversation && !string.IsNullOrWhiteSpace(_currentPrompt) && _responseBuilder.Length > 0)
        {
            _completedTurns.Add(new ConversationTurn(_currentPrompt, _responseBuilder.ToString()));
        }
        else if (!keepConversation)
        {
            _completedTurns.Clear();
            _conversationId = null;
        }

        _currentProvider = provider;
        _currentModel = string.IsNullOrWhiteSpace(model) ? "gemini-4-hydrogen-low" : model.Trim();
        _currentExePath = string.IsNullOrWhiteSpace(exePath) ? "agy" : exePath.Trim();

        HeaderTitleText.Text = AiProviderMetadata.DisplayName(_currentProvider);
        ModelBadgeText.Text = FormatShortModelName(_currentModel);
        OpenInGeminiButton.Visibility = _currentProvider == AiProvider.Gemini ? Visibility.Visible : Visibility.Collapsed;
        UpdateProviderLogo();
        ApplyProviderAccent();
        UpdateFollowUpBorderAccent();
        ResetCopyFeedback();

        bool wasHidden = Visibility != Visibility.Visible || _isHiding;
        _isHiding = false;
        _suppressOutsideDismissUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
        long openVisGen = Interlocked.Increment(ref _visibilityGeneration);

        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        if (wasHidden)
        {
            RootCard.Opacity = 0;
            CardSlideTransform.Y = 18;
        }
        else
        {
            // Keep the already-open card firmly visible when clearing previous animation clocks on Turn 2+.
            RootCard.Opacity = 1.0;
            CardSlideTransform.Y = 0.0;
        }

        PrepareForPrompt(prompt.Trim());
        UpdateLayout();
        PositionAboveBar(snapshot, gapPx, liveBarRect, anchorAboveBar);

        if (wasHidden)
        {
            if (Visibility != Visibility.Visible)
            {
                Show();
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                if (Visibility != Visibility.Visible || _isHiding || openVisGen != _visibilityGeneration)
                {
                    return;
                }

                ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride, _anchorAboveBar);
                PlayEntranceAnimation();
            });
        }
        else
        {
            ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride, _anchorAboveBar);
        }

        Activate();
        FollowUpTextBox.Focus();
        System.Windows.Input.Keyboard.Focus(FollowUpTextBox);
        _ = SendToAgyAsync(_currentPrompt);
    }

    public void HideAndCancel()
    {
        CancelActiveStream();
        StopLoadingIndicator();
        _streamRenderTimer.Stop();
        _elapsedTimer.Stop();
        _turnStopwatch.Reset();
        _copyResetTimer.Stop();
        CopyButton.Content = "Kopyala";
        StopButton.Visibility = Visibility.Collapsed;

        _conversationId = null;
        _completedTurns.Clear();
        _isPinned = false;
        _wasManuallyDragged = false;
        UpdatePinVisual();

        if (Visibility != Visibility.Visible)
        {
            WipeVisualState();
            return;
        }

        if (_isHiding) return;
        _isHiding = true;
        long hideVisGen = Interlocked.Increment(ref _visibilityGeneration);

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(165);

        var fadeOut = new DoubleAnimation(RootCard.Opacity, 0.0, dur) { EasingFunction = ease };
        var slideDown = new DoubleAnimation(CardSlideTransform.Y, 16.0, dur) { EasingFunction = ease };

        fadeOut.Completed += (_, _) =>
        {
            if (!_isHiding || hideVisGen != _visibilityGeneration) return;
            _isHiding = false;
            WipeVisualState();
            Hide();
        };

        RootCard.BeginAnimation(OpacityProperty, fadeOut);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideDown);
    }

    private void WipeVisualState()
    {
        _currentPrompt = string.Empty;
        _responseBuilder.Clear();
        _completedTurns.Clear();
        PromptChipText.Text = string.Empty;
        FollowUpTextBox.Clear();
        FollowUpPlaceholderText.Visibility = Visibility.Visible;
        FollowUpSendButton.IsEnabled = false;
        ResponseViewer.Document = null;
        ResponseMetaText.Text = string.Empty;
        ResponseMetaText.Visibility = Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        RootCard.Opacity = 0;
        CardSlideTransform.Y = 18;
        UpdateLayout();
    }

    /// <summary>
    /// Process- and cursor-aware outside-click guard.
    /// Prevents accidental dismissal when clicking inside the chat window, dragging scrollbars,
    /// opening right-click menus, or switching focus between the chat popup and the taskbar bar.
    /// </summary>
    public void CheckDismissIfOutsideFocus()
    {
        // Never auto-dismiss while streaming, pinned, or while user has typed a follow-up draft.
        if (Visibility != Visibility.Visible || _isHiding || _isPinned || _streamCts is not null) return;
        if (!string.IsNullOrWhiteSpace(FollowUpTextBox.Text)) return;
        if (DateTime.UtcNow < _suppressOutsideDismissUntilUtc) return;

        long checkGen = Interlocked.Increment(ref _dismissCheckGeneration);
        _ = EvaluateOutsideFocusAsync(checkGen);
    }

    private async Task EvaluateOutsideFocusAsync(long checkGen)
    {
        try
        {
            await Task.Delay(100);
            if (checkGen != _dismissCheckGeneration) return;

            Task innerTask = await Dispatcher.InvokeAsync(async () =>
            {
                if (checkGen != _dismissCheckGeneration || Visibility != Visibility.Visible || _isHiding || _isPinned || _streamCts is not null)
                {
                    return;
                }

                if (!string.IsNullOrWhiteSpace(FollowUpTextBox.Text))
                {
                    return;
                }

                if (DateTime.UtcNow < _suppressOutsideDismissUntilUtc || IsActive || IsKeyboardFocusWithin)
                {
                    return;
                }

                if (WindowHandle == IntPtr.Zero)
                {
                    WindowHandle = new WindowInteropHelper(this).Handle;
                }

                // Never close if the pointer is currently over the chat card or the taskbar pill.
                if (NativeMethods.IsCursorInsideWindow(WindowHandle, marginPx: 14) ||
                    NativeMethods.IsCursorInsideWindow(PartnerBarHwnd, marginPx: 14))
                {
                    return;
                }

                IntPtr fg = NativeMethods.GetForegroundWindow();

                // Windows 11 transiently reports IntPtr.Zero during clicks/transitions — wait once before deciding.
                if (fg == IntPtr.Zero)
                {
                    await Task.Delay(140);
                    if (checkGen != _dismissCheckGeneration || Visibility != Visibility.Visible || _isHiding || _isPinned || _streamCts is not null)
                    {
                        return;
                    }

                    if (IsActive || IsKeyboardFocusWithin ||
                        NativeMethods.IsCursorInsideWindow(WindowHandle, marginPx: 14) ||
                        NativeMethods.IsCursorInsideWindow(PartnerBarHwnd, marginPx: 14))
                    {
                        return;
                    }

                    fg = NativeMethods.GetForegroundWindow();
                    if (fg == IntPtr.Zero)
                    {
                        return;
                    }
                }

                if (fg == WindowHandle || (PartnerBarHwnd != IntPtr.Zero && fg == PartnerBarHwnd))
                {
                    return;
                }

                // Keep open if focus moved to any window owned by our process (context menus, tooltips, settings).
                _ = NativeMethods.GetWindowThreadProcessId(fg, out uint fgPid);
                if (fgPid == (uint)Environment.ProcessId)
                {
                    return;
                }

                // Clicking the taskbar right beside the search pill must never accidentally kill the chat.
                string fgClass = NativeMethods.GetWindowClassName(fg);
                if (fgClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                {
                    return;
                }

                HideAndCancel();
            });
            await innerTask;
        }
        catch
        {
            // Ignore shutdown/dispatcher cancellation races.
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        CheckDismissIfOutsideFocus();
    }

    private void PrepareForPrompt(string prompt)
    {
        _currentPrompt = prompt;
        _responseBuilder.Clear();
        _renderDirty = false;
        _streamRenderTimer.Stop();

        if (_completedTurns.Count == 0)
        {
            PromptChipText.Text = prompt;
            PromptChipBorder.Visibility = Visibility.Visible;
            ResponseViewer.Document = null;
        }
        else
        {
            PromptChipBorder.Visibility = Visibility.Collapsed;
            RenderConversationDocument(autoScrollIfNearBottom: false);
        }

        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;

        CopyButton.IsEnabled = _completedTurns.Count > 0;
        StopButton.Visibility = Visibility.Visible;
        ResponseMetaText.Visibility = Visibility.Collapsed;
        _baseLoadingLabel = "Yanıt hazırlanıyor...";
        LoadingStatusText.Text = _baseLoadingLabel;
        _turnStopwatch.Restart();
        _elapsedTimer.Start();
        StartLoadingIndicator();
        ResponseScrollViewer.ScrollToEnd();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ResponseScrollViewer.ScrollToEnd());
    }

    private async Task SendToAgyAsync(string prompt)
    {
        long generation = Interlocked.Increment(ref _requestGeneration);
        var cts = new CancellationTokenSource();
        // Capture value-type token so trailing Dispatcher.BeginInvoke callbacks never touch disposed cts.
        CancellationToken token = cts.Token;
        _streamCts = cts;

        AiProvider provider = _currentProvider;
        string model = _currentModel;
        string exePath = _currentExePath;
        string? conversationId = _conversationId;
        bool receivedFirstDelta = false;

        try
        {
            AgyStreamChunk result = await _agyService.StreamProviderPromptAsync(
                provider,
                prompt,
                model,
                conversationId,
                exePath,
                delta =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (generation != _requestGeneration || token.IsCancellationRequested)
                        {
                            return;
                        }

                        if (!receivedFirstDelta)
                        {
                            receivedFirstDelta = true;
                            StopLoadingIndicator();
                            CopyButton.IsEnabled = true;
                        }

                        _responseBuilder.Append(delta);
                        _renderDirty = true;
                        if (!_streamRenderTimer.IsEnabled)
                        {
                            _streamRenderTimer.Start();
                        }
                    });
                },
                id =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (generation == _requestGeneration && !token.IsCancellationRequested)
                        {
                            _conversationId = id;
                        }
                    });
                },
                status =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (generation == _requestGeneration && !token.IsCancellationRequested && !string.IsNullOrWhiteSpace(status))
                        {
                            _baseLoadingLabel = status;
                            LoadingStatusText.Text = status;
                        }
                    });
                },
                token);

            if (generation != _requestGeneration || token.IsCancellationRequested)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.ConversationId))
            {
                _conversationId = result.ConversationId;
            }

            StopLoadingIndicator();
            StopButton.Visibility = Visibility.Collapsed;
            _streamRenderTimer.Stop();
            _elapsedTimer.Stop();
            _turnStopwatch.Stop();
            _renderDirty = false;

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                if (_responseBuilder.Length > 0)
                {
                    RenderConversationDocument(autoScrollIfNearBottom: true);
                }

                ShowError(result.ErrorMessage);
                return;
            }

            if (_responseBuilder.Length == 0 && !string.IsNullOrEmpty(result.FinalResponse))
            {
                _responseBuilder.Append(result.FinalResponse);
            }

            RenderConversationDocument(autoScrollIfNearBottom: true);
            UpdateResponseMetaBadge();
            CopyButton.IsEnabled = _responseBuilder.Length > 0 || _completedTurns.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // Intentional cancellation via Stop, New Chat, Escape, outside click, or new prompt.
        }
        catch (Exception ex)
        {
            if (generation == _requestGeneration && !token.IsCancellationRequested)
            {
                StopLoadingIndicator();
                StopButton.Visibility = Visibility.Collapsed;
                _streamRenderTimer.Stop();
                _elapsedTimer.Stop();
                _turnStopwatch.Stop();
                ShowError($"Yanıt alınırken hata oluştu: {ex.Message}");
            }
        }
        finally
        {
            if (ReferenceEquals(_streamCts, cts))
            {
                _streamCts = null;
            }

            cts.Dispose();
        }
    }

    private void RenderConversationDocument(bool autoScrollIfNearBottom)
    {
        bool shouldScroll = autoScrollIfNearBottom && IsScrollNearBottom();

        var turns = new List<ConversationTurn>(_completedTurns.Count + 1);
        turns.AddRange(_completedTurns);
        if (!string.IsNullOrWhiteSpace(_currentPrompt) || _responseBuilder.Length > 0)
        {
            turns.Add(new ConversationTurn(_currentPrompt, _responseBuilder.ToString()));
        }

        PromptChipBorder.Visibility = turns.Count <= 1 && !string.IsNullOrWhiteSpace(_currentPrompt)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ResponseViewer.Document = MarkdownFlowDocumentBuilder.BuildConversationDocument(turns, _theme);

        if (shouldScroll)
        {
            ResponseScrollViewer.ScrollToEnd();
        }
    }

    private void ApplyAnchorPosition(TaskbarSnapshot? snapshot, int gapPx, PixelRect? liveBarRect, bool anchorAboveBar)
    {
        if (_wasManuallyDragged)
        {
            return;
        }

        double widthDip = ActualWidth > 1 ? ActualWidth : Width;
        double heightDip = ActualHeight > 1
            ? ActualHeight
            : Math.Clamp(DesiredSize.Height > 1 ? DesiredSize.Height : 220, 120, MaxHeight);

        if (snapshot is null)
        {
            Rect workArea = SystemParameters.WorkArea;
            Left = anchorAboveBar
                ? Math.Max(workArea.Left + 8, workArea.Left + 16)
                : workArea.Left + Math.Max(8, (workArea.Width - widthDip) / 2.0);
            Top = anchorAboveBar
                ? Math.Max(workArea.Top + 8, workArea.Bottom - heightDip - gapPx)
                : workArea.Top + Math.Max(8, (workArea.Height - heightDip) / 2.0);
            return;
        }

        double dpiScale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int overlayWidthPx = (int)Math.Round(widthDip * dpiScale);
        int overlayHeightPx = (int)Math.Round(heightDip * dpiScale);

        // Keep horizontal position rock-steady above the base taskbar slot so typing/expanding never slides the chat card.
        PixelRect baseBar = snapshot.BarRect;
        int effectiveTopPx = liveBarRect is { IsEmpty: false }
            ? Math.Min(snapshot.TaskbarRect.Top, liveBarRect.Value.Top)
            : Math.Min(snapshot.TaskbarRect.Top, baseBar.Top);
        var effectiveTaskbar = new PixelRect(
            snapshot.TaskbarRect.Left,
            effectiveTopPx,
            snapshot.TaskbarRect.Right,
            snapshot.TaskbarRect.Bottom);

        PixelRect targetPx = OverlayLayoutCalculator.ComputeOverlayPosition(
            baseBar,
            effectiveTaskbar,
            snapshot.WorkArea,
            overlayWidthPx,
            overlayHeightPx,
            gapPx,
            anchorAboveBar);

        var (leftDip, topDip, _, _) = OverlayLayoutCalculator.PixelsToDips(targetPx, dpiScale);
        Left = leftDip;
        Top = topDip;
    }

    private void OnPopupSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Visibility == Visibility.Visible && Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 0.5)
        {
            ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride, _anchorAboveBar);
        }
    }

    private void PlayEntranceAnimation()
    {
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        // Set base local values to the final visible state so stripping animation clocks later never snaps Opacity back to 0.
        RootCard.Opacity = 1.0;
        CardSlideTransform.Y = 0.0;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(185))
        {
            EasingFunction = easing
        };

        var slideUp = new DoubleAnimation(18.0, 0.0, TimeSpan.FromMilliseconds(210))
        {
            EasingFunction = easing
        };

        RootCard.BeginAnimation(OpacityProperty, fadeIn);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    private void OnResponseViewerPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        // Forward wheel scrolling from FlowDocumentScrollViewer to the outer ResponseScrollViewer.
        if (!e.Handled)
        {
            double nextOffset = ResponseScrollViewer.VerticalOffset - (e.Delta * 0.6);
            ResponseScrollViewer.ScrollToVerticalOffset(Math.Clamp(nextOffset, 0, ResponseScrollViewer.ScrollableHeight));
            e.Handled = true;
        }
    }

    private void StartLoadingIndicator()
    {
        LoadingPanel.Visibility = Visibility.Visible;
        if (!_isLoadingAnimationRunning && _loadingStoryboard is not null)
        {
            _loadingStoryboard.Begin(this, isControllable: true);
            _isLoadingAnimationRunning = true;
        }
    }

    private void StopLoadingIndicator()
    {
        LoadingPanel.Visibility = Visibility.Collapsed;
        if (_isLoadingAnimationRunning && _loadingStoryboard is not null)
        {
            _loadingStoryboard.Stop(this);
            _isLoadingAnimationRunning = false;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
        ResponseScrollViewer.ScrollToEnd();
    }

    private bool IsScrollNearBottom()
    {
        double remaining = ResponseScrollViewer.ExtentHeight
            - ResponseScrollViewer.ViewportHeight
            - ResponseScrollViewer.VerticalOffset;
        return remaining <= 48.0;
    }

    private void CancelActiveStream()
    {
        Interlocked.Increment(ref _requestGeneration);

        CancellationTokenSource? cts = _streamCts;
        _streamCts = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed by completing task.
        }
    }

    private void ResetCopyFeedback()
    {
        _copyResetTimer.Stop();
        CopyButton.Content = "Kopyala";
    }

    private void UpdateProviderLogo()
    {
        try
        {
            string uri = AiProviderMetadata.LogoPackUri(_currentProvider, _theme.IsDark);
            ProviderLogoImage.Source = LogoCache.GetOrAdd(uri, static key =>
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
            // Keep existing logo if pack URI fails.
        }
    }

    private void ApplyProviderAccent()
    {
        Color accent = AiProviderMetadata.AccentColor(_currentProvider, _theme.IsDark);
        Resources["AccentBrush"] = CreateFrozenBrush(0xFF, accent.R, accent.G, accent.B);
        ModelBadgeBorder.Background = CreateFrozenBrush((byte)(_theme.IsDark ? 0x26 : 0x1A), accent.R, accent.G, accent.B);
        ModelBadgeBorder.BorderBrush = CreateFrozenBrush((byte)(_theme.IsDark ? 0x48 : 0x44), accent.R, accent.G, accent.B);
        FollowUpTextBox.SelectionBrush = CreateFrozenBrush(0x66, accent.R, accent.G, accent.B);
    }

    private void UpdateFollowUpBorderAccent()
    {
        if (FollowUpTextBox.IsKeyboardFocusWithin)
        {
            Color accent = AiProviderMetadata.AccentColor(_currentProvider, _theme.IsDark);
            FollowUpInputBorder.BorderBrush = CreateFrozenBrush((byte)(_theme.IsDark ? 0x99 : 0xA8), accent.R, accent.G, accent.B);
        }
        else
        {
            FollowUpInputBorder.BorderBrush = _theme.PopupChipBorder;
        }
    }

    private void UpdateResponseMetaBadge()
    {
        double elapsedSec = _turnStopwatch.Elapsed.TotalSeconds;
        int totalTurns = _completedTurns.Count + (_responseBuilder.Length > 0 ? 1 : 0);
        if (totalTurns <= 0 && elapsedSec <= 0)
        {
            ResponseMetaText.Visibility = Visibility.Collapsed;
            return;
        }

        ResponseMetaText.Text = totalTurns > 1
            ? string.Create(CultureInfo.InvariantCulture, $"{totalTurns} tur • {elapsedSec:0.0} sn")
            : string.Create(CultureInfo.InvariantCulture, $"{elapsedSec:0.0} sn");
        ResponseMetaText.Visibility = Visibility.Visible;
    }

    private void OnFollowUpFocusChanged(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        UpdateFollowUpBorderAccent();
    }

    private void OnHeaderMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton != System.Windows.Input.MouseButton.Left ||
            e.ButtonState != System.Windows.Input.MouseButtonState.Pressed)
        {
            return;
        }

        // Ignore clicks on header buttons so button actions are never hijacked by DragMove.
        for (DependencyObject? current = e.OriginalSource as DependencyObject;
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is System.Windows.Controls.Primitives.ButtonBase)
            {
                return;
            }
        }

        try
        {
            if (!_isPinned)
            {
                _isPinned = true;
                UpdatePinVisual();
            }

            _wasManuallyDragged = true;
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Ignore if mouse button was released before DragMove started.
        }
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        OpenSettingsRequested?.Invoke();
    }

    private void UpdatePinVisual()
    {
        PinButton.Opacity = _isPinned ? 1.0 : 0.62;
        PinButton.Background = _isPinned ? _theme.PopupButtonHoverBackground : Brushes.Transparent;
        PinButton.ToolTip = _isPinned
            ? "Sabitlendi (kaldırmak için tıkla)"
            : "Pencereyi sabitle (dışarı tıklayınca kapanmasın)";
    }

    private void OnPinToggleClick(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        UpdatePinVisual();
    }

    private void OnOpenInTerminalClick(object sender, RoutedEventArgs e)
    {
        string? conversationId = _conversationId;
        string prompt = _currentPrompt;
        AiProvider provider = _currentProvider;
        string exePath = _currentExePath;

        // Release any active print stream lock before handing the session over to the interactive terminal.
        CancelActiveStream();
        StopLoadingIndicator();
        StopButton.Visibility = Visibility.Collapsed;

        TerminalLaunchResult result = _terminalLauncher.LaunchConversationInTerminal(
            provider,
            conversationId,
            prompt,
            exePath);

        if (result.Success)
        {
            if (!_isPinned)
            {
                HideAndCancel();
            }
        }
        else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            ShowError(result.ErrorMessage);
        }
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentPrompt))
        {
            return;
        }

        string retryPrompt = _currentPrompt;
        RunPromptInternal(
            _currentProvider,
            retryPrompt,
            _currentModel,
            _currentExePath,
            _lastSnapshot,
            _lastGapPx,
            _lastBarOverride,
            _anchorAboveBar,
            keepConversation: false);
    }

    private void OnOpenInGeminiClick(object sender, RoutedEventArgs e)
    {
        OpenInGeminiAppRequested?.Invoke(_currentPrompt);
    }

    private void OnNewChatClick(object sender, RoutedEventArgs e)
    {
        // Reset conversation cleanly in-place without abruptly closing the window.
        CancelActiveStream();
        StopLoadingIndicator();
        _streamRenderTimer.Stop();
        _elapsedTimer.Stop();
        _turnStopwatch.Reset();
        StopButton.Visibility = Visibility.Collapsed;
        ResponseMetaText.Visibility = Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;

        _conversationId = null;
        _currentPrompt = string.Empty;
        _responseBuilder.Clear();
        _completedTurns.Clear();
        PromptChipText.Text = "Yeni sohbet hazır — aşağıdan veya görev çubuğundan yazın";
        PromptChipBorder.Visibility = Visibility.Visible;
        ResponseViewer.Document = null;
        CopyButton.IsEnabled = false;
        FollowUpTextBox.Clear();
        FollowUpTextBox.Focus();
        System.Windows.Input.Keyboard.Focus(FollowUpTextBox);
        _suppressOutsideDismissUntilUtc = DateTime.UtcNow.AddMilliseconds(500);
    }

    private void OnFollowUpTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        bool hasText = !string.IsNullOrWhiteSpace(FollowUpTextBox.Text);
        FollowUpPlaceholderText.Visibility = string.IsNullOrEmpty(FollowUpTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        FollowUpSendButton.IsEnabled = hasText;
    }

    private void OnFollowUpPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (key == System.Windows.Input.Key.Enter)
        {
            bool shiftDown = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == System.Windows.Input.ModifierKeys.Shift;
            if (shiftDown)
            {
                int insertPos = FollowUpTextBox.SelectionStart;
                FollowUpTextBox.SelectedText = Environment.NewLine;
                FollowUpTextBox.SelectionLength = 0;
                FollowUpTextBox.CaretIndex = insertPos + Environment.NewLine.Length;
                e.Handled = true;
                return;
            }

            e.Handled = true;
            SubmitFollowUpInput();
        }
    }

    private void OnFollowUpSendClick(object sender, RoutedEventArgs e)
    {
        SubmitFollowUpInput();
    }

    private void SubmitFollowUpInput()
    {
        string text = FollowUpTextBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        FollowUpTextBox.Clear();
        bool keepConversation = !string.IsNullOrWhiteSpace(_conversationId) || _completedTurns.Count > 0 || !string.IsNullOrWhiteSpace(_currentPrompt);
        RunPromptInternal(
            _currentProvider,
            text,
            _currentModel,
            _currentExePath,
            _lastSnapshot,
            _lastGapPx,
            _lastBarOverride,
            _anchorAboveBar,
            keepConversation: keepConversation);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        HideAndCancel();
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        CancelActiveStream();
        StopLoadingIndicator();
        _streamRenderTimer.Stop();
        _elapsedTimer.Stop();
        _turnStopwatch.Stop();
        StopButton.Visibility = Visibility.Collapsed;
        if (_renderDirty)
        {
            _renderDirty = false;
            RenderConversationDocument(autoScrollIfNearBottom: false);
        }

        CopyButton.IsEnabled = _responseBuilder.Length > 0 || _completedTurns.Count > 0;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        string text = _responseBuilder.Length > 0
            ? _responseBuilder.ToString()
            : (_completedTurns.Count > 0 ? _completedTurns[^1].AssistantMarkdown : string.Empty);

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
            CopyButton.Content = "Kopyalandı ✓";
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch (ExternalException)
        {
            ShowError("Pano şu anda başka bir uygulama tarafından kullanılıyor.");
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        var modifiers = System.Windows.Input.Keyboard.Modifiers;

        if (key == System.Windows.Input.Key.C &&
            modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
        {
            e.Handled = true;
            OnCopyClick(sender, e);
            return;
        }

        if (key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;

            // First Esc clears any typed follow-up draft; if pinned while streaming, stops stream instead of wiping pinned history.
            if (!string.IsNullOrEmpty(FollowUpTextBox.Text))
            {
                FollowUpTextBox.Clear();
                return;
            }

            if (_isPinned && _streamCts is not null)
            {
                OnStopClick(sender, e);
                return;
            }

            HideAndCancel();
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HideAndCancel();
            return;
        }

        CancelActiveStream();
        StopLoadingIndicator();
        _streamRenderTimer.Stop();
        _elapsedTimer.Stop();
        _turnStopwatch.Reset();
        _copyResetTimer.Stop();
    }

    internal static string FormatShortModelName(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return "Gemini";
        }

        string trimmed = model.Trim();
        string[] parts = trimmed.Split(['-', '_', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return trimmed;
        }

        // Handle GPT / ChatGPT family cleanly: e.g. "gpt-5.1-codex-mini" -> "GPT-5.1 Mini"
        if (string.Equals(parts[0], "gpt", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2)
        {
            string version = parts[1];
            string? suffix = parts.Skip(2).LastOrDefault(p =>
                !string.Equals(p, "codex", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(p, "preview", StringComparison.OrdinalIgnoreCase));
            return suffix is not null
                ? $"GPT-{version} {Capitalize(suffix)}"
                : $"GPT-{version}";
        }

        // Handle Gemini / Claude named tiers cleanly: e.g. "gemini-4-hydrogen-low" -> "Hydrogen Low"
        var skipTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gemini", "claude", "preview", "latest", "exp"
        };

        var kept = new List<string>();
        foreach (string part in parts)
        {
            if (skipTokens.Contains(part))
            {
                continue;
            }

            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && kept.Count == 0)
            {
                continue;
            }

            kept.Add(Capitalize(part));
            if (kept.Count == 2)
            {
                break;
            }
        }

        return kept.Count > 0 ? string.Join(' ', kept) : trimmed;
    }

    private static string Capitalize(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return char.ToUpper(value[0], CultureInfo.InvariantCulture) + value[1..];
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
