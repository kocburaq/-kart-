using System.Security.Claims;
using System.Text.Json;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Forms;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

/// <summary>İşlemi yapan kişi: kimlik ve rolleri.</summary>
public sealed record Actor(Guid Id, IReadOnlySet<Role> Roles)
{
    public static Actor From(ClaimsPrincipal p) =>
        new(p.UserId(), Enum.GetValues<Role>().Where(p.Has).ToHashSet());

    public bool Has(Role r) => Roles.Contains(r);
}

public sealed record PermitTimes(DateTimeOffset StartsAt, DateTimeOffset EndsAt, DateTimeOffset WindowEndsAt);

public static class WorkflowActions
{
    public const string Review = "review";
    public const string Revise = "revise";
    public const string Sign = "sign";
    public const string Approve = "approve";
    public const string Stop = "stop";
    public const string Restart = "restart";
    public const string ExtendRequest = "extend-request";
    public const string ExtendConfirm = "extend-confirm";
    public const string Close = "close";
    public const string PostCheck60 = "post-check-60";
    public const string PostCheck180 = "post-check-180";
}

/// <summary>
/// İş kartı onay akışının kuralları. Her işlem için "şu an, bu kişi yapabilir mi, yapamıyorsa neden" sorusunun
/// tek cevabı buradadır: API uçları ve arayüzdeki butonlar aynı fonksiyonları kullanır.
/// </summary>
public class WorkflowService(IsgDbContext db, TimeProvider clock, PermitService permits)
{
    public static readonly TimeSpan ExtensionWindow = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan[] WarningsBeforeEnd = [TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(10)];
    public const int HseRiskThreshold = 7;
    public const int SeniorRiskThreshold = 9;
    public const int RescueMinutesLimit = 15;

    public DateTimeOffset Now => clock.GetUtcNow().ToUniversalTime();

    public Task<EmergencyAlarm?> ActiveAlarmAsync() => db.Alarms.FirstOrDefaultAsync(a => a.EndedAt == null);

    // ------------------------------------------------------------------ zaman

    public PermitTimes Times(Permit p)
    {
        // Fabrika yerel saatinden UTC'ye: veritabanı (timestamptz) yalnızca UTC kabul eder.
        DateTimeOffset At(TimeOnly t)
        {
            var local = p.WorkDate.ToDateTime(t);
            return new DateTimeOffset(local, permits.FactoryZone.GetUtcOffset(local)).ToUniversalTime();
        }
        var end = At(p.EndTime);
        return new PermitTimes(At(p.StartTime), end, end + ExtensionWindow);
    }

    /// <summary>
    /// Saatle gelen geçişler: başlangıçta aktifleşme, bitişte pasife düşme. Hem okuma sırasında hem arka plan
    /// zamanlayıcısında çağrılır; geçişin kaydı gerçekleştiği ana (başlangıç/bitiş saati) yazılır.
    /// </summary>
    public bool Refresh(Permit p)
    {
        var now = Now;
        var t = Times(p);
        var changed = false;

        // Başlamayı bekleyen kart, kontrol gecikse bile başlangıç saatinde aktifleşmiş sayılır (sonra süresi dolabilir).
        if (p.Status == PermitStatus.Ready && now >= t.StartsAt)
        {
            Activate(p, t.StartsAt);
            changed = true;
        }
        if (p.Status == PermitStatus.Active && now >= t.EndsAt)
        {
            p.Status = PermitStatus.Expired;
            AddEvent(p, PermitEventType.Expired, t.EndsAt, null, null, "Bitiş saati geldi; onaylı uzatma yok. Çalışma sürdürülemez.");
            changed = true;
        }
        if (p.Status is PermitStatus.Submitted or PermitStatus.TeamSigning or PermitStatus.SiteApproval && now >= t.EndsAt)
        {
            p.Status = PermitStatus.Expired;
            AddEvent(p, PermitEventType.Expired, t.EndsAt, null, null, "Onaylar bitiş saatine kadar tamamlanmadı; izin hiç aktifleşmedi.");
            changed = true;
        }
        if (changed) p.StateVersion++;
        return changed;
    }

    private void Activate(Permit p, DateTimeOffset at)
    {
        p.Status = PermitStatus.Active;
        p.ActivatedAt ??= at;
        AddEvent(p, PermitEventType.Activated, at, null, null, "Tüm onaylar tamam ve çalışma saati başladı.");
    }

    /// <summary>Onaylar tamamlandığında veya yeniden başlatmada saate göre varılacak durum.</summary>
    private void SetStatusByTime(Permit p)
    {
        var t = Times(p);
        var now = Now;
        if (now < t.StartsAt) p.Status = PermitStatus.Ready;
        else if (now < t.EndsAt) Activate(p, now);
        else
        {
            p.Status = PermitStatus.Expired;
            AddEvent(p, PermitEventType.Expired, now, null, null, "Bitiş saati geçtiği için izin aktifleşmedi.");
        }
    }

    // ------------------------------------------------------------------ gerekli onaylar

    public static Role RoleFor(ApprovalKind k) => k switch
    {
        ApprovalKind.EngineerReview => Role.Engineer,
        ApprovalKind.WorkerSign => Role.Worker,
        ApprovalKind.AreaOwner => Role.AreaOwner,
        ApprovalKind.ShiftEngineer => Role.ShiftEngineer,
        ApprovalKind.PermitAuthority => Role.PermitAuthority,
        ApprovalKind.Hse => Role.HseSpecialist,
        ApprovalKind.Senior => Role.SeniorApprover,
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    public static string Label(ApprovalKind k) => k switch
    {
        ApprovalKind.EngineerReview => "Mühendis kontrolü",
        ApprovalKind.WorkerSign => "Çalışan imzaları",
        ApprovalKind.AreaOwner => "Alan sorumlusu",
        ApprovalKind.ShiftEngineer => "Vardiya mühendisi",
        ApprovalKind.PermitAuthority => "İşi yapacak yetkili",
        ApprovalKind.Hse => "İlave İSG onayı",
        ApprovalKind.Senior => "Üst onay",
        _ => k.ToString(),
    };

    private static int? Risk(Permit p)
    {
        var main = PermitService.MainForm(p);
        var schema = PermitService.SchemaOf(main);
        var field = schema.AllFields.FirstOrDefault(f => f.Type == FieldTypes.RiskScore);
        return field is null ? null : FormEngine.RiskScore(schema, PermitService.DataOf(main), field.Id);
    }

    private static JsonElement? FormData(Permit p, string code)
    {
        var f = p.Forms.FirstOrDefault(x => x.TemplateVersion.Template.Code == code);
        return f is null ? null : PermitService.DataOf(f);
    }

    /// <summary>İlave İSG onayının neden gerektiği; gerekmiyorsa null. (Eşik İSG tarafından onaylanmalı.)</summary>
    public static string? HseReason(Permit p)
    {
        if (Risk(p) is >= HseRiskThreshold and var r) return $"Risk skoru {r} (≥ {HseRiskThreshold})";
        var supplements = p.Forms.Where(f => f.Kind == TemplateKind.Supplement).Select(f => f.TemplateVersion.Template.ShortCode).ToList();
        return supplements.Count > 0 ? $"Ek izin var: {string.Join(", ", supplements)}" : null;
    }

    /// <summary>Kâğıt formların istediği üst onayların gerekçeleri; boşsa üst onay gerekmez.</summary>
    public static List<string> SeniorReasons(Permit p)
    {
        var reasons = new List<string>();
        if (Risk(p) is >= SeniorRiskThreshold and var r) reasons.Add($"Risk skoru {r}: JSA'da RDS 9–10 müdür onayı");

        if (FormData(p, "kurtarma-plani") is { } rescue && rescue.TryGetProperty("kurtarmaSuresi", out var mins) && mins.GetDouble() > RescueMinutesLimit)
            reasons.Add($"Kurtarma {mins.GetDouble():0} dk sürecek (> {RescueMinutesLimit} dk): fabrika direktörü onayı");

        if (FormData(p, "kapali-alan") is { } confined
            && confined.TryGetProperty("kontrol", out var k) && k.TryGetProperty("m05", out var m05)
            && m05.TryGetProperty("options", out var opts)
            && opts.EnumerateArray().Any(o => o.GetString() is "oksijen-tuplu-maske" or "hava-beslemeli-maske"))
            reasons.Add("Kapalı alanda temiz hava beslemeli tüp/maske: CP, mühendislik müdürü ve fabrika direktörü onayı");
        return reasons;
    }

    /// <summary>Sahada sırayla alınacak onaylar.</summary>
    public static List<ApprovalKind> SiteSteps(Permit p)
    {
        var steps = new List<ApprovalKind> { ApprovalKind.AreaOwner, ApprovalKind.ShiftEngineer, ApprovalKind.PermitAuthority };
        if (HseReason(p) is not null) steps.Add(ApprovalKind.Hse);
        if (SeniorReasons(p).Count > 0) steps.Add(ApprovalKind.Senior);
        return steps;
    }

    public static IEnumerable<PermitApproval> Current(Permit p) => p.Approvals.Where(a => a.Cycle == p.Cycle);

    public static ApprovalKind? NextSiteStep(Permit p)
    {
        var done = Current(p).Select(a => a.Kind).ToHashSet();
        foreach (var k in SiteSteps(p))
            if (!done.Contains(k)) return k;
        return null;
    }

    /// <summary>Kapalı alan izni varsa alan sorumlusu girişten önceki ölçümleri onayıyla birlikte girer.</summary>
    public static bool NeedsMeasurements(Permit p, ApprovalKind k) =>
        k == ApprovalKind.AreaOwner && p.Forms.Any(f => f.TemplateVersion.Template.Code == "kapali-alan");

    public static bool HasHotWork(Permit p) => p.Forms.Any(f => f.TemplateVersion.Template.Code == "sicak-islem");

    /// <summary>Bir kişi aynı turda fabrika tarafında tek bir onay verebilir (aynı aktörün iki rolü yasak).</summary>
    private static bool UsedInCycle(Permit p, Guid userId) =>
        Current(p).Any(a => a.UserId == userId && a.Kind != ApprovalKind.WorkerSign);

    // ------------------------------------------------------------------ yapılabilir mi? (null = evet)

    private const string AlarmMessage = "Acil durum alarmı açık: aktivasyon, uzatma ve yeniden başlatma kilitli.";

    public static string? CanReview(Permit p, Actor a)
    {
        if (!a.Has(Role.Engineer)) return "Yalnızca mühendis inceleyebilir.";
        if (p.Status != PermitStatus.Submitted) return "Kart mühendis kontrolünde değil.";
        return null;
    }

    /// <summary>Tam onaydan önce mühendis revizyon için iade veya ret yapabilir; bu, alınmış tüm onayları sıfırlar.</summary>
    public static string? CanRevise(Permit p, Actor a)
    {
        if (!a.Has(Role.Engineer)) return "Yalnızca mühendis iade edebilir.";
        if (p.Status is not (PermitStatus.TeamSigning or PermitStatus.SiteApproval or PermitStatus.Ready))
            return "Kart yalnızca tam onaydan önce iade edilebilir; aktifleşmiş kart değiştirilemez.";
        return null;
    }

    public static string? CanSign(Permit p, Actor a)
    {
        if (p.Status != PermitStatus.TeamSigning) return "Kart çalışan imzası aşamasında değil.";
        var member = p.Members.FirstOrDefault(m => m.UserId == a.Id);
        if (member is null) return "Bu kartın ekibinde değilsiniz.";
        if (!PermitService.IsEligibleWorker(member.User, p.CompanyId)) return "Hesabınız bu firmada aktif çalışan değil.";
        if (Current(p).Any(x => x.Kind == ApprovalKind.WorkerSign && x.UserId == a.Id)) return "Bu kartı zaten imzaladınız.";
        return null;
    }

    public static string? CanApprove(Permit p, Actor a, ApprovalKind kind, bool alarm)
    {
        if (p.Status != PermitStatus.SiteApproval) return "Kart saha onayı aşamasında değil.";
        var next = NextSiteStep(p);
        if (next != kind) return next is null ? "Tüm onaylar alınmış." : $"Sıra şu an “{Label(next.Value)}” adımında.";
        if (!a.Has(RoleFor(kind))) return $"Bu adım için “{Label(kind)}” yetkisi gerekir.";
        if (UsedInCycle(p, a.Id)) return "Bu kartta zaten başka bir onay verdiniz; aynı kişi iki rolü üstlenemez.";
        if (alarm && SiteSteps(p)[^1] == kind) return AlarmMessage;
        return null;
    }

    public static string? CanStop(Permit p, Actor a)
    {
        if (!a.Has(Role.AreaOwner) && !a.Has(Role.HseSpecialist)) return "Yalnızca alan sorumlusu veya İSG uzmanı durdurabilir.";
        if (p.Status is not (PermitStatus.Active or PermitStatus.Ready)) return "Yalnızca aktif veya başlamayı bekleyen izin durdurulabilir.";
        return null;
    }

    /// <summary>
    /// Yeniden başlatma iki farklı kişinin imzasıyla olur: normal durdurmada durduran kişi ve diğer rol
    /// (alan sorumlusu ↔ İSG); alarm durdurmasında bir alan sorumlusu ve bir İSG uzmanı.
    /// </summary>
    public static string? CanRestart(Permit p, Actor a, bool alarm, out Role covers)
    {
        covers = default;
        if (p.Status != PermitStatus.Stopped) return "Kart durdurulmuş değil.";
        if (alarm) return AlarmMessage;
        if (p.RestartFirstById == a.Id) return "İlk imzayı siz attınız; ikinci imza başka bir yetkiliden alınmalı.";

        var stopperRole = p.StoppedRole ?? Role.AreaOwner;
        var otherRole = stopperRole == Role.AreaOwner ? Role.HseSpecialist : Role.AreaOwner;

        if (p.StoppedByAlarm)
        {
            var needed = new[] { Role.AreaOwner, Role.HseSpecialist }.Where(r => r != p.RestartFirstRole && a.Has(r)).ToList();
            if (needed.Count == 0) return "Alarm sonrası devam için bir alan sorumlusu ve bir İSG uzmanının ayrı ayrı imzası gerekir.";
            covers = needed[0];
            return null;
        }

        if (p.RestartFirstById is null)
        {
            if (a.Id == p.StoppedById) { covers = stopperRole; return null; }
            if (a.Has(otherRole)) { covers = otherRole; return null; }
            return "Yeniden başlatmayı durduran kişi ve diğer rol (alan sorumlusu / İSG) birlikte onaylar.";
        }
        // İkinci imza: ilk imza durdurandan geldiyse diğer rol, diğer rolden geldiyse durduran kişi.
        if (p.RestartFirstById == p.StoppedById)
        {
            if (a.Has(otherRole)) { covers = otherRole; return null; }
            return $"İkinci imza {(otherRole == Role.HseSpecialist ? "bir İSG uzmanından" : "bir alan sorumlusundan")} alınmalı.";
        }
        if (a.Id == p.StoppedById) { covers = stopperRole; return null; }
        return "İkinci imza izni durduran kişiden alınmalı.";
    }

    public string? CanRequestExtension(Permit p, Actor a, bool alarm)
    {
        if (!a.Has(Role.AreaOwner)) return "Uzatmayı alan sorumlusu talep eder.";
        if (alarm) return AlarmMessage;
        if (p.PendingExtensionEnd is not null) return "Onay bekleyen bir uzatma talebi zaten var.";
        var t = Times(p);
        var now = Now;
        if (p.Status == PermitStatus.Active && now < t.EndsAt) return null;
        if (p.Status == PermitStatus.Expired && p.ActivatedAt is not null && now < t.WindowEndsAt) return null;
        if (p.Status == PermitStatus.Expired && p.ActivatedAt is not null) return "30 dakikalık uzatma süresi doldu; yeni günlük izin gerekir.";
        return "Yalnızca aktif izin veya süresi yeni dolmuş izin uzatılabilir.";
    }

    public string? CanConfirmExtension(Permit p, Actor a, bool alarm)
    {
        if (!a.Has(Role.ShiftEngineer)) return "Uzatmayı vardiya mühendisi onaylar.";
        if (p.PendingExtensionEnd is null) return "Onay bekleyen uzatma talebi yok.";
        if (alarm) return AlarmMessage;
        if (p.PendingExtensionById == a.Id) return "Talebi yapan kişi onaylayamaz; iki ayrı onay gerekir.";
        if (p.Status is not (PermitStatus.Active or PermitStatus.Expired)) return "Kart uzatılabilir durumda değil.";
        if (Now >= Times(p).WindowEndsAt) return "30 dakikalık uzatma süresi doldu; yeni günlük izin gerekir.";
        return null;
    }

    /// <summary>Kapanış: işi yapacak yetkili ve alan sorumlusu, iki ayrı kişi.</summary>
    public static string? CanClose(Permit p, Actor a, out Role covers)
    {
        covers = default;
        if (p.Status is not (PermitStatus.Active or PermitStatus.Stopped or PermitStatus.Expired) || p.ActivatedAt is null)
            return "Yalnızca başlamış bir iş kapatılabilir.";
        if (p.CloseFirstById == a.Id) return "İlk kapanış imzasını siz attınız; ikinci imza başka bir yetkiliden alınmalı.";
        var options = new[] { Role.PermitAuthority, Role.AreaOwner }.Where(r => r != p.CloseFirstRole && a.Has(r)).ToList();
        if (options.Count == 0)
            return p.CloseFirstRole is null
                ? "Kapanışı işi yapacak yetkili ve alan sorumlusu imzalar."
                : $"İkinci kapanış imzası {(p.CloseFirstRole == Role.AreaOwner ? "işi yapacak yetkiliden" : "alan sorumlusundan")} alınmalı.";
        covers = options[0];
        return null;
    }

    public string? CanPostCheck(Permit p, Actor a, int minutes)
    {
        if (!HasHotWork(p)) return "Bu kartta sıcak işlem yok.";
        if (p.Status != PermitStatus.Closed || p.ClosedAt is null) return "Kontrol, iş kapandıktan sonra yapılır.";
        if (!a.Has(Role.HseSpecialist) && !a.Has(Role.AreaOwner)) return "Kontrolü İSG uzmanı veya alan sorumlusu (yangın gözcüsü adına) imzalar.";
        if (PostCheckDone(p, minutes)) return "Bu kontrol zaten yapıldı.";
        if (Now < p.ClosedAt.Value.AddMinutes(minutes)) return $"Kontrol iş bitiminden {minutes} dakika sonra yapılabilir.";
        return null;
    }

    public static bool PostCheckDone(Permit p, int minutes) =>
        p.Events.Any(e => e.Type == PermitEventType.PostCheck && e.Note == PostCheckNote(minutes));

    public static string PostCheckNote(int minutes) => minutes == 60
        ? "Çalışma alanı iş bitiminden 60 dk sonra kontrol edildi; alan güvenli, yangın riski yok."
        : "Çalışma alanının son kontrolü iş bitiminden 3 saat sonra yapıldı; alan güvenli, yangın riski yok.";

    /// <summary>Bu kişinin bu kartta şu an yapabileceği işlemler (arayüzdeki butonlar ve bekleyen işler listesi).</summary>
    public List<string> Actions(Permit p, Actor a, bool alarm)
    {
        var list = new List<string>();
        if (CanReview(p, a) is null) list.Add(WorkflowActions.Review);
        if (CanRevise(p, a) is null) list.Add(WorkflowActions.Revise);
        if (CanSign(p, a) is null) list.Add(WorkflowActions.Sign);
        if (NextSiteStep(p) is { } k && CanApprove(p, a, k, alarm) is null) list.Add($"{WorkflowActions.Approve}:{k}");
        if (CanStop(p, a) is null) list.Add(WorkflowActions.Stop);
        if (CanRestart(p, a, alarm, out _) is null) list.Add(WorkflowActions.Restart);
        if (CanRequestExtension(p, a, alarm) is null) list.Add(WorkflowActions.ExtendRequest);
        if (CanConfirmExtension(p, a, alarm) is null) list.Add(WorkflowActions.ExtendConfirm);
        if (CanClose(p, a, out _) is null) list.Add(WorkflowActions.Close);
        if (CanPostCheck(p, a, 60) is null) list.Add(WorkflowActions.PostCheck60);
        if (CanPostCheck(p, a, 180) is null) list.Add(WorkflowActions.PostCheck180);
        return list;
    }

    // ------------------------------------------------------------------ geçişler

    public PermitEvent AddEvent(Permit p, PermitEventType type, DateTimeOffset at, Guid? userId, Role? role, string? note,
        Guid? signatureId = null, object? data = null)
    {
        var e = new PermitEvent
        {
            PermitId = p.Id, Type = type, At = at, UserId = userId, Role = role, Note = note, SignatureFileId = signatureId,
            Data = data is null ? null : JsonSerializer.Serialize(data, JsonSerializerOptions.Web),
        };
        p.Events.Add(e);
        db.PermitEvents.Add(e);
        return e;
    }

    private PermitApproval AddApproval(Permit p, ApprovalKind kind, Actor a, string? comment, Guid? signatureId, object? data = null)
    {
        var approval = new PermitApproval
        {
            PermitId = p.Id, Kind = kind, Cycle = p.Cycle, UserId = a.Id, Role = RoleFor(kind), At = Now,
            Comment = comment, SignatureFileId = signatureId,
            Data = data is null ? null : JsonSerializer.Serialize(data, JsonSerializerOptions.Web),
        };
        p.Approvals.Add(approval);
        db.PermitApprovals.Add(approval);
        return approval;
    }

    public void ReviewApprove(Permit p, Actor a, string? comment)
    {
        AddApproval(p, ApprovalKind.EngineerReview, a, comment, null);
        AddEvent(p, PermitEventType.Reviewed, Now, a.Id, Role.Engineer, comment ?? "Mühendis kontrolü tamamlandı.");
        p.Status = p.Members.Count > 0 ? PermitStatus.TeamSigning : PermitStatus.SiteApproval;
        p.StateVersion++;
    }

    /// <summary>İade: kart düzeltilmek üzere firmaya döner; bu turda alınmış tüm onaylar geçersiz olur.</summary>
    public void Return(Permit p, Actor a, string reason)
    {
        AddEvent(p, PermitEventType.Returned, Now, a.Id, Role.Engineer, reason,
            data: new { cycle = p.Cycle, invalidated = Current(p).Count() });
        p.Status = PermitStatus.Draft;
        p.ReturnReason = reason;
        p.Cycle++;
        p.StateVersion++;
    }

    public void Reject(Permit p, Actor a, string reason)
    {
        AddEvent(p, PermitEventType.Rejected, Now, a.Id, Role.Engineer, reason);
        p.Status = PermitStatus.Rejected;
        p.RejectReason = reason;
        p.StateVersion++;
    }

    public void WorkerSign(Permit p, Actor a, Guid signatureId)
    {
        AddApproval(p, ApprovalKind.WorkerSign, a, "Okudum ve onaylıyorum.", signatureId);
        AddEvent(p, PermitEventType.WorkerSigned, Now, a.Id, Role.Worker, null, signatureId);
        var signed = Current(p).Where(x => x.Kind == ApprovalKind.WorkerSign).Select(x => x.UserId).ToHashSet();
        if (p.Members.All(m => signed.Contains(m.UserId))) p.Status = PermitStatus.SiteApproval;
        p.StateVersion++;
    }

    public void SiteApprove(Permit p, ApprovalKind kind, Actor a, string? comment, Guid signatureId, IEnumerable<Guid> photoIds, object? measurements)
    {
        var photos = photoIds.ToList();
        AddApproval(p, kind, a, comment, signatureId, new { photos, measurements });
        AddEvent(p, PermitEventType.Approved, Now, a.Id, RoleFor(kind), comment ?? Label(kind), signatureId, new { kind, photos, measurements });
        if (NextSiteStep(p) is null) SetStatusByTime(p);
        p.StateVersion++;
    }

    public void StopPermit(Permit p, Actor a, string reason, bool byAlarm)
    {
        var role = a.Has(Role.HseSpecialist) && (byAlarm || !a.Has(Role.AreaOwner)) ? Role.HseSpecialist : Role.AreaOwner;
        p.Status = PermitStatus.Stopped;
        p.StoppedAt = Now;
        p.StoppedById = a.Id;
        p.StoppedRole = role;
        p.StopReason = reason;
        p.StoppedByAlarm = byAlarm;
        p.RestartFirstById = null;
        p.RestartFirstRole = null;
        p.RestartCorrection = null;
        AddEvent(p, byAlarm ? PermitEventType.AlarmStopped : PermitEventType.Stopped, Now, a.Id, role, reason);
        p.StateVersion++;
    }

    /// <summary>Yeniden başlatma imzası; ikinci (farklı) imza ile kart saate göre aktif/başlamayı bekliyor durumuna döner.</summary>
    public bool RestartSign(Permit p, Actor a, Role covers, string? correction, Guid signatureId, IEnumerable<Guid> photoIds)
    {
        var photos = photoIds.ToList();
        AddEvent(p, PermitEventType.RestartSigned, Now, a.Id, covers, correction, signatureId, new { photos });
        p.StateVersion++;
        if (p.RestartFirstById is null)
        {
            p.RestartFirstById = a.Id;
            p.RestartFirstRole = covers;
            p.RestartCorrection = correction;
            return false;
        }
        AddEvent(p, PermitEventType.Restarted, Now, a.Id, covers, "Düzeltme doğrulandı; çalışma yeniden başlatıldı.");
        p.StoppedAt = null;
        p.StoppedById = null;
        p.StoppedRole = null;
        p.StopReason = null;
        p.StoppedByAlarm = false;
        p.RestartFirstById = null;
        p.RestartFirstRole = null;
        p.RestartCorrection = null;
        SetStatusByTime(p);
        return true;
    }

    public void RequestExtension(Permit p, Actor a, TimeOnly newEnd, string reason, Guid signatureId)
    {
        p.PendingExtensionEnd = newEnd;
        p.PendingExtensionById = a.Id;
        p.PendingExtensionReason = reason;
        AddEvent(p, PermitEventType.ExtensionRequested, Now, a.Id, Role.AreaOwner, reason, signatureId, new { newEnd = newEnd.ToString("HH:mm") });
        p.StateVersion++;
    }

    public void ConfirmExtension(Permit p, Actor a, Guid signatureId)
    {
        var newEnd = p.PendingExtensionEnd!.Value;
        AddEvent(p, PermitEventType.Extended, Now, a.Id, Role.ShiftEngineer, p.PendingExtensionReason, signatureId,
            new { from = p.EndTime.ToString("HH:mm"), to = newEnd.ToString("HH:mm") });
        p.OriginalEndTime ??= p.EndTime;
        p.EndTime = newEnd;
        p.PendingExtensionEnd = null;
        p.PendingExtensionById = null;
        p.PendingExtensionReason = null;
        if (p.Status == PermitStatus.Expired) Activate(p, Now);
        p.StateVersion++;
    }

    public bool CloseSign(Permit p, Actor a, Role covers, string? note, Guid signatureId, IEnumerable<Guid> photoIds)
    {
        var photos = photoIds.ToList();
        AddEvent(p, PermitEventType.CloseSigned, Now, a.Id, covers,
            note ?? "İş tamamlandı. İşyeri temiz, düzenli ve emniyetli bir şekilde teslim edildi.", signatureId, new { photos });
        p.StateVersion++;
        if (p.CloseFirstById is null)
        {
            p.CloseFirstById = a.Id;
            p.CloseFirstRole = covers;
            return false;
        }
        p.Status = PermitStatus.Closed;
        p.ClosedAt = Now;
        p.PendingExtensionEnd = null;
        p.PendingExtensionById = null;
        p.PendingExtensionReason = null;
        AddEvent(p, PermitEventType.Closed, Now, a.Id, covers, "Kapanış imzaları tamamlandı.");
        return true;
    }

    public void PostCheck(Permit p, Actor a, int minutes, Guid signatureId, string? note)
    {
        var role = a.Has(Role.HseSpecialist) ? Role.HseSpecialist : Role.AreaOwner;
        AddEvent(p, PermitEventType.PostCheck, Now, a.Id, role, PostCheckNote(minutes), signatureId, new { minutes, note });
        p.StateVersion++;
    }
}
