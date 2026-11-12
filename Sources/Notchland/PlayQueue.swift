import Foundation

/// Müzik uygulamasında çalan çalma listesi ve listede sıradaki parçalar.
/// MediaRemote sırayı hiç vermez; Music'in betik arayüzü (JXA) yalnızca o anki çalma listesini bilir,
/// elle eklenen "Sıradakiler" kuyruğunu vermez. Spotify ve tarayıcıların betik arayüzünde ikisi de yok.
@Observable
final class PlayQueue {
    struct Item: Identifiable, Equatable {
        /// Çalma listesindeki sıra (1'den başlar).
        let id: Int
        let databaseID: Int
        let title: String
        let artist: String
        let duration: TimeInterval
    }

    struct Playlist: Equatable {
        var name: String
        var isShuffled: Bool
        var count: Int
        /// Çalan parçanın listedeki sırası.
        var current: Int
        /// Çalan parça ve ardından gelenler.
        var items: [Item]
    }

    static let musicBundleID = "com.apple.Music"
    /// Çalan parçadan sonra gösterilen en fazla parça; her biri Music'e ayrı bir istek.
    private static let lookahead = 30

    private(set) var playlist: Playlist?
    /// Otomasyon izni verilmemiş; düğme yine görünür ki kullanıcı nedenini görsün.
    private(set) var isDenied = false

    /// Gösterilecek bir şey var mı (liste ya da izin uyarısı).
    var isAvailable: Bool { playlist != nil || isDenied }

    @ObservationIgnored private var trackKey: String?
    @ObservationIgnored private var generation = 0
    private let queue = DispatchQueue(label: "Notchland.PlayQueue")

    /// Parça her güncellendiğinde çağrılır; listeyi yalnızca parça değişince yeniden okur.
    func update(_ track: MediaController.Track?) {
        guard let track, track.bundleID == Self.musicBundleID else {
            if trackKey != nil || playlist != nil {
                trackKey = nil
                generation += 1
                playlist = nil
                isDenied = false
            }
            return
        }
        let key = "\(track.title)\u{1}\(track.artist)\u{1}\(track.album)"
        guard key != trackKey else { return }
        trackKey = key
        refresh()
    }

    /// Listeyi Music'ten yeniden okur (parça değişince ve panel açılınca).
    func refresh() {
        guard trackKey != nil else { return }
        generation += 1
        let current = generation
        queue.async { [weak self] in
            let result = Self.execute(["list", String(Self.lookahead)])
            DispatchQueue.main.async {
                guard let self, current == self.generation else { return }
                switch result {
                case let .success(output):
                    self.isDenied = false
                    self.playlist = Self.parse(output)
                case .denied:
                    self.isDenied = true
                    self.playlist = nil
                case .failed:
                    self.playlist = nil
                }
            }
        }
    }

    /// Listedeki parçayı, çalma listesi bağlamını koruyarak çalar.
    func play(_ item: Item) {
        queue.async { [weak self] in
            _ = Self.execute(["play", String(item.id), String(item.databaseID)])
            DispatchQueue.main.async { self?.refresh() }
        }
    }

    // MARK: - osascript

    private enum Outcome {
        case success(String)
        case denied
        case failed
    }

    /// Music çalışmıyorsa betik onu başlatmasın diye önce `running()` denetlenir.
    private static let script = """
    function run(argv) {
      const music = Application('Music');
      if (!music.running()) return '';
      const playlist = music.currentPlaylist;
      let name;
      try { name = playlist.name(); } catch (e) { return ''; }
      const tracks = playlist.tracks;
      if (argv[0] === 'play') {
        const index = parseInt(argv[1], 10);
        const track = tracks[index - 1];
        if (track.databaseID() === parseInt(argv[2], 10)) music.play(track);
        return '';
      }
      const ids = tracks.databaseID();
      let current;
      try { current = ids.indexOf(music.currentTrack.databaseID()); } catch (e) { return ''; }
      if (current < 0) return '';
      const end = Math.min(ids.length, current + 1 + parseInt(argv[1], 10));
      const items = [];
      for (let i = current; i < end; i++) {
        const track = tracks[i];
        items.push({ index: i + 1, id: ids[i], title: track.name(), artist: track.artist(), duration: track.duration() });
      }
      return JSON.stringify({ name: name, shuffle: music.shuffleEnabled(), count: ids.length, current: current + 1, items: items });
    }
    """

    private static func execute(_ arguments: [String]) -> Outcome {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        task.arguments = ["-l", "JavaScript", "-e", script] + arguments
        let output = Pipe()
        let errors = Pipe()
        task.standardOutput = output
        task.standardError = errors
        do {
            try task.run()
        } catch {
            return .failed
        }
        let data = output.fileHandleForReading.readDataToEndOfFile()
        let errorData = errors.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        guard task.terminationStatus == 0 else {
            let detail = String(data: errorData, encoding: .utf8) ?? ""
            // -1743: Otomasyon izni verilmedi.
            if detail.contains("-1743") || detail.lowercased().contains("not authorized") { return .denied }
            NSLog("[Notchland] Music betiği başarısız: \(detail)")
            return .failed
        }
        return .success(String(data: data, encoding: .utf8) ?? "")
    }

    private static func parse(_ output: String) -> Playlist? {
        guard let data = output.data(using: .utf8),
              let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let name = object["name"] as? String,
              let rows = object["items"] as? [[String: Any]], !rows.isEmpty
        else { return nil }
        let number: ([String: Any], String) -> Double = { ($0[$1] as? NSNumber)?.doubleValue ?? 0 }
        let items = rows.map { row in
            Item(
                id: Int(number(row, "index")),
                databaseID: Int(number(row, "id")),
                title: row["title"] as? String ?? "",
                artist: row["artist"] as? String ?? "",
                duration: number(row, "duration")
            )
        }
        return Playlist(
            name: name,
            isShuffled: object["shuffle"] as? Bool ?? false,
            count: Int(number(object, "count")),
            current: Int(number(object, "current")),
            items: items
        )
    }
}
