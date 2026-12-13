using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Notchland;

/// Ayarlar sekmesi: bildirim alanı menüsünü bilmeyen de her şeyi buradan değiştirebilsin.
/// Bölümler: Genel, Sekmeler (sıra ve gizleme), Kısayollar, Format çarkı.
sealed class SettingsPage : PanelPage
{
    readonly StackPanel root = new();
    readonly ScrollViewer scroll;
    AppShortcut? recording;
    string? shortcutError;

    static readonly int[] Qualities = { 60, 75, 85, 95 };
    static readonly int[] Sides = { 0, 4096, 2560, 1920, 1280, 800 };

    public override string Id => "settings";
    public override string Name => "Ayarlar";
    public override string Glyph => UI.G.Settings;
    public override FrameworkElement View => scroll;

    public SettingsPage(IslandWindow w) : base(w)
    {
        scroll = UI.VScroll(root);
        Build();
    }

    protected override void OnShown() => Build();

    protected override void OnHidden()
    {
        if (recording != null) { recording = null; W.StopRecording(); }
    }

    void Build()
    {
        var offset = scroll.VerticalOffset;
        root.Children.Clear();
        var s = Settings.Current;

        // MARK: Genel
        Section("Genel");
        var general = Grid2();
        general.Children.Add(Row("Müzik çalarken kapağı göster", Toggle(s.ShowLiveActivity, v => { s.ShowLiveActivity = v; s.Save(); W.RefreshCollapsed(); })));
        general.Children.Add(Row("Tam ekranda gizle", Toggle(s.HideInFullscreen, v => { s.HideInFullscreen = v; s.Save(); })));
        general.Children.Add(Row("Windows açılınca başlat", Toggle(SafeStartup(), v =>
        {
            try { Startup.Set(v); } catch (Exception ex) { Program.Log(ex); }
        })));
        general.Children.Add(Row("Panel boyutu", Segments(PanelSize.All.Select(p => p.Name).ToArray(),
            Array.FindIndex(PanelSize.All, p => p.Name == s.Size), i =>
            {
                s.Size = PanelSize.All[i].Name;
                s.Save();
                W.ApplySize();
            })));
        var (box, input) = UI.Input("Şehir", 12);
        box.Width = 130;
        input.Text = s.City;
        input.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || input.Text.Trim().Length == 0) return;
            e.Handled = true;
            Keyboard.ClearFocus();
            W.Focus();
            await W.Weather.SetCityAsync(input.Text);
        };
        input.GotKeyboardFocus += (_, _) => W.Activate();
        general.Children.Add(Row("Hava durumu şehri (Enter)", box));
        general.Children.Add(Row("Pano, raf, notlar", UI.Pill("Veri klasörü", () => UI.Open(Store.Dir), UI.G.OpenFolder)));
        general.Children.Add(Row("Kendiliğinden güncelle", Toggle(s.AutoUpdate, v => { s.AutoUpdate = v; s.Save(); })));
        general.Children.Add(Row($"Sürüm {Updater.CurrentText}", UI.Pill("Güncellemeleri denetle", () => _ = Updater.CheckAsync(W, userInitiated: true), "\uE895")));
        root.Children.Add(general);

        // MARK: Spotify
        Section("Spotify · çalma sırasını ana sayfada gör ve sıradan şarkı seç");
        var spotify = Grid2();
        var sp = SpotifyService.Shared;
        spotify.Children.Add(Row(sp.IsConnected ? "Bağlı" : sp.IsConnecting ? "Tarayıcıda onay bekleniyor…" : "Spotify hesabını bağla",
            sp.IsConnected
                ? UI.Pill("Bağlantıyı kes", () => { sp.Disconnect(); Build(); }, UI.G.Close)
                : UI.Pill("Bağlan", () => { sp.Connect(); Build(); }, UI.G.Link)));
        if (sp.Message != null) spotify.Children.Add(Row(sp.Message, new TextBlock()));
        root.Children.Add(spotify);

        // MARK: Sekmeler
        Section("Sekmeler · sırayı oklarla değiştir, anahtarla gizle");
        var tabs = Grid2();
        var ordered = W.OrderedPages();
        for (int i = 0; i < ordered.Count; i++)
        {
            var page = ordered[i];
            int index = i;
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            var up = UI.IconButton("", () => MoveTab(index, -1), 10, "Öne (sola)", UI.Dim);
            var down = UI.IconButton("", () => MoveTab(index, 1), 10, "Arkaya (sağa)", UI.Dim);
            up.Opacity = index == 0 ? 0.3 : 1;
            down.Opacity = index == ordered.Count - 1 ? 0.3 : 1;
            controls.Children.Add(up);
            controls.Children.Add(down);
            controls.Children.Add(new Border { Width = 6 });
            if (page.Id == "settings")
                controls.Children.Add(new Border { Width = 36, Child = UI.Glyph("", 11, UI.Faint), ToolTip = "Ayarlar gizlenemez" });
            else
                controls.Children.Add(Toggle(!s.HiddenTabs.Contains(page.Id), v =>
                {
                    s.HiddenTabs.Remove(page.Id);
                    if (!v) s.HiddenTabs.Add(page.Id);
                    s.Save();
                    W.RebuildTabs();
                }));
            tabs.Children.Add(Row($"{index + 1}. {page.Name}", controls, page.Glyph));
        }
        root.Children.Add(tabs);

        // MARK: Kısayollar
        Section("Kısayollar · değiştirmek için tıkla, yeni birleşime bas (Esc vazgeçer)");
        if (shortcutError != null)
        {
            var err = UI.Text(shortcutError, 12, UI.Red);
            err.Margin = new Thickness(2, 0, 0, 8);
            root.Children.Add(err);
        }
        var keys = Grid2();
        foreach (var sc in Shortcuts.All)
        {
            var shortcut = sc;
            bool failed = W.Hotkeys?.Failed(sc) == true && sc.IsEnabled();
            bool isRecording = recording == sc;
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            var label = isRecording ? "Tuşa bas…" : sc.Label();
            var pill = UI.Clickable(UI.Text(label, 11, isRecording ? UI.Black : failed ? UI.Red : sc.IsEnabled() ? UI.Fg : UI.Faint, FontWeights.SemiBold),
                () => StartRecording(shortcut), isRecording ? UI.Fg : UI.Card, 8, new Thickness(8, 3, 8, 3),
                failed ? "Başka bir uygulama bu birleşimi kullanıyor; değiştir" : "Değiştirmek için tıkla");
            if (isRecording) pill.Tag = UI.Fg;
            controls.Children.Add(pill);
            if (sc.IsCustomized())
                controls.Children.Add(UI.IconButton("", () => ResetShortcut(shortcut), 10, "Varsayılana dön", UI.Dim));
            controls.Children.Add(new Border { Width = 6 });
            controls.Children.Add(Toggle(sc.IsEnabled(), v => { shortcut.SetEnabled(v); W.Hotkeys?.Register(); Build(); }));
            keys.Children.Add(Row(sc.Title(), controls, sc.Glyph()));
        }
        root.Children.Add(keys);

        // MARK: Format çarkı
        Section("Format çarkı · Ctrl+Alt+F, Alt ile sürükle ya da adaya bırak");
        var wheel = Grid2();
        wheel.Children.Add(Row("Alt ile sürükleyince çarkı aç", Toggle(s.AltDragWheel, v => { s.AltDragWheel = v; s.Save(); })));
        wheel.Children.Add(Row("Kalite", Segments(Qualities.Select(q => $"%{q}").ToArray(),
            Array.IndexOf(Qualities, (int)Math.Round(s.ImageQuality * 100)), i => { s.ImageQuality = Qualities[i] / 100.0; s.Save(); })));
        root.Children.Add(wheel);
        root.Children.Add(Row("Görselin en uzun kenarı", Segments(Sides.Select(v => v == 0 ? "Özgün" : v.ToString()).ToArray(),
            Math.Max(0, Array.IndexOf(Sides, s.ImageMaxSide)), i => { s.ImageMaxSide = Sides[i]; s.Save(); })));
        var tools = Grid2();
        tools.Children.Add(ToolRow("ffmpeg", "WebP, AVIF, WebM, MKV, MOV, videodan GIF", ExternalTool.FFmpeg, "winget install Gyan.FFmpeg"));
        tools.Children.Add(ToolRow("yt-dlp", "Video bağlantısı indirme", ExternalTool.YtDlp, "winget install yt-dlp.yt-dlp"));
        root.Children.Add(tools);

        scroll.UpdateLayout();
        scroll.ScrollToVerticalOffset(offset);
    }

    // MARK: - Eylemler

    void MoveTab(int index, int delta)
    {
        var ids = W.OrderedPages().Select(p => p.Id).ToList();
        int target = index + delta;
        if (target < 0 || target >= ids.Count) return;
        (ids[index], ids[target]) = (ids[target], ids[index]);
        Settings.Current.TabOrder = ids;
        Settings.Current.Save();
        W.RebuildTabs();
        Build();
    }

    void StartRecording(AppShortcut sc)
    {
        shortcutError = null;
        recording = sc;
        Build();
        W.RecordShortcut(combo =>
        {
            recording = null;
            if (combo.Vk != 0)
            {
                if (sc.Conflict(combo) is string other) shortcutError = $"{Shortcuts.Label(combo)} zaten “{other}” için kullanılıyor";
                else sc.SetCombo(combo);
            }
            W.Hotkeys?.Register();
            Build();
        });
    }

    void ResetShortcut(AppShortcut sc)
    {
        Settings.Current.CustomShortcuts.Remove(sc.ToString());
        Settings.Current.Save();
        W.Hotkeys?.Register();
        Build();
    }

    static bool SafeStartup()
    {
        try { return Startup.IsEnabled; } catch { return false; }
    }

    // MARK: - Parçalar

    void Section(string title)
    {
        var t = UI.Text(title, 11, UI.Faint, FontWeights.SemiBold);
        t.Margin = new Thickness(2, root.Children.Count == 0 ? 0 : 10, 0, 6);
        root.Children.Add(t);
    }

    static UniformGrid Grid2() => new() { Columns = 2 };

    FrameworkElement ToolRow(string title, string what, string? path, string install)
    {
        FrameworkElement control = path != null
            ? UI.Text("Kurulu ✓", 12, UI.Green)
            : UI.Pill("Komutu kopyala", () =>
            {
                try { Clipboard.SetText(install); } catch { }
                W.Notify("Komut panoya kopyalandı", install + " · Terminal'e yapıştır");
            });
        control.ToolTip = path ?? install;
        return Row($"{title} · {what}", control);
    }

    static FrameworkElement Row(string label, FrameworkElement control, string? glyph = null)
    {
        var g = UI.Columns(UI.Auto, UI.Star(), UI.Auto);
        if (glyph != null)
        {
            var icon = UI.Glyph(glyph, 12, UI.Faint);
            icon.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(icon.At(0, 0));
        }
        var t = UI.Text(label, 12, UI.Dim);
        t.Margin = new Thickness(0, 0, 8, 0);
        t.ToolTip = label;
        g.Children.Add(t.At(0, 1));
        control.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(control.At(0, 2));
        var card = UI.CardBox(g, new Thickness(12, 5, 8, 5));
        card.Margin = new Thickness(0, 0, 8, 8);
        card.MinHeight = 38;
        return card;
    }

    static FrameworkElement Segments(string[] labels, int selected, Action<int> choose)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<Border>();
        void Paint(int on)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].Background = i == on ? UI.Fg : UI.Card;
                buttons[i].Tag = i == on ? UI.Fg : null;
                ((TextBlock)buttons[i].Child).Foreground = i == on ? UI.Black : UI.Dim;
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var b = UI.Clickable(UI.Text(labels[i], 11, UI.Dim), () => { choose(index); Paint(index); }, UI.Card, 8, new Thickness(8, 3, 8, 3));
            b.Margin = new Thickness(0, 0, 3, 0);
            buttons.Add(b);
            row.Children.Add(b);
        }
        Paint(selected);
        return row;
    }

    /// Açma/kapama anahtarı; klavyeyle gezinirken Enter çevirir.
    static FrameworkElement Toggle(bool initial, Action<bool> set)
    {
        bool on = initial;
        var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = UI.Fg };
        var track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = knob, Cursor = Cursors.Hand };
        void Paint()
        {
            track.Background = on ? UI.Green : UI.Hover;
            knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        void Flip()
        {
            on = !on;
            Paint();
            set(on);
        }
        track.MouseLeftButtonUp += (_, e) => { e.Handled = true; Flip(); };
        Paint();
        return KeyNav.Stop(track, Flip);
    }
}
