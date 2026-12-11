import Foundation

/// Çarkla üretilen son dosyalar; İndirilenler sekmesinde "Dönüştürülenler" olarak görünür.
/// Yalnızca yol ve tarih saklanır. Silinen ya da taşınan dosyalar listeden kendiliğinden düşer.
@Observable
final class ConversionHistory {
    static let shared = ConversionHistory()

    private static let key = "conversionHistory"
    private static let maxItems = 30

    private var entries: [(path: String, date: Date)]

    private init() {
        let saved = UserDefaults.standard.array(forKey: Self.key) as? [[String: Any]] ?? []
        entries = saved.compactMap { entry in
            guard let path = entry["path"] as? String, let date = entry["date"] as? Date else { return nil }
            return (path, date)
        }
    }

    var items: [DownloadsStore.Item] {
        entries
            .filter { FileManager.default.fileExists(atPath: $0.path) }
            .map { DownloadsStore.Item(url: URL(fileURLWithPath: $0.path), date: $0.date) }
    }

    func add(_ urls: [URL]) {
        guard !urls.isEmpty else { return }
        let now = Date()
        let paths = urls.map(\.path)
        entries.removeAll { paths.contains($0.path) }
        // Son üretilen başta; çok dosyalı işin sırası korunur.
        entries.insert(contentsOf: paths.map { ($0, now) }, at: 0)
        entries = entries.filter { FileManager.default.fileExists(atPath: $0.path) }.prefix(Self.maxItems).map { $0 }
        UserDefaults.standard.set(entries.map { ["path": $0.path, "date": $0.date] }, forKey: Self.key)
    }
}
