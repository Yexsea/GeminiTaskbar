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
    private readonly AgyClientService _agyService;
    private readonly StringBuilder _responseBuilder = new();
    private readonly DispatcherTimer _copyResetTimer;
    private readonly Storyboard? _loadingStoryboard;

    private CancellationTokenSource? _streamCts;
    private TaskbarSnapshot? _lastSnapshot;
    private PixelRect? _lastBarOverride;
    private int _lastGapPx = 8;
    private long _requestGeneration;
    private long _visibilityGeneration;
    private bool _isHiding;
    private DateTime _suppressOutsideDismissUntilUtc = DateTime.MinValue;
    private string? _conversationId;
    private string _currentPrompt = string.Empty;
    private AiProvider _currentProvider = AiProvider.Gemini;
    private string _currentModel = "gemini-4-hydrogen-low";
    private string _currentExePath = "agy";
    private bool _isLoadingAnimationRunning;

    public IntPtr WindowHandle { get; private set; }
    public IntPtr PartnerBarHwnd { get; set; }
    public AiProvider CurrentProvider => _currentProvider;
    public bool HasActiveConversation => Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(_conversationId);

    public event Action<string>? OpenInGeminiAppRequested;
    public event Action? NewChatRequested;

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

        SizeChanged += OnPopupSizeChanged;
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;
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

    public void PositionAboveBar(TaskbarSnapshot? snapshot, int gapPx, PixelRect? liveBarRect = null)
    {
        _lastSnapshot = snapshot;
        _lastBarOverride = liveBarRect;
        _lastGapPx = Math.Max(0, gapPx);
        ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride);
    }

    public void StartPrompt(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect = null)
    {
        RunPromptInternal(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, keepConversation: false);
    }

    public void ContinuePrompt(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect = null)
    {
        bool sameProvider = provider == _currentProvider;
        RunPromptInternal(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, keepConversation: sameProvider);
    }

    private void RunPromptInternal(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect,
        bool keepConversation)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        CancelActiveStream();

        _currentProvider = provider;
        _currentModel = string.IsNullOrWhiteSpace(model) ? "gemini-4-hydrogen-low" : model.Trim();
        _currentExePath = string.IsNullOrWhiteSpace(exePath) ? "agy" : exePath.Trim();

        if (!keepConversation)
        {
            _conversationId = null;
        }

        HeaderTitleText.Text = AiProviderMetadata.DisplayName(_currentProvider);
        ModelBadgeText.Text = FormatShortModelName(_currentModel);
        OpenInGeminiButton.Visibility = _currentProvider == AiProvider.Gemini ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            ProviderLogoImage.Source = new BitmapImage(new Uri(AiProviderMetadata.LogoPackUri(_currentProvider, isDarkSurface: true)));
        }
        catch
        {
            // Keep existing logo if pack URI fails
        }
        ResetCopyFeedback();

        bool wasHidden = Visibility != Visibility.Visible || _isHiding;
        _isHiding = false;
        _suppressOutsideDismissUntilUtc = DateTime.UtcNow.AddMilliseconds(500);
        long openVisGen = Interlocked.Increment(ref _visibilityGeneration);

        // Cancel any in-flight close animation immediately
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        if (wasHidden)
        {
            RootCard.Opacity = 0;
            CardSlideTransform.Y = 18;
        }

        PrepareForPrompt(prompt.Trim());
        UpdateLayout();
        PositionAboveBar(snapshot, gapPx, liveBarRect);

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

                ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride);
                PlayEntranceAnimation();
            });
        }
        else
        {
            ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride);
        }

        Activate();
        _ = SendToAgyAsync(_currentPrompt);
    }

    public void HideAndCancel()
    {
        // Always cancel active CLI process immediately at t=0 so zero tokens are wasted
        CancelActiveStream();
        StopLoadingIndicator();
        _copyResetTimer.Stop();
        CopyButton.Content = "Kopyala";
        StopButton.Visibility = Visibility.Collapsed;

        _conversationId = null;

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
        PromptChipText.Text = string.Empty;
        ResponseTextBox.Clear();
        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        RootCard.Opacity = 0;
        CardSlideTransform.Y = 18;
        UpdateLayout();
    }

    public void CheckDismissIfOutsideFocus()
    {
        if (Visibility != Visibility.Visible || _isHiding) return;
        if (DateTime.UtcNow < _suppressOutsideDismissUntilUtc) return;

        _ = Task.Delay(50).ContinueWith(_ =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (Visibility != Visibility.Visible || _isHiding) return;
                if (DateTime.UtcNow < _suppressOutsideDismissUntilUtc) return;
                if (IsActive) return;

                if (WindowHandle == IntPtr.Zero)
                {
                    WindowHandle = new WindowInteropHelper(this).Handle;
                }

                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg != WindowHandle && (PartnerBarHwnd == IntPtr.Zero || fg != PartnerBarHwnd))
                {
                    HideAndCancel();
                }
            });
        });
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        CheckDismissIfOutsideFocus();
    }

    private void PrepareForPrompt(string prompt)
    {
        _currentPrompt = prompt;
        _responseBuilder.Clear();

        PromptChipText.Text = prompt;
        PromptChipBorder.Visibility = Visibility.Visible;

        ResponseTextBox.Clear();
        ErrorBanner.Visibility = Visibility.Collapsed;
        ErrorText.Text = string.Empty;

        CopyButton.IsEnabled = false;
        StopButton.Visibility = Visibility.Visible;
        StartLoadingIndicator();
        ResponseScrollViewer.ScrollToHome();
    }

    private async Task SendToAgyAsync(string prompt)
    {
        long generation = Interlocked.Increment(ref _requestGeneration);
        var cts = new CancellationTokenSource();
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
                        if (generation != _requestGeneration || cts.IsCancellationRequested)
                        {
                            return;
                        }

                        if (!receivedFirstDelta)
                        {
                            receivedFirstDelta = true;
                            StopLoadingIndicator();
                            CopyButton.IsEnabled = true;
                        }

                        bool shouldAutoScroll = IsScrollNearBottom();
                        _responseBuilder.Append(delta);
                        ResponseTextBox.Text = _responseBuilder.ToString();

                        if (shouldAutoScroll)
                        {
                            ResponseScrollViewer.ScrollToEnd();
                        }
                    });
                },
                id =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (generation == _requestGeneration && !cts.IsCancellationRequested)
                        {
                            _conversationId = id;
                        }
                    });
                },
                cts.Token);

            if (generation != _requestGeneration || cts.IsCancellationRequested)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.ConversationId))
            {
                _conversationId = result.ConversationId;
            }

            StopLoadingIndicator();
            StopButton.Visibility = Visibility.Collapsed;

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                ShowError(result.ErrorMessage);
                return;
            }

            if (_responseBuilder.Length == 0 && !string.IsNullOrEmpty(result.FinalResponse))
            {
                _responseBuilder.Append(result.FinalResponse);
                ResponseTextBox.Text = result.FinalResponse;
                CopyButton.IsEnabled = true;
                ResponseScrollViewer.ScrollToEnd();
            }
            else
            {
                CopyButton.IsEnabled = _responseBuilder.Length > 0;
            }
        }
        catch (OperationCanceledException)
        {
            // Intentional cancellation via Stop, New Chat, Escape, outside click, or new prompt.
        }
        catch (Exception ex)
        {
            if (generation == _requestGeneration && !cts.IsCancellationRequested)
            {
                StopLoadingIndicator();
                StopButton.Visibility = Visibility.Collapsed;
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

    private void ApplyAnchorPosition(TaskbarSnapshot? snapshot, int gapPx, PixelRect? liveBarRect)
    {
        double widthDip = ActualWidth > 1 ? ActualWidth : Width;
        double heightDip = ActualHeight > 1
            ? ActualHeight
            : Math.Clamp(DesiredSize.Height > 1 ? DesiredSize.Height : 200, 110, MaxHeight);

        if (snapshot is null)
        {
            Rect workArea = SystemParameters.WorkArea;
            Left = Math.Max(workArea.Left + 8, workArea.Left + 16);
            Top = Math.Max(workArea.Top + 8, workArea.Bottom - heightDip - gapPx);
            return;
        }

        double dpiScale = snapshot.DpiScale > 0.1 ? snapshot.DpiScale : 1.0;
        int overlayWidthPx = (int)Math.Round(widthDip * dpiScale);
        int overlayHeightPx = (int)Math.Round(heightDip * dpiScale);

        PixelRect anchorBar = liveBarRect is { IsEmpty: false } ? liveBarRect.Value : snapshot.BarRect;
        int anchorTopPx = Math.Min(snapshot.TaskbarRect.Top, anchorBar.Top);
        var effectiveTaskbar = new PixelRect(
            snapshot.TaskbarRect.Left,
            anchorTopPx,
            snapshot.TaskbarRect.Right,
            snapshot.TaskbarRect.Bottom);

        PixelRect targetPx = OverlayLayoutCalculator.ComputeOverlayPosition(
            anchorBar,
            effectiveTaskbar,
            snapshot.WorkArea,
            overlayWidthPx,
            overlayHeightPx,
            gapPx);

        var (leftDip, topDip, _, _) = OverlayLayoutCalculator.PixelsToDips(targetPx, dpiScale);
        Left = leftDip;
        Top = topDip;
    }

    private void OnPopupSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Visibility == Visibility.Visible && Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 0.5)
        {
            ApplyAnchorPosition(_lastSnapshot, _lastGapPx, _lastBarOverride);
        }
    }

    private void PlayEntranceAnimation()
    {
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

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
        return remaining <= 40.0;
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

    private void OnOpenInGeminiClick(object sender, RoutedEventArgs e)
    {
        OpenInGeminiAppRequested?.Invoke(_currentPrompt);
    }

    private void OnNewChatClick(object sender, RoutedEventArgs e)
    {
        HideAndCancel();
        NewChatRequested?.Invoke();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        HideAndCancel();
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        CancelActiveStream();
        StopLoadingIndicator();
        StopButton.Visibility = Visibility.Collapsed;
        CopyButton.IsEnabled = _responseBuilder.Length > 0;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        string text = _responseBuilder.Length > 0
            ? _responseBuilder.ToString()
            : ResponseTextBox.Text;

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
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            HideAndCancel();
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CancelActiveStream();
        StopLoadingIndicator();
        _copyResetTimer.Stop();
    }

    private static string FormatShortModelName(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return "Gemini";
        }

        var skipTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gemini", "low", "medium", "high", "xhigh", "preview", "latest", "exp"
        };

        string[] parts = model.Trim().Split(['-', '_', ' '], StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            if (skipTokens.Contains(part))
            {
                continue;
            }

            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                continue;
            }

            return char.ToUpper(part[0], CultureInfo.InvariantCulture) + part[1..];
        }

        return model.Trim();
    }
}
