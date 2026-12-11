using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Notchland;

/// Merkez: ekranın üst ortasındaki "ada". Mac'teki çentiğin yerini tutar.
/// Pencere en büyük panel kadar ve saydamdır; saydam pikseller tıklamayı alttaki uygulamaya geçirir,
/// böylece görünen tek şey siyah ada olur.
sealed class IslandWindow : Window
{
    public MediaService Media { get; }
    public BatteryService Battery { get; } = new();
    public WeatherService Weather { get; } = new();
    public ClipboardStore Clips { get; } = new();
    public ShelfStore Shelf { get; } = new();
    public SystemStats Stats { get; } = new();
    public NotesStore Notes { get; } = new();

    const double WindowWidth = 960, WindowHeight = 420;
    /// Boşta ince bir çizgi: büyütülmüş tarayıcıların sekmelerini örtmesin.
    static readonly Size IdleSize = new(160, 7), LiveSize = new(290, 32);
    const int HotkeyToggle = 1, HotkeyClipboard = 2;

    readonly Border island = new();
    readonly Grid collapsedLayer = new(), expandedLayer;
    readonly Border pageHost = new() { Margin = new Thickness(18, 6, 18, 16) };
    readonly StackPanel tabBar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock headerClock = UI.Text("", 13, UI.Fg, FontWeights.SemiBold);
    readonly ContentControl headerBattery = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly Border liveArt = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0) };
    readonly Border[] bars = new Border[4];
    readonly SolidColorBrush barBrush = new(Color.FromRgb(0x5A, 0xC8, 0xFA));

    readonly List<PanelPage> pages = new();
    readonly List<Border> tabButtons = new();
    readonly ShelfPage shelfPage;
    readonly HomePage homePage;
    readonly ClipboardPage clipboardPage;
    PanelPage? current;

    bool expanded, keyboardOpened, dragging;
    int outsideTicks;
    IntPtr hwnd, previous;

    readonly DispatcherTimer openTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    readonly DispatcherTimer hoverPoll = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly DispatcherTimer barTimer = new() { Interval = TimeSpan.FromMilliseconds(170) };
    readonly DispatcherTimer slowTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Random random = new();

    public IslandWindow()
    {
        Title = "Notchland";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = WindowWidth;
        Height = WindowHeight;
        FontFamily = UI.Font;
        Foreground = UI.Fg;
        UseLayoutRounding = true;
        Position();

        Media = new MediaService(Dispatcher);

        // Kapalıyken: canlı etkinlik (kapak + ses dalgası).
        var barRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i] = new Border { Width = 3, Height = 4, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(1.5, 0, 1.5, 0), Background = barBrush, VerticalAlignment = VerticalAlignment.Center };
            barRow.Children.Add(bars[i]);
        }
        collapsedLayer.Children.Add(liveArt);
        collapsedLayer.Children.Add(barRow);

        // Açıkken: üstte saat, sekmeler, pil; altta sayfa.
        var header = UI.Columns(UI.Px(96), UI.Star(), UI.Px(96));
        header.Margin = new Thickness(20, 6, 20, 0);
        header.Children.Add(headerClock.At(0, 0));
        header.Children.Add(tabBar.At(0, 1));
        header.Children.Add(headerBattery.At(0, 2));

        expandedLayer = UI.Rows(UI.Px(42), UI.Star());
        expandedLayer.HorizontalAlignment = HorizontalAlignment.Center;
        expandedLayer.VerticalAlignment = VerticalAlignment.Top;
        expandedLayer.Children.Add(header.At(0));
        expandedLayer.Children.Add(pageHost.At(1));
        expandedLayer.Opacity = 0;
        expandedLayer.IsHitTestVisible = false;

        var layers = new Grid();
        layers.Children.Add(collapsedLayer);
        layers.Children.Add(expandedLayer);

        island.Child = layers;
        island.Background = UI.Black;
        island.HorizontalAlignment = HorizontalAlignment.Center;
        island.VerticalAlignment = VerticalAlignment.Top;
        island.ClipToBounds = true;
        island.AllowDrop = true;
        island.Width = IdleSize.Width;
        island.Height = IdleSize.Height;
        island.CornerRadius = new CornerRadius(0, 0, 5, 5);

        var root = new Grid { Margin = new Thickness(0) };
        root.Children.Add(island);
        /// Gölge adanın kendisinde; açıkken altına yumuşak bir derinlik verir.
        island.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.0, Color = Colors.Black };
        Content = root;

        homePage = new HomePage(this);
        clipboardPage = new ClipboardPage(this);
        shelfPage = new ShelfPage(this);
        pages.AddRange(new PanelPage[]
        {
            homePage,
            new CalendarPage(this),
            clipboardPage,
            shelfPage,
            new DownloadsPage(this),
            new SystemPage(this),
            new NotesPage(this),
            new CalculatorPage(this),
            new SettingsPage(this),
        });
        foreach (var page in pages)
        {
            var p = page;
            var b = UI.Clickable(UI.Glyph(p.Glyph, 15), () => Select(p), padding: new Thickness(10, 6, 10, 6), tip: p.Name);
            b.Margin = new Thickness(2, 0, 2, 0);
            tabButtons.Add(b);
            tabBar.Children.Add(b);
        }
        Select(pages[Math.Clamp(Settings.Current.LastTab, 0, pages.Count - 1)], remember: false);
        ApplySize();

        island.MouseEnter += (_, _) => { if (!expanded) openTimer.Start(); };
        island.MouseLeave += (_, _) => openTimer.Stop();
        openTimer.Tick += (_, _) =>
        {
            openTimer.Stop();
            if (!expanded && CursorOverIsland(2)) { RememberForeground(); Expand(false); }
        };
        hoverPoll.Tick += (_, _) => PollHover();
        barTimer.Tick += (_, _) => DanceBars();
        slowTimer.Tick += (_, _) => SlowTick();
        slowTimer.Start();

        island.DragEnter += OnDragEnter;
        island.DragOver += OnDragOver;
        island.DragLeave += (_, _) => dragging = false;
        island.Drop += OnDrop;

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (expanded && keyboardOpened) Collapse(); };

        Media.Changed += OnMediaChanged;
        Battery.Changed += UpdateHeader;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(Position);
        SourceInitialized += (_, _) => Hook();
        Loaded += async (_, _) => await Media.StartAsync();

        UpdateHeader();
        OnMediaChanged();
    }

    void Position()
    {
        Left = (SystemParameters.PrimaryScreenWidth - WindowWidth) / 2;
        Top = 0;
    }

    // MARK: - Win32 bağlantıları

    void Hook()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        /// Alt+Tab'da görünmesin.
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        const uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
        if (!Native.RegisterHotKey(hwnd, HotkeyToggle, mods, 'N'))
            Program.Log(new Exception("Ctrl+Alt+N kısayolu başka bir uygulamada kayıtlı."));
        if (!Native.RegisterHotKey(hwnd, HotkeyClipboard, mods, 'P'))
            Program.Log(new Exception("Ctrl+Alt+P kısayolu başka bir uygulamada kayıtlı."));
        Native.AddClipboardFormatListener(hwnd);
    }

    public void Shutdown()
    {
        if (hwnd == IntPtr.Zero) return;
        Native.UnregisterHotKey(hwnd, HotkeyToggle);
        Native.UnregisterHotKey(hwnd, HotkeyClipboard);
        Native.RemoveClipboardFormatListener(hwnd);
    }

    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_HOTKEY:
                if (wParam.ToInt32() == HotkeyClipboard) OpenFromKeyboard(clipboardPage);
                else ToggleFromKeyboard();
                handled = true;
                break;
            case Native.WM_CLIPBOARDUPDATE:
                /// Pano sahibi işini bitirsin diye bir an sonra oku.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Clips.Capture));
                break;
        }
        return IntPtr.Zero;
    }

    // MARK: - Açma / kapama

    public void ToggleFromKeyboard()
    {
        if (expanded) Collapse();
        else OpenFromKeyboard(null);
    }

    public void OpenFromKeyboard(PanelPage? page)
    {
        if (page != null) Select(page);
        if (!expanded) RememberForeground();
        island.Visibility = Visibility.Visible;
        Expand(true);
        Activate();
        Focus();
    }

    void RememberForeground()
    {
        var fg = Native.GetForegroundWindow();
        if (fg != hwnd && fg != IntPtr.Zero) previous = fg;
    }

    void Expand(bool keyboard)
    {
        keyboardOpened |= keyboard;
        if (expanded) return;
        expanded = true;
        outsideTicks = 0;
        var size = PanelSize.Named(Settings.Current.Size);
        island.CornerRadius = new CornerRadius(0, 0, 28, 28);
        AnimateIsland(size.Width, size.Height, true);
        Fade(collapsedLayer, 0, 90, 0);
        Fade(expandedLayer, 1, 200, 70);
        island.Effect.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(250)));
        expandedLayer.IsHitTestVisible = true;
        barTimer.Stop();
        UpdateHeader();
        UpdateTint();
        current?.Show();
        hoverPoll.Start();
    }

    public void Collapse()
    {
        if (!expanded) return;
        expanded = false;
        keyboardOpened = false;
        hoverPoll.Stop();
        current?.Hide();
        expandedLayer.IsHitTestVisible = false;
        Fade(expandedLayer, 0, 100, 0);
        Fade(collapsedLayer, 1, 200, 140);
        island.Effect.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        island.Background = UI.Black;
        ShowCollapsedState();
        if (IsActive)
        {
            Keyboard.ClearFocus();
            /// Odak, ada açılmadan önce öndeki uygulamaya dönsün.
            if (previous != IntPtr.Zero && Native.IsWindow(previous)) Native.SetForegroundWindow(previous);
        }
    }

    void ShowCollapsedState()
    {
        bool live = Settings.Current.ShowLiveActivity && Media.HasMedia && Media.IsPlaying;
        var s = live ? LiveSize : IdleSize;
        island.CornerRadius = new CornerRadius(0, 0, live ? 15 : 5, live ? 15 : 5);
        AnimateIsland(s.Width, s.Height, false);
        liveArt.Visibility = bars[0].Visibility = live ? Visibility.Visible : Visibility.Hidden;
        foreach (var b in bars) b.Visibility = liveArt.Visibility;
        if (live) barTimer.Start(); else barTimer.Stop();
    }

    /// Ayar değişince kapalı adayı hemen güncelle.
    public void RefreshCollapsed()
    {
        if (!expanded) ShowCollapsedState();
    }

    void AnimateIsland(double w, double h, bool opening)
    {
        var duration = TimeSpan.FromMilliseconds(opening ? 420 : 300);
        IEasingFunction ease = opening
            ? new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        island.BeginAnimation(WidthProperty, new DoubleAnimation(w, duration) { EasingFunction = ease });
        island.BeginAnimation(HeightProperty, new DoubleAnimation(h, duration) { EasingFunction = ease });
    }

    static void Fade(UIElement e, double to, int ms, int delay) =>
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay) });

    public void ApplySize()
    {
        var size = PanelSize.Named(Settings.Current.Size);
        expandedLayer.Width = size.Width;
        expandedLayer.Height = size.Height;
        if (expanded) AnimateIsland(size.Width, size.Height, true);
    }

    bool CursorOverIsland(double margin)
    {
        if (!island.IsVisible || !Native.GetCursorPos(out var p)) return false;
        var a = island.PointToScreen(new Point(0, 0));
        var b = island.PointToScreen(new Point(island.ActualWidth, island.ActualHeight));
        return p.X >= a.X - margin && p.X <= b.X + margin && p.Y >= a.Y - margin && p.Y <= b.Y + margin;
    }

    /// Fareyle açıldıysa imleç adadan çıkınca kapanır; klavyeyle açıldıysa Esc'e ya da başka yere tıklanana dek açık kalır.
    void PollHover()
    {
        if (!expanded || keyboardOpened || dragging) { outsideTicks = 0; return; }
        if (CursorOverIsland(14)) outsideTicks = 0;
        else if (++outsideTicks >= 3) Collapse();
    }

    void SlowTick()
    {
        headerClock.Text = DateTime.Now.ToString("HH:mm", PanelPage.Tr);
        /// Tam ekran video ya da oyunda ada görünmesin.
        if (!expanded)
            island.Visibility = Settings.Current.HideInFullscreen && Native.ForegroundIsFullscreen(hwnd) ? Visibility.Hidden : Visibility.Visible;
    }

    // MARK: - Sekmeler

    void Select(PanelPage page, bool remember = true)
    {
        if (current == page) return;
        if (expanded) current?.Hide();
        current = page;
        pageHost.Child = page.View;
        for (int i = 0; i < pages.Count; i++)
        {
            bool on = pages[i] == page;
            tabButtons[i].Tag = on ? UI.Selected : null;
            tabButtons[i].Background = on ? UI.Selected : Brushes.Transparent;
        }
        if (expanded)
        {
            page.Show();
            page.View.Opacity = 0;
            page.View.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        }
        UpdateTint();
        if (remember)
        {
            Settings.Current.LastTab = pages.IndexOf(page);
            Settings.Current.Save();
        }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (!expanded) return;
        bool inText = Keyboard.FocusedElement is TextBox;
        if (e.Key == Key.Escape)
        {
            if (inText) { Keyboard.ClearFocus(); Focus(); }
            else Collapse();
            e.Handled = true;
            return;
        }
        if (inText) return;
        int index = current == null ? 0 : pages.IndexOf(current);
        if (e.Key == Key.Right || e.Key == Key.Tab) { Select(pages[(index + 1) % pages.Count]); e.Handled = true; }
        else if (e.Key == Key.Left) { Select(pages[(index + pages.Count - 1) % pages.Count]); e.Handled = true; }
        else if (e.Key >= Key.D1 && e.Key <= Key.D9 && e.Key - Key.D1 < pages.Count) { Select(pages[e.Key - Key.D1]); e.Handled = true; }
        else if (e.Key == Key.Space && current == homePage) { Media.PlayPause(); e.Handled = true; }
    }

    // MARK: - Medya

    void OnMediaChanged()
    {
        var art = Media.Artwork;
        liveArt.Background = art == null ? UI.Card : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        barBrush.Color = HomePage.Lighten(Media.Accent);
        if (!expanded) ShowCollapsedState();
        UpdateTint();
    }

    void DanceBars()
    {
        foreach (var b in bars)
        {
            var h = 4 + random.NextDouble() * 14;
            b.BeginAnimation(HeightProperty, new DoubleAnimation(h, TimeSpan.FromMilliseconds(160)) { EasingFunction = new SineEase() });
        }
    }

    /// Ana sayfada müzik varken ada kapak rengine bürünür.
    void UpdateTint()
    {
        if (!expanded) return;
        if (current == homePage && Media.HasMedia)
        {
            var c = Media.Accent;
            var dark = Color.FromRgb((byte)(c.R * 0.32), (byte)(c.G * 0.32), (byte)(c.B * 0.32));
            island.Background = new LinearGradientBrush(Colors.Black, dark, 90);
        }
        else island.Background = UI.Black;
    }

    void UpdateHeader()
    {
        headerClock.Text = DateTime.Now.ToString("HH:mm", PanelPage.Tr);
        headerBattery.Content = Battery.HasBattery ? UI.Battery(Battery.Percent, Battery.Charging) : null;
    }

    // MARK: - Pano ve sürükle-bırak

    /// Kart tıklanınca: panoya koy, adayı kapat, odak önceki uygulamaya dönünce Ctrl+V gönder.
    public void Paste(ClipboardStore.Item item)
    {
        if (!Clips.Restore(item)) return;
        bool wasActive = IsActive;
        Collapse();
        if (!wasActive || previous == IntPtr.Zero) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        t.Tick += (_, _) => { t.Stop(); Native.SendPaste(); };
        t.Start();
    }

    public void DragOut(DependencyObject source, string[] paths)
    {
        dragging = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { Program.Log(ex); }
        finally
        {
            dragging = false;
            Shelf.Prune();
        }
    }

    void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        dragging = true;
        if (!expanded) { RememberForeground(); Expand(false); }
        Select(shelfPage);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
        if (files) dragging = true;
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        dragging = false;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            Shelf.Add(files);
            Select(shelfPage);
        }
        e.Handled = true;
    }
}
