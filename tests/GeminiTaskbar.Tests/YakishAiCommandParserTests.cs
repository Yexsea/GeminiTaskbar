using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class YakishAiCommandParserTests
{
    [Theory]
    [InlineData("chrome'u", "chrome")]
    [InlineData("spotify'ı", "spotify")]
    [InlineData("indirilenleri", "indirilenler")]
    [InlineData("discordu", "discord")]
    [InlineData("vs code'u", "vs code")]
    [InlineData("chrome", "chrome")]
    [InlineData("vscode", "vscode")]
    [InlineData("brave", "brave")]
    [InlineData("hesap makinesini", "hesap makinesi")]
    [InlineData("belgeleri", "belgeler")]
    public void AppCatalog_StripTurkishSuffixes_HandlesApostropheAndPlainSuffixes(string input, string expected)
    {
        Assert.Equal(expected, AppCatalogService.StripTurkishSuffixes(input));
    }

    [Theory]
    [InlineData("explorer", true)]
    [InlineData("explorer.exe", true)]
    [InlineData("GeminiTaskbar", true)]
    [InlineData("svchost", true)]
    [InlineData("csrss", true)]
    [InlineData("chrome", false)]
    [InlineData("spotify", false)]
    [InlineData("discord", false)]
    public void AppCatalog_IsProtectedProcess_BlocksCriticalSystemProcesses(string name, bool expectedProtected)
    {
        Assert.Equal(expectedProtected, AppCatalogService.IsProtectedProcess(name));
    }

    [Theory]
    [InlineData("spotify'ı aç", "spotify'ı")]
    [InlineData("indirilenleri aç", "indirilenleri")]
    [InlineData("hesap makinesini başlat", "hesap makinesini")]
    [InlineData("open vscode", "vscode")]
    [InlineData("launch notepad", "notepad")]
    public void Parser_OpenAppOrFolder_MatchesWithFastDelay(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.OpenAppOrFolder, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        Assert.Equal(YakishAiCommandParser.FastDelayMs, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("chrome'u kapat", false, YakishAiCommandParser.FastDelayMs)]
    [InlineData("discord'u zorla kapat", true, YakishAiCommandParser.SlowDelayMs)]
    [InlineData("spotify sonlandır", true, YakishAiCommandParser.SlowDelayMs)]
    [InlineData("close spotify", false, YakishAiCommandParser.FastDelayMs)]
    [InlineData("force close chrome", true, YakishAiCommandParser.SlowDelayMs)]
    public void Parser_CloseApp_DistinguishesGracefulAndForce(string input, bool expectedForce, int expectedDelay)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.CloseApp, cmd.Kind);
        Assert.Equal(expectedForce, cmd.ForceFlag);
        Assert.Equal(expectedDelay, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("sesi %30 yap", 30)]
    [InlineData("ses 50", 50)]
    [InlineData("volume 75", 75)]
    [InlineData("sesi 0 yap", 0)]
    [InlineData("sesi %100 yap", 100)]
    public void Parser_SetVolume_ExtractsPercent(string input, int expectedPct)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SetVolume, cmd.Kind);
        Assert.Equal(expectedPct, cmd.NumericValue);
        Assert.Equal(YakishAiCommandParser.FastDelayMs, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("sesi kapat", "mute", null)]
    [InlineData("sustur", "mute", null)]
    [InlineData("sesi aç", "unmute", null)]
    [InlineData("sesi kıs", "down", 10)]
    [InlineData("sesi artır", "up", 10)]
    [InlineData("sesi arttır", "up", 10)]
    [InlineData("lütfen sesi biraz arttırır mısın", "up", 5)]
    [InlineData("sesi 25 arttır", "up", 25)]
    [InlineData("sesi 15 kıs", "down", 15)]
    [InlineData("sesi çok kıs", "down", 25)]
    [InlineData("sesi yükselt", "up", 10)]
    [InlineData("sesi azalt", "down", 10)]
    [InlineData("sesi alçalt", "down", 10)]
    public void Parser_AdjustVolume_RecognizesMuteAndStepCommands(string input, string expectedTarget, int? expectedStep)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.AdjustVolume, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        if (expectedStep.HasValue)
        {
            Assert.Equal(expectedStep.Value, cmd.NumericValue);
        }
    }

    [Theory]
    [InlineData("sesi fulle", 100)]
    [InlineData("sesi yarıya indir", 50)]
    [InlineData("sesi 80e çıkar", 80)]
    [InlineData("sesi 20ye düşür", 20)]
    public void Parser_SetVolumePresets_Recognized(string input, int expectedPct)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SetVolume, cmd.Kind);
        Assert.Equal(expectedPct, cmd.NumericValue);
    }

    [Theory]
    [InlineData("parlaklığı arttır", "up", 15)]
    [InlineData("parlaklığı biraz kıs", "down", 10)]
    [InlineData("ekranı karart", "down", 20)]
    [InlineData("ekranı aydınlat", "up", 20)]
    [InlineData("parlaklığı 25 düşür", "down", 25)]
    public void Parser_AdjustBrightness_Recognized(string input, string expectedTarget, int expectedStep)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.AdjustBrightness, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        Assert.Equal(expectedStep, cmd.NumericValue);
    }

    [Theory]
    [InlineData("pil durumu", "battery")]
    [InlineData("şarj kaç", "battery")]
    [InlineData("ram durumu", "ram")]
    [InlineData("disk durumu", "disk")]
    [InlineData("saat kaç", "time")]
    [InlineData("bugün günlerden ne", "date")]
    [InlineData("ses durumu", "audio_brightness")]
    [InlineData("sistem bilgisi", "summary")]
    public void Parser_SystemStatus_Recognized(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SystemStatus, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Theory]
    [InlineData("masaüstünü göster", "show_desktop")]
    [InlineData("pencereyi sağa yasla", "snap_right")]
    [InlineData("pencereyi sola yasla", "snap_left")]
    [InlineData("pano geçmişi", "clipboard_history")]
    [InlineData("emoji aç", "emoji")]
    [InlineData("görev görünümü", "task_view")]
    public void Parser_WindowControl_Recognized(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.WindowControl, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Theory]
    [InlineData("bilgisayarı uyut", "sleep")]
    [InlineData("bilgisayarı kapat", "shutdown_scheduled")]
    [InlineData("bilgisayarı yeniden başlat", "restart_scheduled")]
    [InlineData("kapatmayı iptal et", "abort_shutdown")]
    [InlineData("30 dk sonra bilgisayarı kapat", "shutdown_scheduled")]
    public void Parser_PowerAction_Recognized(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.PowerAction, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Theory]
    [InlineData("not al süt al", "append", "süt al")]
    [InlineData("notları aç", "open", "")]
    public void Parser_QuickNote_Recognized(string input, string expectedTarget, string expectedArg)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.QuickNote, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        Assert.Equal(expectedArg, cmd.Argument);
    }

    [Theory]
    [InlineData("chrome'u yeniden başlat", "chrome'u")]
    [InlineData("restart spotify", "spotify")]
    public void Parser_RestartApp_Recognized(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.RestartApp, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Theory]
    [InlineData("youtube aç", "https://www.youtube.com")]
    [InlineData("github aç", "https://github.com")]
    [InlineData("gmail aç", "https://mail.google.com")]
    [InlineData("chatgpt aç", "https://chatgpt.com")]
    public void Parser_OpenDirectWebsite_Recognized(string input, string expectedUrl)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.OpenUrl, cmd.Kind);
        Assert.Equal(expectedUrl, cmd.Target);
    }

    [Theory]
    [InlineData("trendyolda kulaklık ara", "trendyol", "kulaklık")]
    [InlineData("ekşide ankara oku", "eksi", "ankara")]
    [InlineData("yt lofi hip hop", "yt", "lofi hip hop")]
    [InlineData("gh wpf taskbar", "gh", "wpf taskbar")]
    [InlineData("so c# async await", "so", "c# async await")]
    public void Parser_DeepSiteSearches_Recognized(string input, string expectedSite, string expectedQuery)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.WebSearch, cmd.Kind);
        Assert.Equal(expectedSite, cmd.Target);
        Assert.Equal(expectedQuery, cmd.Argument);
    }

    [Theory]
    [InlineData("16 haneli şifre üret", "random_token", 16)]
    [InlineData("zar at", "dice", null)]
    [InlineData("yazı tura", "coin", null)]
    [InlineData("panoyu büyük harf yap", "clip_upper", null)]
    [InlineData("panoyu küçük harf yap", "clip_lower", null)]
    public void Parser_ExtraQuickUtilities_Recognized(string input, string expectedTarget, int? expectedLen)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.QuickUtility, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        if (expectedLen.HasValue)
        {
            Assert.Equal(expectedLen.Value, cmd.NumericValue);
        }
    }

    [Fact]
    public void Parser_CombinedTimer_ComputesTotalSeconds()
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse("1 saat 30 dk sayaç");
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.StartTimer, cmd.Kind);
        Assert.Equal(5400, cmd.NumericValue);
    }

    [Fact]
    public void Parser_WhatsAppContactFirst_Recognized()
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse("Ahmet'e whatsapp'tan nasılsın yaz");
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.WhatsAppMessage, cmd.Kind);
        Assert.Equal("Ahmet", cmd.Target);
        Assert.Equal("nasılsın", cmd.Argument);
    }

    [Fact]
    public void Parser_Help_Recognized()
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse("neler yapabilirsin");
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.HelpInfo, cmd.Kind);
    }

    [Theory]
    [InlineData("parlaklığı %40 yap", 40)]
    [InlineData("parlaklık 80", 80)]
    [InlineData("brightness 60", 60)]
    public void Parser_SetBrightness_ExtractsPercent(string input, int expectedPct)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SetBrightness, cmd.Kind);
        Assert.Equal(expectedPct, cmd.NumericValue);
    }

    [Theory]
    [InlineData("müziği durdur", "play_pause")]
    [InlineData("devam et", "play_pause")]
    [InlineData("sonraki şarkı", "next")]
    [InlineData("önceki şarkı", "prev")]
    public void Parser_MediaControl_MatchesPlaybackCommands(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.MediaControl, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Fact]
    public void Parser_SpotifySearch_MatchesWithSlowDelay()
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse("spotify'da Duman ara");
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SpotifySearch, cmd.Kind);
        Assert.Equal("Duman", cmd.Argument);
        Assert.Equal(YakishAiCommandParser.SlowDelayMs, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("youtube'da lofi ara", "youtube", "lofi")]
    [InlineData("github'da wpf ara", "github", "wpf")]
    [InlineData("google'da hava durumu ara", "google", "hava durumu")]
    [InlineData("haritada Kadıköy göster", "harita", "Kadıköy")]
    [InlineData("çevir hello world", "translate", "hello world")]
    public void Parser_WebSearch_ExtractsSiteAndQuery(string input, string expectedSite, string expectedQuery)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.WebSearch, cmd.Kind);
        Assert.Equal(expectedSite, cmd.Target);
        Assert.Equal(expectedQuery, cmd.Argument);
        Assert.Equal(YakishAiCommandParser.SlowDelayMs, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("whatsapp'tan Ahmet'e yarın geliyorum yaz", "Ahmet", "yarın geliyorum")]
    [InlineData("wp'den Annem'e tamam mesaj at", "Annem", "tamam")]
    public void Parser_WhatsAppMessage_ExtractsContactAndMessage(string input, string expectedContact, string expectedMsg)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.WhatsAppMessage, cmd.Kind);
        Assert.Equal(expectedContact, cmd.Target);
        Assert.Equal(expectedMsg, cmd.Argument);
        Assert.Equal(YakishAiCommandParser.SlowDelayMs, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("10 dk sonra fırını kapat diye uyar", 600, "fırını kapat", YakishAiCommandParser.SlowDelayMs)]
    [InlineData("5 dk sayaç", 300, "5 dk doldu!", YakishAiCommandParser.FastDelayMs)]
    [InlineData("45 sn zamanlayıcı", 45, "45 sn doldu!", YakishAiCommandParser.FastDelayMs)]
    [InlineData("1 saat alarm", 3600, "1 saat doldu!", YakishAiCommandParser.FastDelayMs)]
    public void Parser_StartTimer_ComputesSecondsAndLabel(string input, int expectedSec, string expectedLabel, int expectedDelay)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.StartTimer, cmd.Kind);
        Assert.Equal(expectedSec, cmd.NumericValue);
        Assert.Equal(expectedLabel, cmd.Argument);
        Assert.Equal(expectedDelay, cmd.AutoExecuteDelayMs);
    }

    [Fact]
    public void Parser_CancelTimers_Matches()
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse("sayacı iptal et");
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.CancelTimers, cmd.Kind);
    }

    [Theory]
    [InlineData("bluetooth aç", "ms-settings:bluetooth", YakishAiCommandParser.FastDelayMs)]
    [InlineData("wifi ayarları", "ms-settings:network-wifi", YakishAiCommandParser.FastDelayMs)]
    [InlineData("görev yöneticisi", "taskmgr", YakishAiCommandParser.FastDelayMs)]
    [InlineData("çöp kutusunu boşalt", "empty_recycle_bin", YakishAiCommandParser.SlowDelayMs)]
    public void Parser_SystemAction_MatchesAndUsesSafeDelay(string input, string expectedTarget, int expectedDelay)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.SystemAction, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
        Assert.Equal(expectedDelay, cmd.AutoExecuteDelayMs);
    }

    [Theory]
    [InlineData("ip adresim", "local_ip")]
    [InlineData("uuid üret", "uuid")]
    [InlineData("panoyu temizle", "clear_clipboard")]
    public void Parser_QuickUtility_Matches(string input, string expectedTarget)
    {
        YakishAiParsedCommand? cmd = YakishAiCommandParser.TryParse(input);
        Assert.NotNull(cmd);
        Assert.Equal(YakishAiCommandKind.QuickUtility, cmd.Kind);
        Assert.Equal(expectedTarget, cmd.Target);
    }

    [Fact]
    public void AiProviderMetadata_Cycle_SkipsYakishAiWhenDisabled()
    {
        Assert.Equal(AiProvider.Gemini, AiProviderMetadata.Next(AiProvider.ChatGpt, includeYakishAi: false));
        Assert.Equal(AiProvider.ChatGpt, AiProviderMetadata.Previous(AiProvider.Gemini, includeYakishAi: false));

        Assert.Equal(AiProvider.YakishAi, AiProviderMetadata.Next(AiProvider.ChatGpt, includeYakishAi: true));
        Assert.Equal(AiProvider.Gemini, AiProviderMetadata.Next(AiProvider.YakishAi, includeYakishAi: true));
        Assert.Equal(AiProvider.YakishAi, AiProviderMetadata.Previous(AiProvider.Gemini, includeYakishAi: true));
        Assert.Equal(AiProvider.ChatGpt, AiProviderMetadata.Previous(AiProvider.YakishAi, includeYakishAi: true));
    }

    [Fact]
    public void AppSettings_Normalize_FallsBackToGeminiWhenYakishAiDisabled()
    {
        var disabled = new AppSettings
        {
            EnableExperimentalYakishAi = false,
            ActiveProvider = "YakishAi"
        };
        disabled.Normalize();
        Assert.Equal("Gemini", disabled.ActiveProvider);

        var enabled = new AppSettings
        {
            EnableExperimentalYakishAi = true,
            ActiveProvider = "YakishAi"
        };
        enabled.Normalize();
        Assert.Equal("YakishAi", enabled.ActiveProvider);
    }

    [Fact]
    public void AppSettings_Defaults_YakishAiAndAutoSendAreOff()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.EnableExperimentalYakishAi);
        Assert.False(defaults.YakishAiAutoSendWhatsApp);
    }
}
