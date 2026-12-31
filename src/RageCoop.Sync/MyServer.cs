using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace RageCoop.Sync;

/// <summary>Kendi sunucumuzun ayarları.</summary>
public sealed class MyServerSettings
{
    public string ServerName { get; set; } = "RageCoop Sunucum";
    public int GamePort { get; set; } = 4499;
    public int SyncPort { get; set; } = 4599;
    public int MaxClients { get; set; } = 16;
    public string Password { get; set; } = "";
    public string Motd { get; set; } = "RageCoop Remake sunucusuna hos geldiniz!";
    public string GamemodeName { get; set; } = "none";
    public string SyncToken { get; set; } = "";

    /// <summary>
    /// Sunucu modu (VDS): sunucu, launcher kapandıktan sonra da çalışmaya devam
    /// eder. İsteğe bağlıdır ve varsayılan olarak kapalıdır.
    /// </summary>
    public bool ServerMode { get; set; }

    /// <summary>Sunucu modunda süreç başına RAM sınırı (MB). 0 = sınırsız.</summary>
    public int ServerModeRamMb { get; set; } = 2048;

    /// <summary>Windows açılışında sunucu modunu otomatik başlat.</summary>
    public bool ServerModeAutostart { get; set; }

    /// <summary>
    /// Sunucunun varsayılan saat ayarı: "off" (oyun saati), "realtime"
    /// (bilgisayar saati) veya "fixed" (TimeHour). İstemcilere manifest
    /// üzerinden iletilir.
    /// </summary>
    public string TimeMode { get; set; } = "off";

    /// <summary>"fixed" modunda kullanılacak saat (0-23).</summary>
    public int TimeHour { get; set; } = 12;

    /// <summary>
    /// Sunucunun hava durumu kilidi: "dynamic" (varsayılan) veya oyunun hava
    /// adı ("EXTRASUNNY", "RAIN", "THUNDER", ...). Boyunca tüm istemcilere
    /// manifest ile bildirilir.
    /// </summary>
    public string Weather { get; set; } = "dynamic";

    /// <summary>
    /// İsteğe bağlı kısa katılım kodu (ör. "Gel.com"). Boşsa kısa kod yayını kapalıdır.
    /// Uzun GTC1 kodu bu ayardan bağımsız olarak çalışır.
    /// </summary>
    public string ShortCode { get; set; } = "";

    /// <summary>Sunucuyu RageCoop genel master listesinde (masterserver.ragecoop.com) göster.</summary>
    public bool AnnounceSelf { get; set; }

    /// <summary>Sunucuda oyun içi sesli sohbet (RageCoop UseVoice).</summary>
    public bool VoiceChat { get; set; } = true;

    /// <summary>
    /// Otomatik relay için kullanılacak sunucu. "host" veya "host:port"
    /// biçiminde olabilir; boşsa varsayılan olarak bore.pub kullanılır.
    /// Özel bir sunucu girildiğinde launcher sessizce bore.pub'a dönmez.
    /// </summary>
    public string RelayServer { get; set; } = "bore.pub";

    /// <summary>
    /// Tek tek devre dışı bırakılan modlar. Anahtar biçimi: "Tür:Id"
    /// (ör. "DlcPack:araclarim", "RootPlugin:Plugin.dll").
    /// </summary>
    public List<string> DisabledMods { get; set; } = new();

    public static string SettingsPath(string dataFolder) =>
        Path.Combine(dataFolder, "myServer.json");

    public static MyServerSettings Load(string dataFolder)
    {
        var settings = SyncJson.Load<MyServerSettings>(SettingsPath(dataFolder)) ?? new MyServerSettings();
        settings.DisabledMods ??= new();
        return settings;
    }

    public void Save(string dataFolder) => SyncJson.Save(SettingsPath(dataFolder), this);
}

/// <summary>
/// "Sunucum": RageCoop sunucu süreci + senkronizasyon (SyncServer) sürecini yönetir.
/// </summary>
public sealed class MyServer : IDisposable
{
    // Eski köprü eklentisi artık dağıtılmıyor; liste süzgeçleri bu adı tanımaya devam eder.
    public const string BundledBridgePlugin = "RageCoop.Remake.Plugin.dll";

    private readonly string _serverDir;
    private Process? _gameServer;
    private Process? _syncServer;
    private readonly Action<string> _log;

    /// <summary>
    /// Sunucu modunda süreçlerin RAM sınırı. Null ise sınırsız çalışır
    /// (launcher'dan doğrudan başlatma).
    /// </summary>
    public MemoryJob? Budget { get; set; }

    public MyServer(string serverDir, Action<string>? log = null)
    {
        _serverDir = serverDir;
        _log = log ?? (_ => { });
    }

    public string ServerDir => _serverDir;
    public string AddonsDir => Path.Combine(_serverDir, "Addons");
    public string PluginsDir => Path.Combine(_serverDir, "Plugins");
    public string ConfigDir => Path.Combine(_serverDir, "Configuration");
    public string ConfigPath => Path.Combine(ConfigDir, "serverSettings.xml");
    public string RageCoopSettingsPath => Path.Combine(_serverDir, "Settings.xml");
    public string GameServerExe => Path.Combine(_serverDir, "RageCoop.Server.exe");
    public bool IsGameServerRunning => _gameServer is { HasExited: false };
    public bool IsSyncServerRunning => _syncServer is { HasExited: false };

    /// <summary>Çalışan sunucu süreçlerinin kimlikleri (0 = çalışmıyor).</summary>
    public int GameServerPid => _gameServer is { HasExited: false } game ? game.Id : 0;
    public int SyncServerPid => _syncServer is { HasExited: false } sync ? sync.Id : 0;

    /// <summary>Sunucu süreçlerinin anlık bellek kullanımı (MB).</summary>
    public long GameServerRamMb => WorkingSetMb(_gameServer);
    public long SyncServerRamMb => WorkingSetMb(_syncServer);

    private static long WorkingSetMb(Process? process)
    {
        try
        {
            return process is { HasExited: false } ? process.WorkingSet64 / (1024 * 1024) : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Bellek sınırına yaklaşan süreçlerin çalışma kümesini boşaltır.</summary>
    public void TrimIfNeeded()
    {
        if (Budget is not { IsActive: true } budget) return;
        var threshold = budget.LimitMb * 0.75;
        if (threshold <= 0) return;

        if (GameServerRamMb > threshold && _gameServer != null) MemoryJob.Trim(_gameServer);
        if (SyncServerRamMb > threshold && _syncServer != null) MemoryJob.Trim(_syncServer);
    }

    /// <summary>Sunucu klasörünü hazırlar (şablon kopyalama + klasörler).</summary>
    public void EnsureLayout()
    {
        if (!Directory.Exists(Distribution.ServerTemplate))
            throw new SyncException(
                $"Sunucu şablonu bulunamadı: {Distribution.ServerTemplate}\n" +
                "Dağıtım klasörünün uygulamayla birlikte geldiğinden emin olun.");

        if (!File.Exists(GameServerExe))
        {
            _log("Sunucu dosyaları hazırlanıyor (şablondan kopyalanıyor)...");
            CopyTree(Distribution.ServerTemplate, _serverDir);
            _log("Sunucu dosyaları hazır.");
        }
        else
        {
            // Klasör yarım kalmış olabilir (kesilen kopyalama, elle silinen dosya,
            // başka bir sürümün artığı). Eksik şablon dosyaları tamamlanır; var
            // olan dosyalara dokunulmaz. Bu olmadan RageCoop.Server,
            // runtimeconfig.json olmadığı için hiç açılmıyordu.
            var repaired = RestoreMissing(Distribution.ServerTemplate, _serverDir);
            if (repaired > 0)
                _log($"Sunucu dosyaları tamamlandı ({repaired} eksik dosya kopyalandı).");
        }

        Directory.CreateDirectory(AddonsDir);
        ServerScanner.EnsureLayout(AddonsDir);
        Directory.CreateDirectory(PluginsDir);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(Path.Combine(_serverDir, "Resources", "Client"));
        Directory.CreateDirectory(Path.Combine(_serverDir, "Resources", "Server"));
    }

    /// <summary>Sunucu kimliğini okur/oluşturur (Addons\.ragecoop-server.json).</summary>
    public (string ServerId, string ServerName) GetOrCreateIdentity(string desiredName)
    {
        var path = Path.Combine(AddonsDir, ".ragecoop-server.json");
        var doc = SyncJson.Load<Dictionary<string, string>>(path) ?? new();
        if (!doc.TryGetValue("serverId", out var id) || string.IsNullOrEmpty(id))
        {
            id = "srv_" + Guid.NewGuid().ToString("N")[..8];
            doc["serverId"] = id;
        }
        doc["serverName"] = desiredName;
        SyncJson.Save(path, doc);
        return (id, desiredName);
    }

    /// <summary>
    /// RageCoop sunucusunun okuduğu Settings.xml dosyasını yazar. Eski
    /// sunucuya ait Configuration\serverSettings.xml artık kullanılmaz.
    /// </summary>
    public void WriteSettings(MyServerSettings s)
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(_serverDir);

        var mode = s.GamemodeName?.Trim() ?? "";
        if (mode.Length == 0 || mode.Equals("none", StringComparison.OrdinalIgnoreCase))
            mode = "FreeRoam";

        var rs = new RageCoopServerSettings
        {
            Port = Math.Clamp(s.GamePort, 1, 65535),
            MaxPlayers = Math.Clamp(s.MaxClients, 1, 64),
            Name = string.IsNullOrWhiteSpace(s.ServerName) ? "RageCoop Sunucum" : s.ServerName.Trim(),
            Description = string.IsNullOrWhiteSpace(s.Motd) ? "RageCoop Remake sunucusu" : s.Motd.Trim(),
            WelcomeMessage = string.IsNullOrWhiteSpace(s.Motd) ? "Hoş geldiniz!" : s.Motd.Trim(),
            GameMode = mode,
            Language = "Turkish",
            Website = "https://ragecoop.com/",
            MasterServer = "https://masterserver.ragecoop.com/",
            AnnounceSelf = s.AnnounceSelf,
            WeatherTimeSync = !string.Equals(s.TimeMode, "off", StringComparison.OrdinalIgnoreCase) ||
                             !string.Equals(s.Weather, "dynamic", StringComparison.OrdinalIgnoreCase),
            UseVoice = s.VoiceChat,
            KickSpamming = true,
            LogLevel = 2,
            UseP2P = false,
            UseZeroTier = false
        };
        rs.Save(RageCoopSettingsPath);
        WriteWorldSettings(s);
        _log($"RageCoop sunucu ayarları yazıldı: {RageCoopSettingsPath} (port {rs.Port}, {rs.MaxPlayers} oyuncu)");
    }

    /// <summary>
    /// Sunucunun saat ayarını Configuration\ragecoop-world.json dosyasına yazar.
    /// SyncServer bu dosyayı manifeste ekler; istemci de manifestten alıp
    /// oyun saatini ayarlar. Ağ protokolü değişmez.
    /// </summary>
    public void WriteWorldSettings(MyServerSettings s)
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            SyncJson.Save(Path.Combine(ConfigDir, "ragecoop-world.json"), new WorldSettings
            {
                ServerName = s.ServerName,
                TimeMode = string.IsNullOrWhiteSpace(s.TimeMode) ? "off" : s.TimeMode,
                TimeHour = Math.Min(23, Math.Max(0, s.TimeHour)),
                Weather = string.IsNullOrWhiteSpace(s.Weather) ? "dynamic" : s.Weather,
                GeneratedUtc = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _log("Dünya ayarı yazılamadı: " + ex.Message);
        }
    }

    /// <summary>Oyun sunucusunu başlatır.</summary>
    public void StartGameServer()
    {
        if (IsGameServerRunning) return;
        EnsureLayout();

        var psi = new ProcessStartInfo(GameServerExe)
        {
            WorkingDirectory = _serverDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        _gameServer = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _gameServer.OutputDataReceived += (_, e) => { if (e.Data != null) _log("[Sunucu] " + e.Data); };
        _gameServer.ErrorDataReceived += (_, e) => { if (e.Data != null) _log("[Sunucu!] " + e.Data); };
        _gameServer.Exited += (_, _) => _log("[Sunucu] Süreç kapandı.");
        _gameServer.Start();
        _gameServer.BeginOutputReadLine();
        _gameServer.BeginErrorReadLine();
        AttachBudget(_gameServer, "Oyun sunucusu");
        _log($"Oyun sunucusu başlatıldı (PID {_gameServer.Id}).");
    }

    /// <summary>Senkronizasyon sunucusunu başlatır.</summary>
    public void StartSyncServer(MyServerSettings settings, string? settingsPath = null)
    {
        if (IsSyncServerRunning) return;

        var exe = Path.Combine(Distribution.SyncServer, "RageCoop.SyncServer.exe");
        if (!File.Exists(exe))
            throw new SyncException($"Senkronizasyon sunucusu bulunamadı: {exe}");

        var args = new StringBuilder();
        args.Append($"--port {settings.SyncPort}");
        args.Append($" --addons \"{AddonsDir}\"");
        args.Append($" --name \"{settings.ServerName}\"");
        if (!string.IsNullOrWhiteSpace(settingsPath))
            args.Append($" --settings \"{settingsPath}\"");
        if (!string.IsNullOrEmpty(settings.SyncToken))
            args.Append($" --token \"{settings.SyncToken}\"");

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
            Arguments = args.ToString()
        };

        _syncServer = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _syncServer.OutputDataReceived += (_, e) => { if (e.Data != null) _log("[Sync] " + e.Data); };
        _syncServer.ErrorDataReceived += (_, e) => { if (e.Data != null) _log("[Sync!] " + e.Data); };
        _syncServer.Exited += (_, _) => _log("[Sync] Süreç kapandı.");
        _syncServer.Start();
        _syncServer.BeginOutputReadLine();
        _syncServer.BeginErrorReadLine();
        AttachBudget(_syncServer, "Senkronizasyon sunucusu");
        _log($"Senkronizasyon sunucusu başlatıldı: http://0.0.0.0:{settings.SyncPort}/ (PID {_syncServer.Id})");
    }

    /// <summary>RAM sınırını sürece uygular ve sonucu günlüğe yazar.</summary>
    private void AttachBudget(Process process, string label)
    {
        if (Budget is not { IsActive: true } budget) return;

        _log(Budget.Assign(process)
            ? $"{label}: RAM sınırı uygulandı ({budget.LimitMb} MB)."
            : $"{label}: RAM sınırı uygulanamadı; süreç sınırsız bellekle çalışıyor.");
    }

    public void StopAll()
    {
        StopProcess(ref _syncServer, "Senkronizasyon sunucusu");
        StopProcess(ref _gameServer, "Oyun sunucusu");
        KillOrphans("RageCoop.SyncServer", "Senkronizasyon sunucusu");
        KillOrphans("RageCoop.Server", "Oyun sunucusu");
    }

    /// <summary>Önceki oturumdan kalan (referansı kaybolmuş) sunucu süreçlerini temizler.</summary>
    private void KillOrphans(string processName, string label)
    {
        Process[] leftovers;
        try
        {
            leftovers = Process.GetProcessesByName(processName);
        }
        catch
        {
            return;
        }

        foreach (var p in leftovers)
        {
            try
            {
                if (p.HasExited) continue;
                _log($"{label}: kalan süreç temizleniyor (PID {p.Id}).");
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
            catch (Exception ex)
            {
                _log($"{label}: kalan süreç kapatılamadı: {ex.Message}");
            }
            finally
            {
                p.Dispose();
            }
        }
    }

    private void StopProcess(ref Process? proc, string label)
    {
        if (proc is not { HasExited: false }) return;
        try
        {
            proc.Kill(entireProcessTree: true);
            proc.WaitForExit(5000);
            _log($"{label} durduruldu.");
        }
        catch (Exception ex)
        {
            _log($"{label} durdurulamadı: {ex.Message}");
        }
        finally
        {
            proc?.Dispose();
            proc = null;
        }
    }

    /// <summary>Şablonda olup sunucu klasöründe olmayan dosyaları kopyalar.</summary>
    private static int RestoreMissing(string source, string dest)
    {
        var copied = 0;

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(source, file));
            if (File.Exists(target)) continue;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: false);
                copied++;
            }
            catch
            {
                // Tek dosya kopyalanamazsa diğerleri yine denenir.
            }
        }

        return copied;
    }

    private static void CopyTree(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    public void Dispose() => StopAll();
}
