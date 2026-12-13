import SwiftUI

/// Sözlerin yerine açılan Spotify çalma sırası: bir satıra tıklamak oraya kadar atlar.
struct SpotifyQueueView: View {
    let track: MediaController.Track
    private var spotify: SpotifyService { .shared }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Sırada")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(.white.opacity(0.5))
            if let message = spotify.message {
                Text(message).font(.system(size: 11)).foregroundStyle(.white.opacity(0.5))
            } else if spotify.queue.isEmpty {
                Text("Sıra boş").font(.system(size: 12)).foregroundStyle(.white.opacity(0.5))
            }
            ScrollView(.vertical, showsIndicators: false) {
                LazyVStack(alignment: .leading, spacing: 2) {
                    ForEach(spotify.queue) { item in
                        Button { Task { await spotify.skip(to: item) } } label: {
                            HStack(spacing: 8) {
                                Text("\(item.id + 1)")
                                    .font(.system(size: 10).monospacedDigit())
                                    .foregroundStyle(.white.opacity(0.35))
                                    .frame(width: 16, alignment: .trailing)
                                VStack(alignment: .leading, spacing: 0) {
                                    Text(item.title).font(.system(size: 12, weight: .medium)).lineLimit(1)
                                    Text(item.artist).font(.system(size: 10)).foregroundStyle(.white.opacity(0.5)).lineLimit(1)
                                }
                                Spacer(minLength: 0)
                            }
                            .padding(.vertical, 3)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help("Buraya atla")
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        // Parça değişince Spotify sırayı güncellesin diye kısa bir beklemeyle yenilenir.
        .task(id: track.title) {
            try? await Task.sleep(for: .milliseconds(600))
            await spotify.refreshQueue()
        }
    }
}
