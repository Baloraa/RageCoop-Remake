# RageCoop Remake v3.2.0

GTA V Legacy için arkadaş-arası co-op launcher'ı. Oyun içi senkronizasyon
**RageCoop** (RAGECOOP-V "Legacy" 1.5.12.15) ile, mod dağıtımı ve sunucu yönetimi
eski **GTACoop Remake** launcher'ının tüm özellikleriyle yapılır. Arayüz siyah-altın
temalıdır; diller: Türkçe, English, Русский.

> Eski GTACoop sürümü `legacy-gtacoop` dalında korunur.

## Öne çıkanlar

- **Tek tıkla istemci kurulumu**: Oyun sekmesi → *İstemciyi Kur / Güncelle*.
  Gömülü RageCoop istemcisini `scripts\RageCoop\` altına, yardımcı scripti
  (`RageCoop.Remake.Client.dll` + LemonUI) `scripts\` altına ve ScriptHookVDotNet
  3.7.0-nightly.219 dosyalarını oyun köküne kurar (mevcut dosyalar `.bak` olarak yedeklenir).
- **Otomatik bağlanma**: *Bağlan ve Oyna* veya *Sunucumu Başlat ve Gir* dediğinizde
  oyun açılınca sunucuya kendiliğinden girilir; F9 → Connect'e gerek kalmaz.
- **Oyun içi F9 menüleri**: **Teleport to Player** (bir oyuncuya ışınlanma; mesafe
  gösterilir, oyuncu araçtaysa ilk boş yan koltuğa geçme), **Addon Peds** (sunucunun
  addon pedlerine geçme, normal modele dönme), **Voice Chat** (aç/kapat, bas-konuş
  tuşu, gelen ses düzeyi) ve **Display** (oyuncu adları, konuşma göstergesi, indirme
  ilerlemesi, bilgi HUD'u) RageCoop menüsüne eklenir.
- **Sesli sohbet**: Oyun sekmesinden ve Sunucum sekmesinden açılır/kapatılır.
  Oyunda GTA V'deki *Push to Talk* tuşunu (Ayarlar → Klavye/Fare) veya özel bir
  tuşu basılı tutarak konuşun. Konuşurken `TALKING`, diğer oyuncularda `[TALKING]`
  göstergesi görünür.
- **İndirme HUD'u**: Sunucu dosyaları inerken dosya adı, boyut (KB/MB), yüzde ve hız
  gösterilir. İsteğe bağlı **Bilgi HUD'u** FPS, hız ve koordinatları gösterir.
- **Addon Peds sekmesi** sol menüde her zaman görünür; AddonPed+ uygulamasını buradan açabilirsiniz.
- **RageCoop sunucusu**: Sunucum sekmesinden RageCoop.Server başlatılır; ayarlar
  `Settings.xml` olarak yazılır (port, ad, açıklama, mod, maks. oyuncu, ses,
  hava/saat senkronu, **herkese açık listeleme**).
- **Sunucu Tarayıcı**: Canlı RageCoop master listesi (`masterserver.ragecoop.com`),
  oyuncu sayısı, mod, sürüm, ülke/dil, açıklama, P2P/ZeroTier notu, doğrudan bağlanma.
- **Mod desteği (kesilmedi)**:
  - Sunucudaki `Addons` klasöründeki her şey bağlanan oyunculara otomatik iner.
  - DLC junction paketleri, OIV paketleri, script/ASI, Addon Ped+ desteği.
  - Manifest + SHA-256 doğrulama, ilerleme çubuğu, çakışma denetimi.
  - Oturum modu: oyundan çıkınca sunucu modları otomatik kaldırılır (isteğe bağlı).
  - Sunucu yedeği al / geri yükle, silinen dosya yedekleri.
- **Bağlantı kolaylıkları**: Kısa kod (ntfy), RC1 uzun davet kodu, Bore relay
  (UDP↔TCP köprüsü), UPnP, güvenlik duvarı kuralları, port kontrolü, sunucu profilleri.
- **Sunucu Modu (VDS)**: Launcher kapansa da RageCoop sunucusu + mod senkron sunucusu
  çalışmaya devam eder; RAM sınırı ve otomatik yeniden başlatma vardır.
- **Diğer sekmeler**: Bileşenler (ScriptHookV/SHVDN/OpenIV.asi/RageOpenV), P2P Paylaşım,
  Arayüz Tasarımı (HUD), Tek Oyunculu, Günlük / Araçlar (destek paketi), Hakkında.

## Gereksinimler

- Windows 10/11 x64, .NET 8 Desktop Runtime (launcher).
- **GTA V Legacy** (Enhanced desteklenmez; ScriptHookVDotNet 3 sınırı).
- ScriptHookV: `ScriptHookV.dll` ve `dinput8.dll` (ücretsiz, dev-c.com). Bileşenler
  sekmesinden de kurulabilir. Launcher oyunu `-nobattleye` ile başlatır.
- RageCoop.Server .NET 6 hedefler; `runtimeconfig` "LatestMajor" ile .NET 8 üzerinde de çalışır.

## Hızlı başlangıç

1. `RageCoop.Launcher.exe` dosyasını açın, GTA V klasörünü seçin.
2. **Oyun** sekmesinde *İstemciyi Kur / Güncelle* ve *Bileşenleri Yönet* ile
   ScriptHookV/SHVDN/OpenIV.asi durumunu tamamlayın.
3. **Sunucum** sekmesinde sunucu adı, port (varsayılan UDP 4499), mod, motd ve
   gerekirse *Herkese açık listele* seçeneğini ayarlayın; `Addons` klasörüne
   modlarınızı ekleyin.
4. *Sunucuyu Başlat ve Gir* (veya *Sunucuyu Başlat*, ardından arkadaşlarınız
   **Sunucular** sekmesinden kısa kod / RC1 kod ile bağlanır).
5. Oyun açıldığında launcher sunucuya kendiliğinden bağlanır (adres, oyuncu adı,
   şifre ve sesli sohbet tercihi oyun başlamadan yazılır). İsterseniz **F9** ile
   RageCoop menüsünü açabilirsiniz: *Teleport to Player*, *Addon Peds*,
   *Voice Chat*, *Display* ve *Disconnect* burada. Sesli sohbet açıksa oyunda
   GTA V'deki *Push to Talk* tuşunu (veya özel tuşunuzu) basılı tutarak konuşun.

## Mod desteği nasıl çalışır?

- Sunucu sahibi modları `Sunucum` → *Sunucu Klasörlerini Aç* → `Addons` içine koyar.
- Arkadaş bağlanırken launcher `SyncServer` üzerinden modları indirir, oyuna uygular
  ve oyunu başlatır. Çıkışta *oturum modu* açıksa modlar temizlenir.
- Genel RageCoop sunucularında (tarayıcıdan seçilenler) SyncServer olmadığı için
  mod senkronizasyonu atlanır ve oyun modsuz başlar.

## Bilinen sınırlar

- GTA V Enhanced desteklenmiyor.
- RageCoop istemcisinin oyun içi menü renkleri resmî ikili dosyada sabittir.
- Tarayıcıdaki genel sunucular için mod senkronu yoktur.
- Oyun içi doğrulama bu makinede yapılamadı (GTA V oturumu açılmadı).

## Lisans

GNU GPL v3 (`LICENSE.md`). Üçüncü taraf bileşenler: `THIRD-PARTY-NOTICES.md`.
