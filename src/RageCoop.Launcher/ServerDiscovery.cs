using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Lidgren.Network;

namespace RageCoop.Remake;

/// <summary>RageCoop sunucu tarayıcısının gördüğü tek bir sunucu.</summary>
public sealed record DiscoveredServer
{
    public string Name { get; init; } = "";
    public string Host { get; init; } = "";
    public int GamePort { get; init; }
    public int PlayerCount { get; init; }
    public int MaxPlayers { get; init; }
    public bool PasswordProtected { get; init; }
    public string Gamemode { get; init; } = "";
    public int ProtocolVersion { get; init; }
    public int PingMs { get; init; }
    public string Source { get; init; } = "";
    public string Version { get; init; } = "";
    public string Description { get; init; } = "";
    public string Website { get; init; } = "";
    public string Language { get; init; } = "";
    public string Country { get; init; } = "";
    public bool UseP2P { get; init; }
    public bool UseZeroTier { get; init; }
    public string PublicKeyModulus { get; init; } = "";
    public string PublicKeyExponent { get; init; } = "";
    public DateTime LastSeenUtc { get; init; } = DateTime.UtcNow;

    public string Address => Host.Contains(':') ? $"[{Host}]:{GamePort}" : $"{Host}:{GamePort}";
    public bool IsCurrent => ProtocolVersion == ServerBrowserDiscovery.CurrentProtocolVersion;
}

/// <summary>Tarama sırasında ilerleme bilgisi.</summary>
public sealed record ServerScanProgress(int Sent, int Total, int Responses, string Message);

/// <summary>Tarama sonucu.</summary>
public sealed class ServerScanResult
{
    public List<DiscoveredServer> Servers { get; } = new();
    public int Queried { get; set; }
    public int Responded { get; set; }
    public string? MasterUrlUsed { get; set; }
    public List<string> Errors { get; } = new();
}

/// <summary>Master listesindeki veya elle girilen bir sunucu uç noktası.</summary>
public sealed record ServerEndpoint(string Host, int Port, string Source);

/// <summary>
/// RageCoop'un oyun içi sunucu tarayıcısıyla aynı protokolü kullanır:
/// master listesinden IP:port alır, Lidgren discovery paketi gönderir ve
/// sunucunun adı, oyuncu sayısı, modu ve protokol sürümünü okur.
/// </summary>
public static class ServerBrowserDiscovery
{
    public const int CurrentProtocolVersion = 9;
    public const string DefaultMasterUrl = "https://masterserver.ragecoop.com/";
    public const string BackupMasterUrl = "";

    private const int MaxMasterBytes = 2 * 1024 * 1024;
    private const int MaxEndpoints = 2000;

    public static string VersionText(int version) => version switch
    {
        0 => T("bilinmiyor"),
        1 => "0.6",
        2 => "0.6.1",
        3 => "0.7",
        4 => "0.8.1",
        5 => "0.9",
        6 => "0.9.1",
        7 => "0.9.2",
        8 => "0.9.3",
        9 => "RageCoop",
        _ => $"proto {version}"
    };

    public static string VersionState(int version) => version switch
    {
        0 => T("eski / sürüm yok"),
        < CurrentProtocolVersion => T("eski"),
        > CurrentProtocolVersion => T("daha yeni"),
        _ => T("güncel")
    };

    /// <summary>Liste sütununda kısa durum metni.</summary>
    public static string VersionShortState(int version) => version switch
    {
        0 => T("bilinmiyor"),
        < CurrentProtocolVersion => T("eski"),
        > CurrentProtocolVersion => T("daha yeni"),
        _ => T("güncel")
    };

    public static bool TryParseEndpoint(string text, out string host, out int port)
    {
        host = "";
        port = 0;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;

        // [::1]:4499
        if (text.StartsWith('['))
        {
            int close = text.IndexOf(']');
            if (close <= 1 || close + 1 >= text.Length || text[close + 1] != ':') return false;
            host = text[1..close];
            return int.TryParse(text[(close + 2)..], out port) && port is > 0 and <= 65535;
        }

        int colon = text.LastIndexOf(':');
        if (colon <= 0 || colon == text.Length - 1) return false;
        host = text[..colon].Trim();
        return host.Length > 0 &&
               int.TryParse(text[(colon + 1)..].Trim(), out port) &&
               port is > 0 and <= 65535;
    }

    /// <summary>RageCoop genel master listesini (masterserver.ragecoop.com) indirir.</summary>
    public static async Task<(List<DiscoveredServer> Servers, string? UsedUrl, List<string> Errors)> FetchMasterAsync(
        string? masterUrl, CancellationToken ct)
    {
        var errors = new List<string>();
        var urls = new List<string>();
        foreach (var part in (masterUrl ?? "").Split(new[] { ';', '\r', '\n' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!urls.Contains(part, StringComparer.OrdinalIgnoreCase)) urls.Add(part);
        }
        if (urls.Count == 0) urls.Add(DefaultMasterUrl);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RageCoop-Remake-ServerBrowser/3.0");

        foreach (var raw in urls)
        {
            ct.ThrowIfCancellationRequested();
            var url = raw.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;

            var candidates = new List<string> { url };
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                candidates.Add("http://" + url["https://".Length..]);

            foreach (var candidate in candidates)
            {
                try
                {
                    using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    requestCts.CancelAfter(TimeSpan.FromSeconds(8));

                    using var resp = await http.GetAsync(candidate, HttpCompletionOption.ResponseHeadersRead, requestCts.Token);
                    if (!resp.IsSuccessStatusCode)
                        throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");

                    await using var stream = await resp.Content.ReadAsStreamAsync(requestCts.Token);
                    using var ms = new MemoryStream();
                    var buffer = new byte[32 * 1024];
                    int read;
                    while ((read = await stream.ReadAsync(buffer, requestCts.Token)) > 0)
                    {
                        if (ms.Length + read > MaxMasterBytes)
                            throw new InvalidDataException(T("Master listesi beklenenden büyük."));
                        ms.Write(buffer, 0, read);
                    }

                    var servers = ParseRageCoopMaster(Encoding.UTF8.GetString(ms.ToArray()), out var parseError);
                    if (servers.Count == 0)
                        throw new InvalidDataException(parseError ?? T("Master listesi boş."));

                    if (!string.Equals(candidate, url, StringComparison.OrdinalIgnoreCase))
                        errors.Add($"{url}: TLS hatası; {candidate} kullanıldı.");

                    return (servers, candidate, errors);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add($"{candidate}: {ex.Message}");
                }
            }
        }

        return (new List<DiscoveredServer>(), null, errors);
    }

    /// <summary>RageCoop master listesi JSON'unu DiscoveredServer listesine çevirir.</summary>
    private static List<DiscoveredServer> ParseRageCoopMaster(string body, out string? error)
    {
        error = null;
        var list = new List<DiscoveredServer>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            JsonElement array;
            if (root.ValueKind == JsonValueKind.Array)
            {
                array = root;
            }
            else if (root.ValueKind == JsonValueKind.Object &&
                     (root.TryGetProperty("list", out array) || root.TryGetProperty("servers", out array)))
            {
            }
            else
            {
                error = T("Master listesi tanınmayan bir JSON biçiminde.");
                return list;
            }

            if (array.ValueKind != JsonValueKind.Array)
            {
                error = T("Master listesi bir dizi değil.");
                return list;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var host = GetStringFlex(item, "address") ?? GetStringFlex(item, "ip") ?? GetStringFlex(item, "host");
                var port = GetIntFlex(item, "port");
                if (string.IsNullOrWhiteSpace(host) || port is <= 0 or > 65535) continue;
                host = host.Trim();
                if (!seen.Add(host + ":" + port)) continue;

                var name = GetStringFlex(item, "name")?.Trim();
                var mode = GetStringFlex(item, "gameMode")?.Trim();
                list.Add(new DiscoveredServer
                {
                    Name = string.IsNullOrWhiteSpace(name) ? $"{host}:{port}" : name,
                    Host = host,
                    GamePort = port,
                    PlayerCount = Math.Max(0, GetIntFlex(item, "players")),
                    MaxPlayers = Math.Max(0, GetIntFlex(item, "maxPlayers")),
                    PasswordProtected = false,
                    Gamemode = string.IsNullOrWhiteSpace(mode) ? "FreeRoam" : mode,
                    ProtocolVersion = CurrentProtocolVersion,
                    PingMs = 0,
                    Source = T("RageCoop Master"),
                    Version = GetStringFlex(item, "version") ?? "",
                    Description = GetStringFlex(item, "description") ?? "",
                    Website = GetStringFlex(item, "website") ?? "",
                    Language = GetStringFlex(item, "language") ?? "",
                    Country = GetStringFlex(item, "country") ?? "",
                    UseP2P = GetBoolFlex(item, "useP2P"),
                    UseZeroTier = GetBoolFlex(item, "useZT") || GetBoolFlex(item, "useZeroTier"),
                    PublicKeyModulus = GetStringFlex(item, "publicKeyModulus") ?? "",
                    PublicKeyExponent = GetStringFlex(item, "publicKeyExponent") ?? "",
                    LastSeenUtc = DateTime.UtcNow
                });
            }

            if (list.Count == 0) error = T("Master listesi boş.");
        }
        catch (Exception ex)
        {
            error = T("Master listesi okunamadı: {0}", ex.Message);
        }

        list.Sort((x, y) =>
        {
            var c = y.PlayerCount.CompareTo(x.PlayerCount);
            return c != 0 ? c : string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
        });
        return list;
    }

    private static string? GetStringFlex(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static int GetIntFlex(JsonElement obj, string name) =>
        int.TryParse(GetStringFlex(obj, name), out var n) ? n : 0;

    private static bool GetBoolFlex(JsonElement obj, string name) =>
        string.Equals(GetStringFlex(obj, name), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// RageCoop master listesini alır ve sunucuları listeler. RageCoop sunucuları
    /// Lidgren discovery yanıtı vermez; tüm bilgiler master JSON'undan gelir.
    /// </summary>
    public static async Task<ServerScanResult> ScanAsync(
        string? masterUrl,
        IProgress<ServerScanProgress>? progress,
        Action<DiscoveredServer>? onServer,
        CancellationToken ct)
    {
        var result = new ServerScanResult();
        progress?.Report(new ServerScanProgress(0, 0, 0, T("RageCoop master listesi alınıyor...")));

        var master = await FetchMasterAsync(masterUrl, ct);
        result.MasterUrlUsed = master.UsedUrl;
        result.Errors.AddRange(master.Errors);

        foreach (var server in master.Servers)
        {
            ct.ThrowIfCancellationRequested();
            result.Servers.Add(server);
            onServer?.Invoke(server);
        }

        result.Queried = result.Servers.Count;
        result.Responded = result.Servers.Count;
        progress?.Report(new ServerScanProgress(result.Servers.Count, result.Servers.Count, result.Servers.Count,
            T("RageCoop master listesi: {0} sunucu", result.Servers.Count)));
        return result;
    }

    /// <summary>Yalnızca LAN yayını ile yerel sunucuları arar.</summary>
    public static Task<ServerScanResult> ScanLanAsync(
        IProgress<ServerScanProgress>? progress,
        Action<DiscoveredServer>? onServer,
        CancellationToken ct)
    {
        return DiscoverAsync(Array.Empty<ServerEndpoint>(), includeLan: true,
            timeoutMs: 2600, progress, onServer, ct);
    }

    /// <summary>
    /// Doğrudan bağlantı için sunucu bilgisini bulur: RageCoop master listesinde
    /// arar; yoksa adres bilgisiyle geçici bir kayıt döndürür.
    /// </summary>
    public static async Task<DiscoveredServer?> ProbeAsync(
        string host, int port, string source, CancellationToken ct)
    {
        var synthetic = new DiscoveredServer
        {
            Name = $"{host}:{port}",
            Host = host,
            GamePort = port,
            ProtocolVersion = CurrentProtocolVersion,
            Source = source
        };

        bool isPrivate = TryResolve(host, out var ip) && IsPrivateAddress(ip);
        if (isPrivate) return synthetic;

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(3));
            var master = await FetchMasterAsync(null, linked.Token);
            var match = master.Servers.FirstOrDefault(x =>
                string.Equals(x.Host, host, StringComparison.OrdinalIgnoreCase) && x.GamePort == port);
            if (match != null) return match with { Source = source };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }

        return synthetic;
    }

    private static async Task<ServerScanResult> DiscoverAsync(
        IReadOnlyList<ServerEndpoint> endpoints,
        bool includeLan,
        int timeoutMs,
        IProgress<ServerScanProgress>? progress,
        Action<DiscoveredServer>? onServer,
        CancellationToken ct)
    {
        var result = new ServerScanResult();
        var seen = new ConcurrentDictionary<string, DiscoveredServer>(StringComparer.OrdinalIgnoreCase);
        var requestTimes = new ConcurrentDictionary<IPEndPoint, DateTime>();
        var sourceByEndpoint = new ConcurrentDictionary<IPEndPoint, string>();
        var endpointList = new List<IPEndPoint>();
        var endpointKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in endpoints)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryResolve(e.Host, out var ip)) continue;
            var ep = new IPEndPoint(ip, e.Port);
            var key = ep.Address + ":" + ep.Port;
            if (!endpointKeys.Add(key)) continue;
            endpointList.Add(ep);
            sourceByEndpoint[ep] = e.Source;
            if (endpointList.Count >= MaxEndpoints) break;
        }

        var config = new NetPeerConfiguration("GTAVOnlineRaces")
        {
            Port = GetFreeUdpPort(),
            ReceiveBufferSize = 1024 * 1024
        };
        config.EnableMessageType(NetIncomingMessageType.DiscoveryResponse);

        var client = new NetClient(config);
        try
        {
            client.Start();
            var startDeadline = DateTime.UtcNow.AddSeconds(2);
            while (client.Status != NetPeerStatus.Running && DateTime.UtcNow < startDeadline)
                await Task.Delay(20, ct);

            using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var receiveTask = Task.Run(async () =>
            {
                try
                {
                    while (!receiveCts.IsCancellationRequested)
                    {
                        NetIncomingMessage? msg;
                        while ((msg = client.ReadMessage()) != null)
                        {
                            if (msg.MessageType != NetIncomingMessageType.DiscoveryResponse) continue;
                            try
                            {
                                int packetType = msg.ReadInt32();
                                int length = msg.ReadInt32();
                                if (packetType != 7 || length <= 0 || length > 256 * 1024) continue;
                                var bytes = msg.ReadBytes(length);
                                if (bytes == null) continue;

                                var payload = ParseDiscoveryPayload(bytes);
                                if (payload == null) continue;

                                var sender = msg.SenderEndPoint;
                                var gamePort = payload.Port > 0 ? payload.Port : sender.Port;
                                var key = sender.Address + ":" + gamePort;
                                var ping = 0;
                                if (requestTimes.TryGetValue(sender, out var sentAt))
                                    ping = (int)Math.Clamp((DateTime.UtcNow - sentAt).TotalMilliseconds, 0, 9999);

                                var source = sourceByEndpoint.TryGetValue(sender, out var s)
                                    ? s
                                    : IsPrivateAddress(sender.Address) ? T("LAN") : T("Keşif");

                                var server = new DiscoveredServer
                                {
                                    Name = string.IsNullOrWhiteSpace(payload.ServerName)
                                        ? $"{sender.Address}:{gamePort}"
                                        : payload.ServerName.Trim(),
                                    Host = sender.Address.ToString(),
                                    GamePort = gamePort,
                                    PlayerCount = Math.Max(0, payload.PlayerCount),
                                    MaxPlayers = Math.Max(0, payload.MaxPlayers),
                                    PasswordProtected = payload.PasswordProtected,
                                    Gamemode = string.IsNullOrWhiteSpace(payload.Gamemode) ? "none" : payload.Gamemode.Trim(),
                                    ProtocolVersion = payload.Version,
                                    PingMs = ping,
                                    Source = source,
                                    LastSeenUtc = DateTime.UtcNow
                                };

                                seen[key] = server;
                                onServer?.Invoke(server);
                                progress?.Report(new ServerScanProgress(
                                    endpointList.Count, endpointList.Count, seen.Count,
                                    T("Yanıt veren sunucu: {0}", server.Name)));
                            }
                            catch
                            {
                                // Bozuk/eksik discovery paketi tüm taramayı bozmasın.
                            }
                        }

                        await Task.Delay(15, receiveCts.Token);
                    }
                }
                catch (OperationCanceledException) { }
            }, receiveCts.Token);

            int sent = 0;
            try
            {
                foreach (var ep in endpointList)
                {
                    ct.ThrowIfCancellationRequested();
                    requestTimes[ep] = DateTime.UtcNow;
                    try { client.DiscoverKnownPeer(ep); }
                    catch { continue; }
                    sent++;
                    if (sent % 64 == 0)
                    {
                        progress?.Report(new ServerScanProgress(sent, endpointList.Count, seen.Count,
                            T("Sunucular sorgulanıyor... {0}/{1}", sent, endpointList.Count)));
                        await Task.Delay(20, ct);
                    }
                }

                if (includeLan)
                {
                    foreach (var lanPort in LanPorts())
                    {
                        try { client.DiscoverLocalPeers(lanPort); }
                        catch { }
                    }
                }

                result.Queried = sent;
                progress?.Report(new ServerScanProgress(sent, endpointList.Count, seen.Count,
                    T("Yanıtlar bekleniyor... ({0} sunucu sorgulandı)", sent)));

                await Task.Delay(timeoutMs, ct);
            }
            finally
            {
                receiveCts.Cancel();
                try { await receiveTask; } catch { }
            }

            result.Servers.AddRange(seen.Values
                .OrderByDescending(s => s.PlayerCount)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
            result.Responded = seen.Count;
            return result;
        }
        finally
        {
            try { client.Shutdown("server browser scan finished"); } catch { }
        }
    }

    private static bool TryResolve(string host, out IPAddress address)
    {
        address = IPAddress.None;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var parsed))
        {
            address = parsed;
            return true;
        }

        try
        {
            var addresses = Dns.GetHostAddresses(host);
            var first = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                        ?? addresses.FirstOrDefault();
            if (first == null) return false;
            address = first;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int GetFreeUdpPort()
    {
        using var udp = new UdpClient(0);
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    /// <summary>
    /// LAN yayını yapılan portlar: varsayılanlar + kullanıcının kendi sunucusunun
    /// ve kayıtlı sunucuların oyun portları. Böylece 4535 gibi özel port kullanan
    /// sunucular da yerel ağda bulunabiliyor (eskiden yalnızca 4499/4498/44499
    /// deneniyordu).
    /// </summary>
    private static IEnumerable<int> LanPorts()
    {
        var ports = new SortedSet<int> { 4499, 4498, 44499 };

        try
        {
            ports.Add(RageCoop.Sync.MyServerSettings.Load(AppEnv.DataFolder).GamePort);
        }
        catch
        {
            // Ayarlar okunamazsa varsayılan portlar yeterli.
        }

        try
        {
            foreach (var server in AppEnv.Settings.Servers)
            {
                if (server.GamePort is > 0 and <= 65535) ports.Add(server.GamePort);
            }
        }
        catch
        {
            // Kayıtlı sunucu listesi okunamazsa sorun değil.
        }

        return ports.Where(port => port is > 0 and <= 65535);
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 ||
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254);
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal ||
                   address.ToString().StartsWith("fc", StringComparison.OrdinalIgnoreCase) ||
                   address.ToString().StartsWith("fd", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static List<ServerEndpoint> ParseMasterBody(string body, out string? error)
    {
        error = null;
        var list = new List<ServerEndpoint>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            JsonElement array;
            if (root.ValueKind == JsonValueKind.Array)
                array = root;
            else if (root.ValueKind == JsonValueKind.Object &&
                     (root.TryGetProperty("list", out array) ||
                      root.TryGetProperty("servers", out array)))
            {
                // array atandı
            }
            else
            {
                error = T("Master listesi tanınmayan bir JSON biçiminde.");
                return list;
            }

            if (array.ValueKind != JsonValueKind.Array)
            {
                error = T("Master listesi bir dizi değil.");
                return list;
            }

            foreach (var item in array.EnumerateArray())
            {
                string? text = null;
                if (item.ValueKind == JsonValueKind.String)
                {
                    text = item.GetString();
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var host = GetString(item, "address") ?? GetString(item, "ip") ?? GetString(item, "host");
                    var port = GetInt(item, "port");
                    if (!string.IsNullOrWhiteSpace(host) && port is > 0 and <= 65535)
                        text = host + ":" + port;
                }

                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!TryParseEndpoint(text, out var hostName, out var portNumber)) continue;
                if (list.Any(x => string.Equals(x.Host, hostName, StringComparison.OrdinalIgnoreCase) &&
                                  x.Port == portNumber)) continue;
                list.Add(new ServerEndpoint(hostName, portNumber, T("Master listesi")));
                if (list.Count >= MaxEndpoints) break;
            }
        }
        catch (Exception ex)
        {
            error = T("Master listesi okunamadı: {0}", ex.Message);
        }
        return list;
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int GetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;

    private sealed class DiscoveryPayload
    {
        public string ServerName { get; set; } = "";
        public int MaxPlayers { get; set; }
        public int PlayerCount { get; set; }
        public bool PasswordProtected { get; set; }
        public int Port { get; set; }
        public string Gamemode { get; set; } = "";
        public int Version { get; set; }
    }

    /// <summary>
    /// RageCoop DiscoveryResponse protobuf'unu bağımlılık olmadan okur.
    /// Alanlar: 1 ad, 2 max, 3 oyuncu, 4 şifre, 5 port, 6 mod, 7 protokol.
    /// </summary>
    private static DiscoveryPayload? ParseDiscoveryPayload(byte[] data)
    {
        try
        {
            var payload = new DiscoveryPayload();
            int pos = 0;
            while (pos < data.Length)
            {
                int key = ReadVarint(data, ref pos);
                int field = key >> 3;
                int wire = key & 7;
                switch (field)
                {
                    case 1 when wire == 2:
                        payload.ServerName = ReadString(data, ref pos);
                        break;
                    case 2 when wire == 0:
                        payload.MaxPlayers = ReadVarint(data, ref pos);
                        break;
                    case 3 when wire == 0:
                        payload.PlayerCount = ReadVarint(data, ref pos);
                        break;
                    case 4 when wire == 0:
                        payload.PasswordProtected = ReadVarint(data, ref pos) != 0;
                        break;
                    case 5 when wire == 0:
                        payload.Port = ReadVarint(data, ref pos);
                        break;
                    case 6 when wire == 2:
                        payload.Gamemode = ReadString(data, ref pos);
                        break;
                    case 7 when wire == 0:
                        payload.Version = ReadVarint(data, ref pos);
                        break;
                    default:
                        SkipField(data, ref pos, wire);
                        break;
                }
            }
            return payload;
        }
        catch
        {
            return null;
        }
    }

    private static int ReadVarint(byte[] data, ref int pos)
    {
        int value = 0;
        int shift = 0;
        while (pos < data.Length)
        {
            byte b = data[pos++];
            value |= (b & 0x7f) << shift;
            if ((b & 0x80) == 0) return value;
            shift += 7;
            if (shift > 35) break;
        }
        throw new InvalidDataException("Geçersiz protobuf varint.");
    }

    private static string ReadString(byte[] data, ref int pos)
    {
        int len = ReadVarint(data, ref pos);
        if (len < 0 || pos + len > data.Length) throw new InvalidDataException("Geçersiz protobuf metni.");
        var text = Encoding.UTF8.GetString(data, pos, len);
        pos += len;
        return text;
    }

    private static void SkipField(byte[] data, ref int pos, int wire)
    {
        switch (wire)
        {
            case 0:
                ReadVarint(data, ref pos);
                break;
            case 1:
                pos += 8;
                break;
            case 2:
                pos += ReadVarint(data, ref pos);
                break;
            case 5:
                pos += 4;
                break;
            default:
                throw new InvalidDataException("Geçersiz protobuf alanı.");
        }
        if (pos > data.Length) throw new InvalidDataException("Protobuf alanı taşdı.");
    }
}
