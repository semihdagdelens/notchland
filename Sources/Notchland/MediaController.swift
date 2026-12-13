import AppKit

/// Sistem genelindeki "Şu An Çalıyor" bilgisini okur (Spotify, Music, Safari/Chrome'daki YouTube vb.).
/// macOS 15.4+ MediaRemote'u üçüncü parti uygulamalara kapattığı için, Apple imzalı
/// /usr/bin/perl üzerinden MediaRemoteAdapter (BSD-3, ungive/mediaremote-adapter) kullanılır.
@Observable
final class MediaController {
    struct Track: Equatable {
        var title: String
        var artist: String
        var album: String
        var isPlaying: Bool
        var bundleID: String?
        var duration: TimeInterval
        var elapsed: TimeInterval
        var timestamp: Date
        var playbackRate: Double
        var artwork: NSImage?

        /// Son güncellemeden bu yana geçen süreyle tahmini oynatma konumu.
        func elapsed(at date: Date) -> TimeInterval {
            guard isPlaying else { return elapsed }
            let value = elapsed + date.timeIntervalSince(timestamp) * playbackRate
            return duration > 0 ? min(value, duration) : value
        }

        static func == (lhs: Track, rhs: Track) -> Bool {
            lhs.title == rhs.title && lhs.artist == rhs.artist && lhs.isPlaying == rhs.isPlaying
                && lhs.bundleID == rhs.bundleID && lhs.elapsed == rhs.elapsed && lhs.artwork === rhs.artwork
        }
    }

    /// MRCommand kimlikleri.
    private enum Command: Int {
        case togglePlayPause = 2
        case nextTrack = 4
        case previousTrack = 5
    }

    private(set) var track: Track? {
        didSet {
            visualizer.update(track)
            history.update(track)
            // Çalan uygulama kapanınca son parça boş notch'ta "kaldığın yerden" diye gösterilir.
            if track == nil, let oldValue { lastTrack = oldValue }
            if track?.title != oldValue?.title || track?.artist != oldValue?.artist {
                // Döngü yalnızca açıldığı parça içindir; sıradaki videoya geçilince kapanır.
                if isLooping { isLooping = false }
                onTrackChange?(track)
            }
        }
    }

    /// Medya kaynağı kaybolmadan önce çalan son parça (yalnızca bellekte).
    private(set) var lastTrack: Track?

    /// Parça (başlık/sanatçı) değişince çağrılır.
    @ObservationIgnored var onTrackChange: ((Track?) -> Void)?

    /// Ses dalgasının kaynağı (kayıtlı ritim ya da sistem sesi).
    let visualizer = VisualizerEngine()

    /// Wrapped sekmesi için dinleme geçmişi.
    let history = ListeningHistory()

    /// Kapaktan çıkarılan baskın renk (notch arka planı için); kapak yoksa nil.
    private(set) var artworkColor: NSColor?

    private var process: Process?
    private var stdinPipe: Pipe?
    private var lastArtworkData: String?
    private var restartDelay: TimeInterval = 1

    private static var adapterPaths: (script: String, framework: String)? {
        guard let resources = Bundle.main.resourceURL?.appendingPathComponent("MediaRemote") else { return nil }
        let script = resources.appendingPathComponent("mediaremote-adapter.pl").path
        let framework = resources.appendingPathComponent("MediaRemoteAdapter.framework").path
        guard FileManager.default.fileExists(atPath: script), FileManager.default.fileExists(atPath: framework) else {
            return nil
        }
        return (script, framework)
    }

    func start() {
        guard process == nil, let paths = Self.adapterPaths else {
            if Self.adapterPaths == nil { NSLog("[Notchland] MediaRemoteAdapter bulunamadı; medya bilgisi kapalı.") }
            return
        }

        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        task.arguments = [paths.script, paths.framework, "stream", "--no-diff", "--debounce=100", "--micros"]
        var env = ProcessInfo.processInfo.environment
        env["PERLIO"] = ":unix"
        // Betik stdin'i bekçi olarak dinler: biz kapanınca (crash dahil) o da kapanır.
        env["SAPPHIRE_WATCH_PARENT_STDIN"] = "1"
        task.environment = env

        let stdin = Pipe()
        let stdout = Pipe()
        task.standardInput = stdin
        task.standardOutput = stdout
        task.standardError = FileHandle.nullDevice

        // Satırlar base64 kapakla yüzlerce KB olabilir; okuma kuyruğunda ayrıştırılır, ana kuyruğa yalnızca sonuç gider.
        var lineBuffer = Data()
        stdout.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            guard !data.isEmpty else {
                handle.readabilityHandler = nil
                return
            }
            let payloads = Self.payloads(in: data, buffer: &lineBuffer)
            guard !payloads.isEmpty else { return }
            DispatchQueue.main.async { payloads.forEach { self?.handle(payload: $0) } }
        }
        task.terminationHandler = { [weak self] _ in
            DispatchQueue.main.async { self?.streamDidExit() }
        }

        do {
            try task.run()
            process = task
            stdinPipe = stdin
        } catch {
            NSLog("[Notchland] Medya akışı başlatılamadı: \(error.localizedDescription)")
        }
    }

    /// Çalan parça bitince başa sarılır (YouTube, TikTok, Spotify… hepsinde; konum MediaRemote ile aranır).
    private(set) var isLooping = false {
        didSet { updateLoopTimer() }
    }
    @ObservationIgnored private var loopTimer: Timer?
    @ObservationIgnored private var lastLoopSeek = Date.distantPast

    func toggleLoop() { isLooping.toggle() }

    /// Bitişe ~0,6 sn kalınca başa sarar: sarma komutunun gecikmesi payı, YouTube'un otomatik oynatma ile
    /// sıradaki videoya atlamasını da önler. Süresi bilinmeyen (canlı) yayınlarda çalışmaz.
    private func updateLoopTimer() {
        loopTimer?.invalidate()
        loopTimer = nil
        guard isLooping else { return }
        loopTimer = Timer.scheduledTimer(withTimeInterval: 0.2, repeats: true) { [weak self] _ in
            guard let self, let track = self.track, track.isPlaying, track.duration > 3 else { return }
            let remaining = track.duration - track.elapsed(at: .now)
            guard remaining < 0.6, Date().timeIntervalSince(self.lastLoopSeek) > 2 else { return }
            self.lastLoopSeek = Date()
            self.seek(to: 0)
        }
    }

    func playPause() { send(.togglePlayPause) }
    func next() { send(.nextTrack) }
    func previous() { send(.previousTrack) }

    /// Son parçanın uygulamasını açar ve çalmayı sürdürür. Tarayıcılarda hangi sekmenin çalacağı
    /// bilinemediği için yalnızca uygulama öne getirilir.
    func resume(_ track: Track) {
        guard let bundleID = track.bundleID,
              let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return playPause() }
        let isRunning = !NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).isEmpty
        let config = NSWorkspace.OpenConfiguration()
        config.activates = Self.browserIDs.contains(bundleID)
        NSWorkspace.shared.openApplication(at: url, configuration: config) { [weak self] _, _ in
            guard !Self.browserIDs.contains(bundleID) else { return }
            // Yeni açılan uygulama "Şu An Çalıyor" kaydına girene kadar komut boşa gider.
            DispatchQueue.main.asyncAfter(deadline: .now() + (isRunning ? 0 : 2)) { self?.playPause() }
        }
    }

    static let browserIDs: Set<String> = [
        "com.apple.Safari", "com.google.Chrome", "company.thebrowser.Browser", "org.mozilla.firefox",
        "com.microsoft.edgemac", "com.brave.Browser", "com.operasoftware.Opera", "com.vivaldi.Vivaldi",
    ]

    func seek(to seconds: TimeInterval) {
        run(["seek", String(Int(max(0, seconds) * 1_000_000))])
        // Akış güncellemesi gelene kadar arayüz eski konumda kalmasın.
        if var current = track {
            current.elapsed = seconds
            current.timestamp = .now
            track = current
        }
    }

    private func send(_ command: Command) {
        run(["send", String(command.rawValue)])
    }

    private func run(_ arguments: [String]) {
        guard let paths = Self.adapterPaths else { return }
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        task.arguments = [paths.script, paths.framework] + arguments
        task.standardOutput = FileHandle.nullDevice
        task.standardError = FileHandle.nullDevice
        try? task.run()
    }

    private func streamDidExit() {
        process = nil
        try? stdinPipe?.fileHandleForWriting.close()
        stdinPipe = nil
        // Akış ölürse giderek artan aralıklarla yeniden dene.
        DispatchQueue.main.asyncAfter(deadline: .now() + restartDelay) { [weak self] in self?.start() }
        restartDelay = min(restartDelay * 2, 30)
    }

    // MARK: - Ayrıştırma

    /// Gelen parçayı satırlara böler ve tamamlanan satırların yüklerini döndürür.
    /// Yeni satır yalnızca gelen parçada aranır; uzun satır parça parça gelirken baştan taranmaz.
    private static func payloads(in data: Data, buffer: inout Data) -> [[String: Any]] {
        var payloads: [[String: Any]] = []
        var rest = data[...]
        while let newline = rest.firstIndex(of: UInt8(ascii: "\n")) {
            buffer.append(rest[rest.startIndex..<newline])
            if let event = try? JSONSerialization.jsonObject(with: buffer) as? [String: Any],
               event["type"] as? String == "data",
               let payload = event["payload"] as? [String: Any] {
                payloads.append(payload)
            }
            buffer.removeAll(keepingCapacity: true)
            rest = rest[rest.index(after: newline)...]
        }
        buffer.append(rest)
        return payloads
    }

    private func handle(payload: [String: Any]) {
        restartDelay = 1

        guard let title = payload["title"] as? String, !title.isEmpty else {
            track = nil
            lastArtworkData = nil
            artworkColor = nil
            return
        }

        var artwork = track?.artwork
        let artworkData = payload["artworkData"] as? String
        if artworkData != lastArtworkData {
            lastArtworkData = artworkData
            artwork = artworkData.flatMap { Data(base64Encoded: $0) }.flatMap(NSImage.init(data:))
            // Renk sadece kapak değişince, arka planda bir kez hesaplanır.
            if let artwork {
                ArtworkPalette.dominantColor(of: artwork) { [weak self] color in
                    guard let self, self.lastArtworkData == artworkData else { return }
                    self.artworkColor = color
                }
            } else {
                artworkColor = nil
            }
        }

        let micros: (String) -> Double = { (payload[$0] as? NSNumber)?.doubleValue ?? 0 }
        let timestampMicros = micros("timestampEpochMicros")
        let newTrack = Track(
            title: title,
            artist: payload["artist"] as? String ?? "",
            album: payload["album"] as? String ?? "",
            isPlaying: payload["playing"] as? Bool ?? false,
            bundleID: payload["bundleIdentifier"] as? String,
            duration: micros("durationMicros") / 1_000_000,
            elapsed: micros("elapsedTimeMicros") / 1_000_000,
            timestamp: timestampMicros > 0 ? Date(timeIntervalSince1970: timestampMicros / 1_000_000) : .now,
            playbackRate: (payload["playbackRate"] as? NSNumber)?.doubleValue ?? 1,
            artwork: artwork
        )
        if newTrack != track { track = newTrack }
    }
}
