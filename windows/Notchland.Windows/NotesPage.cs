using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Notchland;

/// Hızlı notlar: Enter ekler, çift tık düzenler.
sealed class NotesPage : PanelPage
{
    readonly Grid root;
    readonly TextBox input;
    readonly WrapPanel list = new();

    public override string Id => "notes";
    public override string Name => "Notlar";
    public override string Glyph => UI.G.Note;
    public override FrameworkElement View => root;

    public NotesPage(IslandWindow w) : base(w)
    {
        var (box, tb) = UI.Input("Hızlı not yaz, Enter'a bas…");
        input = tb;
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            W.Notes.Add(input.Text);
            input.Clear();
            e.Handled = true;
        };

        root = UI.Rows(UI.Auto, UI.Px(10), UI.Star());
        root.Children.Add(box.At(0));
        root.Children.Add(UI.VScroll(list).At(2));
        root.SizeChanged += (_, _) => list.ItemWidth = Math.Max(160, (root.ActualWidth - 1) / 2);

        W.Notes.Changed += Build;
        Build();
    }

    void Build()
    {
        list.Children.Clear();
        if (W.Notes.Notes.Count == 0)
        {
            var hint = UI.Text("Henüz not yok. Notlar yalnızca bu bilgisayarda tutulur.", 12, UI.Faint);
            hint.Margin = new Thickness(4, 4, 0, 0);
            list.Children.Add(hint);
            return;
        }
        foreach (var note in W.Notes.Notes)
        {
            var text = new TextBlock
            {
                Text = note.Text,
                FontSize = 13,
                Foreground = UI.Fg,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 56,
            };
            var remove = UI.IconButton(UI.G.Close, () => W.Notes.Remove(note), 9, "Sil", UI.Dim);
            remove.Padding = new Thickness(5);
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Visibility = Visibility.Hidden;
            var g = UI.Columns(UI.Star(), UI.Auto);
            g.Children.Add(text.At(0, 0));
            g.Children.Add(remove.At(0, 1));
            var card = UI.CardBox(g, new Thickness(12, 8, 6, 8));
            card.Margin = new Thickness(0, 0, 8, 8);
            card.ToolTip = "Çift tıkla: düzenle";
            card.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
            card.MouseLeave += (_, _) => remove.Visibility = Visibility.Hidden;
            void Edit()
            {
                input.Text = note.Text;
                W.Notes.Remove(note);
                W.Activate();
                input.Focus();
                input.CaretIndex = input.Text.Length;
            }
            card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Edit(); };
            KeyNav.Stop(card, Edit, () => W.Notes.Remove(note));
            list.Children.Add(card);
        }
    }
}

