import AppKit
import Carbon.HIToolbox
import SwiftUI

/// Görselleri sırayla kırpar: çerçeveyi sürükle, oranı seç, Return kaydeder ve sıradakine geçer, Esc kapatır.
/// Çark araç penceresi gerektirdiğinden bu, uygulamanın öne geldiği tek yerlerden biri.
final class CropController {
    static let shared = CropController()

    private var window: NSWindow?
    private let model = CropModel()
    private var keyMonitor: Any?
    private var onFinish: (([URL]) -> Void)?

    func present(_ sources: [URL], onFinish: @escaping ([URL]) -> Void) {
        model.queue = sources
        model.index = 0
        model.outputs = []
        self.onFinish = onFinish
        guard model.loadCurrent() else { return finish() }

        let window = window ?? makeWindow()
        window.title = model.title
        window.center()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        if keyMonitor == nil {
            keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
                guard let self, self.window?.isKeyWindow == true else { return event }
                switch Int(event.keyCode) {
                case kVK_Return, kVK_ANSI_KeypadEnter: self.save()
                case kVK_Escape: self.finish()
                default: return event
                }
                return nil
            }
        }
    }

    private func makeWindow() -> NSWindow {
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 760, height: 580),
            styleMask: [.titled, .closable, .resizable, .fullSizeContentView],
            backing: .buffered, defer: false
        )
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.level = .floating
        window.minSize = NSSize(width: 520, height: 420)
        window.contentView = NSHostingView(rootView: CropView(
            model: model,
            onSave: { [weak self] in self?.save() },
            onSkip: { [weak self] in self?.next() },
            onCancel: { [weak self] in self?.finish() }
        ))
        NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: window, queue: .main) { [weak self] _ in
            self?.finish(closing: false)
        }
        self.window = window
        return window
    }

    private func save() {
        do {
            if let output = try model.saveCurrent() { model.outputs.append(output) }
            next()
        } catch {
            model.error = error.localizedDescription
        }
    }

    private func next() {
        model.index += 1
        while model.index < model.queue.count {
            if model.loadCurrent() {
                window?.title = model.title
                return
            }
            model.index += 1
        }
        finish()
    }

    private func finish(closing: Bool = true) {
        guard let onFinish else { return }
        self.onFinish = nil
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        if closing { window?.orderOut(nil) }
        onFinish(model.outputs)
    }
}

/// Oranlar dikey fotoğrafta da doğru yönde uygulanır: 4:3 yatay görselde yatay, dikeyde dikey çerçevedir.
enum CropRatio: String, CaseIterable, Identifiable {
    case free, original, square, fourThree, threeTwo, sixteenNine
    var id: String { rawValue }

    var title: String {
        switch self {
        case .free: "Serbest"
        case .original: "Özgün"
        case .square: "1:1"
        case .fourThree: "4:3"
        case .threeTwo: "3:2"
        case .sixteenNine: "16:9"
        }
    }

    /// Genişlik / yükseklik; serbestte nil.
    func value(for size: CGSize) -> CGFloat? {
        let landscape = size.width >= size.height
        let ratio: CGFloat
        switch self {
        case .free: return nil
        case .original: return size.width / size.height
        case .square: return 1
        case .fourThree: ratio = 4 / 3
        case .threeTwo: ratio = 3 / 2
        case .sixteenNine: ratio = 16 / 9
        }
        return landscape ? ratio : 1 / ratio
    }
}

@Observable
final class CropModel {
    var queue: [URL] = []
    var index = 0
    var outputs: [URL] = []
    var image: CGImage?
    /// Görselin piksel boyutuna göre 0…1 aralığında, sol üst köşeden.
    var rect = CGRect(x: 0, y: 0, width: 1, height: 1)
    var ratio: CropRatio = .free
    var error: String?

    var title: String {
        guard queue.indices.contains(index) else { return "Kırp" }
        return queue.count > 1 ? "Kırp · \(queue[index].lastPathComponent) (\(index + 1)/\(queue.count))" : "Kırp · \(queue[index].lastPathComponent)"
    }

    var pixelSize: CGSize { image.map { CGSize(width: $0.width, height: $0.height) } ?? CGSize(width: 1, height: 1) }

    /// Tam çözünürlükte, EXIF yönü uygulanmış görsel; kaydedilen de budur.
    func loadCurrent() -> Bool {
        error = nil
        guard queue.indices.contains(index),
              let input = CGImageSourceCreateWithURL(queue[index] as CFURL, nil),
              let image = FormatConverter.uprightImage(input) else { return false }
        self.image = image
        rect = CGRect(x: 0, y: 0, width: 1, height: 1)
        applyRatio()
        return true
    }

    /// Oran değişince çerçeve mevcut merkezinde, sığabildiği en büyük boyda yeniden kurulur.
    func applyRatio() {
        guard let target = ratio.value(for: pixelSize) else { return }
        // Normalleştirilmiş uzayda oran, piksel oranının görsel oranına bölümüdür.
        let normalized = target / (pixelSize.width / pixelSize.height)
        var width = rect.width
        var height = width / normalized
        if height > 1 { height = 1; width = normalized }
        if width > 1 { width = 1; height = 1 / normalized }
        let center = CGPoint(x: rect.midX, y: rect.midY)
        rect = CGRect(
            x: min(max(center.x - width / 2, 0), 1 - width),
            y: min(max(center.y - height / 2, 0), 1 - height),
            width: width, height: height
        )
    }

    func saveCurrent() throws -> URL? {
        guard let image, queue.indices.contains(index) else { return nil }
        let source = queue[index]
        let pixels = CGRect(
            x: (rect.minX * CGFloat(image.width)).rounded(), y: (rect.minY * CGFloat(image.height)).rounded(),
            width: (rect.width * CGFloat(image.width)).rounded(), height: (rect.height * CGFloat(image.height)).rounded()
        )
        // CGImage kırpması sol üst köşeden sayar; model de öyle tutulduğu için çevirmeye gerek yok.
        guard pixels.width >= 1, pixels.height >= 1, let cropped = image.cropping(to: pixels) else {
            throw ConversionError("Çerçeve çok küçük")
        }
        let (type, fileExtension) = FileToolRunner.outputType(for: source)
        let destination = FileToolRunner.destination(for: source, suffix: "kırpılmış", fileExtension: fileExtension)
        var properties: [CFString: Any] = [:]
        if let input = CGImageSourceCreateWithURL(source as CFURL, nil) {
            properties = FormatConverter.withoutOrientation(CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any] ?? [:])
        }
        properties[kCGImageDestinationLossyCompressionQuality] = FormatConverter.imageQuality
        try FileToolRunner.write(cropped, type: type, properties: properties, to: destination)
        return destination
    }
}

private struct CropView: View {
    @Bindable var model: CropModel
    let onSave: () -> Void
    let onSkip: () -> Void
    let onCancel: () -> Void

    var body: some View {
        VStack(spacing: 12) {
            GeometryReader { area in
                if let image = model.image {
                    let fitted = fit(model.pixelSize, in: area.size)
                    ZStack(alignment: .topLeading) {
                        Image(decorative: image, scale: 1).resizable().frame(width: fitted.width, height: fitted.height)
                        CropOverlay(model: model, size: fitted)
                    }
                    .frame(width: fitted.width, height: fitted.height)
                    .position(x: area.size.width / 2, y: area.size.height / 2)
                }
            }
            .padding(.top, 24)

            HStack(spacing: 10) {
                Picker("Oran", selection: $model.ratio) {
                    ForEach(CropRatio.allCases) { Text($0.title).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(maxWidth: 360)
                .onChange(of: model.ratio) { _, _ in model.applyRatio() }
                Text(sizeLabel).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                Spacer()
                if let error = model.error { Text(error).font(.caption).foregroundStyle(.red) }
                Button("Vazgeç", action: onCancel)
                if model.queue.count > 1 { Button("Atla", action: onSkip) }
                Button("Kaydet", action: onSave).buttonStyle(.borderedProminent)
            }
        }
        .padding(16)
        .frame(minWidth: 520, minHeight: 420)
    }

    private var sizeLabel: String {
        "\(Int(model.rect.width * model.pixelSize.width)) × \(Int(model.rect.height * model.pixelSize.height))"
    }

    private func fit(_ size: CGSize, in area: CGSize) -> CGSize {
        let scale = min(area.width / size.width, area.height / size.height)
        return CGSize(width: size.width * scale, height: size.height * scale)
    }
}

/// Dışarısı karartılır; çerçevenin içi sürüklenince taşınır, köşeleri sürüklenince boyutlanır.
private struct CropOverlay: View {
    @Bindable var model: CropModel
    let size: CGSize

    @State private var start: CGRect?

    private enum Handle: CaseIterable { case topLeft, topRight, bottomLeft, bottomRight }

    var body: some View {
        let frame = CGRect(x: model.rect.minX * size.width, y: model.rect.minY * size.height,
                           width: model.rect.width * size.width, height: model.rect.height * size.height)
        ZStack(alignment: .topLeading) {
            Path { path in
                path.addRect(CGRect(origin: .zero, size: size))
                path.addRect(frame)
            }
            .fill(Color.black.opacity(0.55), style: FillStyle(eoFill: true))
            .allowsHitTesting(false)

            Rectangle()
                .strokeBorder(Color.white, lineWidth: 1.5)
                .background(thirds)
                .contentShape(Rectangle())
                .frame(width: frame.width, height: frame.height)
                .offset(x: frame.minX, y: frame.minY)
                .gesture(move)

            ForEach(Handle.allCases, id: \.self) { handle in
                Circle()
                    .fill(Color.white)
                    .overlay(Circle().stroke(Color.black.opacity(0.3)))
                    .frame(width: 14, height: 14)
                    .contentShape(Rectangle().size(width: 28, height: 28).offset(x: -7, y: -7))
                    .offset(x: corner(handle, of: frame).x - 7, y: corner(handle, of: frame).y - 7)
                    .gesture(resize(handle))
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .coordinateSpace(name: "crop")
    }

    /// Üçler kuralı çizgileri.
    private var thirds: some View {
        GeometryReader { box in
            Path { path in
                for step in 1...2 {
                    let x = box.size.width * CGFloat(step) / 3
                    let y = box.size.height * CGFloat(step) / 3
                    path.move(to: CGPoint(x: x, y: 0)); path.addLine(to: CGPoint(x: x, y: box.size.height))
                    path.move(to: CGPoint(x: 0, y: y)); path.addLine(to: CGPoint(x: box.size.width, y: y))
                }
            }
            .stroke(Color.white.opacity(0.35), lineWidth: 0.5)
        }
    }

    private func corner(_ handle: Handle, of frame: CGRect) -> CGPoint {
        switch handle {
        case .topLeft: CGPoint(x: frame.minX, y: frame.minY)
        case .topRight: CGPoint(x: frame.maxX, y: frame.minY)
        case .bottomLeft: CGPoint(x: frame.minX, y: frame.maxY)
        case .bottomRight: CGPoint(x: frame.maxX, y: frame.maxY)
        }
    }

    private var move: some Gesture {
        DragGesture(minimumDistance: 1)
            .onChanged { value in
                let origin = start ?? model.rect
                start = origin
                let dx = value.translation.width / size.width
                let dy = value.translation.height / size.height
                model.rect.origin = CGPoint(
                    x: min(max(origin.minX + dx, 0), 1 - origin.width),
                    y: min(max(origin.minY + dy, 0), 1 - origin.height)
                )
            }
            .onEnded { _ in start = nil }
    }

    private func resize(_ handle: Handle) -> some Gesture {
        // Tutamaç ofsetle yerleştiği için konum kendi uzayında değil, kaplamanın uzayında okunur.
        DragGesture(minimumDistance: 0, coordinateSpace: .named("crop"))
            .onChanged { value in
                let origin = start ?? model.rect
                start = origin
                // Karşı köşe sabit kalır.
                let anchor: CGPoint
                switch handle {
                case .topLeft: anchor = CGPoint(x: origin.maxX, y: origin.maxY)
                case .topRight: anchor = CGPoint(x: origin.minX, y: origin.maxY)
                case .bottomLeft: anchor = CGPoint(x: origin.maxX, y: origin.minY)
                case .bottomRight: anchor = CGPoint(x: origin.minX, y: origin.minY)
                }
                let point = CGPoint(
                    x: min(max(value.location.x / size.width, 0), 1),
                    y: min(max(value.location.y / size.height, 0), 1)
                )
                let minimum: CGFloat = 0.03
                var width = max(abs(point.x - anchor.x), minimum)
                var height = max(abs(point.y - anchor.y), minimum)
                if let target = model.ratio.value(for: model.pixelSize) {
                    let normalized = target / (model.pixelSize.width / model.pixelSize.height)
                    // Uzun kenar sürüklenen yönü izler, öteki orana uyar; sınırı aşan küçülür.
                    if width / height > normalized { height = width / normalized } else { width = height * normalized }
                    let roomX = point.x < anchor.x ? anchor.x : 1 - anchor.x
                    let roomY = point.y < anchor.y ? anchor.y : 1 - anchor.y
                    let shrink = min(1, roomX / width, roomY / height)
                    width *= shrink
                    height *= shrink
                }
                let x = point.x < anchor.x ? anchor.x - width : anchor.x
                let y = point.y < anchor.y ? anchor.y - height : anchor.y
                model.rect = CGRect(x: max(0, x), y: max(0, y), width: min(width, 1), height: min(height, 1))
            }
            .onEnded { _ in start = nil }
    }
}
