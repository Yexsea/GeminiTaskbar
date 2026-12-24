using System;
using System.Collections.Generic;

namespace GeminiTaskbar.Services;

public enum AppContextCategory
{
    General,
    Coding,
    Browser,
    Writing,
    Spreadsheet,
    Communication,
    Media
}

public sealed class DynamicPlaceholderService
{
    // All phrases are kept concise (<= 19 chars) so they fit cleanly inside the 220px taskbar pill.
    private static readonly string[] MorningPhrases =
    [
        "Günü planlayalım",
        "Sabah özeti sor...",
        "Bugün ne üretelim?",
        "Günün ilk sorusu?",
        "Yeni bir fikir...",
        "Hızlıca planla...",
        "Güne hazır mısın?",
        "Bugünkü hedefler?"
    ];

    private static readonly string[] AfternoonPhrases =
    [
        "Aklındaki ne?",
        "Bir fikir bul...",
        "Hızlıca araştır...",
        "3 maddede özetle",
        "Karşılaştırma yap",
        "Yeni bir şey sor",
        "Pratik çözüm bul",
        "Kısaca açıkla...",
        "Hızlıca çevir..."
    ];

    private static readonly string[] EveningPhrases =
    [
        "Günü toparla...",
        "Akşam yemeği?",
        "Film veya dizi?",
        "Yarını planla...",
        "İlginç bir bilgi?",
        "Kısa mola sorusu",
        "Bugünü özetle...",
        "Sohbet başlat..."
    ];

    private static readonly string[] NightPhrases =
    [
        "Gece mesaisi mi?",
        "Gece aklında ne?",
        "Derin bir soru...",
        "Gece koduna destek",
        "Hızlı gece sorusu",
        "Gece yarısı fikri",
        "Sessizce üret...",
        "Merak ettiğin ne?"
    ];

    private static readonly string[] CodingPhrases =
    [
        "Bu hatayı çöz...",
        "Temiz kod yazdır",
        "Regex oluştur...",
        "Kodu hızlandır...",
        "Birim test yaz...",
        "SQL sorgusu yaz",
        "Mimari fikir al",
        "Fonksiyonu açıkla"
    ];

    private static readonly string[] BrowserPhrases =
    [
        "Sayfayı özetle...",
        "Hızlıca çevir...",
        "Derin araştır...",
        "İkisini kıyasla",
        "Kaynak fikri bul",
        "Kısa tanım sor..."
    ];

    private static readonly string[] WritingPhrases =
    [
        "Metni akıcılaştır",
        "E-posta taslağı",
        "Başlık öner...",
        "İmlayı düzelt...",
        "Kısa yeniden yaz",
        "İngilizceye çevir"
    ];

    private static readonly string[] SpreadsheetPhrases =
    [
        "Excel formülü yaz",
        "Veriyi analiz et",
        "Makro fikri sor",
        "Tablo yapısı öner"
    ];

    private static readonly string[] CommunicationPhrases =
    [
        "Kibar yanıt yaz",
        "Mesajı kısalt...",
        "Esprili cevap bul",
        "Toplantı özeti..."
    ];

    private static readonly string[] MediaPhrases =
    [
        "Şarkı/film öner",
        "Sözü açıkla...",
        "Çalma listesi..."
    ];

    private static readonly HashSet<string> CodingProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "devenv", "rider", "rider64", "cursor", "antigravity",
        "windowsterminal", "powershell", "cmd", "pwsh", "wt"
    };

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "arc"
    };

    private static readonly HashSet<string> WritingProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "winword", "notion", "obsidian", "notepad", "typora"
    };

    private static readonly HashSet<string> SpreadsheetProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "excel", "calc", "scalc"
    };

    private static readonly HashSet<string> CommunicationProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord", "whatsapp", "telegram", "slack", "teams", "ms-teams"
    };

    private static readonly HashSet<string> MediaProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "spotify", "vlc", "mpv"
    };

    public static AppContextCategory ClassifyProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return AppContextCategory.General;
        }

        var normalized = processName.Trim();
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        if (CodingProcesses.Contains(normalized)) return AppContextCategory.Coding;
        if (BrowserProcesses.Contains(normalized)) return AppContextCategory.Browser;
        if (WritingProcesses.Contains(normalized)) return AppContextCategory.Writing;
        if (SpreadsheetProcesses.Contains(normalized)) return AppContextCategory.Spreadsheet;
        if (CommunicationProcesses.Contains(normalized)) return AppContextCategory.Communication;
        if (MediaProcesses.Contains(normalized)) return AppContextCategory.Media;

        return AppContextCategory.General;
    }

    private static readonly string[] YakishAiPhrases =
    [
        "Chrome'u kapat...",
        "Spotify'ı aç...",
        "Sesi %30 yap...",
        "YouTube'da ara...",
        "5 dk sayaç kur...",
        "WP'den mesaj yaz",
        "İndirilenleri aç",
        "Sonraki şarkı..."
    ];

    private static readonly HashSet<string> ProviderLeadPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "Gemini'ye sor...",
        "Claude'a sor...",
        "ChatGPT'ye sor...",
        "YakishAI'a komut..."
    };

    public static IReadOnlyList<string> BuildContextualPlaceholders(
        IReadOnlyList<string>? userPlaceholders,
        DateTime localNow,
        string? activeProcessName,
        bool enableDynamic,
        string? providerLeadPhrase = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? normalizedLead = string.IsNullOrWhiteSpace(providerLeadPhrase) ? null : providerLeadPhrase.Trim();

        void AddRangeUnique(IEnumerable<string>? items, bool filterOtherProviders = false)
        {
            if (items is null) return;

            foreach (var raw in items)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (filterOtherProviders &&
                    normalizedLead is not null &&
                    ProviderLeadPhrases.Contains(trimmed) &&
                    !string.Equals(trimmed, normalizedLead, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seen.Add(trimmed))
                {
                    result.Add(trimmed);
                }
            }
        }

        if (normalizedLead is not null)
        {
            AddRangeUnique([normalizedLead]);

            if (string.Equals(normalizedLead, "YakishAI'a komut...", StringComparison.OrdinalIgnoreCase))
            {
                AddRangeUnique(Shuffle(YakishAiPhrases));
                return result;
            }
        }

        if (!enableDynamic)
        {
            AddRangeUnique(userPlaceholders, filterOtherProviders: true);
            if (result.Count == 0)
            {
                AddRangeUnique(Models.AppSettings.CreateDefaultPlaceholders());
            }

            return result;
        }

        var category = ClassifyProcessName(activeProcessName);
        var categoryPhrases = GetCategoryPhrases(category);
        var timePhrases = GetTimeOfDayPhrases(localNow.Hour);

        int leadCount = result.Count;
        AddRangeUnique(userPlaceholders, filterOtherProviders: true);
        AddRangeUnique(categoryPhrases);
        AddRangeUnique(timePhrases);

        if (result.Count == 0)
        {
            AddRangeUnique(Models.AppSettings.CreateDefaultPlaceholders());
        }

        ShuffleRangeInPlace(result, leadCount);
        return result;
    }

    private static string[] GetTimeOfDayPhrases(int hour) => hour switch
    {
        >= 6 and < 12 => MorningPhrases,
        >= 12 and < 17 => AfternoonPhrases,
        >= 17 and < 22 => EveningPhrases,
        _ => NightPhrases
    };

    private static string[] GetCategoryPhrases(AppContextCategory category) => category switch
    {
        AppContextCategory.Coding => CodingPhrases,
        AppContextCategory.Browser => BrowserPhrases,
        AppContextCategory.Writing => WritingPhrases,
        AppContextCategory.Spreadsheet => SpreadsheetPhrases,
        AppContextCategory.Communication => CommunicationPhrases,
        AppContextCategory.Media => MediaPhrases,
        _ => Array.Empty<string>()
    };

    private static string[] Shuffle(string[] source)
    {
        if (source.Length <= 1)
        {
            return source;
        }

        var copy = (string[])source.Clone();
        for (int i = copy.Length - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy;
    }

    private static void ShuffleRangeInPlace(List<string> list, int startIndex)
    {
        for (int i = list.Count - 1; i > startIndex; i--)
        {
            int j = Random.Shared.Next(startIndex, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
