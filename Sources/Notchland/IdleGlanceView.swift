import SwiftUI

/// Çalan bir şey yokken ana sayfanın ortası: sıradaki takvim etkinliği ve kaldığın parça.
/// Gösterecek bir şey yoksa kısa bir mesaj kalır.
struct IdleGlance: View {
    let state: NotchState
    let media: MediaController
    let calendar: CalendarService

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let event = calendar.nextEvent {
                NextEventRow(event: event)
                    .keyStop(state, .home, "idleEvent", order: 0) { calendar.open(event) }
                    .onTapGesture { calendar.open(event) }
            }
            if let track = media.lastTrack {
                LastTrackRow(track: track) { media.resume(track) }
                    .keyStop(state, .home, "idleResume", row: calendar.nextEvent == nil ? 0 : 1, order: 0) {
                        media.resume(track)
                    }
            }
            if calendar.nextEvent == nil, media.lastTrack == nil {
                Text("Çalan bir şey yok")
                    .foregroundStyle(.secondary)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

private struct NextEventRow: View {
    let event: CalendarService.Event

    var body: some View {
        HStack(spacing: 8) {
            Capsule()
                .fill(Color(nsColor: event.color))
                .frame(width: 3, height: 30)
            VStack(alignment: .leading, spacing: 2) {
                Text(event.title)
                    .font(.system(size: 13, weight: .semibold))
                    .lineLimit(1)
                // Kalan süre dakikada bir yenilenir.
                TimelineView(.periodic(from: .now, by: 30)) { context in
                    Text(Self.subtitle(for: event, now: context.date))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }
        }
        .contentShape(Rectangle())
        .help(event.location ?? "Takvimde aç")
    }

    private static func subtitle(for event: CalendarService.Event, now: Date) -> String {
        let time = event.start.formatted(date: .omitted, time: .shortened)
        if event.start <= now { return "Şimdi · \(event.end.formatted(date: .omitted, time: .shortened))'e kadar" }
        let minutes = Int(event.start.timeIntervalSince(now) / 60)
        let day = Calendar.current.isDateInToday(event.start) ? "" : "Yarın "
        let remaining = minutes < 60 ? "\(max(1, minutes)) dk sonra" : "\(minutes / 60) sa \(minutes % 60) dk sonra"
        return "\(day)\(time) · \(remaining)"
    }
}

private struct LastTrackRow: View {
    let track: MediaController.Track
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                ZStack {
                    if let artwork = track.artwork {
                        Color.clear.overlay { Image(nsImage: artwork).resizable().scaledToFill() }.clipped()
                    } else if let icon = SourceAppIcon.icon(for: track.bundleID) {
                        Image(nsImage: icon).resizable().padding(3)
                    } else {
                        Image(systemName: "music.note").background(Color.white.opacity(0.1))
                    }
                    Image(systemName: "play.fill")
                        .font(.system(size: 12, weight: .bold))
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(.black.opacity(0.45))
                        .opacity(hovering ? 1 : 0)
                }
                .frame(width: 30, height: 30)
                .clipShape(RoundedRectangle(cornerRadius: 6))
                VStack(alignment: .leading, spacing: 2) {
                    Text(track.title)
                        .font(.system(size: 13, weight: .semibold))
                        .lineLimit(1)
                    Text(track.artist.isEmpty ? "Kaldığın yerden sürdür" : "\(track.artist) · kaldığın yerden")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .help(MediaController.browserIDs.contains(track.bundleID ?? "") ? "Tarayıcıyı aç" : "Çalmayı sürdür")
    }
}
