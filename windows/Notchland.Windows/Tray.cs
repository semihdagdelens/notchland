using System;
using System.Diagnostics;
using System.Windows;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Notchland;

/// Bildirim alanı simgesi: Mac'teki menü çubuğu simgesinin karşılığı, ayarlar da burada.
sealed class Tray : IDisposable
{
    readonly WF.NotifyIcon icon;

    public Tray(IslandWindow window)
    {
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Notchland'i aç\tCtrl+Alt+N", null, (_, _) => window.OpenFromKeyboard(null));
        menu.Items.Add(new WF.ToolStripSeparator());

        var size = new WF.ToolStripMenuItem("Panel boyutu");
        foreach (var s in PanelSize.All)
        {
            var item = new WF.ToolStripMenuItem($"{s.Name} ({s.Width:0}×{s.Height:0})") { Tag = s.Name };
            item.Click += (_, _) =>
            {
                Settings.Current.Size = (string)item.Tag!;
                Settings.Current.Save();
                window.ApplySize();
            };
            size.DropDownItems.Add(item);
        }
        menu.Items.Add(size);

        var live = new WF.ToolStripMenuItem("Müzik çalarken kapağı göster") { CheckOnClick = true };
        live.Click += (_, _) =>
        {
            Settings.Current.ShowLiveActivity = live.Checked;
            Settings.Current.Save();
            window.RefreshCollapsed();
        };
        menu.Items.Add(live);

        var startup = new WF.ToolStripMenuItem("Windows açılınca başlat") { CheckOnClick = true };
        startup.Click += (_, _) =>
        {
            try { Startup.Set(startup.Checked); }
            catch (Exception ex) { Program.Log(ex); }
        };
        menu.Items.Add(startup);
        menu.Items.Add("Veri klasörünü aç", null, (_, _) => Process.Start("explorer.exe", $"\"{Store.Dir}\""));
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => Application.Current.Shutdown());

        menu.Opening += (_, _) =>
        {
            foreach (WF.ToolStripMenuItem i in size.DropDownItems) i.Checked = (string)i.Tag! == Settings.Current.Size;
            startup.Checked = Startup.IsEnabled;
            live.Checked = Settings.Current.ShowLiveActivity;
        };

        icon = new WF.NotifyIcon
        {
            Text = "Notchland",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) window.ToggleFromKeyboard(); };

        if (!Settings.Current.Welcomed)
        {
            icon.ShowBalloonTip(6000, "Notchland çalışıyor",
                "Fareyi ekranın üst ortasına götür ya da Ctrl+Alt+N'ye bas. Pano için Ctrl+Alt+P.", WF.ToolTipIcon.None);
            Settings.Current.Welcomed = true;
            Settings.Current.Save();
        }
    }

    static SD.Icon LoadIcon()
    {
        var stream = typeof(Tray).Assembly.GetManifestResourceStream("Notchland.app.ico");
        return stream != null ? new SD.Icon(stream, 32, 32) : SD.SystemIcons.Application;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
