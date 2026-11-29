using System.Text.Json;
using Isg.Api.Auth;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Forms;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Features;

public record TemplateVersionRef(Guid Id, int Version, TemplateVersionStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt, string? ChangeNote);

public record TemplateSummaryDto(
    Guid Id, string Code, string Name, string ShortCode, TemplateKind Kind, string? SourceNote,
    TemplateVersionRef? Published, TemplateVersionRef? Draft, int VersionCount,
    IReadOnlyList<string> AttachedBy, IReadOnlyList<TemplateOutline> Outline);

/// <summary>Kart ağacı için bölüm başlıkları ve alan sayıları.</summary>
public record TemplateOutline(string SectionId, string Title, int FieldCount);

public record TemplateVersionDto(
    Guid Id, Guid TemplateId, string Code, string Name, string ShortCode, TemplateKind Kind,
    int Version, TemplateVersionStatus Status, JsonElement Schema, string? ChangeNote,
    DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt);

public record SaveTemplateVersionRequest(JsonElement Schema, string? ChangeNote);

public static class TemplateEndpoints
{
    public static void MapTemplateEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/templates").RequireAuthorization(Policies.FactoryStaff);
        g.MapGet("/", Catalog);
        g.MapGet("/{id:guid}/versions", Versions);
        g.MapPost("/{id:guid}/draft", CreateDraft).RequireAuthorization(Policies.Admin);

        var v = app.MapGroup("/api/template-versions").RequireAuthorization();
        v.MapGet("/{id:guid}", GetVersion);
        v.MapPut("/{id:guid}", SaveDraft).RequireAuthorization(Policies.Admin);
        v.MapPost("/{id:guid}/publish", Publish).RequireAuthorization(Policies.Admin);
        v.MapDelete("/{id:guid}", DiscardDraft).RequireAuthorization(Policies.Admin);
    }

    private static TemplateVersionRef Ref(FormTemplateVersion v) => new(v.Id, v.Version, v.Status, v.CreatedAt, v.PublishedAt, v.ChangeNote);

    /// <summary>Ana ve ek formlar aynı listede; ana formdaki hangi seçimin hangi eki bağladığı da gösterilir.</summary>
    private static async Task<IResult> Catalog(IsgDbContext db)
    {
        var templates = await db.FormTemplates.AsNoTracking().Include(t => t.Versions).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync();

        var attachedBy = new Dictionary<string, List<string>>();
        foreach (var main in templates.Where(t => t.Kind == TemplateKind.Main))
        {
            var pub = main.Versions.FirstOrDefault(v => v.Status == TemplateVersionStatus.Published);
            if (pub is null) continue;
            foreach (var f in FormSchema.Parse(pub.Schema).AllFields.Where(f => f.Type == FieldTypes.Choice))
            foreach (var o in f.Options ?? [])
            foreach (var code in o.Attach ?? [])
                (attachedBy.TryGetValue(code, out var list) ? list : attachedBy[code] = []).Add(o.Label);
        }

        return Results.Ok(templates.Select(t =>
        {
            var pub = t.Versions.FirstOrDefault(v => v.Status == TemplateVersionStatus.Published);
            var draft = t.Versions.FirstOrDefault(v => v.Status == TemplateVersionStatus.Draft);
            var outlineSource = pub ?? draft;
            var outline = outlineSource is null
                ? []
                : FormSchema.Parse(outlineSource.Schema).Sections.Select(s => new TemplateOutline(s.Id, s.Title, s.Fields.Count)).ToList();
            return new TemplateSummaryDto(t.Id, t.Code, t.Name, t.ShortCode, t.Kind, t.SourceNote,
                pub is null ? null : Ref(pub), draft is null ? null : Ref(draft), t.Versions.Count,
                attachedBy.GetValueOrDefault(t.Code) ?? [], outline);
        }));
    }

    private static async Task<IResult> Versions(Guid id, IsgDbContext db)
    {
        if (!await db.FormTemplates.AnyAsync(t => t.Id == id)) return Err.NotFound();
        var versions = await db.FormTemplateVersions.AsNoTracking().Where(v => v.TemplateId == id)
            .OrderByDescending(v => v.Version).ToListAsync();
        return Results.Ok(versions.Select(Ref));
    }

    private static async Task<IResult> GetVersion(Guid id, IsgDbContext db, HttpContext http)
    {
        var v = await db.FormTemplateVersions.AsNoTracking().Include(x => x.Template).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return Err.NotFound();
        // Taslak sürümler yalnızca fabrika personeline görünür; yayınlanmış/emekli sürümler kart görüntüleyen herkese.
        if (v.Status == TemplateVersionStatus.Draft && !http.User.IsFactoryStaff()) return Err.Forbidden();
        return Results.Ok(ToDto(v));
    }

    public static TemplateVersionDto ToDto(FormTemplateVersion v) => new(
        v.Id, v.TemplateId, v.Template.Code, v.Template.Name, v.Template.ShortCode, v.Template.Kind,
        v.Version, v.Status, JsonDocument.Parse(v.Schema).RootElement.Clone(), v.ChangeNote, v.CreatedAt, v.PublishedAt);

    private static async Task<IResult> CreateDraft(Guid id, HttpContext http, IsgDbContext db, AuditLog audit, TimeProvider clock)
    {
        var template = await db.FormTemplates.Include(t => t.Versions).FirstOrDefaultAsync(t => t.Id == id);
        if (template is null) return Err.NotFound();
        if (template.Versions.Any(v => v.Status == TemplateVersionStatus.Draft))
            return Err.Conflict("Bu şablonun zaten bir taslak sürümü var.", "draft_exists");

        var basis = template.Versions.Where(v => v.Status == TemplateVersionStatus.Published).MaxBy(v => v.Version)
                    ?? template.Versions.MaxBy(v => v.Version);
        if (basis is null) return Err.Conflict("Kopyalanacak sürüm yok.", "no_version");

        var actor = http.User.UserId();
        var draft = new FormTemplateVersion
        {
            TemplateId = template.Id,
            Version = template.Versions.Max(v => v.Version) + 1,
            Status = TemplateVersionStatus.Draft,
            Schema = basis.Schema,
            CreatedAt = clock.GetUtcNow(),
            CreatedById = actor,
        };
        db.FormTemplateVersions.Add(draft);
        audit.Add(actor, "template.draft_created", "template", template.Id, new { template.Code, draft.Version, basedOn = basis.Version });
        await db.SaveChangesAsync();

        draft.Template = template;
        return Results.Ok(ToDto(draft));
    }

    private static async Task<IResult> SaveDraft(Guid id, SaveTemplateVersionRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var v = await db.FormTemplateVersions.Include(x => x.Template).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return Err.NotFound();
        if (v.Status != TemplateVersionStatus.Draft)
            return Err.Conflict("Yayınlanmış sürüm değiştirilemez. Yeni bir taslak sürüm oluşturun.", "not_draft");

        var (schema, errors) = await ParseAndValidate(db, req.Schema);
        if (schema is null) return Err.WithDetails(400, "Şema geçersiz.", "invalid_schema", errors);

        v.Schema = schema.ToJson();
        v.ChangeNote = Text.Clean(req.ChangeNote);
        audit.Add(http.User.UserId(), "template.draft_saved", "template", v.TemplateId, new { v.Template.Code, v.Version });
        await db.SaveChangesAsync();
        return Results.Ok(ToDto(v));
    }

    private static async Task<IResult> Publish(Guid id, HttpContext http, IsgDbContext db, AuditLog audit, TimeProvider clock)
    {
        var v = await db.FormTemplateVersions.Include(x => x.Template).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return Err.NotFound();
        if (v.Status != TemplateVersionStatus.Draft) return Err.Conflict("Yalnızca taslak sürüm yayınlanabilir.", "not_draft");

        var (schema, errors) = await ParseAndValidate(db, JsonDocument.Parse(v.Schema).RootElement);
        if (schema is null) return Err.WithDetails(400, "Şema geçersiz; yayınlanamaz.", "invalid_schema", errors);

        var actor = http.User.UserId();
        var now = clock.GetUtcNow();
        var previous = await db.FormTemplateVersions
            .Where(x => x.TemplateId == v.TemplateId && x.Status == TemplateVersionStatus.Published).ToListAsync();
        foreach (var p in previous) p.Status = TemplateVersionStatus.Retired;
        // Önce eski sürümü emekliye ayır (tek yayında sürüm indeksi), sonra yenisini yayınla.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SaveChangesAsync();
        v.Status = TemplateVersionStatus.Published;
        v.PublishedAt = now;
        v.PublishedById = actor;
        audit.Add(actor, "template.published", "template", v.TemplateId,
            new { v.Template.Code, v.Version, retired = previous.Select(p => p.Version) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Ok(ToDto(v));
    }

    private static async Task<IResult> DiscardDraft(Guid id, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var v = await db.FormTemplateVersions.Include(x => x.Template).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return Err.NotFound();
        if (v.Status != TemplateVersionStatus.Draft) return Err.Conflict("Yalnızca taslak sürüm silinebilir.", "not_draft");
        db.FormTemplateVersions.Remove(v);
        audit.Add(http.User.UserId(), "template.draft_discarded", "template", v.TemplateId, new { v.Template.Code, v.Version });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<(FormSchema? Schema, List<string> Errors)> ParseAndValidate(IsgDbContext db, JsonElement json)
    {
        FormSchema schema;
        try
        {
            schema = json.Deserialize<FormSchema>(FormSchema.Json) ?? throw new JsonException("Şema boş.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
        {
            return (null, [$"Şema okunamadı: {e.Message}"]);
        }
        var codes = (await db.FormTemplates.Select(t => t.Code).ToListAsync()).ToHashSet();
        var errors = FormEngine.ValidateSchema(schema, codes);
        return errors.Count > 0 ? (null, errors) : (schema, errors);
    }
}
