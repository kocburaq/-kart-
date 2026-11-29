namespace Isg.Api.Domain;

public enum TemplateKind
{
    /// <summary>Ana iş izin formu: her kartta bir tane, zorunlu.</summary>
    Main,

    /// <summary>Ek izin formu: ana formdaki seçimlere göre karta bağlanır.</summary>
    Supplement,
}

public enum TemplateVersionStatus
{
    /// <summary>Düzenlenebilir taslak; kartlarda kullanılmaz.</summary>
    Draft,

    /// <summary>Yayında; yeni kartlar bu sürümü kullanır. Değiştirilemez.</summary>
    Published,

    /// <summary>Yerini yeni sürüme bıraktı; onu kullanan eski kartlar okunabilir kalır.</summary>
    Retired,
}

public class FormTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Kalıcı kod (örn. "sicak-islem"); ana formdaki bağlantılar bu kodla yapılır.</summary>
    public required string Code { get; set; }
    public required string Name { get; set; }

    /// <summary>Kart ağacında ve seri numarasında kullanılan kısa ad (örn. "SI").</summary>
    public required string ShortCode { get; set; }
    public TemplateKind Kind { get; set; }

    /// <summary>Şablonun kaynağına dair not (örn. hangi kâğıt formdan, nelerin doğrulanması gerektiği).</summary>
    public string? SourceNote { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<FormTemplateVersion> Versions { get; set; } = [];
}

public class FormTemplateVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TemplateId { get; set; }
    public FormTemplate Template { get; set; } = null!;
    public int Version { get; set; }
    public TemplateVersionStatus Status { get; set; }

    /// <summary>Form şeması (jsonb). Yayınlandıktan sonra değiştirilemez.</summary>
    public required string Schema { get; set; }
    public string? ChangeNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedById { get; set; }
}

public enum PermitStatus
{
    /// <summary>Firma (veya firma adına admin) hazırlıyor; mühendis iade ettiyse düzeltiliyor.</summary>
    Draft,

    /// <summary>Tam önizleme onaylanıp gönderildi; mühendis kontrolünde. İçerik artık değiştirilemez.</summary>
    Submitted,

    /// <summary>Gönderilmeden iptal edilen taslak.</summary>
    Cancelled,

    /// <summary>Mühendis gerekçeli olarak reddetti.</summary>
    Rejected,

    /// <summary>Mühendis kontrolü tamam; ekipteki her çalışanın beyanı ve imzası bekleniyor.</summary>
    TeamSigning,

    /// <summary>Sahada sıralı onaylar: alan sorumlusu, vardiya mühendisi, işi yapacak yetkili, gerekirse ilave onaylar.</summary>
    SiteApproval,

    /// <summary>Tüm onaylar tamam; başlangıç saati bekleniyor.</summary>
    Ready,

    /// <summary>İzin geçerli; çalışma yapılabilir.</summary>
    Active,

    /// <summary>Uygunsuzluk veya acil durum nedeniyle durduruldu.</summary>
    Stopped,

    /// <summary>Bitiş saati geçti; çalışma yapılamaz. 30 dakika içinde aynı gün uzatılabilir.</summary>
    Expired,

    /// <summary>Kapanış imzaları tamam.</summary>
    Closed,
}

/// <summary>İş kartı: bir ana form, ona bağlı ek formlar ve çalışacak ekip.</summary>
public class Permit
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Okunabilir seri numarası (örn. 2026-000123).</summary>
    public required string SerialNo { get; set; }

    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public PermitStatus Status { get; set; } = PermitStatus.Draft;

    /// <summary>Kartı listede tanıtan kısa başlık.</summary>
    public required string Title { get; set; }

    /// <summary>İzin günlüktür: tek gün, başlangıç ve bitiş saati.</summary>
    public DateOnly WorkDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    /// <summary>
    /// Belge sürümü. Her değişiklikte artar; gönderim yalnızca önizlenen sürüm için kabul edilir.
    /// Aynı zamanda eşzamanlı düzenlemelere karşı iyimser kilit olarak kullanılır.
    /// </summary>
    public int Revision { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }
    public Guid CreatedById { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid UpdatedById { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? SubmittedById { get; set; }
    public int? SubmittedRevision { get; set; }

    // ---- Onay akışı (Faz 3)

    /// <summary>Onay turu. Mühendis iade ettiğinde artar; önceki turun onayları geçersiz kalır.</summary>
    public int Cycle { get; set; } = 1;

    /// <summary>
    /// Durum değişikliklerinde artan iyimser kilit. Belge sürümünden (Revision) ayrıdır: onaylar belgeyi değiştirmez
    /// ama aynı anda iki kişinin aynı adımı tamamlamasını engellemek gerekir.
    /// </summary>
    public int StateVersion { get; set; } = 1;

    public string? ReturnReason { get; set; }
    public string? RejectReason { get; set; }

    /// <summary>İlk planlanan bitiş saati (uzatmalardan önce).</summary>
    public TimeOnly? OriginalEndTime { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    // Durdurma (açık bulgu)
    public DateTimeOffset? StoppedAt { get; set; }
    public Guid? StoppedById { get; set; }
    public Role? StoppedRole { get; set; }
    public string? StopReason { get; set; }
    public bool StoppedByAlarm { get; set; }

    /// <summary>Yeniden başlatma için ilk imzayı atan kişi (ikinci, farklı kişi tamamlar).</summary>
    public Guid? RestartFirstById { get; set; }
    public Role? RestartFirstRole { get; set; }
    public string? RestartCorrection { get; set; }

    // Uzatma talebi: alan sorumlusu ister, vardiya mühendisi onaylar.
    public TimeOnly? PendingExtensionEnd { get; set; }
    public Guid? PendingExtensionById { get; set; }
    public string? PendingExtensionReason { get; set; }

    /// <summary>Kapanış için ilk imzayı atan kişi ve rolü.</summary>
    public Guid? CloseFirstById { get; set; }
    public Role? CloseFirstRole { get; set; }

    public List<PermitForm> Forms { get; set; } = [];
    public List<PermitMember> Members { get; set; } = [];
    public List<PermitApproval> Approvals { get; set; } = [];
    public List<PermitEvent> Events { get; set; } = [];
}

public class PermitForm
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PermitId { get; set; }

    public Guid TemplateVersionId { get; set; }
    public FormTemplateVersion TemplateVersion { get; set; } = null!;

    public TemplateKind Kind { get; set; }

    /// <summary>Ek formun hangi seçim nedeniyle bağlandığı (örn. "Sınırlandırılmış Alan").</summary>
    public string? Source { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Doldurulan veri (jsonb), şemaya göre süzülmüş.</summary>
    public string Data { get; set; } = "{}";
}

/// <summary>Kartta çalışacak firma personeli.</summary>
public class PermitMember
{
    public Guid PermitId { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public bool IsLeader { get; set; }
}
