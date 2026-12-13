import AppKit
import CryptoKit
import Network
import Security

/// Spotify hesabı: PKCE ile bağlanır (gizli anahtar yok), çalma sırasını okur ve sıradan şarkı atlatır.
/// Çalma denetimi Spotify'ın kuralı gereği Premium ister. Jetonlar yalnızca sahibinin okuyabildiği bir dosyada durur.
/// Bağlantı için kullanıcının Spotify Developer'da açtığı uygulamanın Client ID'si gerekir (`AppSettings.spotifyClientID`).
@MainActor @Observable
final class SpotifyService {
    static let shared = SpotifyService()
    static let bundleID = "com.spotify.client"
    /// Uygulamayı dağıtan kişinin Spotify uygulamasının Client ID'si (gizli değil). Doluysa kullanıcılar
    /// kendi ID'lerini girmeden tek tıkla bağlanır; boşsa ayarlardan elle girilir.
    static let builtInClientID = "9982dcf2708d40ff8476f26f99cc0c83"

    /// Ayarlarda girilen kendi ID'si önceliklidir, yoksa yerleşik olan.
    static var clientID: String {
        let custom = AppSettings.shared.spotifyClientID.trimmingCharacters(in: .whitespaces)
        return custom.isEmpty ? builtInClientID : custom
    }
    /// Spotify panelinde uygulamaya "Redirect URI" olarak aynen eklenmelidir.
    static let redirectURI = "http://127.0.0.1:8765/callback"
    private static let scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing"

    struct Item: Identifiable, Equatable {
        let id: Int
        let uri: String
        let title: String
        let artist: String
    }

    struct Failure: LocalizedError {
        let errorDescription: String?
        init(_ message: String) { errorDescription = message }
    }

    private struct Tokens: Codable {
        var access: String
        var refresh: String
        var expiry: Date
    }

    var isConnected: Bool { tokens != nil }
    var isConnecting = false
    var queue: [Item] = []
    /// Sıra ya da bağlantıyla ilgili son hata; arayüzde kısa bir not olarak görünür.
    var message: String?

    private var tokens: Tokens?
    @ObservationIgnored private var listener: NWListener?
    @ObservationIgnored private var verifier = ""
    @ObservationIgnored private var authState = ""

    private init() {
        if let data = Keychain.load() { tokens = try? JSONDecoder().decode(Tokens.self, from: data) }
    }

    // MARK: - Bağlanma

    func connect() {
        let clientID = Self.clientID
        guard !clientID.isEmpty else {
            message = "Önce Client ID'yi gir"
            return
        }
        disconnectListener()
        verifier = Self.randomString(64)
        authState = Self.randomString(16)
        let challenge = Data(SHA256.hash(data: Data(verifier.utf8))).base64URL

        do {
            let port = NWEndpoint.Port(rawValue: 8765)!
            let listener = try NWListener(using: .tcp, on: port)
            listener.newConnectionHandler = { [weak self] connection in
                connection.start(queue: .main)
                connection.receive(minimumIncompleteLength: 1, maximumLength: 8192) { data, _, _, _ in
                    let request = data.flatMap { String(data: $0, encoding: .utf8) } ?? ""
                    Task { @MainActor in self?.handleCallback(request, on: connection) }
                }
            }
            listener.start(queue: .main)
            self.listener = listener
        } catch {
            message = "8765 numaralı kapı kullanımda; başka bir uygulama kapatılıp yeniden denenmeli"
            return
        }

        var components = URLComponents(string: "https://accounts.spotify.com/authorize")!
        components.queryItems = [
            .init(name: "client_id", value: clientID),
            .init(name: "response_type", value: "code"),
            .init(name: "redirect_uri", value: Self.redirectURI),
            .init(name: "scope", value: Self.scopes),
            .init(name: "code_challenge_method", value: "S256"),
            .init(name: "code_challenge", value: challenge),
            .init(name: "state", value: authState),
        ]
        isConnecting = true
        message = nil
        NSWorkspace.shared.open(components.url!)
        // Kullanıcı tarayıcıda vazgeçerse dinleyici sonsuza dek açık kalmasın.
        DispatchQueue.main.asyncAfter(deadline: .now() + 180) { [weak self] in
            guard let self, self.isConnecting else { return }
            self.isConnecting = false
            self.disconnectListener()
        }
    }

    func disconnect() {
        tokens = nil
        queue = []
        message = nil
        Keychain.delete()
    }

    private func disconnectListener() {
        listener?.cancel()
        listener = nil
    }

    private func handleCallback(_ request: String, on connection: NWConnection) {
        // "GET /callback?code=…&state=… HTTP/1.1"
        guard let target = request.split(separator: " ").dropFirst().first,
              let components = URLComponents(string: "http://127.0.0.1" + target),
              components.path == "/callback" else {
            connection.cancel()
            return
        }
        let items = components.queryItems ?? []
        let code = items.first { $0.name == "code" }?.value
        let valid = items.first { $0.name == "state" }?.value == authState
        let page = code != nil && valid
            ? "Notchland Spotify'a bağlandı. Bu sekmeyi kapatabilirsin."
            : "Bağlanılamadı. Notchland'e dönüp yeniden dene."
        let body = "<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:-apple-system;text-align:center;margin-top:20vh\"><h2>\(page)</h2></body></html>"
        let response = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\n\r\n" + body
        connection.send(content: Data(response.utf8), completion: .contentProcessed { _ in connection.cancel() })
        disconnectListener()

        guard let code, valid else {
            isConnecting = false
            message = "Bağlantı reddedildi"
            return
        }
        Task {
            do {
                try await exchange(["grant_type": "authorization_code", "code": code,
                                    "redirect_uri": Self.redirectURI, "code_verifier": verifier])
                message = nil
                await refreshQueue()
            } catch {
                message = error.localizedDescription
            }
            isConnecting = false
        }
    }

    /// Jeton uç noktası: kod takası ve yenileme aynı yoldan gider.
    private func exchange(_ parameters: [String: String]) async throws {
        var form = URLComponents()
        form.queryItems = parameters.merging(["client_id": Self.clientID]) { $1 }
            .map { URLQueryItem(name: $0.key, value: $0.value) }
        var request = URLRequest(url: URL(string: "https://accounts.spotify.com/api/token")!)
        request.httpMethod = "POST"
        request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        request.httpBody = Data((form.percentEncodedQuery ?? "").utf8)
        let (data, response) = try await URLSession.shared.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let access = json["access_token"] as? String else {
            if parameters["grant_type"] == "refresh_token" { disconnect() }
            throw Failure("Spotify girişi başarısız (Client ID ve Redirect URI doğru mu?)")
        }
        let refresh = (json["refresh_token"] as? String) ?? tokens?.refresh ?? ""
        let expires = (json["expires_in"] as? Double) ?? 3600
        let value = Tokens(access: access, refresh: refresh, expiry: Date().addingTimeInterval(expires))
        tokens = value
        if let encoded = try? JSONEncoder().encode(value) { Keychain.save(encoded) }
    }

    private func validToken() async throws -> String {
        guard let current = tokens else { throw Failure("Spotify bağlı değil") }
        if current.expiry.timeIntervalSinceNow < 60 {
            try await exchange(["grant_type": "refresh_token", "refresh_token": current.refresh])
        }
        guard let token = tokens?.access else { throw Failure("Spotify bağlı değil") }
        return token
    }

    // MARK: - Sıra

    func refreshQueue() async {
        guard isConnected else { return }
        do {
            let (data, status) = try await api("GET", "/me/player/queue")
            if status == 204 || data.isEmpty {
                queue = []
                message = nil
                return
            }
            guard status == 200, let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                throw Self.failure(status)
            }
            let rows = json["queue"] as? [[String: Any]] ?? []
            // Aynı parça sırada tekrar edebilir; kimlik sıra numarasıdır.
            queue = rows.prefix(30).enumerated().compactMap { index, row in
                guard let uri = row["uri"] as? String, let title = row["name"] as? String else { return nil }
                let artists = (row["artists"] as? [[String: Any]])?.compactMap { $0["name"] as? String } ?? []
                return Item(id: index, uri: uri, title: title, artist: artists.joined(separator: ", "))
            }
            message = nil
        } catch {
            message = error.localizedDescription
        }
    }

    /// Spotify'ın sıradan belirli bir parçayı seçme uç noktası yok; hedefe kadar sırayla atlanır.
    func skip(to item: Item) async {
        do {
            for _ in 0...item.id {
                let (_, status) = try await api("POST", "/me/player/next")
                guard status == 200 || status == 204 else { throw Self.failure(status) }
            }
            message = nil
            try? await Task.sleep(for: .milliseconds(700))
            await refreshQueue()
        } catch {
            message = error.localizedDescription
        }
    }

    private static func failure(_ status: Int) -> Failure {
        switch status {
        case 403: Failure("Çalma denetimi için Spotify Premium gerekir")
        case 404: Failure("Spotify'da etkin cihaz yok; bir şey çalmaya başla")
        case 429: Failure("Spotify çok sık istek aldı; biraz bekle")
        default: Failure("Spotify'a ulaşılamadı (\(status))")
        }
    }

    private func api(_ method: String, _ path: String) async throws -> (Data, Int) {
        var request = URLRequest(url: URL(string: "https://api.spotify.com/v1" + path)!)
        request.httpMethod = method
        request.setValue("Bearer \(try await validToken())", forHTTPHeaderField: "Authorization")
        let (data, response) = try await URLSession.shared.data(for: request)
        return (data, (response as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private static func randomString(_ length: Int) -> String {
        var bytes = [UInt8](repeating: 0, count: length)
        _ = SecRandomCopyBytes(kSecRandomDefault, length, &bytes)
        return String(Data(bytes).base64URL.prefix(length))
    }
}

private extension Data {
    var base64URL: String {
        base64EncodedString().replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }
}

/// Jetonlar yalnızca sahibinin okuyabildiği (0600) bir dosyada durur. Anahtar Zinciri denendi ama her yeni
/// derlemede kod imzasının özeti değiştiği için macOS "Her Zaman İzin Ver"i hatırlamayıp sürekli parola soruyordu.
private enum Keychain {
    private static var file: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Notchland/spotify.json")
    }

    static func save(_ data: Data) {
        let directory = file.deletingLastPathComponent()
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }

    static func load() -> Data? {
        try? Data(contentsOf: file)
    }

    static func delete() {
        try? FileManager.default.removeItem(at: file)
    }
}
