using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Notchland;

/// Hesap makinesi sekmesi: solda geçmiş ve ifade/sonuç, sağda tuş takımı.
/// Yazı kutusu yok: panel açıkken klavyeyle de yazılır (rakamlar, + - * / %, ( ), Enter, Sil, Esc),
/// ← → ise diğer sekmelerdeki gibi sekme değiştirir.
sealed class CalculatorPage : PanelPage
{
    static readonly CalculatorKey[][] Keys =
    {
        new[] { CalculatorKey.Digit('7'), CalculatorKey.Digit('8'), CalculatorKey.Digit('9'), CalculatorKey.Op('÷'), CalculatorKey.Clear },
        new[] { CalculatorKey.Digit('4'), CalculatorKey.Digit('5'), CalculatorKey.Digit('6'), CalculatorKey.Op('×'), CalculatorKey.Backspace },
        new[] { CalculatorKey.Digit('1'), CalculatorKey.Digit('2'), CalculatorKey.Digit('3'), CalculatorKey.Op('−'), CalculatorKey.Percent },
        new[] { CalculatorKey.Negate, CalculatorKey.Digit('0'), CalculatorKey.Comma, CalculatorKey.Op('+'), CalculatorKey.Equal },
    };

    readonly Grid root;
    readonly Calculator calculator = new();
    readonly StackPanel history = new() { HorizontalAlignment = HorizontalAlignment.Right };
    readonly ScrollViewer historyScroll;
    readonly TextBlock expression = new() { FontSize = 13, Foreground = UI.Dim, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock result = new() { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = UI.Fg, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock check = new() { Text = "", FontFamily = UI.Symbols, FontSize = 13, Foreground = UI.Green, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };

    public override string Id => "calculator";
    public override string Name => "Hesap makinesi";
    public override string Glyph => UI.G.Calculator;
    public override FrameworkElement View => root;
    public override bool CapturesTyping => true;

    public CalculatorPage(IslandWindow w) : base(w)
    {
        historyScroll = UI.VScroll(history);

        // Sonuç tıklanınca kopyalanır.
        var resultRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        resultRow.Children.Add(check);
        resultRow.Children.Add(new Viewbox { Child = result, StretchDirection = StretchDirection.DownOnly, MaxHeight = 42 });
        var copy = UI.Clickable(resultRow, CopyResult, padding: new Thickness(4, 0, 2, 0), tip: "Sonucu kopyala");
        copy.HorizontalAlignment = HorizontalAlignment.Right;

        var display = UI.Rows(UI.Star(), UI.Auto, UI.Auto);
        display.Children.Add(historyScroll.At(0));
        display.Children.Add(expression.At(1));
        display.Children.Add(copy.At(2));
        var displayCard = new Border
        {
            Background = UI.Brush(0x0FFFFFFF),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 8, 10, 6),
            Child = display,
        };

        var keypad = new UniformGrid { Columns = 5, Rows = 4, Width = 250 };
        foreach (var row in Keys)
            foreach (var key in row)
                keypad.Children.Add(KeyButton(key));

        root = UI.Columns(UI.Star(), UI.Px(12), UI.Auto);
        root.Children.Add(displayCard.At(0, 0));
        root.Children.Add(keypad.At(0, 2));

        calculator.History.AddRange(Store.Load("hesap.json", new List<Calculator.Entry>()).TakeLast(30));
        Refresh();
    }

    // MARK: - Klavye

    public override bool HandleText(string text)
    {
        if (text.Length != 1) return false;
        var key = CalculatorKey.FromChar(text[0]);
        if (key == null) return false;
        Press(key.Value);
        return true;
    }

    public override bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Enter: Press(CalculatorKey.Equal); return true;
            case Key.Back or Key.Delete: Press(CalculatorKey.Backspace); return true;
            /// Esc önce ifadeyi siler; boşken adayı kapatır.
            case Key.Escape when calculator.Expression.Length > 0: Press(CalculatorKey.Clear); return true;
            default: return false;
        }
    }

    void Press(CalculatorKey key)
    {
        int count = calculator.History.Count;
        calculator.Press(key);
        if (calculator.History.Count != count) Store.Save("hesap.json", calculator.History);
        Refresh();
    }

    void Refresh()
    {
        expression.Text = calculator.Expression.Length == 0 ? " " : calculator.Expression;
        result.Text = calculator.Preview ?? "0";
        history.Children.Clear();
        foreach (var entry in calculator.History)
        {
            var e = entry;
            var t = new TextBlock
            {
                Text = $"{e.Expression} = {e.Result}",
                FontSize = 10,
                Foreground = UI.Faint,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var b = UI.Clickable(t, () => { calculator.Recall(e); Refresh(); }, padding: new Thickness(4, 1, 4, 1), radius: 4, tip: "Sonucu ifadeye al");
            b.HorizontalAlignment = HorizontalAlignment.Right;
            history.Children.Add(b);
        }
        historyScroll.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(historyScroll.ScrollToEnd));
    }

    void CopyResult()
    {
        if (calculator.Preview is not string value) return;
        try { Clipboard.SetText(value); } catch { return; }
        check.Visibility = Visibility.Visible;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        t.Tick += (_, _) => { t.Stop(); check.Visibility = Visibility.Collapsed; };
        t.Start();
    }

    // MARK: - Tuşlar

    FrameworkElement KeyButton(CalculatorKey key)
    {
        var (normal, hover) = key.Kind switch
        {
            CalculatorKey.Kinds.Equals => (UI.Brush(0xE0FFFFFF), UI.Brush(0xFFFFFFFF)),
            CalculatorKey.Kinds.Op => (UI.Brush(0x99FF9500), UI.Brush(0xBFFF9500)),
            CalculatorKey.Kinds.Digit or CalculatorKey.Kinds.Comma => (UI.Brush(0x1AFFFFFF), UI.Brush(0x29FFFFFF)),
            _ => (UI.Brush(0x0FFFFFFF), UI.Brush(0x1FFFFFFF)),
        };
        var fg = key.Kind == CalculatorKey.Kinds.Equals ? UI.Black : UI.Fg;
        UIElement label = key.Kind == CalculatorKey.Kinds.Backspace
            ? UI.Glyph("", 14, fg)
            : new TextBlock { Text = key.Label, FontSize = 16, FontWeight = FontWeights.Medium, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var scale = new ScaleTransform(1, 1);
        var b = new Border
        {
            Background = normal,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(2.5),
            Child = label,
            Cursor = Cursors.Hand,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = scale,
        };
        void Bounce(double to)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase() };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        b.MouseEnter += (_, _) => b.Background = hover;
        b.MouseLeave += (_, _) => { b.Background = normal; Bounce(1); };
        b.MouseLeftButtonDown += (_, e) => { Bounce(0.92); e.Handled = true; };
        b.MouseLeftButtonUp += (_, e) => { Bounce(1); Press(key); e.Handled = true; };
        return KeyNav.Stop(b, () => Press(key));
    }
}

/// Hesap makinesi tuşu.
readonly record struct CalculatorKey(CalculatorKey.Kinds Kind, char Char = '\0')
{
    public enum Kinds { Digit, Op, Comma, Percent, Negate, Clear, Backspace, Equals, Paren }

    public static CalculatorKey Digit(char c) => new(Kinds.Digit, c);
    public static CalculatorKey Op(char c) => new(Kinds.Op, c);
    public static readonly CalculatorKey Comma = new(Kinds.Comma);
    public static readonly CalculatorKey Percent = new(Kinds.Percent);
    public static readonly CalculatorKey Negate = new(Kinds.Negate);
    public static readonly CalculatorKey Clear = new(Kinds.Clear);
    public static readonly CalculatorKey Backspace = new(Kinds.Backspace);
    public static readonly CalculatorKey Equal = new(Kinds.Equals);

    public string Label => Kind switch
    {
        Kinds.Digit or Kinds.Op or Kinds.Paren => Char.ToString(),
        Kinds.Comma => ",",
        Kinds.Percent => "%",
        Kinds.Negate => "⁺∕₋",
        Kinds.Clear => "C",
        Kinds.Backspace => "⌫",
        _ => "=",
    };

    public static CalculatorKey? FromChar(char c) => c switch
    {
        >= '0' and <= '9' => Digit(c),
        ',' or '.' => Comma,
        '+' => Op('+'),
        '-' => Op('−'),
        '*' or 'x' or 'X' => Op('×'),
        '/' or ':' => Op('÷'),
        '%' => Percent,
        '(' or ')' => new CalculatorKey(Kinds.Paren, c),
        '=' => Equal,
        'c' or 'C' => Clear,
        _ => null,
    };
}

/// Mac'teki hesap makinesinin modeli: ifade yazılırken anlık sonuç, "=" geçmişe ekler.
sealed class Calculator
{
    public sealed record Entry(string Expression, string Result);

    public string Expression { get; private set; } = "";
    public List<Entry> History { get; } = new();
    /// "=" sonrası: yeni rakam ifadeyi sıfırlar, işleç sonuçtan devam eder.
    bool justEvaluated;

    static readonly HashSet<char> Operators = new() { '+', '−', '×', '÷' };
    static readonly CultureInfo Tr = new("tr-TR");

    /// Yazarken anlık sonuç; sondaki işleç ve açık parantezler yok sayılır.
    public string? Preview
    {
        get
        {
            var text = Expression.TrimEnd('+', '−', '×', '÷', '(');
            if (text.Length == 0) return Expression.Length == 0 ? null : "—";
            return Evaluate(text) is double v ? Format(v, true) : "—";
        }
    }

    public void Press(CalculatorKey key)
    {
        char? last = Expression.Length > 0 ? Expression[^1] : null;
        switch (key.Kind)
        {
            case CalculatorKey.Kinds.Digit:
                if (justEvaluated) Expression = "";
                if (Expression.EndsWith(')') || Expression.EndsWith('%')) Expression += "×";
                // Baştaki gereksiz sıfırı değiştir ("0" → "7", ama "0,0" kalsın).
                if (CurrentNumber == "0") Expression = Expression[..^1];
                Expression += key.Char;
                break;
            case CalculatorKey.Kinds.Comma:
                if (justEvaluated) Expression = "";
                if (CurrentNumber.Contains(',')) break;
                if (CurrentNumber.Length == 0) Expression += "0";
                Expression += ",";
                break;
            case CalculatorKey.Kinds.Op:
                char c = key.Char;
                if (Expression.Length == 0)
                {
                    if (c == '−') Expression = "−";
                    break;
                }
                if (Operators.Contains(Expression[^1]))
                {
                    Expression = Expression[..^1];
                    if (Expression.Length == 0 || Expression.EndsWith('('))
                    {
                        if (c == '−') Expression += c;
                        break;
                    }
                }
                if (Expression.EndsWith(',')) Expression = Expression[..^1];
                Expression += c;
                break;
            case CalculatorKey.Kinds.Percent:
                if (last is char l && (char.IsDigit(l) || l == ')')) Expression += "%";
                break;
            case CalculatorKey.Kinds.Paren:
                if (key.Char == '(')
                {
                    if (justEvaluated) Expression = "";
                    if (Expression.Length > 0 && (char.IsDigit(Expression[^1]) || Expression[^1] is ')' or '%')) Expression += "×";
                    Expression += "(";
                }
                else
                {
                    int open = Expression.Count(ch => ch == '(') - Expression.Count(ch => ch == ')');
                    if (open > 0 && last is char p && !Operators.Contains(p) && p != '(') Expression += ")";
                }
                break;
            case CalculatorKey.Kinds.Negate:
                NegateCurrentNumber();
                break;
            case CalculatorKey.Kinds.Clear:
                Expression = "";
                break;
            case CalculatorKey.Kinds.Backspace:
                if (justEvaluated) Expression = "";
                else if (Expression.Length > 0) Expression = Expression[..^1];
                break;
            case CalculatorKey.Kinds.Equals:
                EvaluateExpression();
                return;
        }
        justEvaluated = false;
    }

    public void Recall(Entry entry)
    {
        Expression = entry.Result.Replace(".", "");
        justEvaluated = true;
    }

    void EvaluateExpression()
    {
        var text = Expression.TrimEnd('+', '−', '×', '÷', '(');
        int open = text.Count(ch => ch == '(') - text.Count(ch => ch == ')');
        if (open > 0) text += new string(')', open);
        // Sıfıra bölme gibi tanımsız sonuçlar ifadeye yazılmaz; önizleme "—" gösterir.
        if (text.Length == 0 || Evaluate(text) is not double value || !double.IsFinite(value)) return;
        var raw = Format(value, false);
        if (text != raw)
        {
            History.Add(new Entry(text, Format(value, true)));
            if (History.Count > 30) History.RemoveAt(0);
        }
        Expression = raw;
        justEvaluated = true;
    }

    /// İfadenin sonundaki sayı (rakamlar ve virgül).
    string CurrentNumber => Expression[NumberStart..];

    int NumberStart
    {
        get
        {
            int i = Expression.Length;
            while (i > 0 && (char.IsDigit(Expression[i - 1]) || Expression[i - 1] == ',')) i--;
            return i;
        }
    }

    void NegateCurrentNumber()
    {
        int start = NumberStart;
        if (start >= Expression.Length)
        {
            if (Expression.Length == 0) Expression = "−";
            else if (Expression == "−") Expression = "";
            return;
        }
        // Tekli eksi: başta ya da işleç/parantezden hemen sonra gelen "−".
        if (start > 0 && Expression[start - 1] == '−')
        {
            int minus = start - 1;
            bool unary = minus == 0 || Operators.Contains(Expression[minus - 1]) || Expression[minus - 1] == '(';
            if (unary)
            {
                Expression = Expression.Remove(minus, 1);
                justEvaluated = false;
                return;
            }
        }
        Expression = Expression.Insert(start, "−");
        justEvaluated = false;
    }

    // MARK: Biçimlendirme

    public static string Format(double value, bool grouped)
    {
        if (!double.IsFinite(value)) return "Tanımsız";
        string s;
        if (Math.Abs(value) >= 1e15 || (Math.Abs(value) < 1e-9 && value != 0))
            s = value.ToString("0.#####E+0", CultureInfo.InvariantCulture).Replace('.', ',');
        else
        {
            var nf = (NumberFormatInfo)Tr.NumberFormat.Clone();
            if (!grouped) nf.NumberGroupSeparator = "";
            s = Math.Round(value, 10).ToString("#,0.##########", nf);
        }
        return s.Replace('-', '−');
    }

    // MARK: Değerlendirme

    /// Basit özyinelemeli ayrıştırıcı: + − × ÷, sonek %, tekli eksi ve parantez.
    public static double? Evaluate(string text)
    {
        var p = new Parser(text);
        var v = p.Expression();
        return v != null && p.Index == text.Length ? v : null;
    }

    sealed class Parser
    {
        readonly string s;
        public int Index;
        public Parser(string s) => this.s = s;
        char? Current => Index < s.Length ? s[Index] : null;

        public double? Expression()
        {
            var value = Term();
            if (value == null) return null;
            while (Current is '+' or '−')
            {
                char c = s[Index++];
                var rhs = Term();
                if (rhs == null) return null;
                value = c == '+' ? value + rhs : value - rhs;
            }
            return value;
        }

        double? Term()
        {
            var value = Factor();
            if (value == null) return null;
            while (Current is '×' or '÷')
            {
                char c = s[Index++];
                var rhs = Factor();
                if (rhs == null) return null;
                value = c == '×' ? value * rhs : value / rhs;
            }
            return value;
        }

        double? Factor()
        {
            if (Current == '−') { Index++; return -Factor(); }
            var value = Primary();
            if (value == null) return null;
            while (Current == '%') { Index++; value /= 100; }
            return value;
        }

        double? Primary()
        {
            if (Current == '(')
            {
                Index++;
                var v = Expression();
                if (Current != ')') return null;
                Index++;
                return v;
            }
            int start = Index;
            while (Current is char c && (char.IsDigit(c) || c == ',')) Index++;
            if (Index == start) return null;
            return double.TryParse(s[start..Index].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        }
    }
}
