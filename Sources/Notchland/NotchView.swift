import SwiftUI

struct NotchView: View {
    let state: NotchState
    let media: MediaController
    let shelf: ShelfStore
    let battery: BatteryMonitor
    let calendar: CalendarService
    let weather: WeatherService
    let clipboard: ClipboardStore
    let downloads: DownloadsStore
    let lyrics: LyricsService
    let stats: SystemStats
    let dictation: DictationService
    let headphones: HeadphoneMonitor
    let reminders: RemindersService
    let notes: NotesService
    let agents: AgentMonitor
    let notificationHistory: NotificationHistory
    let onDictationToggle: () -> Void

    @State private var isDropTargeted = false
    @State private var koci = Koci()

    /// Notch açık mı (üzerine gelinerek veya dikte için).
    private var isOpen: Bool { state.isExpanded || dictation.isActive }

    /// Ana sayfada ve bir şey çalarken arka plan kapağın rengine bürünür.
    /// Görünürlük (`isExpanded`) ayrı tutulur ki renk, şekil açıldıktan sonra belirsin.
    private var artworkTint: NSColor? {
        guard !dictation.isActive, state.tab == .home,
              AppSettings.shared.artworkBackground, media.track != nil else { return nil }
        return media.artworkColor
    }

    private var size: CGSize {
        if dictation.isActive { return NotchWindowController.dictationSize }
        if state.isExpanded { return NotchWindowController.expandedSize }
        var size = state.closedSize
        let hasEars = (state.hud?.earWidth ?? 0) > 0 || showsLiveActivity || showsDualPills
        // Yalın kapalı notch kıvrımlarıyla birlikte fiziksel notch'a sığar; macOS menüleri notch'un
        // kenarına kadar dizdiği için dışa taşan kıvrım son menünün üstüne binerdi.
        if !hasEars { size.width -= topRadius * 2 }
        if let hud = state.hud {
            size.width += hud.earWidth * 2
            size.height += hud.extraHeight
        }
        if showsLiveActivity { size.width += LiveActivity.earWidth(notchHeight: state.closedSize.height) * 2 }
        if showsDualPills { size.width += DualPills.earWidth(notchHeight: state.closedSize.height) * 2 }
        // Üzerine gelince açılmadan önce hafifçe "nefes alır".
        if state.isHovering {
            size.width += 14
            size.height += 3
        }
        return size
    }

    /// Ekrana yapışan üst köşelerin dışa (içbükey) kıvrılma yarıçapı: açıkken geniş, ekran çerçevesine eriyip karışır.
    private var topRadius: CGFloat { isOpen ? 20 : 6 }

    private var heightAnimation: Animation {
        isOpen ? .spring(response: 0.5, dampingFraction: 0.64) : .spring(response: 0.4, dampingFraction: 0.92)
    }

    private var widthAnimation: Animation {
        isOpen ? .spring(response: 0.52, dampingFraction: 0.78).delay(0.05) : .spring(response: 0.36, dampingFraction: 0.9)
    }
    private var bottomRadius: CGFloat {
        if isOpen { return 28 }
        if let hud = state.hud, hud.extraHeight > 0 { return 20 }
        return state.isHovering ? 12 : 10
    }

    private var showsLiveActivity: Bool {
        !showsDualPills && LiveActivity.isShown(state: state, media: media, isDictating: dictation.isActive)
    }

    /// Spotify ve tarayıcı videosu birlikte açıkken (biri çalıyorsa) kapalı çentikte iki hap.
    private var showsDualPills: Bool {
        guard AppSettings.shared.liveActivity, !state.isExpanded, !dictation.isActive, dualSources.isDual,
              dualSources.spotify?.isPlaying == true || dualSources.browser?.isPlaying == true else { return false }
        if let hud = state.hud, !hud.usesBubble { return false }
        return true
    }

    private let dualSources = DualSources.shared

    /// İçerik değiştiğinde (sekme, bırakma alanları) geçişi tetikleyen kimlik.
    private var contentID: String {
        if state.isDraggingContent && !state.isDraggingFromShelf { return "drop" }
        return state.showsShortcuts ? "shortcuts" : "\(state.tab)"
    }

    var body: some View {
        let size = size
        let shape = NotchShape(topRadius: topRadius, bottomRadius: bottomRadius)

        VStack(spacing: 0) {
            ZStack(alignment: .top) {
                if dictation.isActive {
                    DictationView(
                        dictation: dictation,
                        notchWidth: state.closedSize.width,
                        notchHeight: state.closedSize.height,
                        onToggle: onDictationToggle
                    )
                    .foregroundStyle(.white)
                    .environment(\.colorScheme, .dark)
                    .transition(.notchContent)
                } else if !state.isExpanded, let hud = state.hud, !hud.usesBubble {
                    HUDContent(hud: hud, notchWidth: state.closedSize.width, notchHeight: state.closedSize.height)
                        .frame(height: state.closedSize.height + hud.extraHeight)
                        .transition(.blurFade(scale: 0.9))
                } else if showsDualPills {
                    DualPills(sources: dualSources,
                              browserArtwork: media.track.flatMap { MediaController.browserIDs.contains($0.bundleID ?? "") ? $0.artwork : nil },
                              notchWidth: state.closedSize.width, notchHeight: state.closedSize.height)
                        .transition(.blurFade(scale: 0.9))
                } else if showsLiveActivity, let track = media.track {
                    LiveActivityView(
                        track: track, visualizer: media.visualizer, tint: media.artworkColor,
                        notchWidth: state.closedSize.width, notchHeight: state.closedSize.height
                    )
                    .transition(.blurFade(scale: 0.9))
                }

                if state.isExpanded && !dictation.isActive {
                    VStack(spacing: 10) {
                        TabBar(state: state, battery: battery, headphones: headphones, closedWidth: state.closedSize.width)
                            .frame(height: state.closedSize.height)
                        Group {
                            if state.isDraggingContent && !state.isDraggingFromShelf {
                                DropZonesView(state: state, shelf: shelf)
                            } else if state.showsShortcuts {
                                ShortcutsView(state: state)
                            } else {
                            switch state.tab {
                            case .home:
                                HomeContent(state: state, media: media, weather: weather, lyrics: lyrics, koci: koci, battery: battery, calendar: calendar)
                            case .calendar:
                                CalendarTabView(state: state, calendar: calendar, weather: weather)
                            case .clipboard:
                                ClipboardView(state: state, clipboard: clipboard)
                            case .stats:
                                StatsView(stats: stats)
                            case .notes:
                                NotesTabView(state: state, reminders: reminders, notes: notes)
                            case .calculator:
                                CalculatorView(state: state)
                            case .wrapped:
                                WrappedView(state: state, history: media.history)
                            case .downloads:
                                DownloadsView(state: state, downloads: downloads, shelf: shelf)
                            case .shelf:
                                ShelfView(state: state, shelf: shelf, isDropTargeted: isDropTargeted)
                            case .agents:
                                AgentsView(state: state, agents: agents)
                            case .notifications:
                                NotificationHistoryView(state: state, history: notificationHistory)
                            }
                            }
                        }
                        .id(contentID)
                        .transition(.blurFade(scale: 0.97))
                        .frame(maxHeight: .infinity)
                        .onPreferenceChange(KeyStopsKey.self) { state.keyStops = $0.stops }
                        if AppSettings.shared.tabBarPlacement == .bottom {
                            TabStrip(state: state).frame(height: 20)
                        }
                    }
                    .padding(.horizontal, 24)
                    .padding(.bottom, AppSettings.shared.tabBarPlacement == .bottom ? 10 : 16)
                    .foregroundStyle(.white)
                    .environment(\.colorScheme, .dark)
                    .transition(.notchContent)
                }
            }
            // Sıvı gibi aşağı çekilme: yükseklik hızlı ve esneyerek (hafif taşıp geri toplanır) uzar,
            // genişlik biraz gecikmeyle yumuşakça yetişir; ilk anda şekil dar ve uzun bir damla gibi sarkar.
            .frame(height: size.height)
            .animation(heightAnimation, value: size.height)
            // İçerik `size.width` içinde kalır; dıştaki `topRadius` şeritleri yalnızca içbükey kıvrım içindir.
            .frame(width: size.width)
            .frame(width: size.width + topRadius * 2)
            .animation(widthAnimation, value: size.width)
            .mask { shape }
            .task {
                // İki kaynak (Spotify + tarayıcı videosu) için yoklama; açık ana sayfada sık, kapalıyken seyrek.
                while !Task.isCancelled {
                    await dualSources.refresh()
                    try? await Task.sleep(for: .seconds(state.isExpanded ? 2 : 4))
                }
            }
            .background {
                shape
                    .fill(Color.black)
                    .overlay { ArtworkTint(color: artworkTint, isVisible: state.isExpanded, shape: shape) }
                    .shadow(color: .black.opacity(isOpen ? 0.5 : 0), radius: 16, y: 6)
            }
            // Koci kapalı notch'un alt kenarına tutunur; notch açılınca arkasına tırmanıp panele geçer.
            .background(alignment: .bottom) {
                if AppSettings.shared.showKoci && !isOpen {
                    // Alt kenarı notch'un alt kenarına oturur; kendi boyu kadar aşağı kaydırılınca yalnızca kolları içeride kalır.
                    KociHanging(koci: koci, media: media, battery: battery, isHovering: state.isHovering)
                        .offset(x: state.closedSize.width * 0.22, y: KociHanging.height - KociHanging.tuckedRows * KociHanging.pixel)
                        .transition(.move(edge: .top).combined(with: .opacity))
                }
            }
            // Menüler notch'a dayanıyorsa kapalı notch'un ışığı da onların üstüne taşmasın.
            .background {
                NotchGlow(shape: shape, media: media, isOpen: isOpen,
                          isVisible: !dictation.isActive && (isOpen || !state.isMenuBarCrowded))
            }
            // Ses/parlaklık/pil baloncuğu: yerel x = 0, gövdenin sağ kenarına (omzun içine) oturur.
            .overlay(alignment: .topTrailing) {
                HUDBubble(hud: state.hud, isExpanded: isOpen, notchHeight: state.closedSize.height)
                    .alignmentGuide(.trailing) { _ in topRadius }
            }
            .onDrop(of: ShelfStore.acceptedTypes, isTargeted: $isDropTargeted) { providers in
                guard state.isTabEnabled(.shelf) else { return false }
                state.tab = .shelf
                return shelf.handleDrop(providers)
            }
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .onChange(of: battery.status?.isPluggedIn) { old, new in
            if old == false && new == true { koci.react() }
        }
        .onChange(of: isDropTargeted) { _, targeted in
            if targeted && state.isTabEnabled(.shelf) { state.select(.shelf) }
        }
    }
}

/// Notch'un iki yanındaki "kulaklara" yerleşen sekme düğmeleri.
private struct TabBar: View {
    let state: NotchState
    let battery: BatteryMonitor
    let headphones: HeadphoneMonitor
    let closedWidth: CGFloat

    var body: some View {
        let placement = AppSettings.shared.tabBarPlacement
        HStack(spacing: 0) {
            Group {
                switch placement {
                case .left: TabStrip(state: state)
                case .right: status
                case .bottom: Color.clear
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            // Gerçek notch'un altında kalan bölge boş kalır.
            Color.clear.frame(width: closedWidth)
            Group {
                if placement == .right { TabStrip(state: state) } else { status }
            }
            .frame(maxWidth: .infinity, alignment: .trailing)
        }
    }

    private var status: some View {
        HStack(spacing: 12) {
                if state.isKeyboardActive {
                    Image(systemName: "keyboard")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.white.opacity(0.45))
                        .help("Klavyeyle gezinme: ← → sekmeler, ↓ sayfadaki düğmeler, Esc kapatır")
                        .transition(.opacity)
                }
                if let device = headphones.current, let level = device.budsLevel {
                    HStack(spacing: 4) {
                        Text("%\(level)")
                            .font(.system(size: 12, weight: .semibold).monospacedDigit())
                        Image(systemName: device.symbol)
                            .font(.system(size: 12))
                    }
                    .help(device.caseLevel.map { "\(device.name) · Kutu %\($0)" } ?? device.name)
                }
                BatteryBadge(battery: battery)
        }
    }
}

private struct TabStrip: View {
    let state: NotchState

    var body: some View {
        /// Dar panelde çok sekme kulağa sığmazsa simgeler küçülür; yoksa sondakiler notch'un altında kalırdı.
        ViewThatFits(in: .horizontal) {
            ForEach([13, 12, 11, 10, 9] as [CGFloat], id: \.self) { strip(iconSize: $0) }
        }
    }

    private func strip(iconSize: CGFloat) -> some View {
        let isBottom = AppSettings.shared.tabBarPlacement == .bottom
        return SpreadStack(minSpacing: 3, maxSpacing: isBottom ? 30 : 24, edgeGap: isBottom ? 0 : 10) {
            ForEach(state.enabledTabs, id: \.self) { tab in
                TabButton(symbol: tab.symbol, iconSize: iconSize, isSelected: state.tab == tab) { state.select(tab) }
            }
        }
    }
}

/// Düğmeleri eldeki genişliğe yayan yatay dizi: panel genişledikçe aralık da açılır.
/// En küçük aralıkta da sığmazsa taşar (kulakta notch'un altına kayar), eski davranış gibi.
private struct SpreadStack: Layout {
    let minSpacing: CGFloat
    let maxSpacing: CGFloat
    /// Kulakta son düğme notch'un kenarına yapışmasın diye bırakılan pay.
    let edgeGap: CGFloat

    private func spacing(_ width: CGFloat?, _ sizes: [CGSize]) -> CGFloat {
        guard sizes.count > 1, let width, width.isFinite else { return minSpacing }
        let free = width - edgeGap - sizes.reduce(0) { $0 + $1.width }
        return min(maxSpacing, max(minSpacing, free / CGFloat(sizes.count - 1)))
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let sizes = subviews.map { $0.sizeThatFits(.unspecified) }
        let gap = spacing(proposal.width, sizes)
        var width = sizes.reduce(0) { $0 + $1.width } + gap * CGFloat(max(0, sizes.count - 1))
        /// İdeal boyut sorulduğunda (ViewThatFits) kenar payı da sayılır ki sığma kararı doğru olsun.
        if proposal.width == nil { width += edgeGap }
        return CGSize(width: width, height: sizes.map(\.height).max() ?? 0)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let sizes = subviews.map { $0.sizeThatFits(.unspecified) }
        let gap = spacing(proposal.width, sizes)
        var x = bounds.minX
        for (subview, size) in zip(subviews, sizes) {
            subview.place(at: CGPoint(x: x, y: bounds.midY), anchor: .leading, proposal: ProposedViewSize(size))
            x += size.width + gap
        }
    }
}

private struct TabButton: View {
    let symbol: String
    var iconSize: CGFloat = 13
    let isSelected: Bool
    let action: () -> Void
    @State private var hoverSelect: Task<Void, Never>?

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: iconSize, weight: .semibold))
                .foregroundStyle(isSelected ? .white : .white.opacity(0.4))
                .padding(4)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .padding(-4)
        /// Üzerine gelince sekme açılır; fare sekmelerin üzerinden geçerken her birini açmasın diye kısa bekler.
        .onHover { hovering in
            hoverSelect?.cancel()
            guard hovering else { return }
            hoverSelect = Task { @MainActor in
                try? await Task.sleep(for: .milliseconds(120))
                if !Task.isCancelled { action() }
            }
        }
    }
}

// MARK: - Ana sayfa

private struct HomeContent: View {
    let state: NotchState
    let media: MediaController
    let weather: WeatherService
    let lyrics: LyricsService
    let koci: Koci
    let battery: BatteryMonitor
    let calendar: CalendarService
    private let dual = DualSources.shared

    var body: some View {
        HStack(spacing: 16) {
            if dual.isDual, !state.dualClassic, !state.showsSideColumn {
                DualPlayerView(sources: dual,
                               browserArtwork: media.track.flatMap { MediaController.browserIDs.contains($0.bundleID ?? "") ? $0.artwork : nil },
                               browserID: dual.browserID,
                               classicView: { withAnimation(.spring(response: 0.3, dampingFraction: 0.85)) { state.dualClassic = true } },
                               isDownloading: state.isDownloading,
                               download: { format in
                                   // İndirme, tarayıcı sekmesini başlığından bulur; ana oynatıcı başka kaynak olsa da çalışır.
                                   let title = dual.browser?.title ?? ""
                                   state.onDownloadTrack?(.init(title: title, artist: "", album: "", isPlaying: true, bundleID: dual.browserID,
                                                                duration: 0, elapsed: 0, timestamp: .now, playbackRate: 1, artwork: nil), format)
                               },
                               cancelDownload: { state.onCancelDownload?() })
            } else if let track = media.track, state.showsSideColumn {
                NowPlayingView(track: track, media: media, state: state, lyrics: lyrics)
                    .frame(width: 250)
                if state.showQueue {
                    SpotifyQueueView(track: track)
                } else {
                    LyricsView(track: track, lyrics: lyrics, media: media)
                }
            } else if let track = media.track {
                NowPlayingView(track: track, media: media, state: state, lyrics: lyrics)
            } else {
                if AppSettings.shared.showKoci {
                    // Koci kendi genişliğinde kalsın; kalan alan özet sütununa.
                    KociCorner(koci: koci, media: media, battery: battery)
                        .fixedSize(horizontal: true, vertical: false)
                }
                IdleGlance(state: state, media: media, calendar: calendar)
            }
            if dual.isDual, !state.dualClassic, !state.showsSideColumn {
                EmptyView()
            } else if media.track != nil, !state.showsSideColumn, dual.isDual {
                DualSourceStrip(sources: dual, browserID: dual.browserID, mainBundleID: media.track?.bundleID,
                                showPlayers: { withAnimation(.spring(response: 0.3, dampingFraction: 0.85)) { state.dualClassic = false } })
            } else if media.track == nil || !state.showsSideColumn {
                VStack(alignment: .trailing, spacing: 6) {
                    ClockView()
                    WeatherBadge(weather: weather)
                }
            }
        }
    }
}

private struct NowPlayingView: View {
    let track: MediaController.Track
    let media: MediaController
    let state: NotchState
    let lyrics: LyricsService

    private func toggleLyrics() {
        withAnimation(.spring(response: 0.3, dampingFraction: 0.85)) { state.showLyrics.toggle() }
    }

    private func toggleQueue() {
        withAnimation(.spring(response: 0.3, dampingFraction: 0.85)) { state.showQueue.toggle() }
    }

    /// Spotify bağlıysa ve çalan Spotify ise sıra düğmesi çıkar.
    private var showsQueueButton: Bool {
        SpotifyService.shared.isConnected && track.bundleID == SpotifyService.bundleID
    }

    /// Tarayıcıdan çalıyorsa ve yt-dlp kuruluysa MP3/MP4 düğmeleri çıkar; sözler açıkken sütun dar olduğundan gizlenir.
    private var showsDownloadButtons: Bool {
        !state.showsSideColumn && ExternalTool.ytDlp.path != nil
            && MediaController.browserIDs.contains(track.bundleID ?? "")
    }

    /// Sözler açıkken ve Türkçe değilken çeviri düğmesi görünür.
    private var showsTranslateButton: Bool {
        guard state.showLyrics, case .found = lyrics.state else { return false }
        switch lyrics.translator.state {
        case .notNeeded, .unsupported: return false
        default: return true
        }
    }

    var body: some View {
        HStack(spacing: 14) {
            // Sözler açıkken yan sütun dardır; kapak yalnızca tek başınayken panelle büyür.
            let artwork = state.showsSideColumn ? 72 : max(72, NotchWindowController.expandedSize.height - 118)
            ArtworkView(track: track)
                .frame(width: artwork, height: artwork)
                .background { ArtworkGlow(color: media.artworkColor, isPlaying: track.isPlaying) }

            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 8) {
                    Text(track.title).font(.headline).lineLimit(1)
                    Spacer(minLength: 0)
                    if AppSettings.shared.liveActivity {
                        VisualizerBars(
                            track: track,
                            source: media.visualizer,
                            color: Color(nsColor: media.artworkColor.map(LiveActivity.barColor) ?? .white)
                        )
                        .frame(width: 20, height: 14)
                    }
                }
                Text(track.artist).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
                if track.duration > 0 {
                    ProgressBar(track: track, media: media)
                }
                // Sözler açıkken sütun dardır; geniş aralıkla düğmeler taşıp sözlerin üstüne biner.
                HStack(spacing: state.showsSideColumn || (state.dualClassic && DualSources.shared.isDual) ? 12 : 22) {
                    MediaButton(symbol: "backward.fill") { media.previous() }
                        .keyStop(state, .home, "previous", order: 0) { media.previous() }
                    MediaButton(symbol: track.isPlaying ? "pause.fill" : "play.fill") { media.playPause() }
                        .keyStop(state, .home, "playPause", order: 1) { media.playPause() }
                    MediaButton(symbol: "forward.fill") { media.next() }
                        .keyStop(state, .home, "next", order: 2) { media.next() }
                    Button(action: toggleLyrics) {
                        Image(systemName: "quote.bubble.fill")
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundStyle(state.showLyrics ? Color.white : Color.white.opacity(0.4))
                    }
                    .buttonStyle(.plain)
                    .help("Şarkı sözleri")
                    .keyStop(state, .home, "lyrics", order: 3, action: toggleLyrics)
                    if showsQueueButton {
                        Button(action: toggleQueue) {
                            Image(systemName: "list.bullet")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(state.showQueue ? Color.white : Color.white.opacity(0.4))
                        }
                        .buttonStyle(.plain)
                        .help("Çalma sırası")
                        .keyStop(state, .home, "queue", order: 7, action: toggleQueue)
                    }
                    if showsTranslateButton {
                        Button {
                            AppSettings.shared.translateLyrics.toggle()
                        } label: {
                            Image(systemName: "translate")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(AppSettings.shared.translateLyrics ? Color.white : Color.white.opacity(0.4))
                        }
                        .buttonStyle(.plain)
                        .help("Türkçe çeviri")
                        .keyStop(state, .home, "translate", order: 4) { AppSettings.shared.translateLyrics.toggle() }
                        .transition(.opacity)
                    }
                    if track.duration > 3 {
                        Button { media.toggleLoop() } label: {
                            Image(systemName: "repeat")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(media.isLooping ? Color.white : Color.white.opacity(0.4))
                        }
                        .buttonStyle(.plain)
                        .help("Döngü: bitince başa sar")
                        .keyStop(state, .home, "loop", order: 8) { media.toggleLoop() }
                    }
                    // YouTube, TikTok, Instagram gibi tarayıcıda çalan videoyu tek tıkla indir.
                    if showsDownloadButtons && state.isDownloading {
                        Button { state.onCancelDownload?() } label: {
                            Label("İptal", systemImage: "xmark")
                                .font(.system(size: 10, weight: .bold))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 3)
                                .background(Color.red.opacity(0.55), in: Capsule())
                        }
                        .buttonStyle(.plain)
                        .help("İndirmeyi iptal et")
                        .keyStop(state, .home, "downloadCancel", order: 5) { state.onCancelDownload?() }
                    } else if showsDownloadButtons {
                        ForEach([FileFormat.mp3, .mp4], id: \.self) { format in
                            Button { state.onDownloadTrack?(track, format) } label: {
                                Text(format.title)
                                    .font(.system(size: 10, weight: .bold))
                                    .lineLimit(1)
                                    .fixedSize()
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 3)
                                    .background(Color.white.opacity(0.14), in: Capsule())
                            }
                            .buttonStyle(.plain)
                            .help("Bu videoyu \(format.title) olarak indir")
                            .keyStop(state, .home, "download\(format.title)", order: format == .mp3 ? 5 : 6) {
                                state.onDownloadTrack?(track, format)
                            }
                        }
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

/// Kapağın arkasında kapak renginde yumuşak bir ışık; çalarken biraz daha parlak.
private struct ArtworkGlow: View {
    let color: NSColor?
    let isPlaying: Bool

    var body: some View {
        RoundedRectangle(cornerRadius: 14)
            .fill(Color(nsColor: color.map(LiveActivity.barColor) ?? NSColor(srgbRed: 0.55, green: 0.5, blue: 1, alpha: 1)))
            .padding(-3)
            .blur(radius: 16)
            .opacity(isPlaying ? 0.55 : 0.28)
            .animation(.easeInOut(duration: 0.6), value: isPlaying)
            .animation(.easeInOut(duration: 0.6), value: color)
            .allowsHitTesting(false)
    }
}

private struct ArtworkView: View {
    let track: MediaController.Track

    var body: some View {
        ZStack(alignment: .bottomTrailing) {
            Group {
                if let artwork = track.artwork {
                    // Kare olmayan kapak (YouTube) kutuyu genişletip yazının üstüne binmesin.
                    Color.clear.overlay { Image(nsImage: artwork).resizable().scaledToFill() }.clipped()
                } else {
                    Image(systemName: "music.note")
                        .font(.title)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(Color.white.opacity(0.1))
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: 12))

            // Hangi uygulamadan çaldığını gösteren küçük ikon (Chrome, Safari, Spotify…).
            if let icon = SourceAppIcon.icon(for: track.bundleID) {
                Image(nsImage: icon)
                    .resizable()
                    .frame(width: 24, height: 24)
                    .offset(x: 6, y: 6)
            }
        }
    }
}

enum SourceAppIcon {
    private static var cache: [String: NSImage] = [:]

    static func icon(for bundleID: String?) -> NSImage? {
        guard let bundleID else { return nil }
        if let cached = cache[bundleID] { return cached }
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return nil }
        let icon = NSWorkspace.shared.icon(forFile: url.path)
        cache[bundleID] = icon
        return icon
    }
}

private struct ProgressBar: View {
    let track: MediaController.Track
    let media: MediaController
    /// Sürüklerken gösterilen konum (0…1); bırakınca o saniyeye sarılır.
    @State private var dragFraction: Double?

    var body: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { context in
            let playing = min(1, track.elapsed(at: context.date) / max(track.duration, 1))
            let fraction = dragFraction ?? playing
            HStack(spacing: 8) {
                Text(Self.format(fraction * track.duration))
                GeometryReader { proxy in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.2))
                        Capsule().fill(Color.white)
                            .frame(width: proxy.size.width * fraction)
                    }
                    .frame(height: dragFraction == nil ? 4 : 6)
                    .frame(maxHeight: .infinity)
                    // İnce çubuğa tıklamak zor; dokunma alanı çubuktan yüksek tutulur.
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { dragFraction = min(1, max(0, $0.location.x / max(proxy.size.width, 1))) }
                            .onEnded { value in
                                let target = min(1, max(0, value.location.x / max(proxy.size.width, 1)))
                                media.seek(to: target * track.duration)
                                dragFraction = nil
                            }
                    )
                    .animation(.easeOut(duration: 0.12), value: dragFraction == nil)
                }
                .frame(height: 14)
                Text(Self.format(track.duration))
            }
            .font(.caption2.monospacedDigit())
            .foregroundStyle(.secondary)
        }
    }

    private static func format(_ seconds: TimeInterval) -> String {
        let total = Int(seconds.rounded(.down))
        return String(format: "%d:%02d", total / 60, total % 60)
    }
}

private struct MediaButton: View {
    let symbol: String
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 16, weight: .semibold))
        }
        .buttonStyle(.plain)
    }
}

private struct ClockView: View {
    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            VStack(alignment: .trailing, spacing: 2) {
                Text(context.date, format: .dateTime.hour().minute())
                    .font(.system(size: 30, weight: .semibold, design: .rounded))
                    .monospacedDigit()
                Text(context.date, format: .dateTime.weekday(.wide).day().month(.wide))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
    }
}

/// Üst köşeleri ekrana doğru dışa kıvrılan, alt köşeleri yuvarlatılmış notch şekli.
/// Gövde, `topRadius` kadar içeriden başlar; kıvrımlar bu payın içine çizilir.
struct NotchShape: Shape {
    var topRadius: CGFloat
    var bottomRadius: CGFloat

    var animatableData: AnimatablePair<CGFloat, CGFloat> {
        get { AnimatablePair(topRadius, bottomRadius) }
        set {
            topRadius = newValue.first
            bottomRadius = newValue.second
        }
    }

    func path(in rect: CGRect) -> Path {
        let t = min(topRadius, rect.width / 4, rect.height / 2)
        let left = rect.minX + t
        let right = rect.maxX - t
        let b = min(bottomRadius, (rect.height - t), (right - left) / 2)

        // Üst köşeler gerçek çeyrek daire (içbükey fileto): yay ekran kenarına teğet başlar,
        // böylece panel çerçeveden ayrı bir kart gibi değil, ondan sarkıyormuş gibi durur.
        let k: CGFloat = 0.5523
        var path = Path()
        path.move(to: CGPoint(x: rect.minX, y: rect.minY))
        path.addCurve(
            to: CGPoint(x: left, y: rect.minY + t),
            control1: CGPoint(x: rect.minX + t * k, y: rect.minY),
            control2: CGPoint(x: left, y: rect.minY + t - t * k)
        )
        path.addLine(to: CGPoint(x: left, y: rect.maxY - b))
        path.addQuadCurve(to: CGPoint(x: left + b, y: rect.maxY), control: CGPoint(x: left, y: rect.maxY))
        path.addLine(to: CGPoint(x: right - b, y: rect.maxY))
        path.addQuadCurve(to: CGPoint(x: right, y: rect.maxY - b), control: CGPoint(x: right, y: rect.maxY))
        path.addLine(to: CGPoint(x: right, y: rect.minY + t))
        path.addCurve(
            to: CGPoint(x: rect.maxX, y: rect.minY),
            control1: CGPoint(x: right, y: rect.minY + t - t * k),
            control2: CGPoint(x: rect.maxX - t * k, y: rect.minY)
        )
        path.closeSubpath()
        return path
    }
}

// MARK: - Geçişler

/// Bulanıklık, saydamlık ve ölçeği birlikte süren geçiş durumu.
private struct BlurFade: ViewModifier {
    let blur: CGFloat
    let opacity: Double
    let scale: CGFloat

    func body(content: Content) -> some View {
        content
            .scaleEffect(scale, anchor: .top)
            .blur(radius: blur)
            .opacity(opacity)
    }
}

extension AnyTransition {
    static func blurFade(scale: CGFloat) -> AnyTransition {
        .modifier(
            active: BlurFade(blur: 8, opacity: 0, scale: scale),
            identity: BlurFade(blur: 0, opacity: 1, scale: 1)
        )
    }

    /// Açılışta şekil önce genişler, içerik biraz gecikmeyle bulanıklıktan netleşir;
    /// kapanışta içerik şekille birlikte notch'a doğru küçülerek söner.
    static var notchContent: AnyTransition {
        .asymmetric(
            insertion: .modifier(
                active: BlurFade(blur: 12, opacity: 0, scale: 0.92),
                identity: BlurFade(blur: 0, opacity: 1, scale: 1)
            )
            .animation(.spring(response: 0.42, dampingFraction: 0.86).delay(0.07)),
            // Kapanışta içerik hemen sönmeye başlar ki küçülen şeklin kenarında kesilmiş görünmesin.
            removal: .modifier(
                active: BlurFade(blur: 10, opacity: 0, scale: 0.88),
                identity: BlurFade(blur: 0, opacity: 1, scale: 1)
            )
            .animation(.easeOut(duration: 0.2))
        )
    }
}
