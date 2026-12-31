using System.Text;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace RageCoop.Sync;

/// <summary>
/// RageCoop.Server.Settings (Settings.xml) ile aynı alan adlarını taşır.
/// Sunucu bu dosyayı kendi XmlSerializer'ı ile okur; adlar birebir aynı olmalıdır.
/// </summary>
[XmlRoot("Settings")]
public sealed class RageCoopServerSettings
{
    public int Port { get; set; } = 4499;
    public int MaxPlayers { get; set; } = 32;
    public int MaxLatency { get; set; } = 500;
    public string Name { get; set; } = "RageCoop server";
    public string Website { get; set; } = "https://ragecoop.com/";
    public string Description { get; set; } = "RageCoop Remake server";
    public string GameMode { get; set; } = "FreeRoam";
    public string Language { get; set; } = "Turkish";
    public string WelcomeMessage { get; set; } = "Welcome!";
    public bool AnnounceSelf { get; set; }
    public string MasterServer { get; set; } = "https://masterserver.ragecoop.com/";
    public string AnnouncedAddress { get; set; } = "";
    public int LogLevel { get; set; } = 2;
    public float NpcStreamingDistance { get; set; } = 500;
    public float PlayerStreamingDistance { get; set; } = -1;
    public bool WeatherTimeSync { get; set; } = true;
    public string AllowedUsernameChars { get; set; } = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz1234567890-_";
    public bool UseP2P { get; set; }
    public bool UseZeroTier { get; set; }
    public bool UseVoice { get; set; } = true;
    public string ZeroTierNetworkID { get; set; } = "8056c2e21c000001";
    public bool AutoUpdate { get; set; }
    public bool KickGodMode { get; set; }
    public bool KickSpamming { get; set; } = true;
    public int SpamLimit { get; set; } = 100;

    public static RageCoopServerSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new RageCoopServerSettings();
            using var stream = File.OpenRead(path);
            return (RageCoopServerSettings?)new XmlSerializer(typeof(RageCoopServerSettings)).Deserialize(stream)
                   ?? new RageCoopServerSettings();
        }
        catch
        {
            return new RageCoopServerSettings();
        }
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var ser = new XmlSerializer(typeof(RageCoopServerSettings));
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        ser.Serialize(writer, this);
    }
}

/// <summary>
/// RageCoop.Client'in okuduğu istemci ayar dosyasını (scripts\RageCoop\Data\
/// RageCoop.Client.Settings.xml) yazar. RageCoop menüsü F9 ile açılır; kayıtlı
/// sunucu adresi menüdeki "Connect" için hazır gelir.
/// </summary>
public static class RageCoopClient
{
    public static string ClientDir(string gameFolder) =>
        Path.Combine(gameFolder, "scripts", "RageCoop");

    public static string SettingsPath(string gameFolder) =>
        Path.Combine(ClientDir(gameFolder), "Data", "RageCoop.Client.Settings.xml");

    public static bool IsInstalled(string gameFolder) =>
        File.Exists(Path.Combine(ClientDir(gameFolder), "RageCoop.Client.dll"));

    public static void WriteSettings(
        string gameFolder, string username, string password, string host, int port,
        bool voice = true, Action<string>? log = null)
    {
        var address = $"{host}:{port}";
        Modify(gameFolder,
            root =>
            {
                Set(root, "Username", username);
                Set(root, "Password", password ?? "");
                Set(root, "LastServerAddress", address);
                Set(root, "Voice", voice ? "true" : "false");
                Set(root, "MasterServer", "https://masterserver.ragecoop.com/");
            },
            log,
            $"RageCoop istemci ayarları yazıldı: {address} (oyunda F9 > Connect).");
    }

    public static void SetUsername(string gameFolder, string username, Action<string>? log = null)
    {
        Modify(gameFolder, root => Set(root, "Username", username), log,
            $"Oyuncu adı RageCoop istemci ayarlarına yazıldı: {username}");
    }

    public static void ClearLastServer(string gameFolder, Action<string>? log = null)
    {
        if (!File.Exists(SettingsPath(gameFolder))) return;
        Modify(gameFolder, root => Set(root, "LastServerAddress", ""), log,
            "RageCoop kayıtlı sunucu adresi temizlendi.");
    }

    private static void Modify(string gameFolder, Action<XElement> change, Action<string>? log, string okMessage)
    {
        var path = SettingsPath(gameFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        XDocument doc;
        try
        {
            doc = File.Exists(path) ? XDocument.Load(path) : new XDocument(new XElement("Settings"));
        }
        catch
        {
            doc = new XDocument(new XElement("Settings"));
        }

        if (doc.Root == null || doc.Root.Name.LocalName != "Settings")
            doc = new XDocument(new XElement("Settings"));

        change(doc.Root!);
        var tmp = path + ".tmp";
        doc.Save(tmp);
        File.Move(tmp, path, overwrite: true);
        log?.Invoke(okMessage);
    }

    private static void Set(XElement root, string name, string value)
    {
        var element = root.Element(name);
        if (element == null)
        {
            element = new XElement(name);
            root.Add(element);
        }
        element.Value = value;
    }
}
