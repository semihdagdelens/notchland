import AppKit
import SwiftUI

final class SettingsWindowController {
    private var window: NSWindow?
    private let onWeatherChange: () -> Void

    init(onWeatherChange: @escaping () -> Void) {
        self.onWeatherChange = onWeatherChange
    }

    func show() {
        if window == nil {
            let hosting = NSHostingController(rootView: SettingsView(onWeatherChange: onWeatherChange))
            let window = NSWindow(contentViewController: hosting)
            window.title = "Notchland Ayarları"
            window.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
            // Başlık çubuğu saydam: sol üstteki düğmeler kenar çubuğunun üstünde durur.
            window.titlebarAppearsTransparent = true
            window.titleVisibility = .hidden
            window.isMovableByWindowBackground = true
            window.isReleasedWhenClosed = false
            window.setContentSize(NSSize(width: 860, height: 600))
            window.minSize = NSSize(width: 760, height: 480)
            window.center()
            self.window = window
        }
        // Arka plan (LSUIElement) uygulaması olduğumuz için pencereyi öne getir.
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}

/// Kenar çubuğundaki sayfalar; `keywords` aramada başlıkla birlikte taranır.
private enum SettingsPage: String, CaseIterable, Identifiable {
    case general, shortcuts, hud, music, spotify, calendar, dictation, wheel

    var id: String { rawValue }

    var title: String {
        switch self {
        case .general: "Genel"
        case .shortcuts: "Kısayollar"
        case .hud: "Göstergeler"
        case .music: "Pano ve Müzik"
        case .spotify: "Spotify"
        case .calendar: "Takvim ve Hava"
        case .dictation: "Dikte"
        case .wheel: "Format çarkı"
        }
    }

    var symbol: String {
        switch self {
        case .general: "gearshape.fill"
        case .shortcuts: "keyboard.fill"
        case .hud: "speaker.wave.2.fill"
        case .music: "music.note"
        case .spotify: "dot.radiowaves.left.and.right"
        case .calendar: "calendar"
        case .dictation: "mic.fill"
        case .wheel: "circle.dotted.circle"
        }
    }

    var tint: Color {
        switch self {
        case .general: .gray
        case .shortcuts: .indigo
        case .hud: .orange
        case .music: .pink
        case .spotify: .green
        case .calendar: .red
        case .dictation: .teal
        case .wheel: .purple
        }
    }

    var keywords: String {
        switch self {
        case .general: "oturum başlat açılma gecikmesi panel boyut sekme sıra titreşim koci klavye gezinme"
        case .shortcuts: "kısayol tuş hotkey"
        case .hud: "ses parlaklık pil şarj kulaklık bildirim ajan claude gösterge"
        case .music: "pano geçmiş ekran görüntüsü müzik kapak ritim ışık wrapped şarkı sözleri çeviri"
        case .spotify: "spotify sıra çalma listesi hesap bağla premium client id"
        case .calendar: "takvim etkinlik hatırlatma hava durumu sıcaklık şehir"
        case .dictation: "dikte sesle yazma yapıştır konuş"
        case .wheel: "format çark dönüştür görsel kalite pdf ffmpeg yt-dlp"
        }
    }

    func matches(_ query: String) -> Bool {
        let query = query.trimmingCharacters(in: .whitespaces)
        guard !query.isEmpty else { return true }
        return "\(title) \(keywords)".localizedCaseInsensitiveContains(query)
    }

    static let groups: [(title: String, pages: [SettingsPage])] = [
        ("Genel", [.general, .shortcuts]),
        ("Notch", [.hud, .music, .spotify, .calendar]),
        ("Araçlar", [.dictation, .wheel]),
    ]
}

struct SettingsView: View {
    let onWeatherChange: () -> Void
    @State private var page: SettingsPage = .general
    @State private var query = ""

    var body: some View {
        HStack(spacing: 0) {
            sidebar
                .frame(width: 250)
                .background(.ultraThinMaterial)
            Divider()
            detail
        }
        .frame(minWidth: 760, minHeight: 480)
        .ignoresSafeArea(.container, edges: .top)
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Ayarlarda ara", text: $query)
                    .textFieldStyle(.plain)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill") }
                        .buttonStyle(.plain)
                        .foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 8)
            .background(.quaternary.opacity(0.6), in: RoundedRectangle(cornerRadius: 10))
            .padding(.top, 38)

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    let visible = SettingsPage.groups.map { ($0.title, $0.pages.filter { $0.matches(query) }) }
                        .filter { !$0.1.isEmpty }
                    ForEach(visible, id: \.0) { group in
                        VStack(alignment: .leading, spacing: 2) {
                            Text(group.0)
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.secondary)
                                .padding(.leading, 8)
                                .padding(.bottom, 2)
                            ForEach(group.1) { row($0) }
                        }
                    }
                    if visible.isEmpty {
                        Text("Sonuç yok")
                            .foregroundStyle(.secondary)
                            .frame(maxWidth: .infinity)
                            .padding(.top, 20)
                    }
                }
            }
            .scrollIndicators(.hidden)
        }
        .padding(.horizontal, 12)
        .padding(.bottom, 12)
    }

    private func row(_ item: SettingsPage) -> some View {
        let selected = item == page
        return Button { page = item } label: {
            HStack(spacing: 10) {
                Image(systemName: item.symbol)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 26, height: 26)
                    .background(item.tint.gradient, in: RoundedRectangle(cornerRadius: 7))
                Text(item.title)
                    .font(.system(size: 13, weight: .medium))
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .foregroundStyle(selected ? Color.white : Color.primary)
            .background(selected ? Color.accentColor : .clear, in: RoundedRectangle(cornerRadius: 9))
            .contentShape(RoundedRectangle(cornerRadius: 9))
        }
        .buttonStyle(.plain)
    }

    private var detail: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(page.title)
                .font(.system(size: 28, weight: .bold))
                .padding(.horizontal, 28)
                .padding(.top, 34)
                .padding(.bottom, 6)
            Group {
                switch page {
                case .general: GeneralSettings()
                case .shortcuts: ShortcutSettings()
                case .hud: HUDSettings()
                case .music: ClipboardMusicSettings()
                case .spotify: SpotifySettings()
                case .calendar: CalendarWeatherSettings(onWeatherChange: onWeatherChange)
                case .dictation: DictationSettings()
                case .wheel: FormatWheelSettings()
                }
            }
            // Kartlar sayfa zemininde yüzsün; sayfa içi `Form` kendi arka planını çizmesin.
            .scrollContentBackground(.hidden)
            .padding(.horizontal, 12)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(Color(nsColor: .windowBackgroundColor))
    }
}

struct GeneralSettings: View {
    @Bindable fileprivate var settings = AppSettings.shared

    var body: some View {
        Form {
            Section {
                Toggle("Oturum açılınca başlat", isOn: $settings.launchAtLogin)
                if let error = settings.launchAtLoginError {
                    Text(error).font(.caption).foregroundStyle(.red)
                }
            } footer: {
                Text("En sağlıklısı uygulamanın /Applications klasöründe olmasıdır (scripts/install.sh).")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section("Notch") {
                LabeledContent("Açılma gecikmesi") {
                    HStack {
                        Slider(value: $settings.hoverDelay, in: 0...0.6, step: 0.05)
                            .frame(width: 180)
                        Text(settings.hoverDelay == 0 ? "Hemen" : String(format: "%.2f sn", settings.hoverDelay))
                            .monospacedDigit()
                            .frame(width: 60, alignment: .trailing)
                    }
                }
                PanelSizeSlider(title: "Panel genişliği", value: $settings.panelWidth, range: AppSettings.panelWidthRange)
                PanelSizeSlider(title: "Panel yüksekliği", value: $settings.panelHeight, range: AppSettings.panelHeightRange)
                if settings.panelWidth != AppSettings.panelWidthRange.lowerBound || settings.panelHeight != AppSettings.panelHeightRange.lowerBound {
                    Button("Varsayılan boyuta dön") {
                        settings.panelWidth = AppSettings.panelWidthRange.lowerBound
                        settings.panelHeight = AppSettings.panelHeightRange.lowerBound
                    }
                }
                Picker("Sekmelerin yeri", selection: $settings.tabBarPlacement) {
                    ForEach(AppSettings.TabBarPlacement.allCases) { Text($0.title).tag($0) }
                }
                Toggle("Açılırken titreşim (trackpad)", isOn: $settings.hapticFeedback)
                Toggle("Koci (notch'ta yaşayan piksel kedi)", isOn: $settings.showKoci)
            }

            Section {
                Picker("Kısayol", selection: $settings.navigationHotKey) {
                    ForEach(AppSettings.NavigationHotKey.allCases) { Text($0.title).tag($0) }
                }
            } header: {
                Text("Klavyeyle gezinme")
            } footer: {
                Text("Kısayol notch'u açar. ← → veya Tab ile sekme değiştir, ⌘1… ile sekmeye atla, Esc ile kapat. Ana sayfada Space oynat/duraklat, ⌘← ⌘→ önceki/sonraki parça, L şarkı sözleri, T Türkçe çeviri. Her sayfada ↓ önce düğmelere, bir daha ↓ öğelere iner; ↑ geri çıkar, ← → düğmeler arasında gezer, satırın ucunda sekme değiştirir, Return seçileni çalıştırır. Pano, indirilenler ve raf öğelerinde ⌘C kopyalar; pano ve rafta ⌫ siler.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section {
                ForEach(Array(NotchState.Tab.ordered.enumerated()), id: \.element) { index, tab in
                    TabRow(tab: tab, canMoveUp: index > 0, canMoveDown: index < NotchState.Tab.allCases.count - 1) { offset in
                        move(tab, by: offset)
                    }
                }
                if !settings.tabOrder.isEmpty {
                    Button("Varsayılan sıraya dön") { settings.tabOrder = [] }
                }
            } header: {
                Text("Sekmeler")
            } footer: {
                Text("Oklar sırayı değiştirir; klavyede ⌘1… da bu sırayı izler.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

extension GeneralSettings {
    /// Kayıtlı sıra hep tüm sekmeleri içerir; böylece gizli sekmenin yeri de korunur.
    private func move(_ tab: NotchState.Tab, by offset: Int) {
        var order = NotchState.Tab.ordered
        guard let index = order.firstIndex(of: tab), order.indices.contains(index + offset) else { return }
        order.swapAt(index, index + offset)
        settings.tabOrder = order.map(\.rawValue)
    }
}

private struct TabRow: View {
    let tab: NotchState.Tab
    let canMoveUp: Bool
    let canMoveDown: Bool
    let onMove: (Int) -> Void
    @Bindable private var settings = AppSettings.shared

    /// Ana sayfa kapatılamaz: başka sekme kalmazsa notch boş açılırdı.
    private var isOn: Binding<Bool>? {
        switch tab {
        case .home: nil
        case .clipboard: $settings.showClipboardTab
        case .shelf: $settings.showShelfTab
        case .downloads: $settings.showDownloadsTab
        case .calendar: $settings.showCalendarTab
        case .notes: $settings.showNotesTab
        case .calculator: $settings.showCalculatorTab
        case .wrapped: $settings.showWrappedTab
        case .stats: $settings.showStatsTab
        case .agents: $settings.showAgentsTab
        case .notifications: $settings.showNotificationsTab
        }
    }

    var body: some View {
        HStack(spacing: 8) {
            arrow("chevron.up", enabled: canMoveUp, help: "Yukarı taşı") { onMove(-1) }
            arrow("chevron.down", enabled: canMoveDown, help: "Aşağı taşı") { onMove(1) }
            Image(systemName: tab.symbol)
                .foregroundStyle(.secondary)
                .frame(width: 18)
            if let isOn {
                Toggle(tab.title, isOn: isOn)
            } else {
                Text(tab.title)
            }
        }
    }

    private func arrow(_ symbol: String, enabled: Bool, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 10, weight: .semibold))
                .frame(width: 18, height: 18)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(!enabled)
        .foregroundStyle(enabled ? Color.primary : Color.secondary.opacity(0.35))
        .help(help)
    }
}

private struct PanelSizeSlider: View {
    let title: String
    @Binding var value: Double
    let range: ClosedRange<Double>

    var body: some View {
        LabeledContent(title) {
            HStack {
                Slider(value: $value, in: range, step: 10)
                    .frame(width: 180)
                Text("\(Int(value)) pt")
                    .monospacedDigit()
                    .frame(width: 60, alignment: .trailing)
            }
        }
    }
}

private struct HUDSettings: View {
    @Bindable private var settings = AppSettings.shared

    var body: some View {
        Form {
            Section {
                Toggle("Ses göstergesi", isOn: $settings.volumeHUD)
                Toggle("Parlaklık göstergesi", isOn: $settings.brightnessHUD)
            } footer: {
                Text("Kapatılan gösterge için tuşlar macOS'e bırakılır ve sistemin kendi göstergesi çıkar.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section("Pil") {
                Toggle("Şarj takılınca / çıkarılınca göster", isOn: $settings.batteryHUD)
                Picker("Düşük pil uyarısı", selection: $settings.lowBatteryThreshold) {
                    Text("Kapalı").tag(0)
                    ForEach([10, 15, 20, 30], id: \.self) { Text("%\($0)").tag($0) }
                }
                Toggle("Kulaklık bağlanınca pil durumunu göster", isOn: $settings.headphoneHUD)
            }

            Section {
                Toggle("Bildirimleri notch'ta da göster", isOn: $settings.mirrorNotifications)
                Toggle("Sistemin bildirim balonunu gizle", isOn: $settings.hideSystemBanners)
                    .disabled(!settings.mirrorNotifications)
            } header: {
                Text("Bildirimler")
            } footer: {
                Text("Ekrana gelen bildirim balonu Erişilebilirlik izniyle okunur ve notch'tan kısa süre gösterilir. Balon gizlenirse sağ üstteki sistem balonu hemen kapatılır; bildirim Bildirim Merkezi'nden de kalkar; geçmişi Bildirimler sekmesinde kalır. Yanıt/eylem düğmeli uyarılara dokunulmaz.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section {
                Toggle("Ajan bitirince veya seni bekleyince göster", isOn: $settings.agentAlerts)
                    .disabled(!settings.showAgentsTab)
                LimitBridgeRow()
            } header: {
                Text("AI ajanları")
            } footer: {
                Text("Genel ayarlarda “AI ajanları” sekmesi açıkken çalışır. Yalnızca 20 saniyeden uzun süren işlerin bitişi gösterilir. Claude Code konuşmaları okunmaz, yalnızca oturum durumu okunur. Limit köprüsü Claude Code'un ~/.claude/settings.json dosyasına statusline komutu ekler (yedeği alınır) ve yalnızca limit yüzdelerini kaydeder.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

/// Claude limit çubukları için Claude Code statusline köprüsünü kurar/kaldırır.
private struct LimitBridgeRow: View {
    @State private var state = ClaudeLimitBridge.state
    @State private var error: String?

    var body: some View {
        LabeledContent("Claude limiti (5 saat / hafta)") {
            switch state {
            case .installed:
                Button("Kaldır") { ClaudeLimitBridge.uninstall(); state = ClaudeLimitBridge.state }
            case .notInstalled:
                Button("Kur") { error = ClaudeLimitBridge.install(); state = ClaudeLimitBridge.state }
            case .otherStatusLine:
                Text("Başka statusline tanımlı").foregroundStyle(.secondary)
            }
        }
        if let error { Text(error).font(.caption).foregroundStyle(.red) }
        if state == .installed {
            Text("Çubuklar, bir Claude Code oturumu yanıt aldıkça tazelenir (yeni oturum başlatmak gerekebilir).")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}

private struct CalendarWeatherSettings: View {
    let onWeatherChange: () -> Void
    @Bindable private var settings = AppSettings.shared
    @State private var city = AppSettings.shared.weatherCity

    var body: some View {
        Form {
            Section("Takvim") {
                Picker("Etkinlik hatırlatması", selection: $settings.calendarReminderMinutes) {
                    Text("Kapalı").tag(0)
                    ForEach([1, 5, 10, 15, 30], id: \.self) { Text("\($0) dk önce").tag($0) }
                }
            }

            Section {
                Picker("Sıcaklık birimi", selection: $settings.temperatureUnit) {
                    ForEach(AppSettings.TemperatureUnit.allCases) { Text($0.title).tag($0) }
                }
                .onChange(of: settings.temperatureUnit) { onWeatherChange() }
                HStack {
                    TextField("Şehir", text: $city, prompt: Text("Otomatik (konum)"))
                        .onSubmit(applyCity)
                    Button("Uygula", action: applyCity)
                        .disabled(city == settings.weatherCity)
                }
            } header: {
                Text("Hava durumu")
            } footer: {
                Text("Şehir boş bırakılırsa konum, konum izni yoksa saat dilimi kullanılır.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private func applyCity() {
        settings.weatherCity = city.trimmingCharacters(in: .whitespaces)
        onWeatherChange()
    }
}

private struct DictationSettings: View {
    @Bindable private var settings = AppSettings.shared

    var body: some View {
        Form {
            Section {
                Picker("Kısayol", selection: $settings.dictationHotKey) {
                    ForEach(AppSettings.DictationHotKey.allCases) { Text($0.title).tag($0) }
                }
                Toggle("Bitince öndeki uygulamaya yapıştır", isOn: $settings.dictationAutoPaste)
            } header: {
                Text("Sesle yazma")
            } footer: {
                Text("Kısayola bas, konuş, tekrar bas. Türkçe döküm canlı görünür; bitince metin panoya kopyalanır. Yapıştırma için Erişilebilirlik izni gerekir.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

private struct ClipboardMusicSettings: View {
    @Bindable private var settings = AppSettings.shared

    var body: some View {
        Form {
            Section("Pano geçmişi") {
                Toggle("Kopyalananları kaydet", isOn: $settings.clipboardEnabled)
                Picker("En fazla", selection: $settings.clipboardMaxItems) {
                    ForEach([20, 40, 60, 100, 200], id: \.self) { Text("\($0) öğe").tag($0) }
                }
                .disabled(!settings.clipboardEnabled)
                Toggle("Ekran görüntülerini de ekle", isOn: $settings.clipboardScreenshots)
                    .disabled(!settings.clipboardEnabled)
                Toggle("Ekran görüntüsünü panoya kopyala", isOn: $settings.screenshotToPasteboard)
                    .disabled(!settings.clipboardEnabled || !settings.clipboardScreenshots)
            }

            Section {
                Toggle("Çalarken notch'ta kapak ve ses dalgası", isOn: $settings.liveActivity)
                Toggle("Yeni şarkıların ritmini sistem sesinden öğren", isOn: $settings.listenSystemAudio)
                    .disabled(!settings.liveActivity)
                Toggle("Notch'un çevresinde ritimle atan ışık şovu", isOn: $settings.lightShow)
                RhythmFolderRow()
                Toggle("Ne dinlediğimi kaydet (Wrapped)", isOn: $settings.listeningHistory)
                ListeningHistoryRow()
            } header: {
                Text("Müzik")
            } footer: {
                Text("Bir şarkı ilk çaldığında sesi dinlenir ve ritmi klasöre kaydedilir; sonraki çalışlarda dinleme ve internet kullanılmaz. Kapalıysa dalga yapay olarak oynar. Dinleme geçmişi (şarkı adı, sanatçı, süre) yalnızca bu Mac'te tutulur.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section {
                Toggle("Arka planı kapak rengine göre boya", isOn: $settings.artworkBackground)
                Toggle("Yabancı sözlerin Türkçe çevirisini göster", isOn: $settings.translateLyrics)
                LabeledContent("Söz kaydırma") {
                    HStack {
                        Slider(value: $settings.lyricsOffset, in: -3...3, step: 0.25)
                            .frame(width: 180)
                        Text(String(format: "%+.2f sn", settings.lyricsOffset))
                            .monospacedDigit()
                            .frame(width: 70, alignment: .trailing)
                    }
                }
                Button("Sıfırla") { settings.lyricsOffset = 0 }
                    .disabled(settings.lyricsOffset == 0)
            } header: {
                Text("Şarkı sözleri")
            } footer: {
                Text("Sözler sesten önce geliyorsa eksiye, geride kalıyorsa artıya kaydır. Çeviri macOS'un cihaz içi çevirisiyle yapılır; dil paketi yoksa Dil ve Bölge ayarlarından indirilir.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

private struct SpotifySettings: View {
    @Bindable private var settings = AppSettings.shared
    private var spotify: SpotifyService { .shared }

    var body: some View {
        Form {
            Section {
                LabeledContent("Durum") {
                    Text(spotify.isConnected ? "Bağlı" : (spotify.isConnecting ? "Tarayıcıda onay bekleniyor…" : "Bağlı değil"))
                        .foregroundStyle(spotify.isConnected ? .green : .secondary)
                }
                if !spotify.isConnected {
                    if SpotifyService.builtInClientID.isEmpty {
                        TextField("Client ID", text: $settings.spotifyClientID)
                    }
                    Button("Spotify'a bağlan") { spotify.connect() }
                        .disabled(SpotifyService.clientID.isEmpty || spotify.isConnecting)
                } else {
                    Button("Bağlantıyı kes", role: .destructive) { spotify.disconnect() }
                }
                if let message = spotify.message {
                    Text(message).font(.caption).foregroundStyle(.red)
                }
            } header: {
                Text("Hesap")
            } footer: {
                Text("Bağlanınca Spotify çalarken ana sayfada bir sıra düğmesi çıkar: sıradaki parçalar listelenir, birine tıklayınca oraya atlanır. Çalma denetimi Spotify Premium ister. Şifren uygulamaya girilmez; erişim jetonu yalnızca bu Mac'teki Notchland klasöründe, sadece senin okuyabileceğin bir dosyada durur.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            if SpotifyService.builtInClientID.isEmpty {
            Section {
                Text("1. developer.spotify.com/dashboard adresinde bir uygulama oluştur.")
                Text("2. Redirect URI olarak şunu ekle:")
                Text(SpotifyService.redirectURI).textSelection(.enabled).font(.system(.caption, design: .monospaced))
                Text("3. API olarak “Web API”yi seç, Client ID'yi yukarı yapıştır.")
            } header: {
                Text("Kurulum")
            }
            }
        }
        .formStyle(.grouped)
    }
}
