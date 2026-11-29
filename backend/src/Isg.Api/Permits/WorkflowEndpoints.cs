using System.Globalization;
using System.Text.Json;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Features;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

// ---------------------------------------------------------------- DTO'lar

public record ApprovalDto(Guid UserId, string UserName, DateTimeOffset At, string? Comment, Guid? SignatureId, IReadOnlyList<Guid> Photos, JsonElement? Measurements);

public record WorkflowStepDto(string Key, string Label, Role Role, string Status, string? Reason, IReadOnlyList<ApprovalDto> Approvals, IReadOnlyList<string> Waiting);

public record PermitEventDto(PermitEventType Type, DateTimeOffset At, string? UserName, Role? Role, string? Note, Guid? SignatureId, JsonElement? Data);

public record StopDto(DateTimeOffset At, string? ByName, Role? Role, string? Reason, bool ByAlarm, string? FirstSignerName, Role? FirstSignerRole, string? Correction);

public record ExtensionDto(string NewEndTime, string? ByName, string? Reason);

public record PostCheckDto(int Minutes, DateTimeOffset DueAt, bool Done, string? ByName, DateTimeOffset? At);

public record WorkflowDto(
    int Cycle, int StateVersion, string? ReturnReason, string? RejectReason,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, DateTimeOffset WindowEndsAt, string? OriginalEndTime,
    DateTimeOffset? ActivatedAt, DateTimeOffset? ClosedAt,
    IReadOnlyList<WorkflowStepDto> Steps, IReadOnlyList<string> Actions, bool NeedsMeasurements,
    StopDto? Stop, ExtensionDto? PendingExtension, string? CloseFirstName, Role? CloseFirstRole,
    IReadOnlyList<PostCheckDto> PostChecks, IReadOnlyList<PermitEventDto> Events);

public record MeasurementsDto(double? Oksijen, double? Lel, double? Sicaklik);
public record ReviewRequest(int StateVersion, string? Decision, string? Comment);
public record SignRequest(int StateVersion, bool Confirm, string? Signature);
public record ApproveRequest(int StateVersion, ApprovalKind Kind, string? Signature, List<string>? Photos, string? Comment, MeasurementsDto? Measurements);
public record StopRequest(int StateVersion, string? Reason);
public record RestartRequest(int StateVersion, string? Correction, string? Signature, List<string>? Photos);
public record ExtendRequest(int StateVersion, string? NewEndTime, string? Reason, string? Signature);
public record SignatureRequest(int StateVersion, string? Signature);
public record CloseRequest(int StateVersion, string? Signature, List<string>? Photos, string? Note);
public record PostCheckRequest(int StateVersion, int Minutes, string? Signature, string? Note);

public record InboxItem(PermitListItem Permit, IReadOnlyList<string> Actions, string Summary);
public record AlarmDto(bool Active, Guid? Id, string? Reason, DateTimeOffset? StartedAt, string? StartedByName);
public record AlarmStartRequest(string? Reason);
public record AlarmEndRequest(string? Note);

public static class WorkflowEndpoints
{
    public static void MapWorkflowEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/permits/{id:guid}").RequireAuthorization();
        g.MapPost("/review", Review);
        g.MapPost("/sign", Sign);
        g.MapPost("/approve", Approve);
        g.MapPost("/stop", Stop);
        g.MapPost("/restart", Restart);
        g.MapPost("/extend", Extend);
        g.MapPost("/extend/confirm", ConfirmExtend);
        g.MapPost("/close", Close);
        g.MapPost("/post-check", PostCheck);
        g.MapGet("/files/{fileId:guid}", File);

        app.MapGet("/api/inbox", Inbox).RequireAuthorization();

        var alarm = app.MapGroup("/api/alarm").RequireAuthorization();
        alarm.MapGet("/", GetAlarm);
        alarm.MapPost("/start", StartAlarm);
        alarm.MapPost("/end", EndAlarm);
    }

    // ---------------------------------------------------------------- görünüm

    public static async Task<WorkflowDto> BuildAsync(Permit p, Actor actor, WorkflowService wf, IsgDbContext db)
    {
        var alarm = await wf.ActiveAlarmAsync() is not null;
        var ids = p.Events.Where(e => e.UserId != null).Select(e => e.UserId!.Value)
            .Concat(p.Approvals.Select(x => x.UserId))
            .Concat(new[] { p.StoppedById, p.RestartFirstById, p.PendingExtensionById, p.CloseFirstById }.Where(x => x != null).Select(x => x!.Value))
            .Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        string? Name(Guid? id) => id is { } x ? names.GetValueOrDefault(x) : null;

        var current = WorkflowService.Current(p).ToList();
        ApprovalDto ToDto(PermitApproval a)
        {
            List<Guid> photos = [];
            JsonElement? measurements = null;
            if (a.Data is not null)
            {
                var d = JsonDocument.Parse(a.Data).RootElement;
                if (d.TryGetProperty("photos", out var ph)) photos = ph.EnumerateArray().Select(x => x.GetGuid()).ToList();
                if (d.TryGetProperty("measurements", out var m) && m.ValueKind == JsonValueKind.Object) measurements = m.Clone();
            }
            // Aynı istekte eklenen onayın kullanıcı nesnesi yüklenmemiş olabilir; ad sözlükten alınır.
            return new ApprovalDto(a.UserId, Name(a.UserId) ?? "—", a.At, a.Comment, a.SignatureFileId, photos, measurements);
        }

        var preReview = p.Status is PermitStatus.Draft or PermitStatus.Cancelled;
        var reviewDone = current.Where(a => a.Kind == ApprovalKind.EngineerReview).ToList();
        var signed = current.Where(a => a.Kind == ApprovalKind.WorkerSign).ToList();
        var steps = new List<WorkflowStepDto>
        {
            new("EngineerReview", WorkflowService.Label(ApprovalKind.EngineerReview), Role.Engineer,
                reviewDone.Count > 0 ? "done" : p.Status == PermitStatus.Submitted ? "current" : "pending", null,
                reviewDone.Select(ToDto).ToList(), []),
            new("WorkerSign", WorkflowService.Label(ApprovalKind.WorkerSign), Role.Worker,
                signed.Count == p.Members.Count && reviewDone.Count > 0 ? "done" : p.Status == PermitStatus.TeamSigning ? "current" : "pending", null,
                signed.Select(ToDto).ToList(),
                p.Members.Where(m => signed.All(s => s.UserId != m.UserId)).Select(m => m.User.FullName).ToList()),
        };
        var next = WorkflowService.NextSiteStep(p);
        foreach (var k in WorkflowService.SiteSteps(p))
        {
            var done = current.Where(a => a.Kind == k).ToList();
            var reason = k switch
            {
                ApprovalKind.Hse => WorkflowService.HseReason(p),
                ApprovalKind.Senior => string.Join(" · ", WorkflowService.SeniorReasons(p)),
                _ => null,
            };
            var status = done.Count > 0 ? "done" : p.Status == PermitStatus.SiteApproval && next == k ? "current" : "pending";
            steps.Add(new WorkflowStepDto(k.ToString(), WorkflowService.Label(k), WorkflowService.RoleFor(k), status, reason, done.Select(ToDto).ToList(), []));
        }
        if (preReview) steps = steps.Select(s => s with { Status = "pending" }).ToList();

        var t = wf.Times(p);
        var postChecks = WorkflowService.HasHotWork(p) && p.ClosedAt is { } closed
            ? new[] { 60, 180 }.Select(m =>
            {
                var e = p.Events.FirstOrDefault(x => x.Type == PermitEventType.PostCheck && x.Note == WorkflowService.PostCheckNote(m));
                return new PostCheckDto(m, closed.AddMinutes(m), e is not null, Name(e?.UserId), e?.At);
            }).ToList()
            : [];

        return new WorkflowDto(
            p.Cycle, p.StateVersion, p.ReturnReason, p.RejectReason,
            t.StartsAt, t.EndsAt, t.WindowEndsAt, p.OriginalEndTime?.ToString("HH:mm"), p.ActivatedAt, p.ClosedAt,
            steps, wf.Actions(p, actor, alarm),
            next is { } n && WorkflowService.NeedsMeasurements(p, n),
            p.Status == PermitStatus.Stopped
                ? new StopDto(p.StoppedAt!.Value, Name(p.StoppedById), p.StoppedRole, p.StopReason, p.StoppedByAlarm, Name(p.RestartFirstById), p.RestartFirstRole, p.RestartCorrection)
                : null,
            p.PendingExtensionEnd is { } pe ? new ExtensionDto(pe.ToString("HH:mm"), Name(p.PendingExtensionById), p.PendingExtensionReason) : null,
            Name(p.CloseFirstById), p.CloseFirstRole, postChecks,
            p.Events.OrderBy(e => e.At).ThenBy(e => e.Id).Select(e => new PermitEventDto(e.Type, e.At, Name(e.UserId), e.Role, e.Note, e.SignatureFileId,
                e.Data is null ? null : JsonDocument.Parse(e.Data).RootElement.Clone())).ToList());
    }

    // ---------------------------------------------------------------- ortak

    /// <summary>
    /// Kartı yükler, saatle gelen geçişleri uygular ve istemcinin gördüğü durumla aynı olduğunu doğrular.
    /// Onay veren kişi kartın güncel hâlini görmüş olmalı.
    /// </summary>
    private static async Task<(Permit? P, IResult? Error)> Load(Guid id, int stateVersion, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db)
    {
        var p = await svc.LoadAsync(id);
        if (p is null || !PermitService.CanView(http.User, p) || p.Status == PermitStatus.Draft) return (null, Err.NotFound());
        if (wf.Refresh(p)) await db.SaveChangesAsync();
        if (p.StateVersion != stateVersion)
            return (null, Err.Conflict("Kartın durumu siz bakarken değişti. Güncel hâli yüklendi; kontrol edip tekrar deneyin.", "stale_state"));
        return (p, null);
    }

    private static async Task<IResult> Done(Permit p, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, string action, object? details = null)
    {
        audit.Add(http.User.UserId(), $"permit.{action}", "permit", p.Id, details ?? new { p.Status, p.StateVersion });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Err.Conflict("Kart aynı anda başka biri tarafından güncellendi. Sayfayı yenileyip tekrar deneyin.", "stale_state");
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            return Err.Conflict("Bu onay zaten verilmiş.", "duplicate");
        }
        return Results.Ok(await PermitEndpoints.ToDetail(p, http, svc, wf, db));
    }

    private static IResult Denied(string reason) => Err.Conflict(reason, "not_allowed");

    private static string? Clean(string? s, int max = 1000) => Text.Clean(s) is { } c ? (c.Length > max ? c[..max] : c) : null;

    /// <summary>İmza ve 1–3 fotoğrafı çözer, fotoğrafların bu kartta yeni olduğunu doğrular ve kaydeder.</summary>
    private static async Task<(Guid SignatureId, List<Guid> Photos, IResult? Error)> SaveEvidence(
        Permit p, Actor a, FileStore files, string? signature, List<string>? photos, int minPhotos)
    {
        var (sig, sigErr) = FileStore.Decode(signature, PermitFileKind.Signature);
        if (sig is null) return (default, [], Err.Bad(sigErr!, "invalid_signature"));

        photos ??= [];
        if (photos.Count < minPhotos) return (default, [], Err.Bad(minPhotos == 1 ? "En az bir fotoğraf ekleyin." : $"En az {minPhotos} fotoğraf ekleyin.", "photo_required"));
        if (photos.Count > FileStore.MaxPhotos) return (default, [], Err.Bad($"En fazla {FileStore.MaxPhotos} fotoğraf eklenebilir."));
        var decoded = new List<DecodedImage>();
        foreach (var ph in photos)
        {
            var (img, err) = FileStore.Decode(ph, PermitFileKind.Photo);
            if (img is null) return (default, [], Err.Bad(err!, "invalid_photo"));
            decoded.Add(img);
        }
        if (await files.CheckPhotosUniqueAsync(p.Id, decoded) is { } dupErr) return (default, [], Err.Conflict(dupErr, "duplicate_photo"));

        var sigFile = await files.SaveAsync(p.Id, sig, PermitFileKind.Signature, a.Id);
        var ids = new List<Guid>();
        foreach (var img in decoded) ids.Add((await files.SaveAsync(p.Id, img, PermitFileKind.Photo, a.Id)).Id);
        return (sigFile.Id, ids, null);
    }

    // ---------------------------------------------------------------- işlemler

    private static async Task<IResult> Review(Guid id, ReviewRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        var comment = Clean(req.Comment);

        switch (req.Decision)
        {
            case "approve":
                if (WorkflowService.CanReview(p!, a) is { } r1) return Denied(r1);
                wf.ReviewApprove(p!, a, comment);
                return await Done(p!, http, svc, wf, db, audit, "reviewed");
            case "return" or "reject":
                if (WorkflowService.CanReview(p!, a) is not null && WorkflowService.CanRevise(p!, a) is { } r2) return Denied(r2);
                if (comment is null) return Err.Bad(req.Decision == "return" ? "İade gerekçesi zorunludur." : "Ret gerekçesi zorunludur.", "reason_required");
                if (req.Decision == "return") wf.Return(p!, a, comment);
                else wf.Reject(p!, a, comment);
                return await Done(p!, http, svc, wf, db, audit, req.Decision == "return" ? "returned" : "rejected", new { reason = comment });
            default:
                return Err.Bad("Geçersiz karar.");
        }
    }

    private static async Task<IResult> Sign(Guid id, SignRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        if (WorkflowService.CanSign(p!, a) is { } r) return Denied(r);
        if (!req.Confirm) return Err.Bad("İzni okuyup “Okudum ve onaylıyorum” beyanını işaretleyin.", "confirm_required");

        var (sig, err) = FileStore.Decode(req.Signature, PermitFileKind.Signature);
        if (sig is null) return Err.Bad(err!, "invalid_signature");
        var file = await files.SaveAsync(p!.Id, sig, PermitFileKind.Signature, a.Id);
        wf.WorkerSign(p, a, file.Id);
        return await Done(p, http, svc, wf, db, audit, "worker_signed");
    }

    private static async Task<IResult> Approve(Guid id, ApproveRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        var alarm = await wf.ActiveAlarmAsync() is not null;
        if (WorkflowService.CanApprove(p!, a, req.Kind, alarm) is { } r) return Denied(r);

        object? measurements = null;
        if (WorkflowService.NeedsMeasurements(p!, req.Kind))
        {
            var m = req.Measurements;
            if (m?.Oksijen is not { } o || m.Sicaklik is not { } s) return Err.Bad("Kapalı alan için oksijen ve sıcaklık ölçümleri girilmeli.", "measurements_required");
            if (o is < 19.5 or > 23.5) return Err.Bad($"Ölçülen oksijen %{o.ToString("0.#", CultureInfo.InvariantCulture)}: güvenli aralık %19,5–23,5. Alana giriş onaylanamaz.", "unsafe_measurement");
            if (s is < 13 or > 35) return Err.Bad($"Alan sıcaklığı {s.ToString("0.#", CultureInfo.InvariantCulture)} °C: 13–35 °C arasında olmalı. Onaylanamaz.", "unsafe_measurement");
            if (m.Lel is { } lel && lel is < 0 or > 100) return Err.Bad("LEL değeri 0–100 arasında olmalı.");
            measurements = new { oksijen = o, lel = m.Lel, sicaklik = s };
        }

        var (sigId, photos, evErr) = await SaveEvidence(p!, a, files, req.Signature, req.Photos, 1);
        if (evErr is not null) return evErr;
        wf.SiteApprove(p!, req.Kind, a, Clean(req.Comment), sigId, photos, measurements);
        return await Done(p!, http, svc, wf, db, audit, "approved", new { kind = req.Kind, p!.Status });
    }

    private static async Task<IResult> Stop(Guid id, StopRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        if (WorkflowService.CanStop(p!, a) is { } r) return Denied(r);
        var reason = Clean(req.Reason);
        if (reason is null) return Err.Bad("Durdurma gerekçesi zorunludur.", "reason_required");
        wf.StopPermit(p!, a, reason, byAlarm: false);
        return await Done(p!, http, svc, wf, db, audit, "stopped", new { reason });
    }

    private static async Task<IResult> Restart(Guid id, RestartRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        var alarm = await wf.ActiveAlarmAsync() is not null;
        if (WorkflowService.CanRestart(p!, a, alarm, out var covers) is { } r) return Denied(r);

        // İlk imzada düzeltmenin açıklaması ve fotoğrafı zorunlu; ikinci imza doğrular.
        var first = p!.RestartFirstById is null;
        var correction = Clean(req.Correction);
        if (first && correction is null) return Err.Bad("Uygunsuzluğun nasıl giderildiğini yazın.", "reason_required");
        var (sigId, photos, evErr) = await SaveEvidence(p, a, files, req.Signature, req.Photos, first ? 1 : 0);
        if (evErr is not null) return evErr;
        var restarted = wf.RestartSign(p, a, covers, correction, sigId, photos);
        return await Done(p, http, svc, wf, db, audit, restarted ? "restarted" : "restart_signed");
    }

    private static async Task<IResult> Extend(Guid id, ExtendRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        if (wf.CanRequestExtension(p!, a, await wf.ActiveAlarmAsync() is not null) is { } r) return Denied(r);

        if (!TimeOnly.TryParseExact(req.NewEndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var newEnd))
            return Err.Bad("Yeni bitiş saatini girin.");
        if (newEnd <= p!.EndTime) return Err.Bad("Yeni bitiş saati mevcut bitişten sonra olmalı.");
        var newEndsAt = wf.Times(new Permit { SerialNo = "", Title = "", WorkDate = p.WorkDate, StartTime = p.StartTime, EndTime = newEnd }).EndsAt;
        if (newEndsAt <= wf.Now) return Err.Bad("Yeni bitiş saati şu andan sonra olmalı.");
        var reason = Clean(req.Reason);
        if (reason is null) return Err.Bad("Uzatma gerekçesi zorunludur.", "reason_required");
        var (sig, sigErr) = FileStore.Decode(req.Signature, PermitFileKind.Signature);
        if (sig is null) return Err.Bad(sigErr!, "invalid_signature");

        var file = await files.SaveAsync(p.Id, sig, PermitFileKind.Signature, a.Id);
        wf.RequestExtension(p, a, newEnd, reason, file.Id);
        return await Done(p, http, svc, wf, db, audit, "extension_requested", new { newEnd = req.NewEndTime, reason });
    }

    private static async Task<IResult> ConfirmExtend(Guid id, SignatureRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        if (wf.CanConfirmExtension(p!, a, await wf.ActiveAlarmAsync() is not null) is { } r) return Denied(r);
        var (sig, sigErr) = FileStore.Decode(req.Signature, PermitFileKind.Signature);
        if (sig is null) return Err.Bad(sigErr!, "invalid_signature");

        var file = await files.SaveAsync(p!.Id, sig, PermitFileKind.Signature, a.Id);
        wf.ConfirmExtension(p, a, file.Id);
        return await Done(p, http, svc, wf, db, audit, "extended", new { endTime = p.EndTime.ToString("HH:mm") });
    }

    private static async Task<IResult> Close(Guid id, CloseRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        var a = Actor.From(http.User);
        if (WorkflowService.CanClose(p!, a, out var covers) is { } r) return Denied(r);
        var (sigId, photos, evErr) = await SaveEvidence(p!, a, files, req.Signature, req.Photos, 1);
        if (evErr is not null) return evErr;
        var closed = wf.CloseSign(p!, a, covers, Clean(req.Note), sigId, photos);
        return await Done(p!, http, svc, wf, db, audit, closed ? "closed" : "close_signed");
    }

    private static async Task<IResult> PostCheck(Guid id, PostCheckRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit, FileStore files)
    {
        var (p, error) = await Load(id, req.StateVersion, http, svc, wf, db);
        if (error is not null) return error;
        if (req.Minutes is not (60 or 180)) return Err.Bad("Geçersiz kontrol.");
        var a = Actor.From(http.User);
        if (wf.CanPostCheck(p!, a, req.Minutes) is { } r) return Denied(r);
        var (sig, sigErr) = FileStore.Decode(req.Signature, PermitFileKind.Signature);
        if (sig is null) return Err.Bad(sigErr!, "invalid_signature");
        var file = await files.SaveAsync(p!.Id, sig, PermitFileKind.Signature, a.Id);
        wf.PostCheck(p, a, req.Minutes, file.Id, Clean(req.Note));
        return await Done(p, http, svc, wf, db, audit, "post_check", new { req.Minutes });
    }

    private static async Task<IResult> File(Guid id, Guid fileId, HttpContext http, PermitService svc, IsgDbContext db, FileStore files)
    {
        var p = await db.Permits.Include(x => x.Members).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p is null || !PermitService.CanView(http.User, p)) return Err.NotFound();
        var f = await db.PermitFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId && x.PermitId == id);
        if (f is null || !System.IO.File.Exists(files.PathOf(f))) return Err.NotFound();
        http.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        return Results.File(files.PathOf(f), f.ContentType);
    }

    // ---------------------------------------------------------------- bekleyen işler

    private static readonly PermitStatus[] Live =
    [
        PermitStatus.Submitted, PermitStatus.TeamSigning, PermitStatus.SiteApproval, PermitStatus.Ready,
        PermitStatus.Active, PermitStatus.Stopped, PermitStatus.Expired,
    ];

    /// <summary>Kullanıcının şu an işlem yapması gereken kartlar (onay bekleyenlere hatırlatma).</summary>
    private static async Task<IResult> Inbox(HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db)
    {
        var user = http.User;
        var a = Actor.From(user);
        var since = wf.Now.AddDays(-2);
        var q = db.Permits.AsNoTracking().Where(p => Live.Contains(p.Status) || (p.Status == PermitStatus.Closed && p.ClosedAt > since));
        if (!user.IsFactoryStaff())
            q = user.Has(Role.CompanyRep) && user.CompanyId() is { } cid
                ? db.Permits.AsNoTracking().Where(p => p.CompanyId == cid && (Live.Contains(p.Status) || (p.Status == PermitStatus.Draft && p.ReturnReason != null)))
                : q.Where(p => p.Members.Any(m => m.UserId == a.Id));
        var ids = await q.OrderBy(p => p.WorkDate).ThenBy(p => p.StartTime).Select(p => p.Id).Take(150).ToListAsync();

        var alarm = await wf.ActiveAlarmAsync() is not null;
        var items = new List<InboxItem>();
        foreach (var id in ids)
        {
            var p = await svc.LoadAsync(id);
            if (p is null || !PermitService.CanView(user, p)) continue;
            if (wf.Refresh(p)) await db.SaveChangesAsync();
            var actions = p.Status == PermitStatus.Draft ? ["fix"] : wf.Actions(p, a, alarm);
            // Durdurma her aktif kartta mümkün olduğundan tek başına "bekleyen iş" sayılmaz.
            if (actions.Count == 0 || actions.All(x => x is WorkflowActions.Stop)) continue;
            items.Add(new InboxItem(PermitEndpoints.ToListItem(p), actions, Summary(p, actions)));
        }
        return Results.Ok(items);
    }

    private static string Summary(Permit p, List<string> actions)
    {
        var first = actions.First(x => x != WorkflowActions.Stop);
        return first switch
        {
            "fix" => $"Mühendis iade etti: {p.ReturnReason}",
            WorkflowActions.Review => "Mühendis kontrolü bekliyor",
            WorkflowActions.Revise => "Gerekirse tam onaydan önce iade edilebilir",
            WorkflowActions.Sign => "İzni okuyup imzalamanız bekleniyor",
            WorkflowActions.Restart => p.StoppedByAlarm ? "Alarm sonrası devam kararı bekleniyor" : $"Durduruldu: {p.StopReason}",
            WorkflowActions.ExtendRequest => "Süre bitmek üzere veya doldu; gerekirse uzatma talep edin",
            WorkflowActions.ExtendConfirm => $"Uzatma onayı bekliyor (yeni bitiş {p.PendingExtensionEnd:HH\\:mm})",
            WorkflowActions.Close => p.CloseFirstById is null ? "İş bitince kapanış imzası" : "İkinci kapanış imzası bekleniyor",
            WorkflowActions.PostCheck60 => "Sıcak işlem: 60 dk sonrası yangın kontrolü",
            WorkflowActions.PostCheck180 => "Sıcak işlem: 3 saat sonrası son kontrol",
            _ when first.StartsWith(WorkflowActions.Approve) => $"Onayınız bekleniyor: {WorkflowService.Label(Enum.Parse<ApprovalKind>(first[(WorkflowActions.Approve.Length + 1)..]))}",
            _ => first,
        };
    }

    // ---------------------------------------------------------------- acil durum alarmı

    private static async Task<IResult> GetAlarm(WorkflowService wf, IsgDbContext db)
    {
        var alarm = await wf.ActiveAlarmAsync();
        if (alarm is null) return Results.Ok(new AlarmDto(false, null, null, null, null));
        var name = await db.Users.Where(u => u.Id == alarm.StartedById).Select(u => u.FullName).FirstOrDefaultAsync();
        return Results.Ok(new AlarmDto(true, alarm.Id, alarm.Reason, alarm.StartedAt, name));
    }

    /// <summary>İSG tüm aktif ve başlamayı bekleyen izinleri tek işlemle durdurur.</summary>
    private static async Task<IResult> StartAlarm(AlarmStartRequest req, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db, AuditLog audit)
    {
        var a = Actor.From(http.User);
        if (!a.Has(Role.HseSpecialist)) return Err.Forbidden("Acil durum alarmını İSG uzmanı başlatır.");
        if (await wf.ActiveAlarmAsync() is not null) return Err.Conflict("Zaten açık bir alarm var.", "alarm_active");
        var reason = Clean(req.Reason);
        if (reason is null) return Err.Bad("Alarm nedeni zorunludur.", "reason_required");

        var alarm = new EmergencyAlarm { Reason = reason, StartedAt = wf.Now, StartedById = a.Id };
        db.Alarms.Add(alarm);

        var ids = await db.Permits.Where(p => p.Status == PermitStatus.Active || p.Status == PermitStatus.Ready).Select(p => p.Id).ToListAsync();
        var stopped = 0;
        foreach (var id in ids)
        {
            var p = (await svc.LoadAsync(id))!;
            wf.Refresh(p);
            if (p.Status is not (PermitStatus.Active or PermitStatus.Ready)) continue;
            wf.StopPermit(p, a, $"Acil durum alarmı: {reason}", byAlarm: true);
            stopped++;
        }
        audit.Add(a.Id, "alarm.started", "alarm", alarm.Id, new { reason, stopped });
        await db.SaveChangesAsync();
        return Results.Ok(new { alarm.Id, stopped });
    }

    /// <summary>Alarm biter; hiçbir kart kendiliğinden başlamaz, her biri için alan sorumlusu ve İSG ayrı ayrı karar verir.</summary>
    private static async Task<IResult> EndAlarm(AlarmEndRequest req, HttpContext http, WorkflowService wf, IsgDbContext db, AuditLog audit)
    {
        var a = Actor.From(http.User);
        if (!a.Has(Role.HseSpecialist)) return Err.Forbidden("Acil durum alarmını İSG uzmanı sonlandırır.");
        var alarm = await wf.ActiveAlarmAsync();
        if (alarm is null) return Err.Conflict("Açık alarm yok.", "no_alarm");
        alarm.EndedAt = wf.Now;
        alarm.EndedById = a.Id;
        alarm.EndNote = Clean(req.Note);
        audit.Add(a.Id, "alarm.ended", "alarm", alarm.Id, new { note = alarm.EndNote });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }
}
