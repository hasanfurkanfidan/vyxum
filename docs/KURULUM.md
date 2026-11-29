# Vyxum kurulumu

[English](INSTALL.md)

Bu kılavuz Vyxum'u bir Windows bilgisayara kuracak kişi içindir. Teknik bilgi gerekmez. Kurulum yaklaşık 15 dakika sürer.

## 1. Gerekenler

- Windows 10 ya da 11, 64 bit yüklü bir bilgisayar. Windows 7, 8 ve 8.1 desteklenmez; bu sürümlerde kurulum dosyası bir şey kurmadan bir uyarıyla durur. Windows'un sürümünü görmek için Başlat'a sağ tıklayın ve **Sistem**'i açın: "Windows belirtimleri" altında sürüm, "Sistem türü" satırında "64 bit işletim sistemi" yazmalıdır.
- Bu bilgisayarda yönetici hesabı. Kurulum sırasında Windows onayınızı isteyecek.
- Terazi: seri kablo ya da USB-seri kablo ile bağlı bir terazi, ya da ağdaki bir terazi (IP adresi ve port).

Hepsi bu kadar. Vyxum için internet bağlantısı, veritabanı sunucusu ya da başka bir program gerekmez. Kurulum sırasında hiçbir şey indirilmez.

## 2. Kurulum

1. Size verilen `VyxumSetup-<sürüm>.exe` dosyasına çift tıklayın.
2. Windows **"Windows bilgisayarınızı korudu"** uyarısı gösterebilir. Bunun nedeni kurulum dosyasının henüz dijital olarak imzalanmamış olmasıdır. Devam etmek güvenlidir: **Ek bilgi**, ardından **Yine de çalıştır** seçeneğine tıklayın.
3. Windows, uygulamanın bilgisayarda değişiklik yapmasına izin verip vermediğinizi sorar. **Evet** deyin.
4. Kurulum sihirbazını izleyin. Genellikle sizden bir seçim istemez. Şunları yapar:
   - Vyxum'u `C:\Program Files\Vyxum` klasörüne kopyalar;
   - **Vyxum Web** ve **Vyxum Agent** adında iki Windows hizmeti kurar. Bu hizmetler Windows her açıldığında kendiliğinden başlar;
   - masaüstüne ve Başlat menüsüne **Vyxum** simgesi koyar.
5. Kurulum bitince **Vyxum'u aç** kutusu işaretliyse Vyxum açılır. **Son** düğmesine tıklayın.

Kurulum sihirbazı dil sorarsa Türkçe ya da English seçin.

## 3. İlk açılış: kurulum sihirbazı

Vyxum ilk kez açıldığında bir kurulum sihirbazı çıkar. Beş adımı vardır: **Veritabanı**, **Terazi**, **Firma**, **Lisans** ve **Ürünler**. İleri gitmek için **İleri**, geri dönmek için **Geri** düğmesini kullanın.

Kurulum sihirbazı yalnızca Vyxum'un kurulu olduğu bilgisayardan yapılabilir.

**1. adım: Veritabanı.** Soru: "Kayıtlar nerede saklansın?" **Bu bilgisayarda sakla (önerilir)** seçili kalsın ve **İleri**'ye tıklayın. Başka bir şey yapmanız gerekmez.

Yalnızca kurumunuzda SQL Server varsa **Gelişmiş: SQL Server** bölümünü açın, bilgi işlem biriminizin verdiği bağlantı dizesini girin ve **Bağlantıyı dene** düğmesine tıklayın. Deneme başarılı olmadan devam edemezsiniz.

**2. adım: Terazi.** Vyxum teraziyi kendi başına arar. Teraziniz açık ve bağlı olsun. Vyxum her seri portu olağan ayarlarla dener. Teraziye yalnızca okuma komutları gönderir; teraziyi hiçbir şekilde değiştirmez.

- Terazi bulunursa teraziye bir şey koyun. Ekrandaki ağırlık değişiyorsa **Bu terazi doğru** düğmesine tıklayın.
- Terazi bulunamazsa kablonun ve terazinin açık olduğunu kontrol edip **Tekrar ara** düğmesine tıklayın.
- Yine olmazsa **Elle ayarla** düğmesine tıklayın ve terazinin menüsündeki ayarları girin. Ağdaki bir terazi için IP adresini ve portunu yazın.
- **Atla** düğmesine basıp teraziyi daha sonra Ayarlar, Cihazlar bölümünden de ekleyebilirsiniz.

**3. adım: Firma.** Firma adını yazın ve **İleri**'ye tıklayın. Firma adı ekranlarda ve raporlarda görünür.

**4. adım: Lisans.** Lisans dosyanız varsa **Lisans dosyası yükle** seçeneğini işaretleyin, **Dosya seç** ile `.vxlic` dosyasını seçin. Yoksa **Ücretsiz devam et** seçili kalsın. Tartım, Ürünler ve Kayıtlar lisanssız çalışır. Ayrıntılar için [Lisans kılavuzu](LISANS.md).

**5. adım: Ürünler.** Tartacağınız ilk ürünleri ekleyin ya da **Atla** deyin. Ürünleri daha sonra Ürünler ekranından da ekleyebilirsiniz.

Sonunda **Kurulum tamamlandı** yazısı görünür. Tartıma başlamak için **Tartıma geç** düğmesine tıklayın. Sihirbaz bir daha açılmaz. Sonraki değişiklikler Ayarlar ekranından yapılır.

## Vyxum'u telefondan veya başka bir bilgisayardan açmak

Varsayılan olarak Vyxum'u yalnızca kurulu olduğu bilgisayar açabilir (`http://localhost:5000`). Aynı ağdaki bir telefondan veya başka bir bilgisayardan açmak için kurulumda **Telefonların ve yerel ağdaki diğer bilgisayarların Vyxum'u açmasına izin ver** kutusunu işaretleyin. Kutu varsayılan olarak işaretli değildir. Güncelleme önceki seçiminizi korur; değiştirmek için kurulumu yeniden çalıştırabilirsiniz.

Kutu işaretliyken Vyxum tüm ağ adreslerinde dinler ve "Vyxum" adlı bir Windows Güvenlik Duvarı kuralı, 5000 numaralı bağlantı noktasına yalnızca yerel ağdan (etki alanı ve özel ağlarda, genel ağlarda değil) erişime izin verir. Sonra telefonda veya bilgisayarda tarayıcıdan `http://<Vyxum bilgisayarının adı veya IP adresi>:5000` adresini açın. Adresi o bilgisayarda `ipconfig` ile bulabilirsiniz.

- **Güvenlik:** ücretsiz sürümde oturum açma yoktur. Ağda adresi açan herkes tartım ekranlarını kullanabilir. Kutuyu yalnızca güvendiğiniz bir ağda (misafir veya genel Wi-Fi değil) işaretleyin.
- Yönetim, Vyxum'un kurulu olduğu bilgisayarda kalır: kurulum sihirbazı, yedekleme ve geri yükleme, destek paketi ve güncelleme telefondan veya başka bir bilgisayardan kullanılamaz.
- Teraziler ve agent, bu bilgisayarın kendi adresini kullanmaya devam eder.
- Kapatmak için kurulumu kutu işaretsiz yeniden çalıştırın. Güvenlik duvarı kuralı kaldırılır ve yalnızca bu bilgisayara dönülür. Kaldırma da kuralı siler.
- `vyxum.json` içinde bağlantı noktasını değiştirdiyseniz güvenlik duvarı kuralını da değiştirin (kurulum kuralı 5000 için oluşturur).

## 4. Günlük kullanım

- Masaüstündeki **Vyxum** simgesine çift tıklayın. Vyxum penceresi açılır. Pencerede adres çubuğu yoktur.
- Tam ekran ile normal pencere arasında geçiş için **F11** tuşuna basın.
- Vyxum hizmetleri arka planda çalışır. Çalışma saatlerinde bilgisayarı açık tutun.

Vyxum açılırken birkaç saniye "Vyxum başlatılıyor…" yazısı görünür.

## 5. Ayarlar

Vyxum'da **Ayarlar**'ı açın.

- **Cihazlar:** Yeni bir terazi eklemek için **Terazi ekle**, var olan bir teraziyi değiştirmek için **Düzenle** düğmesini kullanın. Burada canlı deneme de yapabilirsiniz: teraziye bir şey koyun ve ağırlığın değiştiğini görün.
- **Hakkında:** Sürümü, firmayı, veri klasörünü ve son yedeğin tarihini gösterir.

### Yedekleme ve geri yükleme

Vyxum kayıtlarınızı her gece saat 02:00'de otomatik kopyalar ve en yeni 14 kopyayı `C:\ProgramData\Vyxum\backups` klasöründe tutar. Bilgisayar o saatte kapalıysa yedek, bir sonraki açılıştan birkaç dakika sonra alınır. Vyxum her güncellemeden önce de bir kopya alır.

**Ayarlar**, **Hakkında** ekranındaki **Yedekler** bölümü her kopyayı zamanı, nedeni ve boyutuyla gösterir; son otomatik yedeğin başarılı olup olmadığını da söyler. Başarısız olduysa nedeni orada yazar.

- **Şimdi yedekle** hemen bir kopya alır.
- **Geri yükle**, kayıtları o kopyanın alındığı andaki hâline getirir. **O zamandan sonra yapılan tüm değişiklikler kaybolur.** Geri yüklemeden önce Vyxum şu anki kayıtların bir kopyasını alır ("Geri yükleme öncesi" olarak işaretlenir); böylece geri dönebilirsiniz. Düğmenin çalışması için "Anlıyorum..." kutusunu işaretlemelisiniz. İş bitince sayfa yeniden yüklenir.

Yedek almak ve geri yüklemek yalnızca Vyxum'un kurulu olduğu bilgisayarda yapılabilir. Diğer bilgisayarlarda liste görünür, düğmeler görünmez.

SQL Server veritabanı kullanıyorsanız Vyxum SQL Server'ın kendi yedeklemesini kullanır: kopyaları SQL Server hizmeti, kendi varsayılan yedek klasörüne yazar; Vyxum bunların listesini tutar. Vyxum'un SQL Server girişinin bu veritabanını yedekleme ve geri yükleme yetkisi olmalıdır. Veritabanı yöneticiniz kendi yedeklerini de almalıdır.

`vyxum.json` içinde isteğe bağlı ayarlar (normalde gerekmez):

```json
{ "Vyxum": { "Backup": { "NightlyEnabled": true, "NightlyTime": "02:00", "KeepCount": 14, "SqlServerDirectory": "D:\\SqlBackups" } } }
```

`SqlServerDirectory`, SQL Server hizmetinin gördüğü klasördür; SQL Server'ın varsayılan yedek klasörü için boş bırakın. SQL Server hiçbir klasör bildirmezse (örneğin LocalDB) Vyxum veritabanı veri dosyasının klasörünü kullanır. Yedek yine de klasör veya izin hatasıyla başarısız olursa `SqlServerDirectory` ayarına SQL Server hizmet hesabının yazabildiği bir klasör yazın.

## 6. Güncelleme

Vyxum internetten güncellenmez. İki yol vardır ve ikisinde de kayıtlarınız ve ayarlarınız korunur.

**Vyxum'dan alınan dosyayla (Ayarlar > Hakkında > Güncelleme).** Vyxum'un kurulu olduğu bilgisayarda:

1. Vyxum'dan aldığınız güncelleme dosyasını (`VyxumUpdate-<sürüm>.vxupdate`) seçin. Vyxum dosyanın gerçekten Vyxum tarafından hazırlandığını, değiştirilmediğini ve kurulu sürümden yeni olduğunu denetler. Denetimlerden birini geçemeyen dosya nedeniyle birlikte reddedilir. Eski bir sürüme dönmeye izin verilmez.
2. Gösterilen sürüm, tarih ve boyutu kontrol edin, **Güncellemeyi kur**'a basın ve onaylayın. Vyxum birkaç dakika kapanır ve onu kullanan herkesin bağlantısı kesilir.
3. Vyxum önce yedek alır (neden: "Güncelleme öncesi"). Yedek alınamazsa güncelleme başlamaz.
4. Yeni sürüm kurulur ve başlatılır. Hakkında ekranı sonra "... sürümünden ... sürümüne güncellendi" der.

Güncelleme kaydı `C:\ProgramData\Vyxum\logs\update-<tarih>.log` dosyasına yazılır ve destek paketine girer. Güncelleme düğmeleri yalnızca Vyxum'un kurulu olduğu bilgisayarda çalışır.

**Kurulum dosyasıyla.** Güncelleme başlamazsa ya da bu özelliği getiren sürüm için bunu kullanın:

1. Yeni `VyxumSetup-<sürüm>.exe` dosyasına çift tıklayın ve 2. bölümdeki adımları izleyin.
2. Kurulum, yüklü sürümü bulur ve Vyxum hizmetlerini durdurur.
3. Veritabanının yedeğini otomatik olarak `C:\ProgramData\Vyxum\backups` klasörüne alır.
4. Program dosyalarını değiştirir ve hizmetleri yeniden başlatır.

Kayıtlarınız ve ayarlarınız korunur. Yedek klasöründe en yeni 14 yedek tutulur (aşağıda "Yedekleme ve geri yükleme" bölümüne bakın).

## 7. Kaldırma

1. **Ayarlar**'ı, ardından **Uygulamalar**'ı ve **Yüklü uygulamalar**'ı açın.
2. **Vyxum**'a tıklayın, ardından **Kaldır**'a basın.
3. Sonunda Vyxum şu soruyu sorar: "Veritabanı, ayarlar ve yedekler de silinsin mi?" Varsayılan cevap **Hayır**'dır ve verileriniz korunur. Tüm kayıtları silmek istiyorsanız **Evet**'e tıklayın. Bu işlem geri alınamaz.

## 8. Sorun giderme

**Kurulum dosyası "Vyxum için Windows 10 ya da 11, 64 bit gerekir" diyor.**
- Bu bilgisayarda Windows 7, 8, 8.1 ya da 32 bit bir Windows var. Vyxum bu bilgisayara kurulamaz.
- Bilgisayarı Windows 10 ya da 11'e yükseltin veya Vyxum'u 64 bit Windows 10 ya da 11 yüklü başka bir bilgisayara kurun.

**Terazi bulunamıyor.**
- Terazinin açık olduğunu ve kablonun iki ucunun da sağlam takılı olduğunu kontrol edin.
- Aynı portu kullanan diğer programları kapatın. Örneğin teraziye ait kendi yazılımı.
- USB-seri adaptör kullanıyorsanız önce adaptörün sürücüsünü kurun. Sürücüyü adaptörün üreticisi verir.
- **Tekrar ara** düğmesine tıklayın ya da **Elle ayarla** kullanın.

**"Vyxum başlatılıyor…" yazısı ekranda kalıyor.**
- Bir dakika bekleyin. Vyxum hâlâ açılmazsa bir uyarı gösterir. **Yeniden dene** düğmesine tıklayın.
- Bilgisayarı yeniden başlatın. Çoğu durumda bu sorunu çözer.

**Bayi ya da destek ayrıntı istiyor.**
Bir destek paketi oluşturup dosyayı gönderin:
1. Vyxum'un kurulu olduğu bilgisayarda **Ayarlar**'ı, sonra **Hakkında**'yı açın.
2. **Destek paketi** bölümünde **Destek paketi oluştur** düğmesine tıklayın. Tarayıcı `vyxum-support-<tarih>-<saat>.zip` adlı bir dosya kaydeder (genellikle İndirilenler klasörüne).
3. Bu dosyayı e-postayla bayinize ya da destek kişisine gönderin.

Pakette sürüm, ayarlar (parolalar, anahtarlar ve belirteçler `***` ile değiştirilir), modüllerin, lisansın ve cihazların durumu, son yedekler ve son uyarılar ile hatalar bulunur. Tartım kaydı, ürün listesi ve veritabanı bulunmaz. Yalnızca Vyxum'un kurulu olduğu bilgisayarda oluşturulabilir. Vyxum bunu hiçbir yere göndermez; dosyayı siz gönderirsiniz.

**Kayıtlarım ve ayarlarım nerede?**
Bütün veriler `C:\ProgramData\Vyxum` klasöründedir:
- `vyxum.db`: kayıtlar (veritabanı);
- `vyxum.json`: kurulum sırasında yazılan ayarlar. Bu dosyayı elle düzenlemeniz gerekmez;
- `backups`: otomatik yedekler.

Bu klasörü yalnızca yöneticiler açabilir, çünkü kayıtlarınızı ve veritabanı parolasını tutar. Tüm verileri silmek istemiyorsanız bu klasörü silmeyin.

**"Windows bilgisayarınızı korudu" uyarısı yine çıkıyor.** Kurulum dosyası dijital olarak imzalanana kadar bu normaldir. 2. bölüme bakın.
