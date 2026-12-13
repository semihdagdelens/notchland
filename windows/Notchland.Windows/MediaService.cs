using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Notchland;

/// Sistem genelinde çalan medya: Spotify, tarayıcıdaki YouTube, Medya Oynatıcı…
/// Windows bunu Mac'in aksine genel bir API ile veriyor (GlobalSystemMediaTransportControls).
sealed class MediaService
{
    readonly Dispatcher ui;
    GlobalSystemMediaTransportControlsSessionManager? manager;
    GlobalSystemMediaTransportControlsSession? session;

    public bool HasMedia { get; private set; }
    public bool IsPlaying { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Source { get; private set; } = "";
    public BitmapSource? Artwork { get; private set; }
    public Color Accent { get; private set; } = Color.FromRgb(0x5A, 0xC8, 0xFA);

    TimeSpan position, duration;
    DateTimeOffset positionStamp;

    public event Action? Changed;

    public MediaService(Dispatcher ui) => this.ui = ui;

    public async Task StartAsync()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => ui.InvokeAsync(Attach);
            Attach();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    /// Saniye saniye ilerleyen konum; Windows konumu yalnızca ara sıra bildirir.
    public TimeSpan Position
    {
        get
        {
            var p = position;
            if (IsPlaying && positionStamp != default) p += DateTimeOffset.Now - positionStamp;
            return duration > TimeSpan.Zero && p > duration ? duration : p;
        }
    }

    public TimeSpan Duration => duration;

    void Attach()
    {
        if (session != null)
        {
            session.MediaPropertiesChanged -= OnProps;
            session.PlaybackInfoChanged -= OnPlayback;
            session.TimelinePropertiesChanged -= OnTimeline;
        }
        session = manager?.GetCurrentSession();
        if (session == null)
        {
            HasMedia = false;
            IsPlaying = false;
            Artwork = null;
            Changed?.Invoke();
            return;
        }
        session.MediaPropertiesChanged += OnProps;
        session.PlaybackInfoChanged += OnPlayback;
        session.TimelinePropertiesChanged += OnTimeline;
        Source = FriendlySource(session.SourceAppUserModelId);
        ReadPlayback();
        ReadTimeline();
        _ = ReadPropertiesAsync();
    }

    void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        ui.InvokeAsync(async () => await ReadPropertiesAsync());

    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) =>
        ui.InvokeAsync(() => { ReadPlayback(); Changed?.Invoke(); });

    void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) =>
        ui.InvokeAsync(() => { ReadTimeline(); Changed?.Invoke(); });

    void ReadPlayback()
    {
        try
        {
            var info = session?.GetPlaybackInfo();
            IsPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch { IsPlaying = false; }
    }

    void ReadTimeline()
    {
        try
        {
            var t = session?.GetTimelineProperties();
            if (t == null) return;
            duration = t.EndTime - t.StartTime;
            position = t.Position - t.StartTime;
            positionStamp = t.LastUpdatedTime;
        }
        catch { }
    }

    async Task ReadPropertiesAsync()
    {
        var s = session;
        if (s == null) return;
        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (s != session) return;
            if (IsLooping && (Title != (p.Title ?? ""))) { IsLooping = false; loopTimer.Stop(); }
            Title = p.Title ?? "";
            Artist = string.IsNullOrEmpty(p.Artist) ? p.AlbumArtist ?? "" : p.Artist;
            HasMedia = Title.Length > 0;
            Artwork = null;
            if (p.Thumbnail != null)
            {
                using var stream = await p.Thumbnail.OpenReadAsync();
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
                Artwork = bmp;
                Accent = Palette.Dominant(bmp);
            }
        }
        catch (Exception ex) { Program.Log(ex); }
        Changed?.Invoke();
    }

    /// Döngü: Windows'ta tarayıcı oturumları tekrar modunu desteklemez; Mac'teki gibi sona yaklaşınca başa sarılır.
    public bool IsLooping { get; private set; }
    readonly DispatcherTimer loopTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    DateTimeOffset lastLoop;
    bool loopWired;

    public void ToggleLoop()
    {
        IsLooping = !IsLooping;
        if (!loopWired)
        {
            loopWired = true;
            loopTimer.Tick += (_, _) => LoopTick();
        }
        if (IsLooping) loopTimer.Start(); else loopTimer.Stop();
        Changed?.Invoke();
    }

    void LoopTick()
    {
        if (!IsPlaying || duration <= TimeSpan.FromSeconds(3)) return;
        if (duration - Position < TimeSpan.FromSeconds(0.6) && DateTimeOffset.Now - lastLoop > TimeSpan.FromSeconds(2))
        {
            lastLoop = DateTimeOffset.Now;
            Seek(TimeSpan.Zero);
        }
    }

    /// Konuma git; konum hemen güncellenir ki çubuk geri sıçramasın.
    public void Seek(TimeSpan to)
    {
        if (duration > TimeSpan.Zero) to = TimeSpan.FromSeconds(Math.Clamp(to.TotalSeconds, 0, Math.Max(0, duration.TotalSeconds - 1)));
        position = to;
        positionStamp = DateTimeOffset.Now;
        _ = session?.TryChangePlaybackPositionAsync((long)(to.Ticks));
    }

    public void SeekBy(double seconds) => Seek(Position + TimeSpan.FromSeconds(seconds));

    public void PlayPause() => _ = session?.TryTogglePlayPauseAsync();
    public void Next() => _ = session?.TrySkipNextAsync();
    public void Previous() => _ = session?.TrySkipPreviousAsync();

    static string FriendlySource(string id)
    {
        var s = id.ToLowerInvariant();
        if (s.Contains("spotify")) return "Spotify";
        if (s.Contains("chrome")) return "Chrome";
        if (s.Contains("msedge")) return "Edge";
        if (s.Contains("firefox")) return "Firefox";
        if (s.Contains("opera")) return "Opera";
        if (s.Contains("zune") || s.Contains("media")) return "Medya Oynatıcı";
        if (s.Contains("vlc")) return "VLC";
        var name = Path.GetFileNameWithoutExtension(id);
        return name.Contains('!') ? name[..name.IndexOf('!')] : name;
    }
}
