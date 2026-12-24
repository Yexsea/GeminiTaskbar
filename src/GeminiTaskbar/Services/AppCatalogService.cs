using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GeminiTaskbar.Services;

public sealed record AppCatalogEntry(
    string DisplayName,
    string LaunchTarget,
    string[] ProcessNames,
    string[] Aliases,
    bool IsFolder = false,
    bool IsUri = false);

public sealed class AppCatalogService
{
    private readonly object _lock = new();
    private List<AppCatalogEntry>? _entries;
    private DateTime _lastScanUtc = DateTime.MinValue;
    private static readonly TimeSpan RescanInterval = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "geminitaskbar",
        "csrss",
        "wininit",
        "winlogon",
        "services",
        "lsass",
        "smss",
        "svchost",
        "dwm",
        "fontdrvhost",
        "system",
        "idle",
        "registry",
        "sihost",
        "taskhostw",
        "runtimebroker",
        "shellexperiencehost",
        "startmenuexperiencehost",
        "searchhost",
        "textinputhost"
    };

    public static bool IsProtectedProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return true;
        }

        string normalized = processName.Trim();
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return ProtectedProcessNames.Contains(normalized);
    }

    public IReadOnlyList<AppCatalogEntry> GetEntries()
    {
        lock (_lock)
        {
            if (_entries is not null && DateTime.UtcNow - _lastScanUtc < RescanInterval)
            {
                return _entries;
            }

            _entries = BuildCatalog();
            _lastScanUtc = DateTime.UtcNow;
            return _entries;
        }
    }

    public void Refresh()
    {
        lock (_lock)
        {
            _entries = BuildCatalog();
            _lastScanUtc = DateTime.UtcNow;
        }
    }

    public AppCatalogEntry? ResolveBestMatch(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return null;
        }

        string cleaned = NormalizeSearchKey(rawQuery);
        string stripped = StripTurkishSuffixes(rawQuery);
        if (cleaned.Length == 0 && stripped.Length == 0)
        {
            return null;
        }

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cleaned.Length > 0) candidates.Add(cleaned);
        if (stripped.Length > 0) candidates.Add(stripped);

        IReadOnlyList<AppCatalogEntry> entries = GetEntries();
        AppCatalogEntry? best = null;
        int bestScore = 0;

        foreach (AppCatalogEntry entry in entries)
        {
            int score = ScoreEntry(entry, candidates);
            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
            }
        }

        return bestScore >= 70 ? best : null;
    }

    public static string StripTurkishSuffixes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string text = raw.Trim();
        int apostropheIdx = text.IndexOfAny(['\'', '’']);
        if (apostropheIdx > 0)
        {
            text = text[..apostropheIdx];
        }

        string normalized = NormalizeSearchKey(text);
        if (normalized.Length <= 3)
        {
            return normalized;
        }

        string[] pluralBaseRoots =
        [
            "indirilenler", "belgeler", "resimler", "videolar",
            "muzikler", "ayarlar", "fotograflar"
        ];

        string[] suffixes =
        [
            "lari", "leri", "lardan", "lerden", "lara", "lere",
            "ndan", "nden", "dan", "den", "tan", "ten",
            "nin", "nun", "nün", "nın",
            "ni", "nı", "nu", "nü",
            "yi", "yı", "yu", "yü",
            "ya", "ye",
            "in", "ın", "un", "ün",
            "da", "de", "ta", "te",
            "i", "ı", "u", "ü",
            "a", "e"
        ];

        // Only strip trailing vowel/case suffix when there is no apostrophe and result stays meaningful.
        if (apostropheIdx < 0)
        {
            if (IsCommonExactWord(normalized))
            {
                return normalized;
            }

            foreach (string pluralRoot in pluralBaseRoots)
            {
                if (normalized.Length > pluralRoot.Length &&
                    normalized.StartsWith(pluralRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return pluralRoot;
                }
            }

            foreach (string suffix in suffixes)
            {
                if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                    normalized.Length - suffix.Length >= 3)
                {
                    return normalized[..^suffix.Length];
                }
            }
        }

        return normalized;
    }

    public static string NormalizeSearchKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;

        foreach (char c in text.Trim())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(FoldTurkishChar(char.ToLowerInvariant(c)));
                prevSpace = false;
            }
            else if (char.IsWhiteSpace(c) || c is '-' or '_' or '.')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
        }

        return sb.ToString().Trim();
    }

    private static char FoldTurkishChar(char c) => c switch
    {
        'ı' => 'i',
        'ğ' => 'g',
        'ü' => 'u',
        'ş' => 's',
        'ö' => 'o',
        'ç' => 'c',
        _ => c
    };

    private static bool IsCommonExactWord(string word) => word is
        "chrome" or "vscode" or "vs code" or "code" or "brave" or "opera" or "edge" or
        "msedge" or "office" or "onedrive" or "skype" or "claude" or "youtube" or "google" or
        "figma" or "canva" or "obsidian" or "notion" or "vlc" or "obs" or "steam" or "arena" or
        "camera" or "kamera" or "hesap" or "dosya" or "pasta" or "indirilenler" or "belgeler" or
        "resimler" or "videolar" or "muzikler" or "ayarlar" or "fotograflar" or "hesap makinesi";

    private static int ScoreEntry(AppCatalogEntry entry, HashSet<string> queries)
    {
        int best = 0;
        string displayKey = NormalizeSearchKey(entry.DisplayName);

        foreach (string q in queries)
        {
            if (string.Equals(displayKey, q, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 100);
                continue;
            }

            foreach (string alias in entry.Aliases)
            {
                string aliasKey = NormalizeSearchKey(alias);
                if (string.Equals(aliasKey, q, StringComparison.OrdinalIgnoreCase))
                {
                    best = Math.Max(best, 98);
                }
                else if (q.Length >= 3 && aliasKey.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                {
                    best = Math.Max(best, 85);
                }
            }

            if (q.Length >= 3 && displayKey.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 82);
            }
            else if (q.Length >= 4 && displayKey.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 72);
            }
        }

        return best;
    }

    private static List<AppCatalogEntry> BuildCatalog()
    {
        var result = new List<AppCatalogEntry>(GetBuiltInEntries());
        var seenNames = new HashSet<string>(
            result.Select(e => NormalizeSearchKey(e.DisplayName)),
            StringComparer.OrdinalIgnoreCase);

        ScanStartMenuFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            result,
            seenNames);
        ScanStartMenuFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            result,
            seenNames);
        ScanAppPathsRegistry(Registry.LocalMachine, result, seenNames);
        ScanAppPathsRegistry(Registry.CurrentUser, result, seenNames);

        return result;
    }

    private static void ScanStartMenuFolder(
        string folderPath,
        List<AppCatalogEntry> result,
        HashSet<string> seenNames)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        try
        {
            foreach (string lnk in Directory.EnumerateFiles(folderPath, "*.lnk", SearchOption.AllDirectories))
            {
                string name = Path.GetFileNameWithoutExtension(lnk).Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;

                string lower = name.ToLowerInvariant();
                if (lower.Contains("uninstall") || lower.Contains("kaldır") || lower.Contains("kaldir") || lower.Contains("readme"))
                {
                    continue;
                }

                string key = NormalizeSearchKey(name);
                if (key.Length == 0 || !seenNames.Add(key))
                {
                    continue;
                }

                result.Add(new AppCatalogEntry(
                    DisplayName: name,
                    LaunchTarget: lnk,
                    ProcessNames: [key.Replace(" ", string.Empty)],
                    Aliases: [name]));
            }
        }
        catch
        {
            // Ignore inaccessible Start Menu directories.
        }
    }

    private static void ScanAppPathsRegistry(
        RegistryKey rootKey,
        List<AppCatalogEntry> result,
        HashSet<string> seenNames)
    {
        const string subKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
        try
        {
            using RegistryKey? baseKey = rootKey.OpenSubKey(subKeyPath);
            if (baseKey is null) return;

            foreach (string subName in baseKey.GetSubKeyNames())
            {
                using RegistryKey? appKey = baseKey.OpenSubKey(subName);
                string? exePath = appKey?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(exePath)) continue;

                exePath = exePath.Trim().Trim('"');
                if (!File.Exists(exePath)) continue;

                string display = Path.GetFileNameWithoutExtension(subName).Trim();
                string key = NormalizeSearchKey(display);
                if (key.Length < 2 || !seenNames.Add(key)) continue;

                result.Add(new AppCatalogEntry(
                    DisplayName: display,
                    LaunchTarget: exePath,
                    ProcessNames: [Path.GetFileNameWithoutExtension(exePath)],
                    Aliases: [display]));
            }
        }
        catch
        {
            // Ignore registry access restrictions.
        }
    }

    private static AppCatalogEntry[] GetBuiltInEntries()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string downloads = Path.Combine(userProfile, "Downloads");
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string temp = Path.GetTempPath();

        return
        [
            new("Google Chrome", "chrome.exe", ["chrome"], ["chrome", "google chrome", "krom", "crome", "tarayici"]),
            new("Microsoft Edge", "msedge.exe", ["msedge"], ["edge", "msedge", "microsoft edge"]),
            new("Firefox", "firefox.exe", ["firefox"], ["firefox", "mozilla", "tilki"]),
            new("Brave", "brave.exe", ["brave"], ["brave"]),
            new("Opera", "opera.exe", ["opera"], ["opera", "opera gx"]),
            new("Spotify", "spotify:", ["spotify"], ["spotify", "spoti", "spotifi", "spoty", "muzik"], IsUri: true),
            new("Discord", "discord:", ["discord"], ["discord", "dc", "discor"], IsUri: true),
            new("WhatsApp", "whatsapp:", ["whatsapp", "whatsapp.root"], ["whatsapp", "wp", "whatsap", "vatsap", "watsap"], IsUri: true),
            new("Telegram", "tg:", ["telegram"], ["telegram", "tg", "telgram"], IsUri: true),
            new("Visual Studio Code", "code", ["code"], ["vscode", "vs code", "code", "visual studio code", "vsc", "vs"]),
            new("Visual Studio", "devenv.exe", ["devenv"], ["visual studio", "devenv"]),
            new("Windows Terminal", "wt.exe", ["windowsterminal", "wt"], ["terminal", "wt", "windows terminal", "konsol"]),
            new("PowerShell", "powershell.exe", ["powershell", "pwsh"], ["powershell", "pwsh", "ps"]),
            new("CMD", "cmd.exe", ["cmd"], ["cmd", "komut istemi"]),
            new("Not Defteri", "notepad.exe", ["notepad"], ["notepad", "not defteri", "not", "metin belgesi"]),
            new("Hesap Makinesi", "calc.exe", ["calculatorapp", "calc"], ["calc", "calculator", "hesap makinesi", "hesapmakinesi", "hesap"]),
            new("Görev Yöneticisi", "taskmgr.exe", ["taskmgr"], ["taskmgr", "task manager", "gorev yoneticisi", "task"]),
            new("Ayarlar", "ms-settings:", ["systemsettings"], ["settings", "ayarlar", "windows ayarlar"], IsUri: true),
            new("Paint", "mspaint.exe", ["mspaint"], ["paint", "mspaint", "resim ciz"]),
            new("Dosya Gezgini", "explorer.exe", [], ["explorer", "dosya gezgini", "gezgini", "bilgisayarim", "klasor"]),
            new("Denetim Masası", "control.exe", [], ["control", "denetim masasi"]),
            new("Aygıt Yöneticisi", "devmgmt.msc", [], ["aygit yoneticisi", "device manager", "devmgmt"]),
            new("Hizmetler", "services.msc", [], ["hizmetler", "services"]),
            new("Kayıt Defteri", "regedit.exe", [], ["regedit", "kayit defteri"]),
            new("Disk Temizleme", "cleanmgr.exe", [], ["disk temizleme", "cleanmgr"]),
            new("Snipping Tool", "ms-screenclip:", ["snippingtool"], ["ekran alintisi", "snipping tool", "snip"], IsUri: true),
            new("Steam", "steam:", ["steam"], ["steam", "stim"], IsUri: true),
            new("Epic Games", "com.epicgames.launcher:", ["epicgameslauncher"], ["epic", "epic games"], IsUri: true),
            new("Obsidian", "obsidian:", ["obsidian"], ["obsidian"], IsUri: true),
            new("Notion", "notion:", ["notion"], ["notion"], IsUri: true),
            new("VLC", "vlc.exe", ["vlc"], ["vlc"]),
            new("OBS Studio", "obs64.exe", ["obs64", "obs"], ["obs", "obs studio"]),
            new("Word", "winword.exe", ["winword"], ["word", "microsoft word"]),
            new("Excel", "excel.exe", ["excel"], ["excel", "microsoft excel"]),
            new("PowerPoint", "powerpnt.exe", ["powerpnt"], ["powerpoint", "ppt"]),
            new("İndirilenler", downloads, [], ["indirilenler", "downloads", "indirilenler klasoru", "indirilen"], IsFolder: true),
            new("Masaüstü", desktop, [], ["masaustu", "desktop"], IsFolder: true),
            new("Belgeler", documents, [], ["belgeler", "documents", "belgelerim"], IsFolder: true),
            new("Resimler", pictures, [], ["resimler", "pictures", "fotograflar"], IsFolder: true),
            new("Videolar", videos, [], ["videolar", "videos"], IsFolder: true),
            new("Müzikler", music, [], ["muzikler", "music"], IsFolder: true),
            new("AppData", appData, [], ["appdata", "localappdata"], IsFolder: true),
            new("Temp", temp, [], ["temp", "gecici dosyalar"], IsFolder: true),
            new("Çöp Kutusu", "shell:RecycleBinFolder", [], ["cop kutusu", "recycle bin", "geri donusum", "cop"], IsFolder: true)
        ];
    }
}
