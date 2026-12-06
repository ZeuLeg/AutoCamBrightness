# Privacy Policy / Gizlilik Politikası

**[English](#english) | [Türkçe](#türkçe)**

---

<a name="english"></a>

## English

_Last updated: 2026-12-06_

**AutoCamBrightness** adjusts your laptop display brightness based on ambient light measured by your built-in webcam.

### What the app does with your camera
- The webcam is opened **only during measurements** each time a measurement runs (at startup, on wake from sleep/hibernate, on your hotkey or button press, or on the optional periodic schedule you configure).
- Only the **average brightness (luminance) of the image is computed in memory**. Camera frames are **never saved to disk, never recorded, never displayed, and never transmitted**.
- After a normal one-shot measurement the camera is released and the app exits. If a camera driver stops responding, cleanup may be delayed and the worker can remain active until the driver recovers or Windows restarts.

### Data collection
- The app **does not collect, store, share, or sell any personal data**.
- The app **does not connect to the internet** and contains no analytics, telemetry, advertising, or accounts.
- Your settings (`config.json`), small runtime state (`state.json`), and a short troubleshooting log (`last_runs.log`) are stored **locally on your own computer only**. The log may contain timestamps, camera names, measured light values, brightness changes, and diagnostic errors; it does not contain camera frames. You can delete these files at any time.

### Windows permissions
- The app requests the Windows **webcam** capability solely to measure ambient light as described above.
- It uses Windows Task Scheduler (per-user, no administrator rights) only to run itself at logon, on wake, or at the interval you choose. You can remove these tasks from within the app at any time.

### Contact
Questions or concerns: please open an issue at https://github.com/ZeuLeg/AutoCamBrightness/issues

---

<a name="türkçe"></a>

## Türkçe

_Son güncelleme: 06.12.2026_

**AutoCamBrightness**, dahili webcam ile ölçtüğü ortam ışığına göre laptop ekran parlaklığını ayarlar.

### Uygulama kameranızla ne yapar?
- Webcam, her ölçümde (bilgisayar açılışında, uykudan/hazırda beklemeden uyanışta, kısayol veya buton kullanıldığında ya da sizin ayarladığınız isteğe bağlı periyodik zamanlamada) **yalnızca ölçüm sırasında** açılır.
- Görüntünün yalnızca **ortalama parlaklığı bellekte hesaplanır**. Kamera görüntüleri **asla diske kaydedilmez, kayıt altına alınmaz, ekranda gösterilmez ve hiçbir yere gönderilmez**.
- Normal tek seferlik ölçümden sonra kamera serbest bırakılır ve uygulama kapanır. Kamera sürücüsü yanıt vermezse temizlik gecikebilir; alt süreç sürücü düzelene veya Windows yeniden başlatılana kadar açık kalabilir.

### Veri toplama
- Uygulama **hiçbir kişisel veriyi toplamaz, saklamaz, paylaşmaz veya satmaz**.
- Uygulama **internete bağlanmaz**; analitik, telemetri, reklam veya hesap sistemi içermez.
- Ayarlarınız (`config.json`), küçük çalışma durumu (`state.json`) ve kısa bir sorun giderme günlüğü (`last_runs.log`) **yalnızca kendi bilgisayarınızda yerel olarak** tutulur. Günlük; zaman damgaları, kamera adları, ölçülen ışık değerleri, parlaklık değişimleri ve tanılama hataları içerebilir; kamera görüntülerini içermez. Bu dosyaları istediğiniz an silebilirsiniz.

### Windows izinleri
- Uygulama, Windows **webcam** iznini yalnızca yukarıda anlatıldığı şekilde ortam ışığını ölçmek için ister.
- Windows Görev Zamanlayıcı'yı (kullanıcı bazlı, yönetici hakkı gerektirmeden) yalnızca oturum açılışında, uyanışta veya seçtiğiniz aralıkta kendini çalıştırmak için kullanır. Bu görevleri uygulama içinden istediğiniz an kaldırabilirsiniz.

### İletişim
Soru ve görüşleriniz için: https://github.com/ZeuLeg/AutoCamBrightness/issues
