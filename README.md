# İSG İş İzni Platformu

Kâğıt iş izni kartlarını (ana form + yüksekte çalışma, sıcak işlem, kapalı alan, kurtarma planı, JSA…)
dijitalleştiren, onay akışını, saha takibini ve denetimi tek yerde toplayan platform.

> **Durum: yerel pilot, Faz 2.** Üretim kullanımına hazır değildir. Gerçek kişisel veri ve resmî iş izinleri
> için IT/İSG ve veri koruma onayı gerekir. Orijinal kâğıt formların fotoğrafları referans olarak
> `../İSG İzin Projesi/izin belgeleri` klasöründedir.

## Faz 1'de neler var

| Alan | İçerik |
|---|---|
| Kimlik | Kayıt + rol talebi, admin onayı olmadan giriş yok, ret/askıya alma gerekçesi zorunlu |
| Oturum | HttpOnly + SameSite=Strict çerez; şifre/rol değişimi ve askıya alma açık oturumları anında kapatır |
| Şifre | En az 10 karakter, harf + rakam; geçici şifre ile açılan hesapta ilk girişte değişim zorunlu |
| Koruma | 5 hatalı denemede 15 dk kilit, IP başına hız sınırı, kullanıcı var/yok bilgisi sızdırılmaz |
| Roller | Admin, firma yetkilisi, çalışan, mühendis, alan sorumlusu, vardiya mühendisi, işi yapacak yetkili, İSG uzmanı, müdür. Fabrika personeli çoklu rol alabilir; yüklenici rolleri fabrika rolleriyle birleşemez |
| Admin | Son aktif admin korunur (yetkisi alınamaz, askıya alınamaz) |
| Firmalar | Firma yönetimi; firma yetkilisi yalnızca kendi personelini görür |
| İşlem kaydı | Tüm işlemler `audit_log`'a yazılır; uygulama ve veritabanı tetikleyicisi değişiklik/silmeyi engeller |

## Faz 2: form motoru ve iş kartı

| Alan | İçerik |
|---|---|
| Form şeması | Formlar kodda değil, JSON şema olarak tutulur (`backend/src/Isg.Api/Forms/Templates`). Alan tipleri: metin, sayı, tarih/saat, seçim (çoklu, "Diğer", kilitli), kontrol listesi (Evet/Hayır/Gerekli değil, alt seçenekler), risk skoru, tablo, imza, bilgi |
| Hazır formlar | Ana İş İzin Formu (1.1–3.1, A–N risk kontrol listesi), Yüksekte Çalışma (27 madde), Sıcak İşlem (14), Kapalı Alan (14 + ölçümler), Kurtarma Planı, İTA-JSA. Kâğıt fotoğraflarından aktarıldı; orijinalle madde madde karşılaştırılmalı |
| Ek form bağlama | Ana formda 1.3/1.4 seçimine göre ek formlar otomatik bağlanır (Sınırlandırılmış Alan → Kapalı Alan + Kurtarma Planı). Dijital formu olmayan izinler için "kâğıt formla yürütülür" uyarısı |
| Kurallar (sunucuda) | Zorunlu alanlar, "Hayır/Uygun değil" cevabı gönderimi engeller, risk ≥ 5'te JSA veya SOP zorunlu, ekip lideri, ekip yalnızca firmanın aktif çalışanları, tarih bugün–90 gün |
| Kart düzenleyici | Açılır/kapanır kart ağacı (form ve bölüm bazında eksik sayısı), otomatik kayıt, çakışmada son hâli yükleme |
| Tam önizleme | Gönderimden önce tüm belge (boş alanlar ve bekleyen imzalar dahil); yalnızca önizlenen belge sürümü gönderilebilir. Gönderilen kart kilitlenir |
| Şablon sürümleri | Yayınlanmış sürüm değiştirilemez; admin yeni taslak sürüm oluşturup yayınlar, mevcut kartlar eski sürümde kalır |

## Faz 3: onay akışı, süre ve kapanış

| Alan | İçerik |
|---|---|
| Sıra | Mühendis kontrolü → ekipteki her çalışanın beyanı ve imzası → alan sorumlusu → vardiya mühendisi → işi yapacak yetkili → gerekirse ilave İSG → gerekirse üst onay → başlama saatinde **aktif** |
| İlave onaylar | İSG: risk ≥ 7 veya ek izin varsa (geçici varsayım). Üst onay (yeni rol "Üst onay yetkilisi"): risk 9–10, kurtarma > 15 dk, temiz hava tüplü kapalı alan |
| Kanıt | Saha onaylarında imza + 1–3 fotoğraf; aynı fotoğraf kartta tekrar kullanılamaz. Kapalı alanda alan sorumlusu O₂ (%19,5–23,5) ve sıcaklık (13–35 °C) ölçümünü girer, aralık dışıysa onay verilemez |
| Kurallar | Aynı kişi kartta iki rol üstlenemez; sıra atlanamaz; onaylayan kartın güncel durumunu görmüş olmalı. Mühendis tam onaydan önce iade ederse tüm onaylar sıfırlanır |
| Süre | Bitişte onaylı uzatma yoksa otomatik **süresi doldu**; 30 dk içinde alan sorumlusu talep + vardiya mühendisi onayıyla aynı gün uzatma. Onaylar bitişe kadar tamamlanmazsa izin hiç aktifleşmez. Arka plan zamanlayıcısı 30 sn'de bir kontrol eder |
| Durdurma | Alan sorumlusu veya İSG gerekçeyle durdurur; devam için düzeltme açıklaması + fotoğraf ve iki ayrı imza (durduran + diğer rol) |
| Acil durum | İSG tek işlemle tüm aktif/bekleyen izinleri durdurur; alarm sürerken aktivasyon, uzatma, yeniden başlatma kilitli; bitince hiçbir kart kendiliğinden başlamaz (alan sorumlusu + İSG imzası) |
| Kapanış | İşi yapacak yetkili + alan sorumlusu, ayrı imza ve fotoğraf. Sıcak işlemde 60 dk ve 3 saat sonra yangın kontrolü imzası |
| Hatırlatma | Ana sayfada "Sizden beklenenler": kullanıcının şu an yapması gereken işlemler |

Onaylar, kart olayları ve yüklenen imza/fotoğraflar sonradan değiştirilemez. Çizim imzası hukuken doğrulanmış
elektronik imza değildir; fotoğraflar çekim yerini/zamanını kanıtlamaz. Acil durum özelliği fiziksel alarm ve tahliye
prosedürünün yerine geçmez.

## Çalıştırma (Docker)

Gereken: Docker Desktop.

```powershell
Copy-Item .env.example .env   # sonra .env içindeki şifreleri değiştirin
docker compose up -d --build
```

Arayüz: <http://127.0.0.1:8080>. İlk admin `.env` içindeki `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD`
ile oluşturulur ve ilk girişte şifresini değiştirmesi istenir. `API_ENVIRONMENT=Development` iken üç
kurgusal örnek firma eklenir.

Veritabanı dışarıya port açmaz. Elle sorgu için:

```powershell
docker compose exec db psql -U isg -d isg
```

## Testler

Backend entegrasyon testleri gerçek PostgreSQL 17 üzerinde, Docker içinde çalışır:

```powershell
docker compose --profile test run --rm api-tests
```

Veritabanı şeması değiştiğinde yeni migration (Docker içindeki .NET SDK ile):

```powershell
cd backend; .\new-migration.ps1 MigrationAdi
```

Frontend tip denetimi ve derleme:

```powershell
cd web; npm run build
```

### Neden testler Docker içinde?

Bu bilgisayarda Windows **Akıllı Uygulama Denetimi** zorunlu modda açık ve yerelde derlenen imzasız
`.dll` dosyalarını engelleyebiliyor (`dotnet test` / `dotnet run` "Uygulama Denetimi ilkesi bu dosyayı
engelledi" hatası verir). API ve testler Linux konteynerinde çalıştığı için bu engelden etkilenmez.

## Arayüz geliştirme (hızlı yenileme)

API ve veritabanı Docker'da çalışırken:

```powershell
cd web; npm install; npm run dev
```

<http://127.0.0.1:5173> — Vite, `/api` isteklerini `127.0.0.1:5080`'deki API'ye yönlendirir.

## Yapı

```
backend/
  src/Isg.Api/          ASP.NET Core 10 minimal API, EF Core + PostgreSQL
    Domain/             Roller, kullanıcı, firma, işlem kaydı
    Auth/               Çerez oturumu, güvenlik damgası, şifre değişim kapısı
    Features/           Kimlik, admin, firma uç noktaları
    Data/Migrations/    Şema + audit_log koruma tetikleyicisi
  tests/Isg.Api.Tests/  xUnit v3 entegrasyon testleri
web/                    React 19 + Vite + TypeScript + Tailwind 4, TanStack Query, React Router
compose.yaml            db, api, web (+ test profili)
```

## Sonraki fazlar

1. ~~**Form motoru**~~ (Faz 2'de tamamlandı)
2. ~~**İzin yaşam döngüsü**~~ (Faz 3'te tamamlandı; aktif karta çalışan ekleme ve "çalışmadan ayrıldı" kaydı henüz yok): sıralı onaylar, imza + fotoğraf, süre uyarıları (30/10 dk), otomatik pasif, 30 dk tampon, uzatma, durdurma, kapanış, acil durum kilidi
3. **Saha**: 2D harita (hat A/B/C), çakışma uyarısı, QR, denetim ve uygunsuzluk
4. **Yapay zekâ form tasarımcısı**: fotoğraf/PDF'ten şablon taslağı, İSG onayı olmadan yayın yok
5. **Kurumsal altyapı**: HTTPS, OIDC/MFA, yedekleme/geri yükleme, CI
