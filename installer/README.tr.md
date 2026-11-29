# Vyxum kurulum dosyası

`VyxumSetup-<sürüm>.exe`, [Inno Setup 6](https://jrsoftware.org/isinfo.php) ile üretilen tek bir kurulum programıdır (karar V-36). Inno Setup yalnızca derleme bilgisayarında ve CI'da gerekir; ürüne girmez.

## Bu bilgisayarda derleme

Gerekenler (Windows x64):

- .NET 10 SDK (`global.json`)
- Node.js 22
- Inno Setup 6 (`ISCC.exe`, `Program Files (x86)\Inno Setup 6` içinde ya da `PATH` üzerinde)

```powershell
./installer/build-installer.ps1
```

Çıktı: `artifacts/installer/VyxumSetup-<sürüm>.exe`.

Seçenekler:

| Seçenek | Anlamı |
|---|---|
| `-Version 1.2.3` | Ürün sürümü. Varsayılan: `Directory.Build.props` içindeki `<Version>` (tek sürüm kaynağı). |
| `-OutputDir <yol>` | Kurulum dosyasının yazılacağı klasör. |
| `-SkipCompile` | Yalnızca uygulamaları `artifacts/publish` içine yayımlar; Inno Setup çalıştırmaz. |
| `-ModulesRepo <yol>` | Ek modül reposunun klasörü. Varsayılan: bu reponun yanındaki `../vyxum-pro`, varsa. |
| `-CoreOnly` | `../vyxum-pro` olsa bile yalnızca açık çekirdekle kurulum dosyası üretir. |

Betik web arayüzünü derler (`npm ci`, `npm run build`), Host, Agent ve Desktop'ı yayımlar (Release, win-x64, self-contained, klasör olarak) ve `artifacts/publish/{web,agent,desktop}` içine koyar, sonucu denetler (`wwwroot/index.html`, `WebView2Loader.dll`) ve `ISCC` çalıştırır.

Ek modüller: modül reposundaki her `src/*/Vyxum.Modules.*/Vyxum.Modules.*.csproj` `web/modules/<ad>` içine yayımlanır. Sunucuda zaten bulunan dosyalar modül klasörüne konmaz. Sunucu açılırken her `modules/<ad>/<ad>.dll` dosyasını, ortak derlemeleri sunucudan alan ayrı bir yükleme bağlamında yükler; ayar gerekmez. Lisans isteyen modül, lisans yüklenene kadar kilitli kalır. Modül reposunda `THIRD-PARTY-NOTICES.txt` bulunmalıdır; kurulum dosyasında çekirdeğin bildirimlerinin sonuna eklenir.

## Kurulum dosyası ne yapar

- Windows 10 ya da 11, 64 bit gerektirir. `MinVersion=10.0.14393` (Windows 10 sürüm 1607, .NET 10'un desteklediği en eski Windows) ve `ArchitecturesAllowed=x64compatible`, kurulumu Windows 7, 8, 8.1'de ve 32 bit Windows'ta hiçbir dosya kopyalanmadan durdurur; mesaj (Türkçe ve İngilizce) `[Messages]` bölümündedir.
- `Program Files\Vyxum` içine kurar (`Web\`, `Agent\`, `Vyxum.exe`); yönetici hakkı ister; Türkçe ve İngilizce (Windows diline göre seçilir).
- `%ProgramData%\Vyxum\vyxum.json` dosyasını yalnızca yoksa oluşturur (varsayılan adres `http://localhost:5000`), sonra `Vyxum.Host.exe --ensure-agent-key` çalıştırır; bu, anahtar yoksa web uygulaması ve agent için rastgele bir agent anahtarı ekler.
- **Vyxum Web** ve **Vyxum Agent** Windows servislerini kaydeder (otomatik başlar); her biri LocalSystem yerine kendi sanal hesabıyla çalışır (`NT SERVICE\Vyxum Web`, `NT SERVICE\Vyxum Agent`).
- `%ProgramData%\Vyxum` klasörüne yalnızca SYSTEM, yöneticiler, web servisi (değiştirme) ve agent servisi (okuma) erişebilir; klasör artık her kullanıcıya okuma veren ProgramData haklarını devralmaz. Kurtarma: 5 saniye sonra yeniden başlat, üç kez; süreç kendi isteğiyle hata koduyla çıksa da uygulanır (Web, sihirbazda veritabanı değişince bunu bilerek yapar).
- **Yerel ağ erişimi (isteğe bağlı görev, varsayılan kapalı):** "Telefonların ve yerel ağdaki diğer bilgisayarların Vyxum'u açmasına izin ver". İşaretliyse kurulum `Vyxum.Host.exe --set-network-access on` çalıştırır (`vyxum.json` içinde `Urls` değerini `http://0.0.0.0:<port>` yazar, bağlantı noktası korunur) ve "Vyxum" Windows Güvenlik Duvarı kuralını ekler (gelen TCP 5000, `remoteip=localsubnet`, etki alanı ve özel profiller). İşaretsizse `Urls` `http://localhost:<port>` olur ve kural kaldırılır. Güncelleme önceki seçimi korur (hatırlanan görev veya mevcut `Urls`). Kaldırma kuralı siler. Agent'ın `ServerUrl` değeri localhost kalır.
- Masaüstü ve başlat menüsü kısayolları oluşturur, sonunda Vyxum'u açmayı önerir.
- **Güncelleme:** yeni kurulum dosyası çalıştırılır. İki servisi durdurur, `vyxum.db` dosyasını (ve `-wal`/`-shm`) `%ProgramData%\Vyxum\backups\vyxum-<tarih>-before-setup-<eski sürüm>.db` olarak yedekler, dosyaları değiştirir, servisleri başlatır. `vyxum.json` içindeki mevcut ayarlar hiç değişmez; yalnızca eksik agent anahtarı eklenir.
- **Kaldırma:** servisleri durdurup siler, program dosyalarını kaldırır. `%ProgramData%\Vyxum` içindeki veriler, sonda sorulan soruya "Evet" denmedikçe kalır (varsayılan "Hayır").

## Dosyalar

- `vyxum.iss` Inno Setup betiği (BOM'lu UTF-8; böyle kalmalı).
- `vyxum.default.json` varsayılan ortak ayarlar.
- `THIRD-PARTY-NOTICES.txt` pakete giren bileşenlerin lisansları.
