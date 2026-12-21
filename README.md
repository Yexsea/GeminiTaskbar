# GeminiTaskbar

Windows görev çubuğu üzerine yerleşen; çoklu sağlayıcı destekli, animasyonlu hızlı soru çubuğu ve canlı yanıt aracı.
A Windows taskbar overlay bar with multi-provider quick answers, animated placeholders, instant local calculations, and smart resource management.

---

## 🇹🇷 Türkçe

### Özellikler

- **Görev çubuğu entegrasyonu:** Görev çubuğunun arama alanını takip ederek üzerine veya boşluğa hizalanır; yazı yazdıkça otomatik genişler (`AutoExpand`).
- **Çoklu sağlayıcı desteği:** Sağ tık menüsünden **Gemini** (`agy`), **Claude** (`claude`) ve **ChatGPT** (`codex`) arasında geçiş yapabilir; her sağlayıcı kendi logosunu ve kenarlık renk paletini kullanır.
- **Canlı Hızlı Yanıt penceresi (`QuickAnswerWindow`):** Desteklenen CLI araçları üzerinden akışkan (NDJSON stream) yanıtları zengin **Markdown** (başlık, liste, kopyala butonlu kod blokları) ve **çok turlu sohbet geçmişi** ile gösterir; **`>_ Terminal`** butonuyla mevcut konuşmayı Windows Terminal / PowerShell içinde etkileşimli olarak devam ettirebilir, **📌 Sabitle** ile pencereyi açık tutabilir ve pencere erken kapatıldığında arka plan işlem ağacını Win32 Job Object ile anında sonlandırır.
- **Masaüstü otomasyon akışı:** İsteğe bağlı olarak masaüstü istemcisini açıp panoyu (metin dışı veriler dahil) koruyarak yapıştırma/gönderim ve yeni sohbet başlatma işlemlerini yürütür.
- **Anlık önizleme balonu (`PreviewBubbleWindow`):**
  - **Matematik:** Güvenli ifade ayrıştırıcı (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) ve yüzde ifadeleri (`15% of 800`, `800'ün %15'i`).
  - **Birim dönüştürme:** Uzunluk, kütle, sıcaklık, veri boyutu (1024 tabanlı) ve zaman birimleri (`100 km to mi`, `100 km->mi`).
  - **URL algılama:** Bağlantılar (`localhost` dahil) için uygulama içi güvenli içerik çekimi ile tüm sağlayıcılarda hızlı özetleme veya Türkçeye çevirme.
- **Çok satırlı giriş, sesli giriş & genel kısayol:** Çok satırlı giriş penceresi (`MultilineInputWindow`), sağlayıcıdan bağımsız **`Win + H` Windows Sesle Yazma** mikrofon butonu ve her yerden çubuğa odaklanan **`Ctrl + Shift + Space`** genel kısayolu.
- **6 tema seçeneği (tüm pencerelerde):** `GeminiGlass` (yarı saydam cam), `Auto` (Windows 11 koyu/açık otomatik), `OledBlack`, `NeonPurple`, `IceWhite`, `SystemAccent` (Windows vurgu rengi) — ana çubuk ve tüm açılır pencerelere canlı uygulanır.
- **Görsel efektler:** Aurora kenarlık, manyetik logo, akıcı imleç (`SmoothCaret`), parıltı dağılma efekti (`SparkleDissolve`) ve özelleştirilebilir yazma/düşme hızları.
- **Bağlama duyarlı dinamik placeholder'lar:** Günün saatine ve öndeki aktif uygulamaya (kodlama, tarayıcı, yazma, tablo, iletişim, medya) göre önerilen metinleri otomatik günceller.
- **Pil ve oyun modu (`PowerAndGameMonitorService`):** Saf Win32 (`GetSystemPowerStatus` + `CreateToolhelp32Snapshot`) kullanarak pilde animasyonları kısar; tam ekran D3D veya bilinen oyunlar algılandığında animasyonları duraklatır (DND).
- **Saf Win32 sistem tepsisi, ayarlar ve DPI:** WinForms bağımlılığı olmadan `Shell_NotifyIconW` sistem tepsisi menüsü, CLI durum kontrolüne sahip ayarlar penceresi, tekil `HKCU\Run` otomatik başlatma ve Per-Monitor V2 DPI desteği.

### Sistem Kaynak Kullanımı (Ölçüm Raporu)

> **Ölçüm tarihi:** 21.12.2026 — **Ortam:** Windows 11 (x64), .NET 9.0 WPF (tek dosya publish, saf Win32 tepsi)

#### Canlı Süreç Ölçümleri (Boşta / Görev Çubuğunda Beklerken)
| Metrik | Değer |
| :--- | :--- |
| Working Set (RAM) | ~165.5 MB |
| Private Memory | ~108.2 MB |
| CPU Kullanımı (boşta ortalama) | ~0.04% |
| Handle Sayısı | ~548 |

| Metrik                             | Değer    |
| :--------------------------------- | :-------- |
| Working Set (RAM)                  | ~241.7 MB |
| Private Memory                     | ~150.1 MB |
| CPU Kullanımı (2 sn ortalama)    | ~0.04%    |
| Toplam İş Parçacığı (Thread) | 40        |
| Handle Sayısı                    | 717       |

#### Disk Boyutları

| Yol / Dosya                          | Boyut             |
| :----------------------------------- | :---------------- |
| `publish/GeminiTaskbar.exe`        | 595 KB (~0.58 MB) |
| Hata ayıklama sembolleri (`.pdb`) | 100 KB (~0.10 MB) |
| Toplam `publish` klasörü         | 0.68 MB           |
| `src/GeminiTaskbar/bin`            | 1.67 MB           |
| `src/GeminiTaskbar/obj`            | 2.76 MB           |
| `tests/GeminiTaskbar.Tests/bin`    | 9.81 MB           |
| `tests/GeminiTaskbar.Tests/obj`    | 0.30 MB           |

**Performans notları:**

- Boşta beklerken CPU tüketimi ihmal edilebilir düzeydedir (%0.04).
- Pilde çalışırken pil tasarrufu modu, oyun algılandığında ise animasyonları duraklatma modu (DND) aktiftir.
- Hızlı Yanıt (`agy` / `claude` / `codex`) kullanıldığında yalnızca sorgu süresince ilgili CLI aracı arka planda çalışır; pencere erken kapatıldığında işlem ağacı anında sonlandırılır.

### Gereksinimler

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *İsteğe bağlı (Hızlı Yanıt için):* İlgili CLI araçlarının (`agy`, `claude` veya `codex`) sistemde kurulu ve oturum açılmış olması.

### Kurulum (Önerilen)

[Releases](https://github.com/Yexsea/GeminiTaskbar/releases) sayfasından `GeminiTaskbar-Setup-1.1.0.exe` dosyasını indirip çalıştırın. Kurulum sihirbazı:

- **Self-contained** olduğu için ek olarak .NET 9 kurulumu gerektirmez.
- Yönetici izni istemeden kullanıcı dizinine (`%LocalAppData%\Programs\GeminiTaskbar`) kurulur.
- İsteğe bağlı olarak masaüstü kısayolu ve Windows ile otomatik başlatma seçeneği sunar.

### Kurulum Sihirbazını Kaynaktan Oluşturma

[Inno Setup 6](https://jrsoftware.org/isinfo.php) kuruluysa:

```powershell
# Self-contained (ek runtime gerekmez)
.\installer\build-installer.ps1 -Version 1.1.0

# Framework-dependent (küçük boyut, .NET 9 Desktop Runtime gerekir)
.\installer\build-installer.ps1 -Version 1.1.0 -FrameworkDependent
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

- **Taskbar integration:** Tracks the Windows taskbar search slot and expands smoothly as you type (`AutoExpand`).
- **Multi-provider support:** Switch between **Gemini** (`agy`), **Claude** (`claude`), and **ChatGPT** (`codex`) from the context menu, each with its own icon and aurora border palette.
- **Quick Answer popup (`QuickAnswerWindow`):** Streams live NDJSON responses with native **Markdown** formatting (headings, lists, code blocks with 1-click copy) and **multi-turn history**, includes a **`>_ Terminal`** button to resume the active session interactively in Windows Terminal / PowerShell, supports **📌 Pin**, and terminates background process trees via a Win32 Job Object if closed early.
- **Desktop automation:** Optionally launches the desktop client and performs clipboard-preserving (including non-text formats) paste/submit and new-chat actions.
- **Instant preview bubble (`PreviewBubbleWindow`):**
  - **Math:** Safe recursive-descent expression parser (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) plus percentage expressions (`15% of 800`, `800'ün %15'i`).
  - **Unit conversions:** Length, mass, temperature, binary data size (base-1024), and time units (`100 km to mi`, `100 km->mi`).
  - **URL detection:** Safely fetches readable page text in-app for quick summarize and translate actions across all providers (`localhost` supported).
- **Multiline, voice input & global hotkey:** Multiline input dialog (`MultilineInputWindow`), provider-agnostic **`Win + H` Windows Voice Typing** microphone button, and **`Ctrl + Shift + Space`** global focus shortcut.
- **6 built-in themes (across all windows):** `GeminiGlass`, `Auto` (follows Windows 11 dark/light mode), `OledBlack`, `NeonPurple`, `IceWhite`, and `SystemAccent` applied consistently to the bar and all popups.
- **Visual effects:** Aurora border, magnetic logo, smooth caret, sparkle dissolve, and configurable typing/drop timings.
- **Context-aware dynamic placeholders:** Rotates suggestions based on the time of day and foreground app category (coding, browser, writing, spreadsheet, communication, media).
- **Power & game monitor (`PowerAndGameMonitorService`):** Uses pure Win32 (`GetSystemPowerStatus` + `CreateToolhelp32Snapshot`) to throttle animations on battery and pause automatically (DND) during fullscreen D3D or known games.
- **Pure Win32 tray icon, settings & DPI:** Zero-WinForms `Shell_NotifyIconW` system tray menu, settings dialog with live CLI readiness indicators, single `HKCU\Run` startup registration, and Per-Monitor V2 DPI support.

### System Resource Usage (Benchmark Report)

> **Measured on:** 2026-12-21 — **Environment:** Windows 11 (x64), .NET 9.0 WPF (single-file publish, pure Win32 tray)

#### Live Process Metrics (Idle on Taskbar)
| Metric | Value |
| :--- | :--- |
| Working Set (RAM) | ~165.5 MB |
| Private Memory | ~108.2 MB |
| CPU Usage (idle average) | ~0.04% |
| Handle Count | ~548 |

| Metric                 | Value     |
| :--------------------- | :-------- |
| Working Set (RAM)      | ~241.7 MB |
| Private Memory         | ~150.1 MB |
| CPU Usage (2s average) | ~0.04%    |
| Total Threads          | 40        |
| Handle Count           | 717       |

#### Disk Footprint

| Path / File                       | Size              |
| :-------------------------------- | :---------------- |
| `publish/GeminiTaskbar.exe`     | 595 KB (~0.58 MB) |
| Debug symbols (`.pdb`)          | 100 KB (~0.10 MB) |
| Total `publish` folder          | 0.68 MB           |
| `src/GeminiTaskbar/bin`         | 1.67 MB           |
| `src/GeminiTaskbar/obj`         | 2.76 MB           |
| `tests/GeminiTaskbar.Tests/bin` | 9.81 MB           |
| `tests/GeminiTaskbar.Tests/obj` | 0.30 MB           |

**Performance notes:**

- Idle CPU usage is negligible (0.04%).
- Battery power-saver throttling and game-detection animation pause (DND) run automatically.
- When using Quick Answer (`agy` / `claude` / `codex`), the corresponding CLI process runs only for the duration of the query; closing the window early immediately terminates the process tree.

### Requirements

- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *Optional (for Quick Answer):* Installed and authenticated CLI tools (`agy`, `claude`, or `codex`).

### Installation (Recommended)

Download and run `GeminiTaskbar-Setup-1.1.0.exe` from the [Releases](https://github.com/Yexsea/GeminiTaskbar/releases) page. The setup wizard:

- Is **self-contained** and requires no separate .NET 9 runtime installation.
- Installs per-user (`%LocalAppData%\Programs\GeminiTaskbar`) without requiring administrator privileges.
- Includes optional desktop shortcut and Start with Windows tasks.

### Building the Setup Wizard from Source

With [Inno Setup 6](https://jrsoftware.org/isinfo.php) installed:

```powershell
# Self-contained (no extra runtime required)
.\installer\build-installer.ps1 -Version 1.1.0

# Framework-dependent (small size, requires .NET 9 Desktop Runtime)
.\installer\build-installer.ps1 -Version 1.1.0 -FrameworkDependent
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
