namespace GeminiTaskbar.Models;

public enum YakishAiCommandKind
{
    OpenAppOrFolder,
    OpenUrl,
    CloseApp,
    RestartApp,
    WebSearch,
    MediaControl,
    SpotifySearch,
    SetVolume,
    AdjustVolume,
    SetBrightness,
    AdjustBrightness,
    SystemAction,
    WindowControl,
    PowerAction,
    SystemStatus,
    WhatsAppMessage,
    StartTimer,
    CancelTimers,
    QuickUtility,
    QuickNote,
    HelpInfo
}

public sealed record YakishAiParsedCommand(
    YakishAiCommandKind Kind,
    string Title,
    string Subtitle,
    int AutoExecuteDelayMs,
    string Target = "",
    string Argument = "",
    int? NumericValue = null,
    bool ForceFlag = false);

public sealed record YakishAiExecutionResult(
    bool Success,
    string StatusBadgeText,
    string? ErrorMessage = null,
    int DisplayDurationMs = 2000);
