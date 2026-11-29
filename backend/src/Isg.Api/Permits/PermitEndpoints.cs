using System.Globalization;
using System.Text.Json;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Features;
using Isg.Api.Forms;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

public record PermitMemberDto(Guid UserId, string FullName, string Email, bool IsLeader, bool Eligible);

public record PermitFormDto(
    Guid Id, TemplateKind Kind, string? Source, Guid TemplateId, string TemplateCode, string TemplateName, string ShortCode,
    Guid VersionId, int Version, TemplateVersionStatus VersionStatus, JsonElement Schema, JsonElement Data);

public record PermitDetailDto(
    Guid Id, string SerialNo, string Title, PermitStatus Status, CompanyRef Company,
    string WorkDate, string StartTime, string EndTime, int Revision,
    DateTimeOffset CreatedAt, string? CreatedByName, DateTimeOffset UpdatedAt,
    DateTimeOffset? SubmittedAt, string? SubmittedByName, int? SubmittedRevision,
    bool CanEdit, IReadOnlyList<PermitMemberDto> Members, IReadOnlyList<PermitFormDto> Forms,
    IReadOnlyList<PermitIssue> Issues, IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, string> TemplateNames,
    WorkflowDto Workflow);

public record PermitListItem(
    Guid Id, string SerialNo, string Title, PermitStatus Status, CompanyRef Company,
    string WorkDate, string StartTime, string EndTime, IReadOnlyList<string> Forms, int MemberCount,
    DateTimeOffset UpdatedAt);

public record CreatePermitRequest(Guid? CompanyId, string? Title, string? WorkDate, string? StartTime, string? EndTime);
public record UpdatePermitRequest(int Revision, string? Title, string? WorkDate, string? StartTime, string? EndTime, List<Guid>? MemberIds, Guid? LeaderId);
public record SaveFormRequest(int Revision, JsonElement Data);
public record RevisionRequest(int Revision);
public record CandidateDto(Guid Id, string FullName, string Email);

public static class PermitEndpoints
{
    public static void MapPermitEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/permits").RequireAuthorization();
        g.MapGet("/", List);
        g.MapPost("/", Create);
        g.MapGet("/{id:guid}", Get);
        g.MapPut("/{id:guid}", Update);
        g.MapPut("/{id:guid}/forms/{formId:guid}", SaveForm);
        g.MapGet("/{id:guid}/candidates", Candidates);
        g.MapPost("/{id:guid}/submit", Submit);
        g.MapPost("/{id:guid}/cancel", Cancel);
    }

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string T(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static bool TryDate(string? s, out DateOnly d) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
    private static bool TryTime(string? s, out TimeOnly t) => TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    private static Task<PermitDetailDto> ToDetail(Permit p, HttpContext http, PermitService svc, IsgDbContext db) =>
        ToDetail(p, http, svc, http.RequestServices.GetRequiredService<WorkflowService>(), db);

    public static PermitListItem ToListItem(Permit p) => new(
        p.Id, p.SerialNo, p.Title, p.Status, new CompanyRef(p.Company.Id, p.Company.Name), D(p.WorkDate), T(p.StartTime), T(p.EndTime),
        p.Forms.OrderBy(f => f.SortOrder).Select(f => f.TemplateVersion.Template.ShortCode).ToList(), p.Members.Count, p.UpdatedAt);

    public static async Task<PermitDetailDto> ToDetail(Permit p, HttpContext http, PermitService svc, WorkflowService wf, IsgDbContext db)
    {
        var userIds = new[] { p.CreatedById, p.SubmittedById ?? Guid.Empty };
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        // Ana formdaki seçeneklerin hangi ek formu bağlayacağını göstermek için (kod -> ad).
        var templateNames = await db.FormTemplates.AsNoTracking().ToDictionaryAsync(t => t.Code, t => t.Name);

        return new PermitDetailDto(
            p.Id, p.SerialNo, p.Title, p.Status, new CompanyRef(p.Company.Id, p.Company.Name),
            D(p.WorkDate), T(p.StartTime), T(p.EndTime), p.Revision,
            p.CreatedAt, names.GetValueOrDefault(p.CreatedById), p.UpdatedAt,
            p.SubmittedAt, p.SubmittedById is { } s ? names.GetValueOrDefault(s) : null, p.SubmittedRevision,
            PermitService.CanEdit(http.User, p),
            p.Members.OrderByDescending(m => m.IsLeader).ThenBy(m => m.User.FullName)
                .Select(m => new PermitMemberDto(m.UserId, m.User.FullName, m.User.Email, m.IsLeader, PermitService.IsEligibleWorker(m.User, p.CompanyId)))
                .ToList(),
            p.Forms.OrderBy(f => f.SortOrder).Select(f => new PermitFormDto(
                f.Id, f.Kind, f.Source, f.TemplateVersion.TemplateId, f.TemplateVersion.Template.Code, f.TemplateVersion.Template.Name,
                f.TemplateVersion.Template.ShortCode, f.TemplateVersionId, f.TemplateVersion.Version, f.TemplateVersion.Status,
                JsonDocument.Parse(f.TemplateVersion.Schema).RootElement.Clone(), PermitService.DataOf(f))).ToList(),
            p.Status == PermitStatus.Draft ? svc.Validate(p) : [],
            PermitService.Warnings(p),
            templateNames,
            await WorkflowEndpoints.BuildAsync(p, Actor.From(http.User), wf, db));
    }

    private static async Task<IResult> List(HttpContext http, IsgDbContext db, PermitStatus? status, string? q)
    {
        var user = http.User;
        var query = db.Permits.AsNoTracking().AsQueryable();
        if (!user.IsFactoryStaff())
        {
            var uid = user.UserId();
            var cid = user.CompanyId();
            query = user.Has(Role.CompanyRep) && cid is not null
                ? query.Where(p => p.CompanyId == cid)
                : query.Where(p => p.Members.Any(m => m.UserId == uid));
        }
        else
        {
            // Fabrika personeli başkasının taslağını görmez; taslak firmaya aittir. Admin hepsini görür.
            if (!user.Has(Role.Admin)) query = query.Where(p => p.Status != PermitStatus.Draft);
        }
        if (status is { } st) query = query.Where(p => p.Status == st);
        if (Text.Clean(q) is { } term)
        {
            var like = $"%{term}%";
            query = query.Where(p => EF.Functions.ILike(p.Title, like) || EF.Functions.ILike(p.SerialNo, like) || EF.Functions.ILike(p.Company.Name, like));
        }

        var rows = await query
            .OrderByDescending(p => p.UpdatedAt)
            .Take(300)
            .Select(p => new
            {
                p.Id, p.SerialNo, p.Title, p.Status, p.CompanyId, CompanyName = p.Company.Name, p.WorkDate, p.StartTime, p.EndTime, p.UpdatedAt,
                Forms = p.Forms.OrderBy(f => f.SortOrder).Select(f => f.TemplateVersion.Template.ShortCode).ToList(),
                MemberCount = p.Members.Count,
            })
            .ToListAsync();

        return Results.Ok(rows.Select(r => new PermitListItem(r.Id, r.SerialNo, r.Title, r.Status, new CompanyRef(r.CompanyId, r.CompanyName),
            D(r.WorkDate), T(r.StartTime), T(r.EndTime), r.Forms, r.MemberCount, r.UpdatedAt)));
    }

    private static async Task<IResult> Create(CreatePermitRequest req, HttpContext http, IsgDbContext db, PermitService svc, AuditLog audit, TimeProvider clock)
    {
        var user = http.User;
        var companyId = user.Has(Role.Admin) ? req.CompanyId : user.CompanyId();
        if (companyId is not { } cid) return Err.Bad("Firma seçilmelidir.");
        if (!PermitService.CanCreateFor(user, cid)) return Err.Forbidden("Bu firma adına iş kartı açamazsınız.");
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == cid && c.IsActive);
        if (company is null) return Err.Bad("Firma bulunamadı veya pasif.");

        var title = Text.Clean(req.Title);
        if (title is null || title.Length < 3) return Err.Bad("Kart için kısa bir başlık girin.");
        if (!TryDate(req.WorkDate, out var date)) return Err.Bad("Çalışma tarihini girin.");
        if (!TryTime(req.StartTime, out var start) || !TryTime(req.EndTime, out var end)) return Err.Bad("Başlangıç ve bitiş saatini girin.");
        if (end <= start) return Err.Bad("Bitiş saati başlangıç saatinden sonra olmalı.");
        if (date < svc.Today) return Err.Bad("Geçmiş bir tarih için iş kartı açılamaz.");
        if (date > svc.Today.AddDays(PermitService.MaxDaysAhead)) return Err.Bad($"İş kartı en fazla {PermitService.MaxDaysAhead} gün sonrası için açılabilir.");

        var mainVersion = await svc.LatestPublishedAsync(PermitService.MainTemplateCode);
        if (mainVersion is null) return Err.Conflict("Yayında bir ana iş izni şablonu yok.", "no_main_template");

        var now = clock.GetUtcNow();
        var actor = user.UserId();
        var permit = new Permit
        {
            SerialNo = await svc.NextSerialAsync(),
            CompanyId = cid, Company = company,
            Title = title, WorkDate = date, StartTime = start, EndTime = end,
            CreatedAt = now, CreatedById = actor, UpdatedAt = now, UpdatedById = actor,
        };
        permit.Forms.Add(new PermitForm
        {
            PermitId = permit.Id, TemplateVersionId = mainVersion.Id, TemplateVersion = mainVersion, Kind = TemplateKind.Main,
            Data = FormEngine.Sanitize(FormSchema.Parse(mainVersion.Schema), JsonDocument.Parse("{}").RootElement).ToJsonString(),
        });
        db.Permits.Add(permit);
        await svc.SyncSupplementsAsync(permit); // kilitli seçeneklerin bağladığı ekler
        audit.Add(actor, "permit.created", "permit", permit.Id,
            new { permit.SerialNo, companyId = cid, onBehalf = user.Has(Role.Admin) && user.CompanyId() != cid });
        await db.SaveChangesAsync();

        return Results.Created($"/api/permits/{permit.Id}", await ToDetail(permit, http, svc, db));
    }

    private static async Task<IResult> Get(Guid id, HttpContext http, IsgDbContext db, PermitService svc)
    {
        var p = await svc.LoadAsync(id);
        if (p is null || !PermitService.CanView(http.User, p)) return Err.NotFound();
        if (p.Status == PermitStatus.Draft && http.User.IsFactoryStaff() && !http.User.Has(Role.Admin)
            && !(http.User.Has(Role.CompanyRep) && http.User.CompanyId() == p.CompanyId))
            return Err.NotFound();
        // Saatle gelen geçişler (aktifleşme, süre dolması) okuma anında da uygulanır.
        var wf = http.RequestServices.GetRequiredService<WorkflowService>();
        if (wf.Refresh(p)) await db.SaveChangesAsync();
        return Results.Ok(await ToDetail(p, http, svc, wf, db));
    }

    /// <summary>Ortak ön kontroller: kart var mı, düzenlenebilir mi, istemcinin gördüğü sürüm güncel mi.</summary>
    private static async Task<(Permit? Permit, IResult? Error)> LoadForEdit(Guid id, int revision, HttpContext http, PermitService svc)
    {
        var p = await svc.LoadAsync(id);
        if (p is null || !PermitService.CanView(http.User, p)) return (null, Err.NotFound());
        if (!PermitService.CanEdit(http.User, p))
            return (null, p.Status == PermitStatus.Draft
                ? Err.Forbidden("Bu kartı düzenleme yetkiniz yok.")
                : Err.Conflict("Gönderilmiş kart değiştirilemez.", "not_draft"));
        if (p.Revision != revision)
            return (null, Err.Conflict("Kart siz düzenlerken değişti. Son hâli yüklendi; değişikliklerinizi kontrol edip tekrar kaydedin.", "stale_revision"));
        return (p, null);
    }

    private static void Touch(Permit p, Guid actor, TimeProvider clock)
    {
        p.Revision++;
        p.UpdatedAt = clock.GetUtcNow();
        p.UpdatedById = actor;
    }

    private static async Task<IResult> SaveChangesOrConflict(IsgDbContext db, Func<Task<IResult>> onSuccess)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Err.Conflict("Kart aynı anda başka biri tarafından değiştirildi. Sayfayı yenileyin.", "stale_revision");
        }
        return await onSuccess();
    }

    private static async Task<IResult> Update(Guid id, UpdatePermitRequest req, HttpContext http, IsgDbContext db, PermitService svc, AuditLog audit, TimeProvider clock)
    {
        var (p, error) = await LoadForEdit(id, req.Revision, http, svc);
        if (error is not null) return error;

        var title = Text.Clean(req.Title);
        if (title is null || title.Length < 3) return Err.Bad("Kart için kısa bir başlık girin.");
        if (!TryDate(req.WorkDate, out var date)) return Err.Bad("Çalışma tarihini girin.");
        if (!TryTime(req.StartTime, out var start) || !TryTime(req.EndTime, out var end)) return Err.Bad("Başlangıç ve bitiş saatini girin.");
        if (date > svc.Today.AddDays(PermitService.MaxDaysAhead)) return Err.Bad($"İş kartı en fazla {PermitService.MaxDaysAhead} gün sonrası için açılabilir.");

        var memberIds = (req.MemberIds ?? []).Distinct().ToList();
        if (memberIds.Count > 50) return Err.Bad("Bir kartta en fazla 50 çalışan olabilir.");
        if (req.LeaderId is { } leader && !memberIds.Contains(leader)) return Err.Bad("Ekip lideri ekipten seçilmelidir.");

        var users = await db.Users.Include(u => u.Roles).Where(u => memberIds.Contains(u.Id)).ToListAsync();
        var newIds = memberIds.Except(p!.Members.Select(m => m.UserId)).ToHashSet();
        // Yeni eklenen her kişi bu firmanın aktif çalışanı olmalı; zaten ekipte olup sonradan pasifleşenler doğrulamada uyarılır.
        if (users.Count != memberIds.Count || users.Where(u => newIds.Contains(u.Id)).Any(u => !PermitService.IsEligibleWorker(u, p.CompanyId)))
            return Err.Bad("Ekibe yalnızca bu firmanın aktif çalışanları eklenebilir.", "invalid_member");

        p.Title = title;
        p.WorkDate = date;
        p.StartTime = start;
        p.EndTime = end;

        foreach (var m in p.Members.Where(m => !memberIds.Contains(m.UserId)).ToList()) p.Members.Remove(m);
        foreach (var u in users.Where(u => newIds.Contains(u.Id)))
            p.Members.Add(new PermitMember { PermitId = p.Id, UserId = u.Id, User = u });
        foreach (var m in p.Members) m.IsLeader = m.UserId == req.LeaderId;

        var actor = http.User.UserId();
        Touch(p, actor, clock);
        audit.Add(actor, "permit.updated", "permit", p.Id, new { p.Revision, members = memberIds.Count });
        return await SaveChangesOrConflict(db, async () => Results.Ok(await ToDetail(p, http, svc, db)));
    }

    private static async Task<IResult> SaveForm(Guid id, Guid formId, SaveFormRequest req, HttpContext http, IsgDbContext db, PermitService svc, AuditLog audit, TimeProvider clock)
    {
        var (p, error) = await LoadForEdit(id, req.Revision, http, svc);
        if (error is not null) return error;

        var form = p!.Forms.FirstOrDefault(f => f.Id == formId);
        if (form is null) return Err.NotFound("Form bu kartta yok.");
        if (req.Data.ValueKind != JsonValueKind.Object) return Err.Bad("Form verisi geçersiz.");
        if (req.Data.GetRawText().Length > 200_000) return Err.Bad("Form verisi çok büyük.");

        form.Data = FormEngine.Sanitize(PermitService.SchemaOf(form), req.Data).ToJsonString();
        var missing = form.Kind == TemplateKind.Main ? await svc.SyncSupplementsAsync(p) : [];

        var actor = http.User.UserId();
        Touch(p, actor, clock);
        audit.Add(actor, "permit.form_saved", "permit", p.Id,
            new { p.Revision, form = form.TemplateVersion.Template.Code, supplements = p.Forms.Where(f => f.Kind == TemplateKind.Supplement).Select(f => f.TemplateVersion.Template.Code), missing });
        return await SaveChangesOrConflict(db, async () => Results.Ok(await ToDetail(p, http, svc, db)));
    }

    private static async Task<IResult> Candidates(Guid id, HttpContext http, IsgDbContext db, PermitService svc)
    {
        var p = await svc.LoadAsync(id);
        if (p is null || !PermitService.CanView(http.User, p)) return Err.NotFound();
        if (!PermitService.CanEdit(http.User, p)) return Err.Forbidden();

        var workers = await db.Users.AsNoTracking()
            .Where(u => u.CompanyId == p.CompanyId && u.Status == UserStatus.Active && u.Roles.Any(r => r.Role == Role.Worker))
            .OrderBy(u => u.FullName)
            .Select(u => new CandidateDto(u.Id, u.FullName, u.Email))
            .ToListAsync();
        return Results.Ok(workers);
    }

    /// <summary>
    /// Tam önizlemeden sonra gönderim. İstemci önizlediği sürümü yollar; o sürümden sonra bir değişiklik olduysa
    /// gönderim reddedilir. Doğrulama sunucuda yeniden yapılır.
    /// </summary>
    private static async Task<IResult> Submit(Guid id, RevisionRequest req, HttpContext http, IsgDbContext db, PermitService svc, AuditLog audit, TimeProvider clock)
    {
        var (p, error) = await LoadForEdit(id, req.Revision, http, svc);
        if (error is not null) return error;

        // Şablon bağlantıları gönderim anında tekrar hesaplanır; eksik ek form varsa kart gönderilmez.
        var missing = await svc.SyncSupplementsAsync(p!);
        if (missing.Count > 0)
            return Err.WithDetails(409, "Seçilen ek izinlerden bazılarının yayında şablonu yok.", "missing_template", missing);
        if (db.ChangeTracker.HasChanges())
            return Err.Conflict("Kartın ek formları değişti. Önizlemeyi yenileyip tekrar kontrol edin.", "stale_revision");

        var issues = svc.Validate(p!);
        if (issues.Count > 0)
            return Err.WithDetails(422, $"Kartta giderilmesi gereken {issues.Count} eksik var.", "incomplete", issues);

        var actor = http.User.UserId();
        var now = clock.GetUtcNow();
        p!.Status = PermitStatus.Submitted;
        p.SubmittedAt = now;
        p.SubmittedById = actor;
        p.SubmittedRevision = p.Revision;
        p.UpdatedAt = now;
        p.UpdatedById = actor;
        p.ReturnReason = null;
        p.OriginalEndTime = null;
        p.StateVersion++;
        http.RequestServices.GetRequiredService<WorkflowService>().AddEvent(p, PermitEventType.Submitted, now, actor, null,
            p.Cycle > 1 ? $"Düzeltilip yeniden gönderildi (tur {p.Cycle})." : "Tam önizleme onaylanıp mühendis kontrolüne gönderildi.",
            data: new { p.Revision });
        audit.Add(actor, "permit.submitted", "permit", p.Id,
            new { p.SerialNo, p.Revision, forms = p.Forms.Select(f => new { f.TemplateVersion.Template.Code, f.TemplateVersion.Version }) });
        return await SaveChangesOrConflict(db, async () => Results.Ok(await ToDetail(p, http, svc, db)));
    }

    private static async Task<IResult> Cancel(Guid id, RevisionRequest req, HttpContext http, IsgDbContext db, PermitService svc, AuditLog audit, TimeProvider clock)
    {
        var (p, error) = await LoadForEdit(id, req.Revision, http, svc);
        if (error is not null) return error;

        var actor = http.User.UserId();
        p!.Status = PermitStatus.Cancelled;
        Touch(p, actor, clock);
        audit.Add(actor, "permit.cancelled", "permit", p.Id, new { p.SerialNo });
        return await SaveChangesOrConflict(db, async () => Results.Ok(await ToDetail(p, http, svc, db)));
    }
}
