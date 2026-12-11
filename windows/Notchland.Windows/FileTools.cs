using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using Path = System.IO.Path;
using SharpPdf = PdfSharp.Pdf;

namespace Notchland;

/// Çarkın arka yüzü: biçimi değil dosyanın kendisini değiştiren araçlar. Ön yüz dönüştürür, arka yüz düzenler.
enum FileTool { Crop, Rotate, HalfSize, Grayscale, StripMetadata, ImagesToPdf, CompressPdf, SplitPdf, MergePdf, Zip }

static class FileToolInfo
{
    public static string Title(this FileTool t) => t switch
    {
        FileTool.Crop => "Kırp",
        FileTool.Rotate => "Döndür",
        FileTool.HalfSize => "Yarı boyut",
        FileTool.Grayscale => "Siyah beyaz",
        FileTool.StripMetadata => "Meta sil",
        FileTool.ImagesToPdf => "Tek PDF",
        FileTool.CompressPdf => "Küçült",
        FileTool.SplitPdf => "Böl",
        FileTool.MergePdf => "Birleştir",
        _ => "ZIP",
    };

    public static string Glyph(this FileTool t) => t switch
    {
        FileTool.Crop => "",
        FileTool.Rotate => "",
        FileTool.HalfSize => "",
        FileTool.Grayscale => "",
        FileTool.StripMetadata => "",
        FileTool.ImagesToPdf => "",
        FileTool.CompressPdf => "",
        FileTool.SplitPdf => "",
        FileTool.MergePdf => "",
        _ => "",
    };

    public static string Hint(this FileTool t) => t switch
    {
        FileTool.Crop => "Çerçeve çiz, yalnızca o kısım kalsın",
        FileTool.Rotate => "90° saat yönünde",
        FileTool.HalfSize => "En ve boy yarıya iner",
        FileTool.Grayscale => "Renkler gri tonlara döner",
        FileTool.StripMetadata => "Konum, kamera ve tarih bilgisi silinir",
        FileTool.ImagesToPdf => "Görseller ad sırasıyla tek PDF olur",
        FileTool.CompressPdf => "Akışları sıkıştırıp dosyayı küçültür",
        FileTool.SplitPdf => "Her sayfa ayrı PDF olur",
        FileTool.MergePdf => "PDF'ler ad sırasıyla tek dosya olur",
        _ => "Tek arşivde toplar",
    };

    /// Aileye ve dosya sayısına uyan araçlar; birleştirme gibi olanlar ancak birden çok dosyayla anlamlı.
    public static List<FileTool> For(FormatFamily family, int count)
    {
        bool many = count > 1;
        return family switch
        {
            FormatFamily.Image => new List<FileTool> { FileTool.Crop, FileTool.Rotate, FileTool.HalfSize, FileTool.Grayscale, FileTool.StripMetadata }
                .Concat(many ? new[] { FileTool.ImagesToPdf } : Array.Empty<FileTool>()).Append(FileTool.Zip).ToList(),
            FormatFamily.Pdf => (many ? new List<FileTool> { FileTool.MergePdf } : new()).Concat(new[] { FileTool.CompressPdf, FileTool.SplitPdf, FileTool.Zip }).ToList(),
            FormatFamily.Download => new(),
            _ => new() { FileTool.Zip },
        };
    }
}

/// Araçların işi. Kaynak dosyaya dokunulmaz; sonuç yanına `ad-ek.uzantı` olarak yazılır.
static class FileToolRunner
{
    public static async Task<List<string>> RunAsync(FileTool tool, IReadOnlyList<string> sources)
    {
        switch (tool)
        {
            case FileTool.Rotate: return await Each(sources, s => EditImage(s, "döndürülmüş", rotate: true));
            case FileTool.HalfSize: return await Each(sources, s => EditImage(s, "küçük", scale: 0.5));
            case FileTool.Grayscale: return await Each(sources, s => EditImage(s, "siyah-beyaz", grayscale: true));
            case FileTool.StripMetadata: return await Each(sources, s => EditImage(s, "temiz", keepMetadata: false));
            case FileTool.ImagesToPdf:
            {
                var sorted = Sorted(sources);
                var dest = Destination(sorted[0], "birleşik", "pdf");
                await Sta.Run(() => FormatConverter.ImagesToPdf(sorted, dest));
                return new() { dest };
            }
            case FileTool.MergePdf: return await Task.Run(() => new List<string> { MergePdf(Sorted(sources)) });
            case FileTool.SplitPdf: return await Task.Run(() => sources.SelectMany(SplitPdf).ToList());
            case FileTool.CompressPdf: return await Task.Run(() => sources.Select(CompressPdf).ToList());
            case FileTool.Zip: return await Task.Run(() => new List<string> { Zip(sources) });
            default: return new();
        }
    }

    static Task<List<string>> Each(IReadOnlyList<string> sources, Func<string, string> work) =>
        Sta.Run(() => sources.Select(work).ToList());

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int StrCmpLogicalW(string a, string b);

    /// Explorer seçimi sırasız gelir; ad sırası (1, 2, 10) öngörülebilir olandır.
    static List<string> Sorted(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        list.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)));
        return list;
    }

    public static string Destination(string source, string suffix, string? ext = null) =>
        FormatConverter.UniquePath(FormatConverter.OutputDirectory(source),
            Path.GetFileNameWithoutExtension(source) + "-" + suffix,
            ext ?? Path.GetExtension(source).TrimStart('.'));

    /// Windows'un yazabildiği biçimde kalır; yazamadığında (ör. WebP, HEIC) PNG olur.
    public static (FileFormat Format, string Ext) OutputType(string source)
    {
        var f = FormatInfo.FromExtension(Path.GetExtension(source));
        return f is FileFormat.Png or FileFormat.Jpeg or FileFormat.Bmp or FileFormat.Gif or FileFormat.Tiff
            ? (f.Value, Path.GetExtension(source).TrimStart('.'))
            : (FileFormat.Png, "png");
    }

    static string EditImage(string source, string suffix, bool rotate = false, double scale = 1, bool grayscale = false, bool keepMetadata = true)
    {
        var image = FormatConverter.LoadUpright(source, 0, out var frame);
        if (scale != 1)
        {
            image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        }
        if (rotate) image = new TransformedBitmap(image, new RotateTransform(90));
        if (grayscale) image = Desaturate(image);
        var (format, ext) = OutputType(source);
        var dest = Destination(source, suffix, ext);
        // Meta veri yalnızca JPEG→JPEG'de taşınır; görsel zaten dik çizildiği için yön etiketi sıfırlanır.
        BitmapMetadata? metadata = null;
        if (keepMetadata && format == FileFormat.Jpeg && frame.Metadata is BitmapMetadata m)
        {
            try
            {
                metadata = m.Clone();
                if (metadata.ContainsQuery("/app1/ifd/{ushort=274}")) metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
            }
            catch { metadata = null; }
        }
        try { FormatConverter.Save(image, format, dest, metadata); }
        catch when (metadata != null) { FormatConverter.Save(image, format, dest); }
        return dest;
    }

    /// Şeffaflığı koruyarak gri tonlama.
    static BitmapSource Desaturate(BitmapSource src)
    {
        var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            byte y = (byte)Math.Round(px[i] * 0.0722 + px[i + 1] * 0.7152 + px[i + 2] * 0.2126);
            px[i] = px[i + 1] = px[i + 2] = y;
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        result.Freeze();
        return result;
    }

    /// Kırpma penceresinin sonucu: piksel cinsinden dikdörtgen.
    public static string Crop(string source, Int32Rect rect)
    {
        var image = FormatConverter.LoadUpright(source);
        var cropped = new CroppedBitmap(image, rect);
        var (format, ext) = OutputType(source);
        var dest = Destination(source, "kırpılmış", ext);
        FormatConverter.Save(cropped, format, dest);
        return dest;
    }

    // MARK: - PDF

    static string MergePdf(List<string> sources)
    {
        using var merged = new SharpPdf.PdfDocument();
        foreach (var s in sources)
        {
            using var doc = FormatConverter.OpenPdf(s);
            foreach (var page in doc.Pages) merged.AddPage(page);
        }
        if (merged.PageCount == 0) throw new ConversionException("PDF'lerde sayfa yok");
        var dest = Destination(sources[0], "birleşik", "pdf");
        merged.Save(dest);
        return dest;
    }

    static IEnumerable<string> SplitPdf(string source)
    {
        using var doc = FormatConverter.OpenPdf(source);
        if (doc.PageCount < 2) throw new ConversionException("PDF zaten tek sayfa");
        var outputs = new List<string>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            using var single = new SharpPdf.PdfDocument();
            single.AddPage(doc.Pages[i]);
            var dest = Destination(source, (i + 1).ToString(), "pdf");
            single.Save(dest);
            outputs.Add(dest);
        }
        return outputs;
    }

    /// İçerik akışları en yüksek düzeyde yeniden sıkıştırılır ve kullanılmayan nesneler atılır;
    /// büyük ölçüde fotoğraftan oluşan PDF'lerde kazanç sınırlıdır.
    static string CompressPdf(string source)
    {
        using var doc = FormatConverter.OpenPdf(source);
        using var output = new SharpPdf.PdfDocument();
        output.Options.CompressContentStreams = true;
        output.Options.NoCompression = false;
        output.Options.FlateEncodeMode = PdfSharp.Pdf.PdfFlateEncodeMode.BestCompression;
        output.Options.UseFlateDecoderForJpegImages = PdfSharp.Pdf.PdfUseFlateDecoderForJpegImages.Automatic;
        foreach (var page in doc.Pages) output.AddPage(page);
        var dest = Destination(source, "küçük", "pdf");
        output.Save(dest);
        if (new FileInfo(dest).Length >= new FileInfo(source).Length)
        {
            File.Delete(dest);
            throw new ConversionException("PDF zaten olabildiğince küçük");
        }
        return dest;
    }

    // MARK: - Arşiv

    /// Klasörler içerikleriyle; hepsi aynı klasördeyse arşivde göreli adlar kullanılır.
    static string Zip(IReadOnlyList<string> sources)
    {
        var first = sources[0];
        var name = sources.Count == 1 ? Path.GetFileNameWithoutExtension(first.TrimEnd('\\')) : "Arşiv";
        var dest = FormatConverter.UniquePath(FormatConverter.OutputDirectory(first), name, "zip");
        try
        {
            using var zip = ZipFile.Open(dest, ZipArchiveMode.Create);
            foreach (var s in sources)
            {
                if (Directory.Exists(s))
                {
                    var root = Path.GetDirectoryName(s.TrimEnd('\\')) ?? s;
                    foreach (var f in Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories))
                        zip.CreateEntryFromFile(f, Path.GetRelativePath(root, f).Replace('\\', '/'));
                }
                else zip.CreateEntryFromFile(s, Path.GetFileName(s));
            }
        }
        catch (Exception ex) when (ex is not ConversionException)
        {
            try { File.Delete(dest); } catch { }
            throw new ConversionException("Arşiv oluşturulamadı");
        }
        return dest;
    }
}

/// Kırpma penceresi: görselin üzerine çerçeve çizilir, Enter ya da "Kırp" kaydeder.
sealed class CropWindow : Window
{
    readonly Canvas canvas = new();
    readonly Rectangle selection = new() { Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)) };
    readonly System.Windows.Shapes.Path shade = new() { Fill = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), IsHitTestVisible = false };
    readonly TextBlock sizeLabel = UI.Text("", 12, UI.Dim);
    readonly BitmapSource image;
    readonly double scale;
    Point? start;
    Rect rect;
    public Int32Rect? Result { get; private set; }

    public CropWindow(string path)
    {
        image = FormatConverter.LoadUpright(path);
        var area = SystemParameters.WorkArea;
        scale = Math.Min(1, Math.Min(area.Width * 0.8 / image.PixelWidth, (area.Height * 0.8 - 60) / image.PixelHeight));
        double w = image.PixelWidth * scale, h = image.PixelHeight * scale;

        Title = "Kırp — " + System.IO.Path.GetFileName(path);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Background = UI.Brush(0xFF1C1C1E);
        Topmost = true;
        FontFamily = UI.Font;

        canvas.Width = w;
        canvas.Height = h;
        canvas.Background = new ImageBrush(image) { Stretch = Stretch.Fill };
        canvas.Cursor = Cursors.Cross;
        canvas.Children.Add(shade);
        canvas.Children.Add(selection);
        rect = new Rect(0, 0, w, h);
        Update();

        canvas.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(canvas); canvas.CaptureMouse(); };
        canvas.MouseMove += (_, e) =>
        {
            if (start is not Point s) return;
            var p = e.GetPosition(canvas);
            p = new Point(Math.Clamp(p.X, 0, w), Math.Clamp(p.Y, 0, h));
            rect = new Rect(s, p);
            Update();
        };
        canvas.MouseLeftButtonUp += (_, _) => { start = null; canvas.ReleaseMouseCapture(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(UI.Pill("Vazgeç", Close));
        buttons.Children.Add(new Border { Width = 8 });
        var ok = UI.Clickable(UI.Text("Kırp", 13, UI.Black, FontWeights.SemiBold), Confirm, UI.Fg, 10, new Thickness(16, 5, 16, 5));
        ok.Tag = UI.Fg;
        buttons.Children.Add(ok);

        var bottom = UI.Columns(UI.Star(), UI.Auto);
        bottom.Margin = new Thickness(0, 12, 0, 0);
        bottom.Children.Add(sizeLabel.At(0, 0));
        bottom.Children.Add(buttons.At(0, 1));

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(canvas);
        root.Children.Add(bottom);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter) Confirm();
        };
    }

    void Update()
    {
        Canvas.SetLeft(selection, rect.X);
        Canvas.SetTop(selection, rect.Y);
        selection.Width = rect.Width;
        selection.Height = rect.Height;
        shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, canvas.Width, canvas.Height)), new RectangleGeometry(rect));
        sizeLabel.Text = $"{(int)(rect.Width / scale)} × {(int)(rect.Height / scale)} px  ·  sürükleyerek çerçeve çiz, Enter ile kırp";
    }

    void Confirm()
    {
        int x = (int)(rect.X / scale), y = (int)(rect.Y / scale);
        int w = Math.Min(image.PixelWidth - x, (int)(rect.Width / scale)), h = Math.Min(image.PixelHeight - y, (int)(rect.Height / scale));
        if (w < 2 || h < 2) return;
        Result = new Int32Rect(x, y, w, h);
        Close();
    }
}
