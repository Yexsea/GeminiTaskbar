# GeminiTaskbar

Windows görev çubuğu üzerine yerleşen; çoklu sağlayıcı destekli, animasyonlu hızlı soru çubuğu ve canlı yanıt aracı.
A Windows taskbar overlay bar with multi-provider quick answers, animated placeholders, instant local calculations, and smart resource management.

---

## 🇹🇷 Türkçe

### Özellikler

- **Görev çubuğu entegrasyonu:** Görev çubuğunun arama alanını takip ederek üzerine veya boşluğa hizalanır; yazı yazdıkça otomatik genişler (`AutoExpand`). Uyku/uyanma (sleep/wake) sonrasında görev çubuğu ve kısayol bağlantısını otomatik kurtarır.
- **Çoklu sağlayıcı desteği & imza renkler:** Sağ tık menüsü, boşken `Tab` veya `Ctrl + 1·2·3` ile **Gemini** (`agy`), **Claude** (`claude`) ve **ChatGPT** (`codex`) arasında anında geçiş yapabilir; her sağlayıcı kendi logosunu, vurgu imzasını ve kenarlık renk paletini kullanır.
- **Deneysel: YakishAI yerel komut asistanı (`0 MB`, `Ctrl + 4`):** Ayarlar'dan isteğe bağlı etkinleştirilebilen 4. yerel asistan. Hiçbir yerel dil modeli indirmeden uygulama/klasör açma ve nazik/zorla kapatma, kesin ses ve parlaklık yüzdesi, medya/Spotify kontrolü, 20+ site içi hızlı arama, pencere/güç yönetimi, anlık sistem durumu (`pil`, `ram`, `disk`, `saat`), zamanlayıcı/notlar ve güvenli taslak modlu WhatsApp otomasyonu sunar (yalnızca `Enter` ile çalışır).
- **Windows 11 Fluent Hızlı Yanıt penceresi (`QuickAnswerWindow`):**
  - Windows 11 yerel flyout estetiğinde sadeleştirilmiş başlık (`Segoe Fluent Icons` tuşları), 2 px akış çubuğu, sağa hizalı kullanıcı mesaj balonları ve zengin **Markdown** (başlık, alıntı, liste, tek tıkla kopyalanabilen kod blokları) ile canlı akış sunar.
  - **Tek noktadan çok turlu sohbet:** Tüm sorular ve devam mesajları doğrudan alttaki görev çubuğu alanından yazılır; Hızlı Yanıt penceresi odağı çalmadan yukarıda açılır ve aynı sohbette kesintisiz devam eder.
  - **Terminalde devam (`>_`):** Mevcut konuşmayı Windows Terminal / PowerShell içinde etkileşimli olarak sürdürür.
  - **Sabitle & sürüklenebilir başlık** ile pencereyi ekranda istediğiniz yere taşıyıp açık tutabilirsiniz.
  - **Sıcak kalıcı Gemini oturumu & izole çalışma dizini:** Çubuğa odaklandığınızda arka planda sıcak `agy` (`--input-format stream-json`) oturumu hazırlanır; ilk ve takip turları soğuk başlatma beklemeden (~2–3× daha hızlı) ve yeni süreç/CMD açmadan yanıt verir, 90 sn boşta kalınca otomatik kapanarak RAM'i serbest bırakır.
  - **Başsız ConPTY + görünmez Win32 masaüstü izolasyonu** ile `agy`, `claude`, `codex` arka planda siyah pencere parlaması olmadan çalışır; pencere erken kapatıldığında işlem ağacı Win32 Job Object ile anında sonlandırılır.
- **Masaüstü otomasyon akışı:** İsteğe bağlı olarak masaüstü istemcisini açıp panoyu (metin dışı veriler dahil) koruyarak yapıştırma/gönderim ve yeni sohbet başlatma işlemlerini yürütür.
- **Anlık önizleme balonu (`PreviewBubbleWindow`):**
  - **Matematik:** Güvenli ifade ayrıştırıcı (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) ve yüzde ifadeleri (`15% of 800`, `800'ün %15'i`).
  - **Birim dönüştürme:** Uzunluk, kütle, sıcaklık, veri boyutu (1024 tabanlı) ve zaman birimleri (`100 km to mi`, `100 km->mi`).
  - **URL algılama:** Bağlantılar (`localhost` dahil) için uygulama içi güvenli içerik çekimi ile tüm sağlayıcılarda hızlı özetleme veya Türkçeye çevirme.
- **Çok satırlı giriş, sesli giriş & yapılandırılabilir genel kısayol:** Çok satırlı giriş penceresi (`MultilineInputWindow`), sağlayıcıdan bağımsız **`Win + H` Windows Sesle Yazma** mikrofon butonu ve Ayarlar'dan seçilebilen genel odak kısayolu (varsayılan **`Ctrl + Alt + Space`** — VS Code / Visual Studio / Excel ile çakışmaz).
- **Tam Açık/Koyu tema uyumu (6 tema):** `GeminiGlass` (yarı saydam cam), `Auto` (Windows 11 koyu/açık otomatik), `OledBlack`, `NeonPurple`, `IceWhite` ve `SystemAccent` (Windows vurgu rengi) — ana çubuk, açılır pencereler ve **Ayarlar penceresi** dahil tüm yüzeylere canlı önizleme ile uygulanır.
- **Görsel efektler:** Aurora kenarlık, manyetik logo, akıcı imleç (`SmoothCaret`), parıltı dağılma efekti (`SparkleDissolve`) ve özelleştirilebilir yazma/düşme hızları.
- **Bağlama duyarlı dinamik placeholder'lar:** Her sağlayıcı önce kendi mesajını gösterir; ardından günün saatine ve öndeki aktif uygulamaya göre önerilen metinleri rastgele sırada döndürür.
- **Pil ve oyun modu (`PowerAndGameMonitorService`):** Saf Win32 (`GetSystemPowerStatus` + `CreateToolhelp32Snapshot`) kullanarak pilde animasyonları kısar; tam ekran D3D veya bilinen oyunlar algılandığında animasyonları duraklatır (DND).
- **Saf Win32 sistem tepsisi, ayarlar ve DPI:** WinForms bağımlılığı olmadan `Shell_NotifyIconW` sistem tepsisi menüsü, CLI durum kontrolüne sahip ayarlar penceresi, tekil `HKCU\Run` otomatik başlatma, Per-Monitor V2 DPI desteği ve **`290+` birim testi**.

### Klavye Kısayolları

| Kısayol | İşlev |
| :--- | :--- |
| `Ctrl + Alt + Space` *(değiştirilebilir)* | Her yerden çubuğa odaklan |
| `↑` / `↓` | Önceki istem geçmişinde gezin |
| `Tab` (boşken) / `Ctrl + 1·2·3·4` | Sağlayıcı değiştir (Gemini / Claude / ChatGPT / YakishAI) |
| `Shift + Enter` | Çok satırlı editör / yeni satır |
| `Alt + Enter` | Masaüstü Gemini uygulaması |
| `Ctrl + Shift + C` | Hızlı Yanıt'ta son yanıtı kopyala |

### Sistem Kaynak Kullanımı (Ölçüm Raporu)

> **Ölçüm ortamı:** Windows 11 (x64), .NET 9.0 WPF (saf Win32 tepsi, ConPTY + görünmez masaüstü CLI izolasyonu)

#### Canlı Süreç Ölçümleri (Boşta / Görev Çubuğunda Beklerken)

| Metrik | Değer |
| :--- | :--- |
| Working Set (RAM) | ~165 MB |
| Private Memory | ~108 MB |
| CPU Kullanımı (boşta ortalama) | ~0.04% |
| Handle Sayısı | ~550 |

#### Dağıtım Boyutları

| Paket Türü | Yaklaşık Boyut |
| :--- | :--- |
| Self-contained tek dosya kurulum (`GeminiTaskbar-Setup-1.6.0.exe`, .NET 9 gömülü) | ~55.5 MB |
| Framework-dependent tek dosya publish (`.NET 9 Desktop Runtime` kurulu sistemlerde) | ~0.6 MB |

**Performans notları:**

- Boşta beklerken CPU tüketimi ihmal edilebilir düzeydedir (%0.04).
- Pilde çalışırken pil tasarrufu modu, oyun algılandığında ise animasyonları duraklatma modu (DND) aktiftir.
- Hızlı Yanıt (`agy` / `claude` / `codex`) kullanıldığında yalnızca sorgu süresince ilgili CLI aracı arka planda çalışır; pencere erken kapatıldığında işlem ağacı anında sonlandırılır.

### Gereksinimler

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *İsteğe bağlı (Hızlı Yanıt için):* İlgili CLI araçlarının (`agy`, `claude` veya `codex`) sistemde kurulu ve oturum açılmış olması.

### Kurulum (Önerilen)

[Releases](https://github.com/Yexsea/GeminiTaskbar/releases) sayfasından `GeminiTaskbar-Setup-1.6.0.exe` dosyasını indirip çalıştırın. Kurulum sihirbazı:

- **Self-contained** olduğu için ek olarak .NET 9 kurulumu gerektirmez.
- Yönetici izni istemeden kullanıcı dizinine (`%LocalAppData%\Programs\GeminiTaskbar`) kurulur.
- İsteğe bağlı olarak masaüstü kısayolu ve Windows ile otomatik başlatma seçeneği sunar.

### Kurulum Sihirbazını Kaynaktan Oluşturma

[Inno Setup 6](https://jrsoftware.org/isinfo.php) kuruluysa:

```powershell
# Self-contained (ek runtime gerekmez)
.\installer\build-installer.ps1 -Version 1.6.0

# Framework-dependent (küçük boyut, .NET 9 Desktop Runtime gerekir)
.\installer\build-installer.ps1 -Version 1.6.0 -FrameworkDependent
```

### Derleme, Çalıştırma ve Yayınlama

```powershell
# Derleme
dotnet build GeminiTaskbar.sln

# Çalıştırma
dotnet run --project src/GeminiTaskbar/GeminiTaskbar.csproj

# Testler
dotnet test GeminiTaskbar.sln

# Tek dosya release publish (framework-dependent)
dotnet publish src/GeminiTaskbar/GeminiTaskbar.csproj -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o publish
```

### Proje Yapısı

```text
├── src/GeminiTaskbar/
│   ├── Assets/                  # Sağlayıcı ikonları ve uygulama simgesi
│   ├── Controls/                # Animasyonlu giriş ve placeholder kontrolleri
│   ├── Interop/                 # Win32 P/Invoke tanımları
│   ├── Models/                  # AppSettings ve AiProvider modelleri
│   ├── Services/                # CLI akışı, otomasyon, önizleme, tema, pil/oyun ve tepsi servisleri
│   ├── MainWindow.*             # Ana görev çubuğu çubuğu
│   ├── QuickAnswerWindow.*      # Canlı hızlı yanıt penceresi
│   ├── PreviewBubbleWindow.*    # Matematik, birim ve URL önizleme balonu
│   ├── MultilineInputWindow.*   # Çok satırlı giriş penceresi
│   └── SettingsWindow.*         # Ayarlar penceresi
└── tests/GeminiTaskbar.Tests/   # Yerleşim, ayar ve özellik birim testleri
```

---

## 🇬🇧 English

### Features

- **Taskbar integration:** Tracks the Windows taskbar search slot and expands smoothly as you type (`AutoExpand`). Includes automatic sleep/wake recovery for taskbar tracking and hotkey registration.
- **Multi-provider support & accent signatures:** Switch instantly between **Gemini** (`agy`), **Claude** (`claude`), and **ChatGPT** (`codex`) via the context menu, `Tab` when empty, or `Ctrl + 1·2·3` — each with its own icon, accent signature, and aurora border palette.
- **Experimental: YakishAI local command assistant (`0 MB`, `Ctrl + 4`):** Optional 4th local assistant toggled in Settings. Runs with zero model RAM footprint for Start Menu app/folder launch & graceful/force close, exact CoreAudio volume & display brightness, media/Spotify controls, 20+ site searches, window/power controls, live system status (`battery`, `ram`, `disk`, `time`), timers/notes, and safe draft-mode WhatsApp automation (executes only on `Enter`).
- **Windows 11 Fluent Quick Answer flyout (`QuickAnswerWindow`):**
  - Minimal native Windows 11 flyout layout with `Segoe Fluent Icons` header actions, a 2 px indeterminate progress glide, compact right-aligned user chat bubbles, and rich **Markdown** (headings, blockquotes, lists, and 1-click-copy code blocks).
  - **Single-bar multi-turn chat:** Every initial prompt and follow-up is typed exclusively in the taskbar bar below — the flyout opens non-intrusively (`ShowActivated="False"`) without stealing focus and seamlessly continues the active conversation.
  - **Resume in Terminal:** Hands the active session straight to Windows Terminal / PowerShell interactively.
  - **Pin & draggable header** lets you reposition the flyout anywhere and keep it pinned open.
  - **Warm persistent Gemini worker & clean temp workspace:** Focusing the bar pre-warms a background `agy` (`--input-format stream-json`) session outside any git repo so Turn 1 and follow-ups stream ~2–3× faster with zero new process/CMD launches, auto-reaping after 90 s idle to keep RAM lean.
  - **Headless ConPTY + invisible Win32 desktop isolation** runs `agy`, `claude`, and `codex` silently without console flashes; closing early immediately terminates the process tree via a Win32 Job Object.
- **Desktop automation:** Optionally launches the desktop client and performs clipboard-preserving (including non-text formats) paste/submit and new-chat actions.
- **Instant preview bubble (`PreviewBubbleWindow`):**
  - **Math:** Safe recursive-descent expression parser (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) plus percentage expressions (`15% of 800`, `800'ün %15'i`).
  - **Unit conversions:** Length, mass, temperature, binary data size (base-1024), and time units (`100 km to mi`, `100 km->mi`).
  - **URL detection:** Safely fetches readable page text in-app for quick summarize and translate actions across all providers (`localhost` supported).
- **Multiline, voice input & configurable global hotkey:** Multiline input dialog (`MultilineInputWindow`), provider-agnostic **`Win + H` Windows Voice Typing** microphone button, and a configurable global focus hotkey in Settings (defaults to **`Ctrl + Alt + Space`** to avoid VS Code / Visual Studio / Excel conflicts).
- **Full Light/Dark theme parity (6 themes):** `GeminiGlass`, `Auto` (follows Windows 11 dark/light mode), `OledBlack`, `NeonPurple`, `IceWhite`, and `SystemAccent` applied with live preview across the bar, popups, and **Settings window**.
- **Visual effects:** Aurora border, magnetic logo, smooth caret, sparkle dissolve, and configurable typing/drop timings.
- **Context-aware dynamic placeholders:** Always shows the active provider's lead phrase first, then shuffles time-of-day and foreground-app suggestions randomly.
- **Power & game monitor (`PowerAndGameMonitorService`):** Uses pure Win32 (`GetSystemPowerStatus` + `CreateToolhelp32Snapshot`) to throttle animations on battery and pause automatically (DND) during fullscreen D3D or known games.
- **Pure Win32 tray icon, settings & DPI:** Zero-WinForms `Shell_NotifyIconW` system tray menu, settings dialog with live CLI readiness indicators, single `HKCU\Run` startup registration, Per-Monitor V2 DPI support, and **`290+` unit tests**.

### Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + Alt + Space` *(configurable)* | Focus the bar from anywhere |
| `↑` / `↓` | Browse previous prompt history |
| `Tab` (when empty) / `Ctrl + 1·2·3·4` | Switch provider (Gemini / Claude / ChatGPT / YakishAI) |
| `Shift + Enter` | Open multiline editor / insert newline |
| `Alt + Enter` | Send to desktop Gemini app |
| `Ctrl + Shift + C` | Copy the latest reply in Quick Answer |

### System Resource Usage (Benchmark Report)

> **Environment:** Windows 11 (x64), .NET 9.0 WPF (pure Win32 tray, headless ConPTY + hidden desktop CLI isolation)

#### Live Process Metrics (Idle on Taskbar)

| Metric | Value |
| :--- | :--- |
| Working Set (RAM) | ~165 MB |
| Private Memory | ~108 MB |
| CPU Usage (idle average) | ~0.04% |
| Handle Count | ~550 |

#### Distribution Footprint

| Package Type | Approximate Size |
| :--- | :--- |
| Self-contained single-file installer (`GeminiTaskbar-Setup-1.6.0.exe`, includes .NET 9) | ~55.5 MB |
| Framework-dependent single-file publish (requires installed .NET 9 Desktop Runtime) | ~0.6 MB |

**Performance notes:**

- Idle CPU usage is negligible (0.04%).
- Battery power-saver throttling and game-detection animation pause (DND) run automatically.
- When using Quick Answer (`agy` / `claude` / `codex`), the corresponding CLI process runs only for the duration of the query; closing the window early immediately terminates the process tree.

### Requirements

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *Optional (for Quick Answer):* Installed and authenticated CLI tools (`agy`, `claude`, or `codex`).

### Installation (Recommended)

Download and run `GeminiTaskbar-Setup-1.6.0.exe` from the [Releases](https://github.com/Yexsea/GeminiTaskbar/releases) page. The setup wizard:

- Is **self-contained** and requires no separate .NET 9 runtime installation.
- Installs per-user (`%LocalAppData%\Programs\GeminiTaskbar`) without requiring administrator privileges.
- Includes optional desktop shortcut and Start with Windows tasks.

### Building the Setup Wizard from Source

With [Inno Setup 6](https://jrsoftware.org/isinfo.php) installed:

```powershell
# Self-contained (no extra runtime required)
.\installer\build-installer.ps1 -Version 1.6.0

# Framework-dependent (small size, requires .NET 9 Desktop Runtime)
.\installer\build-installer.ps1 -Version 1.6.0 -FrameworkDependent
```

### Build, Run & Publish

```powershell
# Build
dotnet build GeminiTaskbar.sln

# Run
dotnet run --project src/GeminiTaskbar/GeminiTaskbar.csproj

# Run tests
dotnet test GeminiTaskbar.sln

# Single-file release publish (framework-dependent)
dotnet publish src/GeminiTaskbar/GeminiTaskbar.csproj -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o publish
```

### Project Structure

```text
├── src/GeminiTaskbar/
│   ├── Assets/                  # Provider logos and application icon
│   ├── Controls/                # Animated input and placeholder controls
│   ├── Interop/                 # Win32 P/Invoke definitions
│   ├── Models/                  # AppSettings and AiProvider models
│   ├── Services/                # CLI streaming, automation, preview, theme, power/game, and tray services
│   ├── MainWindow.*             # Main taskbar overlay bar
│   ├── QuickAnswerWindow.*      # Live quick-answer popup window
│   ├── PreviewBubbleWindow.*    # Math, unit, and URL preview bubble
│   ├── MultilineInputWindow.*   # Multiline input window
│   └── SettingsWindow.*         # Settings window
└── tests/GeminiTaskbar.Tests/   # Layout, settings, and feature unit tests
```
