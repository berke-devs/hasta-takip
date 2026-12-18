# HastaTakip

Çalışanların periyodik muayenelerini izler: muayene, akciğer grafisi, görme, işitme, yüksekte çalışma. Eski bir masaüstü programının yerine yeniden yazıldı.

## Açmak

- Sunuculu kullanım: kullanıcı kurulum dosyasını ortak ağ klasöründen (sunucuda kopyası `C:\Hasta Takip`) ya da tarayıcıda `http://<sunucu>:5270` sayfasından bir kez alıp kurar. Sonraki sürümler kendiliğinden gelir: kapalı program açılırken güncellenir; açık program en geç beş dakikada "Yeni bir güncelleme geldi" bildirimi çıkarır, kullanıcı bir dakika ara verince (açık kart varsa kapanınca) kendini yenileyip giriş ekranıyla açılır. Kurulum imzasız olduğu için Windows ilk kurulumda "bilinmeyen yayımcı" uyarısı verebilir.
- Denemek için: `dotnet run --project HastaTakip.Desktop -- --demo`. Uydurma 64 kişiyle açılır, kapatınca silinir, gerçek veriye dokunmaz.
- Girişte "Şifremi kaydet, bir daha sorma" işaretlenirse program bir dahaki sefere giriş sormadan açılır; şifre bu bilgisayarda, Windows'un o kullanıcıya özel şifrelemesiyle saklanır. "Çıkış" kaydı siler. "Bilgisayar açılınca program da açılsın" programı Windows'la birlikte açar. Açık programın oturumu Çıkış'a basılana kadar kapanmaz. Şifresi kayıtlı bilgisayarı açık bırakan, sağlık kayıtlarını da açık bırakmış olur: masadan kalkarken ekran kilitlenmeli (Windows + L).
- Kullanıcıları yönetici, programın soldaki Kullanıcılar sayfasından açar, şifrelerini yeniler, girişlerini kapatır. Hiç kullanıcı yoksa (yeni sunucu) ilk açan kişi yönetici hesabını oluşturur; yeni sunucu kurunca bunu hemen yapın. **Yönetici şifresi unutulursa programdan sıfırlanamaz**; ikinci bir yönetici açın.

## Sunucu

- Program `C:\HastaTakip` klasöründe, "HastaTakip" adlı Windows hizmeti olarak, kendi dar yetkili hesabıyla çalışır. Sunucudaki başka programlarla ortak bir şeyi yoktur.
- 5270: yalnız kurulum sayfası (şifresiz, kişi bilgisi çıkmaz). 5271: program bağlantısı ve güncellemeler (şifreli). İstemci yalnız sertifikasının parmak izi tutan sunucuya bağlanır (`sunucu.json`).
- İlk kurulum: `HastaTakip-Sunucu-<sürüm>.zip` sunucuda açılır, yönetici PowerShell'inde önce `kur.ps1 -YalnizBak` (hiçbir şey değiştirmez), sonra `kur.ps1`. Betik başta ve sonda başka hizmet, port, güvenlik duvarı kuralı, WAMP ve IIS ayarını karşılaştırır, değişen varsa yazar.
- Güvenlik duvarı açıksa `kur.ps1` 5270 ve 5271 için yalnız yerel ağa izin veren kural açar; duvar sonradan açılırsa `kur.ps1` yeniden çalıştırılır.
- Yeni sürüm yayınlamak: `.\yayinla.ps1 -Surum 3.0.5`, çıkan zip sunucuda açılır, `kur.ps1` yeniden çalıştırılır. Kayıtlara dokunmaz; yeni sürüm açılmazsa eskisine döner. Sürümün ilk iki sayısı değişirse eski programlar kendini yenilemeden bağlanamaz.
- Kaldırmak: `kaldir.ps1`. Kayıtlar (`Veri`) yerinde kalır.
- `Yayin` klasörünü silmeyin ve paylaşmayın: sertifikanın gizli anahtarı (`sunucu.pfx`) ve önceki paketler orada. Kaybolursa bütün kullanıcılar programı yeniden kurar. `-IlkKurulum` ile üretilen zip de bu anahtarı içerir; kurulumdan sonra sunucudan silin.

## Veri

- Sunucuda: `C:\HastaTakip\Veri\hastatakip.db` (tek dosya, SQLite). Kullanıcıların bilgisayarına kayıt yazılmaz.
- Dosya şifreli değildir; klasörünü yalnız sunucu yöneticileri ve hizmet açabilir. İçinde TC no ve sağlık bilgisi vardır.
- Her gün kendiliğinden yedek alınır (`Veri\yedek`, son 30 yedek). Bunlar aynı sunucudadır; ara sıra Ayarlar > Yedek'ten başka yere de alın.
- Yedekten dönmek: hizmeti durdurun, yedek dosyasını `hastatakip.db` adıyla `Veri` klasörüne koyun, hizmeti başlatın.
- Aynı kartı iki kişi açarsa ikinci kaydeden uyarılır, ilkinin değişikliği ezilmez.

## Kurallar

Süreler eski programdan ve işyeri hekimliğinin Excel tablosundan alındı, Ayarlar > Süreler'den değişir. İşyeri hekiminin onaylaması gerekir.

| Kontrol | Gün |
|---|---|
| Muayene | engelli 165, yoksa yeni giren 120, yoksa kadın mavi yaka (vardiyalı) 165 / kadın beyaz yaka (vardiyasız) 345 / erkek 730 |
| Akciğer grafisi | 1050 |
| Görme, işitme | mavi yaka 345, beyaz yaka 1000 |
| Yüksekte çalışma | bir kez, yalnız "yüksekte çalışır" işaretlilere |

Sonraki tarih son kontrolden hesaplanır (`HastaTakip.Core/ExamRules.cs`). Hekim ayrı bir tarih verdiyse kontrol eklerken "Sonraki tarih"e yazılır ve o geçerli olur; bir sonraki kontrolde ya da kişinin süresi değişince (engelli, yeni giren, cinsiyet, yaka) yeniden süreye dönülür.

Akciğer grafisi dışarıda çekildiği için önce istenir: "Kontrol ekle"de "Akciğer grafisi istendi" seçilir. Kişi listede "İstendi" görünür, "Sonucu beklenen" sayısına girer; sonuç gelene kadar geciken, yaklaşan ve hiç yapılmamış sayılmaz, hatırlatmaya da girmez. Sonuç tarihiyle eklenince istek kendiliğinden kapanır; yanlış istek kişinin kartındaki geçmişten kaldırılır.

## Excel'den aktarma

Ayarlar > Excel'den aktar, yalnız yönetici. Periyodik muayene tablosunu okur, önce ne aktarılacağını ve denetlenecek satırları gösterir. Sütunları harfiyle değil başlığıyla bulur.

- Tabloda yazan planlanan tarih, süreden farklıysa kişinin kaydında aynen durur.
- Zaten kayıtlı kişiye dokunmaz (TC no, yoksa ad ve bölüm). Aktarmadan önce `Veri\yedek\aktarma-oncesi-…` yedeği alınır.
- Boş ya da hatalı TC no boş bırakılır; anlaşılmayan tarih ve notlar kişinin açıklamasına yazılır. Akciğer grafisinde tarih yerine "İSTENDİ" yazan kişi "İstendi" olarak gelir. Yaka, cinsiyet ya da bölümü boş satır aktarılmaz.

## Hatırlatma

Ayarlar > Hatırlatma'dan açılır; başta kapalıdır. Geciken ve uyarı süresine (30 gün) giren kontroller için çalışır; hiç yapılmamış kontrolün tarihi olmadığı için girmez.

- Masaüstü bildirimi iş günleri seçilen saatlerde çıkar (başta 09:00, 10:00, 14:00, 15:00; en çok 8 saat). Kapatılamaz: programa girilen her bilgisayarda Windows'un görev zamanlayıcısına kendiliğinden bir görev yazılır, her girişte ve saatler değişince yenilenir. O saatte bilgisayar kapalıysa açılınca bir kez çıkar. Bildirim yalnız kişi sayısını yazar; yönetici hatırlatmayı kapatırsa çıkmaz.
- Maili seçilen günlerde seçilen saatte sunucu atar (başta pazartesi ve çarşamba 09:00); kimsenin bilgisayarının açık olması gerekmez. Her mail geciken ve yaklaşan bütün çalışanların güncel listesidir: ad, bölüm, kontrol, tarih, geçen ya da kalan gün.
- Mail Ayarlar > Hatırlatma'daki adreslere (virgülle, en çok 20) tek mail olarak gider. Gmail'de hesap şifresi değil uygulama şifresi yazılır.
- Mail için bilgi işlemden: sunucu adresi, port (587), gönderen adres, isterse kullanıcı adı ve şifre. Şifre sunucudaki hizmet hesabına bağlı olarak şifreli saklanır; sunucu değişirse yeniden yazılır.
- Mail gitmezse neden İşlem kayıtları'nda yazar; bir sonraki mail gününde güncel liste yine gider.

## Yetkiler

- Yönetici: her şey. Sağlık personeli: çalışan ve kontroller. İzleyici: yalnız bakar; TC no, açıklama ve engel durumunu görmez.

## Geliştirme

- `HastaTakip.Core` kurallar ve veri, `HastaTakip.Server` sunucu, `HastaTakip.Desktop` ekranlar (Avalonia), `HastaTakip.Tests` denetimler.
- Denetimler: `dotnet run --project HastaTakip.Tests`. Geliştirme kopyası yanında `sunucu.json` yoksa bu bilgisayardaki dosyayla açılır (`--veri "D:\Klasor"` ile başka klasör).

## Bu kopya hakkında

Bu depo, şirkette kullanılan programın paylaşmak için hazırlanmış kopyasıdır. Yalnız kaynak kod alındı: derlenmiş
sürümler, `Yayin` klasörü (sertifikanın gizli anahtarı), veritabanı ve kullanım kılavuzu (gerçek kişi adı geçen ekran
görüntüleri) yoktur. Sunucu adresi yer tutucuyla (`sunucu`) değiştirildi. Demo modundaki 64 kişi uydurmadır;
formlardaki şirket adı, adresi ve telefonu da test değeridir ("Örnek Ambalaj"). Bölüm listesi ve muayene
formlarının aktarıldığı İSG yazılımının adı da genel adlarla değiştirildi.
`yayinla.ps1` ilk çalıştığında yeni bir sertifika üretir; `-Adres` ile kendi sunucunuzun adresini verin.
