import Foundation

/// CSV, TSV ve JSON arasında tablo dönüşümü. JSON tarafı nesne listesidir: ilk satır başlık, her satır bir nesne.
enum TableData {
    static func convert(_ source: URL, to format: FileFormat, destination: URL) throws {
        let rows = try read(source)
        guard let header = rows.first, !header.isEmpty else { throw ConversionError("Tablo boş") }
        let output: String
        switch format {
        case .csv: output = delimited(rows, separator: ",")
        case .tsv: output = delimited(rows, separator: "\t")
        case .json: output = try json(rows)
        default: throw ConversionError("\(format.title) yazılamıyor")
        }
        // CSV'de BOM: Excel onsuz UTF-8'i Latin-1 sanar ve Türkçe harfler bozulur.
        let text = format == .csv ? "\u{FEFF}" + output : output
        try text.write(to: destination, atomically: true, encoding: .utf8)
    }

    // MARK: - Okuma

    private static func read(_ source: URL) throws -> [[String]] {
        let data = try Data(contentsOf: source)
        guard var text = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .windowsCP1254) else {
            throw ConversionError("Dosya okunamadı")
        }
        if text.hasPrefix("\u{FEFF}") { text.removeFirst() }
        switch source.pathExtension.lowercased() {
        case "json": return try rows(fromJSON: data)
        case "tsv": return parse(text, separator: "\t")
        default:
            // Türkçe Excel CSV'yi noktalı virgülle yazar; ilk satırda hangisi çoksa o ayraçtır.
            let firstLine = text.prefix { $0 != "\n" }
            let separator: Character = firstLine.filter { $0 == ";" }.count > firstLine.filter { $0 == "," }.count ? ";" : ","
            return parse(text, separator: separator)
        }
    }

    /// RFC 4180: tırnak içindeki ayraç ve satır sonu alanın parçasıdır, "" tek tırnaktır.
    private static func parse(_ text: String, separator: Character) -> [[String]] {
        var rows: [[String]] = []
        var row: [String] = []
        var field = ""
        var inQuotes = false
        var iterator = text.makeIterator()
        var pending: Character?
        while let character = pending ?? iterator.next() {
            pending = nil
            if inQuotes {
                if character == "\"" {
                    let next = iterator.next()
                    if next == "\"" { field.append("\"") } else { inQuotes = false; pending = next }
                } else {
                    field.append(character)
                }
            } else if character == "\"" && field.isEmpty {
                inQuotes = true
            } else if character == separator {
                row.append(field)
                field = ""
            } else if character == "\n" || character == "\r\n" || character == "\r" {
                row.append(field)
                rows.append(row)
                row = []
                field = ""
            } else {
                field.append(character)
            }
        }
        if !field.isEmpty || !row.isEmpty {
            row.append(field)
            rows.append(row)
        }
        return rows.filter { !($0.count == 1 && $0[0].isEmpty) }
    }

    /// Nesne listesi: anahtarlar ilk görüldükleri sırayla sütun olur. Dizi listesi olduğu gibi satırdır.
    private static func rows(fromJSON data: Data) throws -> [[String]] {
        let object = try JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed])
        let list: [Any]
        if let array = object as? [Any] {
            list = array
        } else if let dictionary = object as? [String: Any] {
            // Tek nesne veya {"veri": [...]} gibi tek listeli sarmalayıcı.
            let arrays = dictionary.values.compactMap { $0 as? [Any] }
            list = arrays.count == 1 ? arrays[0] : [dictionary]
        } else {
            throw ConversionError("JSON bir tablo değil")
        }
        if list.allSatisfy({ $0 is [Any] }) {
            return list.map { ($0 as? [Any] ?? []).map(cell) }
        }
        var keys: [String] = []
        for case let item as [String: Any] in list {
            for key in item.keys.sorted() where !keys.contains(key) { keys.append(key) }
        }
        guard !keys.isEmpty else { throw ConversionError("JSON bir tablo değil") }
        let body = list.map { item in keys.map { key in (item as? [String: Any])?[key].map(cell) ?? "" } }
        return [keys] + body
    }

    private static func cell(_ value: Any) -> String {
        switch value {
        case let string as String: string
        case is NSNull: ""
        case let number as NSNumber:
            CFGetTypeID(number) == CFBooleanGetTypeID() ? (number.boolValue ? "true" : "false") : number.stringValue
        default:
            // İç içe nesne tek hücreye JSON metni olarak girer.
            (try? JSONSerialization.data(withJSONObject: value, options: [.sortedKeys]))
                .map { String(decoding: $0, as: UTF8.self) } ?? "\(value)"
        }
    }

    // MARK: - Yazma

    private static func delimited(_ rows: [[String]], separator: Character) -> String {
        rows.map { row in
            row.map { field in
                let needsQuotes = field.contains(separator) || field.contains("\"") || field.contains("\n") || field.contains("\r")
                return needsQuotes ? "\"" + field.replacingOccurrences(of: "\"", with: "\"\"") + "\"" : field
            }
            .joined(separator: String(separator))
        }
        .joined(separator: "\n") + "\n"
    }

    /// Elle yazılır: sözlük sütun sırasını korumaz. Sayıya benzeyen hücreler sayı olur; baştaki sıfır
    /// (posta kodu, telefon) metin kalır.
    private static func json(_ rows: [[String]]) throws -> String {
        let header = rows[0].enumerated().map { $1.isEmpty ? "sütun\($0 + 1)" : $1 }
        let objects = rows.dropFirst().map { row in
            let fields = header.enumerated().map { index, key in
                "\n    \(literal(key)): \(literal(typed(index < row.count ? row[index] : "")))"
            }
            return "  {" + fields.joined(separator: ",") + "\n  }"
        }
        return "[\n" + objects.joined(separator: ",\n") + "\n]\n"
    }

    private static func literal(_ value: Any) -> String {
        let data = try? JSONSerialization.data(withJSONObject: value, options: [.fragmentsAllowed, .withoutEscapingSlashes])
        return data.map { String(decoding: $0, as: UTF8.self) } ?? "null"
    }

    private static func typed(_ value: String) -> Any {
        if value == "true" { return true }
        if value == "false" { return false }
        let hasLeadingZero = value.count > 1 && value.hasPrefix("0") && !value.hasPrefix("0.")
        if !hasLeadingZero, let number = Int(value) { return number }
        if !hasLeadingZero, value.contains("."), let number = Double(value) { return number }
        return value
    }
}
