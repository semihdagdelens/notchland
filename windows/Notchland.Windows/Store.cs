using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Notchland;

/// %APPDATA%\Notchland altındaki JSON dosyaları.
static class Store
{
    public static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notchland");

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    static Store() => Directory.CreateDirectory(Dir);

    public static T Load<T>(string name, T fallback)
    {
        try
        {
            var path = Path.Combine(Dir, name);
            if (!File.Exists(path)) return fallback;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? fallback;
        }
        catch { return fallback; }
    }

    public static void Save<T>(string name, T value)
    {
        try
        {
            var path = Path.Combine(Dir, name);
            var tmp = path + ".tmp";
            /// Yarım yazılmış dosya kalmasın diye önce geçici dosyaya.
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, true);
        }
        catch (Exception ex) { Program.Log(ex); }
    }
}

public sealed record PanelSize(string Name, double Width, double Height)
{
    public static readonly PanelSize[] All =
    {
        new("Küçük", 600, 200),
        new("Orta", 720, 260),
        new("Büyük", 880, 350),
    };

    public static PanelSize Named(string name) => Array.Find(All, s => s.Name == name) ?? All[1];
}

public sealed class Settings
{
    public string Size { get; set; } = "Orta";
    public string City { get; set; } = "İstanbul";
    public string LastPage { get; set; } = "home";
    public bool Welcomed { get; set; }
    /// Müzik çalarken kapalı adada kapak ve ses dalgası. Kapatılırsa ada ince çizgi olarak kalır,
    /// tarayıcı sekmelerinin üstünü örtmez.
    public bool ShowLiveActivity { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;

    // Format çarkı
    public double ImageQuality { get; set; } = 0.85;
    /// En uzun kenar sınırı; 0 özgün boyut.
    public int ImageMaxSide { get; set; }
    /// Explorer'dan bir dosyayı Alt basılıyken sürükleyince çark açılır.
    public bool AltDragWheel { get; set; } = true;

    /// GitHub'daki yeni Windows sürümünü kendiliğinden indirip kurar.
    public bool AutoUpdate { get; set; } = true;

    // Sekmeler: sıra ve gizlenenler (kimlikleriyle).
    public List<string> TabOrder { get; set; } = new();
    public List<string> HiddenTabs { get; set; } = new();

    // Kısayollar: değiştirilenler [sanal tuş, Win32 MOD_*] ve kapatılanlar.
    public Dictionary<string, int[]> CustomShortcuts { get; set; } = new();
    public List<string> DisabledShortcuts { get; set; } = new();

    public static Settings Current { get; } = Store.Load("ayarlar.json", new Settings());

    public void Save() => Store.Save("ayarlar.json", this);
}

/// Oturum açılınca başlatma: HKCU\…\Run.
static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Notchland") != null;
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (on && Environment.ProcessPath is { } exe) key.SetValue("Notchland", $"\"{exe}\"");
        else key.DeleteValue("Notchland", false);
    }
}

static class ListExtensions
{
    public static void MoveToFront<T>(this List<T> list, T item)
    {
        list.Remove(item);
        list.Insert(0, item);
    }
}
