import AppKit
import SwiftUI

/// Spotify ve tarayıcıdaki videoyu birbirinden bağımsız yönetir: ikisi aynı anda çalarken
/// her birinin kendi ses düzeyi ve oynat/duraklat düğmesi olsun diye.
/// Spotify'a kendi betik arayüzünden, videoya sekmedeki `<video>` öğesine JavaScript göndererek ulaşılır.
/// İlk kullanımda macOS Otomasyon izni sorar; tarayıcıda ayrıca "Apple Events'ten JavaScript'e izin ver" açılmalıdır.
@MainActor
@Observable
final class DualSources {
    struct Source: Equatable {
        var title: String
        var isPlaying: Bool
        var volume: Double
        /// Video sekmesi bulundu ama tarayıcı JavaScript'e izin vermiyor.
        var needsSetup = false
    }

    private(set) var spotify: Source?
    private(set) var browser: Source?
    @ObservationIgnored private var browserID: String?

    /// İki kaynak da varsa ikinci satır gösterilir.
    var isDual: Bool { spotify != nil && browser != nil }

    func refresh() async {
        async let s = Task.detached(priority: .utility) { Self.readSpotify() }.value
        async let b = Task.detached(priority: .utility) { Self.readBrowser(action: "state", value: 0) }.value
        let (spot, web) = await (s, b)
        if spotify != spot { spotify = spot }
        if browser != web?.source { browser = web?.source }
        browserID = web?.bundleID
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
          JSON.stringify({n: app.currentTrack.name(), a: app.currentTrack.artist(), p: state === 'playing', v: app.soundVolume()});
        }
        """
        guard let text = osa(script), !text.isEmpty,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { return nil }
        let name = json["n"] as? String ?? ""
        let artist = json["a"] as? String ?? ""
        return Source(title: artist.isEmpty ? name : "\(name) · \(artist)",
                      isPlaying: json["p"] as? Bool ?? false,
                      volume: (json["v"] as? Double ?? 0) / 100)
    }

    nonisolated private static let videoHostPattern = "youtube\\\\.com|youtu\\\\.be|tiktok\\\\.com|instagram\\\\.com|twitch\\\\.tv|vimeo\\\\.com|twitter\\\\.com|x\\\\.com|facebook\\\\.com"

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
            (action === 'toggle' ? "if(v.paused){v.play()}else{v.pause()}" : "") +
            (action === 'volume' ? "v.muted=false;v.volume=" + value + ";" : "") +
            "return JSON.stringify({p:!v.paused,v:v.muted?0:v.volume,t:document.title})})()";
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
        return Source(title: json["t"] as? String ?? "Video",
                      isPlaying: json["p"] as? Bool ?? false,
                      volume: json["v"] as? Double ?? 1,
                      needsSetup: json["setup"] as? Bool ?? false)
    }
}

/// Ana sayfanın yanındaki iki satır: Spotify ve tarayıcı videosu, her birinin kendi sesiyle.
struct DualSourceStrip: View {
    let sources: DualSources

    var body: some View {
        VStack(spacing: 10) {
            if let s = sources.spotify {
                SourceRow(icon: SourceAppIcon.icon(for: "com.spotify.client"), symbol: "music.note", source: s,
                          toggle: sources.toggleSpotify, setVolume: sources.setSpotifyVolume)
            }
            if let b = sources.browser {
                SourceRow(icon: nil, symbol: "play.rectangle.fill", source: b,
                          toggle: sources.toggleBrowser, setVolume: sources.setBrowserVolume)
            }
        }
        .frame(width: 150)
    }
}

private struct SourceRow: View {
    let icon: NSImage?
    let symbol: String
    let source: DualSources.Source
    let toggle: () -> Void
    let setVolume: (Double) -> Void
    @State private var dragging: Double?

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 6) {
                if let icon {
                    Image(nsImage: icon).resizable().frame(width: 14, height: 14)
                } else {
                    Image(systemName: symbol).font(.system(size: 11)).foregroundStyle(.white.opacity(0.7)).frame(width: 14)
                }
                Text(source.title)
                    .font(.system(size: 11, weight: .medium))
                    .lineLimit(1)
                    .foregroundStyle(.white.opacity(0.9))
                Spacer(minLength: 0)
                if !source.needsSetup {
                    Button(action: toggle) {
                        Image(systemName: source.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 11))
                            .foregroundStyle(.white)
                    }
                    .buttonStyle(.plain)
                }
            }
            if source.needsSetup {
                Text("Tarayıcıda Geliştirici → Apple Events'ten JavaScript'e izin ver")
                    .font(.system(size: 9))
                    .foregroundStyle(.white.opacity(0.5))
                    .lineLimit(2)
            } else {
                HStack(spacing: 5) {
                    Image(systemName: "speaker.fill").font(.system(size: 8)).foregroundStyle(.white.opacity(0.5))
                    VolumeBar(value: dragging ?? source.volume) { dragging = $0 } commit: {
                        setVolume($0)
                        dragging = nil
                    }
                }
            }
        }
        .padding(8)
        .background(RoundedRectangle(cornerRadius: 10).fill(.white.opacity(0.08)))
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
                Capsule().fill(.white.opacity(0.18))
                Capsule().fill(.white.opacity(0.85)).frame(width: geo.size.width * value)
            }
            .frame(height: 4)
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { change(level($0.location.x)) }
                .onEnded { commit(level($0.location.x)) })
        }
        .frame(height: 14)
    }
}
