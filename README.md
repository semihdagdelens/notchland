# Notchland

[![Notchland tanıtım videosu](docs/assets/poster.jpg)](https://semihdagdelens.github.io/notchland/)

**[Ürün sayfası ve tanıtım videosu →](https://semihdagdelens.github.io/notchland/)**

MacBook'un çentiğini (notch) etkileşimli bir panele dönüştüren macOS menü çubuğu uygulaması. Fareyi çentiğin üzerine getirince açılır; kapalıyken de ses, parlaklık, pil ve çalan müzik gibi bilgileri çentiğin iki yanında gösterir.

SwiftUI + AppKit ile yazılmıştır, macOS 14 veya üstü gerekir.

**Windows sürümü de var:** Windows'ta çentik olmadığı için Notchland ekranın üst ortasında duran siyah bir ada olarak çalışır. [Notchland.exe'yi indir](https://github.com/semihdagdelens/notchland/releases/latest/download/Notchland.exe) ve çalıştır; kurulum gerekmez, kendini günceller. Ayrıntılar aşağıda, [Windows](#windows) bölümünde.

## Ekran görüntüleri

<table>
  <tr><td width="50%"><img src="docs/assets/canli-etkinlik.jpg" alt="Kapalı çentik: kapak ve ses dalgası"><br><sub>Kapalı çentik: kapak ve ses dalgası</sub></td><td width="50%"><img src="docs/assets/ana-sayfa.jpg" alt="Ana sayfa: medya ve şarkı sözleri"><br><sub>Ana sayfa: medya ve şarkı sözleri</sub></td></tr>
  <tr><td width="50%"><img src="docs/assets/takvim.jpg" alt="Takvim ve hava durumu"><br><sub>Takvim ve hava durumu</sub></td><td width="50%"><img src="docs/assets/pano.jpg" alt="Pano geçmişi"><br><sub>Pano geçmişi</sub></td></tr>
  <tr><td width="50%"><img src="docs/assets/format-carki.jpg" alt="Format çarkı"><br><sub>Format çarkı</sub></td><td width="50%"><img src="docs/assets/sistem.jpg" alt="Sistem"><br><sub>Sistem</sub></td></tr>
  <tr><td width="50%"><img src="docs/assets/hesap.jpg" alt="Hesap makinesi"><br><sub>Hesap makinesi</sub></td><td width="50%"><img src="docs/assets/kisayollar.jpg" alt="Kısayollar"><br><sub>Kısayollar</sub></td></tr>
</table>

## Özellikler

**Kapalı çentikte**
- Ses, parlaklık ve pil göstergeleri (sistem HUD'unun yerine), düşük pil uyarısı
- Bluetooth kulaklık bağlanınca pil seviyeleri (AirPods için sol/sağ/kutu)
- Canlı müzik etkinliği: solda kapak, sağda müziğin ritmine oturan ses dalgası
- Işık şovu: müzik çalarken çentiğin çevresinde kapak renginde, basla birlikte atan ışık
- Yaklaşan takvim etkinliği hatırlatması
- Ekrana gelen bildirimlerin çentikte yansıtılması
- **Koci**: Kocinyo'nun yıldız gözlü kedisi, piksel hâliyle çentiğin altına tutunur; müzikte kafa sallar, pil azalınca ağlar, Mac ısınınca terler, gece uyur, şarj takılınca sevinir. Çalan bir şey yokken ana sayfada oturup konuşur, tıklanınca tepki verir.

**Açık çentikte (sekmeler)**
- **Ana sayfa** — Spotify, Music, tarayıcıdaki YouTube vb. için sistem genelinde medya bilgisi ve kontrolü, senkron şarkı sözleri ve yabancı sözlerin satır satır Türkçe çevirisi (macOS'un cihaz içi çevirisiyle), kapak rengine bürünen arka plan
- **Takvim** — haftalık şerit, günün etkinlikleri ve hava durumu
- **Pano** — metin, bağlantı, görsel ve dosya geçmişi; kaydedilen ekran görüntüleri de eklenir. Şifre yöneticilerinin gizli olarak işaretlediği kopyalar kaydedilmez.
- **Sistem** — CPU, bellek, GPU, ağ ve disk kullanımı, küçük grafiklerle
- **Notlar** — Hatırlatıcılar ile Notlar uygulamasındaki “Notchland” klasörüyle eşitlenen hızlı notlar
- **Hesap makinesi** — geçmişli, klavyeyle de kullanılabilir
- **Wrapped** — bugün, bu hafta, bu ay ve tüm zamanlarda ne kadar müzik dinlediğin; en çok dinlenen şarkılar ve sanatçılar, seri ve en çok dinlenen saat (yalnızca bu Mac'te tutulur)
- **Raf** — çentiğe sürüklenen dosyalar için geçici raf; hepsini tek hareketle başka yere sürükleme veya kopyalama; AirDrop'a bırakma alanı
- **İndirilenler** — son indirilen dosyalar önizlemeleriyle; tıkla aç, sürükle, rafa ekle
- **AI ajanları** (Ayarlar'dan açılır) — Claude Code oturumlarının durumu (çalışıyor, seni bekliyor, boşta) ve iş bitince çentikte haber; tıklayınca oturumun uygulaması öne gelir. Cursor durum bilgisi bırakmadığı için yalnızca açık olup olmadığı görünür.

**Diğer**
- Kısayolla açılan Türkçe dikte (cihaz üzerinde tanıma); bitince metni öndeki uygulamaya yapıştırır
- Klavyeyle gezinme: kısayolla çentiği açıp sekmeler ve içerikler arasında tuşlarla dolaşma
- Her sekmeye ve araca kısayol (varsayılan ⌃⌥ + harf, Ayarlar > Kısayollar'dan değiştirilebilir); ⌃⌥K hepsinin tablosunu gösterir
- Pano kısayolu (⌃⌥P) ekran görüntülerini ve kopyalananları mandalla çamaşır ipine asar
- Format çarkı: Finder'dan bir dosyayı ⌥ basılıyken sürükle, çark imlecin altında açılır, dosyayı bir dilime bırak. ⌃⌥F de Finder'daki seçimi veya panodaki dosyayı açar, çentiğe sürüklenen dosya da çarka gider. Görsel, video, ses, belge, PDF ve tablo (CSV/TSV/JSON) dönüştürür; AVIF, ICNS ve ICO da var. Tab ya da kaydırma çarkı arka yüze çevirir: kırp, döndür, yarı boyut, siyah beyaz, meta veri sil, görselleri tek PDF yap, PDF birleştir/böl/küçült, ZIP. Kalite ve en uzun kenar Ayarlar › Format çarkı'ndan seçilir. Dönüştürülenler İndirilenler sekmesinde listelenir. Özgün dosyaya dokunmaz. OCR dilimi görseldeki veya taranmış PDF'teki yazıyı cihazda okuyup TXT olarak yazar ve panoya kopyalar. `brew install ffmpeg` kuruluysa MP3, WebP, WebM, MKV ve videodan GIF de eklenir
- Video bağlantısı indirme: YouTube vb. bir link kopyalanıp ⌃⌥F'ye basılınca çark MP4 / MP3 sunar, dosya İndirilenler'e iner (`brew install yt-dlp`)
- Oturum açılınca başlatma

Panelin boyutu, sekmelerin yeri (çentiğin solu, sağı veya panelin altı) ve sırası da Ayarlar'dan değiştirilebilir. Hepsi menü çubuğundaki simgeden açılan **Ayarlar** penceresinden açılıp kapatılabilir.

## Kurulum (Mac)

Gereksinimler: macOS 14+, Xcode komut satırı araçları (Swift 5.10+).

```sh
# Bir kez: yerel kod imzalama kimliği oluştur (izinler derlemeler arasında korunsun diye)
./scripts/setup-signing.sh

# Derle, /Applications/Notchland.app olarak kur ve başlat
./scripts/install.sh
```

Yalnızca paketi oluşturmak için `./scripts/build-app.sh` kullanılır; çıktı `build/Notchland.app` olur.

`setup-signing.sh` çalıştırılmazsa uygulama ad-hoc imzalanır; bu durumda Erişilebilirlik gibi izinler her derlemede sıfırlanır.

## Windows

Windows 10 (2004 ve sonrası) ya da Windows 11 gerekir. En yeni sürümü [Sürümler](https://github.com/semihdagdelens/notchland/releases) sayfasından ya da doğrudan [buradan](https://github.com/semihdagdelens/notchland/releases/latest/download/Notchland.exe) indir, `Notchland.exe`'yi çalıştır. .NET kurmak gerekmez, exe'nin içinde gelir. Fareyi adanın üzerine getirince ya da **Ctrl+Alt+N**'ye basınca açılır.

Mac sürümünün çoğu orada da var: medya kontrolü (Spotify ile tarayıcı birlikte çalarken ikiye bölünen oynatıcı), Spotify sırası, takvim ve hava durumu, pano, raf, indirilenler, sistem, notlar, hesap makinesi, format çarkı, video bağlantısından MP3 / MP4 indirme ve kısayollar. Takvim etkinlikleri, şarkı sözleri, dikte, Koci, bildirim yansıtma ve AI ajanları yalnızca Mac'te.

Exe henüz imzasız olduğundan Windows ilk açılışta uyarabilir; SmartScreen'de **Ek bilgi → Yine de çalıştır** yeterli. Özelliklerin tamamı, kısayollar, güncelleme ve kaynaktan derleme için [windows/README.md](windows/README.md)'ye bak.

## İzinler

Her özellik yalnızca gerektiğinde izin ister:

| İzin | Ne için |
|---|---|
| Erişilebilirlik | Ses/parlaklık tuşlarını yakalamak, bildirimleri yansıtmak, dikteyi otomatik yapıştırmak |
| Takvim, Hatırlatıcılar | Takvim sekmesi ve etkinlik hatırlatmaları, Notlar sekmesindeki hatırlatıcılar |
| Otomasyon (Notlar) | Hızlı notları Notlar uygulamasıyla eşitlemek |
| Mikrofon, Konuşma Tanıma | Dikte |
| Sistem sesi kaydı | Ses dalgasını müziğin ritmine oturtmak (ses kaydedilmez, yalnızca ritim bilgisi saklanır) |
| Konum | Bulunduğun yerin hava durumu (verilmezse saat dilimindeki şehir kullanılır) |
| Bluetooth | Kulaklık pil seviyesi |

## Veriler ve ağ

- Yerel veriler `~/Library/Application Support/Notchland/` altında durur (pano geçmişi, raf, şarkı ritimleri, dinleme geçmişi).
- AI ajanları sekmesi açıkken `~/.claude/sessions/` altındaki oturum durumu dosyaları okunur; konuşma kayıtlarına dokunulmaz, hiçbir şey dışarı gönderilmez.
- Hava durumu için [Open-Meteo](https://open-meteo.com), şarkı sözleri için [LRCLIB](https://lrclib.net) kullanılır; ikisi de anahtar gerektirmez.
- Windows sürümünde veriler `%APPDATA%\Notchland\` altında durur; güncellemeler için yalnızca GitHub'daki sürüm listesine bakılır.

## Teşekkür

macOS 15.4 ve sonrasında sistem genelindeki medya bilgisi, [ungive/mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) (BSD-3) ile okunur; `Resources/MediaRemote/` altında kendi lisansıyla ([LICENSE](Resources/MediaRemote/LICENSE)) paketlenmiştir.

## Lisans

[MIT](LICENSE) © 2026 Semih Dağdelen
