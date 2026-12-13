using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Notchland;

/// Sekmeleri ve araçları doğrudan açan genel kısayollar. Varsayılanları Ctrl+Alt + Türkçe adının bir harfi
/// (Mac'teki ⌃⌥ ile aynı). Takvim T yerine C: Türkçe klavyede AltGr+T ₺ yazar, kısayol onu yutmasın.
enum AppShortcut { Toggle, Home, Clipboard, Shelf, Downloads, Calendar, Notes, Calculator, Stats, Settings, FormatWheel, Table }

static class Shortcuts
{
    public static readonly AppShortcut[] All = Enum.GetValues<AppShortcut>();

    public static string Title(this AppShortcut s) => s switch
    {
        AppShortcut.Toggle => "Adayı aç / kapat",
        AppShortcut.Home => "Ana sayfa",
        AppShortcut.Clipboard => "Pano",
        AppShortcut.Shelf => "Dosya rafı",
        AppShortcut.Downloads => "İndirilenler",
        AppShortcut.Calendar => "Takvim",
        AppShortcut.Notes => "Notlar",
        AppShortcut.Calculator => "Hesap makinesi",
        AppShortcut.Stats => "Sistem",
        AppShortcut.Settings => "Ayarlar",
        AppShortcut.FormatWheel => "Format çarkı",
        _ => "Kısayol tablosu",
    };

    public static string Glyph(this AppShortcut s) => s switch
    {
        AppShortcut.Toggle => "",
        AppShortcut.Home => UI.G.Home,
        AppShortcut.Clipboard => UI.G.Paste,
        AppShortcut.Shelf => UI.G.Folder,
        AppShortcut.Downloads => UI.G.Download,
        AppShortcut.Calendar => UI.G.Calendar,
        AppShortcut.Notes => UI.G.Note,
        AppShortcut.Calculator => UI.G.Calculator,
        AppShortcut.Stats => UI.G.Stats,
        AppShortcut.Settings => UI.G.Settings,
        AppShortcut.FormatWheel => "",
        _ => "",
    };

    /// Kısayolun açtığı sekme; çark ve tablo sekme değildir.
    public static string? PageId(this AppShortcut s) => s switch
    {
        AppShortcut.Home => "home",
        AppShortcut.Clipboard => "clipboard",
        AppShortcut.Shelf => "shelf",
        AppShortcut.Downloads => "downloads",
        AppShortcut.Calendar => "calendar",
        AppShortcut.Notes => "notes",
        AppShortcut.Calculator => "calculator",
        AppShortcut.Stats => "stats",
        AppShortcut.Settings => "settings",
        AppShortcut.Table => "shortcuts",
        _ => null,
    };

    const int CtrlAlt = (int)(Native.MOD_CONTROL | Native.MOD_ALT);

    static (int Vk, int Mods) Default(AppShortcut s) => (s switch
    {
        AppShortcut.Toggle => 'N',
        AppShortcut.Home => 'A',
        AppShortcut.Clipboard => 'P',
        AppShortcut.Shelf => 'R',
        AppShortcut.Downloads => 'L',
        AppShortcut.Calendar => 'C',
        AppShortcut.Notes => 'O',
        AppShortcut.Calculator => 'H',
        AppShortcut.Stats => 'I',
        AppShortcut.Settings => 'S',
        AppShortcut.FormatWheel => 'F',
        _ => 'K',
    }, CtrlAlt);

    /// Ayarlardan değiştirilmişse o, yoksa varsayılan.
    public static (int Vk, int Mods) Combo(this AppShortcut s) =>
        Settings.Current.CustomShortcuts.TryGetValue(s.ToString(), out var c) && c.Length == 2 ? (c[0], c[1]) : Default(s);

    public static bool IsCustomized(this AppShortcut s) => Settings.Current.CustomShortcuts.ContainsKey(s.ToString());

    public static void SetCombo(this AppShortcut s, (int Vk, int Mods) combo)
    {
        if (combo == Default(s)) Settings.Current.CustomShortcuts.Remove(s.ToString());
        else Settings.Current.CustomShortcuts[s.ToString()] = new[] { combo.Vk, combo.Mods };
        Settings.Current.Save();
    }

    public static bool IsEnabled(this AppShortcut s) => !Settings.Current.DisabledShortcuts.Contains(s.ToString());

    public static void SetEnabled(this AppShortcut s, bool on)
    {
        Settings.Current.DisabledShortcuts.Remove(s.ToString());
        if (!on) Settings.Current.DisabledShortcuts.Add(s.ToString());
        Settings.Current.Save();
    }

    /// Bu birleşimi kullanan başka bir kısayolun adı. Kapalı olanlar da sayılır; açılınca çakışmasınlar.
    public static string? Conflict(this AppShortcut s, (int Vk, int Mods) combo) =>
        All.Where(o => o != s && o.Combo() == combo).Select(o => o.Title()).FirstOrDefault();

    public static string Label(this AppShortcut s) => Label(s.Combo());

    public static string Label((int Vk, int Mods) c)
    {
        var parts = new List<string>();
        if ((c.Mods & (int)Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((c.Mods & (int)Native.MOD_ALT) != 0) parts.Add("Alt");
        if ((c.Mods & 0x4) != 0) parts.Add("Shift");
        if ((c.Mods & 0x8) != 0) parts.Add("Win");
        parts.Add(KeyName(c.Vk));
        return string.Join("+", parts);
    }

    static string KeyName(int vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9') return ((char)vk).ToString();
        var key = KeyInterop.KeyFromVirtualKey(vk);
        return key switch
        {
            Key.Space => "Boşluk",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemMinus => "-",
            Key.OemPlus => "+",
            _ => key.ToString(),
        };
    }
}

/// Kısayolların Windows'a kaydı. Her kısayol kendi kimliğiyle kaydolur; başka bir uygulamanın tuttuğu
/// birleşim kaydolamaz ve Ayarlar'da uyarı olarak görünür.
sealed class HotkeyManager
{
    readonly IntPtr hwnd;
    readonly HashSet<AppShortcut> failed = new();
    bool registered;

    public HotkeyManager(IntPtr hwnd) => this.hwnd = hwnd;

    public bool Failed(AppShortcut s) => failed.Contains(s);

    public void Register()
    {
        Unregister();
        failed.Clear();
        foreach (var s in Shortcuts.All)
        {
            if (!s.IsEnabled()) continue;
            var (vk, mods) = s.Combo();
            if (!Native.RegisterHotKey(hwnd, 100 + (int)s, (uint)mods | Native.MOD_NOREPEAT, (uint)vk)) failed.Add(s);
        }
        registered = true;
    }

    public void Unregister()
    {
        if (!registered) return;
        foreach (var s in Shortcuts.All) Native.UnregisterHotKey(hwnd, 100 + (int)s);
        registered = false;
    }

    public static AppShortcut? FromId(int id) =>
        id >= 100 && id - 100 < Shortcuts.All.Length ? (AppShortcut)(id - 100) : null;
}

/// Bütün kısayolların tablosu (Ctrl+Alt+K ya da sekme çubuğunun sağındaki klavye düğmesi);
/// Mac'teki gibi üç sütun, altta gezinme ipuçları.
sealed class ShortcutsPage : PanelPage
{
    readonly Grid root;
    readonly UniformGrid grid = new() { Columns = 3 };
    readonly UniformGrid panelGrid = new() { Columns = 3 };

    static readonly (string Keys, string What)[] PanelKeys =
    {
        ("← →", "Sekme değiştir"), ("1–9", "Sekmeye git"), ("↓ ↑", "Sayfada gez"),
        ("Enter", "Seçileni çalıştır"), ("Del", "Seçileni sil"), ("Boşluk", "Oynat / duraklat"),
        ("⇧ ←  ⇧ →", "Şarkıyı 10 sn geri / ileri"), ("Tab", "Sonraki sekme"), ("Esc", "Seçimi bırak, kapat"),
    };

    public override string Id => "shortcuts";
    public override string Name => "Kısayollar";
    public override string Glyph => "\uE765";
    public override FrameworkElement View => root;

    public ShortcutsPage(IslandWindow w) : base(w)
    {
        var title = UI.Text("Kısayollar", 15, UI.Fg, FontWeights.Bold);
        title.Margin = new Thickness(2, 0, 0, 6);
        var footer = UI.Text("Aynı kısayol kapatır · Genel kısayollar Ayarlar'dan değiştirilir", 11, UI.Faint);
        footer.Margin = new Thickness(2, 6, 0, 0);
        root = UI.Rows(UI.Auto, UI.Star(), UI.Auto);
        root.Children.Add(title.At(0));
        var body = new StackPanel();
        body.Children.Add(grid);
        var panelTitle = UI.Text("Ada açıkken", 13, UI.Dim, FontWeights.SemiBold);
        panelTitle.Margin = new Thickness(2, 12, 0, 4);
        body.Children.Add(panelTitle);
        body.Children.Add(panelGrid);
        root.Children.Add(UI.VScroll(body).At(1));
        root.Children.Add(footer.At(2));
    }

    /// Kapalı kısayollar ve gizli sekmelerinkiler listelenmez; yalnızca gerçekten çalışanlar görünür.
    protected override void OnShown()
    {
        grid.Children.Clear();
        panelGrid.Children.Clear();
        foreach (var (keys, what) in PanelKeys)
        {
            var g = UI.Columns(UI.Star(), UI.Auto);
            g.Margin = new Thickness(0, 2, 22, 2);
            g.Children.Add(UI.Text(what, 13, UI.Fg, FontWeights.Medium).At(0, 0));
            g.Children.Add(new Border
            {
                Background = UI.Brush(0x24FFFFFF), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 2),
                Child = UI.Text(keys, 12, UI.Fg, FontWeights.Bold), VerticalAlignment = VerticalAlignment.Center,
            }.At(0, 1));
            panelGrid.Children.Add(g);
        }
        foreach (var s in Shortcuts.All.Where(s => s.IsEnabled() && (s.PageId() is not string id || id == "shortcuts" || W.IsPageVisible(id))))
        {
            var g = UI.Columns(UI.Px(26), UI.Star(), UI.Auto);
            g.Margin = new Thickness(0, 2, 22, 2);
            g.Children.Add(UI.Glyph(s.Glyph(), 14, UI.Dim).At(0, 0));
            var t = UI.Text(s == AppShortcut.Table ? "Bu tablo" : s.Title(), 14, UI.Fg, FontWeights.Medium);
            g.Children.Add(t.At(0, 1));
            var badge = new Border
            {
                Background = UI.Brush(0x24FFFFFF),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                Child = UI.Text(s.Label().Replace("+", " "), 12, UI.Fg, FontWeights.Bold),
                VerticalAlignment = VerticalAlignment.Center,
            };
            g.Children.Add(badge.At(0, 2));
            grid.Children.Add(g);
        }
    }
}
