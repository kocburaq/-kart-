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

İmzalar, onay sırası, süre ve kapanış Faz 3'te çalışır hale gelecek; şimdilik imza alanları "bekleniyor" olarak görünür.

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
2. **İzin yaşam döngüsü**: sıralı onaylar, imza + fotoğraf, süre uyarıları (30/10 dk), otomatik pasif, 30 dk tampon, uzatma, durdurma, kapanış, acil durum kilidi
3. **Saha**: 2D harita (hat A/B/C), çakışma uyarısı, QR, denetim ve uygunsuzluk
4. **Yapay zekâ form tasarımcısı**: fotoğraf/PDF'ten şablon taslağı, İSG onayı olmadan yayın yok
5. **Kurumsal altyapı**: HTTPS, OIDC/MFA, yedekleme/geri yükleme, CI
