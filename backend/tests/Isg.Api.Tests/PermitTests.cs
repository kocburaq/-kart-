using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isg.Api.Domain;
using Isg.Api.Features;
using Isg.Api.Forms;
using Isg.Api.Permits;

namespace Isg.Api.Tests;

public class PermitTests(PostgresFixture pg)
{
    /// <summary>Fabrikanın yerel saatine göre yarın (testler gece yarısına denk gelse de geçmiş tarih olmasın).</summary>
    private static string Tomorrow => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3).AddDays(1)).ToString("yyyy-MM-dd");

    private sealed record World(TestApi Api, Client Admin, Guid CompanyA, Guid CompanyB, Client RepA, Guid WorkerA1, Guid WorkerA2, Guid WorkerB);

    private static async Task<World> SetupAsync(TestApi api)
    {
        var admin = await api.AdminAsync();
        var a = await Scenario.CreateCompanyAsync(admin, "Firma A");
        var b = await Scenario.CreateCompanyAsync(admin, "Firma B");
        await Scenario.RegisterApprovedAsync(api, admin, "rep-a@test.local", [Role.CompanyRep], a);
        var w1 = await Scenario.RegisterApprovedAsync(api, admin, "w1-a@test.local", [Role.Worker], a);
        var w2 = await Scenario.RegisterApprovedAsync(api, admin, "w2-a@test.local", [Role.Worker], a);
        var wb = await Scenario.RegisterApprovedAsync(api, admin, "w-b@test.local", [Role.Worker], b);
        return new World(api, admin, a, b, await Scenario.LoginAsync(api, "rep-a@test.local"), w1, w2, wb);
    }

    private static async Task<PermitDetailDto> CreateAsync(Client c, Guid? companyId = null, string? date = null) =>
        await c.PostJsonAsync<PermitDetailDto>("/api/permits", new
        {
            companyId, title = "Dolum hattı bakım", workDate = date ?? Tomorrow, startTime = "08:00", endTime = "17:00",
        });

    private static async Task<HttpResponseMessage> SaveFormAsync(Client c, PermitDetailDto p, PermitFormDto form, JsonNode data) =>
        await c.PutAsync($"/api/permits/{p.Id}/forms/{form.Id}", new { revision = p.Revision, data });

    private static async Task<PermitDetailDto> Read(HttpResponseMessage res)
    {
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<PermitDetailDto>(Client.Json))!;
    }

    private static FormSchema SchemaOf(PermitFormDto f) => f.Schema.Deserialize<FormSchema>(FormSchema.Json)!;

    /// <summary>Kartın tüm formlarını ve ekibini geçerli hale getirir.</summary>
    private static async Task<PermitDetailDto> CompleteAsync(Client c, PermitDetailDto p, World w)
    {
        p = await Read(await c.PutAsync($"/api/permits/{p.Id}", new
        {
            revision = p.Revision, title = p.Title, workDate = p.WorkDate, startTime = p.StartTime, endTime = p.EndTime,
            memberIds = new[] { w.WorkerA1, w.WorkerA2 }, leaderId = w.WorkerA1,
        }));
        foreach (var formId in p.Forms.Select(f => f.Id).ToList())
        {
            var form = p.Forms.Single(f => f.Id == formId);
            var data = FormFiller.Fill(SchemaOf(form));
            if (form.Kind == TemplateKind.Main) data["ekIzinler"] = form.Data.TryGetProperty("ekIzinler", out var e) ? JsonNode.Parse(e.GetRawText()) : null;
            p = await Read(await SaveFormAsync(c, p, form, data));
        }
        return p;
    }

    [Fact]
    public async Task Built_in_templates_are_seeded_and_catalog_shows_links()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var catalog = await admin.GetJsonAsync<List<TemplateSummaryDto>>("/api/templates");

        Assert.Equal(6, catalog.Count);
        Assert.Equal(TemplateKind.Main, catalog[0].Kind);
        Assert.All(catalog, t => Assert.Equal(1, t.Published!.Version));
        Assert.Equal(["Kurtarma Planı", "Sınırlandırılmış Alan"], catalog.Single(t => t.Code == "kurtarma-plani").AttachedBy.Order());
        Assert.Equal(["Sınırlandırılmış Alan"], catalog.Single(t => t.Code == "kapali-alan").AttachedBy);
    }

    [Fact]
    public async Task Company_rep_creates_draft_and_supplements_follow_main_form_selection()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var p = await CreateAsync(w.RepA);

        Assert.Equal(PermitStatus.Draft, p.Status);
        Assert.Matches(@"^\d{4}-\d{6}$", p.SerialNo);
        Assert.Equal(w.CompanyA, p.Company.Id);
        var main = Assert.Single(p.Forms);
        Assert.Equal("ana-is-izni", main.TemplateCode);
        Assert.NotEmpty(p.Issues);

        p = await Read(await SaveFormAsync(w.RepA, p, main, new JsonObject
        {
            ["ekIzinler"] = new JsonObject { ["selected"] = new JsonArray("sinirlandirilmis-alan", "yuksekte-calisma") },
        }));
        Assert.Equal(["ANA", "YÇ", "KA", "KP"], p.Forms.Select(f => f.ShortCode));
        Assert.Equal("Sınırlandırılmış Alan", p.Forms.Single(f => f.TemplateCode == "kapali-alan").Source);

        // Ek formdaki veri, ek seçili kaldıkça korunur.
        var height = p.Forms.Single(f => f.TemplateCode == "yuksekte-calisma");
        p = await Read(await SaveFormAsync(w.RepA, p, height, new JsonObject { ["calismaYeri"] = "Çatı" }));
        main = p.Forms.Single(f => f.Kind == TemplateKind.Main);
        p = await Read(await SaveFormAsync(w.RepA, p, main, new JsonObject
        {
            ["ekIzinler"] = new JsonObject { ["selected"] = new JsonArray("yuksekte-calisma") },
            ["isinTanimi"] = "Çatı onarımı",
        }));
        Assert.Equal(["ANA", "YÇ"], p.Forms.Select(f => f.ShortCode));
        Assert.Equal("Çatı", p.Forms[1].Data.GetProperty("calismaYeri").GetString());
    }

    [Fact]
    public async Task Stale_revision_is_rejected()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var p = await CreateAsync(w.RepA);
        var main = p.Forms[0];

        await Read(await SaveFormAsync(w.RepA, p, main, new JsonObject { ["isinTanimi"] = "ilk" }));
        var stale = await SaveFormAsync(w.RepA, p, main, new JsonObject { ["isinTanimi"] = "eski sürümden" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("stale_revision", await stale.ErrorCode());
    }

    [Fact]
    public async Task Creation_rights_and_company_isolation()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);

        var worker = await Scenario.LoginAsync(api, "w1-a@test.local");
        var byWorker = await worker.PostAsync("/api/permits", new { title = "Deneme", workDate = Tomorrow, startTime = "08:00", endTime = "10:00" });
        Assert.Equal(HttpStatusCode.Forbidden, byWorker.StatusCode);

        // Firma yetkilisi başka firma adına açamaz: companyId yok sayılır ve kendi firmasına açılır.
        var own = await CreateAsync(w.RepA, w.CompanyB);
        Assert.Equal(w.CompanyA, own.Company.Id);

        // Admin firma adına açar.
        var onBehalf = await CreateAsync(w.Admin, w.CompanyB);
        Assert.Equal(w.CompanyB, onBehalf.Company.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await w.RepA.GetAsync($"/api/permits/{onBehalf.Id}")).StatusCode);
        var list = await w.RepA.GetJsonAsync<List<PermitListItem>>("/api/permits");
        Assert.Equal([own.Id], list.Select(x => x.Id));
    }

    [Fact]
    public async Task Past_or_far_future_dates_are_rejected()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var past = await w.RepA.PostAsync("/api/permits", new { title = "Deneme", workDate = "2020-01-01", startTime = "08:00", endTime = "10:00" });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        var far = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(120)).ToString("yyyy-MM-dd");
        var future = await w.RepA.PostAsync("/api/permits", new { title = "Deneme", workDate = far, startTime = "08:00", endTime = "10:00" });
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        var backwards = await w.RepA.PostAsync("/api/permits", new { title = "Deneme", workDate = Tomorrow, startTime = "10:00", endTime = "08:00" });
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
    }

    [Fact]
    public async Task Team_must_be_active_workers_of_the_permit_company_with_one_leader()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var p = await CreateAsync(w.RepA);
        object Body(Guid[] ids, Guid? leader) => new
        {
            revision = p.Revision, title = p.Title, workDate = p.WorkDate, startTime = p.StartTime, endTime = p.EndTime, memberIds = ids, leaderId = leader,
        };

        var foreign = await w.RepA.PutAsync($"/api/permits/{p.Id}", Body([w.WorkerA1, w.WorkerB], w.WorkerA1));
        Assert.Equal("invalid_member", await foreign.ErrorCode());

        var candidates = await w.RepA.GetJsonAsync<List<CandidateDto>>($"/api/permits/{p.Id}/candidates");
        Assert.Equal(2, candidates.Count);

        p = await Read(await w.RepA.PutAsync($"/api/permits/{p.Id}", Body([w.WorkerA1, w.WorkerA2], null)));
        Assert.Contains(p.Issues, i => i.FieldId == "members" && i.Message.Contains("lider"));
    }

    [Fact]
    public async Task Incomplete_permit_cannot_be_submitted_and_complete_one_is_locked_after_submit()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var p = await CreateAsync(w.RepA);
        p = await Read(await SaveFormAsync(w.RepA, p, p.Forms[0], new JsonObject
        {
            ["ekIzinler"] = new JsonObject { ["selected"] = new JsonArray("sicak-islem") },
        }));

        var incomplete = await w.RepA.PostAsync($"/api/permits/{p.Id}/submit", new { revision = p.Revision });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
        Assert.Equal("incomplete", await incomplete.ErrorCode());

        p = await CompleteAsync(w.RepA, p, w);
        Assert.Empty(p.Issues);
        Assert.Equal(["ANA", "SI"], p.Forms.Select(f => f.ShortCode));

        // Önizlemeden sonra başka sekmede değişiklik olursa önizlenen sürüm gönderilemez.
        var previewed = p.Revision;
        p = await Read(await SaveFormAsync(w.RepA, p, p.Forms[0], FormFiller.Fill(SchemaOf(p.Forms[0])).Also(d =>
            d["ekIzinler"] = new JsonObject { ["selected"] = new JsonArray("sicak-islem") })));
        var stale = await w.RepA.PostAsync($"/api/permits/{p.Id}/submit", new { revision = previewed });
        Assert.Equal("stale_revision", await stale.ErrorCode());

        var submitted = await Read(await w.RepA.PostAsync($"/api/permits/{p.Id}/submit", new { revision = p.Revision }));
        Assert.Equal(PermitStatus.Submitted, submitted.Status);
        Assert.Equal(p.Revision, submitted.SubmittedRevision);
        Assert.False(submitted.CanEdit);

        var edit = await SaveFormAsync(w.RepA, submitted, submitted.Forms[0], new JsonObject());
        Assert.Equal("not_draft", await edit.ErrorCode());

        // Gönderilen kart fabrika personeline görünür; taslaklar görünmez.
        await Scenario.RegisterApprovedAsync(api, w.Admin, "muh@test.local", [Role.Engineer]);
        var engineer = await Scenario.LoginAsync(api, "muh@test.local");
        var draft = await CreateAsync(w.RepA);
        var seen = await engineer.GetJsonAsync<List<PermitListItem>>("/api/permits");
        Assert.Equal([submitted.Id], seen.Select(x => x.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await engineer.GetAsync($"/api/permits/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync($"/api/permits/{submitted.Id}")).StatusCode);

        // Ekipteki çalışan kendi kartını görür.
        var member = await Scenario.LoginAsync(api, "w1-a@test.local");
        Assert.Equal([submitted.Id], (await member.GetJsonAsync<List<PermitListItem>>("/api/permits")).Select(x => x.Id));
    }

    [Fact]
    public async Task Draft_can_be_cancelled()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var p = await CreateAsync(w.RepA);
        var cancelled = await Read(await w.RepA.PostAsync($"/api/permits/{p.Id}/cancel", new { revision = p.Revision }));
        Assert.Equal(PermitStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.CanEdit);
    }

    [Fact]
    public async Task Template_versions_are_immutable_and_existing_permits_keep_their_version()
    {
        await using var api = new TestApi(pg);
        var w = await SetupAsync(api);
        var oldPermit = await CreateAsync(w.RepA);

        var catalog = await w.Admin.GetJsonAsync<List<TemplateSummaryDto>>("/api/templates");
        var main = catalog.Single(t => t.Code == "ana-is-izni");

        var published = await w.Admin.PutAsync($"/api/template-versions/{main.Published!.Id}", new { schema = new { title = "x" } });
        Assert.Equal("not_draft", await published.ErrorCode());

        var draft = await w.Admin.PostJsonAsync<TemplateVersionDto>($"/api/templates/{main.Id}/draft");
        Assert.Equal(2, draft.Version);
        Assert.Equal("draft_exists", await (await w.Admin.PostAsync($"/api/templates/{main.Id}/draft")).ErrorCode());

        var invalid = await w.Admin.PutAsync($"/api/template-versions/{draft.Id}", new { schema = new { title = "Boş", sections = Array.Empty<object>() } });
        Assert.Equal("invalid_schema", await invalid.ErrorCode());

        var schema = JsonNode.Parse(draft.Schema.GetRawText())!;
        schema["title"] = "İŞ İZİN FORMU (Rev.2)";
        (await w.Admin.PutAsync($"/api/template-versions/{draft.Id}", new { schema, changeNote = "Başlık güncellendi" })).EnsureSuccessStatusCode();
        (await w.Admin.PostAsync($"/api/template-versions/{draft.Id}/publish")).EnsureSuccessStatusCode();

        var versions = await w.Admin.GetJsonAsync<List<TemplateVersionRef>>($"/api/templates/{main.Id}/versions");
        Assert.Equal([TemplateVersionStatus.Published, TemplateVersionStatus.Retired], versions.Select(v => v.Status));

        var newPermit = await CreateAsync(w.RepA);
        Assert.Equal(2, newPermit.Forms[0].Version);
        var reloaded = await w.RepA.GetJsonAsync<PermitDetailDto>($"/api/permits/{oldPermit.Id}");
        Assert.Equal(1, reloaded.Forms[0].Version);
        Assert.Equal(TemplateVersionStatus.Retired, reloaded.Forms[0].VersionStatus);

        // Yalnızca admin şablon yönetir.
        var hse = await Scenario.RegisterApprovedAsync(api, w.Admin, "isg@test.local", [Role.HseSpecialist]);
        var hseClient = await Scenario.LoginAsync(api, "isg@test.local");
        Assert.Equal(HttpStatusCode.OK, (await hseClient.GetAsync("/api/templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hseClient.PostAsync($"/api/templates/{main.Id}/draft")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.RepA.GetAsync("/api/templates")).StatusCode);
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
