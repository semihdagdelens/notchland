using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Notchland;

/// Çalan videonun tarayıcıdaki adresini bulur ki MP3/MP4 düğmeleri tek tıkla indirebilsin.
/// Windows medya bilgisi sekme adresi vermez; tarayıcı penceresinin adres çubuğu Erişilebilirlik (UI Automation)
/// ile okunur. Pencere başlığı videonun başlığını içeren tarayıcı seçilir; adres çubuğu etkin sekmeyi gösterdiği
/// için video öndeki sekmede olmalıdır.
static class BrowserLink
{
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",
    };

    public static Task<string?> VideoUrlAsync(string title) => Task.Run(() => Find(title.Trim()));

    static string? Find(string title)
    {
        try
        {
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
            var candidates = new List<string>();
            foreach (AutomationElement window in windows)
            {
                if (!IsBrowser(window.Current.ProcessId)) continue;
                var url = ReadUrl(window);
                if (url == null) continue;
                if (title.Length > 0 && (window.Current.Name ?? "").Contains(title, StringComparison.OrdinalIgnoreCase)) return url;
                candidates.Add(url);
            }
            // Başlık eşleşmediyse (kısaltılmış ya da çevrilmiş olabilir) tek bir video penceresi varsa o alınır.
            return candidates.Count == 1 ? candidates[0] : null;
        }
        catch (Exception ex) { Program.Log(ex); return null; }
    }

    static bool IsBrowser(int pid)
    {
        try { return Browsers.Contains(Process.GetProcessById(pid).ProcessName); }
        catch { return false; }
    }

    static string? ReadUrl(AutomationElement window)
    {
        var edits = window.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        foreach (AutomationElement edit in edits)
        {
            if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)) continue;
            var value = ((ValuePattern)pattern).Current.Value?.Trim();
            if (string.IsNullOrEmpty(value)) continue;
            // Tarayıcılar adresi şemasız gösterebilir.
            if (!value.Contains("://")) value = "https://" + value;
            if (Families.IsVideoLink(value)) return value;
        }
        return null;
    }
}
