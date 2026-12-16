# Rust Komuta Merkezi (Rust Command Center) v7.0

Modern **Windows 11 (.NET 9 WPF)** masaüstü güç paketi; Rust tabanlı CLI araçlarını, canlı donanım telemetrisini, sistem/ağ/güvenlik bakımını, yerel AI yönetimini, geliştirici & Docker araçlarını, akıllı otomasyonları, hızlı mikro araçları ve dosya yardımcılarını **13 sekmeli** tek bir yerel arayüzde birleştirir.

---

## Modüller (13 Sekme)

| # | Kısayol | Sekme | Öne Çıkan Özellikler |
|---|---------|-------|----------------------|
| 1 | `Ctrl+1` | **Arama** | `fd` (dosya adı) ve `ripgrep` (`rg`, içerik) motorları, uzantı & büyük/küçük harf filtresi, `bat` ile satır içi dosya önizleme, Zed/Explorer entegrasyonu |
| 2 | `Ctrl+2` | **Disk Analizi** | `dust` tabanlı klasör boyut analizi, derinlik seçimi, hızlı klasör kısayolları ve renk kodlu orantılı boyut çubukları |
| 3 | `Ctrl+3` | **Sistem Monitörü** | Canlı CPU, RAM, NVIDIA GPU (VRAM/sıcaklık/güç) ve disk telemetrisi, 60 örneklik sparkline grafikleri, süreç arama/sıralama/sonlandırma (`procs`), yüzen **Mini-HUD** |
| 4 | `Ctrl+4` | **Arşiv** | `ouch` motoruyla sürükle-bırak arşiv sıkıştırma (`zip`, `tar.gz`, `tar.zst`, `7z`) ve tek tıkla açma |
| 5 | `Ctrl+5` | **Ağ & API** | `xh` HTTP/REST istemcisi, `gping` görsel ping, `trip` (Trippy) rota izleme, `miniserve` yerel dosya sunucusu, **Hosts & DNS Yöneticisi**, **Firewall Kill-Switch**, **SSL/TLS & WHOIS**, **SSH Bağlantı Yöneticisi** |
| 6 | `Ctrl+6` | **Geliştirici** | Çoklu Git çalışma alanı tarayıcısı (`status`, `pull`, `fetch`, `stash`), `tokei` kod istatistikleri, `delta` diff, `gitui`, `hexyl` hex inceleme, **Docker / Compose Yöneticisi**, **.env & Gizli Değişken Yöneticisi**, **PATH Ortam Değişkeni Editörü** |
| 7 | `Ctrl+7` | **Sistem Bakım & Portlar** | Donanım/pil/ağ özeti, `powercfg` güç planları, akıllı/derin sistem temizliği + DNS flush, SSD TRIM, Mem Reduct motorlu RAM temizleyici, başlangıç uygulamaları, açık TCP portları, **Yönetici (UAC) Yükseltme**, **Awake (Uyanık Tut)** |
| 8 | `Ctrl+8` | **Yerel AI Hub** | LM Studio (`:1234`) ve Ollama (`:11434`) durum/model algılama, yerel LLM sohbet testi, **LLM Benchmark (tok/s)**, **Prompt Kütüphanesi**, **Ollama Model İndirme & Silme** |
| 9 | `Ctrl+9` | **Araçlar & Terminal** | Zed, Alacritty, Nushell, Yazi, Bottom ve 23+ Rust CLI başlatıcıları, dahili hızlı komut çalıştırıcı, canlı pano geçmişi (`ClipboardHistoryService`), **Özel Dashboard Widget'ları**, **Ayar Yedekleme & Dışa Aktarma** |
| 10 | `Ctrl+0` | **Paket & Medya** | `winget` güncelleme tarayıcı ve seçkin uygulama kataloğu, `ffmpeg` medya dönüştürücü, `yt-dlp` video/ses indirici, **Toplu Görsel Dönüştürücü & PDF Birleştirici** |
| 11 | Komut Paleti | **Otomasyon** | Tek tıkla çalışma profilleri (Oyun/Geliştirme/Odak), zamanlanmış görevler, **Otomatik Tetikleyiciler (Auto-Trigger)**, **Çalışma Alanı Pencere Düzeni (Workspace Layout)** |
| 12 | Komut Paleti | **Hızlı Araçlar** | JSON/YAML biçimlendirici, Base64/URL/JWT çözücü, SHA-256/MD5/CRC32 hash hesaplayıcı, kriptografik şifre üretici, Regex test aracı, **Ekran OCR**, **Ekran Renk Seçici (Eyedropper)** |
| 13 | Komut Paleti | **Dosya Araçları** | Kopya dosya bulucu, toplu yeniden adlandırma, **Dosya Kilidi Çözücü (File Locksmith)**, **Akıllı Klasör Düzenleyici (Folder Organizer)** |

---

## v7.0 Güç Özellikleri (6 Sütun, 23 Özellik)

1. **Sistem & Güvenlik Kontrolü**
   - Yönetici (UAC) tek tıkla yükseltme ve durum rozeti (`ElevationService`)
   - Hosts dosyası düzenleyici & tek tıkla DNS profil değiştirici (`HostsDnsService`)
   - Uygulama bazlı Windows Firewall Kill-Switch (`FirewallKillSwitchService`)
   - PATH ortam değişkeni görsel editörü ve ölü yol temizleyici (`PathEditorService`)
2. **Üretkenlik & Ekran Araçları**
   - Bölge seçicili yerel Windows OCR metin yakalama (`ScreenCaptureToolsService`, `RegionSelectorWindow`)
   - Ekran piksel renk seçici / Eyedropper (`EyedropperWindow`)
   - Awake — ekranı ve sistemi uyanık tutma modu (`AwakeService`)
   - Çalışma alanı pencere düzeni kaydetme ve geri yükleme (`WorkspaceLayoutService`)
3. **Dosya & Medya Gücü**
   - File Locksmith — kilitli dosyayı tutan süreci bulma ve sonlandırma (`FileLocksmithService`)
   - Akıllı Klasör Düzenleyici — uzantı/tarih kural bazlı otomatik sınıflandırma (`FolderOrganizerService`)
   - Toplu görsel dönüştürme/boyutlandırma ve PDF birleştirme (`ImagePdfService`)
   - Kopya dosya bulucu & toplu dosya yeniden adlandırma (`FileToolsService`)
4. **Geliştirici & Ağ Uzmanlığı**
   - Docker konteyner & Compose kontrol paneli (`DockerService`)
   - `.env` dosya ayrıştırıcı, maskeleme ve karşılaştırma (`NetDevToolsService`)
   - SSL/TLS sertifika inceleme & WHOIS sorgulama (`NetDevToolsService`)
   - SSH profil ve hızlı bağlantı yöneticisi (`NetDevToolsService`)
5. **Yerel AI Stüdyosu**
   - Yerel LLM hız testi — token/saniye & ilk token gecikmesi (`LocalAiToolsService`)
   - Yeniden kullanılabilir sistem/kullanıcı Prompt Kütüphanesi (`LocalAiToolsService`)
   - Ollama model çekme (`pull`) ve silme yönetimi (`LocalAiToolsService`)
6. **Otomasyon & Kişiselleştirme**
   - Olay/süreç/telemetri tabanlı Otomatik Tetikleyiciler (`AutoTriggerService`)
   - Komut çıktılı Özel Dashboard Widget'ları (`CustomWidgetService`)
   - Tam profil JSON Yedekleme & Geri Yükleme (`BackupExportService`)
   - 4 canlı `DynamicResource` teması + Komut Paleti (`ThemeService`)

---

## Klavye Kısayolları

| Kısayol | Kapsam | İşlev |
|---------|--------|-------|
| `Ctrl+Shift+R` | **Genel (Global Hotkey)** | Herhangi bir uygulamadan ana pencereyi öne getirir / gizler |
| `Ctrl+Shift+O` | **Genel (Global Hotkey)** | Anında **Bölge Seçicili Ekran OCR** başlatır |
| `Ctrl+Shift+C` | **Genel (Global Hotkey)** | Anında **Ekran Renk Seçici (Eyedropper)** açar |
| `Ctrl+K` | Uygulama İçi | Hızlı **Komut Paleti** (tüm 13 sekme, tema ve aksiyonlarda anlık arama) |
| `Ctrl+1` … `Ctrl+9`, `Ctrl+0` | Uygulama İçi | İlk 10 sekme arasında anında geçiş |
| `F5` | Uygulama İçi | Aktif sekmenin verilerini yenile |
| `Esc` | Uygulama İçi | Açık Komut Paleti veya kaplama penceresini kapat |

---

## Temalar

Sol alt menüden veya Komut Paleti (`Ctrl+K`) üzerinden yeniden başlatma gerektirmeden değiştirilebilen **4 yerleşik koyu tema** (`DynamicResource` tabanlı):

- **Catppuccin Mocha** *(varsayılan)*
- **Tokyo Night**
- **Nord**
- **Gruvbox Dark**

---

## Mimari

```text
RustCommandCenter/
├── App.xaml(.cs)                      # Uygulama başlangıcı ve kaynak sözlükleri
├── MainWindow.xaml(.cs)               # 13 sekmeli ana pencere, komut paleti, sistem tepsisi & global hotkey
├── MiniHudWindow.xaml(.cs)            # Her zaman üstte duran yüzen CPU/RAM/GPU Mini-HUD
├── EyedropperWindow.xaml(.cs)         # Ekran piksel renk seçici (HEX/RGB/HSL)
├── RegionSelectorWindow.xaml(.cs)     # Ekran OCR için tam ekran bölge seçici
├── Models/
│   └── Models.cs                      # Tüm UI view-model ve veri modelleri
├── Services/                          # 29 modüler servis (telemetri, bakım, Docker, AI, OCR, otomasyon...)
├── Assets/
│   └── app.ico                        # Uygulama ve sistem tepsisi ikonu
└── Tests/
    └── RustCommandCenter.Tests/       # 89 birim testi (xUnit)
```

---

## Derleme ve Test

Gereksinimler: **Windows 11** ve **.NET 9 SDK**.

```powershell
# Release derleme (0 uyarı, 0 hata)
dotnet build RustCommandCenter.csproj -c Release --nologo

# Uygulamayı çalıştırma
dotnet run --project RustCommandCenter.csproj -c Release

# Tüm xUnit birim testlerini çalıştırma (89/89)
dotnet test Tests\RustCommandCenter.Tests\RustCommandCenter.Tests.csproj -c Release --nologo
```
