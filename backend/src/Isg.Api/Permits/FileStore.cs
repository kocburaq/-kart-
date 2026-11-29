using System.Security.Cryptography;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

/// <summary>Base64 "data:" URL olarak gelen imza ve fotoğrafların çözülmüş hâli.</summary>
public sealed record DecodedImage(byte[] Bytes, string ContentType);

/// <summary>
/// İmza ve fotoğrafları diskte saklar. Kayıt veritabanında, içerik dosya sisteminde tutulur.
/// İçeriğin SHA-256 özeti, aynı fotoğrafın kartta tekrar kullanılmasını engellemek içindir.
/// Not: özet yalnızca birebir aynı dosyayı yakalar; çekim yeri ve zamanını doğrulamaz.
/// </summary>
public class FileStore(IsgDbContext db, IConfiguration config, TimeProvider clock)
{
    public const int MaxPhotoBytes = 5 * 1024 * 1024;
    public const int MaxSignatureBytes = 300 * 1024;
    public const int MaxPhotos = 3;

    private string Root => config["Files:Root"] ?? Path.Combine(AppContext.BaseDirectory, "files");

    /// <summary>"data:image/jpeg;base64,..." biçimini çözer ve gerçekten JPEG/PNG olduğunu dosya imzasından doğrular.</summary>
    public static (DecodedImage? Image, string? Error) Decode(string? dataUrl, PermitFileKind kind)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return (null, kind == PermitFileKind.Signature ? "İmza gerekli." : "Fotoğraf gerekli.");
        var comma = dataUrl.IndexOf(',');
        if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0 || !dataUrl[..comma].EndsWith(";base64", StringComparison.Ordinal))
            return (null, "Dosya biçimi okunamadı.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]); }
        catch (FormatException) { return (null, "Dosya biçimi okunamadı."); }

        var max = kind == PermitFileKind.Signature ? MaxSignatureBytes : MaxPhotoBytes;
        if (bytes.Length == 0 || bytes.Length > max) return (null, kind == PermitFileKind.Signature ? "İmza dosyası çok büyük." : "Fotoğraf en fazla 5 MB olabilir.");

        var isPng = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        var isJpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        if (kind == PermitFileKind.Signature && !isPng) return (null, "İmza PNG olmalı.");
        if (!isPng && !isJpeg) return (null, "Yalnızca JPEG veya PNG fotoğraf yüklenebilir.");
        return (new DecodedImage(bytes, isPng ? "image/png" : "image/jpeg"), null);
    }

    /// <summary>Fotoğrafların bu kartta daha önce kullanılmadığını ve kendi aralarında tekrar etmediğini denetler.</summary>
    public async Task<string?> CheckPhotosUniqueAsync(Guid permitId, IReadOnlyList<DecodedImage> photos)
    {
        var hashes = photos.Select(p => Hash(p.Bytes)).ToList();
        if (hashes.Distinct().Count() != hashes.Count) return "Aynı fotoğraf birden fazla kez seçilmiş.";
        var used = await db.PermitFiles.AnyAsync(f => f.PermitId == permitId && f.Kind == PermitFileKind.Photo && hashes.Contains(f.Sha256));
        return used ? "Bu fotoğraf bu kartta daha önce kullanılmış. Her onay için sahada yeni fotoğraf çekilmelidir." : null;
    }

    /// <summary>Dosyayı diske yazar ve kaydını ekler (kayıt, çağıranın SaveChanges çağrısıyla kalıcı olur).</summary>
    public async Task<PermitFile> SaveAsync(Guid permitId, DecodedImage image, PermitFileKind kind, Guid userId)
    {
        var file = new PermitFile
        {
            PermitId = permitId, Kind = kind, ContentType = image.ContentType, Sha256 = Hash(image.Bytes),
            Size = image.Bytes.Length, UploadedById = userId, UploadedAt = clock.GetUtcNow(),
        };
        var dir = Path.Combine(Root, permitId.ToString("N"));
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, file.Id.ToString("N")), image.Bytes);
        db.PermitFiles.Add(file);
        return file;
    }

    public string PathOf(PermitFile f) => Path.Combine(Root, f.PermitId.ToString("N"), f.Id.ToString("N"));

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
