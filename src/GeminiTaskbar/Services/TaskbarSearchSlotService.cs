using Microsoft.Win32;

namespace GeminiTaskbar.Services;

/// <summary>
/// Temporarily reserves Windows 11's native taskbar search box slot (SearchboxTaskbarMode = 2)
/// while GeminiTaskbar is running so pinned icons automatically shift aside without overlapping,
/// and restores the user's previous setting cleanly on exit.
/// </summary>
public sealed class TaskbarSearchSlotService : IDisposable
{
    private const string SearchRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string SearchModeValueName = "SearchboxTaskbarMode";
    private const int SearchBoxMode = 2;

    private int? _previousMode;
    private bool _modified;
    private bool _disposed;

    public void EnsureSlotReserved()
    {
        if (_disposed || _modified) return;

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SearchRegistryPath);
            if (key is null) return;

            var currentObj = key.GetValue(SearchModeValueName);
            int current = currentObj is int v ? v : 0;

            if (current != SearchBoxMode)
            {
                _previousMode = current;
                key.SetValue(SearchModeValueName, SearchBoxMode, RegistryValueKind.DWord);
                _modified = true;
            }
        }
        catch
        {
            // Non-fatal: fallback positioning next to Start button still works
        }
    }

    public void RestoreIfModified()
    {
        if (!_modified) return;
        _modified = false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SearchRegistryPath, writable: true);
            if (key is not null && _previousMode.HasValue)
            {
                key.SetValue(SearchModeValueName, _previousMode.Value, RegistryValueKind.DWord);
            }
        }
        catch
        {
            // Ignore registry errors during shutdown
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RestoreIfModified();
    }
}
