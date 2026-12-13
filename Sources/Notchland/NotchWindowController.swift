import AppKit
import ApplicationServices
import SwiftUI

/// Notch'un etrafında duran, saydam ve odak çalmayan panel.
final class NotchPanel: NSPanel {
    init(contentRect: NSRect) {
        super.init(
            contentRect: contentRect,
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .statusBar + 1
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        isMovable = false
        ignoresMouseEvents = true
        acceptsMouseMovedEvents = true
    }

    /// Notch açıkken panel odak alır ki yön tuşları çalışsın; kapanınca odak öndeki uygulamaya döner.
    var allowsKeyFocus: () -> Bool = { false }

    /// Notch açık durdukça odak, sekme değişse de panelde kalır.
    var holdsKeyFocus: () -> Bool = { false }

    override var canBecomeKey: Bool { allowsKeyFocus() }
    override var canBecomeMain: Bool { false }

    /// Klavye odağını öndeki uygulamaya geri verir. Panel uygulamayı etkinleştirmediği için
    /// odaktaki pencerenin gizlenmesi, odağın etkin uygulamanın penceresine dönmesini sağlar.
    /// Panelin kendisini gizleyip göstermek notch'u bir an söndürdüğünden, odak önce görünmez
    /// bir pencereye aktarılır ve o gizlenir.
    /// `force`: notch açıkken de bırakır (yapıştırma ⌘V'si öndeki uygulamaya gitsin).
    static func releaseKeyFocus(force: Bool = false) {
        for case let panel as NotchPanel in NSApp.windows where panel.isKeyWindow && (force || !panel.holdsKeyFocus()) {
            focusSink.setFrameOrigin(NSPoint(x: panel.frame.midX, y: panel.frame.maxY - 1))
            focusSink.makeKeyAndOrderFront(nil)
            focusSink.orderOut(nil)
        }
    }

    private static let focusSink = FocusSinkPanel()
}

/// Odağı panelden almak için bir anlığına öne gelen, görünmez 1×1 pencere.
private final class FocusSinkPanel: NSPanel {
    init() {
        super.init(
            contentRect: NSRect(x: 0, y: 0, width: 1, height: 1),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: true
        )
        isOpaque = false
        backgroundColor = .clear
        alphaValue = 0
        hasShadow = false
        ignoresMouseEvents = true
        level = .statusBar
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        isReleasedWhenClosed = false
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

final class NotchWindowController {
    /// Görünümler bunu gövdelerinde okuduğu için ayar değişince kendiliğinden yeniden çizilir.
    static var expandedSize: CGSize {
        let settings = AppSettings.shared
        // Sekmeler alttayken panel o kadar uzar; içerik alanı küçülmez.
        let bottomBar: CGFloat = settings.tabBarPlacement == .bottom ? 24 : 0
        return CGSize(width: settings.panelWidth, height: settings.panelHeight + bottomBar)
    }
    /// Dikte paneli; panel çerçevesi `expandedSize`'a göre olduğundan en küçük panelden büyük olmamalı.
    static let dictationSize = CGSize(width: 520, height: 120)
    /// Dışa kıvrılan üst köşeler ve gölge için panelin notch'tan taşan payı.
    private static let panelMargin: CGFloat = 32
    /// Sürükleme sırasında notch'u açan, notch'tan daha geniş bölge.
    private static let dragActivationSize = CGSize(width: 360, height: 90)

    private let state = NotchState()
    private let media = MediaController()
    private let shelf = ShelfStore()
    private let downloads = DownloadsStore()
    private let battery = BatteryMonitor()
    private let volume = VolumeController()
    private let brightness = BrightnessController()
    let keyTap = MediaKeyTap()
    private let calendar = CalendarService()
    private let weather = WeatherService()
    private let clipboard = ClipboardStore()
    private let lyrics = LyricsService()
    private let stats = SystemStats()
    private let dictation = DictationService()
    private let headphones = HeadphoneMonitor()
    private let reminders = RemindersService()
    private let notes = NotesService()
    private let agents = AgentMonitor()
    private let notificationMirror = NotificationMirror()
    private let notificationHistory = NotificationHistory()
    private let menuBar = MenuBarWatcher()
    private let hotKey = GlobalHotKey()
    private lazy var keyboard = KeyboardNavigator(state: state, media: media)
    private let formatWheel = FormatWheelController()
    private var shortcutKeys: [AppShortcut: GlobalHotKey] = [:]
    private var panel: NotchPanel?
    private var mouseMonitors: [Any] = []
    private let settings = AppSettings.shared
    /// Açılma gecikmesi ayarı için bekleyen açılış.
    private var pendingExpand: DispatchWorkItem?
    /// Ayarlarda boyut değişirken panel önizleme için açık tutulur.
    private var sizePreviewEnd: DispatchWorkItem?
    private var lastPanelLayout = NotchWindowController.panelLayout
    /// Değişince önizleme açılan görünüş ayarları: boyut, sekmelerin yeri ve sırası.
    private static var panelLayout: String {
        "\(expandedSize) \(AppSettings.shared.tabBarPlacement) \(AppSettings.shared.tabOrder)"
    }

    /// Fare basıldığında sürükleme panosunun sayacı; değişirse içerik sürükleniyor demektir.
    private var dragChangeCountAtMouseDown = NSPasteboard(name: .drag).changeCount

    func show() {
        let panel = NotchPanel(contentRect: .zero)
        let root = NotchView(
            state: state, media: media, shelf: shelf, battery: battery, calendar: calendar, weather: weather,
            clipboard: clipboard, downloads: downloads, lyrics: lyrics, stats: stats,
            dictation: dictation, headphones: headphones,
            reminders: reminders, notes: notes, agents: agents, notificationHistory: notificationHistory,
            onDictationToggle: { [weak self] in self?.toggleDictation() }
        )
        panel.contentView = NSHostingView(rootView: root)
        panel.allowsKeyFocus = { [weak self] in self?.state.isExpanded ?? false }
        panel.holdsKeyFocus = { [weak self] in self?.state.isExpanded ?? false }
        self.panel = panel
        reposition()
        panel.orderFrontRegardless()
        startMouseTracking()
        media.onTrackChange = { [weak self] track in self?.lyrics.update(for: track) }
        media.start()
        startSystemHUDs()

        calendar.onUpcoming = { [weak self] event in self?.state.present(.event(event)) }
        calendar.start()
        weather.start()
        clipboard.start()
        startDictation()
        startKeyboardNavigation()
        startFormatWheel()
        startShortcuts()

        headphones.onConnect = { [weak self] device in
            guard self?.settings.headphoneHUD == true else { return }
            self?.state.present(.headphones(device))
        }
        headphones.start()
        notificationMirror.onNotice = { [weak self] notice in
            guard let self, self.settings.mirrorNotifications else { return false }
            self.notificationHistory.add(notice)
            guard !self.state.isExpanded, !self.dictation.isActive else { return false }
            self.state.present(.notification(notice))
            return self.settings.hideSystemBanners
        }
        notificationMirror.start()
        agents.onNotice = { [weak self] notice in
            guard let self, self.settings.agentAlerts, !self.state.isExpanded, !self.dictation.isActive else { return }
            self.state.present(.notification(notice))
        }
        observeAgentsTab()
        startMenuBarWatch()
        observePanelSize()
    }

    /// Ajanlar yalnızca sekme açıkken izlenir.
    private func observeAgentsTab() {
        agents.isEnabled = withObservationTracking {
            settings.showAgentsTab
        } onChange: { [weak self] in
            DispatchQueue.main.async { self?.observeAgentsTab() }
        }
    }

    // MARK: - Panel boyutu

    private func observePanelSize() {
        let layout = withObservationTracking {
            Self.panelLayout
        } onChange: { [weak self] in
            DispatchQueue.main.async { self?.observePanelSize() }
        }
        guard layout != lastPanelLayout else { return }
        lastPanelLayout = layout
        reposition()
        previewPanelSize()
    }

    /// Kaydırıcı oynarken panel açılır ki boyut görülsün; bırakılınca kısa süre sonra kapanır.
    private func previewPanelSize() {
        guard let panel, !state.isKeyboardActive, !dictation.isActive else { return }
        sizePreviewEnd?.cancel()
        setExpanded(true)
        // Panel Ayarlar penceresinin üstüne binebilir; tıklamalar yine kaydırıcıya gitsin.
        panel.ignoresMouseEvents = true
        let end = DispatchWorkItem { [weak self] in
            self?.sizePreviewEnd = nil
            self?.setExpanded(false)
        }
        sizePreviewEnd = end
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5, execute: end)
    }

    /// Sol kulağın sol kenarı (kıvrım ve küçük bir pay dahil); öndeki uygulamanın menüleri buraya taşarsa
    /// kapalı notch'un ışığı menülerin üstüne binmesin diye gizlenir.
    private func startMenuBarWatch() {
        menuBar.notchMinX = { [weak self] in
            guard let self, let panel = self.panel else { return nil }
            return panel.frame.midX - self.state.closedSize.width / 2
        }
        menuBar.limitX = { [weak self] in
            guard let self, let notchLeft = self.menuBar.notchMinX() else { return nil }
            return notchLeft - LiveActivity.earWidth(notchHeight: self.state.closedSize.height) - 10
        }
        menuBar.onChange = { [weak self] crowded in
            withAnimation(.spring(response: 0.36, dampingFraction: 0.95)) { self?.state.isMenuBarCrowded = crowded }
        }
        menuBar.start()
    }


    // MARK: - Dikte

    private func startDictation() {
        dictation.onFinish = { [weak self] text in self?.deliver(text) ?? false }
        dictation.onClose = { [weak self] in
            guard let self else { return }
            self.panel?.ignoresMouseEvents = !self.state.isExpanded
            self.updateHover()
        }
        hotKey.onPress = { [weak self] in self?.toggleDictation() }
        observeHotKeySetting()
    }

    /// Ayardaki kısayolu kaydeder ve ayar her değiştiğinde yeniden kaydeder.
    private func observeHotKeySetting() {
        let combo = withObservationTracking {
            settings.dictationHotKey.combo
        } onChange: { [weak self] in
            DispatchQueue.main.async { self?.observeHotKeySetting() }
        }
        hotKey.register(combo)
    }

    private func toggleDictation() {
        switch dictation.phase {
        case .idle, .done, .failed:
            pendingExpand?.cancel()
            pendingExpand = nil
            withAnimation(.spring(response: 0.42, dampingFraction: 0.76)) {
                state.isHovering = false
                state.isExpanded = false
                dictation.start()
            }
            panel?.ignoresMouseEvents = false
        case .listening:
            dictation.stop()
        case .preparing:
            dictation.cancel()
        case .finishing:
            break
        }
    }

    /// Metni panoya koyar, izin ve ayar varsa öndeki uygulamaya ⌘V gönderir.
    /// Panel odak almadığı için klavye odağı hâlâ dikteden önceki uygulamadadır.
    private func deliver(_ text: String) -> Bool {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        guard settings.dictationAutoPaste, AXIsProcessTrusted() else { return false }
        // Kısayolun değiştirici tuşları hâlâ basılı olabilir; bayraklar açıkça yalnızca ⌘.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) {
            let source = CGEventSource(stateID: .combinedSessionState)
            let vKey: CGKeyCode = 9
            for isDown in [true, false] {
                let event = CGEvent(keyboardEventSource: source, virtualKey: vKey, keyDown: isDown)
                event?.flags = .maskCommand
                event?.post(tap: .cghidEventTap)
            }
        }
        return true
    }

    // MARK: - Klavyeyle gezinme

    private func startKeyboardNavigation() {
        keyboard.onToggle = { [weak self] in self?.toggleKeyboardNavigation() }
        keyboard.onClose = { [weak self] in self?.setExpanded(false) }
        state.onClose = { [weak self] in self?.setExpanded(false) }
        keyboard.start()
    }

    /// Notch'u açıp paneli klavye odağına alır; klavye modundaysa kapatır.
    private func toggleKeyboardNavigation() {
        guard let panel, !dictation.isActive else { return }
        if state.isKeyboardActive && state.isExpanded {
            setExpanded(false)
            return
        }
        pendingExpand?.cancel()
        pendingExpand = nil
        state.isKeyboardActive = true
        setExpanded(true)
        panel.makeKeyAndOrderFront(nil)
    }

    // MARK: - Genel kısayollar

    private func startShortcuts() {
        for (index, shortcut) in AppShortcut.allCases.enumerated() {
            // 1 ve 2 dikte ile klavyeyle gezinmenin kimlikleri.
            let key = GlobalHotKey(id: UInt32(10 + index))
            key.onPress = { [weak self] in self?.perform(shortcut) }
            shortcutKeys[shortcut] = key
        }
        shortcutKeys[.formatWheel]?.onRelease = { [weak self] in self?.formatWheel.hotKeyReleased() }
        observeShortcutSettings()
    }

    /// Yalnızca açık kısayolları ve görünür sekmelerinkini kaydeder; böylece kapalı olan tuş başka uygulamalara kalır.
    private func observeShortcutSettings() {
        let active = withObservationTracking {
            _ = settings.customShortcuts
            return AppShortcut.allCases.filter { $0.isEnabled && ($0.tab.map(state.isTabEnabled) ?? true) }
        } onChange: { [weak self] in
            DispatchQueue.main.async { self?.observeShortcutSettings() }
        }
        // Önce hepsini bırak: iki kısayol tuşlarını değiştirdiyse yenisi eskisine takılıp kaydedilemesin.
        shortcutKeys.values.forEach { $0.register(nil) }
        for (shortcut, key) in shortcutKeys {
            key.register(active.contains(shortcut) ? shortcut.combo : nil)
        }
    }

    private func perform(_ shortcut: AppShortcut) {
        guard !dictation.isActive else { return }
        switch shortcut {
        case .formatWheel: formatWheel.hotKeyPressed()
        case .shortcuts: open(tab: nil, showingShortcuts: true)
        default: open(tab: shortcut.tab, showingShortcuts: false)
        }
    }

    /// Notch'u istenen içerikle klavye odağında açar; zaten o içerik açıksa aynı kısayol kapatır.
    private func open(tab: NotchState.Tab?, showingShortcuts: Bool) {
        guard let panel else { return }
        let isShowing = state.isExpanded && state.isKeyboardActive
            && state.showsShortcuts == showingShortcuts && (tab == nil || tab == state.tab)
        if isShowing {
            setExpanded(false)
            return
        }
        pendingExpand?.cancel()
        pendingExpand = nil
        if let tab { state.select(tab) }
        state.showsShortcuts = showingShortcuts
        state.showsClothesline = tab == .clipboard
        // Pano kısayolu hızlı yapıştırma içindir: ip doğrudan kartlarda başlar.
        state.focusedKeyStop = tab == .clipboard ? KeyStop.contentID(.clipboard) : nil
        state.isKeyboardActive = true
        setExpanded(true)
        panel.makeKeyAndOrderFront(nil)
    }

    // MARK: - Format çarkı

    private func startFormatWheel() {
        formatWheel.fallbackSources = { [weak self] in self?.clipboard.latestConvertibleURLs() ?? [] }
        formatWheel.onWillOpen = { [weak self] in
            self?.pendingExpand?.cancel()
            self?.pendingExpand = nil
            self?.setExpanded(false)
        }
        formatWheel.onNotice = { [weak self] title, body in
            self?.state.present(.notification(.init(appName: "Format Çarkı", title: title, body: body, bundleID: nil)))
        }
        state.onConvert = { [weak self] urls in self?.formatWheel.open(urls) }
        formatWheel.onDownloadActive = { [weak self] active in self?.state.isDownloading = active }
        state.onCancelDownload = { [weak self] in self?.formatWheel.cancelDownloads() }
        state.onDownloadURL = { [weak self] url, format in
            guard let self else { return }
            guard ExternalTool.ytDlp.path != nil else {
                self.formatWheel.onNotice?("yt-dlp kurulu değil", "brew install yt-dlp ffmpeg")
                return
            }
            self.formatWheel.download(url, as: format)
        }
        state.onDownloadTrack = { [weak self] track, format in
            Task { @MainActor in
                guard let self else { return }
                guard ExternalTool.ytDlp.path != nil else {
                    self.formatWheel.onNotice?("yt-dlp kurulu değil", "brew install yt-dlp ffmpeg")
                    return
                }
                guard let link = await BrowserLink.videoURL(for: track) else {
                    self.formatWheel.onNotice?("Video bağlantısı bulunamadı", "Sekme Safari, Chrome, Arc gibi bir tarayıcıda açık olmalı")
                    return
                }
                self.formatWheel.download(link, as: format)
            }
        }
    }

    // MARK: - Ses, parlaklık, pil

    private func startSystemHUDs() {
        battery.onPowerSourceChange = { [weak self] status in
            guard self?.settings.batteryHUD == true else { return }
            self?.state.present(.battery(status))
        }
        battery.onLowBattery = { [weak self] status in self?.state.present(.battery(status)) }
        battery.start()

        // HUD ses değişikliğinin kendisinden tetiklenir; böylece başka yerden yapılan değişiklikler de görünür.
        volume.onChange = { [weak self] s in
            guard self?.settings.volumeHUD == true else { return }
            self?.state.present(.volume(level: s.level, isMuted: s.isMuted, isHeadphones: s.isHeadphones))
        }
        volume.start()

        keyTap.onKey = { [weak self] key, fine in
            self?.handleKey(key, fine: fine) ?? false
        }
        keyTap.start()
    }

    /// Olay yutulduysa (sistem HUD'u bastırıldıysa) true döner.
    private func handleKey(_ key: MediaKeyTap.Key, fine: Bool) -> Bool {
        let step: Float = fine ? 1 / 64 : 1 / 16
        switch key {
        case .volumeUp, .volumeDown:
            guard settings.volumeHUD else { return false }
            let direction: Float = key == .volumeUp ? 1 : -1
            // Adım ızgarasına oturt ki 16 basışta tam 0/1'e ulaşılsın.
            let before = volume.state
            volume.setLevel(((before.level / step).rounded() + direction) * step)
            let after = volume.state
            if after == before {
                // Zaten sınırdaysa (0 veya 1) dinleyici tetiklenmez; HUD'u yine de göster.
                state.present(.volume(level: after.level, isMuted: after.isMuted, isHeadphones: after.isHeadphones))
            }
            return true
        case .mute:
            guard settings.volumeHUD else { return false }
            volume.setMuted(!volume.isMuted)
            return true
        case .brightnessUp, .brightnessDown:
            guard settings.brightnessHUD, brightness.isAvailable else { return false }
            let direction: Float = key == .brightnessUp ? 1 : -1
            let target = min(max(((brightness.level / step).rounded() + direction) * step, 0), 1)
            brightness.setLevel(target)
            state.present(.brightness(level: target))
            return true
        }
    }

    /// Paneli notch'lu (yoksa ana) ekranın üst ortasına yerleştirir.
    func reposition() {
        guard let panel, let screen = Self.targetScreen() else { return }
        state.closedSize = Self.notchSize(on: screen)
        let size = CGSize(
            width: Self.expandedSize.width + Self.panelMargin * 2,
            height: Self.expandedSize.height + Self.panelMargin
        )
        let frame = screen.frame
        panel.setFrame(
            NSRect(x: frame.midX - size.width / 2, y: frame.maxY - size.height, width: size.width, height: size.height),
            display: true
        )
    }

    private static func targetScreen() -> NSScreen? {
        NSScreen.screens.first { $0.safeAreaInsets.top > 0 } ?? NSScreen.main
    }

    /// Fiziksel notch boyutu; notch yoksa menü çubuğu yüksekliğinde sahte bir notch.
    private static func notchSize(on screen: NSScreen) -> CGSize {
        if screen.safeAreaInsets.top > 0,
           let left = screen.auxiliaryTopLeftArea,
           let right = screen.auxiliaryTopRightArea {
            return CGSize(width: screen.frame.width - left.width - right.width, height: screen.safeAreaInsets.top)
        }
        let menuBarHeight = screen.frame.maxY - screen.visibleFrame.maxY
        return CGSize(width: 200, height: max(menuBarHeight, 24))
    }

    // MARK: - Fare takibi

    private func startMouseTracking() {
        let events: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged, .leftMouseDown, .leftMouseUp]
        if let global = NSEvent.addGlobalMonitorForEvents(matching: events, handler: { [weak self] event in
            self?.handle(event)
        }) {
            mouseMonitors.append(global)
        }
        if let local = NSEvent.addLocalMonitorForEvents(matching: events, handler: { [weak self] event in
            self?.handle(event)
            return event
        }) {
            mouseMonitors.append(local)
        }
    }

    private func handle(_ event: NSEvent) {
        switch event.type {
        case .leftMouseDown:
            dragChangeCountAtMouseDown = NSPasteboard(name: .drag).changeCount
            // Yazarken notch dışına tıklanırsa yazmayı bırak; notch fare çıkınca kapanabilsin.
            if state.isEditingText, let panel, !Self.containsInclusive(Self.expandedRect(in: panel.frame), NSEvent.mouseLocation) {
                state.isEditingText = false
                NotchPanel.releaseKeyFocus()
            }
            // Klavyeyle açılmış notch dışına tıklanınca kapanır.
            if state.isKeyboardActive, let panel, !Self.containsInclusive(Self.expandedRect(in: panel.frame), NSEvent.mouseLocation) {
                setExpanded(false)
            }
        case .leftMouseUp:
            // Bırakma alanları, bırakma işlenmeden kaybolmasın diye biraz bekle.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
                guard let self, NSEvent.pressedMouseButtons & 1 == 0 else { return }
                self.state.isDraggingContent = false
                self.state.isDraggingFromShelf = false
                self.updateHover()
            }
            return
        case .leftMouseDragged:
            // Pano sayacı her okunuşta pano sunucusuna gider; sürükleme anlaşıldıktan sonra sorma.
            if !state.isDraggingContent, NSPasteboard(name: .drag).changeCount != dragChangeCountAtMouseDown {
                state.isDraggingContent = true
            }
        default:
            break
        }
        updateHover()
    }

    private func updateHover() {
        guard let panel else { return }
        // Raftan bir dosya dışarı sürüklenirken notch kapanırsa sürükleme kaynağı kaybolur.
        if state.isDraggingFromShelf { return }
        // Dikte paneli fareden bağımsız; kısayol veya düğmeyle kapanır.
        if dictation.isActive { return }
        // Boyut önizlemesi fareden bağımsız; imleç Ayarlar penceresindedir.
        if sizePreviewEnd != nil { return }
        // Çark açıkken imleç çentiğin üzerinden geçse de notch açılmasın.
        if formatWheel.isVisible { return }
        // Not yazılırken fare dışarı kaysa da açık kalır; dışarı tıklanınca kapanır.
        if state.isEditingText && state.isExpanded { return }
        // Klavyeyle açıldıysa fare dışarıdayken de açık kalır; Esc, kısayol veya dışarı tıklama kapatır.
        if state.isKeyboardActive && state.isExpanded { return }

        let mouse = NSEvent.mouseLocation
        let frame = panel.frame
        let activeSize: CGSize
        if state.isExpanded {
            activeSize = Self.expandedSize
        } else if state.isDraggingContent {
            activeSize = Self.dragActivationSize
        } else {
            // Kapalıyken notch'un biraz altına kadar tetikleme payı bırak; çalarken yanlardaki kapak ve dalga da dahil.
            let live = LiveActivity.isShown(state: state, media: media, isDictating: dictation.isActive)
            let ear = live ? LiveActivity.earWidth(notchHeight: state.closedSize.height) : 0
            activeSize = CGSize(width: state.closedSize.width + ear * 2, height: state.closedSize.height + 6)
        }
        let activeRect = NSRect(
            x: frame.midX - activeSize.width / 2,
            y: frame.maxY - activeSize.height,
            width: activeSize.width,
            height: activeSize.height
        )
        let inside = Self.containsInclusive(activeRect, mouse)
        let peeking = inside && !state.isExpanded
        if peeking != state.isHovering {
            withAnimation(.spring(response: 0.3, dampingFraction: 0.6)) { state.isHovering = peeking }
        }
        if !inside {
            pendingExpand?.cancel()
            pendingExpand = nil
        }
        guard inside != state.isExpanded else { return }

        // Sürüklerken gecikme yok; normal üzerine gelmede ayardaki kadar bekle.
        if inside && !state.isDraggingContent && settings.hoverDelay > 0 {
            guard pendingExpand == nil else { return }
            let work = DispatchWorkItem { [weak self] in
                self?.pendingExpand = nil
                self?.expandFromHover()
            }
            pendingExpand = work
            DispatchQueue.main.asyncAfter(deadline: .now() + settings.hoverDelay, execute: work)
            return
        }
        if inside { expandFromHover() } else { setExpanded(false) }
    }

    /// Fareyle açılan notch da klavye odağını alır: yön tuşlarına basınca klavyeyle gezinme başlar.
    /// Sürüklerken odak alınmaz; bırakma kaynağı uygulamada kalsın.
    private func expandFromHover() {
        setExpanded(true)
        guard let panel, state.isExpanded, !state.isDraggingContent else { return }
        panel.makeKeyAndOrderFront(nil)
    }

    /// `NSRect.contains` üst kenarı (maxY) dışarıda sayar; fare ekranın en üstüne dayanınca
    /// konumu tam maxY olduğundan notch kapanıyordu. Kenarları da içeride say.
    private static func containsInclusive(_ rect: NSRect, _ point: NSPoint) -> Bool {
        (rect.minX...rect.maxX).contains(point.x) && (rect.minY...rect.maxY).contains(point.y)
    }

    private static func expandedRect(in frame: NSRect) -> NSRect {
        NSRect(
            x: frame.midX - expandedSize.width / 2, y: frame.maxY - expandedSize.height,
            width: expandedSize.width, height: expandedSize.height
        )
    }

    private func setExpanded(_ expanded: Bool) {
        guard let panel, expanded != state.isExpanded else { return }
        if expanded {
            if state.isDraggingContent && settings.showShelfTab {
                state.tab = .shelf
            }
            if !state.isTabEnabled(state.tab) { state.tab = .home }
            if settings.hapticFeedback {
                NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now)
            }
        } else {
            state.isEditingText = false
            state.isKeyboardActive = false
            state.showsShortcuts = false
            state.showsClothesline = false
        }
        // Açılış hafif sekerek; kapanış hiç taşmadan (kritik sönümle) yumuşakça küçülür.
        let animation: Animation = expanded
            ? .spring(response: 0.42, dampingFraction: 0.76)
            : .spring(response: 0.42, dampingFraction: 1)
        withAnimation(animation) {
            state.isHovering = false
            state.isExpanded = expanded
        } completion: { [weak self] in
            // Odağı bırakmak paneli bir an gizler; bu, süren kapanma animasyonunu kesip notch'u
            // anında kapatıyordu. Bu yüzden küçülme bittikten sonra bırakılır. `holdsKeyFocus`
            // açıklığa baktığından arada yeniden açılmışsa odak korunur.
            guard !expanded, self?.state.isExpanded == false else { return }
            NotchPanel.releaseKeyFocus()
        }
        panel.ignoresMouseEvents = !expanded
    }

    func reloadWeather() {
        weather.reload()
    }
}

@Observable
final class NotchState {
    /// Sıra, sekme çubuğunun ve klavyeyle gezinmenin sırasıdır: en sık kullanılan başta.
    enum Tab: String, Hashable, CaseIterable {
        case home
        case clipboard
        case shelf
        case downloads
        case calendar
        case notes
        case calculator
        case wrapped
        case stats
        case agents
        case notifications

        /// Ayarlardaki sıra; sonradan eklenen sekmeler kayıtlı sıranın sonuna düşer.
        static var ordered: [Tab] {
            let saved = AppSettings.shared.tabOrder.compactMap(Tab.init(rawValue:))
            return saved + allCases.filter { !saved.contains($0) }
        }

        var title: String {
            switch self {
            case .home: "Ana sayfa"
            case .clipboard: "Pano geçmişi"
            case .shelf: "Dosya rafı"
            case .downloads: "Son indirilenler"
            case .calendar: "Takvim"
            case .notes: "Hatırlatıcılar ve notlar"
            case .calculator: "Hesap makinesi"
            case .wrapped: "Dinleme özeti (Wrapped)"
            case .stats: "Sistem istatistikleri"
            case .agents: "AI ajanları"
            case .notifications: "Bildirim geçmişi"
            }
        }

        var symbol: String {
            switch self {
            case .home: "house.fill"
            case .clipboard: "doc.on.clipboard.fill"
            case .shelf: "tray.fill"
            case .downloads: "arrow.down.circle.fill"
            case .calendar: "calendar"
            case .notes: "checklist"
            case .calculator: "plus.forwardslash.minus"
            case .wrapped: "sparkles"
            case .stats: "gauge.with.dots.needle.50percent"
            case .agents: "terminal.fill"
            case .notifications: "bell.fill"
            }
        }
    }

    var isExpanded = false {
        didSet { if !isExpanded { focusedKeyStop = nil } }
    }
    /// Notlar sekmesinde bir metin alanı odakta (notch fare çıksa da açık kalır).
    var isEditingText = false
    /// Notch kısayolla açıldı; panel klavye odağında, tuşlarla gezinilir.
    var isKeyboardActive = false
    /// Klavyeyle gezinmede içeriğe (pano listesi) iletilen son komut.
    var keyCommand: KeyCommand?
    /// Klavyeyle seçili durak; nil iken odak sekmelerdedir (sekme değişince veya notch kapanınca sıfırlanır).
    var focusedKeyStop: String?
    /// Sayfadaki görünen duraklar (bkz. `KeyStop`).
    @ObservationIgnored var keyStops: [KeyStop] = []
    /// Notch'u kapatır (ör. panodan Return ile yapıştırmadan önce).
    @ObservationIgnored var onClose: (() -> Void)?
    /// Kısayol tablosu gösteriliyor (sekme değiştirilince kapanır).
    var showsShortcuts = false
    /// Pano kısayolla açıldı: liste yerine çamaşır ipi.
    var showsClothesline = false
    /// Dosyaları format çarkında açar (sağ tık menüleri ve bırakma alanı).
    @ObservationIgnored var onConvert: (([URL]) -> Void)?
    /// Çalan tarayıcı videosunu MP3/MP4 olarak indirir.
    /// Bir MP3/MP4 indirmesi sürüyor; ana sayfadaki düğmeler "İptal"e döner.
    var isDownloading = false
    @ObservationIgnored var onCancelDownload: (() -> Void)?
    @ObservationIgnored var onDownloadURL: ((URL, FileFormat) -> Void)?
    @ObservationIgnored var onDownloadTrack: ((MediaController.Track, FileFormat) -> Void)?
    /// Fare kapalı notch'un üzerinde (açılma gecikmesi sırasında hafif büyüme).
    var isHovering = false
    var closedSize = CGSize(width: 200, height: 32)
    /// Öndeki uygulamanın menüleri notch'a dayanıyor; yan kulaklar menüleri örtmesin.
    var isMenuBarCrowded = false
    var tab: Tab = .home {
        didSet { if tab != oldValue { focusedKeyStop = nil } }
    }
    /// Ana sayfada şarkı sözleri paneli açık mı (kalıcı).
    var showLyrics = UserDefaults.standard.bool(forKey: "showLyrics") {
        didSet {
            UserDefaults.standard.set(showLyrics, forKey: "showLyrics")
            if showLyrics { showQueue = false }
        }
    }
    /// Sözler yerine Spotify çalma sırası gösteriliyor (kalıcı değil).
    /// İki kaynak çalarken tek oynatıcı (sözler, sıra, indirme) görünümüne dönmek için.
    var dualClassic = false
    var showQueue = false {
        didSet { if showQueue { showLyrics = false } }
    }
    /// Ana sayfada kapağın yanındaki sütun daraltıldı (sözler ya da sıra açık).
    var showsSideColumn: Bool { showLyrics || showQueue }
    /// Başka bir uygulamadan dosya/içerik sürükleniyor.
    var isDraggingContent = false
    /// Raftaki bir öğe dışarı sürükleniyor.
    var isDraggingFromShelf = false
    /// Kapalı notch'ta gösterilen kısa bildirim (ses, parlaklık, pil).
    private(set) var hud: HUD?

    @ObservationIgnored private var hudDismissal: DispatchWorkItem?

    func isTabEnabled(_ tab: Tab) -> Bool {
        let settings = AppSettings.shared
        switch tab {
        case .home: return true
        case .calendar: return settings.showCalendarTab
        case .clipboard: return settings.showClipboardTab
        case .stats: return settings.showStatsTab
        case .notes: return settings.showNotesTab
        case .calculator: return settings.showCalculatorTab
        case .wrapped: return settings.showWrappedTab
        case .shelf: return settings.showShelfTab
        case .downloads: return settings.showDownloadsTab
        case .agents: return settings.showAgentsTab
        case .notifications: return settings.showNotificationsTab
        }
    }

    func select(_ newTab: Tab) {
        if showsShortcuts { withAnimation(.spring(response: 0.32, dampingFraction: 0.9)) { showsShortcuts = false } }
        guard newTab != tab else { return }
        withAnimation(.spring(response: 0.32, dampingFraction: 0.9)) { tab = newTab }
    }

    func present(_ newHUD: HUD) {
        let animate = hud == nil
        if animate {
            withAnimation(.spring(response: 0.3, dampingFraction: 0.75)) { hud = newHUD }
        } else {
            hud = newHUD
        }
        hudDismissal?.cancel()
        let dismissal = DispatchWorkItem { [weak self] in
            withAnimation(.spring(response: 0.3, dampingFraction: 0.9)) { self?.hud = nil }
        }
        hudDismissal = dismissal
        DispatchQueue.main.asyncAfter(deadline: .now() + newHUD.duration, execute: dismissal)
    }
}
