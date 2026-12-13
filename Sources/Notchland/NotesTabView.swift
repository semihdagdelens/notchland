import SwiftUI

/// Notlar sekmesi: solda Hatırlatıcılar, sağda Notlar uygulamasıyla eşitlenen hızlı notlar.
struct NotesTabView: View {
    let state: NotchState
    let reminders: RemindersService
    let notes: NotesService

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            RemindersColumn(state: state, reminders: reminders)
                .frame(maxWidth: .infinity)
            Rectangle()
                .fill(Color.white.opacity(0.1))
                .frame(width: 1)
            NotesColumn(state: state, notes: notes)
                .frame(maxWidth: .infinity)
        }
        .onAppear {
            reminders.activate()
            notes.refresh()
        }
        .onDisappear {
            state.isEditingText = false
            NotchPanel.releaseKeyFocus()
        }
    }
}

/// Klavyede üst satır sütun başlıkları ve yeni not, altında yeni hatırlatıcı, en altta öğeler.
private enum NotesKeyRow {
    static let headers = 0
    static let newReminder = 1
    static let items = 2
}

private struct ColumnHeader<Accessory: View>: View {
    let state: NotchState
    let order: Int
    let title: String
    let symbol: String
    let onOpen: () -> Void
    @ViewBuilder let accessory: Accessory

    var body: some View {
        HStack(spacing: 8) {
            Button(action: onOpen) {
                Label(title, systemImage: symbol)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.secondary)
            }
            .buttonStyle(.plain)
            .help("\(title) uygulamasında aç")
            .keyStop(state, .notes, "open\(order)", row: NotesKeyRow.headers, order: order, outset: 1, action: onOpen)
            Spacer(minLength: 0)
            accessory
        }
    }
}

// MARK: - Hatırlatıcılar

private struct RemindersColumn: View {
    let state: NotchState
    let reminders: RemindersService

    @State private var draft = ""
    @State private var selection: RemindersService.Item.ID?
    @FocusState private var isFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ColumnHeader(state: state, order: 0, title: "Hatırlatıcılar", symbol: "checklist", onOpen: reminders.openApp) {
                if !reminders.items.isEmpty {
                    Text("\(reminders.items.filter { !$0.isCompleted }.count)")
                        .font(.system(size: 11, weight: .semibold).monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }

            switch reminders.access {
            case .denied:
                Text("Hatırlatıcılar izni verilmedi")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer(minLength: 0)
            case .unknown:
                Spacer(minLength: 0)
            case .granted:
                if reminders.items.isEmpty {
                    Text("Bekleyen hatırlatıcı yok")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                } else {
                    // Pano'daki gibi: liste tek bir klavye durağıdır, seçimi ve kaydırmayı kendisi yürütür.
                    ScrollViewReader { proxy in
                        ScrollView(.vertical, showsIndicators: false) {
                            LazyVStack(alignment: .leading, spacing: 5) {
                                ForEach(reminders.items, id: \.id) { item in
                                    ReminderRow(item: item) { reminders.toggle(item) }
                                        .overlay {
                                            if isFocusedList && item.id == selectedItem?.id {
                                                RoundedRectangle(cornerRadius: 6)
                                                    .strokeBorder(Color.white.opacity(0.5), lineWidth: 1)
                                                    .allowsHitTesting(false)
                                            }
                                        }
                                        .id(item.id)
                                }
                            }
                        }
                        .onChange(of: selection) { _, id in
                            guard let id else { return }
                            withAnimation(.easeOut(duration: 0.15)) { proxy.scrollTo(id) }
                        }
                    }
                    .keyContent(.notes, row: NotesKeyRow.items, axis: .vertical, name: "reminders", order: 0)
                }
                TextField("Yeni hatırlatıcı", text: $draft)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12))
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .background(RoundedRectangle(cornerRadius: 6).fill(Color.white.opacity(0.08)))
                    .keyStop(state, .notes, "newReminder", row: NotesKeyRow.newReminder, order: 0, outset: 0) { isFocused = true }
                    .focused($isFocused)
                    .onSubmit {
                        reminders.add(draft)
                        draft = ""
                    }
                    .onExitCommand {
                        draft = ""
                        isFocused = false
                        NotchPanel.releaseKeyFocus()
                    }
            }
        }
        .onChange(of: isFocused) { _, focused in state.isEditingText = focused }
        .onChange(of: state.keyCommand) { _, command in
            if let command, isFocusedList { perform(command.kind) }
        }
    }

    private var isFocusedList: Bool { state.isKeyFocused(KeyStop.contentID(.notes, "reminders")) }

    /// Klavyeyle seçilen hatırlatıcı; yoksa ilki seçili sayılır.
    private var selectedItem: RemindersService.Item? {
        reminders.items.first { $0.id == selection } ?? reminders.items.first
    }

    /// ↑ ↓ seçer (listenin başında ↑ üstteki düğmelere çıkar), Return tamamlar/geri alır.
    private func perform(_ command: NotchState.KeyCommand.Kind) {
        let items = reminders.items
        guard let current = selectedItem, let index = items.firstIndex(where: { $0.id == current.id }) else { return }
        switch command {
        case .up, .down:
            if command == .up && index == 0 {
                state.moveKeyFocus(rowBy: -1)
                return
            }
            selection = items[min(max(index + (command == .down ? 1 : -1), 0), items.count - 1)].id
        case .enter:
            reminders.toggle(current)
        case .copy, .delete:
            break
        }
    }
}

private struct ReminderRow: View {
    let item: RemindersService.Item
    let onToggle: () -> Void

    var body: some View {
        HStack(alignment: .top, spacing: 7) {
            Button(action: onToggle) {
                Image(systemName: item.isCompleted ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 13))
                    .foregroundStyle(item.isCompleted ? Color(nsColor: item.color) : .white.opacity(0.5))
                    .contentTransition(.symbolEffect(.replace))
            }
            .buttonStyle(.plain)

            VStack(alignment: .leading, spacing: 0) {
                Text(item.title)
                    .font(.system(size: 12, weight: .medium))
                    .lineLimit(1)
                    .strikethrough(item.isCompleted)
                    .foregroundStyle(item.isCompleted ? .secondary : .primary)
                if let due = item.due {
                    Text(Self.format(due, hasTime: item.hasTime))
                        .font(.system(size: 10))
                        .foregroundStyle(item.isOverdue ? Color.red : .secondary)
                }
            }
        }
        .animation(.easeOut(duration: 0.15), value: item.isCompleted)
    }

    private static func format(_ date: Date, hasTime: Bool) -> String {
        let calendar = Calendar.current
        let time = hasTime ? " " + date.formatted(date: .omitted, time: .shortened) : ""
        if calendar.isDateInToday(date) { return "Bugün" + time }
        if calendar.isDateInTomorrow(date) { return "Yarın" + time }
        if calendar.isDateInYesterday(date) { return "Dün" + time }
        return date.formatted(.dateTime.day().month(.abbreviated)) + time
    }
}

// MARK: - Notlar

private struct NotesColumn: View {
    let state: NotchState
    let notes: NotesService

    /// Düzenlenen not: `.some(nil)` yeni not, `.some(id)` mevcut not.
    @State private var editing: String?? = nil
    @State private var draft = ""
    @State private var selection: String?
    @FocusState private var isFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ColumnHeader(state: state, order: 1, title: "Notlar", symbol: "note.text", onOpen: { notes.open(id: nil) }) {
                if editing == nil {
                    Button {
                        begin(nil, text: "")
                    } label: {
                        Image(systemName: "square.and.pencil")
                            .font(.system(size: 12, weight: .semibold))
                            .padding(3)
                    }
                    .buttonStyle(.plain)
                    .help("Yeni not")
                    .keyStop(state, .notes, "newNote", row: NotesKeyRow.headers, order: 2, outset: 0) { begin(nil, text: "") }
                }
            }

            if let editing {
                editor(for: editing)
            } else if let error = notes.error, notes.notes.isEmpty {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            } else if notes.notes.isEmpty {
                Text(notes.isLoading ? "Yükleniyor…" : "Not yok. Notlar'daki “\(NotesService.folderName)” klasörüyle eşitlenir.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            } else {
                ScrollViewReader { proxy in
                    ScrollView(.vertical, showsIndicators: false) {
                        LazyVStack(alignment: .leading, spacing: 6) {
                            ForEach(notes.notes, id: \.id) { note in
                                NoteRow(note: note)
                                    .overlay {
                                        if isFocusedList && note.id == selectedNote?.id {
                                            RoundedRectangle(cornerRadius: 6)
                                                .strokeBorder(Color.white.opacity(0.5), lineWidth: 1)
                                                .allowsHitTesting(false)
                                        }
                                    }
                                    .contentShape(Rectangle())
                                    .onTapGesture { begin(note.id, text: note.text) }
                                    .contextMenu {
                                        Button("Notlar'da Aç") { notes.open(id: note.id) }
                                        Button("Sil", role: .destructive) { notes.delete(id: note.id) }
                                    }
                                    .id(note.id)
                            }
                        }
                    }
                    .onChange(of: selection) { _, id in
                        guard let id else { return }
                        withAnimation(.easeOut(duration: 0.15)) { proxy.scrollTo(id) }
                    }
                }
                .keyContent(.notes, row: NotesKeyRow.items, axis: .vertical, name: "notes", order: 1)
            }
        }
        .onChange(of: isFocused) { _, focused in state.isEditingText = focused }
        .onChange(of: state.keyCommand) { _, command in
            if let command, isFocusedList { perform(command.kind) }
        }
    }

    private var isFocusedList: Bool { state.isKeyFocused(KeyStop.contentID(.notes, "notes")) }

    private var selectedNote: NotesService.Note? {
        notes.notes.first { $0.id == selection } ?? notes.notes.first
    }

    /// ↑ ↓ seçer (listenin başında ↑ üstteki düğmelere çıkar), Return düzenlemeyi açar.
    private func perform(_ command: NotchState.KeyCommand.Kind) {
        let list = notes.notes
        guard let current = selectedNote, let index = list.firstIndex(where: { $0.id == current.id }) else { return }
        switch command {
        case .up, .down:
            if command == .up && index == 0 {
                state.moveKeyFocus(rowBy: -1)
                return
            }
            selection = list[min(max(index + (command == .down ? 1 : -1), 0), list.count - 1)].id
        case .enter:
            begin(current.id, text: current.text)
        case .copy, .delete:
            break
        }
    }

    private func editor(for id: String?) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            TextEditor(text: $draft)
                .font(.system(size: 12))
                .scrollContentBackground(.hidden)
                .scrollIndicators(.never)
                .padding(4)
                .background(RoundedRectangle(cornerRadius: 6).fill(Color.white.opacity(0.08)))
                .focused($isFocused)
                .onExitCommand(perform: commit)
            HStack(spacing: 12) {
                if let id {
                    Button {
                        notes.delete(id: id)
                        end()
                    } label: {
                        Image(systemName: "trash").font(.system(size: 11))
                    }
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
                    .help("Sil")
                }
                Spacer(minLength: 0)
                Button("Vazgeç", action: end)
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
                Button("Kaydet", action: commit)
                    .buttonStyle(.plain)
                    .fontWeight(.semibold)
            }
            .font(.system(size: 11))
        }
    }

    private func begin(_ id: String?, text: String) {
        draft = text
        editing = .some(id)
        DispatchQueue.main.async { isFocused = true }
    }

    private func commit() {
        if let editing {
            let original = editing.flatMap { id in notes.notes.first { $0.id == id }?.text }
            if draft != original { notes.save(id: editing, text: draft) }
        }
        end()
    }

    private func end() {
        editing = nil
        draft = ""
        isFocused = false
        NotchPanel.releaseKeyFocus()
    }
}

private struct NoteRow: View {
    let note: NotesService.Note

    var body: some View {
        VStack(alignment: .leading, spacing: 1) {
            HStack(spacing: 6) {
                Text(note.title)
                    .font(.system(size: 12, weight: .semibold))
                    .lineLimit(1)
                Spacer(minLength: 0)
                Text(note.modified, format: .relative(presentation: .numeric, unitsStyle: .narrow))
                    .font(.system(size: 9))
                    .foregroundStyle(.tertiary)
            }
            if !note.preview.isEmpty {
                Text(note.preview)
                    .font(.system(size: 10))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
        }
    }
}
