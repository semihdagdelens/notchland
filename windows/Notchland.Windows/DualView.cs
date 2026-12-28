using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Notchland;

/// İki kaynak birlikte çalarken ana sayfanın tamamı: solda tarayıcı, sağda Spotify (ya da ikinci tarayıcı).
/// Her birinin kapağı, kontrolleri, döngüsü, SOLO'su ve kendi ses çubuğu var (Mac'teki iki oynatıcı görünümü).
sealed class DualView : Grid
{
    readonly DualSources dual;
    readonly Pane[] panes = new Pane[2];

    public DualView(IslandWindow window)
    {
        dual = window.Dual;
        ColumnDefinitions.Add(new ColumnDefinition { Width = UI.Star() });
        ColumnDefinitions.Add(new ColumnDefinition { Width = UI.Px(21) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = UI.Star() });
        panes[1] = new Pane(window, dual, 1, UI.Red);
        panes[0] = new Pane(window, dual, 0, UI.Green);
        Children.Add(panes[1].Root.At(0, 0));
        Children.Add(new Border { Width = 1, Background = UI.Card, Margin = new Thickness(10, 6, 10, 6) }.At(0, 1));
        Children.Add(panes[0].Root.At(0, 2));
        dual.Changed += Update;
        Update();
    }

    public void Update()
    {
        foreach (var p in panes) p.Update();
    }

    /// İlerleme için her saniye çağrılabilir; yalnızca süre metinlerini yeniler.
    public void Tick()
    {
        foreach (var p in panes) p.Tick();
    }

    sealed class Pane
    {
        public readonly StackPanel Root = new() { VerticalAlignment = VerticalAlignment.Center };
        readonly DualSources dual;
        readonly int side;
        readonly Brush color;
        readonly Border art, dot, loopButton, soloButton, playButton, fill, volTrack, volFill;
        readonly TextBlock headerLabel = UI.Text("", 11, UI.Dim, FontWeights.SemiBold);
        readonly StackPanel downloads;
        readonly FrameworkElement[] browserButtons, spotifyButtons;
        readonly TextBlock title, artist, playGlyph, loopGlyph, soloText, volText, time;
        readonly Border progressFill, progressTrack;
        bool dragging;

        public Pane(IslandWindow window, DualSources dual, int side, Brush color)
        {
            this.dual = dual;
            this.side = side;
            this.color = color;
            dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = UI.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            header.Children.Add(dot);
            header.Children.Add(headerLabel);
            // Tarayıcı videosu MP3/MP4 olarak indirilebilir; Spotify'dan indirilemez (Update'te gizlenir).
            downloads = DownloadRow.Create(window, () => dual.Get(side)?.Title ?? "");
            downloads.Margin = new Thickness(10, 0, 0, 0);
            header.Children.Add(downloads);

            art = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(10), Background = UI.Card };
            title = UI.Text("", 15, UI.Fg, FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            title.TextTrimming = TextTrimming.None;
            title.MaxHeight = 40;
            artist = UI.Text("", 12, UI.Dim);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            text.Children.Add(title);
            text.Children.Add(artist);
            var top = UI.Columns(UI.Auto, UI.Star());
            top.Children.Add(art.At(0, 0));
            top.Children.Add(text.At(0, 1));

            // İlerleme çizelgesi: süre yazısı ve ince çubuk.
            progressTrack = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = UI.Card, VerticalAlignment = VerticalAlignment.Center };
            progressFill = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = UI.Fg, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
            var progress = new Grid { Height = 10, Margin = new Thickness(0, 8, 0, 0) };
            progress.Children.Add(progressTrack);
            progress.Children.Add(progressFill);
            time = UI.Text("", 10, UI.Faint);

            playGlyph = UI.Glyph(UI.G.Play, 18, Brushes.Black);
            playButton = UI.Clickable(playGlyph, () => dual.PlayPause(side), UI.Fg, 16, new Thickness(7), "Oynat / duraklat");
            playButton.Width = playButton.Height = 32;
            playGlyph.Foreground = Brushes.Black;
            loopGlyph = UI.Glyph("", 14, UI.Faint);
            loopButton = UI.Clickable(loopGlyph, () => dual.ToggleLoop(side), padding: new Thickness(7), tip: "Döngü: parça bitince başa sar");
            soloText = UI.Text("SOLO", 10, UI.Dim, FontWeights.Bold);
            soloButton = UI.Clickable(soloText, () => dual.ToggleSolo(side), UI.Card, 8, new Thickness(8, 3, 8, 3), "Yalnızca bunu dinle, diğerini sustur");

            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            // Tarayıcıda önceki/sonraki yok: 10 sn geri/ileri sarılır. İkisi de kurulur, Update uygun olanı gösterir.
            var back = Seek("−10", -10); var fwd = Seek("+10", 10);
            var prev = UI.IconButton(UI.G.Prev, () => dual.Skip(side, false), 15, "Önceki");
            var next = UI.IconButton(UI.G.Next, () => dual.Skip(side, true), 15, "Sonraki");
            browserButtons = new FrameworkElement[] { back, fwd };
            spotifyButtons = new FrameworkElement[] { prev, next };
            controls.Children.Add(back);
            controls.Children.Add(prev);
            controls.Children.Add(playButton);
            controls.Children.Add(next);
            controls.Children.Add(fwd);
            controls.Children.Add(loopButton);
            controls.Children.Add(new Border { Width = 10 });
            controls.Children.Add(soloButton);

            // Ses çubuğu: tıkla ya da sürükle.
            volTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Card, VerticalAlignment = VerticalAlignment.Center };
            volFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Fg, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
            fill = new Border { Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var bar = new Grid { Height = 16, Margin = new Thickness(6, 0, 6, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            bar.Children.Add(volTrack);
            bar.Children.Add(volFill);
            void Set(MouseEventArgs e)
            {
                if (volTrack.ActualWidth <= 0) return;
                var v = Math.Clamp(e.GetPosition(bar).X / volTrack.ActualWidth, 0, 1);
                volFill.Width = volTrack.ActualWidth * v;
                volText!.Text = $"{(int)Math.Round(v * 100)}%";
                dual.SetVolume(side, v);
            }
            bar.MouseLeftButtonDown += (_, e) => { dragging = true; bar.CaptureMouse(); Set(e); };
            bar.MouseMove += (_, e) => { if (dragging) Set(e); };
            bar.MouseLeftButtonUp += (_, _) => { dragging = false; bar.ReleaseMouseCapture(); };
            volText = UI.Text("", 10, UI.Faint);
            volText.Width = 30;
            volText.TextAlignment = TextAlignment.Right;
            var vol = UI.Columns(UI.Auto, UI.Star(), UI.Auto);
            vol.Margin = new Thickness(0, 8, 0, 0);
            vol.Children.Add(UI.Glyph("", 12, UI.Faint).At(0, 0));
            vol.Children.Add(bar.At(0, 1));
            vol.Children.Add(volText.At(0, 2));

            Root.Children.Add(header);
            Root.Children.Add(top);
            Root.Children.Add(progress);
            Root.Children.Add(time);
            Root.Children.Add(controls);
            Root.Children.Add(vol);
        }

        Border Seek(string text, double seconds) =>
            UI.Clickable(UI.Text(text, 12, UI.Dim, FontWeights.SemiBold), () => dual.SeekBy(side, seconds), padding: new Thickness(7, 6, 7, 6), tip: "10 sn " + (seconds < 0 ? "geri" : "ileri"));

        public void Update()
        {
            var s = dual.Get(side);
            Root.Visibility = s == null ? Visibility.Hidden : Visibility.Visible;
            if (s == null) return;
            headerLabel.Text = s.Label.ToUpperInvariant();
            downloads.Visibility = s.IsSpotify ? Visibility.Collapsed : Visibility.Visible;
            foreach (var e in browserButtons) e.Visibility = s.IsSpotify ? Visibility.Collapsed : Visibility.Visible;
            foreach (var e in spotifyButtons) e.Visibility = s.IsSpotify ? Visibility.Visible : Visibility.Collapsed;
            title.Text = s.Title;
            artist.Text = s.Artist;
            art.Background = s.Art == null ? UI.Card : new ImageBrush(s.Art) { Stretch = Stretch.UniformToFill };
            dot.Background = s.IsPlaying ? color : UI.Faint;
            playGlyph.Text = s.IsPlaying ? UI.G.Pause : UI.G.Play;
            loopGlyph.Foreground = s.IsLooping ? UI.Fg : UI.Faint;
            soloButton.Background = dual.Solo == side ? UI.Fg : UI.Card;
            soloText.Foreground = dual.Solo == side ? Brushes.Black : UI.Dim;
            if (!dragging)
            {
                volFill.Width = volTrack.ActualWidth * s.Volume;
                volText.Text = $"{(int)Math.Round(s.Volume * 100)}%";
            }
            Tick();
        }

        public void Tick()
        {
            var s = dual.Get(side);
            if (s == null) return;
            var d = s.Duration;
            var p = s.Elapsed;
            progressFill.Width = d > TimeSpan.Zero ? progressTrack.ActualWidth * Math.Clamp(p / d, 0, 1) : 0;
            time.Text = d > TimeSpan.Zero ? $"{Fmt(p)} / {Fmt(d)}" : "";
        }

        static string Fmt(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}

/// MP3 / MP4 düğmeleri; indirme sürerken "İptal"e döner.
static class DownloadRow
{
    public static StackPanel Create(IslandWindow w, Func<string> title)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Paint()
        {
            row.Children.Clear();
            if (w.Wheel?.IsDownloading == true)
            {
                var cancel = UI.Pill("İptal", () => w.Wheel?.CancelDownload(), UI.G.Close);
                cancel.ToolTip = "İndirmeyi iptal et";
                row.Children.Add(cancel);
                return;
            }
            foreach (var format in new[] { FileFormat.Mp3, FileFormat.Mp4 })
            {
                var f = format;
                var pill = UI.Pill(f.Title(), () => w.DownloadVideo(title(), f));
                pill.Margin = new Thickness(0, 0, 4, 0);
                pill.ToolTip = $"Bu videoyu {f.Title()} olarak indir";
                row.Children.Add(pill);
            }
        }
        // Format çarkı sayfalardan sonra kurulduğu için burada henüz yok; ilk görünüşte bağlanır.
        // Yapıcıda doğrudan erişmek açılışta çökmeye yol açıyordu (1.2.0).
        bool wired = false;
        row.Loaded += (_, _) =>
        {
            if (wired || w.Wheel == null) return;
            wired = true;
            w.Wheel.DownloadStateChanged += () => w.Dispatcher.InvokeAsync(Paint);
            Paint();
        };
        Paint();
        return row;
    }
}
