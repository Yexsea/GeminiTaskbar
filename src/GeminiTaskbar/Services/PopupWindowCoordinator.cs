using System.Windows;
using System.Windows.Threading;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

/// <summary>
/// Manages lazy creation, theme/provider synchronization, live bar-bound anchoring,
/// and clean teardown of QuickAnswerWindow, PreviewBubbleWindow, and MultilineInputWindow.
/// </summary>
internal sealed class PopupWindowCoordinator
{
    private readonly AgyClientService _agyService;
    private readonly Dispatcher _dispatcher;

    private IntPtr _partnerBarHwnd;
    private BarThemePalette _theme;
    private AiProvider _provider = AiProvider.Gemini;

    private QuickAnswerWindow? _quickAnswer;
    private PreviewBubbleWindow? _previewBubble;
    private QuickPreviewResult? _lastPreviewResult;
    private MultilineInputWindow? _multilineWindow;

    public event Action<string>? OpenInGeminiAppRequested;
    public event Action? OpenSettingsRequested;
    public event Action? FocusBarRequested;
    public event Action<bool>? QuickAnswerStateChanged;
    public event Action<string>? PreviewActionPromptRequested;
    public event Action<string, bool>? PreviewUrlActionRequested;
    public event Action<string, bool, bool>? MultilineSubmitRequested;
    public event Action<string, bool>? MultilineCancelledWithDraft;

    public bool IsQuickAnswerVisible => _quickAnswer is { Visibility: Visibility.Visible };
    public bool HasPreservedQuickAnswer => _quickAnswer is { HasPreservedConversation: true };
    public bool IsMultilineVisible => _multilineWindow is { Visibility: Visibility.Visible };

    public PopupWindowCoordinator(AgyClientService agyService, Dispatcher dispatcher, BarThemePalette initialTheme)
    {
        _agyService = agyService;
        _dispatcher = dispatcher;
        _theme = initialTheme;
    }

    public void SetPartnerBarHandle(IntPtr hwnd)
    {
        _partnerBarHwnd = hwnd;
        if (_quickAnswer is not null)
        {
            _quickAnswer.PartnerBarHwnd = hwnd;
        }
    }

    public void ApplyTheme(BarThemePalette palette)
    {
        _theme = palette;
        _quickAnswer?.ApplyTheme(palette);
        _previewBubble?.ApplyTheme(palette);
        _multilineWindow?.ApplyTheme(palette);
        _multilineWindow?.ApplyProvider(_provider, palette.IsDark);
    }

    public void ApplyProvider(AiProvider provider)
    {
        _provider = provider;
        _multilineWindow?.ApplyProvider(provider, _theme.IsDark);
    }

    public void ShowQuickAnswer(
        AiProvider provider,
        string prompt,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect,
        bool anchorAboveBar,
        string? displayPrompt = null)
    {
        QuickAnswerWindow popup = EnsureQuickAnswerWindow();
        bool continueExisting = popup.HasActiveConversation && popup.CurrentProvider == provider;

        if (continueExisting)
        {
            popup.ContinuePrompt(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, anchorAboveBar, displayPrompt);
        }
        else
        {
            popup.StartPrompt(provider, prompt, model, exePath, snapshot, gapPx, liveBarRect, anchorAboveBar, displayPrompt);
        }
    }

    public void ShowUrlQuickAnswer(
        AiProvider provider,
        string url,
        bool isTranslate,
        string model,
        string exePath,
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect,
        bool anchorAboveBar)
    {
        QuickAnswerWindow popup = EnsureQuickAnswerWindow();
        popup.StartUrlAction(provider, url, isTranslate, model, exePath, snapshot, gapPx, liveBarRect, anchorAboveBar);
    }

    public bool ReopenPreservedQuickAnswer(
        TaskbarSnapshot? snapshot,
        int gapPx,
        PixelRect? liveBarRect,
        bool anchorAboveBar)
    {
        return _quickAnswer?.ReopenPreservedConversation(snapshot, gapPx, liveBarRect, anchorAboveBar) == true;
    }

    public void ShowPreview(
        QuickPreviewResult result,
        TaskbarSnapshot? snapshot,
        int gapPx,
        bool anchorAboveBar,
        PixelRect? liveBarRect)
    {
        _lastPreviewResult = result;
        PreviewBubbleWindow bubble = EnsurePreviewBubbleWindow();
        bubble.ShowPreview(result, snapshot, gapPx, anchorAboveBar, liveBarRect);
    }

    public void HidePreview()
    {
        _lastPreviewResult = null;
        _previewBubble?.HidePreview();
    }

    public void OpenMultiline(
        string draft,
        TaskbarSnapshot? snapshot,
        int gapPx,
        bool anchorAboveBar,
        PixelRect? liveBarRect)
    {
        MultilineInputWindow multiline = EnsureMultilineWindow();
        multiline.ApplyProvider(_provider, _theme.IsDark);
        multiline.OpenWithDraft(draft, snapshot, gapPx, anchorAboveBar, liveBarRect);
    }

    public void RepositionVisiblePopups(TaskbarSnapshot snapshot, int gapPx, PixelRect liveBarRect, bool anchorAboveBar)
    {
        if (_quickAnswer is { Visibility: Visibility.Visible })
        {
            _quickAnswer.PositionAboveBar(snapshot, gapPx, liveBarRect, anchorAboveBar);
        }

        if (_previewBubble is { Visibility: Visibility.Visible } && _lastPreviewResult is not null)
        {
            _previewBubble.ShowPreview(_lastPreviewResult, snapshot, gapPx, anchorAboveBar, liveBarRect);
        }
    }

    public void CheckQuickAnswerOutsideFocus() => _quickAnswer?.CheckDismissIfOutsideFocus();

    public void HideQuickAnswer() => _quickAnswer?.HideAndCancel();

    public void CopyLatestQuickAnswer() => _quickAnswer?.CopyLatestResponse();

    public void HideAllPopups()
    {
        _lastPreviewResult = null;
        _previewBubble?.HidePreview();
        _quickAnswer?.HideAndCancel();
        if (_multilineWindow is { Visibility: Visibility.Visible })
        {
            _multilineWindow.Hide();
        }
    }

    public void ForceCloseAll()
    {
        _quickAnswer?.ForceClose();
        _previewBubble?.ForceClose();
        _multilineWindow?.ForceClose();
    }

    private QuickAnswerWindow EnsureQuickAnswerWindow()
    {
        if (_quickAnswer is not null)
        {
            return _quickAnswer;
        }

        _quickAnswer = new QuickAnswerWindow(_agyService)
        {
            PartnerBarHwnd = _partnerBarHwnd
        };
        _quickAnswer.ApplyTheme(_theme);
        _quickAnswer.OpenInGeminiAppRequested += prompt =>
            _dispatcher.BeginInvoke(() =>
            {
                _quickAnswer?.HideAndCancel();
                OpenInGeminiAppRequested?.Invoke(prompt);
            });
        _quickAnswer.OpenSettingsRequested += () =>
            _dispatcher.BeginInvoke(() => OpenSettingsRequested?.Invoke());
        _quickAnswer.FocusBarRequested += () =>
            _dispatcher.BeginInvoke(() => FocusBarRequested?.Invoke());
        _quickAnswer.ConversationStateChanged += active =>
            _dispatcher.BeginInvoke(() => QuickAnswerStateChanged?.Invoke(active));

        return _quickAnswer;
    }

    private PreviewBubbleWindow EnsurePreviewBubbleWindow()
    {
        if (_previewBubble is not null)
        {
            return _previewBubble;
        }

        _previewBubble = new PreviewBubbleWindow();
        _previewBubble.ApplyTheme(_theme);
        _previewBubble.ActionPromptSelected += prompt =>
            _dispatcher.BeginInvoke(() => PreviewActionPromptRequested?.Invoke(prompt));
        _previewBubble.UrlActionRequested += (url, isTranslate) =>
            _dispatcher.BeginInvoke(() => PreviewUrlActionRequested?.Invoke(url, isTranslate));

        return _previewBubble;
    }

    private MultilineInputWindow EnsureMultilineWindow()
    {
        if (_multilineWindow is not null)
        {
            return _multilineWindow;
        }

        _multilineWindow = new MultilineInputWindow();
        _multilineWindow.ApplyTheme(_theme);
        _multilineWindow.ApplyProvider(_provider, _theme.IsDark);
        _multilineWindow.SubmitRequested += (text, useGeminiApp, startNewChat) =>
            _dispatcher.BeginInvoke(() => MultilineSubmitRequested?.Invoke(text, useGeminiApp, startNewChat));
        _multilineWindow.CancelledWithDraft += (draft, restoreFocus) =>
            _dispatcher.BeginInvoke(() => MultilineCancelledWithDraft?.Invoke(draft, restoreFocus));

        return _multilineWindow;
    }
}
