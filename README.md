# AutoCamBrightness

**[English](#english) | [Türkçe](#türkçe)**

---

<a name="english"></a>

## English

**AutoCamBrightness** is a event-driven Windows utility that automatically adjusts your laptop's built-in display brightness by briefly measuring ambient room light through the integrated webcam.

Most Windows laptops ship without a dedicated hardware Ambient Light Sensor (ALS). Instead of running a heavy background daemon that keeps your webcam active, **AutoCamBrightness** runs as an event-driven one-shot `WinExe`: it runs briefly at **PC startup**, upon **waking from Sleep / Modern Standby**, or upon **resuming from Hibernate** (or on demand via **`Ctrl + Alt + B`**), measures ambient luminance, smoothly transitions screen brightness, attempts to restore the original camera settings, and normally **exits completely** (no resident service in normal operation).

### Key Features
- **Event-driven operation:** Runs on demand or scheduled triggers, then normally exits. Gradual transitions take longer; a stalled driver may leave a worker active until recovery.
- **Hardware Fixed-Exposure Metering:** Uses native Windows Media Foundation (`mfplat.dll` / `mfreadwrite.dll`) COM APIs for camera capture. Temporarily locks UVC manual exposure, gain, backlight compensation, and white balance during capture, waits for frame-to-frame sensor stabilization (`ΔY`), and verifies restoration of changed camera settings before reporting a successful measurement. Camera availability and driver behavior vary.
- **Screen Glare Mitigation:** Weights the upper/peripheral background region (`75%` default) higher than the lower-center face zone so light reflected from a bright laptop screen onto your face in a dark room does not fool the sensor.
- **Verified display control:** WMI is preferred; the legacy LCD IOCTL is used only if WMI is unsupported. Requested brightness is mapped to a supported level and the applied value is checked by reading it back.
- **Full Power-State Coverage:** Supports Windows **User Logon**, **Legacy Sleep (S3)**, **Modern Standby (`S0 Low Power Idle`, Event ID `507`)**, and **Hibernate (`Event ID 1 / 107`)**—including when running on battery power.
- **Interactive Calibration & Advanced Settings GUI:** Opening `AutoCamBrightness.exe` directly launches a tabbed Control & Calibration window with live brightness slider preview, an interactive **Calibration Curve Graph**, one-click Task Scheduler & `Ctrl + Alt + B` shortcut setup, camera device selection, and full sensor tuning.
- **Automatic Localization (`English` & `Türkçe`):** Automatically opens in **English** on English/international Windows systems and in **Türkçe** on Turkish Windows systems, with a live language switcher in the header.
- **Optional Periodic Measurement:** Re-measure every *N* minutes (configurable, 1–240) to adapt to changing light. Implemented as a separate scheduled task, so there is no resident service during normal operation. Periodic runs are skipped automatically when the session is locked, when you have been idle, optionally on battery, and **when you have manually changed the brightness yourself** (automatic adjustments pause for a configurable time).

### Camera selection
Automatic selection checks Windows Plug and Play device information and excludes known virtual and infrared sources. If no physical camera can be identified, or multiple physical cameras cannot be distinguished, the app skips measurement and asks you to choose a camera in Advanced Settings. Explicit camera selections remain supported; identical camera names cannot yet be distinguished. Some driver configurations may require manual selection.

Measurement is serialized across AutoCamBrightness processes in the same Windows session (GUI and scheduled/CLI runs). If the lock is busy, measurement is skipped. Camera settings are changed only when a restorable original value and mode are available; changes and restoration are checked by readback. If restoration cannot be verified, the measurement fails without applying screen brightness. This does not guarantee restoration after forced termination or protect against unrelated camera applications.

Camera enumeration and measurement run in short-lived isolated child processes. Measurement has a 10-second cooperative deadline plus up to 2 seconds for cleanup; enumeration waits at most 5 seconds. The caller rejects timed-out results and does not force-kill the child, allowing camera settings to be restored if a blocked driver eventually returns. A permanently hung driver can still hold the camera and lock until recovery or restart; the application does not promise hard native cancellation.

Use `--brightness-status` to read the active display brightness, backend and supported-level count without writing brightness. WMI uses Microsoft System.Management (pinned 10.0.15). Multiple active brightness-capable WMI displays fail safely; external monitors and DDC/CI remain out of scope. Legacy fallback preserves the inactive AC/DC setting. No fallback is attempted after a write failure.

Configuration and runtime-state files use a same-directory flushed temporary file and atomic replacement. A persistent sidecar lock serializes cooperating writers; stale revisions are rejected instead of silently overwriting newer data. Invalid JSON is preserved, and automatic adjustment stops until the file is corrected. External editors do not participate in the lock protocol; do not edit JSON concurrently with saves. `--dry-run` does not update runtime state.

Smooth transitions verify each supported intermediate level before issuing the next write, and stop if any step cannot be verified. GUI brightness sliders coalesce rapid changes and perform writes off the UI thread, without overlapping measurements. A failed write is reported, not blindly retried.

Automatic brightness uses Natural by default: a smoothstep curve targeting 5–20 seconds (dimming slower than brightening), or Subtle for 15–30 seconds. Fast retains short verified steps, Instant writes once. Advanced Settings exposes all four modes; old SmoothTransition=false remains instant. Hardware levels and driver latency limit smoothness. Natural/Subtle check for external brightness changes before each write and stop rather than overriding the new value; an in-flight native write cannot be cancelled with certainty. Manual GUI sliders remain instant. Brightness operations run in a separate worker with a 5 s read, 10 s instant/fast, or 40 s gradual caller deadline. No subsequent write is started after expiry, but an already submitted native call may complete late. Scheduler client commands have a 5 s limit; a timed-out task mutation must be checked before retrying. Newly registered tasks allow up to two minutes to include wake delay, measurement and gradual transitions.

Power-aware automatic adjustment: AC uses the normal curve; battery defaults to Energy-efficient (maximum 40%, configurable); Windows Energy Saver defaults to Pause. Advanced Settings offers Normal/Energy-efficient/Pause on battery and Pause/Dim only/Normal during Energy Saver. Pause takes priority; Dim only never increases the current brightness. Unknown power status prevents automatic writes. On Windows 11 24H2 and later, the Energy Saver status notification (Standard or High Savings) is checked in addition to the older battery-saver flag; an unavailable modern status is treated as unknown. One notification subscription lives only for the application process. Power is checked before camera capture and before subsequent hardware writes; a source/saver change cancels the remaining adjustment. Scheduled startup/wake and periodic runs respect manual override pauses. Explicit sensor-based adjustment respects power policy; manual sliders and diagnostic-only measurements remain available. Use `--power-status` to inspect the current decision without changing power or brightness. Existing periodic-only battery pause remains supported.

Use `--task-status` to distinguish missing, registered/enabled, disabled and unknown scheduler tasks. Queries use a bounded read-only Task Scheduler COM worker. Unknown status blocks the corresponding task mutation, and successful create/delete commands require a subsequent state check. Ordinary advanced-settings saves no longer silently recreate an externally removed task. Task mutations are not atomic across both tasks; after a timeout, inspect the actual state before retrying.

CLI commands require an explicit recognized action. Unknown flags, conflicting actions and malformed options are rejected before configuration loading or hardware access. GUI and CLI adjustment operations share a session-local gate; manual sliders persist a verified manual override pause when enabled. Sensor-driven adjustment checks brightness before and after measurement and cancels if it changed. Closing the GUI during an active operation waits for the bounded caller to finish.

The camera worker captures readable exposure, gain, backlight and white balance states before changing any of them; it checks the captured set again after restoration and rejects measurements with unverified restoration. Unsupported/unreadable controls and forced termination remain limitations. `build.ps1` creates a self-contained x64 candidate in a new output directory and prints its SHA-256; it refuses to overwrite an existing directory. Task registration requires an actual app executable (or enabled packaged alias), not the `dotnet` host.

Run the hardware-independent regression suite with `dotnet run --project tests/AutoCamBrightness.Tests.csproj -c Release`.

### Requirements
- Windows 10 or Windows 11 (x64) with a laptop internal display (`\\.\LCD`) and integrated webcam
- [.NET 10 Desktop Runtime / SDK](https://dotnet.microsoft.com/download) (or target `net8.0-windows` / `net9.0-windows` in `AutoCamBrightness.csproj`)

### Quick Start (Standalone `.exe` — Easiest)
1. Download **`AutoCamBrightness.exe`** from [**Releases**](../../releases/latest) and place it in a permanent folder (e.g., `C:\Tools\AutoCamBrightness`).
   *(If Windows SmartScreen appears on first run, click **More info → Run anyway**.)*
2. Double-click `AutoCamBrightness.exe`:
   - On first launch, click **Yes** when prompted to enable automatic Startup / Sleep / Hibernate triggers (or toggle anytime from the **Quick Control** tab—no PowerShell or Admin rights required).
   - Optionally open the **Manual Calibration** tab to fine-tune brightness points for your room.

### Build from Source

1. **Build the executable:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```
   This outputs `dist\AutoCamBrightness.exe`.

2. **Calibrate for your room (Optional, Recommended):**
   Double-click `dist\AutoCamBrightness.exe` → open the **Manual Calibration** tab → click **1. Measure Current Light**, drag the slider to your preferred brightness (live previewed on screen), and click **2. Add / Save Point**. Repeat for dark, normal, and bright room states.

3. **Register automatic Startup / Sleep / Hibernate triggers:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-task.ps1
   ```
   *(Works with standard user privileges—no Administrator elevation required.)*

4. **Register instant `Ctrl + Alt + B` keyboard shortcut (Optional):**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\create-shortcut.ps1
   ```
   *(Add `-AddToDesktop` to also create a Desktop shortcut.)*

5. **Uninstall scheduled task anytime:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\uninstall-task.ps1
   ```

### Command-Line Options

| Command | Description |
| :--- | :--- |
| `AutoCamBrightness.exe` | Opens the Control, Manual Calibration & Advanced Settings GUI |
| `AutoCamBrightness.exe --now` | Silent on-demand measurement and adjustment using the selected transition (no window) |
| `AutoCamBrightness.exe --auto` | Scheduled task mode (applies `WakeDelayMs` and `CooldownSeconds`) |
| `AutoCamBrightness.exe --periodic` | Periodic mode (skips when locked, idle, or manually overridden) |
| `AutoCamBrightness.exe --install-task` | Registers/updates the startup/wake task (and periodic task if enabled) |
| `AutoCamBrightness.exe --uninstall-task` | Removes all AutoCamBrightness scheduled tasks |
| `AutoCamBrightness.exe --test` | Measures and adjusts brightness with verbose console output |
| `AutoCamBrightness.exe --dry-run` | Measures and prints sensor metrics without changing brightness |
| `AutoCamBrightness.exe --lang en` | Overrides UI/CLI language (`en`, `tr`, or `auto`) |

### Configuration (`config.json`)
A `config.json` file is automatically generated on first run, in the writable application directory for portable builds or under LocalAppData for packaged/read-only installs (see [`config.example.json`](config.example.json) for a documented template). All settings can also be edited directly from the **Manual Calibration** and **Advanced Settings** tabs.

### License
Released under the [MIT License](LICENSE). See the [Privacy Policy](PRIVACY.md): camera frames are never saved or transmitted, and the app has no network access.

Microsoft Store (MSIX) packaging files live in [`packaging/`](packaging) (`build-msix.ps1`).

---

<a name="türkçe"></a>

## Türkçe

**AutoCamBrightness**, donanımsal ortam ışığı sensörü (ALS) bulunmayan Windows laptoplarda dahili webcam üzerinden kısa süreli ortam ışığı ölçümü yaparak ekran parlaklığını yumuşak geçişle ayarlayan ve hemen kapanan açık kaynaklı bir araçtır.

Arka planda sürekli çalışan, görev çubuğunda veya sistem tepsisinde (tray) yer kaplayan servislerin aksine **tetikleme bazlı (`WinExe`)** çalışır: **bilgisayar ilk açıldığında**, **uyku modundan (S3 ve Modern Standby)** veya **hazırda beklemeden (Hibernate)** uyanıldığında (ya da **`Ctrl + Alt + B`** kısayoluna bastığınızda) sessizce çalışır, parlaklığı ayarlar ve normalde kapanır (sürekli çalışan servis yoktur; sürücü takılırsa alt süreç kalabilir).

### Öne Çıkan Özellikler
- **Sıfır Arka Plan Tüketimi ve %100 Görünmez Otomatik Mod:** Otomatik tetiklemelerde ekranda hiçbir pencere veya konsol açılmaz, görev çubuğunda görünmez.
- **Sabit Manuel Pozlama & Kararlılık Kilidi:** Harici NuGet paketi gerektirmeden doğrudan Windows Media Foundation COM arayüzünü kullanır. Ölçüm anında kamerayı sabit pozlamaya (`-5`) alır, arka ışık telafisini (`BacklightCompensation`) ve beyaz dengesini kilitler, kareler arası parlaklık dengelenene (`ΔY`) kadar bekler ve kamerayı kapatmadan önce `Auto-Exposure` moduna geri döndürür.
- **Ekran Yansıması Koruması:** Karanlık odada ekran ışığının yüzünüze yansımasından yanılmamak için görüntünün üst ve çevre (oda/tavan) bölgelerine daha yüksek ağırlık verir (`%75` varsayılan).
- **Doğrulanabilir ekran kontrolü:** Öncelikli WMI, desteklenmediğinde eski LCD IOCTL arayüzü kullanılır. Hedef desteklenen seviyeye eşlenir ve gerçek değer okunarak doğrulanır.
- **Canlı Önizlemeli Manuel Kalibrasyon ve Gelişmiş Ayarlar:** `AutoCamBrightness.exe` dosyasına çift tıkladığınızda açılan arayüzde **Canlı Eğri Grafiği**, tek tıkla otomatik görev / `Ctrl + Alt + B` kısayol kurulumu, kamera seçici ve canlı parlaklık sürgüsü yer alır.
- **Otomatik Çoklu Dil Desteği (`Türkçe` & `English`):** Türkçe Windows'ta otomatik Türkçe, İngilizce/yabancı Windows sistemlerde otomatik İngilizce açılır; üst menüden anlık değiştirilebilir.
- **İsteğe Bağlı Periyodik Ölçüm:** Değişen ışık koşullarına uyum için her *N* dakikada bir (1–240 dk, ayarlanabilir) yeniden ölçüm yapar. Ayrı bir zamanlanmış görev olarak çalıştığı için normal çalışmada sürekli servis bulunmaz. Oturum kilitliyken, bilgisayar boştayken, isteğe bağlı olarak pildeyken ve **parlaklığı kendiniz elle değiştirdiğinizde** (ayarlanabilir süre boyunca) otomatik olarak atlanır. **Gelişmiş Ayarlar → Periyodik Ölçüm** bölümünden açılır.

### Hızlı Kurulum (Tek Dosya `.exe` — En Kolay)
1. [**Releases**](../../releases/latest) sayfasından **`AutoCamBrightness.exe`** dosyasını indirip kalıcı bir klasöre koyun.
   *(İlk çalıştırmada Windows SmartScreen uyarısı çıkarsa **Ek bilgi → Yine de çalıştır** seçeneğine tıklayın.)*
2. `AutoCamBrightness.exe` dosyasına çift tıklayın:
   - İlk açılışta çıkan **"Otomatik Başlatma Etkinleştirilsin mi?"** sorusuna **Evet** demeniz yeterlidir (veya istediğiniz zaman **Hızlı Kontrol** sekmesinden tek tıkla kurup kaldırabilirsiniz; PowerShell veya Yönetici izni gerekmez).
   - İsterseniz **Manuel Kalibrasyon** sekmesinden odanızın ışık seviyelerine göre parlaklık eğrisini özelleştirebilirsiniz.

### Kaynak Koddan Derleme

1. **Projeyi derleyin:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```

2. **Odanıza göre kalibre edin (İsteğe bağlı, Önerilen):**
   `dist\AutoCamBrightness.exe` dosyasına çift tıklayın → **Manuel Kalibrasyon** sekmesine geçin → **1. Şu Anki Işığı Ölç** butonuna basın, sürgüyle istediğiniz parlaklığı seçin ve **2. Eğriye Ekle / Kaydet** butonuna tıklayın.

3. **Açılış, Uyku ve Hazırda Bekleme görevini tanımlayın:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-task.ps1
   ```

4. **Anlık `Ctrl + Alt + B` klavye kısayolunu oluşturun (İsteğe bağlı):**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\create-shortcut.ps1
   ```

5. **Zamanlanmış görevi kaldırmak için:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\uninstall-task.ps1
   ```

### Lisans
[MIT Lisansı](LICENSE) altında sunulmuştur. [Gizlilik Politikası](PRIVACY.md): kamera görüntüleri asla kaydedilmez veya gönderilmez, uygulama internete bağlanmaz.
