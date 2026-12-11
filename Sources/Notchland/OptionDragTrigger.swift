import AppKit

/// ⌥ basılıyken dosya sürüklenince çarkı imlecin altında açar; dosya bir dilime bırakılır.
/// Fare olaylarının genel izleyicisi Erişilebilirlik izni istemez. Sürüklenen dosyalar sürükleme panosundan okunur:
/// pano basıştan sonra değişmediyse sürüklenen bir dosya değil, pencere veya seçimdir.
final class OptionDragTrigger {
    var onDrag: (([URL]) -> Void)?

    /// Bu kadar kaymadan sürükleme sayılmaz: ⌥ tıklamaları ve titrek basışlar çarkı açmasın.
    private static let threshold: CGFloat = 8

    private let pasteboard = NSPasteboard(name: .drag)
    private var monitors: [Any] = []
    private var downLocation: NSPoint?
    private var downChangeCount = 0
    private var hasFired = false

    func start() {
        guard monitors.isEmpty else { return }
        let handlers: [(NSEvent.EventTypeMask, () -> Void)] = [
            (.leftMouseDown, { [weak self] in self?.mouseDown() }),
            (.leftMouseDragged, { [weak self] in self?.mouseDragged() }),
            (.leftMouseUp, { [weak self] in self?.downLocation = nil }),
        ]
        for (mask, handler) in handlers {
            if let monitor = NSEvent.addGlobalMonitorForEvents(matching: mask, handler: { _ in handler() }) {
                monitors.append(monitor)
            }
        }
    }

    func stop() {
        monitors.forEach(NSEvent.removeMonitor)
        monitors.removeAll()
    }

    private func mouseDown() {
        downLocation = NSEvent.mouseLocation
        downChangeCount = pasteboard.changeCount
        hasFired = false
    }

    private func mouseDragged() {
        guard !hasFired, let downLocation, AppSettings.shared.optionDragWheel else { return }
        // Yalnızca ⌥: ⌘⌥ Finder'da takma ad yapar, ⌃ ile birlikte başka bir şey isteniyordur.
        // Tuş sürükleme başladıktan sonra da basılabilir; her olayda yeniden bakılır.
        let flags = NSEvent.modifierFlags.intersection(.deviceIndependentFlagsMask)
        guard flags.contains(.option), flags.isDisjoint(with: [.command, .control]) else { return }
        let mouse = NSEvent.mouseLocation
        guard hypot(mouse.x - downLocation.x, mouse.y - downLocation.y) > Self.threshold,
              pasteboard.changeCount != downChangeCount else { return }
        let urls = pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
        guard !urls.isEmpty else { return }
        hasFired = true
        onDrag?(urls)
    }
}
