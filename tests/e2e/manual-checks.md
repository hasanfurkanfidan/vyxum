# Checks only a person can do

The report copies every line that starts with "- " into its last section. Keep them short and in Turkish: the report
is read by the product owner.

- Gerçek teraziye bilinen bir ağırlık koy; tartım ekranındaki değer teraziyle aynı mı? (Denetim yalnızca bağlantıyı ve verinin geldiğini doğrular.)
- Terazinin kablosunu çıkar ve geri tak; ekran "bağlantı yok" deyip kendiliğinden toparlanıyor mu?
- Kurulum programını (VyxumSetup.exe) temiz bir Windows'ta çalıştır; masaüstü penceresi açılıyor mu?
- Gerçek yazıcıdan çıkan etiketi gözle kontrol et (ücretli Etiket modülü kurulunca).
- Gerçek dokunmatik ekranda rehber okunun ve baloncuğun yerini kontrol et: ok doğru yeri gösteriyor mu, baloncuk canlı ağırlığı veya durum bandını örtüyor mu, 2 metreden okunuyor mu?
- Alıştırma kipinde Kaydet'e bas; gerçek yazıcıdan etiket çıkmadığını ve Kayıtlar ekranında yeni kayıt olmadığını gözle doğrula.
- Operatör sesleri: tartım ekranında kayıt, uyarı ve iş bitişi için üç ayrı ses duyuluyor mu (tamam yükselen, dur iki alçak bip, bitti uzun)? Ayarlardaki "Dene" düğmesi seçilen düzeyde çalıyor mu, hoparlörden rahatça duyuluyor mu?
- Gerçek bir SQL Server'da (SQL Server kullanan bir kurulumda) Hakkında ekranından "Şimdi yedekle" ve bir yedeği geri yükle: yedek SQL Server'ın klasörüne yazılıyor mu, geri yükleme sonrası veriler yedekteki gibi mi? Yetkisiz girişle anlaşılır bir hata çıkıyor mu?
- Gerçek Windows'ta uygulama içi güncelleme: kurulumdan sonra "Vyxum Update" zamanlanmış görevi var mı (SYSTEM, olay kaynağı "Vyxum Update", kimlik 100)? Hakkında > Güncelleme'den imzalı bir .vxupdate seç, onayla: "Güncelleme öncesi" yedeği alınıyor mu, Vyxum kapanıp yeni sürümle açılıyor mu, Hakkında "X sürümünden Y sürümüne güncellendi" diyor mu, `C:\ProgramData\Vyxum\logs\update-*.log` yazılmış mı? Kurulum, hizmetler durduktan sonra da çalışmaya devam ediyor mu (görevin çocuk süreci)?
- Gerçek Windows'ta görev kayıtlı değilken (eski kurulum) Güncellemeyi kur: 30 saniye içinde "Güncelleme başlatılamadı, kurulum dosyasını çalıştırın" çıkıyor mu?
