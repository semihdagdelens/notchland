import SwiftUI

/// Ana sayfada sözlerin yerine açılan çalma listesi: çalan parça ve ardından gelenler.
struct PlayQueueView: View {
    let state: NotchState
    let queue: PlayQueue

    var body: some View {
        Group {
            if let playlist = queue.playlist {
                VStack(alignment: .leading, spacing: 6) {
                    header(playlist)
                    list(playlist)
                }
            } else if queue.isDenied {
                Label("Müzik izni yok: Sistem Ayarları › Gizlilik › Otomasyon", systemImage: "lock.fill")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        // Liste elle değiştirilmiş olabilir; panel her açıldığında tazelensin.
        .onAppear { queue.refresh() }
    }

    private func header(_ playlist: PlayQueue.Playlist) -> some View {
        HStack(spacing: 6) {
            Image(systemName: "music.note.list")
            Text(playlist.name).lineLimit(1)
            Text("\(playlist.current)/\(playlist.count)").foregroundStyle(.secondary).monospacedDigit()
            Spacer(minLength: 0)
            // Karışıkta Music sırayı açıklamaz; gösterilen, listenin kendi sırasıdır.
            if playlist.isShuffled {
                Label("Karışık: liste sırası", systemImage: "shuffle")
                    .foregroundStyle(.secondary)
            }
        }
        .font(.system(size: 11, weight: .semibold))
    }

    private func list(_ playlist: PlayQueue.Playlist) -> some View {
        ScrollViewReader { proxy in
            ScrollView(.vertical, showsIndicators: false) {
                VStack(spacing: 2) {
                    ForEach(Array(playlist.items.enumerated()), id: \.element.id) { offset, item in
                        Row(item: item, isCurrent: item.id == playlist.current) { queue.play(item) }
                            .keyStop(state, .home, "queue.\(item.id)", row: offset + 1, order: 0, outset: 0) {
                                queue.play(item)
                            }
                    }
                }
            }
            .scrollsToKeyFocus(state, proxy)
        }
    }

    private struct Row: View {
        let item: PlayQueue.Item
        let isCurrent: Bool
        let action: () -> Void

        @State private var isHovering = false

        var body: some View {
            Button(action: action) {
                HStack(spacing: 8) {
                    Group {
                        if isCurrent {
                            Image(systemName: "speaker.wave.2.fill").font(.system(size: 9))
                        } else {
                            Text("\(item.id)").monospacedDigit()
                        }
                    }
                    .frame(width: 26, alignment: .trailing)
                    .foregroundStyle(.secondary)

                    Text(item.title)
                        .foregroundStyle(isCurrent ? .white : .white.opacity(0.85))
                        .fontWeight(isCurrent ? .semibold : .regular)
                        .lineLimit(1)
                    Text(item.artist)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer(minLength: 4)
                    if item.duration > 0 {
                        Text(Self.format(item.duration))
                            .monospacedDigit()
                            .foregroundStyle(.secondary)
                    }
                }
                .font(.system(size: 11))
                .padding(.horizontal, 6)
                .padding(.vertical, 3)
                .background(
                    RoundedRectangle(cornerRadius: 6)
                        .fill(Color.white.opacity(isCurrent ? 0.12 : isHovering ? 0.07 : 0))
                )
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHover { isHovering = $0 }
            .help(isCurrent ? "Çalıyor" : "Bu parçayı çal")
        }

        private static func format(_ seconds: TimeInterval) -> String {
            let total = Int(seconds.rounded())
            return String(format: "%d:%02d", total / 60, total % 60)
        }
    }
}
