import AppKit
import CoreImage
import PDFKit
import UniformTypeIdentifiers

/// Çarkın arka yüzü: biçimi değil dosyanın kendisini değiştiren araçlar. Ön yüz dönüştürür, arka yüz düzenler.
enum FileTool: String, CaseIterable {
    case crop, rotate, halfSize, grayscale, stripMetadata, imagesToPDF
    case compressPDF, splitPDF, mergePDF
    case zip

    var title: String {
        switch self {
        case .crop: "Kırp"
        case .rotate: "Döndür"
        case .halfSize: "Yarı boyut"
        case .grayscale: "Siyah beyaz"
        case .stripMetadata: "Meta sil"
        case .imagesToPDF: "Tek PDF"
        case .compressPDF: "Küçült"
        case .splitPDF: "Böl"
        case .mergePDF: "Birleştir"
        case .zip: "ZIP"
        }
    }

    var symbol: String {
        switch self {
        case .crop: "crop"
        case .rotate: "rotate.right"
        case .halfSize: "arrow.down.right.and.arrow.up.left"
        case .grayscale: "circle.lefthalf.filled"
        case .stripMetadata: "location.slash"
        case .imagesToPDF: "doc.on.doc"
        case .compressPDF: "arrow.down.doc"
        case .splitPDF: "square.split.2x1"
        case .mergePDF: "rectangle.stack.badge.plus"
        case .zip: "doc.zipper"
        }
    }

    var hint: String {
        switch self {
        case .crop: "Çerçeve çiz, yalnızca o kısım kalsın"
        case .rotate: "90° saat yönünde"
        case .halfSize: "En ve boy yarıya iner"
        case .grayscale: "Renkler gri tonlara döner"
        case .stripMetadata: "Konum, kamera ve tarih bilgisi silinir"
        case .imagesToPDF: "Görseller ad sırasıyla tek PDF olur"
        case .compressPDF: "Görselleri sıkıştırıp dosyayı küçültür"
        case .splitPDF: "Her sayfa ayrı PDF olur"
        case .mergePDF: "PDF'ler ad sırasıyla tek dosya olur"
        case .zip: "Tek arşivde toplar"
        }
    }

    /// Aileye ve dosya sayısına uyan araçlar; birleştirme gibi olanlar ancak birden çok dosyayla anlamlı.
    static func tools(for family: FormatFamily, count: Int) -> [FileTool] {
        let many = count > 1
        switch family {
        case .image: return [.crop, .rotate, .halfSize, .grayscale, .stripMetadata] + (many ? [.imagesToPDF] : []) + [.zip]
        case .pdf: return (many ? [.mergePDF] : []) + [.compressPDF, .splitPDF, .zip]
        case .download: return []
        case .video, .audio, .document, .data: return [.zip]
        }
    }
}

/// Araçların işi. Kaynak dosyaya dokunulmaz; sonuç yanına `ad-ek.uzantı` olarak yazılır.
enum FileToolRunner {
    static func run(_ tool: FileTool, on sources: [URL]) async throws -> [URL] {
        switch tool {
        case .crop: return []  // Pencere ister; çark `CropController` ile açar.
        case .rotate: return try sources.map { try editImage($0, suffix: "döndürülmüş", rotate: true) }
        case .halfSize: return try sources.map { try editImage($0, suffix: "küçük", scale: 0.5) }
        case .grayscale: return try sources.map { try editImage($0, suffix: "siyah-beyaz", grayscale: true) }
        case .stripMetadata: return try sources.map { try editImage($0, suffix: "temiz", keepMetadata: false) }
        case .imagesToPDF: return [try imagesToPDF(sorted(sources))]
        case .compressPDF: return try sources.map(compressPDF)
        case .splitPDF: return try sources.flatMap(splitPDF)
        case .mergePDF: return [try mergePDF(sorted(sources))]
        case .zip: return [try await zip(sources)]
        }
    }

    /// Finder seçimi sırasız gelir; ad sırası (1, 2, 10) öngörülebilir olandır.
    private static func sorted(_ urls: [URL]) -> [URL] {
        urls.sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
    }

    static func destination(for source: URL, suffix: String, fileExtension: String? = nil) -> URL {
        FormatConverter.uniqueURL(
            in: FormatConverter.outputDirectory(for: source),
            name: source.deletingPathExtension().lastPathComponent + "-" + suffix,
            fileExtension: fileExtension ?? source.pathExtension
        )
    }

    // MARK: - Görsel

    /// ImageIO'nun yazabildiği biçimde kalır; yazamadığında (ör. WebP) PNG olur.
    static func outputType(for source: URL) -> (UTType, String) {
        let writable = CGImageDestinationCopyTypeIdentifiers() as? [String] ?? []
        if let type = UTType(filenameExtension: source.pathExtension), writable.contains(type.identifier) {
            return (type, source.pathExtension)
        }
        return (.png, "png")
    }

    private static func editImage(
        _ source: URL, suffix: String, rotate: Bool = false, scale: CGFloat = 1, grayscale: Bool = false, keepMetadata: Bool = true
    ) throws -> URL {
        guard let input = CGImageSourceCreateWithURL(source as CFURL, nil), var image = FormatConverter.uprightImage(input) else {
            throw ConversionError("Görsel okunamadı")
        }
        if scale != 1 {
            let longest = Int(CGFloat(max(image.width, image.height)) * scale)
            image = FormatConverter.uprightImage(input, maxSide: max(1, longest)) ?? image
        }
        if rotate, let turned = rotatedClockwise(image) { image = turned }
        if grayscale, let gray = desaturated(image) { image = gray }

        let (type, fileExtension) = outputType(for: source)
        let destination = destination(for: source, suffix: suffix, fileExtension: fileExtension)
        // Meta veri silinince yalnızca kalite kalır; EXIF, GPS, TIFF, IPTC sözlükleri hiç yazılmaz.
        var properties = keepMetadata
            ? FormatConverter.withoutOrientation(CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any] ?? [:])
            : [:]
        if [UTType.jpeg, .heic].contains(type) || type.identifier == "public.avif" {
            properties[kCGImageDestinationLossyCompressionQuality] = FormatConverter.imageQuality
        }
        try write(image, type: type, properties: properties, to: destination)
        return destination
    }

    static func write(_ image: CGImage, type: UTType, properties: [CFString: Any], to destination: URL) throws {
        var image = image
        // JPEG şeffaflık taşımaz; kenarlar siyah değil beyaz çıksın.
        if type == .jpeg || type == .bmp, let opaque = FormatConverter.flattened(image) { image = opaque }
        guard let output = CGImageDestinationCreateWithURL(destination as CFURL, type.identifier as CFString, 1, nil) else {
            throw ConversionError("Görsel yazılamıyor")
        }
        CGImageDestinationAddImage(output, image, properties as CFDictionary)
        guard CGImageDestinationFinalize(output) else {
            try? FileManager.default.removeItem(at: destination)
            throw ConversionError("Görsel yazılamadı")
        }
    }

    private static func rotatedClockwise(_ image: CGImage) -> CGImage? {
        guard let context = CGContext(
            data: nil, width: image.height, height: image.width, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
        ) else { return nil }
        // Core Graphics'te y yukarı bakar: saat yönünde 90° için önce sağa kaydırıp -90° döndür.
        context.translateBy(x: 0, y: CGFloat(image.width))
        context.rotate(by: -.pi / 2)
        context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        return context.makeImage()
    }

    /// Core Image doygunluğu sıfırlar; gri bitmap bağlamının aksine şeffaflığı korur.
    private static func desaturated(_ image: CGImage) -> CGImage? {
        let input = CIImage(cgImage: image)
        let output = input.applyingFilter("CIColorControls", parameters: [kCIInputSaturationKey: 0])
        return CIContext().createCGImage(output, from: input.extent)
    }

    // MARK: - PDF

    private static func imagesToPDF(_ sources: [URL]) throws -> URL {
        let document = PDFDocument()
        for source in sources {
            guard let input = CGImageSourceCreateWithURL(source as CFURL, nil), let image = FormatConverter.uprightImage(input),
                  let page = PDFPage(image: NSImage(cgImage: image, size: .zero)) else { continue }
            document.insert(page, at: document.pageCount)
        }
        guard document.pageCount > 0, let first = sources.first else { throw ConversionError("Görseller okunamadı") }
        let destination = destination(for: first, suffix: "birleşik", fileExtension: "pdf")
        guard document.write(to: destination) else { throw ConversionError("PDF yazılamadı") }
        return destination
    }

    private static func mergePDF(_ sources: [URL]) throws -> URL {
        let merged = PDFDocument()
        for source in sources {
            let document = try FormatConverter.openPDF(source)
            for index in 0..<document.pageCount {
                if let page = document.page(at: index) { merged.insert(page, at: merged.pageCount) }
            }
        }
        guard merged.pageCount > 0, let first = sources.first else { throw ConversionError("PDF'lerde sayfa yok") }
        let destination = destination(for: first, suffix: "birleşik", fileExtension: "pdf")
        guard merged.write(to: destination) else { throw ConversionError("PDF yazılamadı") }
        return destination
    }

    private static func splitPDF(_ source: URL) throws -> [URL] {
        let document = try FormatConverter.openPDF(source)
        guard document.pageCount > 1 else { throw ConversionError("PDF zaten tek sayfa") }
        return try (0..<document.pageCount).compactMap { index in
            guard let page = document.page(at: index) else { return nil }
            let single = PDFDocument()
            single.insert(page, at: 0)
            let destination = destination(for: source, suffix: "\(index + 1)", fileExtension: "pdf")
            guard single.write(to: destination) else { throw ConversionError("PDF yazılamadı") }
            return destination
        }
    }

    /// PDFKit görselleri JPEG'e çevirip ekran çözünürlüğüne indirir; metin ve çizimler vektör kalır.
    private static func compressPDF(_ source: URL) throws -> URL {
        let document = try FormatConverter.openPDF(source)
        let destination = destination(for: source, suffix: "küçük", fileExtension: "pdf")
        let options: [PDFDocumentWriteOption: Any] = [.saveImagesAsJPEGOption: true, .optimizeImagesForScreenOption: true]
        guard document.write(to: destination, withOptions: options) else { throw ConversionError("PDF yazılamadı") }
        let size = { (url: URL) in (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0 }
        guard size(destination) < size(source) else {
            try? FileManager.default.removeItem(at: destination)
            throw ConversionError("PDF zaten olabildiğince küçük")
        }
        return destination
    }

    // MARK: - Arşiv

    /// Hepsi aynı klasördeyse yollar göreli verilir ki arşivde klasör ağacı oluşmasın.
    private static func zip(_ sources: [URL]) async throws -> URL {
        guard let first = sources.first else { throw ConversionError("Arşivlenecek dosya yok") }
        let parent = first.deletingLastPathComponent()
        let sameFolder = sources.allSatisfy { $0.deletingLastPathComponent() == parent }
        let name = sources.count == 1 ? first.deletingPathExtension().lastPathComponent : "Arşiv"
        let destination = FormatConverter.uniqueURL(in: FormatConverter.outputDirectory(for: first), name: name, fileExtension: "zip")
        // -X: macOS'e özgü ek öznitelikler (._ dosyaları) arşive girmesin; -y: takma adlar bağlantı olarak kalsın.
        let paths = sameFolder ? sources.map(\.lastPathComponent) : sources.map(\.path)
        let arguments = ["-q", "-r", "-X", "-y"] + (sameFolder ? [] : ["-j"]) + [destination.path] + paths
        do {
            try await runProcess("/usr/bin/zip", arguments, in: sameFolder ? parent : nil)
        } catch {
            try? FileManager.default.removeItem(at: destination)
            throw ConversionError("Arşiv oluşturulamadı")
        }
        return destination
    }

    private static func runProcess(_ tool: String, _ arguments: [String], in directory: URL?) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            let task = Process()
            task.executableURL = URL(fileURLWithPath: tool)
            task.arguments = arguments
            task.currentDirectoryURL = directory
            task.standardOutput = FileHandle.nullDevice
            task.standardError = FileHandle.nullDevice
            task.terminationHandler = { finished in
                if finished.terminationStatus == 0 {
                    continuation.resume()
                } else {
                    continuation.resume(throwing: ConversionError("İşlem başarısız"))
                }
            }
            do { try task.run() } catch { continuation.resume(throwing: error) }
        }
    }
}
