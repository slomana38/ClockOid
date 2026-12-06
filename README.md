# ClockOid

ClockOid, Windows için **412 × 324 piksellik** küçük bir WPF masaüstü saatidir. İsteğe bağlı **350 × 275** kompakt görünüm de sunar. Pencereyi iki yandaki tutamaçlardan yatay olarak boyutlandırabilir, genişliği yeniden açılışta koruyabilirsiniz. Segmentli mint saat logosu pencere başlığında ve Windows simgesinde kullanılır. Yedi parçalı ekran görünümü, sade kontrolleri ve animasyonlu geçişleriyle masaüstünde az yer kaplar.

## İlham

ClockOid, fiziksel Kenko KK-613D'nin kompakt masa ve araç saati biçiminden, segmentli LCD ekranından ve temel saat işlevlerinden esinlenir. Masaüstü arayüzünde **Saat**, **Kronometre** ve **Alarm** kontrolleri işlev adlarıyla gösterilir. [Kenko ürün kataloğunda KK-613D](https://www.sunwayhk.com/resource/template/3.pdf#page=10)

## Özellikler

- **Saat**, **Kronometre** ve **Alarm** ekranları
- Güneş ve ay simgeli, animasyonlu açık/koyu tema anahtarı
- Pencereyi küçültme düğmesi ve kompakt boyut seçeneği
- Pencereyi diğer pencerelerin üstünde tutma seçeneği
- 12 veya 24 saat biçimi ve Türkçe tarih gösterimi
- Kronometrede ilk saat boyunca saniyenin yüzde biri basamağı
- Günlük alarm ve isteğe bağlı saat başı sesi
- Tema ve diğer tercihler uygulama kapatılıp açıldığında korunur

Alarm ve saat başı sesi, uygulama açıkken çalışır. Pencere küçültülmüş durumdayken de uygulama çalışmaya devam eder.

## Çalıştırma

Hazır Windows uygulamasını [ClockOid.exe](./ClockOid.exe) dosyasından açın.

## Kaynaktan derleme

Windows üzerinde .NET Framework 4.x gerekir. Proje klasöründe şu komutu çalıştırın:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Derleme `ClockOid.exe` dosyasını oluşturur.

## Ayarların yeri

Tercihler `%LOCALAPPDATA%\ClockOid\settings.txt` dosyasına kaydedilir.

## Lisans

ClockOid, [MIT Lisansı](./LICENSE) altında sunulur.
