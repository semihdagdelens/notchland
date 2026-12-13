import AppKit

/// Çalan videonun tarayıcıdaki adresini bulur ki ana sayfadaki MP3/MP4 düğmeleri tek tıkla indirebilsin.
/// Medya bilgisi sekme adresini vermez; tarayıcının betik arayüzünden (JXA) sekmeler okunur.
/// Firefox betiklenemez, o yüzden bulunamaz. İlk kullanımda macOS Otomasyon izni sorar.
enum BrowserLink {
    /// Çalan parçaya ait video sekmesinin adresi: önce başlığı eşleşen sekme, yoksa öndeki pencerenin etkin sekmesi.
    static func videoURL(for track: MediaController.Track) async -> URL? {
        guard let bundleID = track.bundleID, MediaController.browserIDs.contains(bundleID),
              bundleID != "org.mozilla.firefox" else { return nil }
        let tabs = await Task.detached(priority: .userInitiated) { readTabs(bundleID) }.value
        guard let tabs else { return nil }
        let videos = tabs.tabs.filter { FormatFamily.isVideoLink($0.url) }
        let title = track.title.lowercased()
        if !title.isEmpty, let match = videos.first(where: { $0.title.lowercased().contains(title) }) {
            return match.url
        }
        if let active = tabs.active, FormatFamily.isVideoLink(active) { return active }
        return nil
    }

    private struct Tab {
        let url: URL
        let title: String
    }

    private static func readTabs(_ bundleID: String) -> (tabs: [Tab], active: URL?)? {
        let script = """
        function run(argv) {
          const app = Application(argv[0]);
          const safari = argv[0] === 'com.apple.Safari';
          const tabs = [];
          let active = null;
          app.windows().forEach((w, i) => {
            try {
              if (i === 0) active = (safari ? w.currentTab() : w.activeTab()).url();
              w.tabs().forEach(t => tabs.push({u: t.url(), t: safari ? t.name() : t.title()}));
            } catch (e) {}
          });
          return JSON.stringify({tabs: tabs, active: active});
        }
        """
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        task.arguments = ["-l", "JavaScript", "-e", script, bundleID]
        let output = Pipe()
        task.standardOutput = output
        task.standardError = FileHandle.nullDevice
        do { try task.run() } catch { return nil }
        let data = output.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        guard task.terminationStatus == 0,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let rows = json["tabs"] as? [[String: Any]] ?? []
        let tabs = rows.compactMap { row -> Tab? in
            guard let link = (row["u"] as? String).flatMap(URL.init(string:)) else { return nil }
            return Tab(url: link, title: row["t"] as? String ?? "")
        }
        return (tabs, (json["active"] as? String).flatMap(URL.init(string:)))
    }
}
