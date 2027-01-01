using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using LemonUI;
using LemonUI.Elements;
using LemonUI.Menus;
using RageCoop.Sync;
using WinKeys = System.Windows.Forms.Keys;

namespace RageCoop.Remake.Client
{
    /// <summary>
    /// Launcher'ın oyuna eklediği yardımcı script.
    /// 1) Launcher'ın bıraktığı otomatik bağlanma isteğini okuyup RageCoop
    ///    bağlantısını kendiliğinden başlatır (F9 > Connect gerekmez).
    /// 2) RageCoop'un F9 menüsüne "Teleport to Player" ve "Addon Peds"
    ///    alt menülerini ekler.
    /// 3) Sesli sohbette bas-konuş tuşunu (GTA V Push to Talk) her karede
    ///    denetler; Alt+Tab ve sunucudan çıkışta kaydı güvenle durdurur.
    /// RageCoop.Client iç türleri kullanıldığı için bağlantılar yansıma
    /// (reflection) ile kurulur; sürüm uyuşmazlığında script sessizce devre
    /// dışı kalmaz, yalnızca ilgili özellik çalışmaz ve log'a yazar.
    /// </summary>
    public class CompanionScript : Script
    {
        private const int ModelChangeCooldownMs = 900;
        private const int TeleportRetryWindowMs = 10000;
        private const int TeleportRetryHopMs = 700;
        private const int AutoConnectRetryDelayMs = 12000;
        private const int AutoConnectMaxAttempts = 3;

        private readonly string _logPath;

        // --- RageCoop.Client yansıma tutamaçları
        private Assembly _rcAsm;
        private Type _tNetworking;
        private Type _tCoopMenu;
        private Type _tPlayerList;
        private Type _tMain;
        private Type _tPublicKey;
        private Type _tSyncedPed;
        private Type _tVoice;
        private Type _tSettings;
        private Type _tChat;
        private FieldInfo _fMenu;
        private FieldInfo _fMenuPool;
        private FieldInfo _fPlayers;
        private FieldInfo _fLocalPlayerId;
        private FieldInfo _fSettings;
        private FieldInfo _fMainChat;
        private FieldInfo _fVoiceThread;
        private PropertyInfo _pIsOnServer;
        private PropertyInfo _pIsConnecting;
        private PropertyInfo _pMainPed;
        private PropertyInfo _pVoiceEnabled;
        private PropertyInfo _pChatFocused;
        private PropertyInfo _pShowPlayerNameTag;
        private PropertyInfo _pIsSpeaking;
        private PropertyInfo _pHeadPosition;
        private PropertyInfo _pDisplayNameTag;
        private Type _tUtil;
        private MethodInfo _mSaveSettings;
        private Type _tDownloadManager;
        private FieldInfo _fDownloads;
        private Type _tServersMenu;
        private FieldInfo _fServersMenu;
        private FieldInfo _fMainVersion;
        private PropertyInfo _pLastServerAddress;
        private System.Version _realVersion;
        private string _lastMenuAddress;
        private string _lastMenuVersion;
        private MethodInfo _mToggleConnection;
        private MethodInfo _mVoiceInit;
        private MethodInfo _mVoiceStart;
        private MethodInfo _mVoiceStop;
        private MethodInfo _mVoiceIsRecording;
        private MethodInfo _mVoiceWasInitialized;
        private FieldInfo _fVoiceProvider;
        private PropertyInfo _pVoiceVolume;
        private PropertyInfo _pPlayerUsername;
        private PropertyInfo _pPlayerPosition;
        private PropertyInfo _pPlayerCharacter;
        private PropertyInfo _pDlFileName;
        private PropertyInfo _pDlFileLength;
        private PropertyInfo _pDlStream;
        private PropertyInfo _pDlFileWritten;
        private bool _rageKeyHookInstalled;
        private bool _rageKeyHookErrorLogged;
        private MethodInfo _mRageOnKeyDown;
        private object _rageMainInstance;
        private volatile bool _rageKeyGuardActive;
        private bool _initFailedLogged;
        private readonly Dictionary<string, int> _throttleLogAt = new Dictionary<string, int>();

        // --- menüler
        private NativeMenu _teleportMenu;
        private NativeMenu _addonPedsMenu;
        private NativeMenu _voiceMenu;
        private NativeMenu _displayMenu;
        private ObjectPool _rcPool;
        private bool _menusInstalled;
        private bool _menuErrorLogged;

        // --- otomatik bağlanma
        private int _nextAutoConnectCheck;
        private int _gameReadyAt;
        private bool _autoConnectPending;
        private AutoConnectRequest _autoConnectRequest;
        private string _autoConnectPath;
        private int _autoConnectAttempts;
        private int _autoConnectNextAttemptAt;
        private bool _autoConnectAttemptActive;

        // --- menüden seçilen ışınlanma hedefi (bir sonraki karede uygulanır)
        private object _queuedTeleportTarget;

        // --- ışınlanma (hedefin aracı henüz yüklenmediyse kısa süre beklenir)
        private object _pendingTeleportTarget;
        private int _pendingTeleportExpires;
        private int _pendingTeleportNextHop;
        private int _pendingTeleportHops;

        // --- haritadaki hedef noktasına ışınlanma
        private bool _queuedWaypointTeleport;
        private bool _pendingWaypointActive;
        private Vector3 _pendingWaypointPos;
        private int _pendingWaypointExpires;

        // --- ses ayarı eşitleme / bas-konuş modu
        private int _nextVoiceSyncAt;
        private bool _pttWasDown;
        private bool _pttToggleActive;
        private int _nextVoiceVolumeApplyAt;

        // --- addon ped model değişimi
        private AddonPedEntry _pendingModel;
        private bool _pendingModelReset;
        private int _nextModelChangeAt;
        private int _originalModelHash;

        // --- durum takibi (bağlantı / ses)
        private bool _wasOnServer;
        private bool _voiceErrorLogged;
        private bool _overlayErrorLogged;

        // --- istemci ayarları (F9 menüsü) ve HUD
        private readonly ClientCompanionSettings _clientSettings = new ClientCompanionSettings();
        private string _settingsPath;
        private readonly List<DownloadSnapshot> _activeDownloads = new List<DownloadSnapshot>();
        private readonly Dictionary<int, string> _knownDownloads = new Dictionary<int, string>();
        private int _downloadSampleTime;
        private long _downloadSampleBytes;
        private float _downloadSpeed;

        // --- ses kaydı arka plan iş parçacığı (oyun takılmasını önler)
        private Thread _voiceWorker;
        private readonly AutoResetEvent _voiceSignal = new AutoResetEvent(false);
        private volatile bool _voiceWanted;
        private volatile bool _voiceWorkerStop;
        private bool _voiceWorkerErrorLogged;

        // --- yeniden kullanılan HUD metni (her karede yeni nesne üretmemek için)
        private ScaledText _hudText;

        public CompanionScript()
        {
            Interval = 0;
            _logPath = ResolveLogPath();
            _settingsPath = ResolveDataPath("RageCoop.Remake.Client.Settings.json");
            LoadClientSettings();
            EnsureShvdnReloadDisabled();
            Tick += OnTick;
            Aborted += (s, e) =>
            {
                _voiceWanted = false;
                _voiceWorkerStop = true;
                try { _voiceSignal.Set(); } catch { }
            };
            Log("yüklendi");
        }

        // ------------------------------------------------------------------ tick

        private void OnTick(object sender, EventArgs e)
        {
            if (!_menusInstalled)
            {
                try
                {
                    if (!TryBindRageCoop()) return;
                    InstallMenus();
                }
                catch (Exception ex)
                {
                    LogThrottled("bind", "başlatma hatası: " + ex);
                    return;
                }
            }

            // Her bölüm ayrı korunur: bir bölümdeki hata diğerlerini ve
            // script'in kendisini durdurmasın (SHVDN hatalı Tick'te script'i iptal eder).
            SafeRun("connection", TrackConnection);
            SafeRun("version", UpdateManualVersion);
            SafeRun("autoconnect", TryAutoConnect);
            SafeRun("voice", ProcessVoice);
            SafeRun("downloads", UpdateDownloads);
            SafeRun("teleport", ProcessQueuedTeleport);
            SafeRun("teleport-pending", ProcessPendingTeleport);
            SafeRun("model", ProcessPendingModel);
            SafeRun("overlay", DrawOverlays);
        }

        private void SafeRun(string name, Action action)
        {
            try { action(); }
            catch (Exception ex) { LogThrottled("tick/" + name, "tick hatası (" + name + "): " + ex); }
        }

        private void LogThrottled(string key, string message)
        {
            var now = Environment.TickCount;
            if (_throttleLogAt.TryGetValue(key, out var last) && unchecked(now - last) < 30000) return;
            _throttleLogAt[key] = now;
            Log(message);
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
                    _tVoice = _rcAsm.GetType("RageCoop.Client.Voice");
                    _tSettings = _rcAsm.GetType("RageCoop.Client.Settings");
                    _tChat = _rcAsm.GetType("RageCoop.Client.Chat");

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
                    const BindingFlags InstancePublic = BindingFlags.Public | BindingFlags.Instance;

                    _fMenu = _tCoopMenu.GetField("Menu", StaticPublic);
                    _fMenuPool = _tCoopMenu.GetField("MenuPool", StaticPublic);
                    _fPlayers = _tPlayerList.GetField("Players", StaticAny);
                    _fLocalPlayerId = _tMain.GetField("LocalPlayerID", StaticAny);
                    _fSettings = _tMain.GetField("Settings", StaticAny);
                    _fMainChat = _tMain.GetField("MainChat", StaticAny);
                    _pIsOnServer = _tNetworking.GetProperty("IsOnServer", StaticPublic);
                    _pIsConnecting = _tNetworking.GetProperty("IsConnecting", StaticPublic);
                    _pIsSpeaking = _tSyncedPed.GetProperty("IsSpeaking", InstanceAny);
                    _pHeadPosition = _tSyncedPed.GetProperty("HeadPosition", InstanceAny);
                    var tPlayer = _rcAsm.GetType("RageCoop.Client.Player");
                    _pDisplayNameTag = tPlayer?.GetProperty("DisplayNameTag", InstancePublic);
                    _pPlayerUsername = tPlayer?.GetProperty("Username", InstancePublic);
                    _pPlayerPosition = tPlayer?.GetProperty("Position", InstancePublic);
                    _pPlayerCharacter = tPlayer?.GetProperty("Character", InstancePublic);
                    _tUtil = _rcAsm.GetType("RageCoop.Client.Util");
                    _mSaveSettings = _tUtil?.GetMethod("SaveSettings", StaticAny);
                    _tDownloadManager = _rcAsm.GetType("RageCoop.Client.DownloadManager");
                    _fDownloads = _tDownloadManager?.GetField("InProgressDownloads", StaticAny);
                    var tDownloadFile = _rcAsm.GetType("RageCoop.Client.DownloadFile");
                    if (tDownloadFile != null)
                    {
                        _pDlFileName = tDownloadFile.GetProperty("FileName", InstanceAny);
                        _pDlFileLength = tDownloadFile.GetProperty("FileLength", InstanceAny);
                        _pDlStream = tDownloadFile.GetProperty("Stream", InstanceAny);
                        _pDlFileWritten = tDownloadFile.GetProperty("FileWritten", InstanceAny);
                    }
                    _fMainVersion = _tMain.GetField("Version", StaticAny);
                    _tServersMenu = _rcAsm.GetType("RageCoop.Client.Menus.ServersMenu");
                    _fServersMenu = _tServersMenu?.GetField("Menu", StaticPublic);
                    _mToggleConnection = _tNetworking.GetMethods(StaticPublic)
                        .FirstOrDefault(m => m.Name == "ToggleConnection" && m.GetParameters().Length == 4);
                    _pMainPed = _tSyncedPed.GetProperty("MainPed", InstanceAny);

                    // Sesli sohbet: RageCoop'un bas-konuş tuşunu yalnız KeyDown'da
                    // denetlemesi (tuş bırakılınca kaydı durdurmaması, Alt+Tab'da
                    // takılı kalması) burada her karede denetlenerek giderilir.
                    if (_tVoice != null)
                    {
                        _mVoiceInit = _tVoice.GetMethod("Init", StaticPublic);
                        _mVoiceStart = _tVoice.GetMethod("StartRecording", StaticPublic);
                        _mVoiceStop = _tVoice.GetMethod("StopRecording", StaticPublic);
                        _mVoiceIsRecording = _tVoice.GetMethod("IsRecording", StaticPublic);
                        _mVoiceWasInitialized = _tVoice.GetMethod("WasInitialized", StaticPublic);
                        _fVoiceThread = _tVoice.GetField("_thread", StaticAny);
                        _fVoiceProvider = _tVoice.GetField("_waveProvider", StaticAny);
                        if (_fVoiceProvider != null)
                            _pVoiceVolume = _fVoiceProvider.FieldType.GetProperty("Volume", InstanceAny);
                    }
                    if (_tSettings != null)
                    {
                        _pVoiceEnabled = _tSettings.GetProperty("Voice", InstancePublic);
                        _pLastServerAddress = _tSettings.GetProperty("LastServerAddress", InstancePublic);
                        _pShowPlayerNameTag = _tSettings.GetProperty("ShowPlayerNameTag", InstancePublic);
                    }
                    if (_tChat != null)
                        _pChatFocused = _tChat.GetProperty("Focused", InstancePublic);

                    _realVersion = _fMainVersion?.GetValue(null) as System.Version;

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

                    TryInstallRageKeyHook();
                    ApplyVoiceVolume();
                    SyncVoiceSetting();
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
            if (_mToggleConnection == null) return;

            if (!_autoConnectPending)
            {
                if (Game.GameTime < _nextAutoConnectCheck) return;
                _nextAutoConnectCheck = Game.GameTime + 1000;

                var path = FindExistingFile("scripts", "RageCoop", "Data", AutoConnectRequest.FileName);
                if (path == null) return;

                if (IsOnServer() || IsConnecting())
                {
                    TryDelete(path);
                    Log("otomatik bağlanma: zaten bağlı/bağlanıyor; istek silindi.");
                    return;
                }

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

                _autoConnectRequest = request;
                _autoConnectPath = path;
                _autoConnectPending = true;
                _autoConnectAttempts = 0;
                _autoConnectAttemptActive = false;
                _autoConnectNextAttemptAt = 0;
                _gameReadyAt = 0;
                Log("otomatik bağlanma isteği bulundu: " + request.Address +
                    (string.IsNullOrWhiteSpace(request.ServerVersion)
                        ? "" : " (sunucu sürümü " + request.ServerVersion + ")"));
            }

            var req = _autoConnectRequest;
            if (req == null || string.IsNullOrEmpty(_autoConnectPath))
            {
                _autoConnectPending = false;
                return;
            }

            if (req.IsExpired)
            {
                TryDelete(_autoConnectPath);
                _autoConnectPending = false;
                Log("otomatik bağlanma isteğinin süresi doldu; vazgeçildi.");
                return;
            }

            if (IsOnServer())
            {
                TryDelete(_autoConnectPath);
                _autoConnectPending = false;
                _autoConnectAttemptActive = false;
                Log("otomatik bağlanma tamamlandı: " + req.Address);
                return;
            }

            // Bağlantı sürüyorsa: kendi denememizse bekle. Kullanıcı F9'dan
            // kendisi bağlanıyorsa isteği bırak; aksi halde ToggleConnection
            // çağrısı kullanıcının bağlantısını "iptal edildi" diye kapatır.
            if (IsConnecting())
            {
                if (!_autoConnectAttemptActive)
                {
                    TryDelete(_autoConnectPath);
                    _autoConnectPending = false;
                    Log("otomatik bağlanma: kullanıcı kendisi bağlanıyor; istek silindi.");
                }
                return;
            }
            if (_autoConnectAttemptActive)
            {
                // Deneme bitti ama sunucuya girilmedi; sonraki denemeyi bekle.
                _autoConnectAttemptActive = false;
            }

            // Oyun hazır, ön planda ve duraklatılmamış olsun. Alt+Tab sırasında
            // (oyun duraklatılmışken) bağlanmak zaman aşımına yol açabilir.
            if (Game.IsLoading || Game.IsPaused || !IsGameWindowFocused()) return;
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            if (_gameReadyAt == 0)
            {
                _gameReadyAt = Game.GameTime + 2500;
                return;
            }
            if (Game.GameTime < _gameReadyAt) return;
            if (_autoConnectNextAttemptAt != 0 && Game.GameTime < _autoConnectNextAttemptAt) return;

            if (_autoConnectAttempts >= AutoConnectMaxAttempts)
            {
                TryDelete(_autoConnectPath);
                _autoConnectPending = false;
                Log("otomatik bağlanma başarısız: " + req.Address + " (" +
                    _autoConnectAttempts + " deneme)");
                Notification.Show("~r~Auto-connect failed: " + req.Address);
                return;
            }

            try
            {
                _autoConnectAttempts++;
                _autoConnectNextAttemptAt = Game.GameTime + AutoConnectRetryDelayMs;

                // Launcher'ın master listesinden verdiği açık anahtarı kullan.
                // Anahtarsız bağlanmak sunucudan anahtar isteyip 10 sn beklemeye
                // yol açabilir; şifreli sunucularda onay penceresi oyunu bloklar.
                var publicKey = BuildPublicKey(req.PublicKeyModulus, req.PublicKeyExponent);
                if (publicKey == null && !string.IsNullOrEmpty(req.Password))
                {
                    TryDelete(_autoConnectPath);
                    _autoConnectPending = false;
                    _autoConnectAttemptActive = false;
                    Log("otomatik bağlanma iptal: şifreli sunucunun açık anahtarı yok (" + req.Address + ").");
                    Notification.Show("~r~Auto-connect needs the server key. Connect from the F9 menu.");
                    return;
                }

                // Sunucu kendi RageCoop sürümünün ilk üç hanesini bekler (ör. 1.5.4).
                // İstemci sürüm damgası hedef sunucuya göre ayarlanır; yoksa 1.5.4.x
                // sunucuları gece sürümü 1.5.12.x istemcisini reddeder.
                ApplyClientVersion(ChooseVersion(req.Address, req.ServerVersion));
                _autoConnectAttemptActive = true;
                _mToggleConnection.Invoke(null, new object[]
                {
                    req.Address, req.Username, req.Password, publicKey
                });

                Log("otomatik bağlanma başlatıldı (" + _autoConnectAttempts + "/" +
                    AutoConnectMaxAttempts + "): " + req.Address +
                    (publicKey != null ? " (sunucu açık anahtarıyla)" : " (anahtar sunucudan alınacak)"));
                if (_autoConnectAttempts == 1)
                    Notification.Show("Connecting to " + req.Address + "...");
            }
            catch (Exception ex)
            {
                _autoConnectAttemptActive = false;
                Log("otomatik bağlanma hatası (" + _autoConnectAttempts + "/" +
                    AutoConnectMaxAttempts + "): " + ex);
                if (_autoConnectAttempts >= AutoConnectMaxAttempts)
                {
                    TryDelete(_autoConnectPath);
                    _autoConnectPending = false;
                    Notification.Show("~r~Auto-connect failed: " + ex.Message);
                }
            }
        }

        // ------------------------------------------------------------------ durum ve sesli sohbet

        private void TrackConnection()
        {
            if (_pIsOnServer == null) return;
            var on = IsOnServer();
            if (on == _wasOnServer) return;
            _wasOnServer = on;

            if (on)
            {
                Log("sunucuya bağlandı.");
                SyncVoiceSetting();
            }
            else
            {
                Log("sunucudan ayrıldı; bekleyen işlemler ve ses kaydı temizlendi.");
                _pendingTeleportTarget = null;
                _queuedTeleportTarget = null;
                _queuedWaypointTeleport = false;
                _pendingWaypointActive = false;
                _pttWasDown = false;
                _pttToggleActive = false;
                _autoConnectAttemptActive = false;
                _pendingModel = null;
                _pendingModelReset = false;
                StopVoiceRecording();
                _knownDownloads.Clear();
                _activeDownloads.Clear();
                _downloadSpeed = 0f;
                _downloadSampleTime = 0;
                EnsureShvdnReloadDisabled();
            }
        }

        private void ProcessVoice()
        {
            if (_mVoiceStart == null || _mVoiceStop == null) return;
            try
            {
                // RageCoop gelen ses paketlerini yalnızca Settings.Voice açıkken
                // çalar. Bu ayar başka bir menüde kapanmış olabilir; menümüzdeki
                // ses sohbeti açıkken her zaman açık tutulur.
                if (Game.GameTime >= _nextVoiceSyncAt)
                {
                    _nextVoiceSyncAt = Game.GameTime + 1500;
                    SyncVoiceSetting();
                    ApplyVoiceVolume();
                }

                if (IsOnServer() && _clientSettings.VoiceChatEnabled)
                {
                    // Oynatma iş parçacığı ölmüşse (ses aygıtı hatası, yeniden
                    // bağlanma) burada yeniden başlatılır; böylece başkalarının
                    // sesi duyulmaya devam eder.
                    EnsureVoiceInitialized();
                }

                var active = IsOnServer() && _clientSettings.VoiceChatEnabled &&
                             !Game.IsLoading && !Game.IsPaused &&
                             !IsChatFocused() && IsGameWindowFocused();

                if (!active)
                {
                    _pttWasDown = false;
                    SetVoiceWanted(false);
                    return;
                }

                EnsureVoiceInitialized();

                // Kaydı başlatma/durdurma arka plan iş parçacığında yapılır:
                // WaveIn aygıtı açılırken oyun iş parçacığı takılmaz.
                var pressed = IsPttPressed();
                if (_clientSettings.PttToggleMode)
                {
                    if (pressed && !_pttWasDown) _pttToggleActive = !_pttToggleActive;
                    _pttWasDown = pressed;
                    if (!_clientSettings.VoiceChatEnabled) _pttToggleActive = false;
                    SetVoiceWanted(_pttToggleActive);
                }
                else
                {
                    _pttWasDown = pressed;
                    _pttToggleActive = false;
                    SetVoiceWanted(pressed);
                }
            }
            catch (Exception ex)
            {
                if (!_voiceErrorLogged)
                {
                    _voiceErrorLogged = true;
                    Log("sesli sohbet hatası: " + ex);
                }
            }
        }

        /// <summary>
        /// Menüdeki ses sohbeti ayarını RageCoop'un kendi ayarına yansıtır.
        /// RageCoop gelen sesi yalnızca Settings.Voice açıkken işler.
        /// </summary>
        private void SyncVoiceSetting()
        {
            try
            {
                if (_fSettings == null || _pVoiceEnabled == null) return;
                var settings = _fSettings.GetValue(null);
                if (settings == null) return;
                var current = _pVoiceEnabled.GetValue(settings, null) is bool b && b;
                var want = _clientSettings.VoiceChatEnabled;
                if (current == want) return;
                _pVoiceEnabled.SetValue(settings, want, null);
                SaveRageCoopSettings();
                Log("RageCoop ses ayarı eşitlendi: " + (want ? "açık" : "kapalı"));
            }
            catch (Exception ex)
            {
                LogThrottled("voice-sync", "ses ayarı eşitlenemedi: " + ex.Message);
            }
        }

        private void SetVoiceWanted(bool record)
        {
            EnsureVoiceWorker();
            if (_voiceWanted == record) return;
            _voiceWanted = record;
            _voiceSignal.Set();
        }

        private void EnsureVoiceWorker()
        {
            if (_voiceWorker != null) return;
            _voiceWorker = new Thread(VoiceWorkerLoop)
            {
                IsBackground = true,
                Name = "RageCoop Remake Voice"
            };
            _voiceWorker.Start();
        }

        private void VoiceWorkerLoop()
        {
            while (!_voiceWorkerStop)
            {
                try
                {
                    _voiceSignal.WaitOne(200);
                    if (_voiceWorkerStop) break;
                    var want = _voiceWanted;
                    var recording = IsVoiceRecording();
                    if (want && !recording)
                    {
                        if (_mVoiceStart != null) _mVoiceStart.Invoke(null, null);
                    }
                    else if (!want && recording)
                    {
                        if (_mVoiceStop != null) _mVoiceStop.Invoke(null, null);
                    }
                }
                catch (ThreadAbortException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!_voiceWorkerErrorLogged)
                    {
                        _voiceWorkerErrorLogged = true;
                        Log("ses kaydı iş parçacığı hatası: " + ex);
                    }
                }
            }
            try
            {
                if (IsVoiceRecording()) _mVoiceStop?.Invoke(null, null);
            }
            catch { }
        }

        private void EnsureVoiceInitialized()
        {
            if (_mVoiceInit == null || _mVoiceWasInitialized == null) return;
            // RageCoop tuş işleyicisi çalışırken _thread geçici olarak boş
            // gösterilir; o sırada Init çağırıp ikinci bir oynatma iş parçacığı
            // açmayalım.
            if (_rageKeyGuardActive) return;

            // RageCoop sunucudan çıkınca ses iş parçacığını iptal eder. Bazen
            // _thread alanı ölü iş parçacığı olarak kalır ve WasInitialized()
            // true döner; bu yüzden yeniden bağlanınca ses bir daha başlamaz.
            // Ölü iş parçacığı referansını temizleyip Init() çağır.
            try
            {
                if (_fVoiceThread != null)
                {
                    var thread = _fVoiceThread.GetValue(null) as Thread;
                    if (thread != null && !thread.IsAlive)
                        _fVoiceThread.SetValue(null, null);
                }
            }
            catch { /* alan adı değişmişse WasInitialized yeterli */ }

            if (!(bool)_mVoiceWasInitialized.Invoke(null, null))
                _mVoiceInit.Invoke(null, null);
        }

        private bool IsVoiceEnabled()
        {
            return _clientSettings.VoiceChatEnabled;
        }

        private bool IsChatFocused()
        {
            try
            {
                if (_fMainChat == null || _pChatFocused == null) return false;
                var chat = _fMainChat.GetValue(null);
                return chat != null && _pChatFocused.GetValue(chat, null) is bool focused && focused;
            }
            catch
            {
                return false;
            }
        }

        private bool IsVoiceRecording()
        {
            try
            {
                return _mVoiceIsRecording != null &&
                       (bool)_mVoiceIsRecording.Invoke(null, null);
            }
            catch
            {
                return false;
            }
        }

        private void StopVoiceRecording()
        {
            _voiceWanted = false;
            if (_mVoiceStop == null) return;
            try
            {
                if (IsVoiceRecording())
                {
                    EnsureVoiceWorker();
                    _voiceSignal.Set();
                }
            }
            catch { /* çıkışta ses aygıtı zaten kapanmış olabilir */ }
        }

        /// <summary>
        /// RageCoop'un kendi F9 script'i bas-konuş tuşuna basılınca
        /// Voice.StartRecording() çağrısını oyun iş parçacığında yapar; ses
        /// aygıtı açılırken bu kısa bir takılmaya yol açar. Aynı işleyici
        /// kayıt sürerken başka bir tuşa basılınca kaydı da keser.
        /// RageCoop'un KeyDown işleyicisini sarmalayıp yalnızca ses bölümünü
        /// atlarız: çağrı sırasında ses iş parçacığı alanı geçici olarak boş
        /// görünür. Kayıt başlatma/durdurma Companion'ın arka plan iş
        /// parçacığında yapılır.
        /// </summary>
        private void TryInstallRageKeyHook()
        {
            if (_rageKeyHookInstalled || _tMain == null) return;
            try
            {
                Type domainType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    domainType = asm.GetType("SHVDN.ScriptDomain", false);
                    if (domainType != null) break;
                }
                if (domainType == null) { LogRageHookSkip("SHVDN.ScriptDomain bulunamadı"); return; }

                const BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                var currentDomain = domainType.GetProperty("CurrentDomain", StaticAny)?.GetValue(null, null);
                if (currentDomain == null) { LogRageHookSkip("ScriptDomain yok"); return; }

                const BindingFlags InstanceAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                var running = domainType.GetProperty("RunningScripts", BindingFlags.Public | BindingFlags.Instance)
                    ?.GetValue(currentDomain, null) as Array;
                if (running == null) { LogRageHookSkip("RunningScripts yok"); return; }

                object targetScript = null;
                foreach (var item in running)
                {
                    if (item == null) continue;
                    var instance = item.GetType()
                        .GetProperty("ScriptInstance", BindingFlags.Public | BindingFlags.Instance)
                        ?.GetValue(item, null);
                    if (instance != null && instance.GetType() == _tMain)
                    {
                        targetScript = item;
                        break;
                    }
                }
                if (targetScript == null) { LogRageHookSkip("RageCoop.Client.Main scripti bulunamadı"); return; }

                var keyDownField = targetScript.GetType().GetField("KeyDown", InstanceAny);
                if (keyDownField == null) { LogRageHookSkip("KeyDown alanı bulunamadı"); return; }

                var original = keyDownField.GetValue(targetScript) as Delegate;
                if (original == null) { LogRageHookSkip("KeyDown işleyicisi boş"); return; }

                var handlers = original.GetInvocationList();
                MethodInfo rageMethod = null;
                object rageTarget = null;
                foreach (var h in handlers)
                {
                    if (h.Method.DeclaringType == _tMain &&
                        string.Equals(h.Method.Name, "OnKeyDown", StringComparison.Ordinal))
                    {
                        rageMethod = h.Method;
                        rageTarget = h.Target;
                        break;
                    }
                }
                if (rageMethod == null) { LogRageHookSkip("Main.OnKeyDown işleyicisi yok"); return; }

                _mRageOnKeyDown = rageMethod;
                _rageMainInstance = rageTarget;
                System.Windows.Forms.KeyEventHandler wrapper = OnRageCoopKeyDown;
                var merged = new List<Delegate>(handlers.Length + 1);
                var replaced = false;
                foreach (var h in handlers)
                {
                    if (h.Method == rageMethod && h.Target == rageTarget)
                    {
                        merged.Add(wrapper);
                        replaced = true;
                    }
                    else
                    {
                        merged.Add(h);
                    }
                }
                if (!replaced) merged.Add(wrapper);
                keyDownField.SetValue(targetScript, Delegate.Combine(merged.ToArray()));
                _rageKeyHookInstalled = true;
                Log("RageCoop bas-konuş işleyicisi sarıldı; ses kaydı arka planda yönetilecek.");
            }
            catch (Exception ex)
            {
                LogRageHookSkip(ex.Message);
            }
        }

        private void LogRageHookSkip(string reason)
        {
            if (_rageKeyHookErrorLogged) return;
            _rageKeyHookErrorLogged = true;
            Log("RageCoop ses tuşu işleyicisi sarılamadı (" + reason +
                "); bas-konuş takılması sürebilir.");
        }

        private void OnRageCoopKeyDown(object sender, System.Windows.Forms.KeyEventArgs e)
        {
            var guard = false;
            object savedThread = null;
            try
            {
                if (_fVoiceThread != null && (IsVoiceRecording() || IsGtaPttPressed()))
                {
                    var thread = _fVoiceThread.GetValue(null) as Thread;
                    if (thread != null)
                    {
                        savedThread = thread;
                        _rageKeyGuardActive = true;
                        _fVoiceThread.SetValue(null, null);
                        guard = true;
                    }
                }
            }
            catch
            {
                guard = false;
            }

            try
            {
                _mRageOnKeyDown?.Invoke(_rageMainInstance, new object[] { sender, e });
            }
            catch (Exception ex)
            {
                LogThrottled("rage-key", "RageCoop tuş işleyicisi: " + ex.Message);
            }
            finally
            {
                if (guard)
                {
                    try { _fVoiceThread.SetValue(null, savedThread); }
                    catch { }
                    _rageKeyGuardActive = false;
                }
            }
        }

        private static bool IsGtaPttPressed()
        {
            try { return Game.IsControlPressed(GTA.Control.PushToTalk); }
            catch { return false; }
        }

        // ------------------------------------------------------------------ sesli sohbet (F9)

        private WinKeys GetCustomPttKey()
        {
            var text = _clientSettings.PushToTalkKey;
            if (string.IsNullOrWhiteSpace(text)) return WinKeys.None;
            if (Enum.TryParse<WinKeys>(text.Trim(), true, out var key) &&
                Enum.IsDefined(typeof(WinKeys), key) && IsBindableKey(key))
                return key;
            return WinKeys.None;
        }

        private static bool IsBindableKey(WinKeys key)
        {
            switch (key)
            {
                case WinKeys.None:
                case WinKeys.ShiftKey:
                case WinKeys.LShiftKey:
                case WinKeys.RShiftKey:
                case WinKeys.ControlKey:
                case WinKeys.LControlKey:
                case WinKeys.RControlKey:
                case WinKeys.Menu:
                case WinKeys.LMenu:
                case WinKeys.RMenu:
                case WinKeys.LWin:
                case WinKeys.RWin:
                case WinKeys.LButton:
                case WinKeys.RButton:
                case WinKeys.MButton:
                case WinKeys.XButton1:
                case WinKeys.XButton2:
                case WinKeys.KeyCode:
                case WinKeys.IMEAccept:
                case WinKeys.IMEConvert:
                case WinKeys.IMEModeChange:
                case WinKeys.ProcessKey:
                case WinKeys.Packet:
                    return false;
                default:
                    return true;
            }
        }

        private bool IsPttPressed()
        {
            var key = GetCustomPttKey();
            if (key != WinKeys.None)
            {
                try { return Game.IsKeyPressed(key); }
                catch { return false; }
            }
            return IsGtaPttPressed();
        }

        private string GetPttDisplayName()
        {
            var key = GetCustomPttKey();
            return key != WinKeys.None ? key.ToString() : "GTA default (N)";
        }

        private void RebuildVoiceMenu()
        {
            try
            {
                SyncMenuStyle(_voiceMenu);
                _voiceMenu.Clear();

                var voiceItem = new NativeCheckboxItem("Voice Chat",
                    "Enable or disable voice chat.", IsVoiceEnabled());
                voiceItem.CheckboxChanged += (s, e) => SetVoiceEnabled(voiceItem.Checked);
                _voiceMenu.Add(voiceItem);

                var keyItem = new NativeItem("Push-to-Talk Key",
                    "Select this item and type a key name (for example N, B or V).");
                keyItem.AltTitle = GetPttDisplayName();
                keyItem.Activated += (s, e) => ChangePttKey();
                _voiceMenu.Add(keyItem);

                var resetItem = new NativeItem("Use GTA Push-to-Talk Key",
                    "Use the Push-to-Talk key bound in GTA V settings.");
                resetItem.AltTitle = GetCustomPttKey() == WinKeys.None ? "Active" : "Reset";
                resetItem.Activated += (s, e) =>
                {
                    _clientSettings.PushToTalkKey = "";
                    SaveClientSettings();
                    Notification.Show("~g~Push-to-Talk: GTA default key");
                    Log("bas-konuş tuşu GTA varsayılanına döndürüldü.");
                };
                _voiceMenu.Add(resetItem);

                var volumeItem = new NativeItem("Voice Volume",
                    "Loudness of the incoming voice chat. Select to change (25% steps).");
                volumeItem.AltTitle = _clientSettings.VoiceVolume + "%";
                volumeItem.Activated += (s, e) =>
                {
                    _clientSettings.VoiceVolume = NextVoiceVolume(_clientSettings.VoiceVolume);
                    SaveClientSettings();
                    ApplyVoiceVolume();
                    volumeItem.AltTitle = _clientSettings.VoiceVolume + "%";
                    Notification.Show("~g~Voice volume: " + _clientSettings.VoiceVolume + "%");
                };
                _voiceMenu.Add(volumeItem);

                var toggleItem = new NativeCheckboxItem("Push-to-Talk Toggle Mode",
                    "On: press once to start talking, press again to stop. Off: hold the key to talk.",
                    _clientSettings.PttToggleMode);
                toggleItem.CheckboxChanged += (s, e) =>
                {
                    _clientSettings.PttToggleMode = toggleItem.Checked;
                    _pttToggleActive = false;
                    _pttWasDown = false;
                    SaveClientSettings();
                };
                _voiceMenu.Add(toggleItem);

                var status = IsVoiceRecording()
                    ? "Recording (talking)"
                    : (IsVoiceEnabled()
                        ? (IsOnServer() ? "Ready" : "Enabled - connect to a server")
                        : "Disabled");
                _voiceMenu.Add(DisabledItem("Status: " + status,
                    "Push-to-Talk: " + GetPttDisplayName()));
            }
            catch (Exception ex)
            {
                Log("Voice Chat menüsü: " + ex.Message);
            }
        }

        private static int NormalizeVoiceVolume(int value)
        {
            if (value <= 0) return 100;
            if (value >= 100) return 100;
            return (value / 25) * 25;
        }

        private static int NextVoiceVolume(int current)
        {
            current = NormalizeVoiceVolume(current);
            return current <= 25 ? 100 : current - 25;
        }

        private void ApplyVoiceVolume()
        {
            if (_fVoiceProvider == null || _pVoiceVolume == null) return;
            try
            {
                var provider = _fVoiceProvider.GetValue(null);
                if (provider == null) return;
                var volume = NormalizeVoiceVolume(_clientSettings.VoiceVolume) / 100f;
                _pVoiceVolume.SetValue(provider, volume, null);
            }
            catch (Exception ex)
            {
                LogThrottled("voice-volume", "ses düzeyi ayarlanamadı: " + ex.Message);
            }
        }

        private void ChangePttKey()
        {
            var current = GetCustomPttKey();
            var defaultValue = current != WinKeys.None ? current.ToString() : "N";
            HideMenus();
            string input;
            try
            {
                input = Game.GetUserInput(WindowTitle.EnterMessage20, defaultValue, 20);
            }
            catch (Exception ex)
            {
                Log("bas-konuş tuşu penceresi açılamadı: " + ex.Message);
                return;
            }
            if (input == null) return; // iptal edildi
            input = input.Trim();
            if (input.Length == 0)
            {
                Notification.Show("~r~No key entered.");
                return;
            }
            if (!Enum.TryParse<WinKeys>(input, true, out var key) ||
                !Enum.IsDefined(typeof(WinKeys), key) || !IsBindableKey(key))
            {
                Notification.Show("~r~Unknown key: " + input);
                return;
            }

            _clientSettings.PushToTalkKey = key.ToString();
            SaveClientSettings();
            Log("bas-konuş tuşu: " + key);
            Notification.Show("~g~Push-to-Talk key: " + key);
        }

        private void SetVoiceEnabled(bool on)
        {
            try
            {
                _clientSettings.VoiceChatEnabled = on;
                SaveClientSettings();
                if (!on)
                {
                    _pttToggleActive = false;
                    _pttWasDown = false;
                }
                SyncVoiceSetting();
                if (on)
                {
                    if (IsOnServer()) EnsureVoiceInitialized();
                    Notification.Show("~g~Voice chat: ON");
                    Log("sesli sohbet açıldı.");
                }
                else
                {
                    StopVoiceRecording();
                    Notification.Show("~y~Voice chat: OFF");
                    Log("sesli sohbet kapatıldı.");
                }
            }
            catch (Exception ex)
            {
                Log("sesli sohbet ayarı değiştirilemedi: " + ex.Message);
            }
        }

        private void SaveRageCoopSettings()
        {
            try
            {
                if (_mSaveSettings == null)
                {
                    LogThrottled("save-settings-null", "RageCoop.SaveSettings bulunamadı; ayarlar kaydedilemedi.");
                    return;
                }
                var result = _mSaveSettings.Invoke(null, new object[] { null, null });
                if (result is bool ok && !ok)
                    LogThrottled("save-settings", "RageCoop ayarları diske yazılamadı.");
            }
            catch (Exception ex)
            {
                Log("RageCoop ayarları kaydedilemedi: " + ex.Message);
            }
        }

        private bool IsShowPlayerNameTag()
        {
            try
            {
                if (_fSettings != null && _pShowPlayerNameTag != null)
                {
                    var settings = _fSettings.GetValue(null);
                    if (settings != null && _pShowPlayerNameTag.GetValue(settings, null) is bool on)
                        return on;
                }
            }
            catch { }
            return true;
        }

        private void SetShowPlayerNameTag(bool on)
        {
            try
            {
                if (_fSettings != null && _pShowPlayerNameTag != null)
                {
                    var settings = _fSettings.GetValue(null);
                    if (settings != null)
                    {
                        _pShowPlayerNameTag.SetValue(settings, on, null);
                        SaveRageCoopSettings();
                    }
                }
                Notification.Show(on ? "~g~Player names: ON" : "~y~Player names: OFF");
                Log("oyuncu adları " + (on ? "açıldı." : "kapatıldı."));
            }
            catch (Exception ex)
            {
                Log("isim ayarı değiştirilemedi: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ görüntü ayarları (F9)

        private void RebuildDisplayMenu()
        {
            try
            {
                SyncMenuStyle(_displayMenu);
                _displayMenu.Clear();

                var namesItem = new NativeCheckboxItem("Show Player Names",
                    "Show other players' names above their heads.", IsShowPlayerNameTag());
                namesItem.CheckboxChanged += (s, e) => SetShowPlayerNameTag(namesItem.Checked);
                _displayMenu.Add(namesItem);

                var talkingItem = new NativeCheckboxItem("Show Talking Indicator",
                    "Show when you or another player is talking.", _clientSettings.ShowTalking);
                talkingItem.CheckboxChanged += (s, e) =>
                {
                    _clientSettings.ShowTalking = talkingItem.Checked;
                    SaveClientSettings();
                };
                _displayMenu.Add(talkingItem);

                var downloadsItem = new NativeCheckboxItem("Show Download Progress",
                    "Show the download progress of server files (MB and percent).",
                    _clientSettings.ShowDownloads);
                downloadsItem.CheckboxChanged += (s, e) =>
                {
                    _clientSettings.ShowDownloads = downloadsItem.Checked;
                    SaveClientSettings();
                };
                _displayMenu.Add(downloadsItem);

                var infoItem = new NativeCheckboxItem("Show Info HUD",
                    "Show FPS, speed and coordinates on screen.", _clientSettings.ShowInfoHud);
                infoItem.CheckboxChanged += (s, e) =>
                {
                    _clientSettings.ShowInfoHud = infoItem.Checked;
                    SaveClientSettings();
                };
                _displayMenu.Add(infoItem);
            }
            catch (Exception ex)
            {
                Log("Display menüsü: " + ex.Message);
            }
        }

        private void LoadClientSettings()
        {
            if (string.IsNullOrEmpty(_settingsPath)) return;
            try
            {
                if (!File.Exists(_settingsPath)) return;
                var serializer = new DataContractJsonSerializer(typeof(ClientCompanionSettings));
                using (var stream = File.OpenRead(_settingsPath))
                {
                    var loaded = serializer.ReadObject(stream) as ClientCompanionSettings;
                    if (loaded == null) return;
                    _clientSettings.PushToTalkKey = loaded.PushToTalkKey ?? "";
                    _clientSettings.ShowTalking = loaded.ShowTalking;
                    _clientSettings.ShowDownloads = loaded.ShowDownloads;
                    _clientSettings.ShowInfoHud = loaded.ShowInfoHud;
                    _clientSettings.VoiceVolume = NormalizeVoiceVolume(loaded.VoiceVolume);
                    if (loaded.SettingsVersion < 3)
                    {
                        // Eski ayar dosyasında yeni alanlar yok: ses sohbeti açık başlar.
                        _clientSettings.VoiceChatEnabled = true;
                        _clientSettings.PttToggleMode = false;
                        _clientSettings.SettingsVersion = 3;
                        SaveClientSettings();
                    }
                    else
                    {
                        _clientSettings.VoiceChatEnabled = loaded.VoiceChatEnabled;
                        _clientSettings.PttToggleMode = loaded.PttToggleMode;
                        _clientSettings.SettingsVersion = loaded.SettingsVersion;
                    }
                }
            }
            catch (Exception ex)
            {
                Log("istemci ayarları okunamadı: " + ex.Message);
            }
        }

        private void SaveClientSettings()
        {
            if (string.IsNullOrEmpty(_settingsPath)) return;
            try
            {
                var dir = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var serializer = new DataContractJsonSerializer(typeof(ClientCompanionSettings));
                using (var stream = new FileStream(_settingsPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    serializer.WriteObject(stream, _clientSettings);
                }
            }
            catch (Exception ex)
            {
                Log("istemci ayarları kaydedilemedi: " + ex.Message);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        /// <summary>Oyun penceresi ön planda mı? (Alt+Tab algılama)</summary>
        private static bool IsGameWindowFocused()
        {
            try
            {
                var hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;
                GetWindowThreadProcessId(hwnd, out var pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch
            {
                return true;
            }
        }

        // ------------------------------------------------------------------ indirme ilerlemesi ve HUD

        private void UpdateDownloads()
        {
            _activeDownloads.Clear();
            if (_fDownloads == null) return;
            try
            {
                var dict = _fDownloads.GetValue(null) as IDictionary;
                if (dict == null) return;

                long totalDone = 0;
                lock (dict)
                {
                    foreach (DictionaryEntry entry in dict)
                    {
                        var file = entry.Value;
                        if (file == null) continue;
                        var name = _pDlFileName != null
                            ? _pDlFileName.GetValue(file, null) as string
                            : null;
                        if (string.IsNullOrEmpty(name)) name = "file";
                        long length = 0;
                        long done = 0;
                        try
                        {
                            var lenObj = _pDlFileLength?.GetValue(file, null);
                            if (lenObj != null) length = Convert.ToInt64(lenObj, CultureInfo.InvariantCulture);
                        }
                        catch { }
                        try
                        {
                            var stream = _pDlStream?.GetValue(file, null) as Stream;
                            if (stream != null) done = stream.Position;
                        }
                        catch { }
                        if (done == 0 && _pDlFileWritten != null)
                        {
                            try
                            {
                                var writtenObj = _pDlFileWritten.GetValue(file, null);
                                if (writtenObj != null) done = Convert.ToInt64(writtenObj, CultureInfo.InvariantCulture);
                            }
                            catch { }
                        }
                        if (done < 0) done = 0;
                        if (length > 0 && done > length) done = length;

                        var id = 0;
                        try { id = Convert.ToInt32(entry.Key, CultureInfo.InvariantCulture); }
                        catch { }
                        _activeDownloads.Add(new DownloadSnapshot
                        {
                            Id = id,
                            Name = name,
                            Done = done,
                            Total = length
                        });
                        totalDone += done;
                    }
                }

                var currentIds = new HashSet<int>();
                foreach (var d in _activeDownloads)
                {
                    currentIds.Add(d.Id);
                    if (!_knownDownloads.ContainsKey(d.Id))
                    {
                        _knownDownloads[d.Id] = d.Name;
                        Log("indirme başladı: " + d.Name + " (" + FormatSize(d.Total) + ")");
                    }
                    else
                    {
                        _knownDownloads[d.Id] = d.Name;
                    }
                }

                if (_knownDownloads.Count > currentIds.Count)
                {
                    foreach (var id in _knownDownloads.Keys.ToList())
                    {
                        if (currentIds.Contains(id)) continue;
                        var name = _knownDownloads[id];
                        _knownDownloads.Remove(id);
                        if (IsOnServer() || IsConnecting() || _wasOnServer)
                        {
                            Log("indirme tamamlandı: " + name);
                            Notification.Show("~g~Download complete: " + ShortFileName(name));
                        }
                    }
                }

                var now = Environment.TickCount;
                if (_downloadSampleTime == 0)
                {
                    _downloadSampleTime = now;
                    _downloadSampleBytes = totalDone;
                }
                else
                {
                    var dt = unchecked(now - _downloadSampleTime);
                    if (dt >= 500)
                    {
                        var delta = totalDone - _downloadSampleBytes;
                        if (delta < 0) delta = 0;
                        _downloadSpeed = (float)(delta / (dt / 1000.0));
                        _downloadSampleTime = now;
                        _downloadSampleBytes = totalDone;
                    }
                }
            }
            catch
            {
                // indirme listesi okunamazsa HUD sessizce atlanır
            }
        }

        private void DrawOverlays()
        {
            try
            {
                if (Game.IsLoading || Game.IsPaused) return;
                if (!IsGameWindowFocused()) return;
                DrawDownloadOverlay();
                DrawPlayerOverlays();
                DrawLocalVoiceIndicator();
                DrawInfoOverlay();
            }
            catch (Exception ex)
            {
                if (!_overlayErrorLogged)
                {
                    _overlayErrorLogged = true;
                    Log("HUD çizim hatası: " + ex);
                }
            }
        }

        private void DrawDownloadOverlay()
        {
            if (!_clientSettings.ShowDownloads || _activeDownloads.Count == 0) return;

            const float x = 24f;
            var y = 28f;
            long totalDone = 0;
            long totalLength = 0;
            foreach (var d in _activeDownloads)
            {
                totalDone += d.Done;
                totalLength += d.Total;
            }

            var header = "Downloading server files (" + _activeDownloads.Count + ")";
            DrawText(header, new PointF(x, y), 0.4f, Color.FromArgb(255, 255, 210, 90), Alignment.Left);
            y += 30f;

            if (_activeDownloads.Count > 1 && totalLength > 0)
            {
                var totalPct = (int)Math.Max(0, Math.Min(100, totalDone * 100 / totalLength));
                DrawText("Total: " + FormatSize(totalDone) + " / " + FormatSize(totalLength) +
                         " (" + totalPct + "%)" + (_downloadSpeed > 0f
                             ? "   " + FormatSize((long)_downloadSpeed) + "/s"
                             : ""),
                    new PointF(x, y), 0.32f, Color.FromArgb(255, 190, 230, 255), Alignment.Left);
                y += 26f;
            }

            var shown = 0;
            foreach (var d in _activeDownloads)
            {
                if (shown >= 4)
                {
                    DrawText("+" + (_activeDownloads.Count - 4) + " more file(s)",
                        new PointF(x, y), 0.3f, Color.White, Alignment.Left);
                    break;
                }
                var pct = d.Total > 0
                    ? (int)Math.Max(0, Math.Min(100, d.Done * 100 / d.Total))
                    : 0;
                var line = ShortFileName(d.Name) + ": " + FormatSize(d.Done) + " / " +
                           FormatSize(d.Total) + " (" + pct + "%)";
                DrawText(line, new PointF(x + 10f, y), 0.3f, Color.White, Alignment.Left);
                y += 24f;
                shown++;
            }

            if (_activeDownloads.Count == 1 && _downloadSpeed > 0f)
            {
                DrawText("Speed: " + FormatSize((long)_downloadSpeed) + "/s",
                    new PointF(x, y), 0.28f, Color.FromArgb(255, 190, 230, 255), Alignment.Left);
            }
        }

        private void DrawInfoOverlay()
        {
            if (!_clientSettings.ShowInfoHud) return;
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            var pos = me.Position;
            var right = 1080f * GTA.UI.Screen.AspectRatio - 24f;
            var y = 28f;
            DrawText("FPS: " + Game.FPS.ToString("0", CultureInfo.InvariantCulture),
                new PointF(right, y), 0.32f, Color.FromArgb(255, 255, 210, 90), Alignment.Right);
            y += 26f;
            DrawText("Speed: " + (me.Speed * 3.6f).ToString("0", CultureInfo.InvariantCulture) + " km/h",
                new PointF(right, y), 0.32f, Color.White, Alignment.Right);
            y += 26f;
            DrawText("X " + pos.X.ToString("0.0", CultureInfo.InvariantCulture) +
                     "  Y " + pos.Y.ToString("0.0", CultureInfo.InvariantCulture) +
                     "  Z " + pos.Z.ToString("0.0", CultureInfo.InvariantCulture),
                new PointF(right, y), 0.3f, Color.FromArgb(255, 190, 230, 255), Alignment.Right);
        }

        private void DrawLocalVoiceIndicator()
        {
            if (!_clientSettings.ShowTalking) return;
            if (!IsOnServer() || !IsVoiceRecording() || IsChatFocused()) return;
            if (!IsVoiceEnabled()) return;
            var x = 540f * GTA.UI.Screen.AspectRatio;
            DrawText("TALKING  (" + GetPttDisplayName() + ")", new PointF(x, 1024f), 0.42f,
                Color.FromArgb(255, 130, 255, 140), Alignment.Center);
        }

        private void DrawPlayerOverlays()
        {
            var showNames = IsShowPlayerNameTag();
            var showTalking = _clientSettings.ShowTalking;
            if (!showNames && !showTalking) return;
            if (!IsOnServer() || _fPlayers == null || _fLocalPlayerId == null) return;

            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            var players = _fPlayers.GetValue(null) as IDictionary;
            if (players == null) return;
            var localId = Convert.ToInt32(_fLocalPlayerId.GetValue(null), CultureInfo.InvariantCulture);
            var screenWidth = 1080f * GTA.UI.Screen.AspectRatio;

            foreach (DictionaryEntry entry in players)
            {
                int id;
                try { id = Convert.ToInt32(entry.Key, CultureInfo.InvariantCulture); }
                catch { continue; }
                if (id == localId) continue;
                var player = entry.Value;
                if (player == null) continue;

                var synced = GetSyncedPlayer(player);
                var ped = GetTargetPed(player);
                if (ped == null || !ped.Exists() || !ped.IsVisible) continue;
                var distance = me.Position.DistanceTo(ped.Position);
                if (distance > 60f) continue;

                var speaking = IsPlayerSpeaking(synced);
                if (!showNames && !speaking) continue;

                var head = GetHeadPosition(synced, ped);
                var raw = GTA.UI.Screen.WorldToScreen(head);
                if (raw == PointF.Empty) continue;
                var x = raw.X * 1.5f;
                var y = raw.Y * 1.5f;
                if (x < 0f || x > screenWidth || y < 0f || y > 1080f) continue;

                var drewName = false;
                if (showNames)
                {
                    // RageCoop kendi isim etiketini çiziyorsa ikinci kez yazma.
                    var rageDrawsName = IsDisplayNameTag(player) && distance <= 40f;
                    if (!rageDrawsName)
                    {
                        DrawText(GetUsername(player), new PointF(x, y - 44f), 0.35f,
                            Color.White, Alignment.Center);
                        drewName = true;
                    }
                }

                if (showTalking && speaking)
                {
                    DrawText((drewName ? "" : GetUsername(player) + " ") + "[TALKING]",
                        new PointF(x, y - (drewName ? 20f : 26f)), 0.28f,
                        Color.FromArgb(255, 130, 255, 140), Alignment.Center);
                }
            }
        }

        private object GetSyncedPlayer(object player)
        {
            try
            {
                if (player == null) return null;
                var prop = _pPlayerCharacter ?? player.GetType().GetProperty("Character",
                    BindingFlags.Public | BindingFlags.Instance);
                return prop != null ? prop.GetValue(player, null) : null;
            }
            catch
            {
                return null;
            }
        }

        private bool IsPlayerSpeaking(object synced)
        {
            try
            {
                return synced != null && _pIsSpeaking != null &&
                       _pIsSpeaking.GetValue(synced, null) is bool speaking && speaking;
            }
            catch
            {
                return false;
            }
        }

        private bool IsDisplayNameTag(object player)
        {
            try
            {
                return _pDisplayNameTag == null ||
                       (_pDisplayNameTag.GetValue(player, null) is bool shown && shown);
            }
            catch
            {
                return true;
            }
        }

        private Vector3 GetHeadPosition(object synced, Ped ped)
        {
            try
            {
                if (synced != null && _pHeadPosition != null &&
                    _pHeadPosition.GetValue(synced, null) is Vector3 head &&
                    (head.X != 0f || head.Y != 0f || head.Z != 0f))
                    return head;
            }
            catch { }
            var pos = ped.Position;
            return new Vector3(pos.X, pos.Y, pos.Z + 0.85f);
        }

        private void DrawText(string text, PointF position, float scale, Color color, Alignment alignment)
        {
            if (string.IsNullOrEmpty(text)) text = " ";
            var label = _hudText;
            if (label == null)
            {
                label = new ScaledText(position, text, scale);
                _hudText = label;
            }
            label.Position = position;
            label.Text = text;
            label.Scale = scale;
            label.Color = color;
            label.Outline = true;
            label.Shadow = true;
            label.Alignment = alignment;
            label.Draw();
        }

        private static string ShortFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "file";
            var normalized = name.Replace('\\', '/');
            var slash = normalized.LastIndexOf('/');
            var shortName = slash >= 0 ? normalized.Substring(slash + 1) : normalized;
            return shortName.Length > 36 ? shortName.Substring(0, 33) + "..." : shortName;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes >= 1048576L)
                return (bytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024L)
                return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        // ------------------------------------------------------------------ sürüm uyumluluğu

        private string GetLastServerAddress()
        {
            try
            {
                if (_fSettings == null || _pLastServerAddress == null) return null;
                var settings = _fSettings.GetValue(null);
                return settings == null
                    ? null
                    : _pLastServerAddress.GetValue(settings, null) as string;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// F9 menüsündeki sunucu listesinde seçili sunucunun adresini ve
        /// sürümünü açarıklar. Kullanıcı Enter'a bastığında istemci sürümü
        /// hazır olur; elle bağlanmalar da uyumlu sürüm damgası gönderir.
        /// </summary>
        private static string StripGtaCodes(string text) =>
            string.IsNullOrEmpty(text) ? "" : Regex.Replace(text, "~[a-zA-Z]~", " ");

        private string GetSelectedServerAddress(out string serverVersion)
        {
            serverVersion = null;
            try
            {
                if (_fServersMenu == null) return null;
                if (!(_fServersMenu.GetValue(null) is NativeMenu menu) || !menu.Visible) return null;
                var item = menu.SelectedItem;
                if (item == null || !item.Enabled) return null;
                var description = StripGtaCodes(item.Description);
                if (string.IsNullOrWhiteSpace(description) ||
                    description.IndexOf("Version", StringComparison.OrdinalIgnoreCase) < 0)
                    return null;

                var versionMatch = Regex.Match(description, @"Version\s+([0-9][0-9A-Za-z.]*)",
                    RegexOptions.IgnoreCase);
                if (versionMatch.Success) serverVersion = versionMatch.Groups[1].Value;

                var addressMatch = Regex.Match(description, @"([0-9A-Za-z.\-]+|\[[0-9A-Fa-f:]+\]):(\d{1,5})");
                return addressMatch.Success ? addressMatch.Value : null;
            }
            catch
            {
                return null;
            }
        }

        private void UpdateManualVersion()
        {
            if (_fMainVersion == null || IsConnecting() || IsOnServer() ||
                _autoConnectAttemptActive || _autoConnectPending) return;

            // Her karede çalışır: RageCoop'un F9 sunucu listesi Enter'ı
            // işlediği karede sürüm damgası çoktan hazır olmalıdır.
            var selected = GetSelectedServerAddress(out var selectedVersion);
            if (!string.IsNullOrEmpty(selected))
            {
                _lastMenuAddress = selected;
                _lastMenuVersion = selectedVersion;
            }

            var last = GetLastServerAddress();
            string address;
            string version;
            if (!string.IsNullOrEmpty(selected))
            {
                address = selected;
                version = selectedVersion;
            }
            else
            {
                address = !string.IsNullOrEmpty(last) ? last : _lastMenuAddress;
                version = string.Equals(address, _lastMenuAddress, StringComparison.OrdinalIgnoreCase)
                    ? _lastMenuVersion
                    : null;
            }
            if (string.IsNullOrEmpty(address)) return;
            ApplyClientVersion(ChooseVersion(address, version));
        }

        private static System.Version ParseServerVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            var cut = text.IndexOfAny(new[] { '-', ' ', '+', '(' });
            if (cut > 0) text = text.Substring(0, cut);
            if (System.Version.TryParse(text, out var parsed)) return parsed;
            var parts = text.Split('.');
            if (parts.Length >= 2 &&
                int.TryParse(parts[0], out var major) && int.TryParse(parts[1], out var minor))
            {
                var build = 0;
                if (parts.Length > 2 && !int.TryParse(parts[2], out build)) build = 0;
                return new System.Version(major, minor, build);
            }
            return null;
        }

        private static bool IsLocalOrPrivateAddress(string address)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(address)) return false;
                var host = address;
                var colon = address.LastIndexOf(':');
                if (colon > 0) host = address.Substring(0, colon);
                host = host.Trim('[', ']');
                if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
                if (!IPAddress.TryParse(host, out var ip)) return false;
                if (IPAddress.IsLoopback(ip)) return true;
                var bytes = ip.GetAddressBytes();
                if (bytes.Length == 4)
                {
                    if (bytes[0] == 10) return true;
                    if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
                    if (bytes[0] == 192 && bytes[1] == 168) return true;
                    if (bytes[0] == 169 && bytes[1] == 254) return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Sunucu, kendi RageCoop sürümünün ilk üç hanesini bekler (ör. 1.5.4).
        /// Hedef sürüm biliniyorsa onu, değilse genel sunucular için 1.5.4,
        /// yerel/özel ağdaki kendi sunucularımız için gerçek sürümü seçer.
        /// </summary>
        private System.Version ChooseVersion(string address, string targetVersion)
        {
            var parsed = ParseServerVersion(targetVersion);
            if (parsed != null) return parsed;
            if (IsLocalOrPrivateAddress(address) && _realVersion != null) return _realVersion;
            return new System.Version(1, 5, 4);
        }

        private void ApplyClientVersion(System.Version version)
        {
            if (version == null || _fMainVersion == null) return;
            try
            {
                var current = _fMainVersion.GetValue(null) as System.Version;
                if (current != null && current.ToString() == version.ToString()) return;
                _fMainVersion.SetValue(null, version);
                Log("istemci sürüm damgası " + version + " olarak ayarlandı.");
            }
            catch (Exception ex)
            {
                Log("istemci sürümü ayarlanamadı: " + ex.Message);
            }
        }

        /// <summary>
        /// SHVDN 3.7'de Insert tuşu tüm scriptleri yeniden yükler. RageCoop
        /// bağlantı kesilirken özel kaynakları boşaltmak için bu tuşu yapay
        /// olarak gönderir; bu durum oyunu dondurur ve eski harita simgelerini
        /// (RageCoop'un temizleme sırası çalışamadan script iptal edilir) kalıcı
        /// bırakır. Etkin ayarı None yaparak yeniden yüklemeyi kapat.
        /// </summary>
        private void EnsureShvdnReloadDisabled()
        {
            try
            {
                var path = FindExistingFile("ScriptHookVDotNet.ini");
                if (path == null) return;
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
                        hasLegacy = true;
                    }
                }
                if (!hasBinding)
                {
                    lines = new List<string>(lines) { "ReloadKeyBinding=None" }.ToArray();
                    changed = true;
                }
                if (!hasLegacy)
                {
                    lines = new List<string>(lines) { "ReloadKey=Insert" }.ToArray();
                    changed = true;
                }
                if (changed)
                {
                    File.WriteAllLines(path, lines);
                    Log("ScriptHookVDotNet.ini: Insert ile script yeniden yükleme kapatıldı.");
                }
            }
            catch (Exception ex)
            {
                Log("ScriptHookVDotNet.ini düzeltilemedi: " + ex.Message);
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
                _teleportMenu.Opening += (s, e) => { SyncMenuStyle(_teleportMenu); RebuildTeleportMenu(); };
                _teleportMenu.Closing += (s, e) => _teleportMenu.Clear();

                _addonPedsMenu = new NativeMenu("RAGECOOP", "Addon Peds",
                    "Use the server's addon peds")
                {
                    MouseBehavior = MenuMouseBehavior.Disabled,
                    ItemCount = CountVisibility.Always
                };
                _addonPedsMenu.Width += 100f;
                _addonPedsMenu.Opening += (s, e) => { SyncMenuStyle(_addonPedsMenu); RebuildAddonPedsMenu(); };
                _addonPedsMenu.Closing += (s, e) => _addonPedsMenu.Clear();

                _voiceMenu = new NativeMenu("RAGECOOP", "Voice Chat",
                    "Voice chat settings")
                {
                    MouseBehavior = MenuMouseBehavior.Disabled,
                    ItemCount = CountVisibility.Always
                };
                _voiceMenu.Width += 100f;
                _voiceMenu.Opening += (s, e) => RebuildVoiceMenu();
                _voiceMenu.Closing += (s, e) => _voiceMenu.Clear();

                _displayMenu = new NativeMenu("RAGECOOP", "Display",
                    "Player names, talking indicator and downloads")
                {
                    MouseBehavior = MenuMouseBehavior.Disabled,
                    ItemCount = CountVisibility.Always
                };
                _displayMenu.Width += 100f;
                _displayMenu.Opening += (s, e) => RebuildDisplayMenu();
                _displayMenu.Closing += (s, e) => _displayMenu.Clear();

                // RageCoop'un kendi menüleriyle aynı görünüm: siyah şerit,
                // turuncu "RAGECOOP" yazısı ve ana menüyle aynı hizalama.
                ApplyMenuStyle(_teleportMenu, mainMenu);
                ApplyMenuStyle(_addonPedsMenu, mainMenu);
                ApplyMenuStyle(_voiceMenu, mainMenu);
                ApplyMenuStyle(_displayMenu, mainMenu);

                mainMenu.AddSubMenu(_teleportMenu);
                mainMenu.AddSubMenu(_addonPedsMenu);
                mainMenu.AddSubMenu(_voiceMenu);
                mainMenu.AddSubMenu(_displayMenu);
                _rcPool.Add(_teleportMenu);
                _rcPool.Add(_addonPedsMenu);
                _rcPool.Add(_voiceMenu);
                _rcPool.Add(_displayMenu);
                _menusInstalled = true;
                Log("F9 menüsüne Teleport to Player, Addon Peds, Voice Chat ve Display eklendi.");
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

        private void SyncMenuStyle(NativeMenu menu)
        {
            try
            {
                var mainMenu = _fMenu?.GetValue(null) as NativeMenu;
                ApplyMenuStyle(menu, mainMenu);
            }
            catch { }
        }

        /// <summary>RageCoop menüleriyle aynı şerit/yazı rengi ve hizalama.</summary>
        private static void ApplyMenuStyle(NativeMenu menu, NativeMenu mainMenu)
        {
            try
            {
                if (menu == null) return;
                if (menu.Banner != null) menu.Banner.Color = Color.FromArgb(225, 0, 0, 0);
                if (menu.BannerText != null) menu.BannerText.Color = Color.FromArgb(255, 165, 0);
                if (mainMenu != null) menu.Alignment = mainMenu.Alignment;
            }
            catch { }
        }

        private static string FormatDistance(float meters)
        {
            if (meters < 1000f)
                return Math.Round(meters).ToString(CultureInfo.InvariantCulture) + " m";
            return (meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
        }

        // ------------------------------------------------------------------ ışınlanma

        private void RebuildTeleportMenu()
        {
            try
            {
                SyncMenuStyle(_teleportMenu);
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

                var myPed = Game.Player.Character;
                var haveMyPos = myPed != null && myPed.Exists();
                var myPos = haveMyPos ? myPed.Position : Vector3.Zero;

                // En yakın oyuncuya tek tıkla ışınlanma.
                object nearest = null;
                var nearestDistance = float.MaxValue;
                foreach (var candidate in targets)
                {
                    var candidatePed = GetTargetPed(candidate);
                    var candidatePos = candidatePed != null && candidatePed.Exists()
                        ? candidatePed.Position : GetPosition(candidate);
                    if (candidatePos.X == 0f && candidatePos.Y == 0f && candidatePos.Z == 0f) continue;
                    var dist = haveMyPos ? myPos.DistanceTo(candidatePos) : 0f;
                    if (dist < nearestDistance)
                    {
                        nearestDistance = dist;
                        nearest = candidate;
                    }
                }
                var nearestItem = new NativeItem("Nearest Player",
                    nearest != null ? "Teleport to " + GetUsername(nearest) : "No player nearby.");
                if (nearest != null)
                {
                    nearestItem.AltTitle = FormatDistance(nearestDistance);
                    var nearestTarget = nearest;
                    nearestItem.Activated += (s, e) =>
                    {
                        HideMenus();
                        _queuedTeleportTarget = nearestTarget;
                    };
                }
                else
                {
                    nearestItem.Enabled = false;
                }
                _teleportMenu.Add(nearestItem);

                // Haritadaki hedef noktasına ışınlanma.
                Vector3 waypointPos;
                var waypoint = TryGetWaypoint(out waypointPos);
                var waypointItem = new NativeItem("Teleport to Waypoint",
                    waypoint ? "Teleport to the waypoint on your map." : "Set a waypoint on the map first.");
                if (waypoint)
                {
                    if (haveMyPos) waypointItem.AltTitle = FormatDistance(myPos.DistanceTo(waypointPos));
                    waypointItem.Activated += (s, e) =>
                    {
                        HideMenus();
                        _queuedWaypointTeleport = true;
                    };
                }
                else
                {
                    waypointItem.Enabled = false;
                }
                _teleportMenu.Add(waypointItem);

                foreach (var target in targets)
                {
                    var player = target;
                    var ped = GetTargetPed(player);
                    var inVehicle = ped != null && ped.Exists() && ped.IsInVehicle() &&
                                    ped.CurrentVehicle != null && ped.CurrentVehicle.Exists();
                    var item = new NativeItem(GetUsername(player),
                        inVehicle ? "In a vehicle - you will take a passenger seat" : "On foot");
                    var targetPos = ped != null && ped.Exists() ? ped.Position : GetPosition(player);
                    if (haveMyPos && (targetPos.X != 0f || targetPos.Y != 0f || targetPos.Z != 0f))
                        item.AltTitle = FormatDistance(myPos.DistanceTo(targetPos));
                    item.Activated += (s, e) =>
                    {
                        HideMenus();
                        // Menü olayının içinde oyun native'i çağırma; bir sonraki
                        // karede uygula. Böylece Enter tuşu menü geçişiyle çakışmaz.
                        _queuedTeleportTarget = player;
                    };
                    _teleportMenu.Add(item);
                }
            }
            catch (Exception ex)
            {
                Log("Teleport menüsü: " + ex.Message);
            }
        }

        private void ProcessQueuedTeleport()
        {
            if (_queuedWaypointTeleport)
            {
                _queuedWaypointTeleport = false;
                if (IsOnServer()) TeleportToWaypoint();
            }
            if (_queuedTeleportTarget == null) return;
            var target = _queuedTeleportTarget;
            _queuedTeleportTarget = null;
            if (!IsOnServer()) return;
            TeleportToPlayer(target);
        }

        private static bool TryGetWaypoint(out Vector3 position)
        {
            position = Vector3.Zero;
            try
            {
                if (World.WaypointBlip == null) return false;
                var wp = World.WaypointPosition;
                if (wp.X == 0f && wp.Y == 0f && wp.Z == 0f) return false;
                position = wp;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInOtherPlayersVehicle(Ped me, out Vehicle vehicle)
        {
            vehicle = null;
            try
            {
                if (me == null || !me.Exists() || !me.IsInVehicle()) return false;
                vehicle = me.CurrentVehicle;
                if (vehicle == null || !vehicle.Exists()) { vehicle = null; return false; }
                var driver = vehicle.Driver;
                if (driver != null && driver.Exists() && driver.Handle == me.Handle) return false;
                return true;
            }
            catch
            {
                vehicle = null;
                return false;
            }
        }

        private static void TryLeaveVehicle(Ped me)
        {
            try
            {
                me.Task.ClearAllImmediately();
                me.Task.LeaveVehicle((LeaveVehicleFlags)16);
            }
            catch { }
        }

        private void TeleportToWaypoint()
        {
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            if (me.IsDead)
            {
                Notification.Show("~r~You cannot teleport while dead.");
                return;
            }
            Vector3 waypointPos;
            if (!TryGetWaypoint(out waypointPos))
            {
                Notification.Show("~r~No waypoint set.");
                return;
            }
            if (IsInOtherPlayersVehicle(me, out _))
            {
                TryLeaveVehicle(me);
                _pendingWaypointActive = true;
                _pendingWaypointPos = waypointPos;
                _pendingWaypointExpires = Game.GameTime + 4000;
                Notification.Show("~y~Leaving the vehicle to teleport...");
                return;
            }
            TeleportNear(waypointPos, 1.5f, float.NaN, null);
            Notification.Show("~g~Teleported to waypoint.");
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
            var inVehicle = me.IsInVehicle() && me.CurrentVehicle != null && me.CurrentVehicle.Exists();

            // Başka bir oyuncunun aracında yolcuysak aracı taşıyamayız:
            // önce ineriz, sonra yaya olarak ışınlanırız.
            if (IsInOtherPlayersVehicle(me, out _))
            {
                Notification.Show("~y~Leaving the vehicle to teleport...");
                TryLeaveVehicle(me);
                _pendingTeleportTarget = target;
                _pendingTeleportExpires = Game.GameTime + 4000;
                _pendingTeleportNextHop = Game.GameTime + 600;
                _pendingTeleportHops = 0;
                return;
            }

            if (ped != null && ped.Exists())
            {
                if (ped.IsInVehicle() && ped.CurrentVehicle != null && ped.CurrentVehicle.Exists())
                {
                    var targetVehicle = ped.CurrentVehicle;
                    if (!inVehicle && TryEnterPassengerSeat(targetVehicle))
                    {
                        Notification.Show("~g~You joined " + name + "'s vehicle.");
                        return;
                    }

                    // Aracın yanına güvenli bir noktaya ışınlan: araç gövdesinin
                    // genişliği kadar yana, zemin yüksekliği düzeltilmiş olarak.
                    TeleportNear(targetVehicle.Position, 3.0f, float.NaN, targetVehicle);
                    Notification.Show(inVehicle
                        ? "~g~Teleported to " + name + "'s vehicle."
                        : "~y~" + name + "'s vehicle is full. Teleported nearby.");
                    return;
                }

                TeleportNear(ped.Position, 2.2f, ped.Heading, null);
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

            TeleportNear(fallback, 2.2f, float.NaN, null);
            Notification.Show("~g~Teleported to " + name + ".");
            _pendingTeleportTarget = target;
            _pendingTeleportExpires = Game.GameTime + TeleportRetryWindowMs;
            _pendingTeleportNextHop = Game.GameTime + TeleportRetryHopMs;
            _pendingTeleportHops = 0;
        }

        private void ProcessPendingTeleport()
        {
            var me = Game.Player.Character;
            if (_pendingWaypointActive)
            {
                if (!IsOnServer() || me == null || !me.Exists() || me.IsDead ||
                    Game.GameTime > _pendingWaypointExpires)
                {
                    _pendingWaypointActive = false;
                }
                else if (IsInOtherPlayersVehicle(me, out _))
                {
                    TryLeaveVehicle(me);
                }
                else
                {
                    TeleportNear(_pendingWaypointPos, 1.5f, float.NaN, null);
                    Notification.Show("~g~Teleported to waypoint.");
                    _pendingWaypointActive = false;
                }
            }

            if (_pendingTeleportTarget == null) return;

            if (!IsOnServer() || me == null || !me.Exists() || me.IsDead ||
                Game.GameTime > _pendingTeleportExpires)
            {
                _pendingTeleportTarget = null;
                return;
            }

            // Başkasının aracından inmeyi bekle.
            if (IsInOtherPlayersVehicle(me, out _))
            {
                if (Game.GameTime >= _pendingTeleportNextHop)
                {
                    _pendingTeleportNextHop = Game.GameTime + 500;
                    TryLeaveVehicle(me);
                }
                return;
            }

            var ped = GetTargetPed(_pendingTeleportTarget);
            if (ped != null && ped.Exists())
            {
                var inVehicle = me.IsInVehicle() && me.CurrentVehicle != null && me.CurrentVehicle.Exists();
                if (ped.IsInVehicle() && ped.CurrentVehicle != null && ped.CurrentVehicle.Exists())
                {
                    if (!inVehicle && TryEnterPassengerSeat(ped.CurrentVehicle))
                    {
                        Notification.Show("~g~You joined " + GetUsername(_pendingTeleportTarget) + "'s vehicle.");
                    }
                    else
                    {
                        TeleportNear(ped.CurrentVehicle.Position, 3.0f, float.NaN, ped.CurrentVehicle);
                    }
                }
                else if (inVehicle)
                {
                    TeleportNear(ped.Position, 3.0f, ped.Heading, null);
                }
                else if (me.Position.DistanceTo(ped.Position) > 4f)
                {
                    TeleportNear(ped.Position, 2.2f, ped.Heading, null);
                }
                _pendingTeleportTarget = null;
                return;
            }

            if (Game.GameTime >= _pendingTeleportNextHop && _pendingTeleportHops < 8)
            {
                _pendingTeleportHops++;
                _pendingTeleportNextHop = Game.GameTime + TeleportRetryHopMs;
                TeleportNear(GetPosition(_pendingTeleportTarget), 2.2f, float.NaN, null);
            }
        }

        /// <summary>
        /// Işınlanma noktasını güvenli seçer: araç varsa gövdenin yanına, yaya
        /// hedefte hedefin arkasına. Zemin yüksekliği varsa Z düzeltilir.
        /// Araçtayken sürücüysek araç da birlikte taşınır (KEEP_VEHICLE).
        /// </summary>
        private static void TeleportNear(Vector3 position, float distance, float headingDegrees, Vehicle besideVehicle)
        {
            var player = Game.Player.Character;
            if (player == null || !player.Exists()) return;

            if (IsInOtherPlayersVehicle(player, out _)) return;

            Vector3 spot;
            if (besideVehicle != null && besideVehicle.Exists())
            {
                var half = 2.0f;
                try
                {
                    besideVehicle.Model.GetDimensions(out var min, out var max);
                    half = Math.Max(Math.Abs(min.X), Math.Abs(max.X)) + 1.4f;
                    if (half < 2.0f) half = 2.0f;
                }
                catch { }
                spot = besideVehicle.Position + besideVehicle.RightVector * half;
            }
            else
            {
                var d = distance <= 0f ? 2.0f : distance;
                if (!float.IsNaN(headingDegrees))
                {
                    var rad = headingDegrees * Math.PI / 180.0;
                    var forward = new Vector3((float)(-Math.Sin(rad)), (float)Math.Cos(rad), 0f);
                    spot = position - forward * d;
                }
                else
                {
                    spot = position + new Vector3(d, 0f, 0f);
                }
            }

            // Zemin yüksekliği hedefe yakınsa kullan (bina içi/kat farkında dokunma).
            try
            {
                float ground;
                if (World.GetGroundHeight(new Vector3(spot.X, spot.Y, spot.Z + 3f), out ground) &&
                    ground > -100f && Math.Abs(ground - position.Z) < 8f)
                    spot.Z = ground + 0.5f;
            }
            catch { }

            var vehicle = player.CurrentVehicle;
            var inVehicle = player.IsInVehicle() && vehicle != null && vehicle.Exists();
            if (inVehicle)
            {
                // Sürücüyken araç ve içindekiler birlikte ışınlanır.
                try { player.Task.ClearAllImmediately(); } catch { }
                Function.Call(Hash.SET_PED_COORDS_KEEP_VEHICLE,
                    player.Handle, spot.X, spot.Y, spot.Z);
                try
                {
                    vehicle.Velocity = Vector3.Zero;
                    vehicle.IsPositionFrozen = false;
                }
                catch { }
                player.Velocity = Vector3.Zero;
                return;
            }

            try
            {
                player.Task.ClearAllImmediately();
                player.CancelRagdoll();
            }
            catch { }
            player.IsPositionFrozen = false;
            player.PositionNoOffset = spot;
            player.Velocity = Vector3.Zero;
        }

        private static bool TryEnterPassengerSeat(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists()) return false;

            var player = Game.Player.Character;
            if (player == null || !player.Exists() || player.IsDead) return false;

            if (player.IsInVehicle() && player.CurrentVehicle != null &&
                player.CurrentVehicle.Handle == vehicle.Handle)
                return true;

            // Hareketli aracın yolcu koltuğuna zorla girmek takılmaya yol açar.
            try { if (vehicle.Speed > 2f) return false; } catch { }

            try
            {
                for (var i = 0; i < vehicle.PassengerCapacity; i++)
                {
                    var seat = (VehicleSeat)i;
                    if (vehicle.GetPedOnSeat(seat) != null) continue;

                    player.Task.ClearAllImmediately();
                    player.SetIntoVehicle(vehicle, seat);
                    return player.IsInVehicle(vehicle);
                }
            }
            catch { }

            return false;
        }

        // ------------------------------------------------------------------ addon pedler

        private void RebuildAddonPedsMenu()
        {
            try
            {
                SyncMenuStyle(_addonPedsMenu);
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

            var current = Game.Player.Character;

            if (_pendingModelReset)
            {
                _pendingModelReset = false;
                _nextModelChangeAt = Game.GameTime + ModelChangeCooldownMs;
                try
                {
                    // Kendi özgün modelimize dön (yoksa Michael).
                    var restore = _originalModelHash != 0 ? _originalModelHash : (int)PedHash.Michael;
                    var normal = new Model(restore);
                    if (!normal.IsValid || !normal.IsInCdImage)
                        normal = new Model(PedHash.Michael);
                    normal.Request(1000);
                    Game.Player.ChangeModel(normal);
                    _originalModelHash = 0;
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
                if (_originalModelHash == 0 && current != null && current.Exists())
                    _originalModelHash = current.Model.Hash;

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
                var prop = _pPlayerUsername ?? player.GetType().GetProperty("Username",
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
                var prop = _pPlayerPosition ?? player.GetType().GetProperty("Position",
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
                var character = _pPlayerCharacter ?? player.GetType().GetProperty("Character",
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

        /// <summary>
        /// Oyun klasörü kökleri. SHVDN'de ScriptsLocation "scripts" olduğu için
        /// BaseDirectory oyun kökü yerine "scripts" klasörü olabilir; bu yüzden
        /// "scripts" klasörünün üst dizini de aday olarak eklenir ve GTA5.exe
        /// içeren dizin (oyun kökü) önce döndürülür.
        /// </summary>
        private static IEnumerable<string> GameDirectories()
        {
            var candidates = new List<string>();
            foreach (var raw in new[]
                     {
                         AppDomain.CurrentDomain.BaseDirectory,
                         Directory.GetCurrentDirectory()
                     })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string full;
                try { full = Path.GetFullPath(raw); }
                catch { continue; }
                candidates.Add(full);

                try
                {
                    var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(Path.GetFileName(trimmed), "scripts", StringComparison.OrdinalIgnoreCase))
                    {
                        var parent = Path.GetDirectoryName(trimmed);
                        if (!string.IsNullOrEmpty(parent)) candidates.Add(parent);
                    }
                }
                catch { }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in candidates
                         .OrderByDescending(c =>
                         {
                             try
                             {
                                 return File.Exists(Path.Combine(c, "GTA5.exe")) ||
                                        File.Exists(Path.Combine(c, "GTA5_Enhanced.exe"));
                             }
                             catch { return false; }
                         })
                         .ThenBy(c => string.Equals(Path.GetFileName(
                             c.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                             "scripts", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
            {
                if (seen.Add(dir)) yield return dir;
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

        private static string ResolveDataPath(string fileName)
        {
            foreach (var root in GameDirectories())
            {
                try
                {
                    var dir = Path.Combine(root, "scripts", "RageCoop", "Data");
                    if (Directory.Exists(dir)) return Path.Combine(dir, fileName);
                }
                catch { }
            }
            foreach (var root in GameDirectories())
            {
                try
                {
                    var dir = Path.Combine(root, "scripts", "RageCoop", "Data");
                    Directory.CreateDirectory(dir);
                    return Path.Combine(dir, fileName);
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
        private sealed class ClientCompanionSettings
        {
            [DataMember(Name = "pushToTalkKey")]
            public string PushToTalkKey { get; set; } = "";

            [DataMember(Name = "showTalking")]
            public bool ShowTalking { get; set; } = true;

            [DataMember(Name = "showDownloads")]
            public bool ShowDownloads { get; set; } = true;

            [DataMember(Name = "showInfoHud")]
            public bool ShowInfoHud { get; set; } = false;

            [DataMember(Name = "voiceVolume")]
            public int VoiceVolume { get; set; } = 100;

            [DataMember(Name = "voiceChatEnabled")]
            public bool VoiceChatEnabled { get; set; } = true;

            [DataMember(Name = "pttToggleMode")]
            public bool PttToggleMode { get; set; } = false;

            [DataMember(Name = "settingsVersion")]
            public int SettingsVersion { get; set; } = 3;
        }

        private sealed class DownloadSnapshot
        {
            public int Id;
            public string Name;
            public long Done;
            public long Total;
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
