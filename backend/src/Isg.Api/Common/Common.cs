using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Isg.Api.Data;
using Isg.Api.Domain;

namespace Isg.Api.Common;

/// <summary>Türkçe başlıklı, makine tarafından okunabilir <c>code</c> alanı taşıyan hata yanıtları.</summary>
public static class Err
{
    public static IResult Bad(string message, string code = "validation") => Problem(400, message, code);
    public static IResult NotFound(string message = "Kayıt bulunamadı.") => Problem(404, message, "not_found");
    public static IResult Conflict(string message, string code = "conflict") => Problem(409, message, code);
    public static IResult Forbidden(string message = "Bu işlem için yetkiniz yok.", string code = "forbidden") => Problem(403, message, code);
    public static IResult Unauthorized(string message, string code = "unauthorized") => Problem(401, message, code);

    public static IResult Problem(int status, string message, string code) =>
        Results.Problem(statusCode: status, title: message, extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>Ayrıntılı hata listesi taşıyan yanıt (örn. şema hataları, eksik alanlar).</summary>
    public static IResult WithDetails(int status, string message, string code, object details) =>
        Results.Problem(statusCode: status, title: message,
            extensions: new Dictionary<string, object?> { ["code"] = code, ["details"] = details });
}

public static class ClaimNames
{
    public const string UserId = ClaimTypes.NameIdentifier;
    public const string Stamp = "isg:stamp";
    public const string MustChangePassword = "isg:must_change_pw";
    public const string CompanyId = "isg:company";
}

public static class PrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal p) => Guid.Parse(p.FindFirstValue(ClaimNames.UserId)!);

    public static Guid? CompanyId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirstValue(ClaimNames.CompanyId), out var id) ? id : null;

    public static bool Has(this ClaimsPrincipal p, Role role) => p.IsInRole(role.ToString());

    /// <summary>Firma dışı (fabrika) personeli mi? Admin dahil.</summary>
    public static bool IsFactoryStaff(this ClaimsPrincipal p) =>
        Enum.GetValues<Role>().Where(r => !RoleRules.CompanyBound.Contains(r)).Any(p.Has);
}

public static class Passwords
{
    public const int MinLength = 10;

    public static string? Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"Şifre en az {MinLength} karakter olmalıdır.";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "Şifre en az bir harf ve bir rakam içermelidir.";
        return null;
    }

    /// <summary>Okunması kolay, karışıklık yaratan karakterleri (0/O, 1/l/I) içermeyen geçici şifre.</summary>
    public static string GenerateTemporary()
    {
        const string letters = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKMNPQRSTUVWXYZ";
        const string digits = "23456789";
        Span<char> buf = stackalloc char[12];
        for (var i = 0; i < buf.Length; i++)
        {
            var set = i % 4 == 3 ? digits : letters;
            buf[i] = set[RandomNumberGenerator.GetInt32(set.Length)];
        }
        return new string(buf);
    }
}

public static class Text
{
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static bool LooksLikeEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 254 && email.Contains('@') && !email.Contains(' ')
        && email.IndexOf('@') > 0 && email.LastIndexOf('.') > email.IndexOf('@') + 1;

    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>İşlem kaydı yazar. Kayıtlar, çağıran tarafın SaveChanges çağrısıyla aynı işlemde kalıcı olur.</summary>
public class AuditLog(IsgDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public void Add(Guid? actorId, string action, string entityType, object entityId, object? details = null)
    {
        db.AuditEntries.Add(new AuditEntry
        {
            At = clock.GetUtcNow(),
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId.ToString()!,
            Details = details is null ? null : JsonSerializer.Serialize(details, Json),
        });
    }
}
