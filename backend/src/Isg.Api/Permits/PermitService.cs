using System.Security.Claims;
using System.Text.Json;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Forms;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

public record PermitIssue(Guid? FormId, string? SectionId, string? FieldId, string? ItemId, string Message);

/// <summary>Kartın sunucu tarafındaki kuralları: yetki, ek formların bağlanması ve gönderim öncesi doğrulama.</summary>
public class PermitService(IsgDbContext db, TimeProvider clock, IConfiguration config)
{
    public const int MaxDaysAhead = 90;
    public const string MainTemplateCode = "ana-is-izni";

    public TimeZoneInfo FactoryZone { get; } = ResolveZone(config["Factory:TimeZone"] ?? "Europe/Istanbul");

    private static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Türkiye kalıcı olarak UTC+3; saat dilimi verisi olmayan konteynerlerde güvenli varsayılan.
            return TimeZoneInfo.CreateCustomTimeZone("TR", TimeSpan.FromHours(3), "Türkiye", "Türkiye");
        }
    }

    /// <summary>Fabrikanın yerel tarihine göre bugün.</summary>
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), FactoryZone).DateTime);

    public Task<Permit?> LoadAsync(Guid id) =>
        db.Permits
            .Include(p => p.Company)
            .Include(p => p.Members).ThenInclude(m => m.User).ThenInclude(u => u.Roles)
            .Include(p => p.Forms).ThenInclude(f => f.TemplateVersion).ThenInclude(v => v.Template)
            .Include(p => p.Approvals).ThenInclude(a => a.User)
            .Include(p => p.Events)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id);

    // ------------------------------------------------------------------ yetki

    public static bool CanView(ClaimsPrincipal user, Permit p) =>
        user.IsFactoryStaff()
        || (user.Has(Role.CompanyRep) && user.CompanyId() == p.CompanyId)
        || (user.Has(Role.Worker) && p.Members.Any(m => m.UserId == user.UserId()));

    /// <summary>Taslağı firma yetkilisi (kendi firması) veya firma adına admin düzenler.</summary>
    public static bool CanEdit(ClaimsPrincipal user, Permit p) =>
        p.Status == PermitStatus.Draft
        && (user.Has(Role.Admin) || (user.Has(Role.CompanyRep) && user.CompanyId() == p.CompanyId));

    public static bool CanCreateFor(ClaimsPrincipal user, Guid companyId) =>
        user.Has(Role.Admin) || (user.Has(Role.CompanyRep) && user.CompanyId() == companyId);

    // ------------------------------------------------------------------ şablonlar

    public Task<FormTemplateVersion?> LatestPublishedAsync(string code) =>
        db.FormTemplateVersions.Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Template.Code == code && v.Status == TemplateVersionStatus.Published);

    public static FormSchema SchemaOf(PermitForm f) => FormSchema.Parse(f.TemplateVersion.Schema);

    public static JsonElement DataOf(PermitForm f) => JsonDocument.Parse(f.Data).RootElement.Clone();

    public static PermitForm MainForm(Permit p) => p.Forms.Single(f => f.Kind == TemplateKind.Main);

    /// <summary>
    /// Ana formdaki seçimlere göre ek formları ekler veya kaldırır. Var olan ek formlar mevcut
    /// sürümleri ve verileriyle korunur; yeni eklenenler şablonun yayındaki sürümünü alır.
    /// Dönen liste, seçili olduğu halde yayında şablonu bulunamayan kodlardır.
    /// </summary>
    public async Task<List<string>> SyncSupplementsAsync(Permit p)
    {
        var main = MainForm(p);
        var required = FormEngine.RequiredAttachments(SchemaOf(main), DataOf(main));
        var missing = new List<string>();

        var order = 10;
        var keep = new HashSet<Guid>();
        foreach (var (code, source) in required)
        {
            var existing = p.Forms.FirstOrDefault(f => f.Kind == TemplateKind.Supplement && f.TemplateVersion.Template.Code == code);
            if (existing is null)
            {
                var version = await LatestPublishedAsync(code);
                if (version is null) { missing.Add(code); continue; }
                existing = new PermitForm
                {
                    PermitId = p.Id, TemplateVersionId = version.Id, TemplateVersion = version,
                    Kind = TemplateKind.Supplement, Data = "{}",
                };
                p.Forms.Add(existing);
                db.PermitForms.Add(existing);
            }
            existing.Source = source;
            existing.SortOrder = order;
            order += 10;
            keep.Add(existing.Id);
        }

        foreach (var f in p.Forms.Where(f => f.Kind == TemplateKind.Supplement && !keep.Contains(f.Id)).ToList())
        {
            p.Forms.Remove(f);
            db.PermitForms.Remove(f);
        }
        return missing;
    }

    // ------------------------------------------------------------------ doğrulama

    /// <summary>Kartın gönderilebilmesi için giderilmesi gereken hatalar (başlık, ekip ve tüm formlar).</summary>
    public List<PermitIssue> Validate(Permit p)
    {
        var issues = new List<PermitIssue>();
        void Header(string message, string field) => issues.Add(new PermitIssue(null, "kart", field, null, message));

        if (string.IsNullOrWhiteSpace(p.Title)) Header("Kart başlığı girilmeli.", "title");
        if (p.WorkDate < Today) Header("Çalışma tarihi geçmişte kalmış. Tarihi güncelleyin.", "workDate");
        if (p.WorkDate > Today.AddDays(MaxDaysAhead)) Header($"Çalışma tarihi en fazla {MaxDaysAhead} gün sonrası olabilir.", "workDate");
        if (p.EndTime <= p.StartTime) Header("Bitiş saati başlangıç saatinden sonra olmalı.", "endTime");

        if (p.Members.Count == 0) Header("İşi yapacak en az bir çalışan seçilmeli.", "members");
        else if (p.Members.Count(m => m.IsLeader) != 1) Header("Ekipten bir kişi ekip lideri olarak seçilmeli.", "members");
        foreach (var m in p.Members.Where(m => !IsEligibleWorker(m.User, p.CompanyId)))
            Header($"{m.User.FullName} artık bu firmada aktif çalışan değil; ekipten çıkarın.", "members");

        foreach (var f in p.Forms.OrderBy(f => f.SortOrder))
            issues.AddRange(FormEngine.Validate(SchemaOf(f), DataOf(f))
                .Select(i => new PermitIssue(f.Id, i.SectionId, i.FieldId, i.ItemId, i.Message)));
        return issues;
    }

    /// <summary>Gönderimi engellemeyen ama kullanıcının bilmesi gereken durumlar.</summary>
    public static List<string> Warnings(Permit p)
    {
        var warnings = new List<string>();
        var main = MainForm(p);
        var schema = SchemaOf(main);
        var data = DataOf(main);

        foreach (var label in FormEngine.SelectedWithoutForm(schema, data, "ekIzinler"))
            warnings.Add($"{label}: bu izin türünün dijital formu henüz tanımlı değil; kâğıt formla yürütülmelidir.");

        var riskField = schema.AllFields.FirstOrDefault(f => f.Type == FieldTypes.RiskScore);
        if (riskField is not null && FormEngine.RiskScore(schema, data, riskField.Id) is >= 9 and var score)
            warnings.Add($"Risk skoru {score}: iş tehlike analizinde müdür onayı (RDS 9–10) gerekecek.");

        var rescue = p.Forms.FirstOrDefault(f => f.TemplateVersion.Template.Code == "kurtarma-plani");
        if (rescue is not null && DataOf(rescue).TryGetProperty("kurtarmaSuresi", out var mins) && mins.GetDouble() > 15)
            warnings.Add("Kurtarma 15 dakikadan uzun sürecek: kurtarma planında fabrika direktörü onayı gerekecek.");
        return warnings;
    }

    public static bool IsEligibleWorker(User u, Guid companyId) =>
        u.Status == UserStatus.Active && u.CompanyId == companyId && u.Roles.Any(r => r.Role == Role.Worker);

    public async Task<string> NextSerialAsync()
    {
        var next = await db.Database
            .SqlQueryRaw<long>($"SELECT nextval('{IsgDbContext.PermitSerialSequence}') AS \"Value\"")
            .SingleAsync();
        return $"{Today.Year}-{next:D6}";
    }
}
