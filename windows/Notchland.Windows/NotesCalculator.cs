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

/// Hesap makinesi: yazdıkça sonuç, Enter geçmişe ekler.
sealed class CalculatorPage : PanelPage
{
    sealed record Entry(string Expression, string Result);

    readonly Grid root;
    readonly TextBox input;
    readonly TextBlock result = UI.Text("", 30, UI.Accent, FontWeights.Light);
    readonly StackPanel history = new();
    readonly List<Entry> entries = Store.Load("hesap.json", new List<Entry>());

    public override string Id => "calculator";
    public override string Name => "Hesap makinesi";
    public override string Glyph => UI.G.Calculator;
    public override FrameworkElement View => root;

    public CalculatorPage(IslandWindow w) : base(w)
    {
        var (box, tb) = UI.Input("Örn. 12,5 * (3 + 4)  ·  2^10  ·  250 * 18%", 18);
        input = tb;
        input.TextChanged += (_, _) => Evaluate();
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (Calculator.TryEvaluate(input.Text, out var v))
            {
                var r = Calculator.Format(v);
                entries.Insert(0, new Entry(input.Text.Trim(), r));
                if (entries.Count > 40) entries.RemoveAt(entries.Count - 1);
                Store.Save("hesap.json", entries);
                BuildHistory();
                input.Text = r;
                input.CaretIndex = r.Length;
            }
        };

        var hint = UI.Text("Enter: sonucu al  ·  ^ üs  ·  % yüzde  ·  √ ya da sqrt kök  ·  π", 11, UI.Faint);
        var left = UI.Rows(UI.Auto, UI.Auto, UI.Star(), UI.Auto);
        left.Children.Add(box.At(0));
        result.Margin = new Thickness(4, 10, 0, 0);
        left.Children.Add(result.At(1));
        left.Children.Add(hint.At(3));

        var right = UI.Rows(UI.Auto, UI.Star());
        var head = UI.Columns(UI.Star(), UI.Auto);
        head.Children.Add(UI.Text("Geçmiş", 11, UI.Faint, FontWeights.SemiBold).At(0, 0));
        head.Children.Add(UI.IconButton(UI.G.Delete, () => { entries.Clear(); Store.Save("hesap.json", entries); BuildHistory(); }, 11, "Geçmişi temizle", UI.Faint).At(0, 1));
        right.Children.Add(head.At(0));
        right.Children.Add(UI.VScroll(history).At(1));

        root = UI.Columns(UI.Star(), UI.Px(16), UI.Px(200));
        root.Children.Add(left.At(0, 0));
        root.Children.Add(UI.CardBox(right, new Thickness(10, 4, 4, 6)).At(0, 2));
        BuildHistory();
    }

    protected override void OnShown()
    {
        if (W.IsActive) input.Dispatcher.BeginInvoke(() => input.Focus());
    }

    void Evaluate()
    {
        if (string.IsNullOrWhiteSpace(input.Text)) { result.Text = ""; return; }
        result.Text = Calculator.TryEvaluate(input.Text, out var v) ? "= " + Calculator.Format(v) : "";
    }

    void BuildHistory()
    {
        history.Children.Clear();
        foreach (var e in entries)
        {
            var s = new StackPanel();
            s.Children.Add(UI.Text(e.Expression, 11, UI.Faint));
            s.Children.Add(UI.Text(e.Result, 14));
            var item = UI.Clickable(s, () =>
            {
                input.Text += e.Result;
                W.Activate();
                input.Focus();
                input.CaretIndex = input.Text.Length;
            }, padding: new Thickness(6, 3, 6, 3), tip: "Sonucu ekle");
            history.Children.Add(item);
        }
    }
}

/// Küçük ifade ayrıştırıcı: + - * / ^ %, parantez, √, π. Virgül de ondalık ayırıcı sayılır.
static class Calculator
{
    public static bool TryEvaluate(string text, out double value)
    {
        value = 0;
        try
        {
            var p = new Parser(text);
            value = p.Parse();
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
        catch { return false; }
    }

    public static string Format(double v)
    {
        if (Math.Abs(v) < 1e15 && Math.Abs(v - Math.Round(v)) < 1e-9) return Math.Round(v).ToString("0", PanelPage.Tr);
        return v.ToString("G12", PanelPage.Tr);
    }

    sealed class Parser
    {
        readonly string s;
        int i;

        public Parser(string text)
        {
            s = text.Replace(" ", "").Replace('×', '*').Replace('÷', '/').Replace(',', '.').Replace("π", "pi").ToLowerInvariant();
        }

        public double Parse()
        {
            var v = Expr();
            if (i != s.Length) throw new FormatException();
            return v;
        }

        bool Eat(char c)
        {
            if (i < s.Length && s[i] == c) { i++; return true; }
            return false;
        }

        double Expr()
        {
            var v = Term();
            while (true)
            {
                if (Eat('+')) v += Term();
                else if (Eat('-')) v -= Term();
                else return v;
            }
        }

        double Term()
        {
            var v = Unary();
            while (true)
            {
                if (Eat('*')) v *= Unary();
                else if (Eat('/')) v /= Unary();
                else return v;
            }
        }

        double Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            return Power();
        }

        double Power()
        {
            var v = Postfix();
            if (Eat('^')) return Math.Pow(v, Unary());
            return v;
        }

        double Postfix()
        {
            var v = Primary();
            while (Eat('%')) v /= 100;
            return v;
        }

        double Primary()
        {
            if (Eat('('))
            {
                var v = Expr();
                Eat(')');
                return v;
            }
            if (Eat('√')) return Math.Sqrt(Postfix());
            int start = i;
            if (i < s.Length && char.IsLetter(s[i]))
            {
                while (i < s.Length && char.IsLetter(s[i])) i++;
                var name = s[start..i];
                if (name == "pi") return Math.PI;
                if (name == "e") return Math.E;
                var arg = Postfix();
                return name switch
                {
                    "sqrt" or "kok" or "kök" => Math.Sqrt(arg),
                    "sin" => Math.Sin(arg * Math.PI / 180),
                    "cos" => Math.Cos(arg * Math.PI / 180),
                    "tan" => Math.Tan(arg * Math.PI / 180),
                    "log" => Math.Log10(arg),
                    "ln" => Math.Log(arg),
                    _ => throw new FormatException(),
                };
            }
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
            if (start == i) throw new FormatException();
            return double.Parse(s[start..i], CultureInfo.InvariantCulture);
        }
    }
}
