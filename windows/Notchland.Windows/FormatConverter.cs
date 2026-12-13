using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using PdfSharp.Drawing;
using BitmapPixelFormat = Windows.Graphics.Imaging.BitmapPixelFormat;
using BitmapAlphaMode = Windows.Graphics.Imaging.BitmapAlphaMode;
using BitmapTransform = Windows.Graphics.Imaging.BitmapTransform;
using ExifOrientationMode = Windows.Graphics.Imaging.ExifOrientationMode;
using ColorManagementMode = Windows.Graphics.Imaging.ColorManagementMode;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using BitmapEncoder = System.Windows.Media.Imaging.BitmapEncoder;
using BitmapDecoder = System.Windows.Media.Imaging.BitmapDecoder;
using Windows.Media.MediaProperties;
using Windows.Media.Ocr;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;
using SharpPdf = PdfSharp.Pdf;
using WinPdf = Windows.Data.Pdf;

namespace Notchland;

/// WPF görüntü ve belge nesneleri STA iş parçacığı ister; ağır işler arayüzü dondurmasın diye kendi iş parçacığında.
static class Sta
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    public static Task Run(Action work) => Run(() => { work(); return true; });
}

/// Kaynağa dokunmaz; sonucu yanına yeni bir adla yazar.
static class FormatConverter
{
    public static double Quality => Math.Clamp(Settings.Current.ImageQuality, 0.3, 1);
    public static int MaxSide => Settings.Current.ImageMaxSide;

    static bool fontsReady;

    public static async Task<List<string>> ConvertAsync(string source, FileFormat format, Action<string, int>? progress = null, System.Threading.CancellationToken ct = default)
    {
        var family = Families.Of(source) ?? throw new ConversionException("Bu dosya türü desteklenmiyor");
        if (family == FormatFamily.Download) return new() { await DownloadAsync(source, format, progress, ct) };

        var dir = OutputDirectory(source);
        var name = Path.GetFileNameWithoutExtension(source);
        if (family == FormatFamily.Pdf && format is FileFormat.Png or FileFormat.Jpeg)
            return await RenderPdfAsync(source, format, dir, name);

        var destination = UniquePath(dir, name, format.Extension());
        try
        {
            switch (family)
            {
                case FormatFamily.Image:
                    if (format == FileFormat.Ocr) await WriteRecognized(await OcrImageAsync(source), destination);
                    else if (format.NeedsFFmpeg()) await ImageWithFFmpeg(source, format, destination);
                    else await Sta.Run(() => ConvertImage(source, format, destination));
                    break;
                case FormatFamily.Video:
                case FormatFamily.Audio:
                    await ConvertMediaAsync(source, format, family, destination, progress);
                    break;
                case FormatFamily.Document:
                    await ConvertDocumentAsync(source, format, destination);
                    break;
                case FormatFamily.Data:
                    TableData.Convert(source, format, destination);
                    break;
                case FormatFamily.Pdf:
                    if (format == FileFormat.Ocr) await WriteRecognized(await OcrPdfAsync(source), destination);
                    else ExtractPdfText(source, destination);
                    break;
            }
        }
        catch
        {
            // Yarım kalan çıktı kaynağın yanında kalmasın.
            try { if (File.Exists(destination)) File.Delete(destination); } catch { }
            throw;
        }
        return new() { destination };
    }

    // MARK: - Hedef konum

    /// Pano kaydı ve geçici içerikler kullanıcının görmediği klasörlerde durur; sonuç Masaüstüne gider.
    public static string OutputDirectory(string source)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(source)) ?? "";
        var hidden = new[] { Path.GetTempPath(), Store.Dir }.Select(p => Path.GetFullPath(p).TrimEnd('\\'));
        bool isHidden = hidden.Any(h => dir.StartsWith(h, StringComparison.OrdinalIgnoreCase));
        if (!isHidden && CanWrite(dir)) return dir;
        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, $".notchland-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// Var olan bir dosyanın üzerine asla yazma.
    public static string UniquePath(string dir, string name, string ext)
    {
        var path = Path.Combine(dir, $"{name}.{ext}");
        for (int i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(dir, $"{name} {i}.{ext}");
        return path;
    }

    // MARK: - Görsel

    /// EXIF yönü uygulanmış, istenirse en uzun kenarı `maxSide`'ı geçmeyecek kadar küçültülmüş görsel (büyütmez).
    public static BitmapSource LoadUpright(string path, int maxSide = 0) => LoadUpright(path, maxSide, out _);

    public static BitmapSource LoadUpright(string path, int maxSide, out BitmapFrame frame)
    {
        BitmapDecoder decoder;
        try
        {
            decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        catch
        {
            throw new ConversionException("Görsel okunamadı (Windows bu biçimi açamıyor olabilir; Microsoft Store'dan HEIF/WebP/AV1 uzantısını kur)");
        }
        frame = decoder.Frames[0];
        BitmapSource image = frame;
        int orientation = Orientation(frame.Metadata as BitmapMetadata);
        if (orientation > 1)
        {
            var g = new TransformGroup();
            switch (orientation)
            {
                case 2: g.Children.Add(new ScaleTransform(-1, 1)); break;
                case 3: g.Children.Add(new RotateTransform(180)); break;
                case 4: g.Children.Add(new ScaleTransform(1, -1)); break;
                case 5: g.Children.Add(new ScaleTransform(-1, 1)); g.Children.Add(new RotateTransform(270)); break;
                case 6: g.Children.Add(new RotateTransform(90)); break;
                case 7: g.Children.Add(new ScaleTransform(-1, 1)); g.Children.Add(new RotateTransform(90)); break;
                case 8: g.Children.Add(new RotateTransform(270)); break;
            }
            image = new TransformedBitmap(image, g);
        }
        int longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (maxSide > 0 && longest > maxSide)
        {
            double k = (double)maxSide / longest;
            image = new TransformedBitmap(image, new ScaleTransform(k, k));
        }
        image = new WriteableBitmap(image is BitmapSource b && b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0));
        image.Freeze();
        return image;
    }

    static int Orientation(BitmapMetadata? m)
    {
        if (m == null) return 1;
        foreach (var q in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}", "System.Photo.Orientation" })
        {
            try
            {
                var v = q.StartsWith("System") ? m.GetQuery(q) : m.GetQuery(q);
                if (v is ushort u) return u;
                if (v != null && int.TryParse(v.ToString(), out var i)) return i;
            }
            catch { }
        }
        return 1;
    }

    /// Şeffaflık taşımayan biçimler için beyaz zemine oturtur; pencere gölgeli ekran görüntüleri siyah zeminli çıkmasın.
    public static BitmapSource Flatten(BitmapSource src)
    {
        var bgra = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        var outPx = new byte[w * h * 3];
        for (int i = 0, o = 0; i < px.Length; i += 4, o += 3)
        {
            double a = px[i + 3] / 255.0;
            outPx[o] = (byte)(px[i] * a + 255 * (1 - a));
            outPx[o + 1] = (byte)(px[i + 1] * a + 255 * (1 - a));
            outPx[o + 2] = (byte)(px[i + 2] * a + 255 * (1 - a));
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, outPx, w * 3);
        result.Freeze();
        return result;
    }

    public static BitmapEncoder Encoder(FileFormat format) => format switch
    {
        FileFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = (int)Math.Round(Quality * 100) },
        FileFormat.Bmp => new BmpBitmapEncoder(),
        FileFormat.Gif => new GifBitmapEncoder(),
        FileFormat.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
        _ => new PngBitmapEncoder(),
    };

    public static void Save(BitmapSource image, FileFormat format, string destination, BitmapMetadata? metadata = null)
    {
        if (format is FileFormat.Jpeg or FileFormat.Bmp) image = Flatten(image);
        var enc = Encoder(format);
        enc.Frames.Add(metadata == null ? BitmapFrame.Create(image) : BitmapFrame.Create(image, null, metadata, null));
        using var fs = File.Create(destination);
        enc.Save(fs);
    }

    static void ConvertImage(string source, FileFormat format, string destination)
    {
        switch (format)
        {
            case FileFormat.Pdf:
                ImagesToPdf(new[] { source }, destination);
                return;
            case FileFormat.Ico:
            case FileFormat.Icns:
                WriteIcon(LoadUpright(source), format, destination);
                return;
            default:
                Save(LoadUpright(source, MaxSide), format, destination);
                return;
        }
    }

    /// Kare tuvale ortalanmış, şeffaf kenarlı PNG.
    public static byte[] SquarePng(BitmapSource image, int side)
    {
        double k = (double)side / Math.Max(image.PixelWidth, image.PixelHeight);
        double w = image.PixelWidth * k, h = image.PixelHeight * k;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect((side - w) / 2, (side - h) / 2, w, h));
        var rt = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        rt.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rt));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// ICO ve ICNS: ikisi de PNG kareleri taşıyabilen basit kaplar; elle yazılır.
    static void WriteIcon(BitmapSource image, FileFormat format, string destination)
    {
        using var fs = File.Create(destination);
        using var w = new BinaryWriter(fs);
        if (format == FileFormat.Ico)
        {
            int[] sizes = { 16, 32, 48, 256 };
            var data = sizes.Select(s => SquarePng(image, s)).ToArray();
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(data[i].Length); w.Write(offset);
                offset += data[i].Length;
            }
            foreach (var d in data) w.Write(d);
        }
        else
        {
            (string type, int size)[] entries = { ("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024) };
            var data = entries.Select(e => SquarePng(image, e.size)).ToArray();
            w.Write(Encoding.ASCII.GetBytes("icns"));
            WriteBigEndian(w, 8 + data.Sum(d => d.Length + 8));
            for (int i = 0; i < entries.Length; i++)
            {
                w.Write(Encoding.ASCII.GetBytes(entries[i].type));
                WriteBigEndian(w, data[i].Length + 8);
                w.Write(data[i]);
            }
        }
    }

    static void WriteBigEndian(BinaryWriter w, int v)
    {
        w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v);
    }

    /// WebP/AVIF'i Windows yazamaz; ffmpeg HEIC okuyamaz ve EXIF yönünü uygulamaz. Bu yüzden görsel önce
    /// düz bir PNG'ye açılır. Hareketli GIF kareleri korunsun diye doğrudan verilir.
    static async Task ImageWithFFmpeg(string source, FileFormat format, string destination)
    {
        var input = source;
        string? temp = null;
        if (!source.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
        {
            temp = Path.Combine(Path.GetTempPath(), $"notchland-{Guid.NewGuid():N}.png");
            await Sta.Run(() => Save(LoadUpright(source, MaxSide), FileFormat.Png, temp));
            input = temp;
        }
        try
        {
            var args = format == FileFormat.Webp
                ? new List<string> { "-c:v", "libwebp", "-quality", ((int)(Quality * 100)).ToString(), "-loop", "0" }
                : new List<string> { "-c:v", "libaom-av1", "-still-picture", "1", "-crf", ((int)((1 - Quality) * 50 + 10)).ToString(), "-cpu-used", "6" };
            await RunFFmpeg(input, args, destination);
        }
        finally { if (temp != null) try { File.Delete(temp); } catch { } }
    }

    // MARK: - PDF

    static void EnsureFonts()
    {
        if (fontsReady) return;
        fontsReady = true;
        try { PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public static SharpPdf.PdfDocument OpenPdf(string path)
    {
        try { return PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import); }
        catch { throw new ConversionException("PDF okunamadı ya da parolalı"); }
    }

    /// Her görsel kendi boyutunda bir sayfa olur.
    public static void ImagesToPdf(IEnumerable<string> sources, string destination)
    {
        using var doc = new SharpPdf.PdfDocument();
        foreach (var source in sources)
        {
            BitmapSource image;
            try { image = LoadUpright(source, MaxSide); } catch { continue; }
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(image.PixelWidth * 0.75);
            page.Height = XUnit.FromPoint(image.PixelHeight * 0.75);
            var ms = new MemoryStream();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            enc.Save(ms);
            ms.Position = 0;
            using var gfx = XGraphics.FromPdfPage(page);
            using var x = XImage.FromStream(ms);
            gfx.DrawImage(x, 0, 0, page.Width.Point, page.Height.Point);
        }
        if (doc.PageCount == 0) throw new ConversionException("Görseller okunamadı");
        doc.Save(destination);
    }

    static async Task<WinPdf.PdfDocument> OpenWinPdf(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            return await WinPdf.PdfDocument.LoadFromFileAsync(file);
        }
        catch { throw new ConversionException("PDF okunamadı ya da parolalı"); }
    }

    static async Task<InMemoryRandomAccessStream> RenderPage(WinPdf.PdfDocument doc, uint index, double scale)
    {
        using var page = doc.GetPage(index);
        var ms = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(ms, new WinPdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)(page.Size.Width * scale),
            DestinationHeight = (uint)(page.Size.Height * scale),
            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
        });
        ms.Seek(0);
        return ms;
    }

    /// Her sayfa ayrı dosya olur: tek sayfada `ad.png`, çok sayfada `ad-1.png`, `ad-2.png`…
    static async Task<List<string>> RenderPdfAsync(string source, FileFormat format, string dir, string name)
    {
        var doc = await OpenWinPdf(source);
        var outputs = new List<string>();
        for (uint i = 0; i < doc.PageCount; i++)
        {
            using var ms = await RenderPage(doc, i, 2);
            var bytes = new byte[ms.Size];
            using (var s = ms.AsStreamForRead()) { var mem = new MemoryStream(); await s.CopyToAsync(mem); bytes = mem.ToArray(); }
            var path = UniquePath(dir, doc.PageCount == 1 ? name : $"{name}-{i + 1}", format.Extension());
            await Sta.Run(() =>
            {
                var dec = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Save(dec.Frames[0], format, path);
            });
            outputs.Add(path);
        }
        if (outputs.Count == 0) throw new ConversionException("PDF'te sayfa yok");
        return outputs;
    }

    static void ExtractPdfText(string source, string destination)
    {
        var sb = new StringBuilder();
        try
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(source);
            foreach (var page in doc.GetPages())
            {
                var text = UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page);
                if (!string.IsNullOrWhiteSpace(text)) sb.AppendLine(text.Trim()).AppendLine();
            }
        }
        catch { throw new ConversionException("PDF okunamadı ya da parolalı"); }
        if (string.IsNullOrWhiteSpace(sb.ToString())) throw new ConversionException("PDF'te metin yok (taranmış olabilir, OCR'ı dene)");
        File.WriteAllText(destination, sb.ToString().TrimEnd() + "\n", new UTF8Encoding(false));
    }

    // MARK: - Metin tanıma (OCR)

    /// Windows'un cihaz içi OCR'ı; görsel hiçbir yere gönderilmez. Türkçe dil paketi yoksa kullanıcının dili.
    static OcrEngine Engine()
    {
        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("tr")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        return engine ?? throw new ConversionException("Windows'ta OCR dili kurulu değil (Ayarlar › Dil)");
    }

    static async Task<string> Recognize(IRandomAccessStream stream)
    {
        var engine = Engine();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        uint max = OcrEngine.MaxImageDimension;
        var transform = new BitmapTransform();
        uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
        if (w > max || h > max)
        {
            double k = (double)max / Math.Max(w, h);
            transform.ScaledWidth = (uint)(decoder.PixelWidth * k);
            transform.ScaledHeight = (uint)(decoder.PixelHeight * k);
        }
        using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await engine.RecognizeAsync(bmp);
        return string.Join("\n", result.Lines.Select(l => l.Text));
    }

    static async Task<string> OcrImageAsync(string source)
    {
        var file = await StorageFile.GetFileFromPathAsync(source);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        return await Recognize(stream);
    }

    /// Taranmış PDF'in metin katmanı olmadığından her sayfa görüntüye çizilip okunur.
    static async Task<string> OcrPdfAsync(string source)
    {
        var doc = await OpenWinPdf(source);
        var pages = new List<string>();
        for (uint i = 0; i < doc.PageCount; i++)
        {
            using var ms = await RenderPage(doc, i, 2);
            var text = await Recognize(ms);
            if (!string.IsNullOrWhiteSpace(text)) pages.Add(text);
        }
        return string.Join("\n\n", pages);
    }

    static async Task WriteRecognized(string text, string destination)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ConversionException("Okunabilir yazı bulunamadı");
        await File.WriteAllTextAsync(destination, text, new UTF8Encoding(false));
    }

    // MARK: - Video ve ses

    /// Önce Windows'un Media Foundation'ı denenir; onun yazamadığı biçimler ve açamadığı kaynaklar ffmpeg'e gider.
    static async Task ConvertMediaAsync(string source, FileFormat format, FormatFamily family, string destination, Action<string, int>? progress)
    {
        var profile = Profile(format);
        if (profile != null)
        {
            try
            {
                await Transcode(source, destination, profile, p => progress?.Invoke(format.Title(), p));
                return;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(destination)) File.Delete(destination); } catch { }
                if (ExternalTool.FFmpeg == null)
                    throw ex is ConversionException ? ex : new ConversionException("Windows bu dosyayı dönüştüremedi (ffmpeg kurulursa dener: winget install Gyan.FFmpeg)");
            }
        }
        await RunFFmpeg(source, FFmpegArguments(format), destination);
    }

    static MediaEncodingProfile? Profile(FileFormat format) => format switch
    {
        FileFormat.Mp4 or FileFormat.M4v => MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto),
        FileFormat.Wmv => MediaEncodingProfile.CreateWmv(VideoEncodingQuality.Auto),
        FileFormat.Mp3 => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High),
        FileFormat.M4a => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High),
        FileFormat.Wav => MediaEncodingProfile.CreateWav(AudioEncodingQuality.High),
        FileFormat.Flac => MediaEncodingProfile.CreateFlac(AudioEncodingQuality.High),
        FileFormat.Wma => MediaEncodingProfile.CreateWma(AudioEncodingQuality.High),
        _ => null,
    };

    static async Task Transcode(string source, string destination, MediaEncodingProfile profile, Action<int> progress)
    {
        var src = await StorageFile.GetFileFromPathAsync(source);
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(destination)!);
        var dst = await folder.CreateFileAsync(Path.GetFileName(destination), CreationCollisionOption.FailIfExists);
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        var prepared = await transcoder.PrepareFileTranscodeAsync(src, dst, profile);
        if (!prepared.CanTranscode)
        {
            await dst.DeleteAsync();
            throw new ConversionException(prepared.FailureReason switch
            {
                TranscodeFailureReason.CodecNotFound => "Bu dosyanın kodlayıcısı Windows'ta yok",
                TranscodeFailureReason.InvalidProfile => "Bu dosya bu biçime çevrilemiyor",
                _ => "Windows bu dosyayı dönüştüremedi",
            });
        }
        int last = -1;
        var op = prepared.TranscodeAsync();
        op.Progress = (_, p) =>
        {
            int step = (int)p / 10 * 10;
            if (step != last) { last = step; progress(step); }
        };
        await op;
    }

    static List<string> FFmpegArguments(FileFormat format)
    {
        var h264 = new List<string> { "-c:v", "libx264", "-crf", "20", "-preset", "medium", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-sn" };
        return format switch
        {
            FileFormat.Mp4 or FileFormat.M4v => h264.Concat(new[] { "-movflags", "+faststart" }).ToList(),
            FileFormat.Mov => h264,
            FileFormat.Mkv => new() { "-c:v", "copy", "-c:a", "copy", "-sn" },
            FileFormat.Webm => new() { "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-c:a", "libopus", "-b:a", "128k", "-sn" },
            // Ortak palet tüm kareler için üretilmezse GIF'te renk bantları çıkar.
            FileFormat.Gif => new() { "-vf", "fps=12,scale='min(480,iw)':-2:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse", "-loop", "0" },
            FileFormat.Wmv => new() { "-c:v", "wmv2", "-q:v", "3", "-c:a", "wmav2", "-b:a", "192k" },
            FileFormat.Mp3 => new() { "-vn", "-c:a", "libmp3lame", "-q:a", "2" },
            FileFormat.M4a => new() { "-vn", "-c:a", "aac", "-b:a", "256k" },
            FileFormat.Wav => new() { "-vn", "-c:a", "pcm_s16le" },
            FileFormat.Aiff => new() { "-vn", "-c:a", "pcm_s16be" },
            FileFormat.Flac => new() { "-vn", "-c:a", "flac" },
            FileFormat.Wma => new() { "-vn", "-c:a", "wmav2", "-b:a", "192k" },
            _ => new(),
        };
    }

    public static async Task RunFFmpeg(string input, List<string> args, string destination)
    {
        var ffmpeg = ExternalTool.FFmpeg ?? throw new ConversionException("ffmpeg kurulu değil (winget install Gyan.FFmpeg)");
        var all = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-i", input };
        all.AddRange(args);
        all.Add(destination);
        var (code, _, err) = await RunProcess(ffmpeg, all);
        if (code != 0)
        {
            try { if (File.Exists(destination)) File.Delete(destination); } catch { }
            var line = err.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
            throw new ConversionException(string.IsNullOrEmpty(line) ? "ffmpeg dönüştüremedi" : "ffmpeg: " + line);
        }
    }

    public static async Task<(int Code, string Out, string Err)> RunProcess(string exe, IEnumerable<string> args, Action<string>? onLine = null, System.Threading.CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var p = Process.Start(psi) ?? throw new ConversionException("Araç başlatılamadı");
        var output = new StringBuilder();
        var error = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data == null) return; output.AppendLine(e.Data); onLine?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) error.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        /// İptalde işlem ağacıyla birlikte öldürülür (yt-dlp ffmpeg'i alt süreç olarak çalıştırır).
        using var registration = ct.Register(() => { try { p.Kill(true); } catch { } });
        await p.WaitForExitAsync();
        ct.ThrowIfCancellationRequested();
        return (p.ExitCode, output.ToString(), error.ToString());
    }

    // MARK: - İndirme

    const string ProgressPrefix = "NOTCHLAND";

    /// H.264 öncelikli seçilir ki dosya her oynatıcıda açılsın. Yarım parçalar geçici klasörde durur;
    /// İndirilenler'e yalnızca bitmiş dosya düşer.
    static async Task<string> DownloadAsync(string link, FileFormat format, Action<string, int>? progress, System.Threading.CancellationToken ct)
    {
        var tool = ExternalTool.YtDlp ?? throw new ConversionException("yt-dlp kurulu değil (winget install yt-dlp.yt-dlp)");
        var partial = Path.Combine(Path.GetTempPath(), "NotchlandDownloads");
        Directory.CreateDirectory(partial);
        var args = new List<string>
        {
            "--ignore-config", "--no-playlist", "--no-warnings", "--no-mtime", "--encoding", "utf-8",
            // Canlı yayın hiç bitmez; arka planda sonsuza dek inmesin.
            "--match-filter", "!is_live",
            "-P", "home:" + Native.DownloadsFolder(), "-P", "temp:" + partial, "-o", "%(title).150B.%(ext)s",
            "--print", "after_move:filepath",
            "--progress", "--newline", "--progress-template", $"download:{ProgressPrefix} %(info.vcodec)s %(progress._percent_str)s",
        };
        if (ExternalTool.FFmpeg is { } ff) args.AddRange(new[] { "--ffmpeg-location", ff });
        if (format == FileFormat.Mp3) args.AddRange(new[] { "-x", "--audio-format", "mp3", "--audio-quality", "2" });
        else args.AddRange(new[] { "-S", "vcodec:h264,res,acodec:aac", "--merge-output-format", "mp4" });
        args.Add("--");
        args.Add(link.Trim());

        string last = "";
        var (code, _, _) = await RunProcess(tool, args, line =>
        {
            line = line.Trim();
            if (line.StartsWith(ProgressPrefix))
            {
                // "NOTCHLAND avc1.640028  42.3%": MP4 önce görüntü, sonra ses olarak iki parça iner.
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && double.TryParse(parts[2].TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pct))
                    progress?.Invoke(format == FileFormat.Mp4 && parts[1] == "none" ? "Ses" : format.Title(), (int)pct);
            }
            else if (line.Length > 0) last = line;
        }, ct);
        if (code != 0 || !File.Exists(last)) throw new ConversionException("Bu bağlantı indirilemedi");
        return last;
    }

    // MARK: - Belge

    /// Windows'ta macOS'in textutil'i gibi genel bir belge çevirici yok: belge paragraflarına ayrılıp hedef biçim
    /// elle yazılır. RTF'in biçimi WPF ile okunur; diğerlerinde yalnızca metin ve paragraflar taşınır.
    static async Task ConvertDocumentAsync(string source, FileFormat format, string destination)
    {
        var paragraphs = await ReadDocument(source);
        if (paragraphs.All(string.IsNullOrWhiteSpace)) throw new ConversionException("Belgede metin yok");
        switch (format)
        {
            case FileFormat.Txt:
                File.WriteAllText(destination, string.Join("\r\n", paragraphs) + "\r\n", new UTF8Encoding(false));
                break;
            case FileFormat.Html:
                File.WriteAllText(destination, Html(paragraphs, Path.GetFileNameWithoutExtension(source)), new UTF8Encoding(false));
                break;
            case FileFormat.Rtf:
                await Sta.Run(() =>
                {
                    var doc = new FlowDocument();
                    foreach (var p in paragraphs) doc.Blocks.Add(new Paragraph(new Run(p)));
                    using var fs = File.Create(destination);
                    new TextRange(doc.ContentStart, doc.ContentEnd).Save(fs, DataFormats.Rtf);
                });
                break;
            case FileFormat.Docx:
                WriteDocx(paragraphs, destination);
                break;
            case FileFormat.Odt:
                WriteOdt(paragraphs, destination);
                break;
            case FileFormat.Pdf:
                TextToPdf(paragraphs, destination);
                break;
            default:
                throw new ConversionException($"{format.Title()} yazılamıyor");
        }
    }

    public static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿'); }
        catch
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    static async Task<List<string>> ReadDocument(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        static List<string> Lines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        switch (ext)
        {
            case ".rtf":
                return Lines(await Sta.Run(() =>
                {
                    var doc = new FlowDocument();
                    var range = new TextRange(doc.ContentStart, doc.ContentEnd);
                    using var fs = File.OpenRead(path);
                    range.Load(fs, DataFormats.Rtf);
                    return range.Text.TrimEnd();
                }));
            case ".htm":
            case ".html":
                var html = ReadText(path);
                html = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<br\s*/?>|</(p|div|h[1-6]|li|tr)>", "\n", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, "<[^>]+>", "");
                return Lines(WebUtility.HtmlDecode(html)).Select(l => l.Trim()).Where((l, i) => l.Length > 0 || i > 0).ToList();
            case ".docx":
                return ReadZipXml(path, "word/document.xml", "p", "t", "tab", "br");
            case ".odt":
                return ReadZipXml(path, "content.xml", null, null, "tab", "line-break");
            default:
                return Lines(ReadText(path));
        }
    }

    /// DOCX'te w:p paragraf, w:t metin; ODT'de text:p/text:h paragraf, içindeki her metin düğümü.
    static List<string> ReadZipXml(string path, string entry, string? paragraph, string? textNode, string tab, string br)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var e = zip.GetEntry(entry) ?? throw new ConversionException("Belge okunamadı");
            using var s = e.Open();
            var xml = XDocument.Load(s);
            var result = new List<string>();
            var paragraphs = paragraph != null
                ? xml.Descendants().Where(x => x.Name.LocalName == paragraph)
                : xml.Descendants().Where(x => x.Name.LocalName is "p" or "h");
            foreach (var p in paragraphs)
            {
                var sb = new StringBuilder();
                foreach (var node in p.DescendantNodes())
                {
                    if (node is XElement el)
                    {
                        if (el.Name.LocalName == tab) sb.Append('\t');
                        else if (el.Name.LocalName == br) sb.Append('\n');
                        else if (el.Name.LocalName == "s" && paragraph == null) sb.Append(' ');
                    }
                    else if (node is XText t && (textNode == null || (t.Parent?.Name.LocalName == textNode)))
                        sb.Append(t.Value);
                }
                result.Add(sb.ToString());
            }
            return result;
        }
        catch (ConversionException) { throw; }
        catch { throw new ConversionException("Belge okunamadı"); }
    }

    static string Html(List<string> paragraphs, string title)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"tr\">\n<head>\n<meta charset=\"utf-8\">\n<title>")
          .Append(WebUtility.HtmlEncode(title)).Append("</title>\n</head>\n<body>\n");
        foreach (var p in paragraphs)
            sb.Append(p.Length == 0 ? "<p>&nbsp;</p>\n" : $"<p>{WebUtility.HtmlEncode(p)}</p>\n");
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    static void WriteDocx(List<string> paragraphs, string destination)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = new XElement(w + "body",
            paragraphs.Select(p => new XElement(w + "p",
                new XElement(w + "r", new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), p)))));
        var document = new XDocument(new XElement(w + "document", new XAttribute(XNamespace.Xmlns + "w", w), body));
        using var zip = ZipFile.Open(destination, ZipArchiveMode.Create);
        Entry(zip, "[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
        Entry(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        Entry(zip, "word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + document.ToString(SaveOptions.DisableFormatting));
    }

    static void WriteOdt(List<string> paragraphs, string destination)
    {
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        var content = new XDocument(new XElement(office + "document-content",
            new XAttribute(XNamespace.Xmlns + "office", office),
            new XAttribute(XNamespace.Xmlns + "text", text),
            new XAttribute(office + "version", "1.2"),
            new XElement(office + "body", new XElement(office + "text",
                paragraphs.Select(p => new XElement(text + "p", p))))));
        using var zip = ZipFile.Open(destination, ZipArchiveMode.Create);
        // ODT'de mimetype ilk ve sıkıştırmasız olmalı.
        Entry(zip, "mimetype", "application/vnd.oasis.opendocument.text", CompressionLevel.NoCompression);
        Entry(zip, "META-INF/manifest.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.2\"><manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"application/vnd.oasis.opendocument.text\"/><manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/></manifest:manifest>");
        Entry(zip, "content.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + content.ToString(SaveOptions.DisableFormatting));
    }

    static void Entry(ZipArchive zip, string name, string content, CompressionLevel level = CompressionLevel.Optimal)
    {
        var e = zip.CreateEntry(name, level);
        using var s = e.Open();
        var bytes = new UTF8Encoding(false).GetBytes(content);
        s.Write(bytes, 0, bytes.Length);
    }

    /// A4, kelime kelime satıra bölünür, sayfa dolunca yenisine geçilir.
    static void TextToPdf(List<string> paragraphs, string destination)
    {
        EnsureFonts();
        using var doc = new SharpPdf.PdfDocument();
        var font = new XFont("Arial", 11);
        const double margin = 56, lineHeight = 15;
        SharpPdf.PdfPage? page = null;
        XGraphics? gfx = null;
        double y = 0, width = 0;
        void NewPage()
        {
            gfx?.Dispose();
            page = doc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            gfx = XGraphics.FromPdfPage(page);
            y = margin;
            width = page.Width.Point - margin * 2;
        }
        NewPage();
        foreach (var paragraph in paragraphs)
        {
            var words = paragraph.Replace("\t", "    ").Split(' ');
            var line = "";
            void Flush()
            {
                if (y + lineHeight > page!.Height.Point - margin) NewPage();
                gfx!.DrawString(line, font, XBrushes.Black, new XPoint(margin, y + 11));
                y += lineHeight;
                line = "";
            }
            foreach (var word in words)
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && gfx!.MeasureString(candidate, font).Width > width) { Flush(); line = word; }
                else line = candidate;
            }
            Flush();
        }
        gfx?.Dispose();
        doc.Save(destination);
    }
}
