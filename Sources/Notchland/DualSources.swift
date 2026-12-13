import AppKit
import SwiftUI

/// Spotify ve tarayıcıdaki videoyu birbirinden bağımsız yönetir: ikisi aynı anda çalarken
/// her birinin kendi ses düzeyi ve oynat/duraklat düğmesi olsun diye.
/// Spotify'a kendi betik arayüzünden, videoya sekmedeki `<video>` öğesine JavaScript göndererek ulaşılır.
/// İlk kullanımda macOS Otomasyon izni sorar; tarayıcıda ayrıca "Apple Events'ten JavaScript'e izin ver" açılmalıdır.
@MainActor
@Observable
final class DualSources {
    /// Kapalı çentik de aynı veriyi gösterdiği için tek örnek paylaşılır.
    static let shared = DualSources()

    struct Source: Equatable {
        var title: String
        var artist = ""
        var artworkURL: URL?
        var isPlaying: Bool
        var volume: Double
        /// Video sekmesi bulundu ama tarayıcı JavaScript'e izin vermiyor.
        var needsSetup = false
        var isLooping = false
        /// Saniye; `stamp` okunduğu an, çalarken aradaki süre eklenir.
        var position = 0.0
        var duration = 0.0
        var stamp = Date()

        func elapsed(at date: Date) -> Double {
            let value = position + (isPlaying ? date.timeIntervalSince(stamp) : 0)
            return duration > 0 ? min(value, duration) : value
        }

        var line: String { artist.isEmpty ? title : "\(title) · \(artist)" }
    }

    /// Hangi taraf tek başına dinleniyor (0 Spotify, 1 tarayıcı); diğeri sessize alınır, çıkınca eski sesine döner.
    private(set) var solo: Int?
    @ObservationIgnored private var savedVolume = 0.0
    private(set) var artwork: NSImage?
    @ObservationIgnored private var artworkLoaded: URL?

    private(set) var spotify: Source?
    private(set) var browser: Source?
    private(set) var browserID: String?

    /// İki kaynak da varsa ikinci satır gösterilir.
    var isDual: Bool { spotify != nil && browser != nil }

    func refresh() async {
        // İkisi de açık değilse betik çalıştırmaya gerek yok.
        let spotifyOpen = !NSRunningApplication.runningApplications(withBundleIdentifier: "com.spotify.client").isEmpty
        let browserOpen = MediaController.browserIDs.contains { !NSRunningApplication.runningApplications(withBundleIdentifier: $0).isEmpty }
        guard spotifyOpen, browserOpen else {
            if spotify != nil { spotify = nil }
            if browser != nil { browser = nil }
            return
        }
        async let s = Task.detached(priority: .utility) { Self.readSpotify() }.value
        async let b = Task.detached(priority: .utility) { Self.readBrowser(action: "state", value: 0) }.value
        let (spot, web) = await (s, b)
        if spotify != spot { spotify = spot }
        loadArtwork(spot?.artworkURL)
        if browser != web?.source { browser = web?.source }
        browserID = web?.bundleID
    }

    private func loadArtwork(_ url: URL?) {
        guard url != artworkLoaded else { return }
        artworkLoaded = url
        guard let url else { artwork = nil; return }
        Task {
            let data = try? await URLSession.shared.data(from: url).0
            guard artworkLoaded == url else { return }
            artwork = data.flatMap(NSImage.init(data:))
        }
    }

    func skipSpotify(_ forward: Bool) {
        Task.detached { _ = Self.osa("Application('Spotify').\(forward ? "nextTrack" : "previousTrack")()") }
    }

    /// Videoda önceki/sonraki parça yok; yerine 10 sn geri/ileri sarılır.
    func seekBrowser(_ seconds: Double) {
        Task.detached { _ = Self.readBrowser(action: "seek", value: seconds) }
    }

    func toggleSolo(_ side: Int) {
        let other = side == 0 ? 1 : 0
        if let current = solo {
            restore(side: current == 0 ? 1 : 0)
            solo = nil
            if current == side { return }
        }
        savedVolume = (other == 0 ? spotify?.volume : browser?.volume) ?? 0
        setVolume(side: other, 0)
        solo = side
    }

    private func restore(side: Int) { setVolume(side: side, savedVolume) }

    private func setVolume(side: Int, _ value: Double) {
        if side == 0 { setSpotifyVolume(value) } else { setBrowserVolume(value) }
    }

    func toggleSpotifyLoop() {
        spotify?.isLooping.toggle()
        Task.detached { _ = Self.osa("const a = Application('Spotify'); a.repeating = !a.repeating()") }
    }

    func toggleBrowserLoop() {
        browser?.isLooping.toggle()
        Task.detached { _ = Self.readBrowser(action: "loop", value: 0) }
    }

    func toggleSpotify() {
        Task.detached { _ = Self.osa("Application('Spotify').playpause()") }
        spotify?.isPlaying.toggle()
    }

    func setSpotifyVolume(_ value: Double) {
        spotify?.volume = value
        let level = Int((value * 100).rounded())
        Task.detached { _ = Self.osa("Application('Spotify').soundVolume = \(level)") }
    }

    func toggleBrowser() {
        browser?.isPlaying.toggle()
        Task.detached { _ = Self.readBrowser(action: "toggle", value: 0) }
    }

    func setBrowserVolume(_ value: Double) {
        browser?.volume = value
        Task.detached { _ = Self.readBrowser(action: "volume", value: value) }
    }

    // MARK: - Betik köprüsü

    nonisolated private static func osa(_ script: String, args: [String] = []) -> String? {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        task.arguments = ["-l", "JavaScript", "-e", script] + args
        let output = Pipe()
        task.standardOutput = output
        task.standardError = FileHandle.nullDevice
        do { try task.run() } catch { return nil }
        let data = output.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        guard task.terminationStatus == 0 else { return nil }
        return String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    nonisolated private static func readSpotify() -> Source? {
        // Çalışmıyorsa betik çalıştırılmaz: Spotify'ı kendiliğinden açmasın.
        guard !NSRunningApplication.runningApplications(withBundleIdentifier: "com.spotify.client").isEmpty else { return nil }
        let script = """
        const app = Application('com.spotify.client');
        const state = app.playerState();
        if (state === 'stopped') { '' } else {
          JSON.stringify({n: app.currentTrack.name(), a: app.currentTrack.artist(), u: app.currentTrack.artworkUrl(), r: app.repeating(), d: app.currentTrack.duration() / 1000, t: app.playerPosition(), p: state === 'playing', v: app.soundVolume()});
        }
        """
        guard let text = osa(script), !text.isEmpty,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { return nil }
        let name = json["n"] as? String ?? ""
        let artist = json["a"] as? String ?? ""
        return Source(title: name, artist: artist,
                      artworkURL: (json["u"] as? String).flatMap(URL.init(string:)),
                      isPlaying: json["p"] as? Bool ?? false,
                      volume: (json["v"] as? Double ?? 0) / 100, isLooping: json["r"] as? Bool ?? false,
                      position: json["t"] as? Double ?? 0, duration: json["d"] as? Double ?? 0)
    }

    nonisolated private static let videoHostPattern = "youtube\\\\.com|youtu\\\\.be|tiktok\\\\.com|instagram\\\\.com|twitch\\\\.tv|vimeo\\\\.com|twitter\\\\.com|x\\\\.com|facebook\\\\.com"

    /// Sekme başlığından "(142) " bildirim sayısını ve " - YouTube" gibi site ekini atar.
    nonisolated private static func cleanTitle(_ raw: String) -> String {
        var title = raw.replacingOccurrences(of: #"^\(\d+\)\s*"#, with: "", options: .regularExpression)
        title = title.replacingOccurrences(of: #"\s[-–|]\s(YouTube|TikTok|Instagram|Twitch|Vimeo|Facebook|X)$"#, with: "", options: .regularExpression)
        return title
    }

    /// Tarayıcılarda video sekmesi bulup `<video>` üzerinde işlem yapar. Çalan videoyu, yoksa ilk videoyu seçer.
    nonisolated private static func readBrowser(action: String, value: Double) -> (source: Source, bundleID: String)? {
        let browsers = MediaController.browserIDs.filter { $0 != "org.mozilla.firefox" }
        for id in browsers where !NSRunningApplication.runningApplications(withBundleIdentifier: id).isEmpty {
            if let found = readBrowser(id, action: action, value: value) { return (found, id) }
        }
        return nil
    }

    nonisolated private static func readBrowser(_ bundleID: String, action: String, value: Double) -> Source? {
        let script = """
        function run(argv) {
          const app = Application(argv[0]);
          const safari = argv[0] === 'com.apple.Safari';
          const hosts = new RegExp('\(videoHostPattern)');
          const action = argv[1], value = parseFloat(argv[2]);
          const js = "(function(){var v=document.querySelector('video');if(!v)return '';" +
            (action === 'seek' ? "v.currentTime=Math.max(0,v.currentTime+" + value + ");" : "") +
            (action === 'loop' ? "v.loop=!v.loop;" : "") +
            (action === 'toggle' ? "if(v.paused){v.play()}else{v.pause()}" : "") +
            (action === 'volume' ? "v.muted=false;v.volume=" + value + ";" : "") +
            "return JSON.stringify({p:!v.paused,v:v.muted?0:v.volume,t:document.title,c:v.currentTime,l:v.loop,d:isFinite(v.duration)?v.duration:0})})()";
          let best = null, blocked = null;
          app.windows().forEach(w => {
            w.tabs().forEach(t => {
              let url = '';
              try { url = t.url() } catch (e) { return }
              if (!hosts.test(url)) return;
              let out = '';
              try { out = safari ? app.doJavaScript(js, {in: t}) : t.execute({javascript: js}) }
              catch (e) { blocked = blocked || {p: false, v: 0, t: (safari ? t.name() : t.title()), setup: true}; return }
              if (!out) return;
              const info = JSON.parse(out);
              if (!best || (info.p && !best.p)) best = info;
            });
          });
          return JSON.stringify(best || blocked || null);
        }
        """
        guard let text = osa(script, args: [bundleID, action, String(value)]), text != "null", !text.isEmpty,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { return nil }
        return Source(title: cleanTitle(json["t"] as? String ?? "Video"),
                      isPlaying: json["p"] as? Bool ?? false,
                      volume: json["v"] as? Double ?? 1,
                      needsSetup: json["setup"] as? Bool ?? false, isLooping: json["l"] as? Bool ?? false,
                      position: json["c"] as? Double ?? 0, duration: json["d"] as? Double ?? 0)
    }
}

/// Tek oynatıcı görünümünün sağındaki kart: ana oynatıcıda zaten görünen kaynak tekrarlanmaz,
/// yalnızca diğeri (kapak, önceki/sonraki, oynat, ses ve ilerleme çizelgesi) gösterilir.
struct DualSourceStrip: View {
    let sources: DualSources
    let browserID: String?
    /// Ana oynatıcının uygulaması; o kaynağın kartı gizlenir.
    let mainBundleID: String?
    var showPlayers: (() -> Void)?

    private var mainIsSpotify: Bool { mainBundleID == "com.spotify.client" }
    private var mainIsBrowser: Bool { MediaController.browserIDs.contains(mainBundleID ?? "") }

    var body: some View {
        VStack(spacing: 8) {
            if let s = sources.spotify, !mainIsSpotify {
                SourceCard(icon: SourceAppIcon.icon(for: "com.spotify.client"), artwork: sources.artwork, source: s,
                           backSymbol: "backward.fill", forwardSymbol: "forward.fill",
                           back: { sources.skipSpotify(false) }, forward: { sources.skipSpotify(true) },
                           toggle: sources.toggleSpotify, setVolume: sources.setSpotifyVolume)
            }
            if let b = sources.browser, !mainIsBrowser {
                SourceCard(icon: SourceAppIcon.icon(for: browserID), artwork: nil, source: b,
                           backSymbol: "gobackward.10", forwardSymbol: "goforward.10",
                           back: { sources.seekBrowser(-10) }, forward: { sources.seekBrowser(10) },
                           toggle: sources.toggleBrowser, setVolume: sources.setBrowserVolume)
            }
        }
        .frame(width: 168)
        .frame(maxHeight: .infinity)
        .overlay(alignment: .topTrailing) {
            if let showPlayers {
                Button(action: showPlayers) {
                    Image(systemName: "rectangle.split.2x1").font(.system(size: 10)).foregroundStyle(.white.opacity(0.5)).padding(5)
                }
                .buttonStyle(.plain)
                .help("İki oynatıcı görünümü")
            }
        }
    }
}

private struct SourceCard: View {
    let icon: NSImage?
    let artwork: NSImage?
    let source: DualSources.Source
    let backSymbol: String
    let forwardSymbol: String
    let back: () -> Void
    let forward: () -> Void
    let toggle: () -> Void
    let setVolume: (Double) -> Void
    @State private var dragging: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 8) {
                Group {
                    if let artwork {
                        Image(nsImage: artwork).resizable().scaledToFill()
                    } else if let icon {
                        Image(nsImage: icon).resizable().scaledToFit().padding(8)
                    } else {
                        Image(systemName: "play.rectangle.fill").foregroundStyle(.white.opacity(0.4))
                    }
                }
                .frame(width: 42, height: 42)
                .background(Color.white.opacity(0.08))
                .clipShape(RoundedRectangle(cornerRadius: 9))
                VStack(alignment: .leading, spacing: 1) {
                    Text(source.title).font(.system(size: 11, weight: .semibold)).lineLimit(2).foregroundStyle(.white)
                    if !source.artist.isEmpty {
                        Text(source.artist).font(.system(size: 10)).lineLimit(1).foregroundStyle(.white.opacity(0.55))
                    }
                }
                Spacer(minLength: 0)
            }

            if source.needsSetup {
                Text("Tarayıcıda \"Apple Events'ten JavaScript'e izin ver\" açık olmalı")
                    .font(.system(size: 9)).foregroundStyle(.white.opacity(0.5)).lineLimit(3)
            } else {
                HStack(spacing: 16) {
                    Spacer(minLength: 0)
                    Button(action: back) { Image(systemName: backSymbol).font(.system(size: 12)) }.buttonStyle(.plain)
                    Button(action: toggle) {
                        Image(systemName: source.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 11, weight: .bold)).foregroundStyle(.black)
                            .frame(width: 26, height: 26).background(Circle().fill(.white))
                    }
                    .buttonStyle(.plain)
                    Button(action: forward) { Image(systemName: forwardSymbol).font(.system(size: 12)) }.buttonStyle(.plain)
                    Spacer(minLength: 0)
                }
                .foregroundStyle(.white)

                if source.duration > 0 {
                    TimelineView(.periodic(from: .now, by: 1)) { context in
                        let now = source.elapsed(at: context.date)
                        VStack(spacing: 2) {
                            GeometryReader { geo in
                                ZStack(alignment: .leading) {
                                    Capsule().fill(.white.opacity(0.18))
                                    Capsule().fill(.white.opacity(0.85)).frame(width: geo.size.width * min(max(now / source.duration, 0), 1))
                                }
                            }
                            .frame(height: 3)
                            HStack {
                                Text(Self.format(now))
                                Spacer()
                                Text(Self.format(source.duration))
                            }
                            .font(.system(size: 8)).monospacedDigit().foregroundStyle(.white.opacity(0.45))
                        }
                    }
                }

                HStack(spacing: 4) {
                    Image(systemName: "speaker.fill").font(.system(size: 7))
                    VolumeBar(value: dragging ?? source.volume) { dragging = $0 } commit: {
                        setVolume($0)
                        dragging = nil
                    }
                    .frame(maxWidth: 90)
                    Image(systemName: "speaker.wave.3.fill").font(.system(size: 7))
                }
                .frame(maxWidth: .infinity)
                .foregroundStyle(.white.opacity(0.5))
            }
        }
        .padding(9)
        .frame(maxHeight: .infinity)
        .background(RoundedRectangle(cornerRadius: 14).fill(.white.opacity(0.08)))
    }

    static func format(_ t: Double) -> String {
        let s = Int(t.rounded())
        return s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s % 3600 / 60, s % 60) : String(format: "%d:%02d", s / 60, s % 60)
    }
}

/// İki kaynak da çalarken panelin tamamı: solda tarayıcı, sağda Spotify; her birinin kapağı, kontrolleri, sesi ve SOLO'su.
struct DualPlayerView: View {
    let sources: DualSources
    let browserArtwork: NSImage?
    let browserID: String?
    let classicView: () -> Void
    /// MP3/MP4 indirme: durum ve eylemler pencere denetleyicisinden gelir.
    let isDownloading: Bool
    let download: (FileFormat) -> Void
    let cancelDownload: () -> Void

    var body: some View {
        HStack(spacing: 0) {
            if let b = sources.browser {
                Pane(label: "Tarayıcı", dot: .red, icon: SourceAppIcon.icon(for: browserID), artwork: browserArtwork, source: b,
                     isSolo: sources.solo == 1, back: { sources.seekBrowser(-10) }, forward: { sources.seekBrowser(10) },
                     backSymbol: "gobackward.10", forwardSymbol: "goforward.10",
                     toggle: sources.toggleBrowser, setVolume: sources.setBrowserVolume, solo: { sources.toggleSolo(1) },
                     toggleLoop: sources.toggleBrowserLoop,
                     downloads: Downloads(isActive: isDownloading, start: download, cancel: cancelDownload))
            }
            VStack {
                Rectangle().fill(.white.opacity(0.1)).frame(width: 1)
                Button(action: classicView) {
                    Image(systemName: "rectangle.lefthalf.inset.filled").font(.system(size: 11)).foregroundStyle(.white.opacity(0.5))
                        .padding(6)
                }
                .buttonStyle(.plain)
                .help("Tek oynatıcı görünümü (sözler, sıra, indirme)")
                Rectangle().fill(.white.opacity(0.1)).frame(width: 1)
            }
            .padding(.horizontal, 10)
            if let s = sources.spotify {
                Pane(label: "Spotify", dot: .green, icon: SourceAppIcon.icon(for: "com.spotify.client"), artwork: sources.artwork, source: s,
                     isSolo: sources.solo == 0, back: { sources.skipSpotify(false) }, forward: { sources.skipSpotify(true) },
                     backSymbol: "backward.fill", forwardSymbol: "forward.fill",
                     toggle: sources.toggleSpotify, setVolume: sources.setSpotifyVolume, solo: { sources.toggleSolo(0) },
                     toggleLoop: sources.toggleSpotifyLoop, downloads: nil)
            }
        }
    }
}

private struct Downloads {
    let isActive: Bool
    let start: (FileFormat) -> Void
    let cancel: () -> Void
}

private struct Pane: View {
    let label: String
    let dot: Color
    let icon: NSImage?
    let artwork: NSImage?
    let source: DualSources.Source
    let isSolo: Bool
    let back: () -> Void
    let forward: () -> Void
    let backSymbol: String
    let forwardSymbol: String
    let toggle: () -> Void
    let setVolume: (Double) -> Void
    let solo: () -> Void
    let toggleLoop: () -> Void
    let downloads: Downloads?
    @State private var dragging: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                if let icon { Image(nsImage: icon).resizable().frame(width: 14, height: 14) }
                Text(label.uppercased()).font(.system(size: 10, weight: .semibold)).tracking(0.7)
                if let downloads, !source.needsSetup {
                    if downloads.isActive {
                        Button(action: downloads.cancel) {
                            Label("İptal", systemImage: "xmark").font(.system(size: 9, weight: .bold))
                                .padding(.horizontal, 6).padding(.vertical, 2)
                                .background(Color.red.opacity(0.55), in: Capsule())
                        }
                        .buttonStyle(.plain)
                        .foregroundStyle(.white)
                    } else {
                        ForEach([FileFormat.mp3, .mp4], id: \.self) { format in
                            Button { downloads.start(format) } label: {
                                Text(format.title).font(.system(size: 9, weight: .bold))
                                    .padding(.horizontal, 6).padding(.vertical, 2)
                                    .background(Color.white.opacity(0.14), in: Capsule())
                            }
                            .buttonStyle(.plain)
                            .foregroundStyle(.white)
                            .help("Bu videoyu \(format.title) olarak indir")
                        }
                    }
                }
                Spacer(minLength: 0)
                Circle().fill(source.isPlaying ? dot : .white.opacity(0.3)).frame(width: 6, height: 6)
            }
            .foregroundStyle(.white.opacity(0.6))

            HStack(spacing: 10) {
                Group {
                    if let artwork {
                        Image(nsImage: artwork).resizable().scaledToFill()
                    } else {
                        Image(systemName: "play.rectangle.fill").font(.system(size: 20)).foregroundStyle(.white.opacity(0.4))
                    }
                }
                .frame(width: 60, height: 60)
                .background(Color.white.opacity(0.08))
                .clipShape(RoundedRectangle(cornerRadius: 10))
                VStack(alignment: .leading, spacing: 2) {
                    Text(source.title).font(.system(size: 13, weight: .semibold)).lineLimit(2).foregroundStyle(.white)
                    if !source.artist.isEmpty {
                        Text(source.artist).font(.system(size: 11)).lineLimit(1).foregroundStyle(.white.opacity(0.55))
                    }
                }
                Spacer(minLength: 0)
            }

            if source.needsSetup {
                Text("Tarayıcıda \"Apple Events'ten JavaScript'e izin ver\" açık olmalı")
                    .font(.system(size: 10)).foregroundStyle(.white.opacity(0.5))
            } else {
                HStack(spacing: 14) {
                    Spacer(minLength: 0)
                    Button(action: back) { Image(systemName: backSymbol).font(.system(size: 14)) }.buttonStyle(.plain)
                    Button(action: toggle) {
                        Image(systemName: source.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 13, weight: .bold)).foregroundStyle(.black)
                            .frame(width: 30, height: 30).background(Circle().fill(.white))
                    }
                    .buttonStyle(.plain)
                    Button(action: forward) { Image(systemName: forwardSymbol).font(.system(size: 14)) }.buttonStyle(.plain)
                    Button(action: toggleLoop) {
                        Image(systemName: "repeat").font(.system(size: 13, weight: .semibold))
                            .foregroundStyle(source.isLooping ? Color.white : Color.white.opacity(0.4))
                    }
                    .buttonStyle(.plain)
                    .help("Döngü")
                    Spacer(minLength: 0)
                    Button(action: solo) {
                        Text("SOLO").font(.system(size: 9, weight: .bold))
                            .foregroundStyle(isSolo ? .black : .white.opacity(0.6))
                            .padding(.horizontal, 7).padding(.vertical, 3)
                            .background(Capsule().fill(isSolo ? Color.white : Color.white.opacity(0.1)))
                    }
                    .buttonStyle(.plain)
                    .help("Yalnızca bunu dinle, diğerini sustur")
                }
                .foregroundStyle(.white)
                HStack(spacing: 6) {
                    Image(systemName: "speaker.fill").font(.system(size: 9))
                    VolumeBar(value: dragging ?? source.volume) { dragging = $0 } commit: {
                        setVolume($0)
                        dragging = nil
                    }
                    Text("\(Int(((dragging ?? source.volume) * 100).rounded()))%").font(.system(size: 9)).monospacedDigit()
                        .frame(width: 26, alignment: .trailing)
                }
                .foregroundStyle(.white.opacity(0.55))
            }
        }
        .frame(maxWidth: .infinity)
    }
}

private struct VolumeBar: View {
    let value: Double
    let change: (Double) -> Void
    let commit: (Double) -> Void

    var body: some View {
        GeometryReader { geo in
            let level = { (x: CGFloat) in Double(min(max(x / geo.size.width, 0), 1)) }
            ZStack(alignment: .leading) {
                Capsule().fill(.white.opacity(0.18)).frame(height: 4)
                Capsule().fill(.white.opacity(0.9)).frame(width: max(4, geo.size.width * value), height: 4)
            }
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { change(level($0.location.x)) }
                .onEnded { commit(level($0.location.x)) })
        }
        .frame(height: 16)
    }
}

/// Kapalı çentiğin iki yanında küçük haplar: solda tarayıcı (kırmızı), sağda Spotify (yeşil).
struct DualPills: View {
    let sources: DualSources
    /// Tarayıcı videosunun kapağı (sistem medya bilgisinden); yoksa tarayıcının simgesi.
    let browserArtwork: NSImage?
    let notchWidth: CGFloat
    let notchHeight: CGFloat

    static func earWidth(notchHeight: CGFloat) -> CGFloat { max(notchHeight, 24) + 8 }

    var body: some View {
        let ear = Self.earWidth(notchHeight: notchHeight)
        HStack(spacing: 0) {
            pill(cover: browserArtwork, icon: SourceAppIcon.icon(for: sources.browserID), color: .red, playing: sources.browser?.isPlaying == true)
                .frame(width: ear)
            Color.clear.frame(width: notchWidth)
            pill(cover: sources.artwork, icon: SourceAppIcon.icon(for: "com.spotify.client"), color: .green, playing: sources.spotify?.isPlaying == true)
                .frame(width: ear)
        }
        .frame(height: notchHeight)
    }

    /// Çentik eskisi kadar kalır; hap kulağı doldurur: büyük kapak, kaynağın renginde halka.
    private func pill(cover: NSImage?, icon: NSImage?, color: Color, playing: Bool) -> some View {
        let side = max(notchHeight - 6, 20)
        return Group {
            if let cover {
                Image(nsImage: cover).resizable().scaledToFill()
            } else if let icon {
                Image(nsImage: icon).resizable().scaledToFit().padding(5)
            } else {
                Color.white.opacity(0.15)
            }
        }
        .frame(width: side, height: side)
        .background(Color.white.opacity(0.1))
        .clipShape(RoundedRectangle(cornerRadius: side * 0.3))
        .overlay(RoundedRectangle(cornerRadius: side * 0.3).strokeBorder(color.opacity(playing ? 0.9 : 0.35), lineWidth: 1.5))
        .opacity(playing ? 1 : 0.6)
        .overlay(alignment: .bottomTrailing) {
            MiniBars(color: color, playing: playing)
                .scaleEffect(0.7)
                .padding(3)
                .background(Capsule().fill(.black.opacity(0.65)))
                .offset(x: 3, y: 3)
                .opacity(playing ? 1 : 0)
        }
    }
}

/// Çalarken oynayan, duraklayınca sakinleşen dört çubuk; gerçek ses analizi değil, yalnızca durum göstergesi.
private struct MiniBars: View {
    let color: Color
    let playing: Bool

    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 20, paused: !playing)) { context in
            let t = context.date.timeIntervalSinceReferenceDate
            HStack(spacing: 2) {
                ForEach(0..<4, id: \.self) { i in
                    let wave = playing ? (sin(t * 6 + Double(i) * 1.3) + 1) / 2 : 0.15
                    Capsule().fill(color).frame(width: 2, height: 3 + 8 * wave)
                }
            }
            .frame(height: 12)
        }
    }
}
