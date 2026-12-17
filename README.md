# RED Pc Stroge

**RED Pc Stroge**, bilgisayarınızda hangi klasörlerin ve dosyaların ne kadar alan kapladığını saniyeler içinde tespit etmenizi, **Windows Gezgini'nde** tek tıkla açmanızı ve güvenle temizlemenizi sağlayan, **REDA Cloud Unlimited** arayüzlü tam yerel Windows masaüstü uygulamasıdır.

## Öne Çıkan Özellikler
- **Tarayıcısız Yerleşik Masaüstü Uygulaması (WebView2):** Arka planda Chrome, Edge veya Brave penceresi açmaz; Windows'un yerleşik WebView2 motoru ile kendi yerel penceresinde çalışır.
- **Gerçek Windows Kurulum Sihirbazı (`RED Pc Stroge Setup.exe`):** `C:\Program Files\RED Pc Stroge` dizinine kurulur, Masaüstü ve Başlat Menüsü kısayollarını oluşturur, Windows **Yüklü Uygulamalar** listesine (`Uninstall.exe`) kaydolur.
- **Otomatik Yönetici Modu (`requireAdministrator`):** Gömülü Windows UAC manifesti sayesinde her açılışta otomatik olarak Yönetici yetkisiyle başlar; sağ tıklayıp "Yönetici olarak çalıştır" seçmenize gerek kalmaz.
- **Yerleşik Otomatik Güncelleme Merkezi (`REDA105/red-pc-stroge`):**
  - Açılışta veya tek tıkla [GitHub Releases](https://github.com/REDA105/red-pc-stroge/releases/latest) üzerinden yeni sürümleri otomatik denetler, SHA-256 doğrulaması ile indirir ve uygulamayı yeniden kurulum gerektirmeden yerinde günceller.

## İndirme ve Kurulum
1. [Son Sürüm (Releases)](https://github.com/REDA105/red-pc-stroge/releases/latest) sayfasından **`RED Pc Stroge Setup.exe`** dosyasını indirin.
2. Kurulum sihirbazını çalıştırın ve **Kurulumu Başlat** butonuna basın.
3. Sonraki sürümlerde tekrar Setup indirmenize gerek kalmaz — uygulama içindeki **Güncelleme Merkezi** üzerinden tek tıkla güncellenir.

## Geliştiriciler İçin Yeni Sürüm Üretme
```powershell
powershell -ExecutionPolicy Bypass -File .\build-setup.ps1 -Version "2.1.0" -ReleaseNotes "Yeni özellikler ve iyileştirmeler" -DownloadBaseUrl "https://github.com/REDA105/red-pc-stroge/releases/download/v2.1.0"
```

Üretilen `release/` içindeki `RED-Pc-Stroge-v2.1.0-update.zip`, `RED Pc Stroge Setup.exe` ve `update.json` dosyalarını GitHub'da `v2.1.0` etiketiyle yeni Release olarak yayınladığınızda, kurulu tüm uygulamalar güncellemeyi otomatik algılar.
