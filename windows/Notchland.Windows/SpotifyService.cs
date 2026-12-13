using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Notchland;

/// Spotify hesabı: PKCE ile bağlanır (gizli anahtar yok), çalma sırasını okur ve sıradan şarkı atlatır.
/// Mac sürümüyle aynı Spotify uygulaması ve geri dönüş adresi kullanılır. Çalma denetimi Premium ister.
/// Jetonlar %APPDATA%\Notchland\spotify.json'da durur (Windows'ta dosya yalnızca kullanıcı profiline açıktır).
sealed class SpotifyService
{
    public static readonly SpotifyService Shared = new();

    /// Uygulamayı dağıtan kişinin Spotify uygulamasının Client ID'si (gizli değil); Mac'tekiyle aynı.
    const string ClientId = "9982dcf2708d40ff8476f26f99cc0c83";
    const string RedirectUri = "http://127.0.0.1:8765/callback";
    const string Scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing";
    const string TokenFile = "spotify.json";

    public sealed record Item(int Index, string Title, string Artist);

    sealed class Tokens
    {
        public string Access { get; set; } = "";
        public string Refresh { get; set; } = "";
        public DateTime Expiry { get; set; }
    }

    readonly HttpClient http = new();
    Tokens? tokens;
    TcpListener? listener;
    string verifier = "", authState = "";

    public bool IsConnected => tokens != null;
    public bool IsConnecting { get; private set; }
    public IReadOnlyList<Item> Queue { get; private set; } = Array.Empty<Item>();
    public string? Message { get; private set; }
    public event Action? Changed;

    SpotifyService()
    {
        var saved = Store.Load<Tokens?>(TokenFile, null);
        if (saved != null && saved.Refresh.Length > 0) tokens = saved;
    }

    // MARK: - Bağlanma

    public void Connect()
    {
        StopListener();
        verifier = Random(64);
        authState = Random(16);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        try
        {
            listener = new TcpListener(IPAddress.Loopback, 8765);
            listener.Start();
        }
        catch
        {
            Message = "8765 numaralı kapı kullanımda; başka bir uygulama kapatılıp yeniden denenmeli";
            Changed?.Invoke();
            return;
        }
        _ = ListenAsync(listener);
        var url = "https://accounts.spotify.com/authorize?" + Form(new()
        {
            ["client_id"] = ClientId, ["response_type"] = "code", ["redirect_uri"] = RedirectUri,
            ["scope"] = Scopes, ["code_challenge_method"] = "S256", ["code_challenge"] = challenge, ["state"] = authState,
        });
        IsConnecting = true;
        Message = null;
        Changed?.Invoke();
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Program.Log(ex); }
        // Kullanıcı tarayıcıda vazgeçerse dinleyici sonsuza dek açık kalmasın.
        _ = Task.Delay(TimeSpan.FromSeconds(180)).ContinueWith(_ =>
        {
            if (!IsConnecting) return;
            IsConnecting = false;
            StopListener();
            Changed?.Invoke();
        });
    }

    public void Disconnect()
    {
        tokens = null;
        Queue = Array.Empty<Item>();
        Message = null;
        try { System.IO.File.Delete(System.IO.Path.Combine(Store.Dir, TokenFile)); } catch { }
        Changed?.Invoke();
    }

    void StopListener()
    {
        try { listener?.Stop(); } catch { }
        listener = null;
    }

    async Task ListenAsync(TcpListener l)
    {
        try
        {
            using var client = await l.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[8192];
            var read = await stream.ReadAsync(buffer);
            var request = Encoding.UTF8.GetString(buffer, 0, read);
            // "GET /callback?code=…&state=… HTTP/1.1"
            var parts = request.Split(' ');
            var target = parts.Length > 1 ? parts[1] : "";
            string? code = null;
            bool valid = false;
            if (target.StartsWith("/callback"))
            {
                var query = System.Web.HttpUtility.ParseQueryString(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");
                code = query["code"];
                valid = query["state"] == authState;
            }
            var page = code != null && valid
                ? "Notchland Spotify'a bağlandı. Bu sekmeyi kapatabilirsin."
                : "Bağlanılamadı. Notchland'e dönüp yeniden dene.";
            var body = $"<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:Segoe UI;text-align:center;margin-top:20vh\"><h2>{page}</h2></body></html>";
            var bytes = Encoding.UTF8.GetBytes(body);
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head);
            await stream.WriteAsync(bytes);
            await stream.FlushAsync();
            StopListener();
            if (code == null || !valid)
            {
                IsConnecting = false;
                Message = "Bağlantı reddedildi";
                Changed?.Invoke();
                return;
            }
            await ExchangeAsync(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier });
            Message = null;
            IsConnecting = false;
            Changed?.Invoke();
            await RefreshQueueAsync();
        }
        catch (Exception ex)
        {
            if (listener != null) Program.Log(ex);
            IsConnecting = false;
            Message = ex.Message;
            Changed?.Invoke();
        }
    }

    async Task ExchangeAsync(Dictionary<string, string> parameters)
    {
        parameters["client_id"] = ClientId;
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token",
            new StringContent(Form(parameters), Encoding.UTF8, "application/x-www-form-urlencoded"));
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            if (parameters["grant_type"] == "refresh_token") Disconnect();
            throw new Exception("Spotify girişi başarısız (Client ID ve Redirect URI doğru mu?)");
        }
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : tokens?.Refresh ?? "";
        var expires = root.TryGetProperty("expires_in", out var e) ? e.GetDouble() : 3600;
        tokens = new Tokens { Access = root.GetProperty("access_token").GetString() ?? "", Refresh = refresh, Expiry = DateTime.UtcNow.AddSeconds(expires) };
        Store.Save(TokenFile, tokens);
    }

    async Task<string> ValidTokenAsync()
    {
        if (tokens == null) throw new Exception("Spotify bağlı değil");
        if ((tokens.Expiry - DateTime.UtcNow).TotalSeconds < 60)
            await ExchangeAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.Refresh });
        return tokens?.Access ?? throw new Exception("Spotify bağlı değil");
    }

    // MARK: - Sıra

    public async Task RefreshQueueAsync()
    {
        if (!IsConnected) return;
        try
        {
            var (text, status) = await ApiAsync(HttpMethod.Get, "/me/player/queue");
            if (status == 204 || text.Length == 0) { Queue = Array.Empty<Item>(); Message = null; Changed?.Invoke(); return; }
            if (status != 200) throw Failure(status);
            using var doc = JsonDocument.Parse(text);
            var items = new List<Item>();
            if (doc.RootElement.TryGetProperty("queue", out var queue))
                foreach (var row in queue.EnumerateArray())
                {
                    if (items.Count >= 30) break;
                    var title = row.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var artists = new List<string>();
                    if (row.TryGetProperty("artists", out var arr))
                        foreach (var a in arr.EnumerateArray())
                            if (a.TryGetProperty("name", out var an)) artists.Add(an.GetString() ?? "");
                    if (title.Length > 0) items.Add(new Item(items.Count, title, string.Join(", ", artists)));
                }
            Queue = items;
            Message = null;
        }
        catch (Exception ex) { Message = ex.Message; }
        Changed?.Invoke();
    }

    /// Spotify'ın sıradan belirli bir parçayı seçme uç noktası yok; hedefe kadar sırayla atlanır.
    public async Task SkipToAsync(Item item)
    {
        try
        {
            for (int i = 0; i <= item.Index; i++)
            {
                var (_, status) = await ApiAsync(HttpMethod.Post, "/me/player/next");
                if (status != 200 && status != 204) throw Failure(status);
            }
            Message = null;
            await Task.Delay(700);
            await RefreshQueueAsync();
        }
        catch (Exception ex) { Message = ex.Message; Changed?.Invoke(); }
    }

    static Exception Failure(int status) => new(status switch
    {
        403 => "Çalma denetimi için Spotify Premium gerekir",
        404 => "Spotify'da etkin cihaz yok; bir şey çalmaya başla",
        429 => "Spotify çok sık istek aldı; biraz bekle",
        _ => $"Spotify'a ulaşılamadı ({status})",
    });

    async Task<(string Text, int Status)> ApiAsync(HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, "https://api.spotify.com/v1" + path);
        request.Headers.Authorization = new("Bearer", await ValidTokenAsync());
        using var response = await http.SendAsync(request);
        return (await response.Content.ReadAsStringAsync(), (int)response.StatusCode);
    }

    static string Form(Dictionary<string, string> values) =>
        string.Join("&", values.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

    static string Random(int length) => Base64Url(RandomNumberGenerator.GetBytes(length))[..length];

    static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
