using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Notchland;

/// İki kaynak aynı anda çalarken her birini ayrı yönetir: kendi oynat/duraklat, sarma, döngü ve ses.
/// Kaynaklar Spotify + bir tarayıcı ya da iki ayrı tarayıcı (Chrome + Edge gibi) olabilir. Aynı tarayıcının sekmeleri
/// Windows'ta tek medya oturumu olarak göründüğü için ayrılamaz.
/// Oturumlar Windows'un medya denetimlerinden (SMTC), ses düzeyi uygulama başına Core Audio oturumlarından gelir.
sealed class DualSources
{
    public sealed class Source
    {
        public string Title = "", Artist = "", Label = "";
        public bool IsSpotify;
        public BitmapSource? Art;
        public bool IsPlaying, IsLooping;
        public double Volume = 1;
        public TimeSpan Position, Duration;
        public DateTimeOffset Stamp;
        public string[] Processes = Array.Empty<string>();
        public GlobalSystemMediaTransportControlsSession? Session;

        public TimeSpan Elapsed
        {
            get
            {
                var p = Position + (IsPlaying && Stamp != default ? DateTimeOffset.Now - Stamp : TimeSpan.Zero);
                return Duration > TimeSpan.Zero && p > Duration ? Duration : p;
            }
        }
    }

    readonly Dispatcher ui;
    GlobalSystemMediaTransportControlsSessionManager? manager;
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer loopTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<string, BitmapSource?> artCache = new();
    DateTimeOffset lastLoop;
    bool refreshing;

    /// Sağ yarı (taraf 0): Spotify, yoksa ikinci tarayıcı.
    public Source? Right { get; private set; }
    /// Sol yarı (taraf 1): tarayıcı.
    public Source? Left { get; private set; }
    /// 0 sağ, 1 sol; diğeri sessize alınmıştır.
    public int? Solo { get; private set; }
    double savedVolume;

    public bool IsDual => Right != null && Left != null;
    public bool AnyPlaying => Right?.IsPlaying == true || Left?.IsPlaying == true;
    public event Action? Changed;

    public DualSources(Dispatcher ui) => this.ui = ui;

    public async Task StartAsync()
    {
        try { manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception ex) { Program.Log(ex); return; }
        poll.Tick += async (_, _) => await RefreshAsync();
        loopTimer.Tick += (_, _) => LoopTick();
        poll.Start();
        loopTimer.Start();
        await RefreshAsync();
    }

    static readonly (string Key, string[] Processes, string Label)[] Browsers =
    {
        ("chrome", new[] { "chrome" }, "Chrome"), ("msedge", new[] { "msedge" }, "Edge"), ("edge", new[] { "msedge" }, "Edge"),
        ("firefox", new[] { "firefox" }, "Firefox"), ("brave", new[] { "brave" }, "Brave"), ("opera", new[] { "opera" }, "Opera"),
    };

    async Task RefreshAsync()
    {
        if (manager == null || refreshing) return;
        refreshing = true;
        try
        {
            var sessions = manager.GetSessions().ToList();
            var spotify = sessions.FirstOrDefault(s => s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
            // Her tarayıcı uygulamasından en çok bir oturum; çalanlar ve ekranda olanlar önde, yerler oynamasın.
            var shown = new[] { Left?.Label, Right?.Label };
            var browsers = new List<(GlobalSystemMediaTransportControlsSession Session, (string Key, string[] Processes, string Label) Match)>();
            foreach (var s in sessions.OrderByDescending(IsPlaying))
            {
                var id = s.SourceAppUserModelId.ToLowerInvariant();
                var match = Browsers.FirstOrDefault(b => id.Contains(b.Key));
                if (match.Key == null || browsers.Any(b => b.Match.Label == match.Label)) continue;
                browsers.Add((s, match));
            }
            browsers = browsers.OrderByDescending(b => IsPlaying(b.Session)).ThenByDescending(b => shown.Contains(b.Match.Label)).ToList();
            var leftPick = browsers.Count > 0 ? browsers[0] : default;
            var rightBrowser = spotify == null && browsers.Count > 1 ? browsers[1] : default;
            var oldLeft = Left; var oldRight = Right;
            Source? newLeft = leftPick.Session == null ? null : await ReadAsync(leftPick.Session, SamePrevious(oldLeft, oldRight, leftPick.Match.Label), leftPick.Match.Processes, leftPick.Match.Label, false);
            Source? newRight = spotify != null ? await ReadAsync(spotify, SamePrevious(oldLeft, oldRight, "Spotify"), new[] { "spotify" }, "Spotify", true)
                : rightBrowser.Session == null ? null : await ReadAsync(rightBrowser.Session, SamePrevious(oldLeft, oldRight, rightBrowser.Match.Label), rightBrowser.Match.Processes, rightBrowser.Match.Label, false);
            Left = newLeft;
            Right = newRight;
            if (Solo != null && !IsDual) Solo = null;
            Changed?.Invoke();
        }
        catch (Exception ex) { Program.Log(ex); }
        finally { refreshing = false; }
    }

    static Source? SamePrevious(Source? a, Source? b, string label) => a?.Label == label ? a : b?.Label == label ? b : null;

    static bool IsPlaying(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch { return false; }
    }

    async Task<Source> ReadAsync(GlobalSystemMediaTransportControlsSession session, Source? previous, string[] processes, string label, bool isSpotify)
    {
        var src = new Source { Session = session, Processes = processes, Label = label, IsSpotify = isSpotify, IsLooping = previous?.IsLooping ?? false };
        try
        {
            var p = await session.TryGetMediaPropertiesAsync();
            src.Title = p.Title ?? "";
            src.Artist = string.IsNullOrEmpty(p.Artist) ? p.AlbumArtist ?? "" : p.Artist;
            var key = session.SourceAppUserModelId + "|" + src.Title + "|" + src.Artist;
            if (artCache.TryGetValue(key, out var cached)) src.Art = cached;
            else
            {
                src.Art = p.Thumbnail == null ? null : await LoadAsync(p.Thumbnail);
                artCache.Clear();
                artCache[key] = src.Art;
            }
            // Parça değişince döngü kapanır; Mac'teki gibi.
            if (previous != null && previous.Title != src.Title) src.IsLooping = false;
            src.IsPlaying = IsPlaying(session);
            var t = session.GetTimelineProperties();
            src.Duration = t.EndTime - t.StartTime;
            src.Position = t.Position - t.StartTime;
            src.Stamp = t.LastUpdatedTime;
        }
        catch (Exception ex) { Program.Log(ex); }
        src.Volume = AudioSessions.GetVolume(processes) ?? previous?.Volume ?? 1;
        return src;
    }

    static async Task<BitmapSource?> LoadAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumb)
    {
        try
        {
            using var stream = await thumb.OpenReadAsync();
            using var input = stream.AsStreamForRead();
            var copy = new MemoryStream();
            await input.CopyToAsync(copy);
            copy.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = copy;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // MARK: - Eylemler

    public Source? Get(int side) => side == 0 ? Right : Left;

    public void PlayPause(int side)
    {
        var s = Get(side);
        if (s?.Session == null) return;
        s.IsPlaying = !s.IsPlaying;
        _ = s.Session.TryTogglePlayPauseAsync();
        Changed?.Invoke();
    }

    public void Skip(int side, bool forward)
    {
        var s = Get(side)?.Session;
        if (s == null) return;
        _ = forward ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync();
    }

    public void SeekBy(int side, double seconds)
    {
        var s = Get(side);
        if (s != null) Seek(s, s.Elapsed + TimeSpan.FromSeconds(seconds));
    }

    void Seek(Source s, TimeSpan to)
    {
        if (s.Duration > TimeSpan.Zero) to = TimeSpan.FromSeconds(Math.Clamp(to.TotalSeconds, 0, Math.Max(0, s.Duration.TotalSeconds - 1)));
        s.Position = to;
        s.Stamp = DateTimeOffset.Now;
        _ = s.Session?.TryChangePlaybackPositionAsync(to.Ticks);
    }

    public void ToggleLoop(int side)
    {
        var s = Get(side);
        if (s == null) return;
        s.IsLooping = !s.IsLooping;
        Changed?.Invoke();
    }

    /// Tarayıcılar tekrar modunu desteklemediği için sona yaklaşınca başa sarılır.
    void LoopTick()
    {
        foreach (var s in new[] { Right, Left })
        {
            if (s == null || !s.IsLooping || !s.IsPlaying || s.Duration <= TimeSpan.FromSeconds(3)) continue;
            if (s.Duration - s.Elapsed < TimeSpan.FromSeconds(0.6) && DateTimeOffset.Now - lastLoop > TimeSpan.FromSeconds(2))
            {
                lastLoop = DateTimeOffset.Now;
                Seek(s, TimeSpan.Zero);
            }
        }
    }

    public void SetVolume(int side, double value)
    {
        var s = Get(side);
        if (s == null) return;
        s.Volume = Math.Clamp(value, 0, 1);
        var processes = s.Processes;
        var level = (float)s.Volume;
        Task.Run(() => AudioSessions.SetVolume(processes, level));
        Changed?.Invoke();
    }

    public void ToggleSolo(int side)
    {
        int other = side == 0 ? 1 : 0;
        if (Solo is int current)
        {
            SetVolume(current == 0 ? 1 : 0, savedVolume);
            Solo = null;
            if (current == side) { Changed?.Invoke(); return; }
        }
        savedVolume = Get(other)?.Volume ?? 1;
        SetVolume(other, 0);
        Solo = side;
        Changed?.Invoke();
    }
}

/// Uygulama başına ses düzeyi: varsayılan çıkış aygıtındaki oturumlardan, işlem adına göre bulunur.
/// Tarayıcıların birçok alt işlemi olduğundan aynı adlı tüm oturumlara yazılır.
static class AudioSessions
{
    public static float? GetVolume(string[] processes)
    {
        float? best = null;
        Each(processes, vol =>
        {
            if (vol.GetMasterVolume(out var level) == 0) best = Math.Max(best ?? 0, level);
        });
        return best;
    }

    public static void SetVolume(string[] processes, float level)
    {
        var ctx = Guid.Empty;
        Each(processes, vol => vol.SetMasterVolume(level, ref ctx));
    }

    static void Each(string[] processes, Action<ISimpleAudioVolume> action)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out var obj) != 0) return;
            var manager = (IAudioSessionManager2)obj;
            if (manager.GetSessionEnumerator(out var list) != 0) return;
            list.GetCount(out var count);
            for (int i = 0; i < count; i++)
            {
                if (list.GetSession(i, out var control) != 0) continue;
                control.GetProcessId(out var pid);
                string name;
                try { name = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); }
                catch { continue; }
                if (processes.Contains(name) && control is ISimpleAudioVolume vol) action(vol);
            }
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr groupId, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr groupId, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator list);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr value, ref Guid context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(ref Guid param, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
    }
}
