# GeminiTaskbar

Windows görev çubuğu üzerine yerleşen, animasyonlu hızlı soru çubuğu ve sistem tepsisi entegrasyonu.  
A lightweight Windows taskbar search-bar overlay with animated placeholders and system tray integration.

---

## 🇹🇷 Türkçe

### Özellikler
- **Görev çubuğu entegrasyonu:** Görev çubuğunun arama alanını takip ederek üzerine hizalanır.
- **Animasyonlu placeholder ve yazma efektleri:** Özelleştirilebilir metin listesi, bekleme süresi, düşme ve yazma hızları.
- **Otomatik gönderim:** Yazılan komutu masaüstü uygulamasına iletir ve panoyu koruyarak yapıştırma/gönderim akışını yürütür.
- **Yeni sohbet tercihi:** Varsayılan olarak yeni sohbet başlatma seçeneği.
- **Ayarlar penceresi & sistem tepsisi:** Çalıştırma yolu, animasyon hızları, overlay hizalaması ve Windows ile başlatma seçenekleri.
- **Per-Monitor V2 DPI desteği:** Yüksek DPI ve çoklu monitör ortamlarıyla uyumlu WPF + WinForms yapısı.

### Gereksinimler
- Windows 10 / 11
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

### Derleme ve Çalıştırma
```powershell
dotnet build GeminiTaskbar.sln
dotnet run --project src/GeminiTaskbar/GeminiTaskbar.csproj
```

### Testler
```powershell
dotnet test GeminiTaskbar.sln
```

### Proje Yapısı
```text
├── src/GeminiTaskbar/
│   ├── Controls/       # Animasyonlu giriş ve placeholder kontrolleri
│   ├── Interop/        # Win32 P/Invoke tanımları
│   ├── Models/         # Uygulama ayar modelleri
│   ├── Services/       # Otomasyon, görev çubuğu takibi, ayar ve tepsi servisleri
│   ├── MainWindow.*    # Ana görev çubuğu çubuğu
│   └── SettingsWindow.*# Ayarlar penceresi
└── tests/GeminiTaskbar.Tests/
```

---

## 🇬🇧 English

### Features
- **Taskbar integration:** Tracks the Windows taskbar search area and aligns cleanly above or within the slot.
- **Animated placeholders & typing effects:** Customizable phrase list, display duration, drop delay, and typing speed.
- **Automated submission:** Dispatches prompts to the desktop client while preserving the clipboard contents.
- **New chat option:** Configurable default behavior to start a fresh conversation.
- **Settings window & tray icon:** Configure executable path, animation timings, overlay gap/anchoring, and start with Windows.
- **Per-Monitor V2 DPI support:** Built with WPF + WinForms targeting `net9.0-windows`.

### Requirements
- Windows 10 / 11
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

### Build & Run
```powershell
dotnet build GeminiTaskbar.sln
dotnet run --project src/GeminiTaskbar/GeminiTaskbar.csproj
```

### Tests
```powershell
dotnet test GeminiTaskbar.sln
```

### Project Structure
```text
├── src/GeminiTaskbar/
│   ├── Controls/       # Animated input and placeholder controls
│   ├── Interop/        # Win32 P/Invoke definitions
│   ├── Models/         # Application settings models
│   ├── Services/       # Automation, taskbar tracking, settings, and tray services
│   ├── MainWindow.*    # Main taskbar overlay bar
│   └── SettingsWindow.*# Settings window
└── tests/GeminiTaskbar.Tests/
```
