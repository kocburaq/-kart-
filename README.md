# İSG İş İzni Platformu

Kâğıt iş izni kartlarını (ana form + yüksekte çalışma, sıcak işlem, kapalı alan, kurtarma planı, JSA…)
dijitalleştiren, onay akışını, saha takibini ve denetimi tek yerde toplayan platform.

> **Durum: yerel pilot, Faz 1.** Üretim kullanımına hazır değildir. Gerçek kişisel veri ve resmî iş izinleri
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

1. **Form motoru**: JSON şema tabanlı şablonlar, altı orijinal formun dijitalleştirilmesi, açılır/kapanır kart ağacı, gönderim öncesi tam önizleme
2. **İzin yaşam döngüsü**: sıralı onaylar, imza + fotoğraf, süre uyarıları (30/10 dk), otomatik pasif, 30 dk tampon, uzatma, durdurma, kapanış, acil durum kilidi
3. **Saha**: 2D harita (hat A/B/C), çakışma uyarısı, QR, denetim ve uygunsuzluk
4. **Yapay zekâ form tasarımcısı**: fotoğraf/PDF'ten şablon taslağı, İSG onayı olmadan yayın yok
5. **Kurumsal altyapı**: HTTPS, OIDC/MFA, yedekleme/geri yükleme, CI
