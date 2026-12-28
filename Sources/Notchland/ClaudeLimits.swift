import Foundation

/// Claude abonelik limitleri (5 saatlik ve haftalık). Claude Code bu bilgiyi diske yazmaz, yalnızca
/// statusline komutuna verir; `ClaudeLimitBridge` oraya küçük bir komut ekler, o da yalnızca
/// `rate_limits` bölümünü Notchland klasörüne yazar. Konuşma verisi ve jeton okunmaz.
struct ClaudeLimits: Equatable {
    struct Window: Equatable {
        /// 0…100
        let used: Double
        let resetsAt: Date

        /// Sıfırlanma geçtiyse eski yüzde artık geçerli değildir.
        func used(at date: Date) -> Double { resetsAt <= date ? 0 : used }
    }

    let fiveHour: Window?
    let sevenDay: Window?

    static let fileURL = ClaudeLimitBridge.supportDirectory.appendingPathComponent("claude-limits.json")

    static func load() -> ClaudeLimits? {
        guard let data = try? Data(contentsOf: fileURL),
              let file = try? JSONDecoder().decode(File.self, from: data) else { return nil }
        let limits = ClaudeLimits(fiveHour: file.five_hour?.window, sevenDay: file.seven_day?.window)
        return limits.fiveHour == nil && limits.sevenDay == nil ? nil : limits
    }

    private struct File: Decodable {
        struct Entry: Decodable {
            let used_percentage: Double?
            let resets_at: Double?
            var window: Window? {
                guard let used_percentage, let resets_at else { return nil }
                return Window(used: used_percentage, resetsAt: Date(timeIntervalSince1970: resets_at))
            }
        }
        let five_hour: Entry?
        let seven_day: Entry?
    }
}

/// Claude Code'un `statusLine` ayarına limit yazan komutu ekler. Kullanıcının kendi statusline'ı varsa dokunmaz.
enum ClaudeLimitBridge {
    enum State { case installed, notInstalled, otherStatusLine }

    static let supportDirectory = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("Notchland", isDirectory: true)
    private static let scriptURL = supportDirectory.appendingPathComponent("claude-statusline.sh")
    private static let settingsURL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent(".claude/settings.json")

    /// Claude Code komutu kabukta çalıştırır; "Application Support"taki boşluk yüzünden yol tırnaklı olmalı.
    private static var command: String { "'" + scriptURL.path.replacingOccurrences(of: "'", with: "'\\''") + "'" }

    /// İlk sürüm yolu tırnaksız yazıyordu; o da bizim komutumuz sayılır.
    private static func isOurs(_ line: [String: Any]) -> Bool {
        let current = line["command"] as? String
        return current == command || current == scriptURL.path
    }

    /// Betik yalnızca `rate_limits` alanını çıkarır; yoksa dosyaya dokunmaz.
    private static let script = """
        #!/bin/sh
        d="$HOME/Library/Application Support/Notchland"
        mkdir -p "$d"
        /usr/bin/plutil -extract rate_limits json -o "$d/claude-limits.json.tmp" - 2>/dev/null \\
          && mv "$d/claude-limits.json.tmp" "$d/claude-limits.json"
        """

    private static func readSettings() -> [String: Any]? {
        guard let data = try? Data(contentsOf: settingsURL) else { return [:] }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    static var state: State {
        guard let settings = readSettings() else { return .notInstalled }
        guard let line = settings["statusLine"] as? [String: Any] else { return .notInstalled }
        return isOurs(line) ? .installed : .otherStatusLine
    }

    /// Başarısızlıkta Türkçe hata metni döner.
    @discardableResult
    static func install() -> String? {
        guard var settings = readSettings() else { return "settings.json okunamadı" }
        if let line = settings["statusLine"] as? [String: Any], !isOurs(line) {
            return "Zaten bir statusline tanımlı; üzerine yazılmadı"
        }
        do {
            try FileManager.default.createDirectory(at: supportDirectory, withIntermediateDirectories: true)
            try script.write(to: scriptURL, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: scriptURL.path)
            /// Onarımda yedek ezilmesin: köprüden önceki ayar korunur.
            if settings["statusLine"] == nil, let original = try? Data(contentsOf: settingsURL) {
                try original.write(to: settingsURL.appendingPathExtension("notchland-yedek"))
            }
            settings["statusLine"] = ["type": "command", "command": command]
            let data = try JSONSerialization.data(withJSONObject: settings, options: [.prettyPrinted, .sortedKeys])
            try data.write(to: settingsURL, options: .atomic)
            return nil
        } catch {
            return error.localizedDescription
        }
    }

    /// Tırnaksız kurulmuş eski komut hiç çalışmaz; açılışta düzeltilir.
    static func repairIfNeeded() {
        guard let line = readSettings()?["statusLine"] as? [String: Any],
              (line["command"] as? String) == scriptURL.path else { return }
        install()
    }

    static func uninstall() {
        guard var settings = readSettings(), state == .installed else { return }
        settings["statusLine"] = nil
        if let data = try? JSONSerialization.data(withJSONObject: settings, options: [.prettyPrinted, .sortedKeys]) {
            try? data.write(to: settingsURL, options: .atomic)
        }
    }
}
