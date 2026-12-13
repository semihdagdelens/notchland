using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Notchland;

/// Dilimdeki şey: ön yüzde bir biçim, arka yüzde bir araç.
readonly record struct WheelItem(FileFormat? Format, FileTool? Tool)
{
    public string Title => Format?.Title() ?? Tool!.Value.Title();
    public string Glyph => Format?.Glyph() ?? Tool!.Value.Glyph();
    public string Hint => Format?.Hint() ?? Tool!.Value.Hint();
}

/// Dosya formatı değiştirici. Üç yoldan açılır: Ctrl+Alt+F (Explorer'daki seçim, yoksa panodaki dosya/görsel/video
/// bağlantısı), Explorer'dan bir dosyayı Alt basılıyken sürükleyip dilime bırakmak, ya da adaya bırakılan dosya.
/// Çark imlecin çevresinde kendi penceresinde açılır; imlecin yönü dilimi seçer. Tıklama, yön tuşları ve Enter
/// ile seçilir, Tab veya kaydırma arka yüze (araçlara) çevirir, Esc kapatır.
sealed class FormatWheel : Window
{
    const double Side = 460, InnerRadius = 84, OuterRadius = 196, DeadZone = 36;

    readonly IslandWindow island;
    readonly Canvas canvas = new() { Width = Side, Height = Side };
    readonly Grid face = new() { Width = Side, Height = Side, RenderTransformOrigin = new Point(0.5, 0.5) };
    readonly ScaleTransform flipScale = new(1, 1);
    readonly Border hub = new();
    readonly DispatcherTimer tracker = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly AltDragTrigger trigger;

    List<string> sources = new();
    FormatFamily family;
    List<WheelItem> front = new(), back = new();
    bool isBack, dragging, waitingForFiles, flipping, dropped, releaseScheduled;
    int? highlighted;
    DateTime lastWheel;
    IntPtr hwnd;

    List<WheelItem> Items => isBack ? back : front;
    bool CanFlip => front.Count > 0 && back.Count > 0;

    public FormatWheel(IslandWindow island)
    {
        this.island = island;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = Side;
        FontFamily = UI.Font;
        AllowDrop = true;

        face.RenderTransform = flipScale;
        face.Children.Add(canvas);
        var root = new Grid();
        root.Children.Add(face);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
        };

        tracker.Tick += (_, _) => Track();
        Deactivated += (_, _) => { if (!dragging) CloseWheel(); };
        PreviewKeyDown += OnKey;
        MouseWheel += (_, _) => ScrollFlip();
        MouseLeftButtonDown += (_, e) => { e.Handled = true; Track(); Confirm(); };

        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        Drop += OnDrop;

        trigger = new AltDragTrigger(Dispatcher);
        trigger.Triggered += () =>
        {
            if (Settings.Current.AltDragWheel && !IsVisible) OpenWaiting();
        };
    }

    public void Shutdown() => trigger.Dispose();

    // MARK: - Açılış

    /// Kısayol: Explorer'daki seçim, yoksa panodaki dosya, görsel ya da video bağlantısı.
    public void OpenFromHotkey()
    {
        if (IsVisible) { CloseWheel(); return; }
        var fg = Native.GetForegroundWindow();
        var selection = ExplorerSelection(fg);
        Open(selection.Count > 0 ? selection : ClipboardSources(), dragging: false, quiet: false);
    }

    /// Alt ile sürükleme başladı ama dosyalar henüz belli değil: neredeyse görünmez bir bırakma alanı açılır,
    /// dosya gelince çark belirir. Dosya değilse (ör. pencere sürükleme) bırakınca sessizce kapanır.
    void OpenWaiting()
    {
        sources.Clear();
        front.Clear();
        back.Clear();
        waitingForFiles = true;
        dragging = true;
        dropped = false;
        releaseScheduled = false;
        highlighted = null;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        face.Opacity = 0;
        PlaceAtCursor();
        Show();
        tracker.Start();
    }

    public void Open(IReadOnlyList<string> urls, bool dragging, bool quiet = false)
    {
        if (urls.Count == 0)
        {
            if (!quiet) island.Notify("Dönüştürülecek dosya yok", "Explorer'da bir dosya seç, Alt ile sürükle ya da video bağlantısı kopyala");
            return;
        }
        var fam = Families.Of(urls[0]);
        if (fam == null)
        {
            if (!quiet) island.Notify($"{DisplayName(urls[0])} dönüştürülemiyor", "Bu dosya türü desteklenmiyor", error: true);
            if (IsVisible) CloseWheel();
            return;
        }
        family = fam.Value;
        sources = urls.Where(u => Families.Of(u) == family).ToList();
        front = Families.Targets(family, sources).Select(f => new WheelItem(f, null)).ToList();
        back = FileToolInfo.For(family, sources.Count).Select(t => new WheelItem(null, t)).ToList();
        if (front.Count == 0 && back.Count == 0) { if (IsVisible) CloseWheel(); return; }

        island.Collapse();
        isBack = front.Count == 0;
        highlighted = null;
        this.dragging = dragging;
        waitingForFiles = false;
        Background = Brushes.Transparent;
        Redraw();

        if (!IsVisible)
        {
            dropped = false;
            releaseScheduled = false;
            PlaceAtCursor();
            Show();
            tracker.Start();
        }
        face.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        var pop = new DoubleAnimation(0.72, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } };
        var scale = new ScaleTransform(1, 1, Side / 2, Side / 2);
        canvas.RenderTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        if (!dragging) { Activate(); Focus(); }
    }

    /// Çark imlecin çevresinde açılır ki küçük bir hareket dilim seçsin; ekrandan taşmasın diye kenarlara yaslanır.
    void PlaceAtCursor()
    {
        Native.GetCursorPos(out var p);
        var dip = island.ToDip(p.X, p.Y);
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        Left = Math.Clamp(dip.X - Side / 2, screen.Left, screen.Right - Side);
        Top = Math.Clamp(dip.Y - Side / 2, screen.Top, screen.Bottom - Side);
    }

    void CloseWheel()
    {
        if (!IsVisible) return;
        tracker.Stop();
        dragging = false;
        waitingForFiles = false;
        Hide();
    }

    // MARK: - Seçim

    /// İmlecin çark merkezine göre yönü dilimi belirler; pencerenin dışına çıkmak seçimi bozmaz.
    void Track()
    {
        if (!IsVisible) return;
        if (dragging) WatchRelease();
        if (flipping || Items.Count == 0) return;
        Native.GetCursorPos(out var p);
        var center = PointToScreen(new Point(Side / 2, Side / 2));
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
        double dx = p.X - center.X, dy = p.Y - center.Y;
        if (Math.Sqrt(dx * dx + dy * dy) < DeadZone * scale) { Highlight(null); return; }
        int count = Items.Count;
        double step = 2 * Math.PI / count;
        // İlk dilim tepede ortalanır; açı saat yönünde artar.
        double angle = Math.Atan2(dx, -dy);
        int index = (int)Math.Round(angle / step);
        Highlight(((index % count) + count) % count);
    }

    /// Sürükleme oturumu fare olaylarını yuttuğu için düğme doğrudan okunur; bırakma olayı düğmeden biraz sonra gelir.
    void WatchRelease()
    {
        if (releaseScheduled || (Native.GetAsyncKeyState(0x01) & 0x8000) != 0) return;
        releaseScheduled = true;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        t.Tick += (_, _) => { t.Stop(); if (!dropped) CloseWheel(); };
        t.Start();
    }

    void Highlight(int? index)
    {
        if (index == highlighted) return;
        highlighted = index;
        Redraw();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        int count = Items.Count;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Escape: CloseWheel(); break;
            case Key.Enter: Confirm(); break;
            case Key.Tab: Flip(); break;
            case Key.Right or Key.Down when count > 0: Highlight(((highlighted ?? -1) + 1) % count); break;
            case Key.Left or Key.Up when count > 0: Highlight(((highlighted ?? 0) - 1 + count) % count); break;
            default: return;
        }
        e.Handled = true;
    }

    void ScrollFlip()
    {
        var now = DateTime.Now;
        var quiet = now - lastWheel > TimeSpan.FromMilliseconds(350);
        lastWheel = now;
        if (quiet) Flip();
    }

    /// Kart gibi dikey eksende döner; yarıda yüz değişir ki dilimler hep çizilen yüze ait olsun.
    void Flip()
    {
        if (!CanFlip || flipping) return;
        flipping = true;
        var shrink = new DoubleAnimation(0, TimeSpan.FromMilliseconds(100)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        shrink.Completed += (_, _) =>
        {
            isBack = !isBack;
            highlighted = null;
            Redraw();
            var grow = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            grow.Completed += (_, _) => { flipping = false; Track(); };
            flipScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        };
        flipScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
    }

    void Confirm()
    {
        if (highlighted is not int i || i >= Items.Count) { CloseWheel(); return; }
        var item = Items[i];
        var list = sources.ToList();
        var fam = family;
        CloseWheel();
        if (item.Format is FileFormat f) _ = ConvertAsync(list, f, fam);
        else if (item.Tool is FileTool t) _ = RunToolAsync(t, list);
    }

    // MARK: - Sürükle-bırak

    void OnDragEnter(object sender, DragEventArgs e)
    {
        if (waitingForFiles)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                Open(files, dragging: true, quiet: true);
            else { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        }
        OnDragOver(sender, e);
    }

    /// Göbekte bırakmak vazgeçmektir: işlem yok denince dosya yerine geri döner.
    void OnDragOver(object sender, DragEventArgs e)
    {
        Track();
        var allowed = e.AllowedEffects;
        e.Effects = highlighted == null || waitingForFiles ? DragDropEffects.None
            : allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy
            : allowed.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link
            : DragDropEffects.Move & allowed;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        dropped = true;
        e.Handled = true;
        Track();
        Confirm();
    }

    // MARK: - Dönüştürme

    System.Threading.CancellationTokenSource? downloadCts;
    System.Threading.CancellationToken activeToken;
    /// Ana sayfadaki MP3/MP4 düğmeleri indirme sürerken "İptal"e döner.
    public bool IsDownloading => downloadCts != null;
    public event Action? DownloadStateChanged;

    /// Çarkı açmadan doğrudan bir video bağlantısı indirir (ana sayfadaki MP3/MP4 düğmeleri).
    public async void Download(string link, FileFormat format)
    {
        if (downloadCts != null) return;
        downloadCts = new();
        activeToken = downloadCts.Token;
        DownloadStateChanged?.Invoke();
        try { await ConvertAsync(new List<string> { link }, format, FormatFamily.Download); }
        finally
        {
            downloadCts = null;
            activeToken = default;
            DownloadStateChanged?.Invoke();
        }
    }

    public void CancelDownload() => downloadCts?.Cancel();

    async Task ConvertAsync(List<string> list, FileFormat format, FormatFamily fam)
    {
        // Video ve ses uzun sürebilir; çark onları beklemez, sonuç adada bildirilir.
        if (fam == FormatFamily.Download) island.Notify($"{format.Title()} iniyor…", Describe(list), seconds: 120);
        else if (fam is FormatFamily.Video or FormatFamily.Audio) island.Notify($"{format.Title()} hazırlanıyor…", Describe(list), seconds: 600);

        var outputs = new List<string>();
        Exception? failure = null;
        int lastStep = -1;
        string lastLabel = "";
        void Progress(string label, int percent)
        {
            int step = percent / 10;
            if (step == lastStep && label == lastLabel) return;
            lastStep = step; lastLabel = label;
            Dispatcher.InvokeAsync(() => island.Notify(
                fam == FormatFamily.Download ? $"{label} iniyor · %{step * 10}" : $"{label} hazırlanıyor · %{step * 10}", Describe(list), seconds: 600));
        }
        foreach (var s in list)
        {
            try { outputs.AddRange(await FormatConverter.ConvertAsync(s, format, Progress, activeToken)); }
            catch (OperationCanceledException)
            {
                island.Notify("İndirme iptal edildi", Describe(list));
                return;
            }
            catch (Exception ex) { failure = ex; if (ex is not ConversionException) Program.Log(ex); }
        }
        island.History.Add(outputs);
        if (failure != null)
        {
            var done = outputs.Count == 0 ? "" : $"{outputs.Count} tanesi oldu · ";
            island.Notify($"{Describe(list)} dönüştürülemedi", done + Message(failure), error: true, seconds: 7);
        }
        else if (format == FileFormat.Ocr && outputs.Count > 0)
        {
            var text = string.Join("\n\n", outputs.Select(o => { try { return File.ReadAllText(o); } catch { return ""; } }));
            try { Clipboard.SetText(text); } catch { }
            island.Notify("Metin panoya kopyalandı", outputs.Count == 1 ? Path.GetFileName(outputs[0]) : $"{outputs.Count} TXT dosyası", outputs[0]);
        }
        else NotifyDone(outputs, format.Title());
    }

    async Task RunToolAsync(FileTool tool, List<string> list)
    {
        try
        {
            List<string> outputs;
            if (tool == FileTool.Crop)
            {
                outputs = new();
                foreach (var s in list)
                {
                    CropWindow window;
                    try { window = new CropWindow(s); }
                    catch (Exception ex) { island.Notify($"Kırp: {Path.GetFileName(s)}", Message(ex), error: true); continue; }
                    window.ShowDialog();
                    if (window.Result is Int32Rect r) outputs.Add(await Sta.Run(() => FileToolRunner.Crop(s, r)));
                }
                if (outputs.Count == 0) return;
            }
            else outputs = await FileToolRunner.RunAsync(tool, list);
            island.History.Add(outputs);
            NotifyDone(outputs, tool == FileTool.Crop ? "kırpılmış görsel" : "dosya");
        }
        catch (Exception ex)
        {
            if (ex is not ConversionException) Program.Log(ex);
            island.Notify($"{tool.Title()}: {Describe(list)}", Message(ex), error: true, seconds: 7);
        }
    }

    void NotifyDone(List<string> outputs, string label)
    {
        if (outputs.Count == 0) return;
        var first = outputs[0];
        var folder = Path.GetFileName(Path.GetDirectoryName(first)) ?? "";
        island.Notify(outputs.Count == 1 ? $"{Path.GetFileName(first)} hazır" : $"{outputs.Count} {label} hazır", folder + " · göstermek için tıkla", first);
    }

    static string Message(Exception ex) => ex is ConversionException ? ex.Message : "Beklenmeyen bir hata oldu";

    static string Describe(List<string> list) => list.Count == 1 ? DisplayName(list[0]) : $"{list.Count} dosya";

    /// Bağlantının son parçası ("watch") bir şey anlatmaz; site adı gösterilir.
    static string DisplayName(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && !u.IsFile ? u.Host : Path.GetFileName(s);

    // MARK: - Kaynaklar

    /// Öndeki Explorer penceresinde seçili dosyalar (Shell.Application üzerinden).
    static List<string> ExplorerSelection(IntPtr foreground)
    {
        var list = new List<string>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return list;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (dynamic w in shell.Windows())
            {
                try
                {
                    if ((long)w.HWND != foreground.ToInt64()) continue;
                    foreach (dynamic item in w.Document.SelectedItems()) list.Add((string)item.Path);
                    if (list.Count > 0) break;
                }
                catch { }
            }
        }
        catch (Exception ex) { Program.Log(ex); }
        return list;
    }

    /// Panodaki dosyalar; yoksa görsel (geçici PNG olarak, sonuç Masaüstüne gider); yoksa video bağlantısı.
    static List<string> ClipboardSources()
    {
        try
        {
            if (Clipboard.ContainsFileDropList()) return Clipboard.GetFileDropList().Cast<string>().ToList();
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is BitmapSource image)
            {
                var dir = Path.Combine(Path.GetTempPath(), "Notchland");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"Pano {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
                FormatConverter.Save(image, FileFormat.Png, path);
                return new() { path };
            }
            if (Clipboard.ContainsText() && Families.IsVideoLink(Clipboard.GetText())) return new() { Clipboard.GetText().Trim() };
        }
        catch (Exception ex) { Program.Log(ex); }
        return new();
    }

    // MARK: - Çizim

    Color Tint => family switch
    {
        FormatFamily.Image => Color.FromRgb(158, 107, 255),
        FormatFamily.Video => Color.FromRgb(255, 107, 97),
        FormatFamily.Audio => Color.FromRgb(64, 217, 158),
        FormatFamily.Document => Color.FromRgb(82, 153, 255),
        FormatFamily.Pdf => Color.FromRgb(255, 158, 56),
        FormatFamily.Data => Color.FromRgb(242, 204, 64),
        _ => Color.FromRgb(255, 69, 77),
    };

    void Redraw()
    {
        canvas.Children.Clear();
        // Arkadaki ekranı karartarak dikkati çarka toplar.
        var vignette = new RadialGradientBrush();
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(150, 0, 0, 0), 0.5));
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(110, 0, 0, 0), 0.8));
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        canvas.Children.Add(new System.Windows.Shapes.Ellipse { Width = Side, Height = Side, Fill = vignette, IsHitTestVisible = false });

        var items = Items;
        int count = items.Count;
        var tint = Tint;
        for (int i = 0; i < count; i++)
        {
            double step = 360.0 / count;
            double center = i * step;
            bool selected = highlighted == i;
            double width = count > 1 ? step - 2.5 : 359.9;
            double rad = center * Math.PI / 180;
            double push = selected ? 8 : 0;
            var idle = isBack ? Color.FromArgb(220, 41, 41, 41) : Color.FromArgb(200, 0, 0, 0);
            var path = new System.Windows.Shapes.Path
            {
                Data = Slice(center, width),
                Fill = new SolidColorBrush(selected ? Color.FromArgb(235, tint.R, tint.G, tint.B) : idle),
                Stroke = new SolidColorBrush(Color.FromArgb((byte)(selected ? 190 : 30), 255, 255, 255)),
                StrokeThickness = selected ? 1.5 : 1,
                RenderTransform = new TranslateTransform(push * Math.Sin(rad), -push * Math.Cos(rad)),
            };
            canvas.Children.Add(path);

            double labelRadius = (InnerRadius + OuterRadius) / 2 + push;
            var label = new StackPanel { Width = 84 };
            label.Children.Add(new TextBlock { Text = items[i].Glyph, FontFamily = UI.Symbols, FontSize = selected ? 22 : 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Opacity = selected ? 1 : 0.75 });
            label.Children.Add(new TextBlock { Text = items[i].Title, FontSize = selected ? 14 : 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Opacity = selected ? 1 : 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            label.IsHitTestVisible = false;
            Canvas.SetLeft(label, Side / 2 + labelRadius * Math.Sin(rad) - 42);
            Canvas.SetTop(label, Side / 2 - labelRadius * Math.Cos(rad) - 24);
            canvas.Children.Add(label);
        }
        canvas.Children.Add(Hub(tint));
    }

    /// Halka dilimi; açı tepeden saat yönünde derece cinsinden.
    static Geometry Slice(double center, double width)
    {
        Point At(double deg, double r)
        {
            double a = deg * Math.PI / 180;
            return new Point(Side / 2 + r * Math.Sin(a), Side / 2 - r * Math.Cos(a));
        }
        double a0 = center - width / 2, a1 = center + width / 2;
        bool large = width > 180;
        var fig = new PathFigure { StartPoint = At(a0, OuterRadius), IsClosed = true };
        fig.Segments.Add(new ArcSegment(At(a1, OuterRadius), new Size(OuterRadius, OuterRadius), 0, large, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(At(a1, InnerRadius), true));
        fig.Segments.Add(new ArcSegment(At(a0, InnerRadius), new Size(InnerRadius, InnerRadius), 0, large, SweepDirection.Counterclockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        g.Freeze();
        return g;
    }

    /// Göbek: kaynak dosya ve seçili hedef.
    UIElement Hub(Color tint)
    {
        var tintBrush = new SolidColorBrush(tint);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = (InnerRadius - 6) * 2 - 28 };
        if (sources.Count > 0)
        {
            var first = sources[0];
            UIElement icon = File.Exists(first)
                ? new Image { Source = FileIcons.Get(first), Width = 30, Height = 30 }
                : new TextBlock { Text = UI.G.Download, FontFamily = UI.Symbols, FontSize = 26, Foreground = tintBrush, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(icon);
            stack.Children.Add(Centered(sources.Count == 1 ? DisplayName(first) : $"{sources.Count} dosya", 10, Color.FromArgb(150, 255, 255, 255), FontWeights.Medium));
        }
        if (highlighted is int i && i < Items.Count)
        {
            var item = Items[i];
            stack.Children.Add(Centered(isBack ? item.Title : "→ " + item.Title, 17, tint, FontWeights.Heavy));
            var hint = Centered(item.Hint, 9, Color.FromArgb(165, 255, 255, 255), FontWeights.Medium);
            hint.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(hint);
        }
        else
        {
            stack.Children.Add(Centered(dragging ? "Bir dilime bırak" : "Bir dilim seç", 11, Color.FromArgb(220, 255, 255, 255), FontWeights.SemiBold));
            var sub = Centered("Ortada bırakırsan vazgeçer", 9, Color.FromArgb(130, 255, 255, 255), FontWeights.Normal);
            sub.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(sub);
            if (CanFlip) stack.Children.Add(Centered(isBack ? "⇥ Biçimler" : "⇥ Araçlar", 9, tint, FontWeights.SemiBold));
        }
        double d = (InnerRadius - 6) * 2;
        var circle = new Border
        {
            Width = d,
            Height = d,
            CornerRadius = new CornerRadius(d / 2),
            Background = new SolidColorBrush(Color.FromArgb(225, 0, 0, 0)),
            BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(highlighted == null ? 64 : 205), tint.R, tint.G, tint.B)),
            BorderThickness = new Thickness(1.5),
            Child = stack,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(circle, Side / 2 - d / 2);
        Canvas.SetTop(circle, Side / 2 - d / 2);
        return circle;
    }

    static TextBlock Centered(string text, double size, Color color, FontWeight weight) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = new SolidColorBrush(color),
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, 2, 0, 0),
    };
}

/// Alt basılıyken başlayan sürüklemeyi yakalayan düşük düzey fare kancası. Yalnızca fare olaylarının türüne ve
/// konumuna bakar; tıklamalar değiştirilmez, kaydedilmez.
sealed class AltDragTrigger : IDisposable
{
    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public Native.POINT pt; public uint mouseData, flags, time; public IntPtr extra; }

    readonly HookProc proc;
    readonly Dispatcher dispatcher;
    IntPtr hook;
    uint threadId;
    Native.POINT? down;
    bool fired;

    public event Action? Triggered;

    public AltDragTrigger(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        proc = Callback;
        /// Kanca kendi iş parçacığında ve kendi ileti döngüsünde: arayüz bir an takılsa bile sistemin faresi takılmaz.
        var thread = new System.Threading.Thread(() =>
        {
            threadId = GetCurrentThreadId();
            hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { Program.Log(new Exception("Fare kancası kurulamadı: " + Marshal.GetLastWin32Error())); return; }
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }) { IsBackground = true, Name = "Notchland fare kancası" };
        thread.Start();
    }

    IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            switch (wParam.ToInt32())
            {
                case 0x201: down = info.pt; fired = false; break;
                case 0x202: down = null; break;
                case 0x200 when down is Native.POINT d && !fired:
                    int dx = info.pt.X - d.X, dy = info.pt.Y - d.Y;
                    if (dx * dx + dy * dy > 144 && (Native.GetAsyncKeyState(0x12) & 0x8000) != 0)
                    {
                        fired = true;
                        dispatcher.BeginInvoke(new Action(() => Triggered?.Invoke()));
                    }
                    break;
            }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (threadId != 0) PostThreadMessage(threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
    }
}

/// Çarkla üretilen son dosyalar; İndirilenler sekmesinde "Dönüştürülenler" olarak görünür.
/// Yalnızca yol ve tarih saklanır. Silinen ya da taşınan dosyalar listeden kendiliğinden düşer.
sealed class ConversionHistory
{
    public sealed class Entry
    {
        public string Path { get; set; } = "";
        public DateTime Date { get; set; }
    }

    readonly List<Entry> entries = Store.Load("donusturulenler.json", new List<Entry>());
    public event Action? Changed;

    public IEnumerable<Entry> Items => entries.Where(e => File.Exists(e.Path));

    public void Add(IReadOnlyCollection<string> paths)
    {
        if (paths.Count == 0) return;
        var now = DateTime.Now;
        entries.RemoveAll(e => paths.Contains(e.Path, StringComparer.OrdinalIgnoreCase));
        // Son üretilen başta; çok dosyalı işin sırası korunur.
        entries.InsertRange(0, paths.Select(p => new Entry { Path = p, Date = now }));
        entries.RemoveAll(e => !File.Exists(e.Path));
        if (entries.Count > 30) entries.RemoveRange(30, entries.Count - 30);
        Store.Save("donusturulenler.json", entries);
        Changed?.Invoke();
    }
}
