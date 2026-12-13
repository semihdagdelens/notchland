using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Notchland;

/// Panelin bir sekmesi.
abstract class PanelPage
{
    protected readonly IslandWindow W;
    protected PanelPage(IslandWindow w) => W = w;
    /// Ayarlarda sıra ve gizleme için kalıcı kimlik.
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Glyph { get; }
    public abstract FrameworkElement View { get; }
    public bool IsShown { get; private set; }
    public void Show() { IsShown = true; OnShown(); }
    public void Hide() { IsShown = false; OnHidden(); }
    protected virtual void OnShown() { }
    protected virtual void OnHidden() { }

    /// Sayfanın kendi tuşları (ör. hesap makinesi). true dönerse tuş başka işe gitmez.
    public virtual bool HandleKey(System.Windows.Input.Key key) => false;
    public virtual bool HandleText(string text) => false;
    /// Rakam tuşları sekme değiştirmek yerine sayfaya yazılır.
    public virtual bool CapturesTyping => false;

    public static readonly CultureInfo Tr = new("tr-TR");
}

/// Ana sayfa: çalan medya ve kontrolleri, sağda saat, hava ve pil.
sealed class HomePage : PanelPage
{
    readonly Grid root;
    readonly Border art, fill, track, glow, loopButton;
    readonly TextBlock loopGlyph;
    bool scrubbing;
    double scrubFraction;
    readonly TextBlock title, artist, source, pos, dur, playGlyph, clock, date, weather;
    readonly ContentControl battery = new();
    readonly FrameworkElement player, idle;
    readonly DualView dualView;
    readonly Grid left, rightHost;
    readonly StackPanel downloads;
    readonly StackPanel queueList = new();
    readonly Border queueButton;
    readonly TextBlock queueGlyph, queueNote;
    readonly FrameworkElement queuePanel;
    bool showQueue;
    string queuedTitle = "";
    readonly UIElement dividerLine, rightColumn;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public override string Id => "home";
    public override string Name => "Ana sayfa";
    public override string Glyph => UI.G.Home;
    public override FrameworkElement View => root;

    public HomePage(IslandWindow w) : base(w)
    {
        art = new Border { CornerRadius = new CornerRadius(14), Background = UI.Card, VerticalAlignment = VerticalAlignment.Center };
        /// Kapağın arkasında kapak renginde yumuşak bir ışık.
        glow = new Border
        {
            CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Opacity = 0.5, IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = 34 }, Margin = new Thickness(-6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        source = UI.Text("", 11, UI.Faint);
        title = UI.Text("", 17, UI.Fg, FontWeights.SemiBold);
        artist = UI.Text("", 13, UI.Dim);
        track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Card };
        fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Fg, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var bar = new Grid { Margin = new Thickness(0, 12, 0, 4), Background = Brushes.Transparent, Height = 14, Cursor = Cursors.Hand };
        track.VerticalAlignment = VerticalAlignment.Center;
        fill.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(track);
        bar.Children.Add(fill);
        /// Çubuğa tıklayıp sürükleyerek ilerlet; bırakınca konuma gider.
        bar.MouseLeftButtonDown += (_, e) => { if (!W.Media.HasMedia) return; scrubbing = true; bar.CaptureMouse(); Scrub(e.GetPosition(bar).X); };
        bar.MouseMove += (_, e) => { if (scrubbing) Scrub(e.GetPosition(bar).X); };
        bar.MouseLeftButtonUp += (_, _) =>
        {
            if (!scrubbing) return;
            scrubbing = false;
            bar.ReleaseMouseCapture();
            W.Media.Seek(W.Media.Duration * scrubFraction);
        };
        pos = UI.Text("0:00", 11, UI.Faint);
        dur = UI.Text("", 11, UI.Faint);
        dur.HorizontalAlignment = HorizontalAlignment.Right;
        var times = new Grid();
        times.Children.Add(pos);
        times.Children.Add(dur);

        playGlyph = UI.Glyph(UI.G.Play, 22);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-7, 4, 0, 0) };
        controls.Children.Add(UI.IconButton(UI.G.Prev, () => W.Media.Previous(), 16, "Önceki"));
        controls.Children.Add(UI.Clickable(playGlyph, () => W.Media.PlayPause(), padding: new Thickness(10, 6, 10, 6), tip: "Oynat / duraklat"));
        controls.Children.Add(UI.IconButton(UI.G.Next, () => W.Media.Next(), 16, "Sonraki"));
        queueGlyph = UI.Glyph("\uE14C", 15, UI.Faint);
        queueButton = UI.Clickable(queueGlyph, ToggleQueue, padding: new Thickness(7), tip: "Spotify çalma sırası");
        queueButton.Visibility = Visibility.Collapsed;
        loopGlyph = UI.Glyph("\uE8EE", 15, UI.Faint);
        loopButton = UI.Clickable(loopGlyph, () => W.Media.ToggleLoop(), padding: new Thickness(7), tip: "Döngü: parça bitince başa sar");
        controls.Children.Add(loopButton);
        controls.Children.Add(queueButton);
        downloads = DownloadRow.Create(W, () => W.Media.Title);
        downloads.Margin = new Thickness(8, 0, 0, 0);
        downloads.Visibility = Visibility.Collapsed;
        controls.Children.Add(downloads);

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(source);
        details.Children.Add(title);
        details.Children.Add(artist);
        details.Children.Add(bar);
        details.Children.Add(times);
        details.Children.Add(controls);

        var p = UI.Columns(UI.Auto, UI.Px(18), UI.Star());
        p.Children.Add(glow.At(0, 0));
        p.Children.Add(art.At(0, 0));
        p.Children.Add(details.At(0, 2));
        player = p;

        var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        empty.Children.Add(UI.Glyph(UI.G.Music, 30, UI.Faint));
        var t1 = UI.Text("Çalan bir şey yok", 14, UI.Dim); t1.Margin = new Thickness(0, 10, 0, 2); t1.HorizontalAlignment = HorizontalAlignment.Center;
        var t2 = UI.Text("Spotify'da, tarayıcıda ya da bir oynatıcıda bir şey başlat", 11, UI.Faint); t2.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(t1);
        empty.Children.Add(t2);
        idle = empty;

        left = new Grid();
        left.Children.Add(player);
        left.Children.Add(idle);

        clock = UI.Text("", 40, UI.Fg, FontWeights.Light);
        date = UI.Text("", 13, UI.Dim);
        weather = UI.Text("", 13, UI.Dim);
        weather.Margin = new Thickness(0, 12, 0, 6);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(clock);
        right.Children.Add(date);
        right.Children.Add(weather);
        right.Children.Add(battery);

        root = UI.Columns(UI.Star(), UI.Px(20), UI.Px(170));
        var divider = new Border { Width = 1, Background = UI.Card, Margin = new Thickness(9, 8, 10, 8) };
        root.Children.Add(left.At(0, 0));
        root.Children.Add(divider.At(0, 1));
        /// Sağ sütun: saat ve hava; Spotify sırası açıkken onun yerine sıra listesi.
        queueNote = UI.Text("", 11, UI.Faint);
        queueNote.TextWrapping = TextWrapping.Wrap;
        var queueTitle = UI.Text("Sırada", 12, UI.Dim, FontWeights.SemiBold);
        queueTitle.Margin = new Thickness(0, 0, 0, 4);
        var queueTop = new StackPanel();
        queueTop.Children.Add(queueTitle);
        queueTop.Children.Add(queueNote);
        var queueGrid = UI.Rows(UI.Auto, UI.Star());
        queueGrid.Children.Add(queueTop.At(0));
        queueGrid.Children.Add(UI.VScroll(queueList).At(1));
        queuePanel = queueGrid;
        queuePanel.Visibility = Visibility.Collapsed;
        rightHost = new Grid();
        rightHost.Children.Add(right);
        rightHost.Children.Add(queuePanel);
        root.Children.Add(rightHost.At(0, 2));
        SpotifyService.Shared.Changed += () => W.Dispatcher.InvokeAsync(UpdateQueue);
        /// Spotify ve tarayıcı videosu birlikte çalarken iki oynatıcı tüm sayfayı kaplar.
        dualView = new DualView(W);
        Grid.SetColumnSpan(dualView, 3);
        root.Children.Add(dualView);
        dividerLine = divider;
        rightColumn = rightHost;
        W.Dual.Changed += UpdateDual;
        UpdateDual();
        root.SizeChanged += (_, _) => glow.Width = glow.Height = art.Width = art.Height = Math.Min(root.ActualHeight, 170);

        tick.Tick += (_, _) => Tick();
        W.Media.Changed += Update;
        W.Weather.Changed += UpdateWeather;
        W.Battery.Changed += UpdateBattery;
        Update();
        UpdateWeather();
        UpdateBattery();
        Tick();
    }

    protected override void OnShown() { Tick(); tick.Start(); }
    protected override void OnHidden() => tick.Stop();

    void ToggleQueue()
    {
        showQueue = !showQueue;
        queuePanel.Visibility = showQueue ? Visibility.Visible : Visibility.Collapsed;
        rightHost.Children[0].Visibility = showQueue ? Visibility.Collapsed : Visibility.Visible;
        queueGlyph.Foreground = showQueue ? UI.Fg : UI.Faint;
        if (showQueue) _ = SpotifyService.Shared.RefreshQueueAsync();
        UpdateQueue();
    }

    void UpdateQueue()
    {
        var sp = SpotifyService.Shared;
        queueButton.Visibility = sp.IsConnected && W.Media.Source == "Spotify" && W.Media.HasMedia ? Visibility.Visible : Visibility.Collapsed;
        queueNote.Text = sp.Message ?? (sp.Queue.Count == 0 ? "Sıra boş" : "");
        queueNote.Visibility = queueNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        queueList.Children.Clear();
        foreach (var item in sp.Queue)
        {
            var text = new StackPanel();
            text.Children.Add(UI.Text(item.Title, 12, UI.Fg, FontWeights.Medium));
            text.Children.Add(UI.Text(item.Artist, 10, UI.Faint));
            var row = UI.Clickable(text, () => _ = sp.SkipToAsync(item), radius: 6, padding: new Thickness(6, 3, 6, 3), tip: "Buraya atla");
            queueList.Children.Add(row);
        }
    }

    static readonly string[] BrowserSources = { "Chrome", "Edge", "Firefox", "Opera", "brave", "Brave", "vivaldi", "Vivaldi" };

    void UpdateDual()
    {
        bool dual = W.Dual.IsDual;
        dualView.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        var other = dual ? Visibility.Hidden : Visibility.Visible;
        left.Visibility = other;
        dividerLine.Visibility = other;
        rightColumn.Visibility = other;
    }

    void Update()
    {
        var m = W.Media;
        player.Visibility = m.HasMedia ? Visibility.Visible : Visibility.Collapsed;
        idle.Visibility = m.HasMedia ? Visibility.Collapsed : Visibility.Visible;
        if (queuedTitle != m.Title)
        {
            queuedTitle = m.Title;
            if (SpotifyService.Shared.IsConnected && m.Source == "Spotify" && showQueue)
                _ = Task.Delay(600).ContinueWith(_ => SpotifyService.Shared.RefreshQueueAsync());
        }
        UpdateQueue();
        downloads.Visibility = m.HasMedia && BrowserSources.Contains(m.Source) ? Visibility.Visible : Visibility.Collapsed;
        title.Text = m.Title;
        artist.Text = m.Artist;
        source.Text = m.Source;
        art.Background = m.Artwork == null ? UI.Card : new ImageBrush(m.Artwork) { Stretch = Stretch.UniformToFill };
        art.Child = m.Artwork == null ? UI.Glyph(UI.G.Music, 30, UI.Faint) : null;
        playGlyph.Text = m.IsPlaying ? UI.G.Pause : UI.G.Play;
        fill.Background = new SolidColorBrush(Lighten(m.Accent));
        glow.Background = new SolidColorBrush(m.Accent);
        glow.Opacity = m.IsPlaying ? 0.55 : 0.28;
        loopButton.Visibility = m.Duration > TimeSpan.FromSeconds(3) ? Visibility.Visible : Visibility.Collapsed;
        loopGlyph.Foreground = m.IsLooping ? UI.Fg : UI.Faint;
        Tick();
    }

    void Tick()
    {
        dualView.Tick();
        var now = DateTime.Now;
        clock.Text = now.ToString("HH:mm", Tr);
        date.Text = now.ToString("d MMMM dddd", Tr);
        var m = W.Media;
        if (!m.HasMedia) return;
        var d = m.Duration;
        var p = m.Position;
        if (scrubbing && d > TimeSpan.Zero) p = d * scrubFraction;
        pos.Text = Format(p);
        dur.Text = d > TimeSpan.Zero ? Format(d) : "";
        fill.Width = d > TimeSpan.Zero ? track.ActualWidth * Math.Clamp(p / d, 0, 1) : 0;
    }

    void Scrub(double x)
    {
        if (track.ActualWidth <= 0) return;
        scrubFraction = Math.Clamp(x / track.ActualWidth, 0, 1);
        Tick();
    }

    void UpdateWeather()
    {
        var w = W.Weather;
        if (w.Temperature is double t)
        {
            var (sym, text) = WeatherService.Describe(w.Code, w.IsDay);
            weather.Text = $"{sym}  {t:0}°  {text}";
            weather.ToolTip = w.City;
        }
        else weather.Text = w.Error ?? "";
    }

    void UpdateBattery() =>
        battery.Content = W.Battery.HasBattery ? UI.Battery(W.Battery.Percent, W.Battery.Charging) : null;

    static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    public static Color Lighten(Color c) =>
        Color.FromRgb((byte)(c.R + (255 - c.R) * 0.35), (byte)(c.G + (255 - c.G) * 0.35), (byte)(c.B + (255 - c.B) * 0.35));
}
