using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Notchland;

static class Program
{
    [STAThread]
    static void Main()
    {
        /// İkinci kez açılırsa ekranda iki ada olmasın.
        using var mutex = new Mutex(true, "Notchland.Windows.TekKopya", out bool first);
        if (!first) return;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        /// Tek bir hata uygulamayı kapatmasın; günlüğe yaz, devam et.
        app.DispatcherUnhandledException += (_, e) => { Log(e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };

        var window = new IslandWindow();
        var tray = new Tray(window);
        app.Exit += (_, _) => { tray.Dispose(); window.Shutdown(); };
        window.Show();
        app.Run();
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try { File.AppendAllText(Path.Combine(Store.Dir, "hata.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n"); }
        catch { }
    }
}
