using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace Notchland;

/// Pil: masaüstü bilgisayarlarda pil yoksa gösterilmez.
sealed class BatteryService
{
    public bool HasBattery { get; private set; }
    public int Percent { get; private set; }
    public bool Charging { get; private set; }
    public event Action? Changed;

    public BatteryService()
    {
        Read();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        timer.Tick += (_, _) => Read();
        timer.Start();
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(Read);
    }

    void Read()
    {
        var s = WF.SystemInformation.PowerStatus;
        bool has = !s.BatteryChargeStatus.HasFlag(WF.BatteryChargeStatus.NoSystemBattery)
                   && s.BatteryChargeStatus != WF.BatteryChargeStatus.Unknown;
        int pct = (int)Math.Round(s.BatteryLifePercent * 100);
        bool charging = s.PowerLineStatus == WF.PowerLineStatus.Online;
        if (has == HasBattery && pct == Percent && charging == Charging) return;
        HasBattery = has; Percent = pct; Charging = charging;
        Changed?.Invoke();
    }
}

/// Hava durumu: Open-Meteo, anahtarsız. Konum izni istemek yerine şehir adı (Takvim sekmesinden değişir).
sealed class WeatherService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public record Day(DateTime Date, int Code, double Max, double Min);

    public string City { get; private set; } = "";
    public double? Temperature { get; private set; }
    public int Code { get; private set; }
    public bool IsDay { get; private set; } = true;
    public List<Day> Days { get; private set; } = new();
    public string? Error { get; private set; }
    public event Action? Changed;

    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer retry = new() { Interval = TimeSpan.FromMinutes(1) };

    public WeatherService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Notchland/1.0");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        timer.Tick += async (_, _) => await RefreshAsync();
        timer.Start();
        retry.Tick += async (_, _) => { retry.Stop(); await RefreshAsync(); };
        /// Pencere kurulurken henüz arayüz eşitleme bağlamı yok; await sonrası arka iş parçacığına düşüp
        /// arayüzü güncelleyemiyordu ("Yükleniyor…"da kalıyordu). İlk isteği döngü başlayınca at.
        ui.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = RefreshAsync()));
    }

    /// Değişikliği her zaman arayüz iş parçacığında bildir.
    void Notify() => ui.InvokeAsync(() => Changed?.Invoke());

    public async Task SetCityAsync(string city)
    {
        Settings.Current.City = city.Trim();
        Settings.Current.Save();
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var city = Settings.Current.City;
        try
        {
            var geo = await GetJson($"https://geocoding-api.open-meteo.com/v1/search?count=1&language=tr&name={Uri.EscapeDataString(city)}");
            if (!geo.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                Error = $"“{city}” bulunamadı";
                Notify();
                return;
            }
            var place = results[0];
            double lat = place.GetProperty("latitude").GetDouble(), lon = place.GetProperty("longitude").GetDouble();
            City = place.GetProperty("name").GetString() ?? city;

            var inv = CultureInfo.InvariantCulture;
            var f = await GetJson("https://api.open-meteo.com/v1/forecast?" +
                $"latitude={lat.ToString(inv)}&longitude={lon.ToString(inv)}" +
                "&current=temperature_2m,weather_code,is_day" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=6");
            var cur = f.GetProperty("current");
            Temperature = cur.GetProperty("temperature_2m").GetDouble();
            Code = cur.GetProperty("weather_code").GetInt32();
            IsDay = cur.GetProperty("is_day").GetInt32() == 1;
            var d = f.GetProperty("daily");
            var times = d.GetProperty("time");
            var days = new List<Day>();
            for (int i = 0; i < times.GetArrayLength(); i++)
            {
                days.Add(new Day(
                    DateTime.Parse(times[i].GetString()!, inv),
                    d.GetProperty("weather_code")[i].GetInt32(),
                    d.GetProperty("temperature_2m_max")[i].GetDouble(),
                    d.GetProperty("temperature_2m_min")[i].GetDouble()));
            }
            Days = days;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = "Hava durumu alınamadı, tekrar deneniyor";
            Program.Log(ex);
            /// Açılışta internet henüz yoksa yarım saat beklemesin.
            retry.Stop();
            retry.Start();
        }
        Notify();
    }

    static async Task<JsonElement> GetJson(string url)
    {
        var text = await Http.GetStringAsync(url);
        return JsonDocument.Parse(text).RootElement;
    }

    /// WMO hava kodu → (sembol, Türkçe açıklama).
    public static (string Symbol, string Text) Describe(int code, bool day = true) => code switch
    {
        0 => (day ? "☀" : "☾", "Açık"),
        1 or 2 => (day ? "⛅" : "☁", code == 1 ? "Az bulutlu" : "Parçalı bulutlu"),
        3 => ("☁", "Kapalı"),
        45 or 48 => ("≋", "Sisli"),
        51 or 53 or 55 or 56 or 57 => ("☂", "Çisenti"),
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => ("☂", code >= 80 ? "Sağanak" : "Yağmurlu"),
        71 or 73 or 75 or 77 or 85 or 86 => ("❄", "Karlı"),
        95 or 96 or 99 => ("⚡", "Fırtına"),
        _ => ("☁", "—"),
    };
}

/// CPU, bellek, disk ve ağ; son bir buçuk dakikanın grafiği için geçmiş tutar.
sealed class SystemStats
{
    public const int HistoryLength = 60;
    public readonly List<double> Cpu = new(), Memory = new(), Down = new(), Up = new();
    public double MemoryUsedGB, MemoryTotalGB, DiskUsedGB, DiskTotalGB;
    public event Action? Updated;

    long lastIdle, lastKernel, lastUser, lastRx, lastTx;
    DateTime lastNet;

    public SystemStats()
    {
        Sample();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => Sample();
        timer.Start();
    }

    void Push(List<double> list, double v)
    {
        list.Add(v);
        if (list.Count > HistoryLength) list.RemoveAt(0);
    }

    void Sample()
    {
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long di = idle - lastIdle, dt = (kernel - lastKernel) + (user - lastUser);
            if (lastKernel != 0 && dt > 0) Push(Cpu, Math.Clamp(1 - (double)di / dt, 0, 1));
            lastIdle = idle; lastKernel = kernel; lastUser = user;
        }

        var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref mem))
        {
            MemoryTotalGB = mem.ullTotalPhys / 1073741824.0;
            MemoryUsedGB = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
            Push(Memory, mem.dwMemoryLoad / 100.0);
        }

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            DiskTotalGB = drive.TotalSize / 1073741824.0;
            DiskUsedGB = (drive.TotalSize - drive.AvailableFreeSpace) / 1073741824.0;
        }
        catch { }

        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var st = ni.GetIPStatistics();
                rx += st.BytesReceived; tx += st.BytesSent;
            }
            var now = DateTime.UtcNow;
            if (lastNet != default)
            {
                double secs = (now - lastNet).TotalSeconds;
                Push(Down, Math.Max(0, (rx - lastRx) / secs));
                Push(Up, Math.Max(0, (tx - lastTx) / secs));
            }
            lastRx = rx; lastTx = tx; lastNet = now;
        }
        catch { }

        Updated?.Invoke();
    }

    public static string Rate(double bytesPerSecond) => bytesPerSecond switch
    {
        < 1024 => $"{bytesPerSecond:0} B/sn",
        < 1048576 => $"{bytesPerSecond / 1024:0} KB/sn",
        _ => $"{bytesPerSecond / 1048576:0.0} MB/sn",
    };
}

/// Çentiğe sürüklenen dosyalar için raf. Dosyalar kopyalanmaz, yolları tutulur.
sealed class ShelfStore
{
    public List<string> Paths { get; } = Store.Load("raf.json", new List<string>());
    public event Action? Changed;

    public void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            if (!Paths.Contains(p, StringComparer.OrdinalIgnoreCase)) Paths.Add(p);
        Save();
    }

    public void Remove(string path) { Paths.Remove(path); Save(); }
    public void Clear() { Paths.Clear(); Save(); }

    /// Taşınan ya da silinen dosyalar raftan düşer.
    public void Prune()
    {
        if (Paths.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p)) > 0) Save();
    }

    void Save()
    {
        Store.Save("raf.json", Paths);
        Changed?.Invoke();
    }
}

/// Hızlı notlar, yalnızca bu bilgisayarda.
sealed class NotesStore
{
    public sealed class Note
    {
        public string Text { get; set; } = "";
        public DateTime Date { get; set; } = DateTime.Now;
    }

    public List<Note> Notes { get; } = Store.Load("notlar.json", new List<Note>());
    public event Action? Changed;

    public void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Notes.Insert(0, new Note { Text = text.Trim() });
        Save();
    }

    public void Remove(Note note) { Notes.Remove(note); Save(); }

    void Save()
    {
        Store.Save("notlar.json", Notes);
        Changed?.Invoke();
    }
}
