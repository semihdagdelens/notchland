using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Notchland;

/// Klavyeyle gezinme durakları. Sayfaya eklenen her düğme `Stop` ile durak olur:
/// ↓ ↑ satır, ← → satır içi değiştirir, satırın ucunda sekmeye geçilir; Enter yürütür, Delete siler.
static class KeyNav
{
    public static readonly DependencyProperty ActionProperty =
        DependencyProperty.RegisterAttached("Action", typeof(Action), typeof(KeyNav));
    public static readonly DependencyProperty DeleteProperty =
        DependencyProperty.RegisterAttached("Delete", typeof(Action), typeof(KeyNav));

    public static T Stop<T>(T element, Action activate, Action? delete = null) where T : FrameworkElement
    {
        element.SetValue(ActionProperty, activate);
        if (delete != null) element.SetValue(DeleteProperty, delete);
        return element;
    }

    public static Action? GetAction(DependencyObject e) => e.GetValue(ActionProperty) as Action;
    public static Action? GetDelete(DependencyObject e) => e.GetValue(DeleteProperty) as Action;
}

/// Bir sayfanın duraklarını konumlarına göre dolaşır; seçili durağın çevresine halka çizer.
sealed class KeyNavigator
{
    readonly FrameworkElement host;
    readonly Canvas overlay;
    readonly Border ring = new()
    {
        BorderBrush = UI.Fg,
        BorderThickness = new Thickness(1.5),
        CornerRadius = new CornerRadius(10),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    FrameworkElement? current;

    public KeyNavigator(FrameworkElement host, Canvas overlay)
    {
        this.host = host;
        this.overlay = overlay;
        overlay.Children.Add(ring);
        // Liste kayınca halka da yeni yerine gitsin; kaydırma yerleşimden sonra bittiği için seçim anında hesaplanan konum eskir.
        host.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => UpdateRing()));
    }

    public bool HasSelection => current != null && current.IsVisible;

    public void Reset()
    {
        current = null;
        ring.Visibility = Visibility.Collapsed;
    }

    List<(FrameworkElement El, Rect R)> Stops()
    {
        var list = new List<(FrameworkElement, Rect)>();
        void Walk(DependencyObject d)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is FrameworkElement fe)
                {
                    if (!fe.IsVisible) continue;
                    if (KeyNav.GetAction(fe) != null && fe.ActualWidth > 0)
                    {
                        try { list.Add((fe, fe.TransformToAncestor(host).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight)))); }
                        catch { }
                        continue;
                    }
                }
                Walk(c);
            }
        }
        Walk(host);
        return list;
    }

    /// false dönerse sayfanın kenarına gelinmiştir (← → sekme değiştirir).
    public bool Move(Key key)
    {
        var stops = Stops();
        if (stops.Count == 0) return false;
        if (current == null || !stops.Any(s => s.El == current))
        {
            if (key != Key.Down) return false;
            Select(stops.OrderBy(s => Math.Round(s.R.Top / 8)).ThenBy(s => s.R.Left).First().El);
            return true;
        }
        var cur = stops.First(s => s.El == current).R;
        var others = stops.Where(s => s.El != current).ToList();
        (FrameworkElement El, Rect R)? next = null;
        bool Overlaps(Rect r) => r.Top < cur.Bottom - 2 && r.Bottom > cur.Top + 2;
        double Cx(Rect r) => r.Left + r.Width / 2;
        switch (key)
        {
            case Key.Right:
                next = others.Where(s => Overlaps(s.R) && s.R.Left >= cur.Right - 4).OrderBy(s => s.R.Left).Cast<(FrameworkElement, Rect)?>().FirstOrDefault();
                break;
            case Key.Left:
                next = others.Where(s => Overlaps(s.R) && s.R.Right <= cur.Left + 4).OrderByDescending(s => s.R.Right).Cast<(FrameworkElement, Rect)?>().FirstOrDefault();
                break;
            case Key.Down:
            {
                var below = others.Where(s => s.R.Top >= cur.Bottom - 4 && !Overlaps(s.R)).ToList();
                if (below.Count > 0)
                {
                    double row = below.Min(s => s.R.Top);
                    next = below.Where(s => s.R.Top < row + 12).OrderBy(s => Math.Abs(Cx(s.R) - Cx(cur))).First();
                }
                break;
            }
            case Key.Up:
            {
                var above = others.Where(s => s.R.Bottom <= cur.Top + 4 && !Overlaps(s.R)).ToList();
                if (above.Count > 0)
                {
                    double row = above.Max(s => s.R.Bottom);
                    next = above.Where(s => s.R.Bottom > row - 12).OrderBy(s => Math.Abs(Cx(s.R) - Cx(cur))).First();
                }
                else { Reset(); return true; }
                break;
            }
        }
        if (next is not { } n) return key is Key.Up or Key.Down;
        Select(n.El);
        return true;
    }

    void Select(FrameworkElement e)
    {
        current = e;
        ScrollIntoView(e);
        e.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(UpdateRing));
        e.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(UpdateRing));
    }

    /// Seçili durak görünür alanın dışındaysa en yakın kapsayan kaydırıcıyı doğrudan kaydırır.
    /// BringIntoView kaydırıcı gizli çubukluysa ya da sarmalayıcı panelde güvenilir çalışmıyordu.
    static void ScrollIntoView(FrameworkElement e)
    {
        DependencyObject? parent = e;
        while (parent != null && parent is not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ScrollViewer sv) return;
        try
        {
            var top = e.TransformToAncestor(sv).Transform(new Point(0, 0)).Y;
            var bottom = top + e.ActualHeight;
            const double pad = 8;
            if (bottom + pad > sv.ViewportHeight) sv.ScrollToVerticalOffset(sv.VerticalOffset + bottom + pad - sv.ViewportHeight);
            else if (top - pad < 0) sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset + top - pad));
            var left = e.TransformToAncestor(sv).Transform(new Point(0, 0)).X;
            var right = left + e.ActualWidth;
            if (sv.ViewportWidth > 0 && sv.ExtentWidth > sv.ViewportWidth)
            {
                if (right + pad > sv.ViewportWidth) sv.ScrollToHorizontalOffset(sv.HorizontalOffset + right + pad - sv.ViewportWidth);
                else if (left - pad < 0) sv.ScrollToHorizontalOffset(Math.Max(0, sv.HorizontalOffset + left - pad));
            }
        }
        catch { }
    }

    public void UpdateRing()
    {
        if (current == null || !current.IsVisible) { ring.Visibility = Visibility.Collapsed; return; }
        try
        {
            var r = current.TransformToAncestor(overlay).TransformBounds(new Rect(0, 0, current.ActualWidth, current.ActualHeight));
            Canvas.SetLeft(ring, r.Left - 3);
            Canvas.SetTop(ring, r.Top - 3);
            ring.Width = r.Width + 6;
            ring.Height = r.Height + 6;
            ring.CornerRadius = current is Border b ? new CornerRadius(b.CornerRadius.TopLeft + 3) : new CornerRadius(10);
            ring.Visibility = Visibility.Visible;
        }
        catch { ring.Visibility = Visibility.Collapsed; }
    }

    public bool Activate()
    {
        if (!HasSelection) return false;
        KeyNav.GetAction(current!)?.Invoke();
        current?.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(UpdateRing));
        return true;
    }

    public bool Delete()
    {
        if (!HasSelection || KeyNav.GetDelete(current!) is not Action delete) return false;
        var stops = Stops();
        int index = stops.FindIndex(s => s.El == current);
        delete();
        // Silinenin yerine sıradaki seçilsin ki art arda silinebilsin.
        host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            var fresh = Stops();
            if (fresh.Count == 0) { Reset(); return; }
            Select(fresh[Math.Clamp(index, 0, fresh.Count - 1)].El);
        }));
        return true;
    }
}
