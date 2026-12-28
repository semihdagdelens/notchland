# Notchland for Windows

Windows'ta çentik olmadığı için Notchland burada ekranın üst ortasında duran siyah bir **ada** olarak çalışır. Boştayken ince bir çizgidir, müzik çalarken kapak ve ses dalgası gösterir. Fareyi üzerine getirince ya da **Ctrl+Alt+N**'ye basınca açılır.

Windows 10 (2004 ve sonrası) ya da Windows 11 gerekir. Kurulum yok: `Notchland.exe`'yi çalıştırman yeterli. .NET kurmana da gerek yok, exe'nin içinde geliyor.

> Exe henüz imzasız olduğu için Windows ilk açılışta uyarabilir:
> - **SmartScreen** "tanınmayan uygulama" derse: **Ek bilgi → Yine de çalıştır**.
> - **Akıllı Uygulama Denetimi** (Windows 11) "bu uygulamanın bir bölümünü engelledi" derse çalıştır seçeneği yoktur; imzasız uygulamaları sormadan engeller. Çözüm: Ayarlar › Gizlilik ve güvenlik › Windows Güvenliği › Uygulama ve tarayıcı denetimi › Akıllı Uygulama Denetimi ayarları › **Kapalı**. Dikkat: kapatınca Windows'u sıfırlamadan geri açılamaz. Kalıcı çözüm exe'nin imzalanmasıdır.

## Özellikler

**Kapalı adada**
- Müzik çalarken solda kapak, sağda kapak renginde ses dalgası (Ayarlar sekmesinden kapatılabilir; kapatılınca ada ince çizgi olarak kalır)
- Tam ekran video ya da oyunda ada gizlenir

**Açık adada (sekmeler)**
- **Ana sayfa**: Spotify ve tarayıcıdaki video birlikte çalarken sayfa ikiye bölünür: solda tarayıcı, sağda Spotify; her birinin kapağı, önceki/sonraki (videoda ±10 sn), döngüsü, SOLO'su (diğerini susturur) ve kendi ses çubuğu vardır. Kapalı adada da iki kapak halkası görünür. Spotify, tarayıcıdaki YouTube, Medya Oynatıcı vb. için çalan şarkı, ilerleme ve kontroller; arka plan kapak rengine bürünür, kapağın arkasında yumuşak bir ışık yanar. İlerleme çubuğuna tıklayıp sürükleyerek şarkıyı sarabilir, döngü düğmesiyle parçayı tekrarlatabilirsin. Yanda saat, tarih, hava durumu ve pil.
- **MP3 / MP4 indirme**: tarayıcıda çalan YouTube, TikTok, Instagram vb. videonun yanındaki MP3 / MP4 düğmeleri yt-dlp ile İndirilenler'e indirir; sürerken düğmeler "İptal"e döner. Video adresi tarayıcı penceresinin adres çubuğundan okunur (Erişilebilirlik), bu yüzden video öndeki sekmede olmalı. `winget install yt-dlp.yt-dlp` gerekir.
- **Spotify sırası**: Ayarlar › Spotify'dan hesabını bağla (tarayıcıda onay verirsin, şifre Notchland'e gelmez). Spotify çalarken ana sayfadaki sıra düğmesi sağ sütunu "Sırada" listesine çevirir; bir satıra tıklayınca oraya atlar. Çalma denetimi Spotify Premium ister. Jeton %APPDATA%\Notchland\spotify.json'da durur.
- **Takvim**: haftalık şerit, hafta numarası, 5 günlük hava durumu. Şehir adına tıklayıp değiştirebilirsin.
- **Pano**: metin, bağlantı, görsel ve dosya geçmişi. Karta tıklayınca öndeki uygulamaya yapıştırır. Şifre yöneticilerinin geçmişe alınmasın diye işaretlediği kopyalar kaydedilmez.
- **Raf**: adaya sürüklenen dosyalar burada bekler; tek tek ya da "Hepsini sürükle" ile istediğin yere bırakırsın. Dosyalar kopyalanmaz, yalnızca yolları tutulur.
- **İndirilenler**: son indirilen dosyalar; çift tıkla aç, sürükleyip bırak.
- **Sistem**: işlemci, bellek, ağ ve disk, küçük grafiklerle.
- **Notlar**: hızlı notlar (Enter ekler, çift tık düzenler).
- **Ayarlar**: solda sayfa listesi (Genel, Spotify, Sekmeler, Kısayollar, Format çarkı), sağda seçilen sayfa; müzik çalarken kapağı gösterme, tam ekranda gizleme, Windows açılınca başlatma, panel boyutu, hava durumu şehri; sekmelerin sırası ve gizlenmesi; her kısayolu değiştirme ya da kapatma; format çarkı ayarları.
- **Hesap makinesi**: Mac'teki gibi solda geçmiş, ifade ve sonuç, sağda tuş takımı. Klavyeyle de yazılır (rakamlar, + - * / %, parantez, Enter, Sil; Esc temizler). Sonuca tıklayınca kopyalanır, geçmişteki sonuca tıklayınca ifadeye alınır.

**Format çarkı**
- Explorer'dan bir dosyayı **Alt basılıyken** sürükle: çark imlecin altında açılır, dosyayı bir dilime bırak. **Ctrl+Alt+F** Explorer'daki seçimi (yoksa panodaki dosyayı, görseli ya da video bağlantısını) açar. Adaya sürüklenen dosya için de "Format çarkı" alanı çıkar.
- Görsel (PNG, JPEG, TIFF, GIF, BMP, ICO, ICNS, PDF), video (MP4, M4V, WMV), ses (MP3, M4A, WAV, FLAC, WMA), belge (PDF, DOCX, ODT, RTF, TXT, HTML), PDF'ten görsel ve metin, tablo (CSV, TSV, JSON) dönüştürür.
- Tab ya da kaydırma çarkı arka yüze çevirir: kırp, döndür, yarı boyut, siyah beyaz, meta veri sil, görselleri tek PDF yap, PDF birleştir/böl/küçült, ZIP.
- OCR dilimi görseldeki ya da taranmış PDF'teki yazıyı Windows'un kendi OCR'ıyla cihazda okur, TXT yazar ve panoya kopyalar.
- `winget install Gyan.FFmpeg` kuruluysa WebP, AVIF, WebM, MKV, MOV, AIFF ve videodan GIF de eklenir. `winget install yt-dlp.yt-dlp` kuruluysa YouTube vb. bağlantı kopyalayıp Ctrl+Alt+F'ye basınca MP4 / MP3 indirir.
- Özgün dosyaya dokunmaz; sonuç yanına yazılır. Dönüştürülenler İndirilenler sekmesinde ayrıca listelenir.

## Kısayollar

Hepsi Ayarlar › Kısayollar'dan değiştirilebilir ya da kapatılabilir. **Ctrl+Alt+K** ya da sekme çubuğunun sağındaki klavye düğmesi hepsinin tablosunu gösterir.

| Kısayol | Ne yapar |
|---|---|
| Ctrl+Alt+N | Adayı aç / kapat |
| Ctrl+Alt+A / C / P / R / L / I / O / H / S | Ana sayfa, Takvim, Pano, Raf, İndirilenler, Sistem, Notlar, Hesap makinesi, Ayarlar |
| Ctrl+Alt+F | Format çarkı |
| ← → ya da 1–9 | Sekmeler arasında geç (ada açıkken) |
| ↓ ↑ | Sayfa içinde satır satır gez; ← → satır içinde, satırın ucunda sekme değişir |
| Enter / Delete | Seçileni aç ya da çalıştır / sil |
| Boşluk | Ana sayfada oynat / duraklat |
| ⇧ ← / ⇧ → | Ana sayfada şarkıyı 10 sn geri / ileri sar |
| Esc | Seçimi bırak, sonra kapat |

Takvim'in kısayolu Mac'teki gibi T değil C: Türkçe klavyede Ctrl+Alt+T (AltGr+T) ₺ yazar.

Bildirim alanındaki Notchland simgesinin sağ tık menüsünden panel boyutu (Küçük / Orta / Büyük), Windows açılınca başlatma ve çıkış ayarlanır.

## Güncelleme

Notchland kendini günceller: açılıştan kısa süre sonra ve altı saatte bir GitHub'daki en yeni Windows sürümüne bakar, daha yenisi varsa indirip yerine koyar ve yeniden başlar (panel açıkken beklemeye alır). Ayarlar'da "Kendiliğinden güncelle" ile kapatılabilir, "Güncellemeleri denetle" ile hemen denetlenir. Exe'nin yazılabilir bir klasörde (Masaüstü, Belgeler, İndirilenler) durması yeterli; Program Files'a konursa yönetici izni olmadan güncellenemez.

Yeni sürüm yayımlamak (Mac'te, `gh` girişli):

```sh
./windows/release.sh 1.2.0 "Bu sürümde neler var"
```

Betik sürümü yazar, exe'yi derler, commit'ler, dalı gönderir ve GitHub'da `windows-v1.2.0` olarak yayımlar.

## Veriler ve ağ

- Pano geçmişi, raf, notlar ve ayarlar `%APPDATA%\Notchland\` altında durur; hiçbir şey dışarı gönderilmez.
- Hava durumu için [Open-Meteo](https://open-meteo.com) kullanılır (anahtar gerektirmez). Güncelleme için GitHub'daki sürüm listesine bakılır; ikisinde de kişisel veri gönderilmez. Konum izni istenmez, Takvim sekmesindeki şehir adı kullanılır.

## Mac sürümünde olup burada olmayanlar

Format çarkında: HEIC ve eski DOC yazma yok; belge dönüşümünde (RTF dışında) yalnızca metin ve paragraflar taşınır, yazı biçimi taşınmaz. PDF küçültme yalnızca akışları sıkıştırır.


Windows'ta karşılığı olmayan ya da çok farklı çalışan özellikler: takvim etkinlikleri ve Hatırlatıcılar, senkron şarkı sözleri, dikte, Koci, bildirim yansıtma, kulaklık pili, AI ajanları, Wrapped ve ses/parlaklık HUD'u (Windows kendi göstergesini gösteriyor).

## Derleme

C# / WPF ile yazıldı (`Notchland.Windows/`). Mac'te ya da Windows'ta .NET 10 SDK ile:

```sh
./windows/build.sh          # → build/windows/Notchland.exe (tek dosya, ~75 MB)
```

Windows'ta betik yerine aynı `dotnet publish` komutu da çalıştırılabilir.
