using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Notchland;

/// Raf ve İndirilenler'in ortak dosya kartı: çift tık açar, sürükleyince dosyanın kendisi taşınır.
static class FileCards
{
    public static FrameworkElement Make(string path, IslandWindow w, Action? onRemove)
    {
        bool isDir = Directory.Exists(path);
        var name = new TextBlock
        {
            Text = isDir ? new DirectoryInfo(path).Name : Path.GetFileName(path),
            FontSize = 11,
            Foreground = UI.Fg,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            MaxHeight = 30,
            Margin = new Thickness(0, 6, 0, 0),
        };
        var icon = new Image { Source = FileIcons.Get(path), Width = 44, Height = 44, Stretch = System.Windows.Media.Stretch.Uniform };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(name);

        var grid = new Grid();
        grid.Children.Add(stack);
        Border? remove = null;
        if (onRemove != null)
        {
            remove = UI.IconButton(UI.G.Close, onRemove, 8, "Raftan kaldır", UI.Dim);
            remove.Padding = new Thickness(4);
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Visibility = Visibility.Hidden;
            grid.Children.Add(remove);
        }

        var card = new Border
        {
            Width = 96,
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 6, 0),
            CornerRadius = new CornerRadius(10),
            Background = System.Windows.Media.Brushes.Transparent,
            Child = grid,
            ToolTip = path,
            Cursor = Cursors.Hand,
        };
        card.MouseEnter += (_, _) => { card.Background = UI.Card; if (remove != null) remove.Visibility = Visibility.Visible; };
        card.MouseLeave += (_, _) => { card.Background = System.Windows.Media.Brushes.Transparent; if (remove != null) remove.Visibility = Visibility.Hidden; };

        Point? down = null;
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { UI.Open(path); e.Handled = true; down = null; return; }
            down = e.GetPosition(card);
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(card);
            if (Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) < 6) return;
            down = null;
            w.DragOut(card, new[] { path });
        };
        card.PreviewMouseLeftButtonUp += (_, _) => down = null;
        return KeyNav.Stop(card, () => UI.Open(path), onRemove);
    }

    /// Sürüklemeyi başlatan tutamak (ör. "Hepsini sürükle").
    public static Border DragHandle(string text, IslandWindow w, Func<string[]> paths)
    {
        var pill = UI.Pill(text, () => { }, UI.G.Document);
        pill.ToolTip = "Basılı tutup bir klasöre ya da uygulamaya sürükle";
        pill.Cursor = Cursors.SizeAll;
        Point? down = null;
        pill.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(pill);
        pill.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(pill);
            if (Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) < 6) return;
            down = null;
            var all = paths();
            if (all.Length > 0) w.DragOut(pill, all);
        };
        pill.PreviewMouseLeftButtonUp += (_, _) => down = null;
        return pill;
    }

    public static FrameworkElement Empty(string glyph, string text, string? sub = null)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(UI.Glyph(glyph, 28, UI.Faint));
        var t = UI.Text(text, 13, UI.Dim);
        t.Margin = new Thickness(0, 10, 0, 2);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        if (sub != null)
        {
            var st = UI.Text(sub, 11, UI.Faint);
            st.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(st);
        }
        return s;
    }
}

/// Geçici raf: adaya sürüklenen dosyalar burada bekler.
sealed class ShelfPage : PanelPage
{
    readonly Grid root;
    readonly StackPanel list = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock count = UI.Text("", 12, UI.Dim);
    readonly FrameworkElement empty, actions;

    public override string Id => "shelf";
    public override string Name => "Raf";
    public override string Glyph => UI.G.Folder;
    public override FrameworkElement View => root;

    public ShelfPage(IslandWindow w) : base(w)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(FileCards.DragHandle("Hepsini sürükle", w, () => W.Shelf.Paths.ToArray()));
        buttons.Children.Add(new Border { Width = 6 });
        buttons.Children.Add(UI.Pill("Temizle", () => W.Shelf.Clear(), UI.G.Delete));
        actions = buttons;

        var header = UI.Columns(UI.Star(), UI.Auto);
        header.Children.Add(count.At(0, 0));
        header.Children.Add(actions.At(0, 1));

        empty = new Border
        {
            BorderBrush = UI.Faint,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Child = FileCards.Empty(UI.G.Folder, "Dosyaları buraya sürükle", "Ekranın üst ortasına bırakman yeterli; dosyalar kopyalanmaz"),
        };

        var body = new Grid();
        body.Children.Add(UI.HScroll(list));
        body.Children.Add(empty);

        root = UI.Rows(UI.Auto, UI.Px(8), UI.Star());
        root.Children.Add(header.At(0));
        root.Children.Add(body.At(2));

        W.Shelf.Changed += () => { if (IsShown) Build(); };
        Build();
    }

    protected override void OnShown()
    {
        W.Shelf.Prune();
        Build();
    }

    void Build()
    {
        var paths = W.Shelf.Paths;
        count.Text = paths.Count == 0 ? "Raf" : $"{paths.Count} öğe";
        empty.Visibility = paths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        actions.Visibility = paths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        list.Children.Clear();
        foreach (var p in paths.ToList()) list.Children.Add(FileCards.Make(p, W, () => W.Shelf.Remove(p)));
    }
}

/// İndirilenler klasöründeki son dosyalar.
sealed class DownloadsPage : PanelPage
{
    static readonly HashSet<string> Partial = new(StringComparer.OrdinalIgnoreCase) { ".crdownload", ".part", ".tmp", ".partial", ".download" };

    readonly Grid root;
    readonly StackPanel list = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel modes = new() { Orientation = Orientation.Horizontal };
    readonly ContentControl empty = new();
    readonly string folder = Native.DownloadsFolder();
    /// Çarkla üretilen dosyalar ayrı listede: "Dönüştürülenler".
    bool showsConversions;
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(600) };
    FileSystemWatcher? watcher;

    public override string Id => "downloads";
    public override string Name => "İndirilenler";
    public override string Glyph => UI.G.Download;
    public override FrameworkElement View => root;

    public DownloadsPage(IslandWindow w) : base(w)
    {
        var header = UI.Columns(UI.Star(), UI.Auto);
        header.Children.Add(modes.At(0, 0));
        header.Children.Add(UI.Pill("Klasörü aç", () => UI.Open(folder), UI.G.OpenFolder).At(0, 1));

        var body = new Grid();
        body.Children.Add(UI.HScroll(list));
        body.Children.Add(empty);

        root = UI.Rows(UI.Auto, UI.Px(8), UI.Star());
        root.Children.Add(header.At(0));
        root.Children.Add(body.At(2));

        debounce.Tick += (_, _) => { debounce.Stop(); if (IsShown) Build(); };
        W.History.Changed += () => { if (IsShown) Build(); };
    }

    void BuildModes()
    {
        modes.Children.Clear();
        foreach (var (title, conv) in new[] { ("İndirilenler", false), ("Dönüştürülenler", true) })
        {
            bool on = showsConversions == conv;
            var b = UI.Clickable(UI.Text(title, 12, on ? UI.Black : UI.Dim, on ? FontWeights.SemiBold : FontWeights.Normal),
                () => { showsConversions = conv; Build(); }, on ? UI.Fg : UI.Card, 10, new Thickness(10, 4, 10, 4));
            if (on) b.Tag = UI.Fg;
            b.Margin = new Thickness(0, 0, 6, 0);
            modes.Children.Add(b);
        }
    }

    protected override void OnShown()
    {
        Build();
        if (watcher == null && Directory.Exists(folder))
        {
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, EnableRaisingEvents = true };
            FileSystemEventHandler h = (_, _) => W.Dispatcher.InvokeAsync(() => { debounce.Stop(); debounce.Start(); });
            watcher.Created += h;
            watcher.Deleted += h;
            watcher.Renamed += (_, _) => W.Dispatcher.InvokeAsync(() => { debounce.Stop(); debounce.Start(); });
        }
    }

    void Build()
    {
        BuildModes();
        list.Children.Clear();
        if (showsConversions)
        {
            var items = W.History.Items.ToList();
            empty.Content = FileCards.Empty("\uE7AD", "Henüz dönüştürülen yok", "Ctrl+Alt+F ya da Alt ile sürükle: format çarkı");
            empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var e in items) list.Children.Add(FileCards.Make(e.Path, W, null));
            return;
        }
        empty.Content = FileCards.Empty(UI.G.Download, "İndirilenler klasörü boş");
        List<FileInfo> files;
        try
        {
            files = new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => !Partial.Contains(f.Extension) && !f.Attributes.HasFlag(FileAttributes.Hidden) && f.Name != "desktop.ini")
                .OrderByDescending(f => f.LastWriteTime)
                .Take(20)
                .ToList();
        }
        catch { files = new(); }
        empty.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var f in files) list.Children.Add(FileCards.Make(f.FullName, W, null));
    }
}
