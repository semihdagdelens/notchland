import SwiftUI

/// Format çarkının ayarları: açılış yolu ve görsel ön ayarları.
struct FormatWheelSettings: View {
    @Bindable private var settings = AppSettings.shared

    /// En uzun kenar seçenekleri; 0 özgün boyut.
    private static let sides = [0, 4096, 2560, 1920, 1280, 800]

    var body: some View {
        Form {
            Section {
                Toggle("⌥ ile sürükleyince çarkı aç", isOn: $settings.optionDragWheel)
            } header: {
                Text("Açılış")
            } footer: {
                Text("Finder'dan bir dosyayı ⌥ basılıyken sürükle: çark imlecin altında açılır, dosyayı bir dilime bırak. Kısayolla açmak (Kısayollar sekmesi) Finder'daki seçimi veya panodaki dosyayı kullanır. Açıkken Tab ya da kaydırma çarkı arka yüze çevirir: kırp, döndür, küçült, meta veri sil, PDF birleştir/böl/küçült, ZIP.")
                    .font(.caption).foregroundStyle(.secondary)
            }

            Section {
                LabeledContent("Kalite") {
                    HStack {
                        Slider(value: $settings.imageQuality, in: 0.5...1, step: 0.05)
                            .frame(width: 180)
                        Text("%\(Int((settings.imageQuality * 100).rounded()))")
                            .monospacedDigit()
                            .frame(width: 44, alignment: .trailing)
                    }
                }
                Picker("En uzun kenar", selection: $settings.imageMaxSide) {
                    ForEach(Self.sides, id: \.self) { side in
                        Text(side == 0 ? "Özgün boyut" : "\(side) px").tag(side)
                    }
                }
            } header: {
                Text("Görseller")
            } footer: {
                Text("Kalite JPEG, HEIC, AVIF ve WebP'ye uygulanır. Sınır yalnızca büyük görselleri küçültür, küçükleri büyütmez.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}
