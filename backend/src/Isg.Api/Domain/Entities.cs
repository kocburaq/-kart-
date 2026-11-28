namespace Isg.Api.Domain;

public class Company
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? TaxNumber { get; set; }
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public List<User> Staff { get; set; } = [];
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Küçük harfe çevrilmiş, benzersiz e-posta.</summary>
    public required string Email { get; set; }
    public required string FullName { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";

    public UserStatus Status { get; set; } = UserStatus.Pending;

    /// <summary>Geçici şifre ile açılan hesaplarda ilk girişte şifre değişimi zorunludur.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>
    /// Şifre, rol veya durum değiştiğinde yenilenir; eski oturum çerezleri bu damga ile
    /// eşleşmediği için geçersiz olur.
    /// </summary>
    public string SecurityStamp { get; set; } = NewStamp();

    public Guid? CompanyId { get; set; }
    public Company? Company { get; set; }

    public List<UserRole> Roles { get; set; } = [];

    // Kayıt talebi
    public Role? RequestedRole { get; set; }
    public Guid? RequestedCompanyId { get; set; }

    /// <summary>Ret veya askıya alma gerekçesi.</summary>
    public string? StatusReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedById { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }

    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutUntil { get; set; }

    public bool HasRole(Role role) => Roles.Any(r => r.Role == role);

    public void RotateSecurityStamp() => SecurityStamp = NewStamp();

    public static string NewStamp() => Convert.ToHexString(Guid.NewGuid().ToByteArray());
}

public class UserRole
{
    public Guid UserId { get; set; }
    public Role Role { get; set; }
}

/// <summary>
/// Değiştirilemez işlem kaydı. Uygulama katmanında güncelleme/silme engellenir,
/// veritabanında da tetikleyici ile korunur.
/// </summary>
public class AuditEntry
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? ActorId { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public required string EntityId { get; set; }

    /// <summary>JSON ayrıntı (jsonb).</summary>
    public string? Details { get; set; }
}
