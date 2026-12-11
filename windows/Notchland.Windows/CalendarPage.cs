using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Notchland;

/// Haftalık şerit, bugünün tarihi ve hava durumu.
/// Windows takvimine paketlenmemiş uygulamalar erişemediği için etkinlik yok.
sealed class CalendarPage : PanelPage
{
    readonly Grid root;
    readonly UniformGrid week = new() { Columns = 7, Rows = 1 };
    readonly TextBlock bigDate = UI.Text("", 26, UI.Fg, FontWeights.Light);
    readonly TextBlock subDate = UI.Text("", 13, UI.Dim);
    readonly ContentControl cityHost = new();
    readonly TextBlock now = UI.Text("", 30, UI.Fg, FontWeights.Light);
    readonly TextBlock desc = UI.Text("", 12, UI.Dim);
    readonly StackPanel days = new() { Orientation = Orientation.Horizontal };
    DateTime shownDay;

    public override string Id => "calendar";
    public override string Name => "Takvim";
    public override string Glyph => UI.G.Calendar;
    public override FrameworkElement View => root;

    public CalendarPage(IslandWindow w) : base(w)
    {
        var dateBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dateBox.Children.Add(bigDate);
        dateBox.Children.Add(subDate);

        var current = new StackPanel { Orientation = Orientation.Horizontal };
        current.Children.Add(now);
        var curText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        curText.Children.Add(cityHost);
        curText.Children.Add(desc);
        current.Children.Add(curText);

        var weather = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        weather.Children.Add(current);
        weather.Children.Add(days);

        var bottom = UI.Columns(UI.Star(), UI.Auto);
        bottom.Children.Add(dateBox.At(0, 0));
        bottom.Children.Add(weather.At(0, 1));

        root = UI.Rows(UI.Auto, UI.Px(10), UI.Star());
        root.Children.Add(week.At(0));
        root.Children.Add(bottom.At(2));

        W.Weather.Changed += UpdateWeather;
        Build();
        UpdateWeather();
    }

    protected override void OnShown()
    {
        if (shownDay != DateTime.Today) Build();
    }

    void Build()
    {
        var today = DateTime.Today;
        shownDay = today;
        week.Children.Clear();
        int offset = ((int)today.DayOfWeek + 6) % 7; // Pazartesi başı
        var monday = today.AddDays(-offset);
        for (int i = 0; i < 7; i++)
        {
            var d = monday.AddDays(i);
            bool isToday = d == today;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var name = UI.Text(Tr.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek), 11, isToday ? UI.Fg : UI.Faint);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(name);
            var num = UI.Text(d.Day.ToString(), 14, isToday ? UI.Black : (d < today ? UI.Faint : UI.Fg), isToday ? FontWeights.SemiBold : FontWeights.Normal);
            num.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(new Border
            {
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 4, 0, 0),
                CornerRadius = new CornerRadius(15),
                Background = isToday ? UI.Fg : Brushes.Transparent,
                Child = num,
            });
            week.Children.Add(col);
        }
        bigDate.Text = today.ToString("d MMMM", Tr);
        subDate.Text = $"{today.ToString("dddd", Tr)} · {ISOWeek.GetWeekOfYear(today)}. hafta · yılın {today.DayOfYear}. günü";
    }

    void UpdateWeather()
    {
        var w = W.Weather;
        ShowCity();
        if (w.Temperature is double t)
        {
            var (sym, text) = WeatherService.Describe(w.Code, w.IsDay);
            now.Text = $"{sym} {t:0}°";
            desc.Text = text;
        }
        else
        {
            now.Text = "";
            desc.Text = w.Error ?? "Yükleniyor…";
        }

        days.Children.Clear();
        foreach (var d in w.Days)
        {
            if (d.Date.Date < DateTime.Today) continue;
            var col = new StackPanel { Margin = new Thickness(0, 6, 14, 0) };
            var n = UI.Text(d.Date.Date == DateTime.Today ? "Bugün" : Tr.DateTimeFormat.GetAbbreviatedDayName(d.Date.DayOfWeek), 11, UI.Faint);
            var s = UI.Text(WeatherService.Describe(d.Code).Symbol, 15);
            var r = UI.Text($"{d.Max:0}° {d.Min:0}°", 11, UI.Dim);
            n.HorizontalAlignment = s.HorizontalAlignment = r.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(n);
            col.Children.Add(s);
            col.Children.Add(r);
            days.Children.Add(col);
            if (days.Children.Count == 5) break;
        }
    }

    /// Şehir adı tıklanınca değiştirilebilir.
    void ShowCity()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = UI.G.Location, FontFamily = UI.Symbols, FontSize = 11, Foreground = UI.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        row.Children.Add(UI.Text(string.IsNullOrEmpty(W.Weather.City) ? Settings.Current.City : W.Weather.City, 13, UI.Fg, FontWeights.SemiBold));
        cityHost.Content = UI.Clickable(row, EditCity, padding: new Thickness(4, 1, 4, 1), tip: "Şehri değiştir");
    }

    void EditCity()
    {
        var (box, input) = UI.Input("Şehir", 13);
        box.Width = 150;
        input.Text = Settings.Current.City;
        input.SelectAll();
        bool done = false;
        input.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            done = true;
            var city = input.Text.Trim();
            ShowCity();
            if (city.Length > 0) await W.Weather.SetCityAsync(city);
        };
        input.LostKeyboardFocus += (_, _) => { if (!done) ShowCity(); };
        cityHost.Content = box;
        W.Activate();
        input.Dispatcher.BeginInvoke(() => input.Focus());
    }
}
