using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Notchland;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        /// İkinci kez açılırsa ekranda iki ada olmasın. Güncellemeden sonra açılan yeni sürüm ise
        /// eskisinin kapanmasını bekler.
        int updated = Array.IndexOf(args, "--updated");
        using var mutex = new Mutex(true, "Notchland.Windows.TekKopya", out bool first);
        if (!first)
        {
            if (updated < 0) return;
            try { if (!mutex.WaitOne(TimeSpan.FromSeconds(20))) return; }
            catch (AbandonedMutexException) { }
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        /// Tek bir hata uygulamayı kapatmasın; günlüğe yaz, devam et.
        app.DispatcherUnhandledException += (_, e) => { Log(e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };

        var window = new IslandWindow();
        var tray = new Tray(window);
        app.Exit += (_, _) => { tray.Dispose(); window.Shutdown(); };
        if (updated >= 0 && updated + 1 < args.Length)
            window.Loaded += (_, _) => window.Notify("Notchland güncellendi", $"Sürüm {args[updated + 1]}", seconds: 6);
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
