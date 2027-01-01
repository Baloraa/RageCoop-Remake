using System.Security.Cryptography;

namespace RageCoop.Sync;

/// <summary>Uygulamayla birlikte gelen dağıtım klasörleri.</summary>
public static class Distribution
{
    public static string Root
    {
        get
        {
            // Test/geliştirme için ortam değişkeniyle geçersiz kılınabilir.
            var overridden = Environment.GetEnvironmentVariable("RAGECOOP_DISTRIBUTION_ROOT");
            if (!string.IsNullOrEmpty(overridden) && Directory.Exists(overridden))
                return overridden;
            return Path.Combine(AppContext.BaseDirectory, "Distribution");
        }
    }

    /// <summary>RageCoop sunucu şablonu (RageCoop.Server.exe, dll'leri, runtimeconfig).</summary>
    public static string ServerTemplate => Path.Combine(Root, "Server");

    /// <summary>Gömülü RageCoop istemcisi (scripts\RageCoop altına kopyalanır).</summary>
    public static string ClientScripts => Path.Combine(Root, "Client", "Scripts", "RageCoop");

    /// <summary>
    /// scripts\ klasörüne doğrudan kopyalanan script dosyaları:
    /// LemonUI.SHVDN3.dll ve RageCoop.Remake.Client.dll (otomatik bağlanma +
    /// oyun içi Teleport / Addon Peds menüleri).
    /// </summary>
    public static string ClientScriptsRoot => Path.Combine(Root, "Client", "Scripts");

    /// <summary>Gömülü ScriptHookVDotNet 3.7 nightly (oyun köküne kopyalanır).</summary>
    public static string ClientShvdn => Path.Combine(Root, "Client", "Shvdn");

    /// <summary>Senkronizasyon sunucusu (RageCoop.SyncServer.exe — mod dağıtımı).</summary>
    public static string SyncServer => Path.Combine(Root, "SyncServer");

    public static bool IsAvailable =>
        Directory.Exists(Root) && Directory.Exists(ServerTemplate) && Directory.Exists(ClientScripts);
}

/// <summary>
/// RageCoop istemcisini (RageCoop.Client.dll + bağımlılıkları) ve gömülü
/// ScriptHookVDotNet 3.7 nightly dosyalarını oyuna kurar. Değiştirilen her
/// dosyanın ilk hâli .bak olarak saklanır.
/// </summary>
public static class ClientInstaller
{
    public sealed class InstallResult
    {
        public int Copied;
        public int Skipped;
        public List<string> Details { get; } = new();
    }

    public static InstallResult InstallClient(string gameFolder, Action<string>? log = null)
    {
        var clientSrc = Distribution.ClientScripts;
        if (!Directory.Exists(clientSrc))
            throw new SyncException($"RageCoop istemci dosyaları bulunamadı: {clientSrc}");

        var result = new InstallResult();
        Directory.CreateDirectory(Path.Combine(gameFolder, "scripts"));

        // 1) RageCoop istemcisi: scripts\RageCoop\*
        foreach (var file in Directory.GetFiles(clientSrc, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(clientSrc, file);
            var target = Path.Combine(gameFolder, "scripts", "RageCoop", rel);
            CopyIfChanged(file, target, alwaysUpdate: true, result, log, "RageCoop istemcisi");
        }

        // 1b) scripts\ klasörüne doğrudan giden script dosyaları (LemonUI + RageCoop.Remake.Client).
        var scriptRoot = Distribution.ClientScriptsRoot;
        if (Directory.Exists(scriptRoot))
        {
            var scriptsTarget = Path.Combine(gameFolder, "scripts");
            Directory.CreateDirectory(scriptsTarget);
            foreach (var file in Directory.GetFiles(scriptRoot, "*", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                var target = Path.Combine(scriptsTarget, name);
                // LemonUI kullanıcıda daha yeni sürümdeyse ona dokunma.
                if (name.Equals("LemonUI.SHVDN3.dll", StringComparison.OrdinalIgnoreCase) &&
                    !NeedsDependencyUpdate(file, target))
                {
                    result.Skipped++;
                    continue;
                }
                CopyIfChanged(file, target, alwaysUpdate: true, result, log, "Oyun scripti");
            }
        }

        // 2) ScriptHookVDotNet 3.7 nightly: oyun kökü
        var shvdnSrc = Distribution.ClientShvdn;
        if (Directory.Exists(shvdnSrc))
        {
            foreach (var file in Directory.GetFiles(shvdnSrc))
            {
                var name = Path.GetFileName(file);
                var target = Path.Combine(gameFolder, name);
                // Kullanıcının kendi .ini ayarları korunur.
                bool preserve = name.Equals("ScriptHookVDotNet.ini", StringComparison.OrdinalIgnoreCase);
                CopyIfChanged(file, target, alwaysUpdate: !preserve, result, log, "ScriptHookVDotNet 3.7");
            }
        }
        else
        {
            log?.Invoke("Gömülü ScriptHookVDotNet klasörü bulunamadı; yalnızca RageCoop istemcisi kuruldu.");
        }

        // SHVDN'de Insert tuşu tüm scriptleri yeniden yükler. RageCoop sunucudan
        // çıkarken özel kaynakları boşaltmak için bu tuşu yapay olarak gönderir;
        // Insert gerçekten basıldığında da oyun donar ve eski harita simgeleri
        // kalır. Mevcut .ini korunurken yalnız bu ayar kapatılır.
        EnsureShvdnNoReloadKey(gameFolder, log);

        if (result.Copied == 0)
            log?.Invoke("RageCoop istemcisi ve ScriptHookVDotNet güncel; kopyalama gerekmedi.");
        else
            log?.Invoke($"RageCoop istemcisi kuruldu: {result.Copied} dosya kopyalandı, {result.Skipped} dosya atlandı.");

        return result;
    }

    private static void EnsureShvdnNoReloadKey(string gameFolder, Action<string>? log)
    {
        try
        {
            var path = Path.Combine(gameFolder, "ScriptHookVDotNet.ini");
            if (!File.Exists(path)) return;
            var lines = File.ReadAllLines(path);
            var changed = false;
            var hasBinding = false;
            var hasLegacy = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("ReloadKeyBinding=", StringComparison.OrdinalIgnoreCase))
                {
                    hasBinding = true;
                    if (!string.Equals(trimmed, "ReloadKeyBinding=None", StringComparison.Ordinal))
                    {
                        lines[i] = "ReloadKeyBinding=None";
                        changed = true;
                    }
                }
                else if (trimmed.StartsWith("ReloadKey=", StringComparison.OrdinalIgnoreCase))
                {
                    // Eski ad; RageCoop'un Util.Reload kodu bu satırı okur.
                    // Asıl etkin ayar ReloadKeyBinding'dir.
                    hasLegacy = true;
                }
            }
            if (!hasBinding)
            {
                var list = new List<string>(lines) { "ReloadKeyBinding=None" };
                lines = list.ToArray();
                changed = true;
            }
            if (!hasLegacy)
            {
                var list = new List<string>(lines) { "ReloadKey=Insert" };
                lines = list.ToArray();
                changed = true;
            }
            if (changed)
            {
                File.WriteAllLines(path, lines);
                log?.Invoke("ScriptHookVDotNet.ini: Insert ile script yeniden yükleme kapatıldı.");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("ScriptHookVDotNet.ini güncellenemedi: " + ex.Message);
        }
    }

    private static void CopyIfChanged(string source, string target, bool alwaysUpdate,
        InstallResult result, Action<string>? log, string label)
    {
        bool need = !File.Exists(target);
        if (!need && alwaysUpdate)
            need = !HashEqual(source, target);

        if (!need)
        {
            result.Skipped++;
            return;
        }

        if (File.Exists(target))
        {
            var bak = target + ".bak";
            if (!File.Exists(bak))
            {
                try { File.Copy(target, bak); } catch { }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        result.Copied++;
        result.Details.Add(Path.GetFileName(target));
        log?.Invoke($"{label}: {Path.GetFileName(target)} kuruldu");
    }

    private static bool NeedsDependencyUpdate(string source, string target)
    {
        if (!File.Exists(target)) return true;
        try
        {
            var src = System.Diagnostics.FileVersionInfo.GetVersionInfo(source);
            var dst = System.Diagnostics.FileVersionInfo.GetVersionInfo(target);
            if (Version.TryParse(src.FileVersion, out var s) &&
                Version.TryParse(dst.FileVersion, out var d))
                return s > d;
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool HashEqual(string a, string b)
    {
        try
        {
            using var sha = SHA256.Create();
            using var fa = File.OpenRead(a);
            var ha = Convert.ToHexString(sha.ComputeHash(fa));
            using var fb = File.OpenRead(b);
            var hb = Convert.ToHexString(sha.ComputeHash(fb));
            return string.Equals(ha, hb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Oyunu başlatma yardımcıları.</summary>
public static class GameLauncher
{
    public static bool IsRunning() => AddonApplier.IsGameRunning();

    /// <summary>
    /// Oyunu başlatır. Varsayılan PlayGTAV.exe'dir; kullanıcı isterse GTA5.exe seçebilir.
    /// ScriptHookV için BattlEye kapalı başlatılır (-nobattleye).
    /// </summary>
    public static System.Diagnostics.Process Launch(
        string gameFolder, string? launchExe = null, Action<string>? log = null)
    {
        var exe = GameFolder.ResolveLaunchExe(gameFolder, launchExe);
        if (!File.Exists(exe))
            throw new SyncException(SyncText.T(
                "Oyun çalıştırılabilir dosyası bulunamadı: {0}", exe));

        log?.Invoke($"Oyun başlatılıyor: {exe} -nobattleye");
        var psi = new System.Diagnostics.ProcessStartInfo(exe)
        {
            WorkingDirectory = gameFolder,
            UseShellExecute = true,
            Arguments = "-nobattleye"
        };
        var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new SyncException(SyncText.T("Oyun süreci başlatılamadı."));
        return proc;
    }
}
