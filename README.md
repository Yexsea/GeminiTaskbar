# GeminiTaskbar

Windows görev çubuğu üzerine yerleşen; çoklu sağlayıcı destekli, animasyonlu hızlı soru çubuğu ve canlı yanıt aracı.  
A Windows taskbar overlay bar with multi-provider quick answers, animated placeholders, instant local calculations, and smart resource management.

---

## 🇹🇷 Türkçe

### Özellikler
- **Görev çubuğu entegrasyonu:** Görev çubuğunun arama alanını takip ederek üzerine veya boşluğa hizalanır; yazı yazdıkça otomatik genişler (`AutoExpand`).
- **Çoklu sağlayıcı desteği:** Sağ tık menüsünden **Gemini** (`agy`), **Claude** (`claude`) ve **ChatGPT** (`codex`) arasında geçiş yapabilir; her sağlayıcı kendi logosunu ve kenarlık renk paletini kullanır.
- **Canlı Hızlı Yanıt penceresi (`QuickAnswerWindow`):** Desteklenen CLI araçları üzerinden akışkan (NDJSON stream) yanıtları gösterir, sohbet bağlamını sürdürür ve pencere erken kapatıldığında arka plan işlem ağacını anında sonlandırır.
- **Masaüstü otomasyon akışı:** İsteğe bağlı olarak masaüstü istemcisini açıp panoyu koruyarak yapıştırma/gönderim ve yeni sohbet başlatma işlemlerini yürütür.
- **Anlık önizleme balonu (`PreviewBubbleWindow`):**
  - **Matematik:** Güvenli ifade ayrıştırıcı (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) ve yüzde ifadeleri (`15% of 800`, `800'ün %15'i`).
  - **Birim dönüştürme:** Uzunluk, kütle, sıcaklık, veri boyutu (1024 tabanlı) ve zaman birimleri.
  - **URL algılama:** Bağlantılar için hızlı özetleme veya Türkçeye çevirme önerisi.
- **Çok satırlı giriş & sesli giriş:** Deneysel çok satırlı giriş penceresi (`MultilineInputWindow`) ve isteğe bağlı mikrofon butonu.
- **6 tema seçeneği:** `GeminiGlass` (yarı saydam cam), `Auto` (Windows 11 koyu/açık otomatik), `OledBlack`, `NeonPurple`, `IceWhite`, `SystemAccent` (Windows vurgu rengi).
- **Görsel efektler:** Aurora kenarlık, manyetik logo, akıcı imleç (`SmoothCaret`), parıltı dağılma efekti (`SparkleDissolve`) ve özelleştirilebilir yazma/düşme hızları.
- **Bağlama duyarlı dinamik placeholder'lar:** Günün saatine ve öndeki aktif uygulamaya (kodlama, tarayıcı, yazma, tablo, iletişim, medya) göre önerilen metinleri otomatik günceller.
- **Pil ve oyun modu (`PowerAndGameMonitorService`):** Pilde çalışırken animasyonları kısarak güç tasarrufu sağlar; tam ekran D3D veya bilinen oyunlar algılandığında animasyonları duraklatır (DND).
- **Sistem tepsisi, ayarlar ve DPI:** Sistem tepsisi menüsü, kapsamlı ayarlar penceresi, Windows ile otomatik başlatma ve Per-Monitor V2 DPI desteği.

### Sistem Kaynak Kullanımı (Ölçüm Raporu)
> **Ölçüm tarihi:** 21.12.2026 — **Ortam:** Windows 11 (x64), .NET 9.0 WPF (tek dosya publish)

#### Canlı Süreç Ölçümleri (Boşta / Görev Çubuğunda Beklerken)
| Metrik | Değer |
| :--- | :--- |
| Working Set (RAM) | ~241.7 MB |
| Private Memory | ~150.1 MB |
| CPU Kullanımı (2 sn ortalama) | ~0.04% |
| Toplam İş Parçacığı (Thread) | 40 |
| Handle Sayısı | 717 |

#### Disk Boyutları
| Yol / Dosya | Boyut |
| :--- | :--- |
| `publish/GeminiTaskbar.exe` | 595 KB (~0.58 MB) |
| Hata ayıklama sembolleri (`.pdb`) | 100 KB (~0.10 MB) |
| Toplam `publish` klasörü | 0.68 MB |
| `src/GeminiTaskbar/bin` | 1.67 MB |
| `src/GeminiTaskbar/obj` | 2.76 MB |
| `tests/GeminiTaskbar.Tests/bin` | 9.81 MB |
| `tests/GeminiTaskbar.Tests/obj` | 0.30 MB |

**Performans notları:**
- Boşta beklerken CPU tüketimi ihmal edilebilir düzeydedir (%0.04).
- Pilde çalışırken pil tasarrufu modu, oyun algılandığında ise animasyonları duraklatma modu (DND) aktiftir.
- Hızlı Yanıt (`agy` / `claude` / `codex`) kullanıldığında yalnızca sorgu süresince ilgili CLI aracı arka planda çalışır; pencere erken kapatıldığında işlem ağacı anında sonlandırılır.

### Gereksinimler
- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *İsteğe bağlı (Hızlı Yanıt için):* İlgili CLI araçlarının (`agy`, `claude` veya `codex`) sistemde kurulu ve oturum açılmış olması.

### Kurulum (Önerilen)
[Releases](https://github.com/Yexsea/GeminiTaskbar/releases) sayfasından `GeminiTaskbar-Setup-1.0.0.exe` dosyasını indirip çalıştırın. Kurulum sihirbazı:
- **Self-contained** olduğu için ek olarak .NET 9 kurulumu gerektirmez.
- Yönetici izni istemeden kullanıcı dizinine (`%LocalAppData%\Programs\GeminiTaskbar`) kurulur.
- İsteğe bağlı olarak masaüstü kısayolu ve Windows ile otomatik başlatma seçeneği sunar.

### Kurulum Sihirbazını Kaynaktan Oluşturma
[Inno Setup 6](https://jrsoftware.org/isinfo.php) kuruluysa:
```powershell
# Self-contained (ek runtime gerekmez)
.\installer\build-installer.ps1 -Version 1.0.0

# Framework-dependent (küçük boyut, .NET 9 Desktop Runtime gerekir)
.\installer\build-installer.ps1 -Version 1.0.0 -FrameworkDependent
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
├── installer/                   # Inno Setup kurulum sihirbazı (.iss) ve derleme betiği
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
- **Quick Answer popup (`QuickAnswerWindow`):** Streams live NDJSON responses from the selected CLI tool, preserves conversation context, and terminates the background process tree immediately if closed early.
- **Desktop automation:** Optionally launches the desktop client and performs clipboard-preserving paste/submit and new-chat actions.
- **Instant preview bubble (`PreviewBubbleWindow`):**
  - **Math:** Safe recursive-descent expression parser (`+`, `-`, `*`, `/`, `%`, `^`, `sqrt()`, `pi`/`π`) plus percentage expressions (`15% of 800`, `800'ün %15'i`).
  - **Unit conversions:** Length, mass, temperature, binary data size (base-1024), and time units.
  - **URL detection:** Offers quick summarize and translate prompts for detected links.
- **Multiline & voice input:** Experimental multiline input dialog (`MultilineInputWindow`) and optional microphone button.
- **6 built-in themes:** `GeminiGlass`, `Auto` (follows Windows 11 dark/light mode), `OledBlack`, `NeonPurple`, `IceWhite`, and `SystemAccent`.
- **Visual effects:** Aurora border, magnetic logo, smooth caret, sparkle dissolve, and configurable typing/drop timings.
- **Context-aware dynamic placeholders:** Rotates suggestions based on the time of day and foreground app category (coding, browser, writing, spreadsheet, communication, media).
- **Power & game monitor (`PowerAndGameMonitorService`):** Throttles animations on battery and pauses animations automatically (DND) when a fullscreen D3D app or known game is running.
- **Tray icon, settings & DPI:** System tray menu, full settings window, start with Windows, and Per-Monitor V2 DPI support.

### System Resource Usage (Benchmark Report)
> **Measured on:** 2026-12-21 — **Environment:** Windows 11 (x64), .NET 9.0 WPF (single-file publish)

#### Live Process Metrics (Idle on Taskbar)
| Metric | Value |
| :--- | :--- |
| Working Set (RAM) | ~241.7 MB |
| Private Memory | ~150.1 MB |
| CPU Usage (2s average) | ~0.04% |
| Total Threads | 40 |
| Handle Count | 717 |

#### Disk Footprint
| Path / File | Size |
| :--- | :--- |
| `publish/GeminiTaskbar.exe` | 595 KB (~0.58 MB) |
| Debug symbols (`.pdb`) | 100 KB (~0.10 MB) |
| Total `publish` folder | 0.68 MB |
| `src/GeminiTaskbar/bin` | 1.67 MB |
| `src/GeminiTaskbar/obj` | 2.76 MB |
| `tests/GeminiTaskbar.Tests/bin` | 9.81 MB |
| `tests/GeminiTaskbar.Tests/obj` | 0.30 MB |

**Performance notes:**
- Idle CPU usage is negligible (0.04%).
- Battery power-saver throttling and game-detection animation pause (DND) run automatically.
- When using Quick Answer (`agy` / `claude` / `codex`), the corresponding CLI process runs only for the duration of the query; closing the window early immediately terminates the process tree.

### Requirements
- Windows 10 / 11 (x64)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- *Optional (for Quick Answer):* Installed and authenticated CLI tools (`agy`, `claude`, or `codex`).

### Installation (Recommended)
Download and run `GeminiTaskbar-Setup-1.0.0.exe` from the [Releases](https://github.com/Yexsea/GeminiTaskbar/releases) page. The setup wizard:
- Is **self-contained** and requires no separate .NET 9 runtime installation.
- Installs per-user (`%LocalAppData%\Programs\GeminiTaskbar`) without requiring administrator privileges.
- Includes optional desktop shortcut and Start with Windows tasks.

### Building the Setup Wizard from Source
With [Inno Setup 6](https://jrsoftware.org/isinfo.php) installed:
```powershell
# Self-contained (no extra runtime required)
.\installer\build-installer.ps1 -Version 1.0.0

# Framework-dependent (small size, requires .NET 9 Desktop Runtime)
.\installer\build-installer.ps1 -Version 1.0.0 -FrameworkDependent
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
├── installer/                   # Inno Setup wizard (.iss) and build script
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
