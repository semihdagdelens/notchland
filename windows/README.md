# Notchland for Windows

Windows'ta çentik olmadığı için Notchland burada ekranın üst ortasında duran siyah bir **ada** olarak çalışır. Boştayken ince bir çizgidir, müzik çalarken kapak ve ses dalgası gösterir. Fareyi üzerine getirince ya da **Ctrl+Alt+N**'ye basınca açılır.

Windows 10 (2004 ve sonrası) ya da Windows 11 gerekir. Kurulum yok: `Notchland.exe`'yi çalıştırman yeterli. .NET kurmana da gerek yok, exe'nin içinde geliyor.

> İlk açılışta Windows SmartScreen "tanınmayan uygulama" diyebilir: **Ek bilgi → Yine de çalıştır**. Exe imzasız olduğu için bu uyarı çıkıyor.

## Özellikler

**Kapalı adada**
- Müzik çalarken solda kapak, sağda kapak renginde ses dalgası (Ayarlar sekmesinden kapatılabilir; kapatılınca ada ince çizgi olarak kalır)
- Tam ekran video ya da oyunda ada gizlenir

**Açık adada (sekmeler)**
- **Ana sayfa**: Spotify, tarayıcıdaki YouTube, Medya Oynatıcı vb. için çalan şarkı, ilerleme ve kontroller; arka plan kapak rengine bürünür. Yanda saat, tarih, hava durumu ve pil.
- **Takvim**: haftalık şerit, hafta numarası, 5 günlük hava durumu. Şehir adına tıklayıp değiştirebilirsin.
- **Pano**: metin, bağlantı, görsel ve dosya geçmişi. Karta tıklayınca öndeki uygulamaya yapıştırır. Şifre yöneticilerinin geçmişe alınmasın diye işaretlediği kopyalar kaydedilmez.
- **Raf**: adaya sürüklenen dosyalar burada bekler; tek tek ya da "Hepsini sürükle" ile istediğin yere bırakırsın. Dosyalar kopyalanmaz, yalnızca yolları tutulur.
- **İndirilenler**: son indirilen dosyalar; çift tıkla aç, sürükleyip bırak.
- **Sistem**: işlemci, bellek, ağ ve disk, küçük grafiklerle.
- **Notlar**: hızlı notlar (Enter ekler, çift tık düzenler).
- **Ayarlar**: müzik çalarken kapağı gösterme, tam ekranda gizleme, Windows açılınca başlatma, panel boyutu ve hava durumu şehri.
- **Hesap makinesi**: yazdıkça sonuç; `^`, `%`, `√`, `π`, parantez; ondalık için virgül de olur. Geçmişi tutar.

## Kısayollar

| Kısayol | Ne yapar |
|---|---|
| Ctrl+Alt+N | Adayı aç / kapat |
| Ctrl+Alt+P | Doğrudan Pano sekmesini aç |
| ← → ya da 1–9 | Sekmeler arasında geç (ada açıkken) |
| Boşluk | Ana sayfada oynat / duraklat |
| Esc | Kapat |

Bildirim alanındaki Notchland simgesinin sağ tık menüsünden panel boyutu (Küçük / Orta / Büyük), Windows açılınca başlatma ve çıkış ayarlanır.

## Veriler ve ağ

- Pano geçmişi, raf, notlar ve ayarlar `%APPDATA%\Notchland\` altında durur; hiçbir şey dışarı gönderilmez.
- Hava durumu için yalnızca [Open-Meteo](https://open-meteo.com) kullanılır (anahtar gerektirmez). Konum izni istenmez, Takvim sekmesindeki şehir adı kullanılır.

## Mac sürümünde olup burada olmayanlar

Windows'ta karşılığı olmayan ya da çok farklı çalışan özellikler: takvim etkinlikleri ve Hatırlatıcılar, senkron şarkı sözleri, dikte, Koci, bildirim yansıtma, kulaklık pili, AI ajanları, format çarkı, Wrapped ve ses/parlaklık HUD'u (Windows kendi göstergesini gösteriyor).

## Derleme

C# / WPF ile yazıldı (`Notchland.Windows/`). Mac'te ya da Windows'ta .NET 10 SDK ile:

```sh
./windows/build.sh          # → build/windows/Notchland.exe (tek dosya, ~75 MB)
```

Windows'ta betik yerine aynı `dotnet publish` komutu da çalıştırılabilir.
