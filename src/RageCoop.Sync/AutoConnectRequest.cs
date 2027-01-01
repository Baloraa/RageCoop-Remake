#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RageCoop.Sync;

/// <summary>
/// Launcher'ın oyuna aktardığı otomatik bağlanma isteği. Dosya
/// <c>scripts\RageCoop\Data\RageCoop.Remake.AutoConnect.txt</c> içine yazılır;
/// <c>RageCoop.Remake.Client</c> scripti oyun açıldığında dosyayı bir kez okur
/// ve RageCoop bağlantısını kendiliğinden başlatır.
/// Biçim: her satır <c>anahtar=değer</c>; metin alanları Base64 (UTF-8).
/// Bu sınıf hem launcher (net8.0) hem de oyun scripti (net48) tarafından
/// derlenir; bu yüzden yalnızca temel .NET API'leri kullanılır.
/// </summary>
public sealed class AutoConnectRequest
{
    public const string FileName = "RageCoop.Remake.AutoConnect.txt";
    public const int FormatVersion = 2;
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(15);

    public string Address { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string PublicKeyModulus { get; set; } = "";
    public string PublicKeyExponent { get; set; } = "";

    /// <summary>
    /// Sunucunun RageCoop sürümü (ör. "1.5.4.7"). İstemci, sunucunun kabul
    /// ettiği sürüm damgasını gönderebilsin diye launcher tarafından doldurulur.
    /// </summary>
    public string ServerVersion { get; set; } = "";
    public DateTime ExpiresUtc { get; set; } = DateTime.UtcNow.Add(DefaultLifetime);

    public bool IsExpired => DateTime.UtcNow > ExpiresUtc;

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.Append("version=").Append(FormatVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("expires=").Append(new DateTimeOffset(ExpiresUtc.ToUniversalTime()).ToUnixTimeSeconds()
            .ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("address=").Append(Address ?? "").Append('\n');
        sb.Append("username=").Append(EncodeText(Username ?? "")).Append('\n');
        sb.Append("password=").Append(EncodeText(Password ?? "")).Append('\n');
        sb.Append("modulus=").Append(EncodeText(PublicKeyModulus ?? "")).Append('\n');
        sb.Append("exponent=").Append(EncodeText(PublicKeyExponent ?? "")).Append('\n');
        sb.Append("serverversion=").Append(EncodeText(ServerVersion ?? "")).Append('\n');
        return sb.ToString();
    }

    public static AutoConnectRequest Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim('\r', ' ', '\t');
            if (line.Length == 0) continue;
            var split = line.IndexOf('=');
            if (split <= 0) continue;
            values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
        }

        if (!values.TryGetValue("address", out var address) || string.IsNullOrWhiteSpace(address))
            throw new FormatException("AutoConnect request has no address.");
        address = address.Trim();
        var colon = address.LastIndexOf(':');
        if (colon <= 0 || colon == address.Length - 1 ||
            !int.TryParse(address.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ||
            port is <= 0 or > 65535)
            throw new FormatException("AutoConnect address is not host:port.");

        var request = new AutoConnectRequest
        {
            Address = address,
            Username = DecodeText(Get(values, "username")),
            Password = DecodeText(Get(values, "password")),
            PublicKeyModulus = DecodeText(Get(values, "modulus")),
            PublicKeyExponent = DecodeText(Get(values, "exponent")),
            ServerVersion = DecodeText(Get(values, "serverversion"))
        };

        if (values.TryGetValue("expires", out var expiresText) &&
            long.TryParse(expiresText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires))
        {
            try { request.ExpiresUtc = DateTimeOffset.FromUnixTimeSeconds(expires).UtcDateTime; }
            catch { /* keep default */ }
        }

        return request;
    }

    public static bool TryParse(string text, out AutoConnectRequest? request)
    {
        try
        {
            request = Parse(text);
            return true;
        }
        catch
        {
            request = null;
            return false;
        }
    }

    public static bool TryRead(string path, out AutoConnectRequest? request)
    {
        request = null;
        try
        {
            if (!File.Exists(path)) return false;
            return TryParse(File.ReadAllText(path, Encoding.UTF8), out request);
        }
        catch
        {
            request = null;
            return false;
        }
    }

    public static void Write(string path, AutoConnectRequest request)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, request.ToText(), new UTF8Encoding(false));
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }

    public static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // İstek dosyası silinemezse eski zaman damgası nedeniyle yok sayılır.
        }
    }

    private static string Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : "";

    private static string EncodeText(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));

    private static string DecodeText(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        catch { return ""; }
    }
}
