using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Notchland;

/// Kendini güncelleme: GitHub'daki "windows-v…" sürümlerine bakar, daha yenisi varsa exe'yi indirip yerine koyar
/// ve yeniden başlar. Giden tek istek sürüm listesidir; kişisel veri gönderilmez.
/// Çalışan exe silinemez ama yeniden adlandırılabilir: eskisi ".old" olur, bir sonraki açılışta silinir.
static class Updater
{
    const string Releases = "https://api.github.com/repos/semihdagdelens/notchland/releases?per_page=20";
    const string TagPrefix = "windows-v";

    static readonly HttpClient Http = CreateClient();
    static DispatcherTimer? timer;
    static bool busy;

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        // GitHub API User-Agent'sız isteği reddeder.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Notchland-Windows");
        return c;
    }

    public static Version Current => Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);

    public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

    /// Açılışta: önceki güncellemeden kalan eski exe'yi sil, sonra arada bir denetle.
    public static void Start(IslandWindow island)
    {
        CleanupOld();
        timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        timer.Tick += async (_, _) => { if (Settings.Current.AutoUpdate) await CheckAsync(island, userInitiated: false); };
        timer.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        first.Tick += async (_, _) =>
        {
            first.Stop();
            if (Settings.Current.AutoUpdate) await CheckAsync(island, userInitiated: false);
        };
        first.Start();
    }

    static void CleanupOld()
    {
        if (Environment.ProcessPath is not string exe) return;
        try { if (File.Exists(exe + ".old")) File.Delete(exe + ".old"); } catch { }
    }

    /// En yeni Windows sürümü (taslak ve ön sürümler hariç).
    static async Task<(Version Version, string Url, string Notes)?> LatestAsync()
    {
        var json = await Http.GetStringAsync(Releases);
        using var doc = JsonDocument.Parse(json);
        (Version, string, string)? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith(TagPrefix) || !Version.TryParse(tag[TagPrefix.Length..], out var v)) continue;
            var asset = r.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => a.GetProperty("name").GetString()?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true);
            if (asset.ValueKind != JsonValueKind.Object) continue;
            if (best == null || v > best.Value.Item1)
                best = (v, asset.GetProperty("browser_download_url").GetString() ?? "", r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "");
        }
        return best;
    }

    /// Yeni sürüm varsa indirip kurar. Panel açıkken kullanıcının elinden alınmasın diye otomatik kurulum ertelenir.
    public static async Task CheckAsync(IslandWindow island, bool userInitiated)
    {
        if (busy) return;
        busy = true;
        try
        {
            var latest = await LatestAsync();
            if (latest is not { } l || l.Version <= Current)
            {
                if (userInitiated) island.Notify("Notchland güncel", $"Sürüm {CurrentText}");
                return;
            }
            if (!userInitiated && island.IsExpanded)
            {
                /// Panel kapanınca bir sonraki denemede kurulsun.
                var later = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
                later.Tick += async (_, _) => { later.Stop(); await CheckAsync(island, false); };
                later.Start();
                return;
            }
            var text = $"{l.Version.Major}.{l.Version.Minor}.{l.Version.Build}";
            island.Notify("Notchland güncelleniyor", $"Sürüm {text} indiriliyor…", seconds: 120);
            await InstallAsync(l.Url, text);
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            if (userInitiated) island.Notify("Güncelleme denetlenemedi", ex is UpdateException ? ex.Message : "İnternet bağlantısını kontrol et", error: true);
            else if (ex is UpdateException) island.Notify("Güncellenemedi", ex.Message, error: true, seconds: 8);
        }
        finally { busy = false; }
    }

    static async Task InstallAsync(string url, string version)
    {
        var exe = Environment.ProcessPath ?? throw new UpdateException("Uygulamanın yeri bulunamadı");
        var fresh = exe + ".new";
        var old = exe + ".old";
        try
        {
            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = File.Create(fresh);
                await input.CopyToAsync(output);
            }
        }
        catch (UnauthorizedAccessException)
        {
            throw new UpdateException("Notchland'in klasörüne yazılamıyor; exe'yi Masaüstü gibi bir klasöre taşı");
        }
        catch (IOException ex)
        {
            Program.Log(ex);
            throw new UpdateException("Güncelleme dosyası yazılamadı; disk dolu ya da dosya kilitli olabilir");
        }

        // Yarım ya da bozuk indirme exe'nin yerine geçmesin.
        var info = new FileInfo(fresh);
        bool valid = info.Length > 5_000_000;
        if (valid)
        {
            using var fs = File.OpenRead(fresh);
            valid = fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
        }
        if (!valid)
        {
            try { File.Delete(fresh); } catch { }
            throw new UpdateException("İndirilen dosya bozuk, sonra yeniden denenecek");
        }

        // Yeni indirilen imzasız exe'yi antivirüs (Defender) birkaç saniye tarayıp kilitleyebilir; bu yüzden birkaç kez denenir.
        // Klasör yazılamıyorsa (UnauthorizedAccess) beklemenin anlamı yok.
        Exception? last = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                File.Move(fresh, exe);
                last = null;
                break;
            }
            catch (UnauthorizedAccessException ex)
            {
                last = ex;
                break;
            }
            catch (IOException ex)
            {
                last = ex;
                // Yarıda kaldıysa eski exe yerine dönsün.
                try { if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe); } catch { }
                await Task.Delay(1500);
            }
        }
        if (last != null)
        {
            try { if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe); } catch { }
            try { File.Delete(fresh); } catch { }
            Program.Log(last);
            throw new UpdateException(last is UnauthorizedAccessException
                ? "Notchland'in klasörüne yazılamıyor; exe'yi Masaüstü gibi bir klasöre taşı"
                : "Dosya başka bir program tarafından kullanılıyor (antivirüs tarıyor olabilir); biraz sonra yeniden dene");
        }

        Process.Start(new ProcessStartInfo(exe, $"--updated {version}") { UseShellExecute = false });
        Application.Current.Shutdown();
    }
}

sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}
