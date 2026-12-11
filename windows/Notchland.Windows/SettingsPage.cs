using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Notchland;

/// Ayarlar sekmesi: bildirim alanı menüsünü bilmeyen de her şeyi buradan değiştirebilsin.
sealed class SettingsPage : PanelPage
{
    readonly UniformGrid root = new() { Columns = 2 };
    readonly StackPanel sizes = new() { Orientation = Orientation.Horizontal };
    Action? repaintToggles;

    public override string Name => "Ayarlar";
    public override string Glyph => UI.G.Settings;
    public override FrameworkElement View => view;

    readonly FrameworkElement view;

    public SettingsPage(IslandWindow w) : base(w)
    {
        var s = Settings.Current;

        root.Children.Add(Row("Müzik çalarken kapağı göster", Toggle(() => s.ShowLiveActivity, v =>
        {
            s.ShowLiveActivity = v;
            s.Save();
            W.RefreshCollapsed();
        })));
        root.Children.Add(Row("Tam ekranda gizle", Toggle(() => s.HideInFullscreen, v => { s.HideInFullscreen = v; s.Save(); })));

        var startup = Toggle(() => SafeStartup(), v =>
        {
            try { Startup.Set(v); } catch (Exception ex) { Program.Log(ex); }
        });
        root.Children.Add(Row("Windows açılınca başlat", startup));

        BuildSizes();
        root.Children.Add(Row("Panel boyutu", sizes));

        var (box, input) = UI.Input("Şehir", 12);
        box.Width = 130;
        input.Text = s.City;
        input.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || input.Text.Trim().Length == 0) return;
            e.Handled = true;
            Keyboard.ClearFocus();
            await W.Weather.SetCityAsync(input.Text);
        };
        input.GotKeyboardFocus += (_, _) => W.Activate();
        root.Children.Add(Row("Hava durumu şehri (Enter)", box));

        root.Children.Add(Row("Ctrl+Alt+N aç · Ctrl+Alt+P pano",
            UI.Pill("Veri klasörü", () => UI.Open(Store.Dir), UI.G.OpenFolder)));

        view = UI.VScroll(root);
    }

    protected override void OnShown() => repaintToggles?.Invoke();

    static bool SafeStartup()
    {
        try { return Startup.IsEnabled; } catch { return false; }
    }

    void BuildSizes()
    {
        sizes.Children.Clear();
        foreach (var size in PanelSize.All)
        {
            bool on = size.Name == Settings.Current.Size;
            var b = UI.Clickable(UI.Text(size.Name, 12, on ? UI.Black : UI.Dim), () =>
            {
                Settings.Current.Size = size.Name;
                Settings.Current.Save();
                W.ApplySize();
                BuildSizes();
            }, on ? UI.Fg : UI.Card, 8, new Thickness(9, 3, 9, 3));
            if (on) b.Tag = UI.Fg;
            b.Margin = new Thickness(0, 0, 4, 0);
            sizes.Children.Add(b);
        }
    }

    static FrameworkElement Row(string label, FrameworkElement control)
    {
        var g = UI.Columns(UI.Star(), UI.Auto);
        var t = UI.Text(label, 12, UI.Dim);
        t.Margin = new Thickness(0, 0, 8, 0);
        g.Children.Add(t.At(0, 0));
        control.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(control.At(0, 1));
        var card = UI.CardBox(g, new Thickness(12, 6, 8, 6));
        card.Margin = new Thickness(0, 0, 8, 8);
        card.MinHeight = 38;
        return card;
    }

    /// Açma/kapama anahtarı.
    FrameworkElement Toggle(Func<bool> get, Action<bool> set)
    {
        var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = UI.Fg };
        var track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = knob, Cursor = Cursors.Hand };
        void Paint()
        {
            bool on = get();
            track.Background = on ? UI.Green : UI.Hover;
            knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        track.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            set(!get());
            Paint();
        };
        repaintToggles += Paint;
        Paint();
        return track;
    }
}
