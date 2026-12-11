using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Notchland;

/// Pano geçmişi kartları; tıklanan kart öndeki uygulamaya yapıştırılır.
sealed class ClipboardPage : PanelPage
{
    readonly Grid root;
    readonly StackPanel list = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock count = UI.Text("", 12, UI.Dim);
    readonly FrameworkElement empty;
    readonly ScrollViewer scroll;

    public override string Id => "clipboard";
    public override string Name => "Pano";
    public override string Glyph => UI.G.Paste;
    public override FrameworkElement View => root;

    public ClipboardPage(IslandWindow w) : base(w)
    {
        var header = UI.Columns(UI.Star(), UI.Auto);
        header.Children.Add(count.At(0, 0));
        header.Children.Add(UI.Pill("Temizle", () => W.Clips.Clear(), UI.G.Delete).At(0, 1));

        scroll = UI.HScroll(list);
        var e = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        e.Children.Add(UI.Glyph(UI.G.Paste, 28, UI.Faint));
        var t = UI.Text("Kopyaladıkların burada birikir", 13, UI.Dim);
        t.Margin = new Thickness(0, 10, 0, 0);
        e.Children.Add(t);
        empty = e;

        var body = new Grid();
        body.Children.Add(scroll);
        body.Children.Add(empty);

        root = UI.Rows(UI.Auto, UI.Px(8), UI.Star());
        root.Children.Add(header.At(0));
        root.Children.Add(body.At(2));

        W.Clips.Changed += () => { if (IsShown) Build(); };
    }

    protected override void OnShown()
    {
        /// "5 dk önce" yazıları tazelensin diye her açılışta.
        Build();
        scroll.ScrollToHorizontalOffset(0);
    }

    void Build()
    {
        var items = W.Clips.Items;
        count.Text = items.Count == 0 ? "Pano geçmişi" : $"{items.Count} öğe";
        empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        list.Children.Clear();
        foreach (var item in items) list.Children.Add(Card(item));
    }

    FrameworkElement Card(ClipboardStore.Item item)
    {
        string glyph, kind;
        UIElement body;
        switch (item.Kind)
        {
            case "image":
                glyph = UI.G.Photo; kind = "Görsel";
                body = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = item.Image != null && FileIcons.Get(item.Image) is ImageSource img
                        ? new ImageBrush(img) { Stretch = Stretch.UniformToFill }
                        : UI.Card,
                };
                break;
            case "files":
                glyph = UI.G.Document; kind = item.Files?.Count > 1 ? $"{item.Files.Count} dosya" : "Dosya";
                var files = new StackPanel();
                foreach (var f in (item.Files ?? new()).Take(4))
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                    row.Children.Add(new Image { Source = FileIcons.Get(f), Width = 18, Height = 18, Margin = new Thickness(0, 0, 6, 0) });
                    row.Children.Add(UI.Text(Path.GetFileName(f.TrimEnd('\\')), 12));
                    files.Children.Add(row);
                }
                body = files;
                break;
            default:
                bool link = item.Kind == "link";
                glyph = link ? UI.G.Link : UI.G.Text; kind = link ? "Bağlantı" : "Metin";
                body = new TextBlock
                {
                    Text = (item.Text ?? "").Trim(),
                    FontSize = 12,
                    Foreground = link ? UI.Accent : UI.Fg,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                break;
        }

        var remove = UI.IconButton(UI.G.Close, () => W.Clips.Remove(item), 9, "Sil", UI.Dim);
        remove.Padding = new Thickness(5);
        remove.Visibility = Visibility.Hidden;

        var head = UI.Columns(UI.Auto, UI.Star(), UI.Auto);
        head.Children.Add(UI.Glyph(glyph, 11, UI.Faint).At(0, 0));
        var meta = UI.Text($"{kind} · {UI.Ago(item.Date)}", 11, UI.Faint);
        meta.Margin = new Thickness(6, 0, 0, 0);
        head.Children.Add(meta.At(0, 1));
        head.Children.Add(remove.At(0, 2));

        var grid = UI.Rows(UI.Px(22), UI.Px(4), UI.Star());
        grid.Children.Add(head.At(0));
        grid.Children.Add(body.At(2));

        var card = UI.Clickable(grid, () => W.Paste(item), UI.Card, 12, new Thickness(10, 6, 6, 10), "Tıkla: yapıştır");
        KeyNav.Stop(card, () => W.Paste(item), () => W.Clips.Remove(item));
        card.Width = 170;
        card.Margin = new Thickness(0, 0, 8, 0);
        card.ClipToBounds = true;
        card.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
        card.MouseLeave += (_, _) => remove.Visibility = Visibility.Hidden;
        return card;
    }
}
