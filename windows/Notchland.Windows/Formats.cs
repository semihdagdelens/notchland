using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Notchland;

/// Kullanıcının kurduğu araçlar (winget install Gyan.FFmpeg / yt-dlp.yt-dlp). Exe'ye gömülmez: ffmpeg
/// derlemeleri GPL, Notchland MIT. Uygulama, kurulumdan önce başladıysa yeni PATH'i görmediği için
/// kayıt defterindeki PATH ve yaygın kurulum klasörlerine de bakılır; kurulunca yeniden başlatmak gerekmez.
static class ExternalTool
{
    static readonly Dictionary<string, (string? Path, DateTime At)> Cache = new();

    public static string? FFmpeg => Find("ffmpeg");
    public static string? YtDlp => Find("yt-dlp");

    public static string? Find(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var c) && DateTime.Now - c.At < TimeSpan.FromSeconds(30)) return c.Path;
            var found = Search(name + ".exe");
            Cache[name] = (found, DateTime.Now);
            return found;
        }
    }

    static string? Search(string exe)
    {
        var dirs = new List<string>();
        void AddPath(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            dirs.AddRange(Environment.ExpandEnvironmentVariables(value).Split(';', StringSplitOptions.RemoveEmptyEntries));
        }
        AddPath(Environment.GetEnvironmentVariable("PATH"));
        try { AddPath(Registry.CurrentUser.OpenSubKey("Environment")?.GetValue("Path") as string); } catch { }
        try { AddPath(Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment")?.GetValue("Path") as string); } catch { }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        dirs.Add(Path.Combine(local, @"Microsoft\WinGet\Links"));
        dirs.Add(Path.Combine(home, @"scoop\shims"));
        dirs.Add(@"C:\ProgramData\chocolatey\bin");
        dirs.Add(@"C:\ffmpeg\bin");
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"ffmpeg\bin"));

        foreach (var d in dirs)
        {
            try
            {
                var p = Path.Combine(d.Trim().Trim('"'), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        /// winget paketleri sürüm adlı alt klasörlere açılır (…\Packages\Gyan.FFmpeg_…\ffmpeg-7.1-full_build\bin).
        try
        {
            var packages = Path.Combine(local, @"Microsoft\WinGet\Packages");
            if (Directory.Exists(packages))
                return Directory.EnumerateFiles(packages, exe, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
                    .FirstOrDefault();
        }
        catch { }
        return null;
    }
}

/// Format çarkındaki hedefler. Dönüştürme Windows'un kendi araçlarıyla yapılır (WPF görüntüleme, Media Foundation,
/// Windows.Data.Pdf, Windows OCR); Windows'un yazamadığı biçimler (`NeedsFFmpeg`) ffmpeg kuruluysa çarkta görünür.
enum FileFormat
{
    Png, Jpeg, Webp, Pdf, Ocr, Avif, Tiff, Gif, Icns, Ico, Bmp,
    Mp4, Mov, M4v, Mkv, Webm, Wmv,
    Mp3, M4a, Wav, Flac, Aiff, Wma,
    Txt, Rtf, Docx, Odt, Html,
    Csv, Tsv, Json,
}

static class FormatInfo
{
    public static string Title(this FileFormat f) => f == FileFormat.Ocr ? "OCR" : f.ToString().ToUpperInvariant();

    public static string Extension(this FileFormat f) => f switch
    {
        FileFormat.Jpeg => "jpg",
        FileFormat.Ocr => "txt",
        _ => f.ToString().ToLowerInvariant(),
    };

    /// Segoe MDL2 simgesi.
    public static string Glyph(this FileFormat f) => f switch
    {
        FileFormat.Png or FileFormat.Jpeg or FileFormat.Webp or FileFormat.Avif or FileFormat.Tiff or FileFormat.Bmp => "\uE91B",
        FileFormat.Gif => "\uE8B2",
        FileFormat.Icns or FileFormat.Ico => "\uE7C5",
        FileFormat.Pdf => "\uE8A5",
        FileFormat.Ocr => "\uE8D2",
        FileFormat.Mp4 or FileFormat.Mov or FileFormat.M4v or FileFormat.Mkv or FileFormat.Webm or FileFormat.Wmv => "\uE714",
        FileFormat.Mp3 or FileFormat.M4a or FileFormat.Wav or FileFormat.Flac or FileFormat.Aiff or FileFormat.Wma => "\uE8D6",
        FileFormat.Html => "\uE943",
        FileFormat.Csv or FileFormat.Tsv => "\uE80A",
        FileFormat.Json => "\uE943",
        _ => "\uE8A5",
    };

    /// Çarkın göbeğinde, seçili dilimin altında görünen kısa açıklama.
    public static string Hint(this FileFormat f) => f switch
    {
        FileFormat.Png => "Kayıpsız, şeffaflık korunur",
        FileFormat.Jpeg => "Küçük boyut, fotoğraflara uygun",
        FileFormat.Webp => "Web için küçük boyut",
        FileFormat.Avif => "WebP'den de küçük, yeni tarayıcılar",
        FileFormat.Tiff => "Kayıpsız, baskıya uygun",
        FileFormat.Gif => "Hareketli görsel, az renk",
        FileFormat.Bmp => "Sıkıştırmasız",
        FileFormat.Pdf => "Her yerde aynı görünür",
        FileFormat.Icns => "macOS uygulama simgesi",
        FileFormat.Ico => "Windows ve site simgesi",
        FileFormat.Ocr => "Yazıyı çıkarır, panoya kopyalar",
        FileFormat.Mp4 => "En uyumlu video",
        FileFormat.Mov => "Apple'ın video kabı",
        FileFormat.M4v => "iTunes uyumlu video",
        FileFormat.Mkv => "Yeniden kodlamadan, kayıpsız",
        FileFormat.Webm => "Web videosu, yavaş kodlanır",
        FileFormat.Wmv => "Windows Media videosu",
        FileFormat.Mp3 => "Her yerde çalar",
        FileFormat.M4a => "AAC ses, küçük boyut",
        FileFormat.Wav => "Sıkıştırmasız ses",
        FileFormat.Flac => "Kayıpsız sıkıştırma",
        FileFormat.Aiff => "Sıkıştırmasız, Apple",
        FileFormat.Wma => "Windows Media sesi",
        FileFormat.Txt => "Biçimsiz düz metin",
        FileFormat.Rtf => "Biçimli metin, WordPad",
        FileFormat.Docx => "Word belgesi",
        FileFormat.Odt => "OpenDocument metni",
        FileFormat.Html => "Web sayfası",
        FileFormat.Csv => "Virgülle ayrılmış tablo",
        FileFormat.Tsv => "Sekmeyle ayrılmış tablo",
        FileFormat.Json => "Satırlar nesne listesi olur",
        _ => "",
    };

    /// Windows'un kendi yazamadığı biçimler.
    public static bool NeedsFFmpeg(this FileFormat f) =>
        f is FileFormat.Webp or FileFormat.Avif or FileFormat.Mov or FileFormat.Mkv or FileFormat.Webm or FileFormat.Aiff;

    public static bool IsLossy(this FileFormat f) => f is FileFormat.Jpeg or FileFormat.Webp or FileFormat.Avif;

    public static FileFormat? FromExtension(string ext) => ext.TrimStart('.').ToLowerInvariant() switch
    {
        "png" => FileFormat.Png,
        "jpg" or "jpeg" or "jpe" or "jfif" => FileFormat.Jpeg,
        "webp" => FileFormat.Webp,
        "pdf" => FileFormat.Pdf,
        "avif" => FileFormat.Avif,
        "tif" or "tiff" => FileFormat.Tiff,
        "gif" => FileFormat.Gif,
        "icns" => FileFormat.Icns,
        "ico" => FileFormat.Ico,
        "bmp" or "dib" => FileFormat.Bmp,
        "mp4" => FileFormat.Mp4,
        "mov" => FileFormat.Mov,
        "m4v" => FileFormat.M4v,
        "mkv" => FileFormat.Mkv,
        "webm" => FileFormat.Webm,
        "wmv" => FileFormat.Wmv,
        "mp3" => FileFormat.Mp3,
        "m4a" => FileFormat.M4a,
        "wav" => FileFormat.Wav,
        "flac" => FileFormat.Flac,
        "aif" or "aiff" => FileFormat.Aiff,
        "wma" => FileFormat.Wma,
        "txt" => FileFormat.Txt,
        "rtf" => FileFormat.Rtf,
        "docx" => FileFormat.Docx,
        "odt" => FileFormat.Odt,
        "htm" or "html" => FileFormat.Html,
        "csv" => FileFormat.Csv,
        "tsv" => FileFormat.Tsv,
        "json" => FileFormat.Json,
        _ => null,
    };
}

/// Aynı araçla dönüştürülebilen dosya aileleri; çarkta hangi dilimlerin çıkacağını belirler.
enum FormatFamily { Image, Video, Audio, Document, Pdf, Data, Download }

static class Families
{
    static readonly HashSet<string> Image = Set("png jpg jpeg jpe jfif gif bmp dib tif tiff ico webp heic heif avif jxr wdp");
    static readonly HashSet<string> Video = Set("mp4 m4v mov wmv avi mkv webm 3gp 3g2 mpg mpeg ts m2ts mts flv ogv vob");
    static readonly HashSet<string> Audio = Set("mp3 m4a wav flac aac wma aif aiff ogg oga opus caf amr ac3 mka");
    static readonly HashSet<string> Document = Set("txt rtf htm html docx odt md log");
    static readonly HashSet<string> Data = Set("csv tsv json");

    static HashSet<string> Set(string s) => new(s.Split(' '), StringComparer.OrdinalIgnoreCase);

    static readonly HashSet<string> VideoHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "youtu.be", "vimeo.com", "tiktok.com", "instagram.com", "x.com", "twitter.com", "twitch.tv", "dailymotion.com",
    };

    /// Her bağlantı değil, yalnızca bilinen video siteleri: sıradan bir link kopyalanınca çark indirmeye dönmesin.
    public static bool IsVideoLink(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return false;
        var host = uri.Host.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m.", "music." })
            if (host.StartsWith(prefix)) host = host[prefix.Length..];
        return VideoHosts.Contains(host);
    }

    public static FormatFamily? Of(string source)
    {
        if (IsVideoLink(source)) return ExternalTool.YtDlp != null ? FormatFamily.Download : null;
        if (!File.Exists(source)) return null;
        var ext = Path.GetExtension(source).TrimStart('.');
        if (ext.Equals("pdf", StringComparison.OrdinalIgnoreCase)) return FormatFamily.Pdf;
        if (Image.Contains(ext)) return FormatFamily.Image;
        if (Video.Contains(ext)) return FormatFamily.Video;
        if (Audio.Contains(ext)) return FormatFamily.Audio;
        // Düz metin sayılmadan önce: yoksa belge ailesine düşer.
        if (Data.Contains(ext)) return FormatFamily.Data;
        if (Document.Contains(ext)) return FormatFamily.Document;
        return null;
    }

    static FileFormat[] AllTargets(FormatFamily f) => f switch
    {
        FormatFamily.Image => new[] { FileFormat.Png, FileFormat.Jpeg, FileFormat.Webp, FileFormat.Pdf, FileFormat.Ocr, FileFormat.Avif, FileFormat.Tiff, FileFormat.Gif, FileFormat.Icns, FileFormat.Ico, FileFormat.Bmp },
        FormatFamily.Video => new[] { FileFormat.Mp4, FileFormat.Mov, FileFormat.Webm, FileFormat.Mkv, FileFormat.Gif, FileFormat.Mp3, FileFormat.M4a, FileFormat.Wmv, FileFormat.M4v },
        FormatFamily.Audio => new[] { FileFormat.Mp3, FileFormat.M4a, FileFormat.Wav, FileFormat.Flac, FileFormat.Aiff, FileFormat.Wma },
        FormatFamily.Document => new[] { FileFormat.Pdf, FileFormat.Docx, FileFormat.Txt, FileFormat.Rtf, FileFormat.Html, FileFormat.Odt },
        FormatFamily.Pdf => new[] { FileFormat.Png, FileFormat.Jpeg, FileFormat.Txt, FileFormat.Ocr },
        FormatFamily.Data => new[] { FileFormat.Csv, FileFormat.Json, FileFormat.Tsv },
        FormatFamily.Download => new[] { FileFormat.Mp4, FileFormat.Mp3 },
        _ => Array.Empty<FileFormat>(),
    };

    /// Dosyaların hepsi zaten aynı biçimdeyse o biçim dilim olarak sunulmaz; ffmpeg yoksa onun biçimleri de.
    public static List<FileFormat> Targets(FormatFamily family, IReadOnlyList<string> sources)
    {
        var current = sources.Select(s => FormatInfo.FromExtension(Path.GetExtension(s))).Distinct().ToList();
        bool ffmpeg = ExternalTool.FFmpeg != null;
        return AllTargets(family).Where(t =>
        {
            if (current.Count == 1 && current[0] == t) return false;
            if (t.NeedsFFmpeg() && !ffmpeg) return false;
            // Videodan GIF de ffmpeg ister (görselden GIF'i Windows yazar).
            if (t == FileFormat.Gif && family == FormatFamily.Video && !ffmpeg) return false;
            // Bağlantıdan MP3 çıkarmak ffmpeg ister; MP4 onsuz da iner (birleşik tek dosya, genelde daha düşük çözünürlük).
            if (t == FileFormat.Mp3 && family == FormatFamily.Download && !ffmpeg) return false;
            return true;
        }).ToList();
    }
}

sealed class ConversionException : Exception
{
    public ConversionException(string message) : base(message) { }
}
