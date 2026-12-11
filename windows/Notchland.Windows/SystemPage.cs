using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Notchland;

/// CPU, bellek, ağ ve disk, küçük grafiklerle.
sealed class SystemPage : PanelPage
{
    readonly UniformGrid root = new() { Rows = 1, Columns = 4 };
    readonly Tile cpu, mem, net, disk;

    public override string Id => "stats";
    public override string Name => "Sistem";
    public override string Glyph => UI.G.Stats;
    public override FrameworkElement View => root;

    public SystemPage(IslandWindow w) : base(w)
    {
        cpu = new Tile("İŞLEMCİ", UI.Brush(0xFF5AC8FA));
        mem = new Tile("BELLEK", UI.Brush(0xFFBF5AF2));
        net = new Tile("AĞ", UI.Brush(0xFF34C759));
        disk = new Tile("DİSK", UI.Brush(0xFFFF9F0A));
        foreach (var t in new[] { cpu, mem, net, disk }) root.Children.Add(t.View);
        W.Stats.Updated += () => { if (IsShown) Update(); };
    }

    protected override void OnShown() => Update();

    void Update()
    {
        var s = W.Stats;
        cpu.Set($"{(s.Cpu.LastOrDefault() * 100):0}%", $"{Environment.ProcessorCount} çekirdek", s.Cpu, 1);
        mem.Set($"{(s.Memory.LastOrDefault() * 100):0}%", $"{s.MemoryUsedGB:0.0} / {s.MemoryTotalGB:0} GB", s.Memory, 1);
        double peak = Math.Max(s.Down.DefaultIfEmpty(0).Max(), 64 * 1024);
        net.Set("↓ " + SystemStats.Rate(s.Down.LastOrDefault()), "↑ " + SystemStats.Rate(s.Up.LastOrDefault()), s.Down, peak);
        double frac = s.DiskTotalGB > 0 ? s.DiskUsedGB / s.DiskTotalGB : 0;
        disk.Set($"{frac * 100:0}%", $"{s.DiskTotalGB - s.DiskUsedGB:0} GB boş", null, 1, frac);
    }

    sealed class Tile
    {
        public readonly Border View;
        readonly TextBlock value = UI.Text("", 20, UI.Fg, FontWeights.SemiBold);
        readonly TextBlock sub = UI.Text("", 11, UI.Dim);
        readonly Sparkline graph;
        readonly Grid meter;
        readonly Border meterFill;

        public Tile(string title, Brush color)
        {
            graph = new Sparkline { Stroke = color };
            meterFill = new Border { Background = color, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
            meter = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
            meter.Children.Add(new Border { Background = UI.Card, CornerRadius = new CornerRadius(3) });
            meter.Children.Add(meterFill);

            var g = UI.Rows(UI.Auto, UI.Auto, UI.Auto, UI.Star());
            g.Children.Add(UI.Text(title, 10, UI.Faint, FontWeights.SemiBold).At(0));
            g.Children.Add(value.At(1));
            g.Children.Add(sub.At(2));
            var chart = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            chart.Children.Add(graph);
            chart.Children.Add(meter);
            g.Children.Add(chart.At(3));
            View = UI.CardBox(g);
            View.Margin = new Thickness(0, 0, 8, 0);
        }

        public void Set(string v, string s, IReadOnlyList<double>? values, double max, double? fraction = null)
        {
            value.Text = v;
            sub.Text = s;
            graph.Visibility = values == null ? Visibility.Collapsed : Visibility.Visible;
            meter.Visibility = fraction == null ? Visibility.Collapsed : Visibility.Visible;
            if (values != null) graph.Set(values, max);
            if (fraction is double f) meterFill.Width = Math.Max(4, (meter.ActualWidth > 0 ? meter.ActualWidth : 100) * f);
        }
    }
}

/// Alanı dolu küçük çizgi grafik.
sealed class Sparkline : FrameworkElement
{
    IReadOnlyList<double> values = Array.Empty<double>();
    double max = 1;
    public Brush Stroke { get; set; } = UI.Accent;

    public void Set(IReadOnlyList<double> v, double m)
    {
        values = v.ToArray();
        max = m <= 0 ? 1 : m;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (values.Count < 2 || w <= 0 || h <= 0) return;
        double step = w / (SystemStats.HistoryLength - 1);
        double x0 = w - step * (values.Count - 1);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var c = line.Open())
        using (var a = area.Open())
        {
            Point P(int i) => new(x0 + step * i, h - Math.Clamp(values[i] / max, 0, 1) * (h - 2) - 1);
            c.BeginFigure(P(0), false, false);
            a.BeginFigure(new Point(x0, h), true, true);
            a.LineTo(P(0), false, false);
            for (int i = 1; i < values.Count; i++) { c.LineTo(P(i), true, true); a.LineTo(P(i), false, false); }
            a.LineTo(new Point(w, h), false, false);
        }
        line.Freeze();
        area.Freeze();
        var fillBrush = Stroke.Clone();
        fillBrush.Opacity = 0.18;
        dc.DrawGeometry(fillBrush, null, area);
        dc.DrawGeometry(null, new Pen(Stroke, 1.5) { LineJoin = PenLineJoin.Round }, line);
    }
}
