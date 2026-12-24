using System.Text.RegularExpressions;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

public static class YakishAiCommandParser
{
    public const int FastDelayMs = 750;
    public const int SlowDelayMs = 1100;

    private const string HintRun = "Enter: Çalıştır • Esc: İptal";
    private const string HintSearch = "Enter: Ara • Esc: İptal";
    private const string HintDraft = "Enter: Taslağı hazırla • Esc: İptal";
    private const string HintTimer = "Enter: Kur • Esc: İptal";
    private const string HintInfo = "Enter: Göster • Esc: İptal";
    private const string HintWarn = "Dikkat: Geri alınamaz • Enter: Boşalt • Esc: İptal";
    private const string HintShutdown = "Geri sayımlı (iptal edilebilir) • Enter: Başlat • Esc: İptal";

    private static readonly Regex LeadingPoliteRegex = new(
        @"^(?:l[üu]tfen|bana|hemen|[şs]imdi|hadi|kanka|yakishai|yakish|bi|bir|[şs]unu|acaba)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TrailingPoliteRegex = new(
        @"\s+(?:l[üu]tfen|m[ıi]s[ıi]n|m[ıi]s[ıi]n[ıi]z|m[uü]s[uü]n|m[uü]s[uü]n[uü]z|acaba|yapar\s+m[ıi]s[ıi]n|eder\s+m[ıi]s[ıi]n|verir\s+m[ıi]s[ıi]n|olur\s+mu|kanka|bi|hemen)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // WhatsApp: "whatsapp'tan Ahmet'e selam yaz" OR "Ahmet'e whatsapp'tan selam yaz"
    private static readonly Regex WhatsAppRegex = new(
        @"^(?:whatsapp|wp|vatsap|whatsap|watsap)\s*['’]?(?:tan|ten|dan|den|ta|te|üzerinden|uzerinden)?\s+(?<contact>.+?)\s*['’]?(?:ye|ya|e|a)\s+(?<msg>.+?)\s+(?:yaz|gönder|gonder|mesaj\s+at|mesaj\s+gönder|mesaj\s+gonder|yolla|at|ilet|de)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WhatsAppContactFirstRegex = new(
        @"^(?<contact>.+?)\s*['’]?(?:ye|ya|e|a)\s+(?:whatsapp|wp|vatsap|whatsap|watsap)\s*['’]?(?:tan|ten|dan|den|üzerinden|uzerinden)?\s+(?<msg>.+?)\s+(?:yaz|gönder|gonder|mesaj\s+at|yolla|at|ilet)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Notes: "not al süt al" / "not ekle yarın toplantı"
    private static readonly Regex QuickNoteRegex = new(
        @"^(?:not\s+al|not\s+ekle|yeni\s+not|kaydet|hatırla|hatirla)\s*[:\-]?\s+(?<note>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Scheduled shutdown: "30 dk sonra bilgisayarı kapat"
    private static readonly Regex ScheduledShutdownRegex = new(
        @"^(?<amount>\d+)\s*(?<unit>sn|saniye|dk|dakika|saat|sa)\s+sonra\s+(?:pc|bilgisayar|bilgisayarı|bilgisayari|sistemi)\s+(?<action>kapat|yeniden\s+başlat|yeniden\s+baslat)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Combined timer: "1 saat 30 dk sayaç" / "2 dk 15 sn timer"
    private static readonly Regex CombinedTimerRegex = new(
        @"^(?<a1>\d+)\s*(?<u1>saat|sa|hr|h|dk|dakika|min)\s+(?<a2>\d+)\s*(?<u2>dk|dakika|min|sn|saniye|sec)(?:\s+sonra)?\s*(?:(?<label>.+?)\s+)?(?:diye\s+)?(?:uyar|hatırlat|hatirlat|alarm|sayaç|sayac|zamanlayıcı|zamanlayici|timer|geri\s+sayım|geri\s+sayim)(?:\s+(?:kur|başlat|baslat|ayarla))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TimerWithLabelRegex = new(
        @"^(?<amount>\d+)\s*(?<unit>sn|saniye|sec|dk|dakika|min|saat|sa|hr|h)\s+(?:sonra\s+)?(?<label>.+?)\s+(?:diye\s+)?(?:uyar|hatırlat|hatirlat|alarm|sayaç|sayac|kur|başlat|baslat)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SimpleTimerRegex = new(
        @"^(?<amount>\d+)\s*(?<unit>sn|saniye|sec|dk|dakika|min|saat|sa|hr|h)(?:\s+sonra)?\s*(?:sayaç|sayac|zamanlayıcı|zamanlayici|timer|alarm|geri\s+sayım|geri\s+sayim)(?:\s+(?:kur|başlat|baslat|ayarla))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TimerPrefixRegex = new(
        @"^(?:sayaç|sayac|zamanlayıcı|zamanlayici|alarm|timer)\s+(?:kur\s+)?(?<amount>\d+)\s*(?<unit>sn|saniye|sec|dk|dakika|min|saat|sa|hr|h)(?:\s*[:\-]?\s*(?<label>.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CancelTimersRegex = new(
        @"^(?:sayac[ıi]|sayaçlar[ıi]|sayaclari|zamanlayıc[ıi]y[ıi]|zamanlayiciyi|alarmlar[ıi]|timer|tum\s+sayaclar)\s*(?:iptal\s+et|durdur|sil|kapat)$|^iptal\s+et\s+saya[çc]$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Random / Dice / Password length
    private static readonly Regex PasswordLengthRegex = new(
        @"^(?<len>\d{1,2})\s*(?:haneli|karakter|karakterli|karakterlik)\s+(?:sifre|şifre|parola|token)(?:\s+(?:uret|üret|olustur|oluştur))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RandomRangeRegex = new(
        @"^(?<min>-?\d+)\s*(?:-|ile|\.\.)\s*(?<max>-?\d+)\s*(?:arası|arasi)?\s*(?:rastgele|sayı|sayi|sayı\s+tut|sayi\s+tut|seç|sec)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Volume exact & relative (handles double-t "arttır", "artır", "yükselt", "kıs", "azalt", "düşür", "indir", "alçalt", presets)
    private static readonly Regex SetVolumeRegex = new(
        @"^(?:ses(?:i|ini)?|hoparlor|volume|vol)\s*(?:%\s*(?<pct1>\d{1,3})|(?<pct2>\d{1,3})\s*%?)(?:(?:\s*['’]?(?:[ae]|ye|ya)\s*(?:cikar|dusur|indir|cek|getir|yap|ayarla|olsun))|(?:\s*(?:yap|ayarla|olsun|cek|getir)))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AdjustVolumeRegex = new(
        @"^(?:ses(?:i|ini)?|hoparlor|volume|vol)\s*(?:(?<pct>\d{1,3})\s*%?\s*)?(?<mod>biraz|az|hafif|cok|baya|fazla)?\s*(?:(?<pct2>\d{1,3})\s*%?\s*)?(?<dir>arttir|artir|yukselt|cogalt|cogaltin|yukari|up|kis|azalt|dusur|indir|alcalt|asagi|down)(?:ir|ur|ar|er|el|al|in|un)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AdjustVolumeVerbFirstRegex = new(
        @"^(?<dir>arttir|artir|yukselt|kis|azalt|dusur|indir|alcalt)\s+(?:ses(?:i|ini)?|volume)\s*(?:(?<pct>\d{1,3})\s*%?)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Brightness exact & relative
    private static readonly Regex SetBrightnessRegex = new(
        @"^(?:parlaklik|parlakligi|ekran\s+isigi|ekran\s+isigini|ekran\s+parlakligi|ekran\s+parlakligini|isik|brightness)\s*(?:%\s*(?<pct1>\d{1,3})|(?<pct2>\d{1,3})\s*%?)(?:(?:\s*['’]?(?:[ae]|ye|ya)\s*(?:cikar|dusur|indir|cek|getir|yap|ayarla|olsun))|(?:\s*(?:yap|ayarla|olsun|cek|getir)))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AdjustBrightnessRegex = new(
        @"^(?:parlaklik|parlakligi|ekran\s+isigi|ekran\s+isigini|ekran\s+parlakligi|ekran\s+parlakligini|isik|brightness)\s*(?:(?<pct>\d{1,3})\s*%?\s*)?(?<mod>biraz|az|hafif|cok|baya|fazla)?\s*(?<dir>arttir|artir|yukselt|ac|aydinlat|up|kis|azalt|dusur|indir|karart|down)(?:ir|ur|ar|er)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Site-specific searches (TR + EN short aliases)
    private static readonly Regex SiteSearchTrRegex = new(
        @"^(?<site>youtube|yt|yutub|google|gogle|github|gh|spotify|spoti|spotifi|harita|haritalar|maps|wikipedia|wiki|reddit|x|twitter|stackoverflow|so|trendyol|hepsiburada|amazon|ek[şs]i|ek[şs]is[öo]zl[üu]k|sahibinden|npm|nuget|pypi|mdn|netflix|youtube\s+music|yt\s+music)\s*['’]?(?:da|de|ta|te|dan|den|'da|'de)?\s+(?<query>.+?)\s+(?:ara|arat|bul|göster|goster|aç|ac|çal|cal|bak|oku|nerede|dinle|izle)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SiteSearchEnPrefixRegex = new(
        @"^(?<site>yt|youtube|gh|github|so|stackoverflow|wiki|wikipedia|reddit|map|maps|trendyol|amazon|eksi|spotify|npm|nuget|pypi|mdn)\s+(?<query>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TranslateRegex = new(
        @"^(?:çevir|cevir|translate)\s+(?<text>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericSearchTrRegex = new(
        @"^(?<query>.+?)\s+(?:ara|arat|googlela|internette\s+ara|webde\s+ara)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericSearchEnRegex = new(
        @"^(?:search|google|find)\s+(?:for\s+)?(?<query>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Restart app
    private static readonly Regex RestartAppRegex = new(
        @"^(?<target>.+?)\s+(?:yeniden\s+başlat|yeniden\s+baslat|restart|resetle)$|^restart\s+(?<targetEn>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Force close / graceful close
    private static readonly Regex ForceCloseTrRegex = new(
        @"^(?<target>.+?)\s+(?:zorla\s+kapat|sonlandır|sonlandir|görevi\s+sonlandır|gorevi\s+sonlandir|force\s+close|kill)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CloseTrRegex = new(
        @"^(?<target>.+?)\s+(?:kapat|kapa|çık|cik|sonlandir)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CloseEnRegex = new(
        @"^(?<verb>force\s+close|kill|close|quit|exit)\s+(?<target>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Open app / folder / website
    private static readonly Regex OpenTrRegex = new(
        @"^(?<target>.+?)\s+(?:aç|ac|başlat|baslat|çalıştır|calistir|getir|gir|göster|goster)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex OpenEnRegex = new(
        @"^(?:open|launch|start|run)\s+(?<target>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, (string Url, string Label)> DirectSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = ("https://www.youtube.com", "YouTube"),
        ["yt"] = ("https://www.youtube.com", "YouTube"),
        ["yutub"] = ("https://www.youtube.com", "YouTube"),
        ["youtube music"] = ("https://music.youtube.com", "YouTube Music"),
        ["yt music"] = ("https://music.youtube.com", "YouTube Music"),
        ["github"] = ("https://github.com", "GitHub"),
        ["gh"] = ("https://github.com", "GitHub"),
        ["gmail"] = ("https://mail.google.com", "Gmail"),
        ["mail"] = ("https://mail.google.com", "Gmail"),
        ["google drive"] = ("https://drive.google.com", "Google Drive"),
        ["drive"] = ("https://drive.google.com", "Google Drive"),
        ["chatgpt"] = ("https://chatgpt.com", "ChatGPT"),
        ["gemini"] = ("https://gemini.google.com", "Gemini"),
        ["claude"] = ("https://claude.ai", "Claude"),
        ["instagram"] = ("https://www.instagram.com", "Instagram"),
        ["insta"] = ("https://www.instagram.com", "Instagram"),
        ["twitter"] = ("https://x.com", "X"),
        ["x"] = ("https://x.com", "X"),
        ["reddit"] = ("https://www.reddit.com", "Reddit"),
        ["netflix"] = ("https://www.netflix.com", "Netflix"),
        ["twitch"] = ("https://www.twitch.tv", "Twitch"),
        ["whatsapp web"] = ("https://web.whatsapp.com", "WhatsApp Web"),
        ["wp web"] = ("https://web.whatsapp.com", "WhatsApp Web"),
        ["ceviri"] = ("https://translate.google.com", "Google Çeviri"),
        ["translate"] = ("https://translate.google.com", "Google Çeviri"),
        ["speedtest"] = ("https://www.speedtest.net", "Speedtest"),
        ["hiz testi"] = ("https://www.speedtest.net", "Speedtest"),
        ["eksi"] = ("https://eksisozluk.com", "Ekşi Sözlük"),
        ["eksisozluk"] = ("https://eksisozluk.com", "Ekşi Sözlük"),
        ["trendyol"] = ("https://www.trendyol.com", "Trendyol"),
        ["hepsiburada"] = ("https://www.hepsiburada.com", "Hepsiburada"),
        ["amazon"] = ("https://www.amazon.com.tr", "Amazon TR"),
        ["sahibinden"] = ("https://www.sahibinden.com", "Sahibinden"),
        ["linkedin"] = ("https://www.linkedin.com", "LinkedIn"),
        ["google"] = ("https://www.google.com", "Google"),
        ["harita"] = ("https://www.google.com/maps", "Google Haritalar"),
        ["maps"] = ("https://www.google.com/maps", "Google Haritalar")
    };

    public static YakishAiParsedCommand? TryParse(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return null;
        }

        string trimmed = rawInput.Trim();
        if (trimmed.Length < 2)
        {
            return null;
        }

        string stripped = StripPoliteFillers(trimmed);
        string key = NormalizeKeyForIntent(stripped);

        // 1) Help & active status/info commands
        YakishAiParsedCommand? helpOrStatus = TryParseHelpOrStatus(key);
        if (helpOrStatus is not null) return helpOrStatus;

        // 2) Quick notes
        YakishAiParsedCommand? note = TryParseQuickNote(stripped, key);
        if (note is not null) return note;

        // 3) WhatsApp messages (either prefix or contact-first)
        YakishAiParsedCommand? wa = TryParseWhatsApp(stripped);
        if (wa is not null) return wa;

        // 4) Scheduled power actions ("30 dk sonra bilgisayarı kapat")
        YakishAiParsedCommand? schedPower = TryParseScheduledShutdown(stripped);
        if (schedPower is not null) return schedPower;

        // 5) Timers & reminders (combined, labeled, simple, prefixed, cancel, status)
        YakishAiParsedCommand? timer = TryParseTimer(stripped, key);
        if (timer is not null) return timer;

        // 6) Quick utilities & clipboard transforms
        YakishAiParsedCommand? util = TryParseQuickUtility(stripped, key);
        if (util is not null) return util;

        // 7) Volume & brightness (exact, presets, relative with amounts/modifiers, status)
        YakishAiParsedCommand? audio = TryParseVolumeAndBrightness(stripped, key);
        if (audio is not null) return audio;

        // 8) Media playback controls
        YakishAiParsedCommand? media = TryParseMediaControl(key);
        if (media is not null) return media;

        // 9) Window & desktop management
        YakishAiParsedCommand? win = TryParseWindowControl(key);
        if (win is not null) return win;

        // 10) Power / session actions
        YakishAiParsedCommand? power = TryParsePowerAction(key);
        if (power is not null) return power;

        // 11) Windows Settings & system tools
        YakishAiParsedCommand? sys = TryParseSystemAction(key);
        if (sys is not null) return sys;

        // 12) Site-specific searches / Spotify search / translate
        YakishAiParsedCommand? search = TryParseSearch(stripped);
        if (search is not null) return search;

        // 13) Restart app ("chrome'u yeniden başlat")
        YakishAiParsedCommand? restart = TryParseRestartApp(stripped);
        if (restart is not null) return restart;

        // 14) Close app (force vs graceful)
        YakishAiParsedCommand? close = TryParseClose(stripped);
        if (close is not null) return close;

        // 15) Open app, folder, or direct popular website
        return TryParseOpen(stripped, key);
    }

    private static string StripPoliteFillers(string input)
    {
        string result = input.Trim();
        for (int i = 0; i < 3; i++)
        {
            string next = LeadingPoliteRegex.Replace(result, string.Empty).Trim();
            next = TrailingPoliteRegex.Replace(next, string.Empty).Trim();
            next = next.TrimEnd('?', '!', '.');
            if (string.Equals(next, result, StringComparison.Ordinal))
            {
                break;
            }

            result = next;
        }

        return result.Length > 0 ? result : input.Trim();
    }

    private static string NormalizeKeyForIntent(string input) =>
        AppCatalogService.NormalizeSearchKey(input);

    private static YakishAiParsedCommand? TryParseHelpOrStatus(string key) => key switch
    {
        "yardim" or "komutlar" or "help" or "neler yapabilirsin" or "ne yapabilirsin" or "ornekler" => new(
            YakishAiCommandKind.HelpInfo,
            "YakishAI komut özeti gösterilecek",
            HintInfo,
            FastDelayMs),
        "pil" or "pil durumu" or "sarj" or "sarj kac" or "batarya" or "battery" => new(
            YakishAiCommandKind.SystemStatus,
            "Pil ve şarj durumu gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "battery"),
        "ram" or "ram durumu" or "bellek" or "bellek kullanimi" or "hafiza" => new(
            YakishAiCommandKind.SystemStatus,
            "RAM kullanım durumu gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "ram"),
        "disk" or "disk durumu" or "depolama" or "bos alan" or "yer ne kadar" => new(
            YakishAiCommandKind.SystemStatus,
            "Disk boş alan durumu gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "disk"),
        "saat" or "saat kac" or "time" => new(
            YakishAiCommandKind.SystemStatus,
            "Güncel saat gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "time"),
        "tarih" or "bugun" or "bugun ne" or "bugun gunlerden ne" or "date" => new(
            YakishAiCommandKind.SystemStatus,
            "Güncel tarih gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "date"),
        "pc adi" or "bilgisayar adi" or "hostname" => new(
            YakishAiCommandKind.SystemStatus,
            "Bilgisayar adı kopyalanacak",
            HintInfo,
            FastDelayMs,
            Target: "hostname"),
        "sistem" or "sistem bilgisi" or "system info" => new(
            YakishAiCommandKind.SystemStatus,
            "Sistem özeti gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "summary"),
        "ses" or "ses durumu" or "ses kac" or "parlaklik durumu" => new(
            YakishAiCommandKind.SystemStatus,
            "Ses ve parlaklık durumu gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "audio_brightness"),
        "aktif sayac" or "aktif sayaclar" or "sayaclar" => new(
            YakishAiCommandKind.SystemStatus,
            "Aktif sayaç sayısı gösterilecek",
            HintInfo,
            FastDelayMs,
            Target: "timers"),
        _ => null
    };

    private static YakishAiParsedCommand? TryParseQuickNote(string input, string key)
    {
        if (key is "notlari ac" or "notlarimi ac" or "notlar" or "notlari goster")
        {
            return new(
                YakishAiCommandKind.QuickNote,
                "YakishAI not dosyası açılacak",
                HintRun,
                FastDelayMs,
                Target: "open");
        }

        Match m = QuickNoteRegex.Match(input);
        if (!m.Success) return null;

        string note = m.Groups["note"].Value.Trim();
        if (note.Length < 1) return null;

        return new(
            YakishAiCommandKind.QuickNote,
            $"Not kaydedilecek: \"{Truncate(note, 30)}\"",
            HintRun,
            SlowDelayMs,
            Target: "append",
            Argument: note);
    }

    private static YakishAiParsedCommand? TryParseWhatsApp(string input)
    {
        Match m = WhatsAppRegex.Match(input);
        if (!m.Success)
        {
            m = WhatsAppContactFirstRegex.Match(input);
        }

        if (!m.Success) return null;

        string contact = m.Groups["contact"].Value.Trim();
        string msg = m.Groups["msg"].Value.Trim();
        if (contact.Length < 2 || msg.Length < 1) return null;

        return new(
            Kind: YakishAiCommandKind.WhatsAppMessage,
            Title: $"WhatsApp → {contact}: \"{Truncate(msg, 30)}\"",
            Subtitle: HintDraft,
            AutoExecuteDelayMs: SlowDelayMs,
            Target: contact,
            Argument: msg);
    }

    private static YakishAiParsedCommand? TryParseScheduledShutdown(string input)
    {
        Match m = ScheduledShutdownRegex.Match(input);
        if (!m.Success || !int.TryParse(m.Groups["amount"].Value, out int amt) || amt <= 0)
        {
            return null;
        }

        int seconds = ToSeconds(amt, m.Groups["unit"].Value);
        if (seconds is < 10 or > 86400 * 2) return null;

        string actionNorm = NormalizeKeyForIntent(m.Groups["action"].Value);
        bool isRestart = actionNorm.Contains("yeniden", StringComparison.OrdinalIgnoreCase);

        return new(
            Kind: YakishAiCommandKind.PowerAction,
            Title: $"{amt} {FormatUnit(m.Groups["unit"].Value)} sonra {(isRestart ? "yeniden başlat" : "kapat")}",
            Subtitle: HintShutdown,
            AutoExecuteDelayMs: SlowDelayMs,
            Target: isRestart ? "restart_scheduled" : "shutdown_scheduled",
            NumericValue: seconds);
    }

    private static YakishAiParsedCommand? TryParseTimer(string input, string key)
    {
        if (CancelTimersRegex.IsMatch(input) || key is "sayaci iptal" or "sayaclari iptal" or "alarmi kapat")
        {
            return new(
                Kind: YakishAiCommandKind.CancelTimers,
                Title: "Aktif sayaçlar iptal edilecek",
                Subtitle: HintRun,
                AutoExecuteDelayMs: FastDelayMs);
        }

        Match mComb = CombinedTimerRegex.Match(input);
        if (mComb.Success &&
            int.TryParse(mComb.Groups["a1"].Value, out int a1) &&
            int.TryParse(mComb.Groups["a2"].Value, out int a2))
        {
            int seconds = ToSeconds(a1, mComb.Groups["u1"].Value) + ToSeconds(a2, mComb.Groups["u2"].Value);
            if (seconds is >= 1 and <= 86400)
            {
                string label = mComb.Groups["label"].Success && !string.IsNullOrWhiteSpace(mComb.Groups["label"].Value)
                    ? mComb.Groups["label"].Value.Trim()
                    : "Süre doldu!";
                return new(
                    Kind: YakishAiCommandKind.StartTimer,
                    Title: $"{a1} {FormatUnit(mComb.Groups["u1"].Value)} {a2} {FormatUnit(mComb.Groups["u2"].Value)} sayaç",
                    Subtitle: HintTimer,
                    AutoExecuteDelayMs: SlowDelayMs,
                    Argument: label,
                    NumericValue: seconds);
            }
        }

        Match mLabel = TimerWithLabelRegex.Match(input);
        if (mLabel.Success && int.TryParse(mLabel.Groups["amount"].Value, out int amt1) && amt1 > 0)
        {
            int seconds = ToSeconds(amt1, mLabel.Groups["unit"].Value);
            if (seconds is >= 1 and <= 86400)
            {
                string label = mLabel.Groups["label"].Value.Trim();
                return new(
                    Kind: YakishAiCommandKind.StartTimer,
                    Title: $"{amt1} {FormatUnit(mLabel.Groups["unit"].Value)} sayaç: {Truncate(label, 28)}",
                    Subtitle: HintTimer,
                    AutoExecuteDelayMs: SlowDelayMs,
                    Argument: label,
                    NumericValue: seconds);
            }
        }

        Match mSimple = SimpleTimerRegex.Match(input);
        if (mSimple.Success && int.TryParse(mSimple.Groups["amount"].Value, out int amt2) && amt2 > 0)
        {
            int seconds = ToSeconds(amt2, mSimple.Groups["unit"].Value);
            if (seconds is >= 1 and <= 86400)
            {
                string unitLabel = FormatUnit(mSimple.Groups["unit"].Value);
                return new(
                    Kind: YakishAiCommandKind.StartTimer,
                    Title: $"{amt2} {unitLabel} sayaç kurulacak",
                    Subtitle: HintTimer,
                    AutoExecuteDelayMs: FastDelayMs,
                    Argument: $"{amt2} {unitLabel} doldu!",
                    NumericValue: seconds);
            }
        }

        Match mPref = TimerPrefixRegex.Match(input);
        if (mPref.Success && int.TryParse(mPref.Groups["amount"].Value, out int amt3) && amt3 > 0)
        {
            int seconds = ToSeconds(amt3, mPref.Groups["unit"].Value);
            if (seconds is >= 1 and <= 86400)
            {
                string unitLabel = FormatUnit(mPref.Groups["unit"].Value);
                string label = mPref.Groups["label"].Success && !string.IsNullOrWhiteSpace(mPref.Groups["label"].Value)
                    ? mPref.Groups["label"].Value.Trim()
                    : $"{amt3} {unitLabel} doldu!";
                return new(
                    Kind: YakishAiCommandKind.StartTimer,
                    Title: $"{amt3} {unitLabel} sayaç kurulacak",
                    Subtitle: HintTimer,
                    AutoExecuteDelayMs: FastDelayMs,
                    Argument: label,
                    NumericValue: seconds);
            }
        }

        return null;
    }

    private static YakishAiParsedCommand? TryParseQuickUtility(string input, string key)
    {
        Match mPwdLen = PasswordLengthRegex.Match(input);
        if (mPwdLen.Success && int.TryParse(mPwdLen.Groups["len"].Value, out int len))
        {
            int clamped = Math.Clamp(len, 6, 64);
            return new(
                YakishAiCommandKind.QuickUtility,
                $"{clamped} karakterlik güçlü şifre üretilecek",
                HintRun,
                FastDelayMs,
                Target: "random_token",
                NumericValue: clamped);
        }

        Match mRand = RandomRangeRegex.Match(input);
        if (mRand.Success &&
            int.TryParse(mRand.Groups["min"].Value, out int minVal) &&
            int.TryParse(mRand.Groups["max"].Value, out int maxVal) &&
            maxVal > minVal)
        {
            return new(
                YakishAiCommandKind.QuickUtility,
                $"{minVal}–{maxVal} arası rastgele sayı üretilecek",
                HintInfo,
                FastDelayMs,
                Target: "random_range",
                Argument: $"{minVal}:{maxVal}");
        }

        return key switch
        {
            "ip" or "ip adresim" or "yerel ip" or "local ip" => new(
                YakishAiCommandKind.QuickUtility,
                "Yerel IP adresi panoya kopyalanacak",
                HintRun,
                FastDelayMs,
                Target: "local_ip"),
            "uuid" or "uuid uret" or "guid" or "guid uret" or "yeni uuid" => new(
                YakishAiCommandKind.QuickUtility,
                "Yeni UUID/GUID üretilip kopyalanacak",
                HintRun,
                FastDelayMs,
                Target: "uuid"),
            "sifre" or "sifre uret" or "rastgele sifre" or "guclu sifre" or "parola uret" or "new key" => new(
                YakishAiCommandKind.QuickUtility,
                "20 karakterlik güçlü şifre kopyalanacak",
                HintRun,
                FastDelayMs,
                Target: "random_token",
                NumericValue: 20),
            "zar" or "zar at" or "dice" => new(
                YakishAiCommandKind.QuickUtility,
                "Zar atılacak (1–6)",
                HintInfo,
                FastDelayMs,
                Target: "dice"),
            "yazi tura" or "para at" or "coin flip" => new(
                YakishAiCommandKind.QuickUtility,
                "Yazı tura atılacak",
                HintInfo,
                FastDelayMs,
                Target: "coin"),
            "panoyu temizle" or "pano temizle" or "clear clipboard" => new(
                YakishAiCommandKind.QuickUtility,
                "Pano temizlenecek",
                HintRun,
                FastDelayMs,
                Target: "clear_clipboard"),
            "panoyu buyuk harf yap" or "buyuk harfe cevir" or "panoyu buyut" => new(
                YakishAiCommandKind.QuickUtility,
                "Pano metni BÜYÜK harfe çevrilecek",
                HintRun,
                FastDelayMs,
                Target: "clip_upper"),
            "panoyu kucuk harf yap" or "kucuk harfe cevir" or "panoyu kucult" => new(
                YakishAiCommandKind.QuickUtility,
                "Pano metni küçük harfe çevrilecek",
                HintRun,
                FastDelayMs,
                Target: "clip_lower"),
            "panodaki kelime sayisi" or "panoyu say" or "kelime say" => new(
                YakishAiCommandKind.QuickUtility,
                "Panodaki kelime ve karakter sayısı gösterilecek",
                HintInfo,
                FastDelayMs,
                Target: "clip_count"),
            _ => null
        };
    }

    private static YakishAiParsedCommand? TryParseVolumeAndBrightness(string input, string key)
    {
        // Named volume presets & mute toggles
        switch (key)
        {
            case "sesi kapat" or "ses kapat" or "sesi kes" or "sustur" or "sessize al" or "sessiz" or "mute" or "sesi sifirla":
                return new(YakishAiCommandKind.AdjustVolume, "Ses kapatılacak (Sessiz)", HintRun, FastDelayMs, Target: "mute");
            case "sesi ac" or "ses ac" or "sesi geri ac" or "sesli" or "unmute" or "susturmayi kaldir":
                return new(YakishAiCommandKind.AdjustVolume, "Ses açılacak", HintRun, FastDelayMs, Target: "unmute");
            case "sesi fulle" or "sesi full yap" or "ses full" or "ses ful" or "ses maksimum" or "sesi maksimum yap" or "sesi en yuksege al" or "ses max":
                return new(YakishAiCommandKind.SetVolume, "Ses seviyesi %100 yapılacak", HintRun, FastDelayMs, NumericValue: 100);
            case "sesi yariya indir" or "sesi yariya getir" or "sesi yariya cek" or "ses yari" or "ses orta":
                return new(YakishAiCommandKind.SetVolume, "Ses seviyesi %50 yapılacak", HintRun, FastDelayMs, NumericValue: 50);
            case "sesi minimum yap" or "sesi dibe vur" or "ses en dusuk" or "ses min":
                return new(YakishAiCommandKind.SetVolume, "Ses seviyesi %5 yapılacak", HintRun, FastDelayMs, NumericValue: 5);

            case "parlaklik fulle" or "parlakligi fulle" or "parlakligi full yap" or "parlaklik full" or "parlaklik max" or "parlakligi maksimum yap" or "ekrani en parlak yap":
                return new(YakishAiCommandKind.SetBrightness, "Ekran parlaklığı %100 yapılacak", HintRun, FastDelayMs, NumericValue: 100);
            case "parlaklik yariya" or "parlakligi yariya indir" or "parlaklik orta" or "parlakligi yariya cek":
                return new(YakishAiCommandKind.SetBrightness, "Ekran parlaklığı %50 yapılacak", HintRun, FastDelayMs, NumericValue: 50);
            case "parlaklik min" or "parlaklik minimum" or "parlakligi en dusuge al" or "ekrani en karanlik yap":
                return new(YakishAiCommandKind.SetBrightness, "Ekran parlaklığı %10 yapılacak", HintRun, FastDelayMs, NumericValue: 10);
            case "ekrani karart":
                return new(YakishAiCommandKind.AdjustBrightness, "Ekran parlaklığı kısılacak (-20%)", HintRun, FastDelayMs, Target: "down", NumericValue: 20);
            case "ekrani aydinlat":
                return new(YakishAiCommandKind.AdjustBrightness, "Ekran parlaklığı artırılacak (+20%)", HintRun, FastDelayMs, Target: "up", NumericValue: 20);
        }

        // Exact volume %
        Match mVol = SetVolumeRegex.Match(key);
        if (mVol.Success)
        {
            string rawPct = mVol.Groups["pct1"].Success ? mVol.Groups["pct1"].Value : mVol.Groups["pct2"].Value;
            if (int.TryParse(rawPct, out int pct) && pct is >= 0 and <= 100)
            {
                return new(YakishAiCommandKind.SetVolume, $"Ses seviyesi %{pct} yapılacak", HintRun, FastDelayMs, NumericValue: pct);
            }
        }

        // Relative volume (double-t "arttır", modifiers "biraz"/"çok", explicit amount "sesi 25 arttır")
        Match mAdj = AdjustVolumeRegex.Match(key);
        if (!mAdj.Success)
        {
            mAdj = AdjustVolumeVerbFirstRegex.Match(key);
        }

        if (mAdj.Success)
        {
            string dir = mAdj.Groups["dir"].Value.ToLowerInvariant();
            bool isUp = dir is "arttir" or "artir" or "yukselt" or "cogalt" or "cogaltin" or "yukari" or "up";
            string mod = mAdj.Groups["mod"].Success ? mAdj.Groups["mod"].Value.ToLowerInvariant() : string.Empty;
            string rawPct = mAdj.Groups["pct"].Success && !string.IsNullOrEmpty(mAdj.Groups["pct"].Value)
                ? mAdj.Groups["pct"].Value
                : (mAdj.Groups["pct2"].Success ? mAdj.Groups["pct2"].Value : string.Empty);

            int step = int.TryParse(rawPct, out int custom) && custom is >= 1 and <= 100
                ? custom
                : mod switch
                {
                    "biraz" or "az" or "hafif" => 5,
                    "cok" or "baya" or "fazla" => 25,
                    _ => 10
                };

            return new(
                YakishAiCommandKind.AdjustVolume,
                isUp ? $"Ses artırılacak (+{step}%)" : $"Ses kısılacak (-{step}%)",
                HintRun,
                FastDelayMs,
                Target: isUp ? "up" : "down",
                NumericValue: step);
        }

        // Exact brightness %
        Match mBright = SetBrightnessRegex.Match(key);
        if (mBright.Success)
        {
            string rawPct = mBright.Groups["pct1"].Success ? mBright.Groups["pct1"].Value : mBright.Groups["pct2"].Value;
            if (int.TryParse(rawPct, out int pct) && pct is >= 0 and <= 100)
            {
                return new(YakishAiCommandKind.SetBrightness, $"Ekran parlaklığı %{pct} yapılacak", HintRun, FastDelayMs, NumericValue: pct);
            }
        }

        // Relative brightness
        Match mBAdj = AdjustBrightnessRegex.Match(key);
        if (mBAdj.Success)
        {
            string dir = mBAdj.Groups["dir"].Value.ToLowerInvariant();
            bool isUp = dir is "arttir" or "artir" or "yukselt" or "ac" or "aydinlat" or "up";
            string mod = mBAdj.Groups["mod"].Success ? mBAdj.Groups["mod"].Value.ToLowerInvariant() : string.Empty;
            int step = int.TryParse(mBAdj.Groups["pct"].Value, out int custom) && custom is >= 1 and <= 100
                ? custom
                : mod switch
                {
                    "biraz" or "az" or "hafif" => 10,
                    "cok" or "baya" or "fazla" => 30,
                    _ => 15
                };

            return new(
                YakishAiCommandKind.AdjustBrightness,
                isUp ? $"Parlaklık artırılacak (+{step}%)" : $"Parlaklık kısılacak (-{step}%)",
                HintRun,
                FastDelayMs,
                Target: isUp ? "up" : "down",
                NumericValue: step);
        }

        _ = input;
        return null;
    }

    private static YakishAiParsedCommand? TryParseMediaControl(string key) => key switch
    {
        "muzigi durdur" or "muzik durdur" or "sarkiyi durdur" or "sarkiyi duraklat" or "medyayi durdur" or
        "durdur" or "duraklat" or "pause" or "devam et" or "devam ettir" or "muzige devam" or "oynat" or
        "play" or "play pause" or "muzik baslat" or "sarkiyi oynat" => new(
            YakishAiCommandKind.MediaControl,
            "Medya oynat / duraklat",
            HintRun,
            FastDelayMs,
            Target: "play_pause"),
        "sonraki sarki" or "sonraki" or "sarkiyi gec" or "sarki degistir" or "siradaki" or "siradaki sarki" or
        "gec" or "atla" or "next" or "next track" or "skip" => new(
            YakishAiCommandKind.MediaControl,
            "Sonraki şarkıya geçilecek",
            HintRun,
            FastDelayMs,
            Target: "next"),
        "onceki sarki" or "onceki" or "basa al" or "geri sar" or "previous" or "prev" or "previous track" => new(
            YakishAiCommandKind.MediaControl,
            "Önceki şarkıya dönülecek",
            HintRun,
            FastDelayMs,
            Target: "prev"),
        _ => null
    };

    private static YakishAiParsedCommand? TryParseWindowControl(string key) => key switch
    {
        "masaustunu goster" or "masaustune git" or "masaustune don" or "tum pencereleri kucult" or "pencereleri gizle" or "show desktop" => new(
            YakishAiCommandKind.WindowControl,
            "Masaüstü gösterilecek (Win+D)",
            HintRun,
            FastDelayMs,
            Target: "show_desktop"),
        "pencereyi saga yasla" or "saga yasla" or "snap right" => new(
            YakishAiCommandKind.WindowControl,
            "Aktif pencere sağa yaslanacak",
            HintRun,
            FastDelayMs,
            Target: "snap_right"),
        "pencereyi sola yasla" or "sola yasla" or "snap left" => new(
            YakishAiCommandKind.WindowControl,
            "Aktif pencere sola yaslanacak",
            HintRun,
            FastDelayMs,
            Target: "snap_left"),
        "calisan pencereler" or "gorev gorunumu" or "pencereleri goster" or "task view" => new(
            YakishAiCommandKind.WindowControl,
            "Görev Görünümü açılacak (Win+Tab)",
            HintRun,
            FastDelayMs,
            Target: "task_view"),
        "pano gecmisi" or "panoyu goster" or "clipboard history" => new(
            YakishAiCommandKind.WindowControl,
            "Pano geçmişi açılacak (Win+V)",
            HintRun,
            FastDelayMs,
            Target: "clipboard_history"),
        "emoji" or "emoji ac" or "emojiler" or "emoji paneli" => new(
            YakishAiCommandKind.WindowControl,
            "Emoji paneli açılacak (Win+.)",
            HintRun,
            FastDelayMs,
            Target: "emoji"),
        "sesle yaz" or "dikte" or "dikte ac" or "voice typing" => new(
            YakishAiCommandKind.WindowControl,
            "Sesle yazma açılacak (Win+H)",
            HintRun,
            FastDelayMs,
            Target: "voice_typing"),
        "calistir" or "run dialog" => new(
            YakishAiCommandKind.WindowControl,
            "Çalıştır penceresi açılacak (Win+R)",
            HintRun,
            FastDelayMs,
            Target: "run_dialog"),
        _ => null
    };

    private static YakishAiParsedCommand? TryParsePowerAction(string key) => key switch
    {
        "ekrani kilitle" or "bilgisayari kilitle" or "pc kilitle" or "pc yi kilitle" or "kilitle" or "lock" => new(
            YakishAiCommandKind.PowerAction,
            "Ekran kilitlenecek",
            HintRun,
            SlowDelayMs,
            Target: "lock"),
        "uyku" or "uyut" or "uyku modu" or "uyku moduna al" or "bilgisayari uyut" or "pc uyut" or "sleep" => new(
            YakishAiCommandKind.PowerAction,
            "Bilgisayar uyku moduna alınacak",
            HintRun,
            SlowDelayMs,
            Target: "sleep"),
        "bilgisayari yeniden baslat" or "pc yeniden baslat" or "yeniden baslat" or "reboot" or "restart pc" => new(
            YakishAiCommandKind.PowerAction,
            "15 sn sonra yeniden başlatılacak",
            HintShutdown,
            SlowDelayMs,
            Target: "restart_scheduled",
            NumericValue: 15),
        "bilgisayari kapat" or "pc kapat" or "pc yi kapat" or "sistemi kapat" or "shutdown" => new(
            YakishAiCommandKind.PowerAction,
            "30 sn sonra bilgisayar kapatılacak",
            HintShutdown,
            SlowDelayMs,
            Target: "shutdown_scheduled",
            NumericValue: 30),
        "kapatmayi iptal" or "kapatmayi iptal et" or "zamanli kapatmayi iptal et" or "shutdown abort" or "abort shutdown" => new(
            YakishAiCommandKind.PowerAction,
            "Zamanlı kapatma/yeniden başlatma iptal edilecek",
            HintRun,
            FastDelayMs,
            Target: "abort_shutdown"),
        _ => null
    };

    private static YakishAiParsedCommand? TryParseSystemAction(string key) => key switch
    {
        "bluetooth ac" or "bluetooth ayarlari" or "bluetooth" or "bt" => new(YakishAiCommandKind.SystemAction, "Bluetooth ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:bluetooth"),
        "wifi ac" or "wifi ayarlari" or "wi fi ayarlari" or "wifi" => new(YakishAiCommandKind.SystemAction, "Wi-Fi ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:network-wifi"),
        "ag ayarlari" or "ethernet" or "internet ayarlari" => new(YakishAiCommandKind.SystemAction, "Ağ ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:network"),
        "ucak modu" or "airplane" => new(YakishAiCommandKind.SystemAction, "Uçak modu ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:network-airplanemode"),
        "hotspot" or "mobil etkin nokta" => new(YakishAiCommandKind.SystemAction, "Mobil etkin nokta ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:network-mobilehotspot"),
        "vpn" or "vpn ayarlari" => new(YakishAiCommandKind.SystemAction, "VPN ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:network-vpn"),
        "ekran ayarlari" or "goruntu ayarlari" or "cozunurluk" => new(YakishAiCommandKind.SystemAction, "Ekran ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:display"),
        "gece isigi" or "gece isigi ac" or "night light" => new(YakishAiCommandKind.SystemAction, "Gece ışığı ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:nightlight"),
        "ses ayarlari" or "ses cikisi" or "mikrofon ayarlari" => new(YakishAiCommandKind.SystemAction, "Ses ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:sound"),
        "bildirim ayarlari" or "bildirimler" => new(YakishAiCommandKind.SystemAction, "Bildirim ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:notifications"),
        "pil ayarlari" or "guc ayarlari" or "guc secenekleri" => new(YakishAiCommandKind.SystemAction, "Güç ve pil ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:powersleep"),
        "depolama ayarlari" or "disk ayarlari" => new(YakishAiCommandKind.SystemAction, "Depolama ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:storagesense"),
        "uygulama ayarlari" or "program kaldir" or "yuklu uygulamalar" => new(YakishAiCommandKind.SystemAction, "Yüklü uygulamalar açılacak", HintRun, FastDelayMs, Target: "ms-settings:appsfeatures"),
        "baslangic uygulamalari" or "startup" => new(YakishAiCommandKind.SystemAction, "Başlangıç uygulamaları açılacak", HintRun, FastDelayMs, Target: "ms-settings:startupapps"),
        "koyu tema" or "karanlik mod" or "tema ayarlari" or "renk ayarlari" => new(YakishAiCommandKind.SystemAction, "Renk/tema ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:colors"),
        "gorev cubugu ayarlari" => new(YakishAiCommandKind.SystemAction, "Görev çubuğu ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:taskbar"),
        "windows update" or "guncellemeler" or "guncelleme kontrol" => new(YakishAiCommandKind.SystemAction, "Windows Update açılacak", HintRun, FastDelayMs, Target: "ms-settings:windowsupdate"),
        "tarih saat ayarlari" or "saat ayarlari" => new(YakishAiCommandKind.SystemAction, "Tarih ve saat ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:dateandtime"),
        "dil ayarlari" or "klavye ayarlari" => new(YakishAiCommandKind.SystemAction, "Dil ve klavye ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:regionlanguage"),
        "gizlilik ayarlari" or "kamera ayarlari" => new(YakishAiCommandKind.SystemAction, "Gizlilik ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:privacy"),
        "sistem hakkinda" or "windows hakkinda" => new(YakishAiCommandKind.SystemAction, "Sistem Hakkında sayfası açılacak", HintRun, FastDelayMs, Target: "ms-settings:about"),
        "ayarlari ac" or "windows ayarlari" or "ayarlar" => new(YakishAiCommandKind.SystemAction, "Windows Ayarları açılacak", HintRun, FastDelayMs, Target: "ms-settings:"),
        "gorev yoneticisi" or "gorev yoneticisi ac" or "task manager" or "taskmgr" => new(YakishAiCommandKind.SystemAction, "Görev Yöneticisi açılacak", HintRun, FastDelayMs, Target: "taskmgr"),
        "aygit yoneticisi" or "device manager" => new(YakishAiCommandKind.SystemAction, "Aygıt Yöneticisi açılacak", HintRun, FastDelayMs, Target: "devmgmt.msc"),
        "ekran goruntusu al" or "ekran goruntusu" or "ss al" or "ss" or "screenshot" => new(YakishAiCommandKind.SystemAction, "Ekran Alıntısı aracı açılacak", HintRun, FastDelayMs, Target: "screenshot"),
        "cop kutusunu bosalt" or "copu bosalt" or "cop temizle" or "empty recycle bin" => new(YakishAiCommandKind.SystemAction, "Çöp Kutusu boşaltılacak", HintWarn, SlowDelayMs, Target: "empty_recycle_bin"),
        _ => null
    };

    private static YakishAiParsedCommand? TryParseSearch(string input)
    {
        Match mTranslate = TranslateRegex.Match(input);
        if (mTranslate.Success)
        {
            string text = mTranslate.Groups["text"].Value.Trim();
            if (text.Length > 0)
            {
                return new(YakishAiCommandKind.WebSearch, $"Google Çeviri: \"{Truncate(text, 30)}\"", HintSearch, SlowDelayMs, Target: "translate", Argument: text);
            }
        }

        Match mSite = SiteSearchTrRegex.Match(input);
        if (mSite.Success)
        {
            return BuildSiteSearchCommand(mSite.Groups["site"].Value, mSite.Groups["query"].Value);
        }

        Match mEnPref = SiteSearchEnPrefixRegex.Match(input);
        if (mEnPref.Success)
        {
            string rawQuery = mEnPref.Groups["query"].Value.Trim();
            string normQuery = NormalizeKeyForIntent(rawQuery);
            // Don't hijack "youtube aç", "spotify sonlandır", or "github kapat" as a search!
            if (normQuery is not ("ac" or "kapat" or "kapa" or "gir" or "baslat" or "yeniden baslat" or "sonlandir" or "zorla kapat" or "kill" or "force close" or "durdur" or "music" or "web"))
            {
                return BuildSiteSearchCommand(mEnPref.Groups["site"].Value, rawQuery);
            }
        }

        Match mGenTr = GenericSearchTrRegex.Match(input);
        if (mGenTr.Success)
        {
            string query = mGenTr.Groups["query"].Value.Trim();
            if (query.Length >= 2)
            {
                return new(YakishAiCommandKind.WebSearch, $"Google'da ara: \"{Truncate(query, 30)}\"", HintSearch, SlowDelayMs, Target: "google", Argument: query);
            }
        }

        Match mGenEn = GenericSearchEnRegex.Match(input);
        if (mGenEn.Success)
        {
            string query = mGenEn.Groups["query"].Value.Trim();
            if (query.Length >= 2)
            {
                return new(YakishAiCommandKind.WebSearch, $"Google'da ara: \"{Truncate(query, 30)}\"", HintSearch, SlowDelayMs, Target: "google", Argument: query);
            }
        }

        return null;
    }

    private static YakishAiParsedCommand? BuildSiteSearchCommand(string rawSite, string rawQuery)
    {
        string site = NormalizeKeyForIntent(rawSite);
        string query = rawQuery.Trim();
        if (query.Length == 0) return null;

        if (site is "spotify" or "spoti" or "spotifi")
        {
            return new(YakishAiCommandKind.SpotifySearch, $"Spotify'da ara: \"{Truncate(query, 30)}\"", HintSearch, SlowDelayMs, Target: "spotify", Argument: query);
        }

        string label = site switch
        {
            "yt" or "youtube" or "yutub" => "YouTube",
            "yt music" or "youtube music" => "YouTube Music",
            "gh" or "github" => "GitHub",
            "so" or "stackoverflow" => "Stack Overflow",
            "harita" or "haritalar" or "maps" or "map" => "Haritalar",
            "wiki" or "wikipedia" => "Wikipedia",
            "reddit" => "Reddit",
            "x" or "twitter" => "X",
            "trendyol" => "Trendyol",
            "hepsiburada" => "Hepsiburada",
            "amazon" => "Amazon TR",
            "eksi" or "eksisozluk" => "Ekşi Sözlük",
            "sahibinden" => "Sahibinden",
            "npm" => "npm",
            "nuget" => "NuGet",
            "pypi" => "PyPI",
            "mdn" => "MDN",
            "netflix" => "Netflix",
            _ => "Google"
        };

        return new(YakishAiCommandKind.WebSearch, $"{label}'da ara: \"{Truncate(query, 30)}\"", HintSearch, SlowDelayMs, Target: site, Argument: query);
    }

    private static YakishAiParsedCommand? TryParseRestartApp(string input)
    {
        Match m = RestartAppRegex.Match(input);
        if (!m.Success) return null;

        string target = m.Groups["target"].Success && !string.IsNullOrWhiteSpace(m.Groups["target"].Value)
            ? m.Groups["target"].Value.Trim()
            : m.Groups["targetEn"].Value.Trim();

        string norm = NormalizeKeyForIntent(target);
        if (target.Length < 2 || norm is "pc" or "bilgisayar" or "bilgisayari" or "sistem" or "sistemi")
        {
            return null;
        }

        string clean = StripDisplaySuffix(target);
        return new(YakishAiCommandKind.RestartApp, $"{clean} yeniden başlatılacak", HintRun, SlowDelayMs, Target: target);
    }

    private static YakishAiParsedCommand? TryParseClose(string input)
    {
        Match mForce = ForceCloseTrRegex.Match(input);
        if (mForce.Success)
        {
            string target = mForce.Groups["target"].Value.Trim();
            if (target.Length >= 2)
            {
                string clean = StripDisplaySuffix(target);
                return new(YakishAiCommandKind.CloseApp, $"{clean} zorla kapatılacak", HintRun, SlowDelayMs, Target: target, ForceFlag: true);
            }
        }

        Match mCloseTr = CloseTrRegex.Match(input);
        if (mCloseTr.Success)
        {
            string target = mCloseTr.Groups["target"].Value.Trim();
            if (target.Length >= 2)
            {
                string clean = StripDisplaySuffix(target);
                return new(YakishAiCommandKind.CloseApp, $"{clean} kapatılacak (nazik)", HintRun, FastDelayMs, Target: target, ForceFlag: false);
            }
        }

        Match mCloseEn = CloseEnRegex.Match(input);
        if (mCloseEn.Success)
        {
            string verb = mCloseEn.Groups["verb"].Value.Trim();
            string target = mCloseEn.Groups["target"].Value.Trim();
            bool force = verb.Contains("force", StringComparison.OrdinalIgnoreCase) || verb.Equals("kill", StringComparison.OrdinalIgnoreCase);
            if (target.Length >= 2)
            {
                return new(
                    YakishAiCommandKind.CloseApp,
                    force ? $"{target} zorla kapatılacak" : $"{target} kapatılacak (nazik)",
                    HintRun,
                    force ? SlowDelayMs : FastDelayMs,
                    Target: target,
                    ForceFlag: force);
            }
        }

        return null;
    }

    private static YakishAiParsedCommand? TryParseOpen(string input, string key)
    {
        string? rawTarget = null;
        Match mTr = OpenTrRegex.Match(input);
        if (mTr.Success)
        {
            rawTarget = mTr.Groups["target"].Value.Trim();
        }
        else
        {
            Match mEn = OpenEnRegex.Match(input);
            if (mEn.Success)
            {
                rawTarget = mEn.Groups["target"].Value.Trim();
            }
        }

        if (rawTarget is { Length: >= 2 })
        {
            string strippedTarget = AppCatalogService.StripTurkishSuffixes(rawTarget);
            if (DirectSites.TryGetValue(strippedTarget, out var siteInfo) ||
                DirectSites.TryGetValue(NormalizeKeyForIntent(rawTarget), out siteInfo))
            {
                return new(YakishAiCommandKind.OpenUrl, $"{siteInfo.Label} açılacak", HintRun, FastDelayMs, Target: siteInfo.Url, Argument: siteInfo.Label);
            }

            string clean = StripDisplaySuffix(rawTarget);
            return new(YakishAiCommandKind.OpenAppOrFolder, $"{clean} açılacak", HintRun, FastDelayMs, Target: rawTarget);
        }

        // Bare direct site/folder shortcuts ("indirilenler", "masaustu", "cop kutusu")
        if (key is "indirilenler" or "masaustu" or "belgeler" or "cop kutusu" or "temp" or "appdata")
        {
            return new(YakishAiCommandKind.OpenAppOrFolder, $"{StripDisplaySuffix(input)} açılacak", HintRun, FastDelayMs, Target: input);
        }

        return null;
    }

    private static int ToSeconds(int amount, string unit) => unit.ToLowerInvariant() switch
    {
        "sn" or "saniye" or "sec" => amount,
        "dk" or "dakika" or "min" => amount * 60,
        "saat" or "sa" or "hr" or "h" => amount * 3600,
        _ => amount * 60
    };

    private static string FormatUnit(string unit) => unit.ToLowerInvariant() switch
    {
        "sn" or "saniye" or "sec" => "sn",
        "saat" or "sa" or "hr" or "h" => "saat",
        _ => "dk"
    };

    private static string StripDisplaySuffix(string target)
    {
        int idx = target.IndexOfAny(['\'', '’']);
        string core = idx > 0 ? target[..idx] : target;
        core = core.Trim();
        if (core.Length == 0) return target;
        return char.ToUpper(core[0]) + core[1..];
    }

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";
}
