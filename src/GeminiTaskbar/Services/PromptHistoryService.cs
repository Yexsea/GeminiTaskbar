namespace GeminiTaskbar.Services;

/// <summary>
/// In-memory session prompt history (Up/Down arrow navigation in the taskbar bar)
/// preserving the user's current unsent draft when browsing past prompts.
/// </summary>
public sealed class PromptHistoryService
{
    private readonly int _maxEntries;
    private readonly List<string> _entries = [];
    private int _cursor = -1;
    private string _savedDraft = string.Empty;

    public int Count => _entries.Count;

    public PromptHistoryService(int maxEntries = 30)
    {
        _maxEntries = Math.Max(1, maxEntries);
    }

    public void Add(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        string trimmed = prompt.Trim();
        if (_entries.Count > 0 && string.Equals(_entries[^1], trimmed, StringComparison.Ordinal))
        {
            ResetNavigation();
            return;
        }

        _entries.Add(trimmed);
        if (_entries.Count > _maxEntries)
        {
            _entries.RemoveAt(0);
        }

        ResetNavigation();
    }

    public bool TryNavigatePrevious(string currentText, out string nextText)
    {
        nextText = currentText;
        if (_entries.Count == 0)
        {
            return false;
        }

        if (_cursor == -1)
        {
            _savedDraft = currentText ?? string.Empty;
            _cursor = _entries.Count - 1;
        }
        else if (_cursor > 0)
        {
            _cursor--;
        }
        else
        {
            return false;
        }

        nextText = _entries[_cursor];
        return true;
    }

    public bool TryNavigateNext(string currentText, out string nextText)
    {
        nextText = currentText;
        if (_cursor == -1)
        {
            return false;
        }

        if (_cursor < _entries.Count - 1)
        {
            _cursor++;
            nextText = _entries[_cursor];
            return true;
        }

        _cursor = -1;
        nextText = _savedDraft;
        _savedDraft = string.Empty;
        return true;
    }

    public void ResetNavigation()
    {
        _cursor = -1;
        _savedDraft = string.Empty;
    }
}
