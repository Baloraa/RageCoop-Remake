using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using GTA;
using GTA.Math;
using GTA.UI;
using LemonUI;
using LemonUI.Menus;
using RageCoop.Sync;

namespace RageCoop.Remake.Client
{
    /// <summary>
    /// Launcher'ın oyuna eklediği yardımcı script.
    /// 1) Launcher'ın bıraktığı otomatik bağlanma isteğini okuyup RageCoop
    ///    bağlantısını kendiliğinden başlatır (F9 > Connect gerekmez).
    /// 2) RageCoop'un F9 menüsüne "Teleport to Player" ve "Addon Peds"
    ///    alt menülerini ekler.
    /// RageCoop.Client iç türleri kullanıldığı için bağlantılar yansıma
    /// (reflection) ile kurulur; sürüm uyuşmazlığında script sessizce devre
    /// dışı kalmaz, yalnızca ilgili özellik çalışmaz ve log'a yazar.
    /// </summary>
    public class CompanionScript : Script
    {
        private const int ModelChangeCooldownMs = 900;
        private const int TeleportRetryWindowMs = 10000;
        private const int TeleportRetryHopMs = 700;

        private readonly string _logPath;

        // --- RageCoop.Client yansıma tutamaçları
        private Assembly _rcAsm;
        private Type _tNetworking;
        private Type _tCoopMenu;
        private Type _tPlayerList;
        private Type _tMain;
        private Type _tPublicKey;
        private Type _tSyncedPed;
        private FieldInfo _fMenu;
        private FieldInfo _fMenuPool;
        private FieldInfo _fPlayers;
        private FieldInfo _fLocalPlayerId;
        private PropertyInfo _pIsOnServer;
        private PropertyInfo _pIsConnecting;
        private PropertyInfo _pMainPed;
        private MethodInfo _mToggleConnection;
        private bool _initFailedLogged;

        // --- menüler
        private NativeMenu _teleportMenu;
        private NativeMenu _addonPedsMenu;
        private ObjectPool _rcPool;
        private bool _menusInstalled;
        private bool _menuErrorLogged;

        // --- otomatik bağlanma
        private int _nextAutoConnectCheck;
        private int _gameReadyAt;

        // --- ışınlanma (hedefin aracı henüz yüklenmediyse kısa süre beklenir)
        private object _pendingTeleportTarget;
        private int _pendingTeleportExpires;
        private int _pendingTeleportNextHop;
        private int _pendingTeleportHops;

        // --- addon ped model değişimi
        private AddonPedEntry _pendingModel;
        private bool _pendingModelReset;
        private int _nextModelChangeAt;

        public CompanionScript()
        {
            Interval = 0;
            _logPath = ResolveLogPath();
            Tick += OnTick;
            Log("yüklendi");
        }

        // ------------------------------------------------------------------ tick

        private void OnTick(object sender, EventArgs e)
        {
            if (!_menusInstalled)
            {
                if (TryBindRageCoop())
                {
                    InstallMenus();
                    TryAutoConnect();
                }
                return;
            }

            TryAutoConnect();
            ProcessPendingTeleport();
            ProcessPendingModel();
        }

        // ------------------------------------------------------------------ yansıma

        private bool TryBindRageCoop()
        {
            try
            {
                if (_rcAsm == null)
                {
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (string.Equals(assembly.GetName().Name, "RageCoop.Client",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            _rcAsm = assembly;
                            break;
                        }
                    }
                    if (_rcAsm == null)
                    {
                        try { _rcAsm = Assembly.Load("RageCoop.Client"); }
                        catch { return false; }
                    }

                    _tNetworking = _rcAsm.GetType("RageCoop.Client.Networking");
                    _tCoopMenu = _rcAsm.GetType("RageCoop.Client.Menus.CoopMenu");
                    _tPlayerList = _rcAsm.GetType("RageCoop.Client.PlayerList");
                    _tMain = _rcAsm.GetType("RageCoop.Client.Main");
                    _tSyncedPed = _rcAsm.GetType("RageCoop.Client.SyncedPed");

                    Assembly core = null;
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (string.Equals(assembly.GetName().Name, "RageCoop.Core",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            core = assembly;
                            break;
                        }
                    }
                    if (core == null) core = _rcAsm.GetReferencedAssemblies()
                        .Select(name => { try { return Assembly.Load(name); } catch { return null; } })
                        .FirstOrDefault(a => a != null &&
                            string.Equals(a.GetName().Name, "RageCoop.Core", StringComparison.OrdinalIgnoreCase));
                    _tPublicKey = core != null ? core.GetType("RageCoop.Core.PublicKey") : null;

                    if (_tNetworking == null || _tCoopMenu == null || _tPlayerList == null ||
                        _tMain == null || _tSyncedPed == null)
                    {
                        if (!_initFailedLogged)
                        {
                            _initFailedLogged = true;
                            Log("RageCoop.Client türleri bulunamadı; menü ve otomatik bağlanma devre dışı.");
                        }
                        _rcAsm = null;
                        return false;
                    }

                    const BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    const BindingFlags StaticPublic = BindingFlags.Public | BindingFlags.Static;
                    const BindingFlags InstanceAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

                    _fMenu = _tCoopMenu.GetField("Menu", StaticPublic);
                    _fMenuPool = _tCoopMenu.GetField("MenuPool", StaticPublic);
                    _fPlayers = _tPlayerList.GetField("Players", StaticAny);
                    _fLocalPlayerId = _tMain.GetField("LocalPlayerID", StaticAny);
                    _pIsOnServer = _tNetworking.GetProperty("IsOnServer", StaticPublic);
                    _pIsConnecting = _tNetworking.GetProperty("IsConnecting", StaticPublic);
                    _mToggleConnection = _tNetworking.GetMethods(StaticPublic)
                        .FirstOrDefault(m => m.Name == "ToggleConnection" && m.GetParameters().Length == 4);
                    _pMainPed = _tSyncedPed.GetProperty("MainPed", InstanceAny);

                    if (_fMenu == null || _fMenuPool == null || _fPlayers == null ||
                        _fLocalPlayerId == null || _pIsOnServer == null ||
                        _mToggleConnection == null)
                    {
                        if (!_initFailedLogged)
                        {
                            _initFailedLogged = true;
                            Log("RageCoop.Client üyeleri beklenen biçimde değil; özellikler devre dışı.");
                        }
                        _rcAsm = null;
                        return false;
                    }
                }

                // CoopMenu statik kurucusu çalışmadan menüye erişilemez.
                return _fMenu.GetValue(null) is NativeMenu && _fMenuPool.GetValue(null) is ObjectPool;
            }
            catch (Exception ex)
            {
                if (!_initFailedLogged)
                {
                    _initFailedLogged = true;
                    Log("RageCoop.Client hazır değil: " + ex.Message);
                }
                return false;
            }
        }

        private bool IsOnServer()
        {
            try { return _pIsOnServer != null && (bool)_pIsOnServer.GetValue(null, null); }
            catch { return false; }
        }

        private bool IsConnecting()
        {
            try { return _pIsConnecting != null && (bool)_pIsConnecting.GetValue(null, null); }
            catch { return false; }
        }

        private object BuildPublicKey(string modulus, string exponent)
        {
            if (_tPublicKey == null || string.IsNullOrEmpty(modulus) || string.IsNullOrEmpty(exponent))
                return null;
            try
            {
                var key = Activator.CreateInstance(_tPublicKey, true);
                const BindingFlags InstanceAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                var modField = _tPublicKey.GetField("Modulus", InstanceAny);
                var expField = _tPublicKey.GetField("Exponent", InstanceAny);
                if (modField == null || expField == null) return null;
                modField.SetValue(key, Convert.FromBase64String(modulus));
                expField.SetValue(key, Convert.FromBase64String(exponent));
                return key;
            }
            catch (Exception ex)
            {
                Log("sunucu açık anahtarı okunamadı: " + ex.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ otomatik bağlanma

        private void TryAutoConnect()
        {
            if (Game.GameTime < _nextAutoConnectCheck) return;
            _nextAutoConnectCheck = Game.GameTime + 1000;

            var path = FindExistingFile("scripts", "RageCoop", "Data", AutoConnectRequest.FileName);
            if (path == null) return;

            if (!AutoConnectRequest.TryRead(path, out var request) || request == null)
            {
                TryDelete(path);
                Log("otomatik bağlanma isteği okunamadı; silindi.");
                return;
            }

            if (request.IsExpired)
            {
                TryDelete(path);
                Log("otomatik bağlanma isteğinin süresi dolmuş; silindi.");
                return;
            }

            if (IsOnServer() || IsConnecting())
            {
                TryDelete(path);
                Log("otomatik bağlanma: zaten bağlı/bağlanıyor; istek silindi.");
                return;
            }

            // Oyun ve RageCoop yerleşene kadar kısa bir süre bekle.
            if (Game.IsLoading) return;
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            if (_gameReadyAt == 0)
            {
                _gameReadyAt = Game.GameTime + 3000;
                return;
            }
            if (Game.GameTime < _gameReadyAt) return;

            try
            {
                var publicKey = BuildPublicKey(request.PublicKeyModulus, request.PublicKeyExponent);
                _mToggleConnection.Invoke(null, new object[]
                {
                    request.Address, request.Username, request.Password, publicKey
                });
                Log("otomatik bağlanma başlatıldı: " + request.Address +
                    (publicKey != null ? " (sunucu açık anahtarıyla)" : ""));
                Notification.Show("Connecting to " + request.Address + "...");
                TryDelete(path);
            }
            catch (Exception ex)
            {
                Log("otomatik bağlanma hatası: " + ex);
                TryDelete(path);
                Notification.Show("~r~Auto-connect failed: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ menüler

        private void InstallMenus()
        {
            try
            {
                var mainMenu = _fMenu.GetValue(null) as NativeMenu;
                _rcPool = _fMenuPool.GetValue(null) as ObjectPool;
                if (mainMenu == null || _rcPool == null) return;

                _teleportMenu = new NativeMenu("RAGECOOP", "Teleport to Player",
                    "Jump to a player on the server")
                {
                    MouseBehavior = MenuMouseBehavior.Disabled,
                    ItemCount = CountVisibility.Always
                };
                _teleportMenu.Width += 100f;
                _teleportMenu.Opening += (s, e) => RebuildTeleportMenu();
                _teleportMenu.Closing += (s, e) => _teleportMenu.Clear();

                _addonPedsMenu = new NativeMenu("RAGECOOP", "Addon Peds",
                    "Use the server's addon peds")
                {
                    MouseBehavior = MenuMouseBehavior.Disabled,
                    ItemCount = CountVisibility.Always
                };
                _addonPedsMenu.Width += 100f;
                _addonPedsMenu.Opening += (s, e) => RebuildAddonPedsMenu();
                _addonPedsMenu.Closing += (s, e) => _addonPedsMenu.Clear();

                mainMenu.AddSubMenu(_teleportMenu);
                mainMenu.AddSubMenu(_addonPedsMenu);
                _rcPool.Add(_teleportMenu);
                _rcPool.Add(_addonPedsMenu);
                _menusInstalled = true;
                Log("F9 menüsüne Teleport to Player ve Addon Peds eklendi.");
            }
            catch (Exception ex)
            {
                if (!_menuErrorLogged)
                {
                    _menuErrorLogged = true;
                    Log("menüler eklenemedi: " + ex);
                }
            }
        }

        // ------------------------------------------------------------------ ışınlanma

        private void RebuildTeleportMenu()
        {
            try
            {
                _teleportMenu.Clear();

                if (!IsOnServer())
                {
                    _teleportMenu.Add(DisabledItem("Not connected", "Connect to a server first."));
                    return;
                }

                var targets = new List<object>();
                if (_fPlayers.GetValue(null) is IDictionary players && _fLocalPlayerId != null)
                {
                    var localId = Convert.ToInt32(_fLocalPlayerId.GetValue(null), CultureInfo.InvariantCulture);
                    foreach (DictionaryEntry entry in players)
                    {
                        var id = Convert.ToInt32(entry.Key, CultureInfo.InvariantCulture);
                        if (id == localId) continue;
                        var target = entry.Value;
                        if (target == null) continue;
                        var pos = GetPosition(target);
                        if (pos.X == 0f && pos.Y == 0f && pos.Z == 0f) continue;
                        targets.Add(target);
                    }
                }

                targets.Sort((a, b) => string.Compare(GetUsername(a), GetUsername(b),
                    StringComparison.OrdinalIgnoreCase));

                if (targets.Count == 0)
                {
                    _teleportMenu.Add(DisabledItem("No players connected",
                        "Join a server to teleport to another player."));
                    return;
                }

                foreach (var target in targets)
                {
                    var player = target;
                    var ped = GetTargetPed(player);
                    var inVehicle = ped != null && ped.Exists() && ped.IsInVehicle() &&
                                    ped.CurrentVehicle != null && ped.CurrentVehicle.Exists();
                    var item = new NativeItem(GetUsername(player),
                        inVehicle ? "In a vehicle - you will take a passenger seat" : "On foot");
                    item.Activated += (s, e) =>
                    {
                        HideMenus();
                        TeleportToPlayer(player);
                    };
                    _teleportMenu.Add(item);
                }
            }
            catch (Exception ex)
            {
                Log("Teleport menüsü: " + ex.Message);
            }
        }

        private void TeleportToPlayer(object target)
        {
            if (!IsOnServer())
            {
                Notification.Show("~r~You are not connected to a server.");
                return;
            }

            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            if (me.IsDead)
            {
                Notification.Show("~r~You cannot teleport while dead.");
                return;
            }

            var name = GetUsername(target);
            var ped = GetTargetPed(target);

            if (ped != null && ped.Exists())
            {
                if (ped.IsInVehicle() && ped.CurrentVehicle != null && ped.CurrentVehicle.Exists())
                {
                    if (TryEnterPassengerSeat(ped.CurrentVehicle))
                    {
                        Notification.Show("~g~You joined " + name + "'s vehicle.");
                        return;
                    }

                    TeleportNear(ped.Position, 2.5f);
                    Notification.Show("~y~" + name + "'s vehicle is full. Teleported nearby.");
                    return;
                }

                TeleportNear(ped.Position, 1.0f);
                Notification.Show("~g~Teleported to " + name + ".");
                return;
            }

            // Hedefin pedi/aracı henüz görüş mesafesinde değil: bilinen konuma ışınlan
            // ve kısa süre aracın yüklenmesini bekle.
            var fallback = GetPosition(target);
            if (fallback.X == 0f && fallback.Y == 0f && fallback.Z == 0f)
            {
                Notification.Show("~r~That player's position is not known yet.");
                return;
            }

            TeleportNear(fallback, 1.0f);
            Notification.Show("~g~Teleported to " + name + ".");
            _pendingTeleportTarget = target;
            _pendingTeleportExpires = Game.GameTime + TeleportRetryWindowMs;
            _pendingTeleportNextHop = Game.GameTime + TeleportRetryHopMs;
            _pendingTeleportHops = 0;
        }

        private void ProcessPendingTeleport()
        {
            if (_pendingTeleportTarget == null) return;

            var me = Game.Player.Character;
            if (!IsOnServer() || me == null || !me.Exists() || me.IsDead ||
                Game.GameTime > _pendingTeleportExpires)
            {
                _pendingTeleportTarget = null;
                return;
            }

            var ped = GetTargetPed(_pendingTeleportTarget);
            if (ped != null && ped.Exists())
            {
                if (ped.IsInVehicle() && ped.CurrentVehicle != null && ped.CurrentVehicle.Exists() &&
                    TryEnterPassengerSeat(ped.CurrentVehicle))
                {
                    Notification.Show("~g~You joined " + GetUsername(_pendingTeleportTarget) + "'s vehicle.");
                }
                _pendingTeleportTarget = null;
                return;
            }

            if (Game.GameTime >= _pendingTeleportNextHop && _pendingTeleportHops < 8)
            {
                _pendingTeleportHops++;
                _pendingTeleportNextHop = Game.GameTime + TeleportRetryHopMs;
                TeleportNear(GetPosition(_pendingTeleportTarget), 2.5f);
            }
        }

        private static void TeleportNear(Vector3 position, float distance)
        {
            var player = Game.Player.Character;
            if (player == null || !player.Exists()) return;

            if (player.IsInVehicle())
                player.Task.LeaveVehicle(player.CurrentVehicle, true);

            player.Task.ClearAll();
            player.PositionNoOffset = position + new Vector3(distance, distance, 0f);
        }

        private static bool TryEnterPassengerSeat(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists()) return false;

            var player = Game.Player.Character;
            if (player == null || !player.Exists() || player.IsDead) return false;

            if (player.IsInVehicle() && player.CurrentVehicle != null &&
                player.CurrentVehicle.Handle == vehicle.Handle)
                return true;

            for (var i = 0; i < vehicle.PassengerCapacity; i++)
            {
                var seat = (VehicleSeat)i;
                if (vehicle.GetPedOnSeat(seat) != null) continue;

                player.Task.ClearAll();
                player.SetIntoVehicle(vehicle, seat);
                return player.IsInVehicle(vehicle);
            }

            return false;
        }

        // ------------------------------------------------------------------ addon pedler

        private void RebuildAddonPedsMenu()
        {
            try
            {
                _addonPedsMenu.Clear();

                if (!IsOnServer())
                {
                    _addonPedsMenu.Add(DisabledItem("Not connected",
                        "Connect to a server to use its addon peds."));
                    return;
                }

                var config = LoadAddonPeds();
                if (config == null || config.Peds == null || config.Peds.Count == 0)
                {
                    _addonPedsMenu.Add(DisabledItem("No addon peds",
                        "This server does not provide addon peds."));
                    return;
                }

                var reset = new NativeItem("Reset to normal model", "Return to your own character.");
                reset.Activated += (s, e) =>
                {
                    HideMenus();
                    _pendingModel = null;
                    _pendingModelReset = true;
                };
                _addonPedsMenu.Add(reset);

                foreach (var ped in config.Peds)
                {
                    if (ped == null || string.IsNullOrWhiteSpace(ped.Model)) continue;
                    var entry = ped;
                    var kind = string.Equals(entry.Kind, "animal", StringComparison.OrdinalIgnoreCase)
                        ? "~o~Animal"
                        : string.Equals(entry.Kind, "female", StringComparison.OrdinalIgnoreCase)
                            ? "~p~Female"
                            : "~b~Human";
                    var pack = string.IsNullOrWhiteSpace(entry.Pack) ? config.ServerName : entry.Pack;
                    var item = new NativeItem(
                        string.IsNullOrWhiteSpace(entry.Name) ? entry.Model : entry.Name,
                        kind + "~w~ - " + (string.IsNullOrWhiteSpace(pack) ? "Server" : pack));
                    item.AltTitle = entry.Model;
                    item.Activated += (s, e) =>
                    {
                        HideMenus();
                        _pendingModelReset = false;
                        _pendingModel = entry;
                    };
                    _addonPedsMenu.Add(item);
                }
            }
            catch (Exception ex)
            {
                Log("Addon Peds menüsü: " + ex.Message);
            }
        }

        private void ProcessPendingModel()
        {
            if (_pendingModel == null && !_pendingModelReset) return;
            if (Game.IsLoading) return;
            if (Game.GameTime < _nextModelChangeAt) return;

            if (_pendingModelReset)
            {
                _pendingModelReset = false;
                _nextModelChangeAt = Game.GameTime + ModelChangeCooldownMs;
                try
                {
                    var normal = new Model(PedHash.Michael);
                    normal.Request(1000);
                    Game.Player.ChangeModel(normal);
                    Notification.Show("~g~Normal pede dönüldü.");
                }
                catch (Exception ex)
                {
                    Log("normal model: " + ex.Message);
                    Notification.Show("~r~Could not reset the player model.");
                }
                return;
            }

            var ped = _pendingModel;
            _pendingModel = null;
            _nextModelChangeAt = Game.GameTime + ModelChangeCooldownMs;

            try
            {
                var model = new Model(Game.GenerateHash(ped.Model));
                if (!model.IsValid)
                {
                    Notification.Show("~r~Invalid model: " + ped.Model);
                    return;
                }

                if (!model.IsInCdImage)
                    Notification.Show("~o~Ped is not installed. Did the addon ped pack install correctly?");

                model.Request(1500);
                if (!model.IsLoaded)
                {
                    Notification.Show("~r~Model could not be loaded: " + ped.Model);
                    return;
                }

                Game.Player.ChangeModel(model);
                var me = Game.Player.Character;
                if (me != null && me.Exists())
                    me.Health = ped.Health > 0 ? ped.Health : 200;

                Notification.Show("~g~Ped: " + (string.IsNullOrWhiteSpace(ped.Name) ? ped.Model : ped.Name));
                Log("addon ped uygulandı: " + ped.Model);
            }
            catch (Exception ex)
            {
                Log("addon ped uygulanamadı (" + ped.Model + "): " + ex.Message);
                Notification.Show("~r~Ped could not be changed.");
            }
        }

        private static AddonPedsConfig LoadAddonPeds()
        {
            try
            {
                var path = FindExistingFile("scripts", "RageCoop-addonpeds.json");
                if (path == null) return null;

                var serializer = new DataContractJsonSerializer(typeof(AddonPedsConfig));
                using (var stream = File.OpenRead(path))
                {
                    var config = serializer.ReadObject(stream) as AddonPedsConfig;
                    if (config != null && config.Peds != null)
                        config.Peds.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Model));
                    return config;
                }
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ yardımcılar

        private void HideMenus()
        {
            try { _rcPool?.HideAll(); }
            catch { /* menü kapanırken hata oyunu etkilemesin */ }
        }

        private static NativeItem DisabledItem(string title, string description)
        {
            var item = new NativeItem(title, description) { Enabled = false };
            return item;
        }

        private string GetUsername(object player)
        {
            try
            {
                if (player == null) return "Player";
                var prop = player.GetType().GetProperty("Username",
                    BindingFlags.Public | BindingFlags.Instance);
                var name = prop != null ? prop.GetValue(player, null) as string : null;
                return string.IsNullOrWhiteSpace(name) ? "Player" : name.Trim();
            }
            catch
            {
                return "Player";
            }
        }

        private Vector3 GetPosition(object player)
        {
            try
            {
                if (player == null) return Vector3.Zero;
                var prop = player.GetType().GetProperty("Position",
                    BindingFlags.Public | BindingFlags.Instance);
                return prop != null && prop.GetValue(player, null) is Vector3 pos ? pos : Vector3.Zero;
            }
            catch
            {
                return Vector3.Zero;
            }
        }

        /// <summary>RageCoop oyuncusunun istemcideki gerçek GTA.Ped'i (yoksa null).</summary>
        private Ped GetTargetPed(object player)
        {
            try
            {
                if (player == null || _pMainPed == null) return null;
                var character = player.GetType().GetProperty("Character",
                    BindingFlags.Public | BindingFlags.Instance);
                var synced = character != null ? character.GetValue(player, null) : null;
                if (synced == null) return null;
                return _pMainPed.GetValue(synced, null) as Ped;
            }
            catch
            {
                return null;
            }
        }

        private static IEnumerable<string> GameDirectories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[]
                     {
                         AppDomain.CurrentDomain.BaseDirectory,
                         Directory.GetCurrentDirectory()
                     })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string full;
                try { full = Path.GetFullPath(dir); }
                catch { continue; }
                if (seen.Add(full)) yield return full;
            }
        }

        /// <summary>Verilen göreli yolu oyun klasörlerinde arar; bulursa tam yolu döndürür.</summary>
        private static string FindExistingFile(params string[] parts)
        {
            foreach (var root in GameDirectories())
            {
                try
                {
                    var path = Path.Combine(new[] { root }.Concat(parts).ToArray());
                    if (File.Exists(path)) return path;
                }
                catch { }
            }
            return null;
        }

        private static string ResolveLogPath()
        {
            foreach (var root in GameDirectories())
            {
                try
                {
                    var dir = Path.Combine(root, "scripts", "RageCoop", "Data");
                    Directory.CreateDirectory(dir);
                    return Path.Combine(dir, "RageCoop.Remake.Client.log");
                }
                catch { }
            }
            return null;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        private void Log(string message)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            try
            {
                File.AppendAllText(_logPath,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] " +
                    message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        // ------------------------------------------------------------------ veri sözleşmeleri

        [DataContract]
        private sealed class AddonPedsConfig
        {
            [DataMember(Name = "serverName")]
            public string ServerName { get; set; } = "";

            [DataMember(Name = "peds")]
            public List<AddonPedEntry> Peds { get; set; } = new List<AddonPedEntry>();
        }

        [DataContract]
        private sealed class AddonPedEntry
        {
            [DataMember(Name = "model")]
            public string Model { get; set; } = "";

            [DataMember(Name = "name")]
            public string Name { get; set; } = "";

            [DataMember(Name = "kind")]
            public string Kind { get; set; } = "human";

            [DataMember(Name = "pack")]
            public string Pack { get; set; } = "";

            [DataMember(Name = "health")]
            public int Health { get; set; } = 200;
        }
    }
}
