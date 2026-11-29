namespace Isg.Api.Domain;

/// <summary>Kartın aktifleşmesi için gereken onay türleri.</summary>
public enum ApprovalKind
{
    EngineerReview,
    WorkerSign,
    AreaOwner,
    ShiftEngineer,
    PermitAuthority,

    /// <summary>İş türü/risk gerektiriyorsa ilave İSG onayı.</summary>
    Hse,

    /// <summary>Üst onay: JSA risk 9–10 (müdür), kurtarma &gt; 15 dk veya temiz hava tüpü (direktör).</summary>
    Senior,
}

/// <summary>Bir onay turunda verilmiş tek bir onay. İade ile tur artınca eskiler geçersiz sayılır ama silinmez.</summary>
public class PermitApproval
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PermitId { get; set; }
    public ApprovalKind Kind { get; set; }
    public int Cycle { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public Role Role { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Comment { get; set; }
    public Guid? SignatureFileId { get; set; }

    /// <summary>Onayla birlikte girilen saha verisi (örn. kapalı alan ölçümleri), jsonb.</summary>
    public string? Data { get; set; }
}

public enum PermitEventType
{
    Submitted,
    Returned,
    Rejected,
    Reviewed,
    WorkerSigned,
    Approved,
    Activated,
    Stopped,
    AlarmStopped,
    RestartSigned,
    Restarted,
    ExtensionRequested,
    Extended,
    Expired,
    CloseSigned,
    Closed,
    PostCheck,
}

/// <summary>Kart zaman çizelgesi: durdurma, uzatma, kapanış imzaları ve otomatik geçişler.</summary>
public class PermitEvent
{
    public long Id { get; set; }
    public Guid PermitId { get; set; }
    public PermitEventType Type { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? UserId { get; set; }
    public Role? Role { get; set; }
    public string? Note { get; set; }
    public Guid? SignatureFileId { get; set; }

    /// <summary>Ek bilgi (fotoğraf kimlikleri, yeni bitiş saati vb.), jsonb.</summary>
    public string? Data { get; set; }
}

public enum PermitFileKind
{
    Signature,
    Photo,
}

/// <summary>Karta ait imza veya fotoğraf. İçerik diskte, özet (SHA-256) tekrar kullanımı engellemek için tutulur.</summary>
public class PermitFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PermitId { get; set; }
    public PermitFileKind Kind { get; set; }
    public required string ContentType { get; set; }
    public required string Sha256 { get; set; }
    public long Size { get; set; }
    public Guid UploadedById { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

/// <summary>Acil durum alarmı: açıkken tüm izinler durur, yeni aktivasyon/uzatma/yeniden başlatma kilitlenir.</summary>
public class EmergencyAlarm
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Reason { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public Guid StartedById { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public Guid? EndedById { get; set; }
    public string? EndNote { get; set; }
}
