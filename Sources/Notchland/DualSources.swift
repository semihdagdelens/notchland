import AppKit
import SwiftUI

/// Aynı anda çalan iki kaynağı birbirinden bağımsız yönetir: kaynak Spotify da olabilir, tarayıcıdaki herhangi bir
/// video sekmesi de (iki ayrı sekme: maç + YouTube Music gibi). Her birinin kendi ses düzeyi ve oynat/duraklat düğmesi var.
/// Spotify'a kendi betik arayüzünden, sekmelere `<video>` öğesine JavaScript göndererek ulaşılır.
/// İlk kullanımda macOS Otomasyon izni sorar; tarayıcıda ayrıca "Apple Events'ten JavaScript'e izin ver" açılmalıdır.
@MainActor
@Observable
final class DualSources {
    /// Kapalı çentik de aynı veriyi gösterdiği için tek örnek paylaşılır.
    static let shared = DualSources()
    static let spotifyBundleID = "com.spotify.client"

    struct Source: Equatable, Identifiable {
        enum Kind { case spotify, web }
        /// "spotify" ya da "web:<tarayıcı>|<adres>": sekme sırası değişse de aynı kaynak tanınır.
        var id: String
        var kind: Kind
        var bundleID: String
        var url = ""
        /// "Spotify", "YouTube", "YouTube Music" gibi kısa kaynak adı.
        var label: String
        var title: String
        var artist = ""
        var artworkURL: URL?
        var isPlaying = false
        var volume = 1.0
        /// Video sekmesi bulundu ama tarayıcı JavaScript'e izin vermiyor.
        var needsSetup = false
        var isLooping = false
        /// Saniye; `stamp` okunduğu an, çalarken aradaki süre eklenir.
        var position = 0.0
        var duration = 0.0
        var stamp = Date()

        var isSpotify: Bool { kind == .spotify }

        func elapsed(at date: Date) -> Double {
            let value = position + (isPlaying ? date.timeIntervalSince(stamp) : 0)
            return duration > 0 ? min(value, duration) : value
        }

        var line: String { artist.isEmpty ? title : "\(title) · \(artist)" }
    }

    /// Ekranda gösterilen en fazla iki kaynak (solda tarayıcı sekmesi, sağda Spotify; çalanlar öncelikli).
    private(set) var shown: [Source] = []
    /// Tek başına dinlenen kaynağın kimliği; diğeri sessize alınır, çıkınca eski sesine döner.
    private(set) var solo: String?
    @ObservationIgnored private var savedVolume = 0.0
    private(set) var artwork: NSImage?
    @ObservationIgnored private var artworkLoaded: URL?

    var isDual: Bool { shown.count == 2 }
    var anyPlaying: Bool { shown.contains { $0.isPlaying } }

    func source(_ id: String) -> Source? { shown.first { $0.id == id } }

    /// Ana oynatıcıda (sistemin "çalan" bilgisi) zaten görünen kaynak mı?
    func isMain(_ source: Source, track: MediaController.Track?) -> Bool {
        guard let track else { return false }
        if source.isSpotify { return track.bundleID == Self.spotifyBundleID }
        guard track.bundleID == source.bundleID else { return false }
        let a = track.title.lowercased(), b = source.title.lowercased()
        return !a.isEmpty && (b.contains(a) || a.contains(b))
    }

    /// Kaynağın kapağı: Spotify'ın kendi kapağı; sekmelerde yalnızca ana oynatıcıysa sistemden gelen kapak.
    func cover(for source: Source, track: MediaController.Track?) -> NSImage? {
        if source.isSpotify { return artwork }
        return isMain(source, track: track) ? track?.artwork : nil
    }

    func refresh() async {
        let spotifyOpen = !NSRunningApplication.runningApplications(withBundleIdentifier: Self.spotifyBundleID).isEmpty
        let browsers = MediaController.browserIDs.filter {
            $0 != "org.mozilla.firefox" && !NSRunningApplication.runningApplications(withBundleIdentifier: $0).isEmpty
        }
        // Ne Spotify ne tarayıcı açıksa betik çalıştırmaya gerek yok.
        guard spotifyOpen || !browsers.isEmpty else {
            if !shown.isEmpty { shown = [] }
            return
        }
        async let spot = Task.detached(priority: .utility) { spotifyOpen ? Self.readSpotify() : nil }.value
        async let tabs = Task.detached(priority: .utility) { browsers.flatMap { Self.readTabs($0, action: "state", value: 0, target: "") } }.value
        let (spotify, web) = await (spot, tabs)
        let picked = pick(from: (spotify.map { [$0] } ?? []) + web)
        if shown != picked { shown = picked }
        if let solo, source(solo) == nil { self.solo = nil }
        loadArtwork(spotify?.artworkURL)
    }

    /// En fazla iki kaynak seçer: öncekiler yerinde kalır (ekran oynamasın), boş yer çalanlarla dolar;
    /// seçili biri durmuşken çalan başka bir aday varsa onun yerini alır.
    private func pick(from all: [Source]) -> [Source] {
        var picked = shown.compactMap { old in all.first { $0.id == old.id } }
        var rest = all.filter { c in !picked.contains { $0.id == c.id } }
            .sorted { ($0.isPlaying ? 0 : 1, $0.needsSetup ? 1 : 0) < ($1.isPlaying ? 0 : 1, $1.needsSetup ? 1 : 0) }
        if picked.count == 2, let idle = picked.firstIndex(where: { !$0.isPlaying }),
           let candidate = rest.first, candidate.isPlaying {
            picked[idle] = candidate
            rest.removeFirst()
        }
        while picked.count < 2, !rest.isEmpty { picked.append(rest.removeFirst()) }
        // Solda tarayıcı sekmesi, sağda Spotify; iki sekmeyse ilk bulunan solda.
        return picked.enumerated().sorted { ($0.element.isSpotify ? 1 : 0, $0.offset) < ($1.element.isSpotify ? 1 : 0, $1.offset) }.map(\.element)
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

    // MARK: - Eylemler (kaynak kimliğiyle)

    private func update(_ id: String, _ change: (inout Source) -> Void) {
        guard let index = shown.firstIndex(where: { $0.id == id }) else { return }
        change(&shown[index])
    }

    func toggle(_ id: String) {
        guard let s = source(id) else { return }
        update(id) { $0.isPlaying.toggle() }
        if s.isSpotify { Task.detached { _ = Self.osa("Application('Spotify').playpause()") } }
        else { Task.detached { _ = Self.readTabs(s.bundleID, action: "toggle", value: 0, target: s.url) } }
    }

    func setVolume(_ id: String, _ value: Double) {
        guard let s = source(id) else { return }
        update(id) { $0.volume = value }
        if s.isSpotify {
            let level = Int((value * 100).rounded())
            Task.detached { _ = Self.osa("Application('Spotify').soundVolume = \(level)") }
        } else {
            Task.detached { _ = Self.readTabs(s.bundleID, action: "volume", value: value, target: s.url) }
        }
    }

    func toggleLoop(_ id: String) {
        guard let s = source(id) else { return }
        update(id) { $0.isLooping.toggle() }
        if s.isSpotify { Task.detached { _ = Self.osa("const a = Application('Spotify'); a.repeating = !a.repeating()") } }
        else { Task.detached { _ = Self.readTabs(s.bundleID, action: "loop", value: 0, target: s.url) } }
    }

    /// Spotify'da önceki/sonraki parça; videoda yok, yerine 10 sn geri/ileri sarılır.
    func skip(_ id: String, forward: Bool) {
        guard let s = source(id) else { return }
        if s.isSpotify {
            Task.detached { _ = Self.osa("Application('Spotify').\(forward ? "nextTrack" : "previousTrack")()") }
        } else {
            let seconds = forward ? 10.0 : -10.0
            Task.detached { _ = Self.readTabs(s.bundleID, action: "seek", value: seconds, target: s.url) }
        }
    }

    func toggleSolo(_ id: String) {
        if let current = solo {
            if let previous = shown.first(where: { $0.id != current }) { setVolume(previous.id, savedVolume) }
            solo = nil
            if current == id { return }
        }
        guard let other = shown.first(where: { $0.id != id }) else { return }
        savedVolume = other.volume
        setVolume(other.id, 0)
        solo = id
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
        let script = """
        const app = Application('com.spotify.client');
        const state = app.playerState();
        if (state === 'stopped') { '' } else {
          JSON.stringify({n: app.currentTrack.name(), a: app.currentTrack.artist(), u: app.currentTrack.artworkUrl(), r: app.repeating(), d: app.currentTrack.duration() / 1000, t: app.playerPosition(), p: state === 'playing', v: app.soundVolume()});
        }
        """
        guard let text = osa(script), !text.isEmpty,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { return nil }
        return Source(id: "spotify", kind: .spotify, bundleID: spotifyBundleID, label: "Spotify",
                      title: json["n"] as? String ?? "", artist: json["a"] as? String ?? "",
                      artworkURL: (json["u"] as? String).flatMap(URL.init(string:)),
                      isPlaying: json["p"] as? Bool ?? false,
                      volume: (json["v"] as? Double ?? 0) / 100, isLooping: json["r"] as? Bool ?? false,
                      position: json["t"] as? Double ?? 0, duration: json["d"] as? Double ?? 0)
    }

    nonisolated private static let videoHostPattern = "youtube\\\\.com|youtu\\\\.be|tiktok\\\\.com|instagram\\\\.com|twitch\\\\.tv|vimeo\\\\.com|twitter\\\\.com|x\\\\.com|facebook\\\\.com"

    /// Sekme başlığından "(142) " bildirim sayısını ve " - YouTube" gibi site ekini atar.
    nonisolated private static func cleanTitle(_ raw: String) -> String {
        var title = raw.replacingOccurrences(of: #"^\(\d+\)\s*"#, with: "", options: .regularExpression)
        title = title.replacingOccurrences(of: #"\s[-–|]\s(YouTube Music|YouTube|TikTok|Instagram|Twitch|Vimeo|Facebook|X)$"#, with: "", options: .regularExpression)
        return title
    }

    nonisolated private static func label(for url: String) -> String {
        let host = URL(string: url)?.host?.lowercased() ?? ""
        if host.hasPrefix("music.youtube") { return "YouTube Music" }
        if host.contains("youtube") || host.contains("youtu.be") { return "YouTube" }
        if host.contains("tiktok") { return "TikTok" }
        if host.contains("instagram") { return "Instagram" }
        if host.contains("twitch") { return "Twitch" }
        if host.contains("vimeo") { return "Vimeo" }
        if host.contains("twitter") || host == "x.com" || host.hasSuffix(".x.com") { return "X" }
        if host.contains("facebook") { return "Facebook" }
        return "Video"
    }

    /// Tarayıcıdaki tüm video sekmelerini okur; `target` doluysa yalnızca o adresli sekmede işlem yapar.
    /// Başlık ve sanatçı, sayfanın kendi medya bilgisinden (`navigator.mediaSession`) alınır: ağa çıkılmaz.
    nonisolated private static func readTabs(_ bundleID: String, action: String, value: Double, target: String) -> [Source] {
        let script = """
        function run(argv) {
          const app = Application(argv[0]);
          const safari = argv[0] === 'com.apple.Safari';
          const hosts = new RegExp('\(videoHostPattern)');
          const action = argv[1], value = parseFloat(argv[2]), target = argv[3];
          const js = "(function(){var v=document.querySelector('video');if(!v)return '';" +
            (action === 'seek' ? "v.currentTime=Math.max(0,v.currentTime+" + value + ");" : "") +
            (action === 'loop' ? "v.loop=!v.loop;" : "") +
            (action === 'toggle' ? "if(v.paused){v.play()}else{v.pause()}" : "") +
            (action === 'volume' ? "v.muted=false;v.volume=" + value + ";" : "") +
            "var m=navigator.mediaSession&&navigator.mediaSession.metadata;" +
            "return JSON.stringify({p:!v.paused,v:v.muted?0:v.volume,t:document.title,c:v.currentTime,l:v.loop,d:isFinite(v.duration)?v.duration:0,mt:m?m.title:'',ma:m?m.artist:''})})()";
          const out = [];
          app.windows().forEach(w => {
            w.tabs().forEach(t => {
              let url = '';
              try { url = t.url() } catch (e) { return }
              if (!hosts.test(url)) return;
              if (target && url !== target) return;
              let res = '';
              try { res = safari ? app.doJavaScript(js, {in: t}) : t.execute({javascript: js}) }
              catch (e) { out.push({u: url, setup: true, p: false, v: 0, t: (safari ? t.name() : t.title())}); return }
              if (!res) return;
              const info = JSON.parse(res);
              info.u = url;
              out.push(info);
            });
          });
          return JSON.stringify(out);
        }
        """
        guard let text = osa(script, args: [bundleID, action, String(value), target]), !text.isEmpty,
              let rows = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [[String: Any]] else { return [] }
        return rows.compactMap { row in
            guard let url = row["u"] as? String else { return nil }
            let media = (row["mt"] as? String) ?? ""
            let raw = (row["t"] as? String) ?? "Video"
            return Source(id: "web:\(bundleID)|\(url)", kind: .web, bundleID: bundleID, url: url, label: label(for: url),
                          title: media.isEmpty ? cleanTitle(raw) : media, artist: (row["ma"] as? String) ?? "",
                          isPlaying: row["p"] as? Bool ?? false,
                          volume: row["v"] as? Double ?? 1,
                          needsSetup: row["setup"] as? Bool ?? false, isLooping: row["l"] as? Bool ?? false,
                          position: row["c"] as? Double ?? 0, duration: row["d"] as? Double ?? 0)
        }
    }
}

extension DualSources.Source {
    /// Kaynağa göre vurgu rengi: Spotify yeşil, tarayıcı sekmeleri kırmızı.
    var accent: Color { isSpotify ? .green : .red }
    var backSymbol: String { isSpotify ? "backward.fill" : "gobackward.10" }
    var forwardSymbol: String { isSpotify ? "forward.fill" : "goforward.10" }
    var icon: NSImage? { SourceAppIcon.icon(for: bundleID) }
}

private func formatTime(_ t: Double) -> String {
    let s = Int(t.rounded())
    return s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s % 3600 / 60, s % 60) : String(format: "%d:%02d", s / 60, s % 60)
}

/// Tek oynatıcı görünümünün sağındaki kart(lar): ana oynatıcıda zaten görünen kaynak tekrarlanmaz,
/// yalnızca diğeri (kapak, önceki/sonraki, oynat, ses ve ilerleme çizelgesi) gösterilir.
struct DualSourceStrip: View {
    let sources: DualSources
    let track: MediaController.Track?
    var showPlayers: (() -> Void)?

    var body: some View {
        VStack(spacing: 8) {
            ForEach(sources.shown.filter { !sources.isMain($0, track: track) }) { source in
                SourceCard(sources: sources, source: source, artwork: sources.cover(for: source, track: track))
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
    let sources: DualSources
    let source: DualSources.Source
    let artwork: NSImage?
    @State private var dragging: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 8) {
                Group {
                    if let artwork {
                        Image(nsImage: artwork).resizable().scaledToFill()
                    } else if let icon = source.icon {
                        Image(nsImage: icon).resizable().scaledToFit().padding(8)
                    } else {
                        Image(systemName: "play.rectangle.fill").foregroundStyle(.white.opacity(0.4))
                    }
                }
                .frame(width: 42, height: 42)
                .background(Color.white.opacity(0.08))
                .clipShape(RoundedRectangle(cornerRadius: 9))
                VStack(alignment: .leading, spacing: 1) {
                    Text(source.label.uppercased()).font(.system(size: 8, weight: .semibold)).tracking(0.5).foregroundStyle(.white.opacity(0.4))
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
                    Button { sources.skip(source.id, forward: false) } label: { Image(systemName: source.backSymbol).font(.system(size: 12)) }.buttonStyle(.plain)
                    Button { sources.toggle(source.id) } label: {
                        Image(systemName: source.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 11, weight: .bold)).foregroundStyle(.black)
                            .frame(width: 26, height: 26).background(Circle().fill(.white))
                    }
                    .buttonStyle(.plain)
                    Button { sources.skip(source.id, forward: true) } label: { Image(systemName: source.forwardSymbol).font(.system(size: 12)) }.buttonStyle(.plain)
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
                                Text(formatTime(now))
                                Spacer()
                                Text(formatTime(source.duration))
                            }
                            .font(.system(size: 8)).monospacedDigit().foregroundStyle(.white.opacity(0.45))
                        }
                    }
                }

                HStack(spacing: 4) {
                    Image(systemName: "speaker.fill").font(.system(size: 7))
                    VolumeBar(value: dragging ?? source.volume) { dragging = $0 } commit: {
                        sources.setVolume(source.id, $0)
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
}

/// İki kaynak çalarken panelin tamamı: her kaynağın kapağı, kontrolleri, sesi ve SOLO'su.
/// Kaynaklar Spotify ve tarayıcı sekmelerinden herhangi ikisi olabilir.
struct DualPlayerView: View {
    let sources: DualSources
    let track: MediaController.Track?
    let classicView: () -> Void
    /// MP3/MP4 indirme: durum ve eylemler pencere denetleyicisinden gelir.
    let isDownloading: Bool
    let download: (DualSources.Source, FileFormat) -> Void
    let cancelDownload: () -> Void

    var body: some View {
        HStack(spacing: 0) {
            ForEach(Array(sources.shown.enumerated()), id: \.element.id) { index, source in
                if index == 1 {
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
                }
                Pane(sources: sources, source: source, artwork: sources.cover(for: source, track: track),
                     isSolo: sources.solo == source.id,
                     downloads: source.isSpotify ? nil : Downloads(isActive: isDownloading, start: { download(source, $0) }, cancel: cancelDownload))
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
    let sources: DualSources
    let source: DualSources.Source
    let artwork: NSImage?
    let isSolo: Bool
    let downloads: Downloads?
    @State private var dragging: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                if let icon = source.icon { Image(nsImage: icon).resizable().frame(width: 14, height: 14) }
                Text(source.label.uppercased()).font(.system(size: 10, weight: .semibold)).tracking(0.7)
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
                                Text(format.title).font(.system(size: 9, weight: .bold)).lineLimit(1).fixedSize()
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
                Circle().fill(source.isPlaying ? source.accent : .white.opacity(0.3)).frame(width: 6, height: 6)
            }
            .foregroundStyle(.white.opacity(0.6))

            HStack(spacing: 10) {
                Group {
                    if let artwork {
                        Image(nsImage: artwork).resizable().scaledToFill()
                    } else if let icon = source.icon {
                        Image(nsImage: icon).resizable().scaledToFit().padding(14)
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
                    Button { sources.skip(source.id, forward: false) } label: { Image(systemName: source.backSymbol).font(.system(size: 14)) }.buttonStyle(.plain)
                    Button { sources.toggle(source.id) } label: {
                        Image(systemName: source.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 13, weight: .bold)).foregroundStyle(.black)
                            .frame(width: 30, height: 30).background(Circle().fill(.white))
                    }
                    .buttonStyle(.plain)
                    Button { sources.skip(source.id, forward: true) } label: { Image(systemName: source.forwardSymbol).font(.system(size: 14)) }.buttonStyle(.plain)
                    Button { sources.toggleLoop(source.id) } label: {
                        Image(systemName: "repeat").font(.system(size: 13, weight: .semibold))
                            .foregroundStyle(source.isLooping ? Color.white : Color.white.opacity(0.4))
                    }
                    .buttonStyle(.plain)
                    .help("Döngü")
                    Spacer(minLength: 0)
                    Button { sources.toggleSolo(source.id) } label: {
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
                        sources.setVolume(source.id, $0)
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

/// Kapalı çentiğin iki yanında küçük haplar: her iki kaynağın kapağı, kaynağın renginde halkayla.
struct DualPills: View {
    let sources: DualSources
    let track: MediaController.Track?
    let notchWidth: CGFloat
    let notchHeight: CGFloat

    static func earWidth(notchHeight: CGFloat) -> CGFloat { max(notchHeight, 24) + 8 }

    var body: some View {
        let ear = Self.earWidth(notchHeight: notchHeight)
        HStack(spacing: 0) {
            if let left = sources.shown.first {
                pill(left).frame(width: ear)
            }
            Color.clear.frame(width: notchWidth)
            if sources.shown.count > 1 {
                pill(sources.shown[1]).frame(width: ear)
            }
        }
        .frame(height: notchHeight)
    }

    /// Çentik eskisi kadar kalır; hap kulağı doldurur: büyük kapak, kaynağın renginde halka.
    private func pill(_ source: DualSources.Source) -> some View {
        let side = max(notchHeight - 6, 20)
        let color = source.accent
        let playing = source.isPlaying
        return Group {
            if let cover = sources.cover(for: source, track: track) {
                Image(nsImage: cover).resizable().scaledToFill()
            } else if let icon = source.icon {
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
