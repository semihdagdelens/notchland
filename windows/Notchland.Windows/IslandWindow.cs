using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public DualSources Dual { get; }
    public BatteryService Battery { get; } = new();
    public WeatherService Weather { get; } = new();
    public ClipboardStore Clips { get; } = new();
    public ShelfStore Shelf { get; } = new();
    public SystemStats Stats { get; } = new();
    public NotesStore Notes { get; } = new();
    public ConversionHistory History { get; } = new();
    public FormatWheel? Wheel { get; private set; }
    public HotkeyManager? Hotkeys { get; private set; }

    const double WindowWidth = 960, WindowHeight = 420;
    /// Boşta ince bir çizgi: büyütülmüş tarayıcıların sekmelerini örtmesin.
    static readonly Size IdleSize = new(160, 7), LiveSize = new(290, 32), DualSize = new(310, 36), NoticeSize = new(400, 58);

    readonly Border island = new();
    readonly Grid collapsedLayer = new(), liveLayer = new(), noticeLayer, expandedLayer;
    readonly Border pageHost = new() { Margin = new Thickness(18, 6, 18, 16) };
    readonly Canvas navOverlay = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Grid dropZones;
    readonly Border shelfZone, wheelZone;
    readonly StackPanel tabBar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock headerClock = UI.Text("", 13, UI.Fg, FontWeights.SemiBold);
    readonly ContentControl headerBattery = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly Border liveArt = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0) };
    /// İki kaynak (Spotify + tarayıcı) çalarken kapalı adanın iki yanındaki kapak halkaları.
    readonly Grid dualLayer = new();
    readonly Border dualLeft = new() { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), BorderBrush = UI.Red, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 0) };
    readonly Border dualRight = new() { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), BorderBrush = UI.Green, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
    readonly Border[] bars = new Border[4];
    readonly SolidColorBrush barBrush = new(Color.FromRgb(0x5A, 0xC8, 0xFA));
    readonly TextBlock noticeGlyph = UI.Glyph("", 16, UI.Green);
    readonly TextBlock noticeTitle = UI.Text("", 13, UI.Fg, FontWeights.SemiBold);
    readonly TextBlock noticeBody = UI.Text("", 11, UI.Dim);

    readonly List<PanelPage> allPages = new();
    readonly List<PanelPage> pages = new();
    readonly Dictionary<PanelPage, Border> tabButtons = new();
    readonly HomePage homePage;
    readonly ShortcutsPage shortcutsPage;
    readonly KeyNavigator navigator;
    readonly Border shortcutsButton;
    PanelPage? current;
    PanelPage? lastRealPage;

    bool expanded, keyboardOpened, dragging, outgoingDrag, noticeShowing;
    string? noticePath;
    int outsideTicks;
    IntPtr hwnd, previous;
    /// Ayarlar'da kısayol kaydedilirken bir sonraki tuş birleşimi buraya gider.
    Action<(int Vk, int Mods)>? recorder;

    readonly DispatcherTimer openTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
    readonly DispatcherTimer hoverPoll = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly DispatcherTimer barTimer = new() { Interval = TimeSpan.FromMilliseconds(170) };
    readonly DispatcherTimer slowTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer noticeTimer = new();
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
        Dual = new DualSources(Dispatcher);

        // Kapalıyken: canlı etkinlik (kapak + ses dalgası) ya da bildirim.
        var barRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i] = new Border { Width = 3, Height = 4, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(1.5, 0, 1.5, 0), Background = barBrush, VerticalAlignment = VerticalAlignment.Center };
            barRow.Children.Add(bars[i]);
        }
        dualLayer.Children.Add(dualLeft);
        dualLayer.Children.Add(dualRight);
        dualLayer.Visibility = Visibility.Hidden;
        liveLayer.Children.Add(liveArt);
        liveLayer.Children.Add(barRow);

        var noticeText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        noticeText.Children.Add(noticeTitle);
        noticeText.Children.Add(noticeBody);
        noticeLayer = UI.Columns(UI.Auto, UI.Star());
        noticeLayer.Margin = new Thickness(18, 6, 18, 4);
        noticeLayer.Children.Add(noticeGlyph.At(0, 0));
        noticeLayer.Children.Add(noticeText.At(0, 1));
        noticeLayer.Visibility = Visibility.Collapsed;

        collapsedLayer.Children.Add(liveLayer);
        collapsedLayer.Children.Add(dualLayer);
        collapsedLayer.Children.Add(noticeLayer);

        // Açıkken: üstte saat, sekmeler, pil; altta sayfa.
        var header = UI.Columns(UI.Px(110), UI.Star(), UI.Px(110));
        header.Margin = new Thickness(20, 6, 20, 0);
        header.Children.Add(headerClock.At(0, 0));
        header.Children.Add(tabBar.At(0, 1));
        /// Mac'teki gibi pilin yanında kısayol tablosunun düğmesi.
        shortcutsButton = UI.Clickable(UI.Glyph("\uE765", 15), () => { if (current == shortcutsPage) Select(lastRealPage ?? pages[0]); else Select(shortcutsPage!); },
            padding: new Thickness(9, 6, 9, 6), tip: "Kısayollar");
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(shortcutsButton);
        right.Children.Add(new Border { Width = 8 });
        right.Children.Add(headerBattery);
        header.Children.Add(right.At(0, 2));

        // Dosya sürüklenince sayfanın üstünde iki bırakma alanı: raf ve format çarkı.
        shelfZone = Zone(UI.G.Folder, "Rafa ekle", "Dosyalar burada bekler");
        wheelZone = Zone("", "Format çarkı", "Dönüştür ya da düzenle");
        dropZones = UI.Columns(UI.Star(), UI.Px(10), UI.Star());
        dropZones.Margin = pageHost.Margin;
        dropZones.Children.Add(shelfZone.At(0, 0));
        dropZones.Children.Add(wheelZone.At(0, 2));
        dropZones.Visibility = Visibility.Collapsed;
        dropZones.IsHitTestVisible = false;

        expandedLayer = UI.Rows(UI.Px(42), UI.Star());
        expandedLayer.HorizontalAlignment = HorizontalAlignment.Center;
        expandedLayer.VerticalAlignment = VerticalAlignment.Top;
        expandedLayer.Children.Add(header.At(0));
        expandedLayer.Children.Add(pageHost.At(1));
        expandedLayer.Children.Add(navOverlay.At(1));
        expandedLayer.Children.Add(dropZones.At(1));
        expandedLayer.Opacity = 0;
        expandedLayer.IsHitTestVisible = false;
        navigator = new KeyNavigator(pageHost, navOverlay);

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
        /// Gölge adanın kendisinde; açıkken altına yumuşak bir derinlik verir.
        island.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.0, Color = Colors.Black };

        var root = new Grid();
        root.Children.Add(island);
        Content = root;

        homePage = new HomePage(this);
        shortcutsPage = new ShortcutsPage(this);
        allPages.AddRange(new PanelPage[]
        {
            homePage,
            new CalendarPage(this),
            new ClipboardPage(this),
            new ShelfPage(this),
            new DownloadsPage(this),
            new SystemPage(this),
            new NotesPage(this),
            new CalculatorPage(this),
            new SettingsPage(this),
        });
        RebuildTabs();
        var last = pages.FirstOrDefault(p => p.Id == Settings.Current.LastPage) ?? pages[0];
        Select(last, remember: false);
        ApplySize();

        Wheel = new FormatWheel(this);

        island.MouseEnter += (_, _) => { if (!expanded && !noticeShowing) openTimer.Start(); };
        island.MouseLeave += (_, _) => openTimer.Stop();
        island.MouseMove += (_, _) => { if (expanded && navigator.HasSelection && !keyboardOpened) navigator.Reset(); };
        island.MouseLeftButtonUp += (_, e) =>
        {
            /// Kapalı adadaki bildirime tıklamak sonucu Explorer'da gösterir.
            if (expanded || !noticeShowing) return;
            if (noticePath != null) Reveal(noticePath);
            HideNotice();
            e.Handled = true;
        };
        openTimer.Tick += (_, _) =>
        {
            openTimer.Stop();
            if (!expanded && CursorOverIsland(2))
            {
                RememberForeground();
                Expand(false);
                // Fareyle açılınca da klavye (↓ ↑ ← → Enter) çalışsın diye pencere öne alınır; kapanınca odak öndeki uygulamaya döner.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!expanded || dragging || outgoingDrag) return;
                    var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    if (handle != IntPtr.Zero) Native.ForceForeground(handle);
                    Focus();
                }));
            }
        };
        hoverPoll.Tick += (_, _) => PollHover();
        barTimer.Tick += (_, _) => DanceBars();
        slowTimer.Tick += (_, _) => SlowTick();
        slowTimer.Start();
        noticeTimer.Tick += (_, _) => HideNotice();

        island.DragEnter += OnDragEnter;
        island.DragOver += OnDragOver;
        island.DragLeave += (_, _) => { dragging = false; HighlightZone(null); };
        island.Drop += OnDrop;

        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) =>
        {
            if (!expanded || recorder != null || Keyboard.FocusedElement is TextBox) return;
            if (current?.HandleText(e.Text) == true) e.Handled = true;
        };
        Deactivated += (_, _) =>
        {
            if (recorder != null) StopRecording();
            if (expanded && keyboardOpened) Collapse();
        };

        Media.Changed += OnMediaChanged;
        Dual.Changed += OnDualChanged;
        Battery.Changed += UpdateHeader;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(Position);
        SourceInitialized += (_, _) => Hook();
        Loaded += async (_, _) => { Updater.Start(this); await Media.StartAsync(); await Dual.StartAsync(); };

        UpdateHeader();
        OnMediaChanged();
    }

    static Border Zone(string glyph, string title, string sub)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(UI.Glyph(glyph, 26));
        var t = UI.Text(title, 14, UI.Fg, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 8, 0, 2);
        s.Children.Add(t);
        var st = UI.Text(sub, 11, UI.Dim);
        st.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(st);
        return new Border
        {
            Background = UI.Brush(0xF0141414),
            BorderBrush = UI.Faint,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(16),
            Child = s,
        };
    }

    void Position()
    {
        Left = (SystemParameters.PrimaryScreenWidth - WindowWidth) / 2;
        Top = 0;
    }

    /// Fiziksel ekran pikselini WPF birimine çevirir (çark imlecin altında açılsın).
    public Point ToDip(int x, int y)
    {
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget.TransformFromDevice.Transform(new Point(x, y)) ?? new Point(x, y);
    }

    // MARK: - Win32 bağlantıları

    void Hook()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        /// Alt+Tab'da görünmesin.
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        Hotkeys = new HotkeyManager(hwnd);
        Hotkeys.Register();
        Native.AddClipboardFormatListener(hwnd);
    }

    public void Shutdown()
    {
        Wheel.Shutdown();
        if (hwnd == IntPtr.Zero) return;
        Hotkeys?.Unregister();
        Native.RemoveClipboardFormatListener(hwnd);
    }

    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_HOTKEY:
                if (HotkeyManager.FromId(wParam.ToInt32()) is AppShortcut s) RunShortcut(s);
                handled = true;
                break;
            case Native.WM_CLIPBOARDUPDATE:
                /// Pano sahibi işini bitirsin diye bir an sonra oku.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Clips.Capture));
                break;
        }
        return IntPtr.Zero;
    }

    void RunShortcut(AppShortcut s)
    {
        switch (s)
        {
            case AppShortcut.Toggle: ToggleFromKeyboard(); return;
            case AppShortcut.FormatWheel: Wheel.OpenFromHotkey(); return;
        }
        if (s.PageId() is not string id) return;
        /// Açık sekmenin kısayolu adayı kapatır; başka sekmeninki ona geçer.
        if (expanded && current?.Id == id) { Collapse(); return; }
        var page = id == "shortcuts" ? shortcutsPage : allPages.FirstOrDefault(p => p.Id == id);
        if (page == null) return;
        if (!IsPageVisible(id) && page != shortcutsPage)
        {
            Notify($"{page.Name} sekmesi gizli", "Ayarlar › Sekmeler'den açabilirsin", error: true);
            return;
        }
        OpenFromKeyboard(page);
    }

    // MARK: - Kısayol kaydetme

    /// Ayarlar'daki kısayol kutusu: Windows kayıtlı birleşimleri pencereye ulaştırmadığından kayıt süresince hepsi bırakılır.
    public void RecordShortcut(Action<(int Vk, int Mods)> onCombo)
    {
        Hotkeys?.Unregister();
        recorder = onCombo;
        Activate();
        Focus();
    }

    public void StopRecording()
    {
        recorder = null;
        Hotkeys?.Register();
    }

    public bool IsRecording => recorder != null;

    public bool IsExpanded => expanded;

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

    public void ShowPage(string id)
    {
        var page = allPages.FirstOrDefault(p => p.Id == id);
        if (page != null) Select(page);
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
        HideNotice(animate: false);
        var size = PanelSize.Named(Settings.Current.Size);
        island.CornerRadius = new CornerRadius(0, 0, 28, 28);
        AnimateIsland(size.Width, size.Height, true);
        Fade(collapsedLayer, 0, 90, 0);
        Fade(expandedLayer, 1, 200, 70);
        island.Effect.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(250)));
        expandedLayer.IsHitTestVisible = true;
        barTimer.Stop();
        navigator.Reset();
        UpdateHeader();
        UpdateTint();
        current?.Show();
        hoverPoll.Start();
    }

    public void Collapse()
    {
        if (!expanded) return;
        if (recorder != null) StopRecording();
        expanded = false;
        keyboardOpened = false;
        hoverPoll.Stop();
        current?.Hide();
        navigator.Reset();
        dropZones.Visibility = Visibility.Collapsed;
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
        bool dualPills = !noticeShowing && Settings.Current.ShowLiveActivity && Dual.IsDual && Dual.AnyPlaying;
        bool live = !noticeShowing && !dualPills && Settings.Current.ShowLiveActivity && Media.HasMedia && Media.IsPlaying;
        var s = noticeShowing ? NoticeSize : dualPills ? DualSize : live ? LiveSize : IdleSize;
        double r = noticeShowing ? 22 : dualPills || live ? 15 : 5;
        island.CornerRadius = new CornerRadius(0, 0, r, r);
        AnimateIsland(s.Width, s.Height, noticeShowing);
        liveLayer.Visibility = live ? Visibility.Visible : Visibility.Hidden;
        dualLayer.Visibility = dualPills ? Visibility.Visible : Visibility.Hidden;
        noticeLayer.Visibility = noticeShowing ? Visibility.Visible : Visibility.Collapsed;
        island.Cursor = noticeShowing && noticePath != null ? Cursors.Hand : null;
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
        if (!expanded || keyboardOpened || dragging || outgoingDrag) { outsideTicks = 0; return; }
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

    // MARK: - Bildirim

    /// Kapalı adada kısa bir bildirim (dönüştürme sonucu, hata). Tıklanınca `reveal` dosyası Explorer'da gösterilir.
    public void Notify(string title, string body, string? reveal = null, double seconds = 4, bool error = false)
    {
        noticeTitle.Text = title;
        noticeBody.Text = body;
        noticePath = reveal;
        noticeGlyph.Text = error ? "" : reveal != null ? "" : "";
        noticeGlyph.Foreground = error ? UI.Red : reveal != null ? UI.Green : UI.Accent;
        bool wasShowing = noticeShowing;
        noticeShowing = true;
        noticeTimer.Stop();
        noticeTimer.Interval = TimeSpan.FromSeconds(seconds);
        noticeTimer.Start();
        if (expanded) return;
        island.Visibility = Visibility.Visible;
        if (!wasShowing) ShowCollapsedState();
    }

    void HideNotice(bool animate = true)
    {
        noticeTimer.Stop();
        if (!noticeShowing) return;
        noticeShowing = false;
        noticePath = null;
        if (!expanded && animate) ShowCollapsedState();
        noticeLayer.Visibility = Visibility.Collapsed;
    }

    static void Reveal(string path)
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\""); }
        catch (Exception ex) { Program.Log(ex); }
    }

    // MARK: - Sekmeler

    public bool IsPageVisible(string id) => pages.Any(p => p.Id == id);

    /// Ayarlar'daki sıra ve gizlenenlere göre sekme çubuğunu yeniden kurar. Ayarlar sekmesi gizlenemez.
    public void RebuildTabs()
    {
        var order = Settings.Current.TabOrder;
        var ordered = allPages.OrderBy(p => order.IndexOf(p.Id) is var i && i >= 0 ? i : 100 + allPages.IndexOf(p)).ToList();
        pages.Clear();
        pages.AddRange(ordered.Where(p => p.Id == "settings" || !Settings.Current.HiddenTabs.Contains(p.Id)));
        tabBar.Children.Clear();
        tabButtons.Clear();
        foreach (var page in pages)
        {
            var p = page;
            var b = UI.Clickable(UI.Glyph(p.Glyph, 15), () => Select(p), padding: new Thickness(10, 6, 10, 6), tip: p.Name);
            b.Margin = new Thickness(2, 0, 2, 0);
            tabButtons[p] = b;
            tabBar.Children.Add(b);
        }
        if (current != null && current != shortcutsPage && !pages.Contains(current)) Select(pages[0]);
        else PaintTabs();
    }

    /// Sayfaların tam listesi (Ayarlar › Sekmeler için), Ayarlar'daki sıraya göre.
    public IReadOnlyList<PanelPage> OrderedPages()
    {
        var order = Settings.Current.TabOrder;
        return allPages.OrderBy(p => order.IndexOf(p.Id) is var i && i >= 0 ? i : 100 + allPages.IndexOf(p)).ToList();
    }

    void PaintTabs()
    {
        foreach (var (page, b) in tabButtons.Append(new(shortcutsPage, shortcutsButton)))
        {
            bool on = page == current;
            b.Tag = on ? UI.Selected : null;
            b.Background = on ? UI.Selected : Brushes.Transparent;
        }
    }

    void Select(PanelPage page, bool remember = true)
    {
        if (current == page) return;
        if (expanded) current?.Hide();
        current = page;
        navigator.Reset();
        pageHost.Child = page.View;
        if (page != shortcutsPage) lastRealPage = page;
        PaintTabs();
        if (expanded)
        {
            page.Show();
            page.View.Opacity = 0;
            page.View.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        }
        UpdateTint();
        if (remember && page != shortcutsPage)
        {
            Settings.Current.LastPage = page.Id;
            Settings.Current.Save();
        }
    }

    void SelectRelative(int delta)
    {
        int index = current == null ? -1 : pages.IndexOf(current);
        if (index < 0) index = delta > 0 ? -1 : 0;
        Select(pages[((index + delta) % pages.Count + pages.Count) % pages.Count]);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (recorder != null)
        {
            e.Handled = true;
            if (key == Key.Escape) { var cancel = recorder; StopRecording(); cancel((0, 0)); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            int mods = 0;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= (int)Native.MOD_CONTROL;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= (int)Native.MOD_ALT;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 0x4;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= 0x8;
            /// Değiştiricisiz tuş genel kısayol olamaz; yazarken her yerde tetiklenirdi.
            if ((mods & ~0x4) == 0) return;
            var callback = recorder;
            StopRecording();
            callback((KeyInterop.VirtualKeyFromKey(key), mods));
            return;
        }

        if (!expanded) return;
        bool inText = Keyboard.FocusedElement is TextBox;
        if (key == Key.Escape)
        {
            if (inText) { Keyboard.ClearFocus(); Focus(); }
            else if (navigator.HasSelection) navigator.Reset();
            else if (current?.HandleKey(Key.Escape) != true) Collapse();
            e.Handled = true;
            return;
        }
        if (inText) return;
        /// Sayfanın kendi tuşları önce (hesap makinesinde Enter "=", Sil geri alır); klavyeyle bir düğme seçiliyse o çalışır.
        if (!navigator.HasSelection && current?.HandleKey(key) == true) { e.Handled = true; return; }
        switch (key)
        {
            case Key.Down or Key.Up:
                navigator.Move(key);
                e.Handled = true;
                return;
            case Key.Left or Key.Right when Keyboard.Modifiers == ModifierKeys.Shift && current == homePage && Media.HasMedia:
                Media.SeekBy(key == Key.Right ? 10 : -10);
                e.Handled = true;
                return;
            case Key.Left or Key.Right:
                if (!navigator.HasSelection || !navigator.Move(key))
                {
                    /// Satırın ucunda (ya da seçim yokken) sekme değişir.
                    bool had = navigator.HasSelection;
                    SelectRelative(key == Key.Right ? 1 : -1);
                    if (had) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => navigator.Move(Key.Down)));
                }
                e.Handled = true;
                return;
            case Key.Tab:
                SelectRelative(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                e.Handled = true;
                return;
            case Key.Enter:
                e.Handled = navigator.Activate();
                return;
            case Key.Delete or Key.Back:
                e.Handled = navigator.Delete();
                return;
            case Key.Space when !navigator.HasSelection && current == homePage:
                Media.PlayPause();
                e.Handled = true;
                return;
            case Key.Space:
                e.Handled = navigator.Activate();
                return;
        }
        if (current?.CapturesTyping != true && key >= Key.D1 && key <= Key.D9 && key - Key.D1 < pages.Count && Keyboard.Modifiers == ModifierKeys.None)
        {
            Select(pages[key - Key.D1]);
            e.Handled = true;
        }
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

    /// Tarayıcıda çalan videoyu (başlığıyla bulunan pencerenin adresinden) MP3/MP4 olarak indirir.
    public async void DownloadVideo(string title, FileFormat format)
    {
        if (ExternalTool.YtDlp == null) { Notify("yt-dlp kurulu değil", "winget install yt-dlp.yt-dlp", error: true); return; }
        var link = await BrowserLink.VideoUrlAsync(title);
        if (link == null)
        {
            Notify("Video bağlantısı bulunamadı", "Video, tarayıcıda öndeki sekmede açık olmalı", error: true);
            return;
        }
        Wheel.Download(link, format);
    }

    void OnDualChanged()
    {
        static Brush Cover(DualSources.Source? s) => s?.Art == null ? UI.Card : new ImageBrush(s.Art) { Stretch = Stretch.UniformToFill };
        dualLeft.Background = Cover(Dual.Browser);
        dualRight.Background = Cover(Dual.Spotify);
        dualLeft.Opacity = Dual.Browser?.IsPlaying == true ? 1 : 0.55;
        dualRight.Opacity = Dual.Spotify?.IsPlaying == true ? 1 : 0.55;
        if (!expanded) ShowCollapsedState();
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
        outgoingDrag = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { Program.Log(ex); }
        finally
        {
            outgoingDrag = false;
            Shelf.Prune();
        }
    }

    /// Adanın kendi kartlarından çıkan sürükleme bırakma alanlarını açmaz.
    bool AcceptsDrop(DragEventArgs e) => !outgoingDrag && e.Data.GetDataPresent(DataFormats.FileDrop);

    void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!AcceptsDrop(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        dragging = true;
        if (!expanded) { RememberForeground(); Expand(false); }
        dropZones.Visibility = Visibility.Visible;
        OnDragOver(sender, e);
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (!AcceptsDrop(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        dragging = true;
        dropZones.Visibility = Visibility.Visible;
        HighlightZone(ZoneAt(e));
        var allowed = e.AllowedEffects;
        e.Effects = allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : allowed & (DragDropEffects.Link | DragDropEffects.Move);
        e.Handled = true;
    }

    Border? ZoneAt(DragEventArgs e)
    {
        var p = e.GetPosition(dropZones);
        if (p.Y < -50) return null;
        return p.X < dropZones.ActualWidth / 2 ? shelfZone : wheelZone;
    }

    void HighlightZone(Border? zone)
    {
        foreach (var z in new[] { shelfZone, wheelZone })
        {
            bool on = z == zone;
            z.BorderBrush = on ? UI.Fg : UI.Faint;
            z.Background = on ? UI.Brush(0xF0262626) : UI.Brush(0xF0141414);
        }
        if (zone == null && !dragging) dropZones.Visibility = Visibility.Collapsed;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        dragging = false;
        e.Handled = true;
        var zone = ZoneAt(e);
        dropZones.Visibility = Visibility.Collapsed;
        HighlightZone(null);
        if (!AcceptsDrop(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        if (zone == wheelZone)
        {
            /// OLE bırakma işlemi bitmeden pencere açılmasın.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Wheel.Open(files, dragging: false)));
        }
        else
        {
            Shelf.Add(files);
            ShowPage("shelf");
        }
    }
}
