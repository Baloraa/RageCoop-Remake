namespace RageCoop.Sync;

/// <summary>
/// Eski GTACoOp tabanlı ClientSettings.xml düzenleyicisinin RageCoop karşılığı.
/// RageCoop istemcisi ayarları scripts\RageCoop\Data\RageCoop.Client.Settings.xml
/// dosyasından okur (Username, Password, LastServerAddress, Voice...).
/// Çağıranların imzası değişmeden çalışır.
/// </summary>
public static class ClientSettingsEditor
{
    public static string SettingsPath(string gameFolder) =>
        RageCoopClient.SettingsPath(gameFolder);

    /// <summary>
    /// "Bağlan ve Oyna": RageCoop istemci ayarlarına oyuncu adı, şifre, sunucu
    /// adresi ve sesli sohbet tercihini yazar. autoConnect açıksa oyundaki
    /// RageCoop.Remake.Client scriptinin okuyacağı otomatik bağlanma isteğini
    /// de bırakır; oyun açılınca sunucuya kendiliğinden girilir.
    /// </summary>
    public static void Apply(
        string gameFolder, string username, string host, int port,
        string password, bool autoConnect, bool lowDesync = false,
        string? fallbackHost = null, int fallbackPort = 0,
        Action<string>? log = null, bool voice = true,
        string? publicKeyModulus = null, string? publicKeyExponent = null,
        string? serverVersion = null)
    {
        RageCoopClient.WriteSettings(gameFolder, username, password, host, port, voice, log);
        if (autoConnect)
        {
            RageCoopClient.WriteAutoConnectRequest(gameFolder, username, password, host, port,
                publicKeyModulus, publicKeyExponent, serverVersion, log);
        }
        else
        {
            RageCoopClient.ClearAutoConnectRequest(gameFolder);
        }

        if (lowDesync)
            log?.Invoke("Not: RageCoop kendi senkronizasyonunu kullanır; düşük gecikme profili uygulanmaz.");
    }

    /// <summary>RageCoop'ta karşılığı yok; uyumluluk için boş bırakılır.</summary>
    public static void SetLowDesyncProfile(string gameFolder, bool enabled, Action<string>? log = null)
    {
    }

    public static void SetUsername(string gameFolder, string username, Action<string>? log = null)
    {
        RageCoopClient.SetUsername(gameFolder, username, log);
    }

    /// <summary>Kayıtlı sunucu adresini ve bekleyen otomatik bağlanma isteğini temizler.</summary>
    public static void DisableAutoConnect(string gameFolder, Action<string>? log = null)
    {
        RageCoopClient.ClearLastServer(gameFolder, log);
    }
}
