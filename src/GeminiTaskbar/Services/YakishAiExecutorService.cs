using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;
using Clipboard = System.Windows.Clipboard;

namespace GeminiTaskbar.Services;

public sealed class YakishAiExecutorService
{
    private static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");

    private readonly AppCatalogService _catalog;
    private readonly LocalTimerService _timerService;
    private readonly WhatsAppAutomationService _whatsAppService;

    public YakishAiExecutorService(
        AppCatalogService catalog,
        LocalTimerService timerService,
        WhatsAppAutomationService whatsAppService)
    {
        _catalog = catalog;
        _timerService = timerService;
        _whatsAppService = whatsAppService;
    }

    public async Task<YakishAiExecutionResult> ExecuteAsync(
        YakishAiParsedCommand command,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return command.Kind switch
            {
                YakishAiCommandKind.OpenAppOrFolder => ExecuteOpen(command.Target),
                YakishAiCommandKind.OpenUrl => ExecuteOpenUrl(command.Target, command.Argument),
                YakishAiCommandKind.CloseApp => ExecuteClose(command.Target, command.ForceFlag),
                YakishAiCommandKind.RestartApp => await ExecuteRestartAppAsync(command.Target, cancellationToken).ConfigureAwait(false),
                YakishAiCommandKind.WebSearch => ExecuteWebSearch(command.Target, command.Argument),
                YakishAiCommandKind.SpotifySearch => ExecuteSpotifySearch(command.Argument),
                YakishAiCommandKind.MediaControl => ExecuteMediaControl(command.Target),
                YakishAiCommandKind.SetVolume => ExecuteSetVolume(command.NumericValue ?? 50),
                YakishAiCommandKind.AdjustVolume => ExecuteAdjustVolume(command.Target, command.NumericValue ?? 10),
                YakishAiCommandKind.SetBrightness => ExecuteSetBrightness(command.NumericValue ?? 50),
                YakishAiCommandKind.AdjustBrightness => ExecuteAdjustBrightness(command.Target, command.NumericValue ?? 15),
                YakishAiCommandKind.SystemAction => ExecuteSystemAction(command.Target),
                YakishAiCommandKind.WindowControl => ExecuteWindowControl(command.Target),
                YakishAiCommandKind.PowerAction => ExecutePowerAction(command.Target, command.NumericValue ?? 30),
                YakishAiCommandKind.SystemStatus => ExecuteSystemStatus(command.Target),
                YakishAiCommandKind.WhatsAppMessage => await _whatsAppService.SendOrDraftAsync(
                    command.Target,
                    command.Argument,
                    settings.YakishAiAutoSendWhatsApp,
                    cancellationToken).ConfigureAwait(false),
                YakishAiCommandKind.StartTimer => ExecuteStartTimer(command.NumericValue ?? 60, command.Argument),
                YakishAiCommandKind.CancelTimers => ExecuteCancelTimers(),
                YakishAiCommandKind.QuickUtility => await ExecuteQuickUtilityAsync(command.Target, command.Argument, command.NumericValue).ConfigureAwait(false),
                YakishAiCommandKind.QuickNote => ExecuteQuickNote(command.Target, command.Argument),
                YakishAiCommandKind.HelpInfo => new YakishAiExecutionResult(
                    true,
                    "Ses • Parlaklık • Aç/Kapat • Yeniden Başlat • Arama • WP",
                    "Örn: sesi %30 yap, chrome'u kapat, pil durumu, zar at, not al, 5 dk sayaç",
                    DisplayDurationMs: 5000),
                _ => new YakishAiExecutionResult(false, "Komut desteklenmiyor")
            };
        }
        catch (Exception ex)
        {
            return new YakishAiExecutionResult(false, "İşlem başarısız", ex.Message, 3000);
        }
    }

    private YakishAiExecutionResult ExecuteOpen(string rawTarget)
    {
        AppCatalogEntry? entry = _catalog.ResolveBestMatch(rawTarget);
        if (entry is null)
        {
            return new YakishAiExecutionResult(false, $"Bulunamadı: {rawTarget}", "Başlat Menüsü'nde eşleşen uygulama bulunamadı.", 2800);
        }

        if (entry.IsFolder && !entry.LaunchTarget.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(entry.LaunchTarget))
            {
                return new YakishAiExecutionResult(false, $"Klasör bulunamadı: {entry.DisplayName}");
            }
        }

        Process.Start(new ProcessStartInfo { FileName = entry.LaunchTarget, UseShellExecute = true });
        return new YakishAiExecutionResult(true, $"✓ {entry.DisplayName} açıldı");
    }

    private static YakishAiExecutionResult ExecuteOpenUrl(string url, string label)
    {
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        return new YakishAiExecutionResult(true, $"✓ {label} açıldı");
    }

    private async Task<YakishAiExecutionResult> ExecuteRestartAppAsync(string rawTarget, CancellationToken ct)
    {
        AppCatalogEntry? entry = _catalog.ResolveBestMatch(rawTarget);
        if (entry is null)
        {
            return new YakishAiExecutionResult(false, $"Bulunamadı: {rawTarget}");
        }

        _ = ExecuteClose(rawTarget, force: false);
        await Task.Delay(750, ct).ConfigureAwait(false);
        return ExecuteOpen(rawTarget);
    }

    private YakishAiExecutionResult ExecuteClose(string rawTarget, bool force)
    {
        AppCatalogEntry? entry = _catalog.ResolveBestMatch(rawTarget);
        string[] candidates = entry is { ProcessNames.Length: > 0 }
            ? entry.ProcessNames
            : [AppCatalogService.StripTurkishSuffixes(rawTarget).Replace(" ", string.Empty)];

        string displayName = entry?.DisplayName ?? AppCatalogService.StripTurkishSuffixes(rawTarget);

        var matchedProcesses = new List<Process>();
        foreach (string name in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (AppCatalogService.IsProtectedProcess(name))
            {
                return new YakishAiExecutionResult(
                    false,
                    $"Korumalı süreç: {name}",
                    "Kritik Windows süreçleri güvenlik nedeniyle kapatılamaz.",
                    2800);
            }

            try
            {
                matchedProcesses.AddRange(Process.GetProcessesByName(name));
            }
            catch
            {
                // Ignore inaccessible process enumerations.
            }
        }

        if (matchedProcesses.Count == 0)
        {
            return new YakishAiExecutionResult(false, $"{displayName} açık değil");
        }

        int actedCount = 0;
        try
        {
            foreach (Process proc in matchedProcesses)
            {
                if (proc.Id == Environment.ProcessId) continue;

                try
                {
                    if (force)
                    {
                        proc.Kill(entireProcessTree: true);
                        actedCount++;
                    }
                    else if (proc.MainWindowHandle != IntPtr.Zero && proc.CloseMainWindow())
                    {
                        actedCount++;
                    }
                }
                catch
                {
                    // Skip elevated/exiting processes.
                }
            }
        }
        finally
        {
            foreach (Process proc in matchedProcesses)
            {
                proc.Dispose();
            }
        }

        if (actedCount == 0 && !force)
        {
            return new YakishAiExecutionResult(
                false,
                $"{displayName} penceresi yok",
                $"Arka planda çalışıyor; \"{rawTarget} zorla kapat\" deneyebilirsiniz.",
                3200);
        }

        return new YakishAiExecutionResult(
            true,
            force
                ? $"✓ {displayName} zorla kapatıldı ({actedCount})"
                : $"✓ {displayName} kapatıldı ({actedCount} pencere)");
    }

    private static YakishAiExecutionResult ExecuteWebSearch(string site, string query)
    {
        string encoded = Uri.EscapeDataString(query);
        (string url, string label) = site.ToLowerInvariant() switch
        {
            "youtube" or "yt" or "yutub" => ($"https://www.youtube.com/results?search_query={encoded}", "YouTube"),
            "youtube music" or "yt music" => ($"https://music.youtube.com/search?q={encoded}", "YouTube Music"),
            "github" or "gh" => ($"https://github.com/search?q={encoded}", "GitHub"),
            "stackoverflow" or "so" => ($"https://stackoverflow.com/search?q={encoded}", "Stack Overflow"),
            "harita" or "haritalar" or "maps" or "map" => ($"https://www.google.com/maps/search/{encoded}", "Haritalar"),
            "wiki" or "wikipedia" => ($"https://tr.wikipedia.org/w/index.php?search={encoded}", "Wikipedia"),
            "reddit" => ($"https://www.reddit.com/search/?q={encoded}", "Reddit"),
            "x" or "twitter" => ($"https://x.com/search?q={encoded}", "X"),
            "trendyol" => ($"https://www.trendyol.com/sr?q={encoded}", "Trendyol"),
            "hepsiburada" => ($"https://www.hepsiburada.com/ara?q={encoded}", "Hepsiburada"),
            "amazon" => ($"https://www.amazon.com.tr/s?k={encoded}", "Amazon TR"),
            "eksi" or "eksisozluk" => ($"https://eksisozluk.com/?q={encoded}", "Ekşi Sözlük"),
            "sahibinden" => ($"https://www.sahibinden.com/kelime-ile-arama?query_text={encoded}", "Sahibinden"),
            "npm" => ($"https://www.npmjs.com/search?q={encoded}", "npm"),
            "nuget" => ($"https://www.nuget.org/packages?q={encoded}", "NuGet"),
            "pypi" => ($"https://pypi.org/search/?q={encoded}", "PyPI"),
            "mdn" => ($"https://developer.mozilla.org/en-US/search?q={encoded}", "MDN"),
            "netflix" => ($"https://www.netflix.com/search?q={encoded}", "Netflix"),
            "translate" => ($"https://translate.google.com/?sl=auto&tl=tr&text={encoded}", "Çeviri"),
            _ => ($"https://www.google.com/search?q={encoded}", "Google")
        };

        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        return new YakishAiExecutionResult(true, $"✓ {label}'da açıldı: {query}");
    }

    private static YakishAiExecutionResult ExecuteSpotifySearch(string query)
    {
        string uri = $"spotify:search:{Uri.EscapeDataString(query)}";
        Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        return new YakishAiExecutionResult(true, $"✓ Spotify'da aranıyor: {query}");
    }

    private static YakishAiExecutionResult ExecuteMediaControl(string target) => target switch
    {
        "play_pause" => RunChord(NativeMethods.VK_MEDIA_PLAY_PAUSE, "✓ Medya oynat / duraklat"),
        "next" => RunChord(NativeMethods.VK_MEDIA_NEXT_TRACK, "✓ Sonraki şarkı"),
        "prev" => RunChord(NativeMethods.VK_MEDIA_PREV_TRACK, "✓ Önceki şarkı"),
        _ => new YakishAiExecutionResult(false, "Bilinmeyen medya komutu")
    };

    private static YakishAiExecutionResult RunChord(ushort key, string message)
    {
        NativeMethods.SendKeyChord(key);
        return new YakishAiExecutionResult(true, message);
    }

    private static YakishAiExecutionResult ExecuteSetVolume(int percent) =>
        SystemAudioBrightnessService.TrySetMasterVolume(percent, out string? error)
            ? new YakishAiExecutionResult(true, $"✓ Ses %{Math.Clamp(percent, 0, 100)} yapıldı")
            : new YakishAiExecutionResult(false, "Ses ayarlanamadı", error);

    private static YakishAiExecutionResult ExecuteAdjustVolume(string action, int step) => action switch
    {
        "mute" => SystemAudioBrightnessService.TrySetMute(true, out string? errMute)
            ? new YakishAiExecutionResult(true, "✓ Ses kapatıldı (Sessiz)")
            : new YakishAiExecutionResult(false, "Ses kapatılamadı", errMute),
        "unmute" => SystemAudioBrightnessService.TrySetMute(false, out string? errUnmute)
            ? new YakishAiExecutionResult(true, "✓ Ses açıldı")
            : new YakishAiExecutionResult(false, "Ses açılamadı", errUnmute),
        "down" => SystemAudioBrightnessService.TryAdjustMasterVolume(-step, out int downVal, out string? errDown)
            ? new YakishAiExecutionResult(true, $"✓ Ses %{downVal} yapıldı (-{step}%)")
            : new YakishAiExecutionResult(false, "Ses kısılamadı", errDown),
        "up" => SystemAudioBrightnessService.TryAdjustMasterVolume(step, out int upVal, out string? errUp)
            ? new YakishAiExecutionResult(true, $"✓ Ses %{upVal} yapıldı (+{step}%)")
            : new YakishAiExecutionResult(false, "Ses artırılamadı", errUp),
        _ => new YakishAiExecutionResult(false, "Geçersiz ses komutu")
    };

    private static YakishAiExecutionResult ExecuteSetBrightness(int percent) =>
        SystemAudioBrightnessService.TrySetBrightness(percent, out string? error)
            ? new YakishAiExecutionResult(true, $"✓ Parlaklık %{Math.Clamp(percent, 0, 100)} yapıldı")
            : new YakishAiExecutionResult(false, "Parlaklık ayarlanamadı", error);

    private static YakishAiExecutionResult ExecuteAdjustBrightness(string action, int step)
    {
        int delta = action == "up" ? step : -step;
        return SystemAudioBrightnessService.TryAdjustBrightness(delta, out int newVal, out string? error)
            ? new YakishAiExecutionResult(true, $"✓ Parlaklık %{newVal} yapıldı")
            : new YakishAiExecutionResult(false, "Parlaklık ayarlanamadı", error);
    }

    private static YakishAiExecutionResult ExecuteWindowControl(string target)
    {
        switch (target)
        {
            case "show_desktop":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_D);
                return new YakishAiExecutionResult(true, "✓ Masaüstü gösterildi");
            case "snap_right":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_RIGHT);
                return new YakishAiExecutionResult(true, "✓ Pencere sağa yaslandı");
            case "snap_left":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_LEFT);
                return new YakishAiExecutionResult(true, "✓ Pencere sola yaslandı");
            case "task_view":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_TAB);
                return new YakishAiExecutionResult(true, "✓ Görev Görünümü açıldı");
            case "clipboard_history":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_V);
                return new YakishAiExecutionResult(true, "✓ Pano geçmişi açıldı");
            case "emoji":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_OEM_PERIOD);
                return new YakishAiExecutionResult(true, "✓ Emoji paneli açıldı");
            case "voice_typing":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_H);
                return new YakishAiExecutionResult(true, "✓ Sesle yazma açıldı");
            case "run_dialog":
                NativeMethods.SendKeyChord(NativeMethods.VK_LWIN, NativeMethods.VK_R);
                return new YakishAiExecutionResult(true, "✓ Çalıştır penceresi açıldı");
            default:
                return new YakishAiExecutionResult(false, "Bilinmeyen pencere komutu");
        }
    }

    private static YakishAiExecutionResult ExecutePowerAction(string target, int delaySeconds)
    {
        switch (target)
        {
            case "lock":
                _ = NativeMethods.LockWorkStation();
                return new YakishAiExecutionResult(true, "✓ Ekran kilitlendi");
            case "sleep":
                _ = NativeMethods.SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
                return new YakishAiExecutionResult(true, "✓ Uyku moduna alınıyor");
            case "shutdown_scheduled":
                Process.Start(new ProcessStartInfo("shutdown.exe", $"/s /t {delaySeconds}") { CreateNoWindow = true, UseShellExecute = false });
                return new YakishAiExecutionResult(true, $"✓ {delaySeconds} sn sonra kapatılacak", "İptal için: \"kapatmayı iptal et\"", 4000);
            case "restart_scheduled":
                Process.Start(new ProcessStartInfo("shutdown.exe", $"/r /t {delaySeconds}") { CreateNoWindow = true, UseShellExecute = false });
                return new YakishAiExecutionResult(true, $"✓ {delaySeconds} sn sonra yeniden başlatılacak", "İptal için: \"kapatmayı iptal et\"", 4000);
            case "abort_shutdown":
                Process.Start(new ProcessStartInfo("shutdown.exe", "/a") { CreateNoWindow = true, UseShellExecute = false });
                return new YakishAiExecutionResult(true, "✓ Zamanlı kapatma iptal edildi");
            default:
                return new YakishAiExecutionResult(false, "Bilinmeyen güç komutu");
        }
    }

    private YakishAiExecutionResult ExecuteSystemStatus(string target)
    {
        switch (target)
        {
            case "time":
                return new YakishAiExecutionResult(true, $"🕒 {DateTime.Now.ToString("HH:mm:ss", TrCulture)}", DateTime.Now.ToString("dd MMMM yyyy dddd", TrCulture), 3500);
            case "date":
                return new YakishAiExecutionResult(true, $"📅 {DateTime.Now.ToString("dd MMMM yyyy", TrCulture)}", DateTime.Now.ToString("dddd • HH:mm", TrCulture), 3500);
            case "hostname":
                string host = Environment.MachineName;
                Application.Current.Dispatcher.Invoke(() => { try { Clipboard.SetText(host); } catch { } });
                return new YakishAiExecutionResult(true, $"✓ {host}", "Panoya kopyalandı", 3000);
            case "battery":
                if (NativeMethods.GetSystemPowerStatus(out NativeMethods.SYSTEM_POWER_STATUS sps) && sps.BatteryLifePercent <= 100)
                {
                    string state = sps.ACLineStatus == 1 ? "Şarjda" : "Pilde";
                    return new YakishAiExecutionResult(true, $"🔋 Pil: %{sps.BatteryLifePercent} ({state})", null, 3500);
                }

                return new YakishAiExecutionResult(true, "🔌 Masaüstü güç kaynağı (pil yok)", null, 3000);
            case "ram":
                var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
                if (NativeMethods.GlobalMemoryStatusEx(ref mem))
                {
                    double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                    return new YakishAiExecutionResult(true, $"RAM: %{mem.dwMemoryLoad} ({usedGb:0.0} / {totalGb:0.0} GB)", null, 4000);
                }

                return new YakishAiExecutionResult(false, "RAM bilgisi okunamadı");
            case "disk":
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                double totalDiskGb = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                return new YakishAiExecutionResult(true, $"{drive.Name} {freeGb:0.0} GB boş / {totalDiskGb:0.0} GB", null, 4000);
            case "audio_brightness":
                bool hasVol = SystemAudioBrightnessService.TryGetMasterVolume(out int vol, out bool muted, out _);
                bool hasBr = SystemAudioBrightnessService.TryGetBrightness(out int br, out _);
                string volText = hasVol ? (muted ? $"Ses: %{vol} (Sessiz)" : $"Ses: %{vol}") : "Ses: ?";
                string brText = hasBr ? $"Parlaklık: %{br}" : "Parlaklık: N/A";
                return new YakishAiExecutionResult(true, $"{volText} • {brText}", null, 3500);
            case "timers":
                int count = _timerService.ActiveCount;
                return new YakishAiExecutionResult(true, count > 0 ? $"⏰ {count} aktif sayaç var" : "Aktif sayaç yok", null, 2800);
            case "summary":
                var m = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
                _ = NativeMethods.GlobalMemoryStatusEx(ref m);
                bool hasBat = NativeMethods.GetSystemPowerStatus(out NativeMethods.SYSTEM_POWER_STATUS bat) && bat.BatteryLifePercent <= 100;
                string batPart = hasBat ? $" • Pil %{bat.BatteryLifePercent}" : string.Empty;
                return new YakishAiExecutionResult(true, $"{Environment.MachineName} • RAM %{m.dwMemoryLoad}{batPart}", $"{Environment.ProcessorCount} mantıksal çekirdek • {Environment.OSVersion.Version}", 4500);
            default:
                return new YakishAiExecutionResult(false, "Bilinmeyen durum sorgusu");
        }
    }

    private static YakishAiExecutionResult ExecuteSystemAction(string target)
    {
        if (target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
            return new YakishAiExecutionResult(true, "✓ Ayarlar açıldı");
        }

        switch (target)
        {
            case "taskmgr":
                Process.Start(new ProcessStartInfo { FileName = "taskmgr.exe", UseShellExecute = true });
                return new YakishAiExecutionResult(true, "✓ Görev Yöneticisi açıldı");
            case "devmgmt.msc":
                Process.Start(new ProcessStartInfo { FileName = "devmgmt.msc", UseShellExecute = true });
                return new YakishAiExecutionResult(true, "✓ Aygıt Yöneticisi açıldı");
            case "screenshot":
                Process.Start(new ProcessStartInfo { FileName = "ms-screenclip:", UseShellExecute = true });
                return new YakishAiExecutionResult(true, "✓ Ekran Alıntısı açıldı");
            case "empty_recycle_bin":
                uint hr = NativeMethods.SHEmptyRecycleBinW(
                    IntPtr.Zero,
                    null,
                    NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);
                return hr == 0 || hr == 0x8000FFFF
                    ? new YakishAiExecutionResult(true, "✓ Çöp Kutusu boşaltıldı")
                    : new YakishAiExecutionResult(false, "Çöp Kutusu boşaltılamadı");
            default:
                return new YakishAiExecutionResult(false, "Bilinmeyen sistem komutu");
        }
    }

    private YakishAiExecutionResult ExecuteStartTimer(int seconds, string label)
    {
        _timerService.StartTimer(TimeSpan.FromSeconds(seconds), label);
        string formatted = seconds >= 3600
            ? $"{seconds / 3600.0:0.#} saat"
            : seconds >= 60
                ? $"{seconds / 60.0:0.#} dk"
                : $"{seconds} sn";
        return new YakishAiExecutionResult(true, $"✓ {formatted} sayaç başlatıldı", label, 2800);
    }

    private YakishAiExecutionResult ExecuteCancelTimers()
    {
        int count = _timerService.CancelAll();
        return count > 0
            ? new YakishAiExecutionResult(true, $"✓ {count} sayaç iptal edildi")
            : new YakishAiExecutionResult(true, "Aktif sayaç yok");
    }

    private static YakishAiExecutionResult ExecuteQuickNote(string action, string noteText)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Yakishi",
            "GeminiTaskbar");
        Directory.CreateDirectory(folder);
        string filePath = Path.Combine(folder, "YakishAI_Notlar.txt");

        if (action == "open")
        {
            if (!File.Exists(filePath))
            {
                File.WriteAllText(filePath, string.Empty);
            }

            Process.Start(new ProcessStartInfo { FileName = filePath, UseShellExecute = true });
            return new YakishAiExecutionResult(true, "✓ Not dosyası açıldı");
        }

        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm}] {noteText}{Environment.NewLine}";
        File.AppendAllText(filePath, line);
        return new YakishAiExecutionResult(true, "✓ Not kaydedildi", "Açmak için: \"notları aç\"", 2800);
    }

    private static async Task<YakishAiExecutionResult> ExecuteQuickUtilityAsync(string target, string argument, int? numericValue)
    {
        switch (target)
        {
            case "local_ip":
            {
                string? ip = GetLocalIpv4Address();
                if (string.IsNullOrEmpty(ip)) return new YakishAiExecutionResult(false, "Yerel IP bulunamadı");
                await CopyTextAsync(ip).ConfigureAwait(false);
                return new YakishAiExecutionResult(true, $"✓ IP kopyalandı: {ip}", null, 3000);
            }
            case "uuid":
            {
                string id = Guid.NewGuid().ToString();
                await CopyTextAsync(id).ConfigureAwait(false);
                return new YakishAiExecutionResult(true, $"✓ UUID kopyalandı: {id[..8]}…", null, 2800);
            }
            case "random_token":
            {
                int len = Math.Clamp(numericValue ?? 20, 6, 64);
                string value = GenerateRandomString(len);
                await CopyTextAsync(value).ConfigureAwait(false);
                return new YakishAiExecutionResult(true, $"✓ {len} karakterlik güçlü değer kopyalandı", null, 2800);
            }
            case "dice":
            {
                int roll = RandomNumberGenerator.GetInt32(1, 7);
                return new YakishAiExecutionResult(true, $"🎲 Zar sonucu: {roll}", null, 3500);
            }
            case "coin":
            {
                string side = RandomNumberGenerator.GetInt32(0, 2) == 0 ? "Yazı" : "Tura";
                return new YakishAiExecutionResult(true, $"🪙 Sonuç: {side}", null, 3500);
            }
            case "random_range":
            {
                string[] parts = argument.Split(':');
                if (parts.Length == 2 && int.TryParse(parts[0], out int min) && int.TryParse(parts[1], out int max) && max > min)
                {
                    int picked = RandomNumberGenerator.GetInt32(min, max + 1);
                    await CopyTextAsync(picked.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    return new YakishAiExecutionResult(true, $"🎯 Seçilen sayı: {picked}", "Panoya kopyalandı", 3500);
                }

                return new YakishAiExecutionResult(false, "Geçersiz aralık");
            }
            case "clear_clipboard":
            {
                await Application.Current.Dispatcher.InvokeAsync(() => { try { Clipboard.Clear(); } catch { } });
                return new YakishAiExecutionResult(true, "✓ Pano temizlendi");
            }
            case "clip_upper":
                return await TransformClipboardAsync(s => s.ToUpper(TrCulture), "✓ Pano BÜYÜK harfe çevrildi").ConfigureAwait(false);
            case "clip_lower":
                return await TransformClipboardAsync(s => s.ToLower(TrCulture), "✓ Pano küçük harfe çevrildi").ConfigureAwait(false);
            case "clip_count":
            {
                string? text = await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch { return null; }
                });
                if (string.IsNullOrEmpty(text))
                {
                    return new YakishAiExecutionResult(false, "Panoda metin yok");
                }

                int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                return new YakishAiExecutionResult(true, $"{words} kelime • {text.Length} karakter", null, 3800);
            }
            default:
                return new YakishAiExecutionResult(false, "Bilinmeyen araç");
        }
    }

    private static async Task<YakishAiExecutionResult> TransformClipboardAsync(Func<string, string> transform, string successMsg)
    {
        bool ok = await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!Clipboard.ContainsText()) return false;
                Clipboard.SetText(transform(Clipboard.GetText()));
                return true;
            }
            catch
            {
                return false;
            }
        });

        return ok
            ? new YakishAiExecutionResult(true, successMsg)
            : new YakishAiExecutionResult(false, "Panoda dönüştürülecek metin yok");
    }

    private static async Task CopyTextAsync(string text)
    {
        await Application.Current.Dispatcher.InvokeAsync(() => { try { Clipboard.SetText(text); } catch { } });
    }

    private static string GenerateRandomString(int length)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!@#$%&*_-+";
        Span<char> chars = stackalloc char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }

    private static string? GetLocalIpv4Address()
    {
        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up ||
                ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties props = ni.GetIPProperties();
            foreach (UnicastIPAddressInformation addr in props.UnicastAddresses)
            {
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(addr.Address))
                {
                    return addr.Address.ToString();
                }
            }
        }

        return null;
    }
}
