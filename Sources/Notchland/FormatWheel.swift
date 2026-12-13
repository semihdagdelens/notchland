import AppKit
import Carbon.HIToolbox
import SwiftUI

/// Çark, çentiğin paneline sığmadığı için imlecin çevresinde açılan kendi panelinde durur.
private final class FormatWheelPanel: NSPanel {
    init(side: CGFloat) {
        super.init(
            contentRect: NSRect(x: 0, y: 0, width: side, height: side),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .statusBar + 2
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        isMovable = false
    }

    /// Esc, Tab ve yön tuşları için odak alır; uygulamayı etkinleştirmediğinden kapanınca odak öndeki uygulamaya döner.
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

/// ⌥ ile sürüklenen dosyanın bırakıldığı yer. Dilimi imlecin yönü seçer; bırakmak onu onaylar.
private final class WheelDropView: NSView {
    var onUpdate: (() -> Bool)?
    var onDrop: (() -> Void)?

    override init(frame: NSRect) {
        super.init(frame: frame)
        registerForDraggedTypes([.fileURL])
    }

    required init?(coder: NSCoder) { fatalError() }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation { operation() }
    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation { operation() }

    /// Göbekte bırakmak vazgeçmektir: işlem yok denince dosya yerine geri süzülür.
    private func operation() -> NSDragOperation { onUpdate?() == true ? .copy : [] }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        onDrop?()
        return true
    }
}

/// Dilimdeki şey: ön yüzde bir biçim, arka yüzde bir araç.
enum WheelItem: Hashable {
    case format(FileFormat)
    case tool(FileTool)

    var title: String {
        switch self {
        case .format(let format): format.title
        case .tool(let tool): tool.title
        }
    }

    var symbol: String {
        switch self {
        case .format(let format): format.symbol
        case .tool(let tool): tool.symbol
        }
    }

    var hint: String {
        switch self {
        case .format(let format): format.hint
        case .tool(let tool): tool.hint
        }
    }
}

@Observable
private final class FormatWheelModel {
    var sources: [URL] = []
    var front: [WheelItem] = []
    var back: [WheelItem] = []
    var isBack = false
    /// Çevirme sırasında dikey eksen etrafındaki açı.
    var flipAngle: Double = 0
    var family: FormatFamily = .image
    var highlighted: Int?
    var isOpen = false
    var isDragging = false

    var items: [WheelItem] { isBack ? back : front }
    var canFlip: Bool { !front.isEmpty && !back.isEmpty }
}

/// Dosya formatı değiştirici. Üç yoldan açılır: kısayolu basılı tutup bir dilime kaydırmak, ⌥ ile bir dosyayı
/// sürükleyip dilime bırakmak, ya da çentiğe/listeye bırakılan dosya. Kısa basılırsa çark açık kalır; tıklamayla,
/// yön tuşları ve Return ile seçilir, Tab veya kaydırma arka yüze (araçlara) çevirir, Esc kapatır.
final class FormatWheelController {
    /// Finder'da seçim yoksa kullanılacak dosyalar (panodaki son dosya veya görsel).
    var fallbackSources: () -> [URL] = { [] }
    /// Çark açılmadan hemen önce (notch kapansın).
    var onWillOpen: (() -> Void)?
    var onNotice: ((_ title: String, _ body: String) -> Void)?

    private(set) var isVisible = false

    private static let side: CGFloat = 460
    /// Bundan uzun basılırsa bırakmak seçim sayılır; kısa basış çarkı açık bırakır.
    private static let holdThreshold: TimeInterval = 0.3
    /// Göbek bölgesi: imleç buraya dönünce seçim kalkar, bırakmak vazgeçmek olur.
    private static let deadZone: CGFloat = 36
    /// Tekerleğin tek bir çevirişi art arda birçok olay üretir; bu aralıktakiler tek çevirme sayılır.
    private static let wheelQuiet: TimeInterval = 0.35

    private let model = FormatWheelModel()
    private let dragTrigger = OptionDragTrigger()
    private var panel: FormatWheelPanel?
    private var monitors: [Any] = []
    private var pressedAt: Date?
    private var isResolving = false
    private var isFlipping = false
    private var lastWheel = Date.distantPast
    /// Sürüklerken olaylar sürükleme oturumuna gittiği için imleç ve düğme zamanlayıcıyla izlenir.
    private var dragTimer: Timer?
    private var didDrop = false

    init() {
        dragTrigger.onDrag = { [weak self] urls in self?.open(urls, dragging: true) }
        dragTrigger.start()
    }

    // MARK: - Açılış

    func hotKeyPressed() {
        if isVisible { return close() }
        guard !isResolving else { return }
        isResolving = true
        pressedAt = Date()
        let isFinderFront = NSWorkspace.shared.frontmostApplication?.bundleIdentifier == "com.apple.finder"
        // osascript ilk kullanımda izin penceresini bekler; ana kuyruğu bloklamasın.
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let selection = isFinderFront ? Self.finderSelection() : []
            DispatchQueue.main.async {
                guard let self else { return }
                self.isResolving = false
                self.open(selection.isEmpty ? self.fallbackSources() : selection)
            }
        }
    }

    func hotKeyReleased() {
        guard isVisible, !model.isDragging, let pressedAt, Date().timeIntervalSince(pressedAt) >= Self.holdThreshold else { return }
        confirm()
    }

    /// Çarkı verilen dosyalar için açar. Karışık seçimde ilk dosyanın ailesi kullanılır.
    func open(_ urls: [URL], dragging: Bool = false) {
        guard !isVisible else { return }
        guard let first = urls.first else {
            onNotice?("Dönüştürülecek dosya yok", "Finder'da bir dosya seç, ⌥ ile sürükle ya da video bağlantısı kopyala")
            return
        }
        guard let family = FormatFamily(url: first) else {
            // Sürüklerken her dosya için uyarı çıkarmak gürültü olur; çark sessizce açılmaz.
            if !dragging { onNotice?("\(first.lastPathComponent) dönüştürülemiyor", "Bu dosya türü desteklenmiyor") }
            return
        }
        let sources = urls.filter { FormatFamily(url: $0) == family }
        let front = family.targets(for: sources).map(WheelItem.format)
        let back = FileTool.tools(for: family, count: sources.count).map(WheelItem.tool)
        guard !front.isEmpty || !back.isEmpty else { return }

        onWillOpen?()
        model.sources = sources
        model.front = front
        model.back = back
        model.isBack = front.isEmpty
        model.flipAngle = 0
        model.family = family
        model.highlighted = nil
        model.isDragging = dragging

        let panel = panel ?? makePanel()
        panel.setFrameOrigin(Self.origin(forMouse: NSEvent.mouseLocation))
        panel.makeKeyAndOrderFront(nil)
        isVisible = true
        startMonitoring()
        if dragging { startDragTracking() }
        withAnimation(.spring(response: 0.26, dampingFraction: 0.74)) { model.isOpen = true }
    }

    private func makePanel() -> FormatWheelPanel {
        let panel = FormatWheelPanel(side: Self.side)
        let container = WheelDropView(frame: NSRect(x: 0, y: 0, width: Self.side, height: Self.side))
        let hosting = NSHostingView(rootView: FormatWheelView(model: model))
        hosting.frame = container.bounds
        hosting.autoresizingMask = [.width, .height]
        container.addSubview(hosting)
        container.onUpdate = { [weak self] in
            guard let self, self.model.isDragging else { return false }
            self.trackMouse()
            return self.model.highlighted != nil
        }
        container.onDrop = { [weak self] in
            guard let self, self.model.isDragging else { return }
            self.didDrop = true
            self.confirm()
        }
        panel.contentView = container
        self.panel = panel
        return panel
    }

    /// Çark imlecin çevresinde açılır ki küçük bir hareket dilim seçsin; ekrandan taşmasın diye kenarlara yaslanır.
    private static func origin(forMouse mouse: NSPoint) -> NSPoint {
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
        let frame = screen?.visibleFrame ?? NSRect(origin: .zero, size: CGSize(width: side, height: side))
        return NSPoint(
            x: min(max(mouse.x - side / 2, frame.minX), frame.maxX - side),
            y: min(max(mouse.y - side / 2, frame.minY), frame.maxY - side)
        )
    }

    /// Finder'daki seçimin yolları; izin yoksa veya seçim yoksa boş.
    private static func finderSelection() -> [URL] {
        let script = """
        tell application "Finder" to set picked to selection as alias list
        set paths to ""
        repeat with item_ in picked
            set paths to paths & POSIX path of item_ & linefeed
        end repeat
        return paths
        """
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        task.arguments = ["-e", script]
        let output = Pipe()
        task.standardOutput = output
        task.standardError = FileHandle.nullDevice
        guard (try? task.run()) != nil else { return [] }
        let data = output.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        return String(decoding: data, as: UTF8.self).split(whereSeparator: \.isNewline).map { URL(fileURLWithPath: String($0)) }
    }

    // MARK: - Seçim

    private func startMonitoring() {
        let moves: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged]
        if let global = NSEvent.addGlobalMonitorForEvents(matching: moves, handler: { [weak self] _ in self?.trackMouse() }) {
            monitors.append(global)
        }
        // Panelin dışına tıklamak vazgeçmektir.
        if let outside = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown], handler: { [weak self] _ in self?.close() }) {
            monitors.append(outside)
        }
        // Sürüklerken imleç panelin dışında olabilir; tekerlek olayı o zaman başka uygulamaya gider.
        if let wheel = NSEvent.addGlobalMonitorForEvents(matching: .scrollWheel, handler: { [weak self] event in self?.scrolled(event) }) {
            monitors.append(wheel)
        }
        let local = NSEvent.addLocalMonitorForEvents(matching: [.mouseMoved, .leftMouseDragged, .leftMouseDown, .keyDown, .scrollWheel]) { [weak self] event in
            guard let self else { return event }
            switch event.type {
            case .leftMouseDown:
                self.trackMouse()
                self.confirm()
                return nil
            case .keyDown:
                return self.handleKey(event) ? nil : event
            case .scrollWheel:
                self.scrolled(event)
                return nil
            default:
                self.trackMouse()
                return event
            }
        }
        if let local { monitors.append(local) }
    }

    /// Sürükleme oturumu fare olaylarını yuttuğu için imleç ve düğme durumu doğrudan okunur.
    private func startDragTracking() {
        didDrop = false
        dragTimer?.invalidate()
        dragTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60, repeats: true) { [weak self] _ in
            guard let self else { return }
            self.trackMouse()
            guard NSEvent.pressedMouseButtons & 1 == 0 else { return }
            self.dragTimer?.invalidate()
            self.dragTimer = nil
            // Bırakma olayı düğmeden biraz sonra gelir; o arada kapanırsa dosya boşa düşer.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
                if !self.didDrop { self.close() }
            }
        }
    }

    private func handleKey(_ event: NSEvent) -> Bool {
        let count = model.items.count
        switch Int(event.keyCode) {
        case kVK_Escape:
            close()
        case kVK_Return, kVK_ANSI_KeypadEnter:
            confirm()
        case kVK_Tab:
            flip()
        case kVK_RightArrow, kVK_DownArrow:
            guard count > 0 else { return true }
            highlight(((model.highlighted ?? -1) + 1) % count)
        case kVK_LeftArrow, kVK_UpArrow:
            guard count > 0 else { return true }
            highlight(((model.highlighted ?? 0) - 1 + count) % count)
        default:
            return false
        }
        return true
    }

    private func scrolled(_ event: NSEvent) {
        guard isVisible, abs(event.scrollingDeltaY) + abs(event.scrollingDeltaX) > 0.5 else { return }
        let now = Date()
        defer { lastWheel = now }
        guard now.timeIntervalSince(lastWheel) > Self.wheelQuiet else { return }
        flip()
    }

    /// Kart gibi dikey eksende döner; yarıda, kenarı görünürken yüz değişir ki dilimler hep çizilen yüze ait olsun.
    private func flip() {
        guard model.canFlip, !isFlipping else { return }
        isFlipping = true
        withAnimation(.easeIn(duration: 0.1)) { model.flipAngle = 90 }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [weak self] in
            guard let self else { return }
            var instant = Transaction()
            instant.disablesAnimations = true
            withTransaction(instant) {
                self.model.isBack.toggle()
                self.model.highlighted = nil
                self.model.flipAngle = -90
            }
            DispatchQueue.main.async {
                withAnimation(.easeOut(duration: 0.12)) { self.model.flipAngle = 0 }
                self.isFlipping = false
                self.trackMouse()
            }
        }
    }

    /// İmlecin çark merkezine göre yönü dilimi belirler; panelin dışına çıkmak seçimi bozmaz.
    private func trackMouse() {
        guard let panel, isVisible, !isFlipping, !model.items.isEmpty else { return }
        let mouse = NSEvent.mouseLocation
        let dx = mouse.x - panel.frame.midX
        let dy = mouse.y - panel.frame.midY
        guard hypot(dx, dy) > Self.deadZone else { return highlight(nil) }
        let count = model.items.count
        let step = 2 * Double.pi / Double(count)
        // İlk dilim tepede ortalanır; açı saat yönünde artar.
        let angle = atan2(Double(dx), Double(dy))
        let index = Int((angle / step).rounded())
        highlight((index + count) % count)
    }

    private func highlight(_ index: Int?) {
        guard index != model.highlighted else { return }
        withAnimation(.spring(response: 0.16, dampingFraction: 0.72)) { model.highlighted = index }
        if index != nil, AppSettings.shared.hapticFeedback {
            NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now)
        }
    }

    private func confirm() {
        guard let index = model.highlighted, model.items.indices.contains(index) else { return close() }
        let item = model.items[index]
        let sources = model.sources
        let family = model.family
        close()
        switch item {
        case .format(let format): convert(sources, to: format, family: family)
        case .tool(let tool): run(tool, on: sources)
        }
    }

    private func close() {
        guard isVisible else { return }
        isVisible = false
        dragTimer?.invalidate()
        dragTimer = nil
        model.isDragging = false
        monitors.forEach(NSEvent.removeMonitor)
        monitors.removeAll()
        withAnimation(.easeOut(duration: 0.1)) { model.isOpen = false }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.11) { [weak self] in
            guard let self, !self.isVisible else { return }
            self.panel?.orderOut(nil)
        }
    }

    // MARK: - Dönüştürme

    /// Çark açılmadan, tek tıkla video bağlantısını indirir (ana sayfadaki MP3/MP4 düğmeleri).
    func download(_ link: URL, as format: FileFormat) {
        convert([link], to: format, family: .download)
    }

    /// Sürmekte olan indirmeler; yt-dlp süreci iptalde sonlandırılır.
    private var downloadTasks: [UUID: Task<Void, Never>] = [:]
    /// İndirme var/yok değişince (arayüzde iptal düğmesi için).
    var onDownloadActive: ((Bool) -> Void)?

    func cancelDownloads() {
        downloadTasks.values.forEach { $0.cancel() }
    }

    private func convert(_ sources: [URL], to format: FileFormat, family: FormatFamily) {
        // Video ve ses uzun sürebilir; çark onları beklemez, sonuç çentikte bildirilir.
        if family == .download {
            onNotice?("\(format.title) iniyor…", Self.describe(sources))
        } else if family == .video || family == .audio {
            onNotice?("\(format.title) hazırlanıyor…", Self.describe(sources))
        }
        let task = Task { @MainActor in
            var outputs: [URL] = []
            var failure: Error?
            for source in sources {
                do {
                    outputs.append(try await FormatConverter.convert(source, to: format, onProgress: progress(for: sources)))
                } catch {
                    failure = error
                }
            }
            ConversionHistory.shared.add(outputs)
            if failure is CancellationError {
                onNotice?("İndirme iptal edildi", Self.describe(sources))
            } else if let failure {
                let done = outputs.isEmpty ? "" : "\(outputs.count) tanesi oldu · "
                onNotice?("\(Self.describe(sources)) dönüştürülemedi", done + failure.localizedDescription)
            } else if format == .ocr, let first = outputs.first {
                let text = outputs.compactMap { try? String(contentsOf: $0, encoding: .utf8) }.joined(separator: "\n\n")
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(text, forType: .string)
                onNotice?("Metin panoya kopyalandı", outputs.count == 1 ? first.lastPathComponent : "\(outputs.count) TXT dosyası")
            } else {
                notifyDone(outputs, label: format.title)
            }
        }
        guard family == .download else { return }
        let id = UUID()
        downloadTasks[id] = task
        onDownloadActive?(true)
        Task { @MainActor [weak self] in
            await task.value
            self?.downloadTasks[id] = nil
            self?.onDownloadActive?(!(self?.downloadTasks.isEmpty ?? true))
        }
    }

    private func run(_ tool: FileTool, on sources: [URL]) {
        if tool == .crop {
            CropController.shared.present(sources) { [weak self] outputs in
                ConversionHistory.shared.add(outputs)
                self?.notifyDone(outputs, label: "kırpılmış görsel")
            }
            return
        }
        Task { @MainActor in
            do {
                let outputs = try await FileToolRunner.run(tool, on: sources)
                ConversionHistory.shared.add(outputs)
                notifyDone(outputs, label: "dosya")
            } catch {
                onNotice?("\(tool.title): \(Self.describe(sources))", error.localizedDescription)
            }
        }
    }

    private func notifyDone(_ outputs: [URL], label: String) {
        guard let first = outputs.first else { return }
        let folder = FileManager.default.displayName(atPath: first.deletingLastPathComponent().path)
        onNotice?(outputs.count == 1 ? "\(first.lastPathComponent) hazır" : "\(outputs.count) \(label) hazır", folder)
    }

    /// Her %10'da bir bildirir: bildirim kaybolmadan yenilenir, ama çentik sürekli titremez.
    private func progress(for sources: [URL]) -> (String, Int) -> Void {
        var lastStep = -1
        var lastLabel = ""
        return { [weak self] label, percent in
            let step = percent / 10
            guard step != lastStep || label != lastLabel else { return }
            lastStep = step
            lastLabel = label
            DispatchQueue.main.async {
                self?.onNotice?("\(label) iniyor · %\(step * 10)", Self.describe(sources))
            }
        }
    }

    private static func describe(_ sources: [URL]) -> String {
        sources.count == 1 ? sources[0].wheelName : "\(sources.count) dosya"
    }
}

private extension URL {
    /// Bağlantının son parçası ("watch") bir şey anlatmaz; site adı gösterilir.
    var wheelName: String { isFileURL ? lastPathComponent : (host ?? absoluteString) }
}

// MARK: - Görünüm

private struct FormatWheelView: View {
    let model: FormatWheelModel

    private static let innerRadius: CGFloat = 84
    private static let outerRadius: CGFloat = 196

    private var tint: Color {
        switch model.family {
        case .image: Color(red: 0.62, green: 0.42, blue: 1)
        case .video: Color(red: 1, green: 0.42, blue: 0.38)
        case .audio: Color(red: 0.25, green: 0.85, blue: 0.62)
        case .document: Color(red: 0.32, green: 0.6, blue: 1)
        case .pdf: Color(red: 1, green: 0.62, blue: 0.22)
        case .data: Color(red: 0.95, green: 0.8, blue: 0.25)
        case .download: Color(red: 1, green: 0.27, blue: 0.3)
        }
    }

    var body: some View {
        ZStack {
            // Arkadaki ekranı karartarak dikkati çarka toplar.
            RadialGradient(
                colors: [.black.opacity(0.6), .black.opacity(0.45), .clear],
                center: .center, startRadius: 120, endRadius: 230
            )
            ZStack {
                ForEach(Array(model.items.enumerated()), id: \.element) { index, item in
                    slice(item, index: index)
                }
                hub
            }
            .rotation3DEffect(.degrees(model.flipAngle), axis: (x: 0, y: 1, z: 0), perspective: 0.4)
            // Çevrilmez: arka yüzün varlığını gösteren ipucu çarkın alt kenarında durur.
            if model.canFlip {
                flipHint.offset(y: Self.outerRadius + 17)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .scaleEffect(model.isOpen ? 1 : 0.72)
        .opacity(model.isOpen ? 1 : 0)
        .environment(\.colorScheme, .dark)
    }

    /// "Tab" tuşunun çarkı çevirdiğini söyler; aksi halde arka yüzdeki araçları kimse keşfetmiyordu.
    private var flipHint: some View {
        HStack(spacing: 7) {
            KeyCap(text: "Tab ⇥")
            Text(model.isBack ? "Biçimlere dön" : "Araçlar: kırp, döndür, PDF, ZIP…")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(.white.opacity(0.9))
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 5)
        .background(Capsule().fill(Color.black.opacity(0.82)))
        .overlay(Capsule().strokeBorder(tint.opacity(0.55), lineWidth: 1))
    }

    private func slice(_ item: WheelItem, index: Int) -> some View {
        let count = model.items.count
        let step = 360 / Double(count)
        let center = Double(index) * step
        let isSelected = model.highlighted == index
        let radians = center * .pi / 180
        let shape = WheelSlice(
            centerAngle: center, width: step - (count > 1 ? 2.5 : 0),
            innerRadius: Self.innerRadius, outerRadius: Self.outerRadius
        )
        let labelRadius = (Self.innerRadius + Self.outerRadius) / 2
        // Seçili dilim merkezden dışarı doğru bir adım atar.
        let push: CGFloat = isSelected ? 8 : 0
        // Arka yüz biraz daha açık: hangi yüzde olunduğu bir bakışta anlaşılsın.
        let idle = model.isBack ? Color(white: 0.16).opacity(0.86) : Color.black.opacity(0.78)

        return ZStack {
            shape.fill(isSelected ? AnyShapeStyle(tint.opacity(0.92)) : AnyShapeStyle(idle))
            shape.stroke(Color.white.opacity(isSelected ? 0.75 : 0.12), lineWidth: isSelected ? 1.5 : 1)
            VStack(spacing: 5) {
                Image(systemName: item.symbol)
                    .font(.system(size: isSelected ? 24 : 20, weight: .semibold))
                    .frame(height: 28)
                Text(item.title)
                    .font(.system(size: isSelected ? 14 : 12, weight: .bold, design: .rounded))
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
                    .frame(maxWidth: 82)
            }
            .foregroundStyle(.white.opacity(isSelected ? 1 : 0.72))
            .offset(x: labelRadius * sin(radians), y: -labelRadius * cos(radians))
        }
        .offset(x: push * sin(radians), y: -push * cos(radians))
        .zIndex(isSelected ? 1 : 0)
    }

    /// Göbek: kaynak dosya ve seçili hedef.
    private var hub: some View {
        VStack(spacing: 3) {
            if let first = model.sources.first {
                Group {
                    if first.isFileURL {
                        Image(nsImage: FileIcon.icon(forFile: first.path)).resizable().scaledToFit()
                    } else {
                        Image(systemName: "arrow.down.circle.fill").resizable().scaledToFit().foregroundStyle(tint)
                    }
                }
                .frame(width: 30, height: 30)
                Text(model.sources.count == 1 ? first.wheelName : "\(model.sources.count) dosya")
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(.white.opacity(0.6))
                    .lineLimit(1)
                    .truncationMode(.middle)
            }
            if let index = model.highlighted, model.items.indices.contains(index) {
                let item = model.items[index]
                Text(model.isBack ? item.title : "→ \(item.title)")
                    .font(.system(size: 17, weight: .heavy, design: .rounded))
                    .foregroundStyle(tint)
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
                Text(item.hint)
                    .font(.system(size: 9, weight: .medium))
                    .foregroundStyle(.white.opacity(0.65))
                    .multilineTextAlignment(.center)
                    .lineLimit(2)
            } else {
                Text(model.isDragging ? "Bir dilime bırak" : "Bir dilim seç")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.white.opacity(0.85))
                Text("Ortada bırakırsan vazgeçer")
                    .font(.system(size: 9))
                    .foregroundStyle(.white.opacity(0.5))
                    .multilineTextAlignment(.center)
                if model.canFlip {
                    Text(model.isBack ? "⇥ Biçimler" : "⇥ Araçlar")
                        .font(.system(size: 9, weight: .semibold))
                        .foregroundStyle(tint.opacity(0.9))
                        .padding(.top, 1)
                }
            }
        }
        .padding(.horizontal, 14)
        .frame(width: (Self.innerRadius - 6) * 2, height: (Self.innerRadius - 6) * 2)
        .background(Circle().fill(Color.black.opacity(0.88)))
        .overlay(Circle().strokeBorder(tint.opacity(model.highlighted == nil ? 0.25 : 0.8), lineWidth: 1.5))
    }
}

/// Merkezi çerçevenin ortasında olan halka dilimi; açı tepeden saat yönünde derece cinsinden.
private struct WheelSlice: Shape {
    let centerAngle: Double
    let width: Double
    let innerRadius: CGFloat
    let outerRadius: CGFloat

    func path(in rect: CGRect) -> Path {
        let center = CGPoint(x: rect.midX, y: rect.midY)
        // SwiftUI'de 0° sağı gösterir; tepeye almak için 90° geri.
        let start = Angle.degrees(centerAngle - width / 2 - 90)
        let end = Angle.degrees(centerAngle + width / 2 - 90)
        var path = Path()
        path.addArc(center: center, radius: outerRadius, startAngle: start, endAngle: end, clockwise: false)
        path.addArc(center: center, radius: innerRadius, startAngle: end, endAngle: start, clockwise: true)
        path.closeSubpath()
        return path
    }
}
