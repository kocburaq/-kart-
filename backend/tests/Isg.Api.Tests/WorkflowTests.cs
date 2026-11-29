using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isg.Api.Domain;
using Isg.Api.Forms;
using Isg.Api.Permits;
using Microsoft.Extensions.Time.Testing;

namespace Isg.Api.Tests;

/// <summary>
/// Onay akışı, süre ve kapanış kuralları. Uygulamanın saati sahte saattir: 4 Mart 2030, Türkiye saatiyle 09:00'da
/// başlar; kart 10:00–17:00 için açılır ve testler zamanı ileri alarak geçişleri dener.
/// </summary>
public class WorkflowTests(PostgresFixture pg)
{
    private const string Day = "2030-03-04";
    /// <summary>4 Mart 2030, Türkiye saati (UTC+3), UTC olarak.</summary>
    private static DateTimeOffset Tr(int h, int m = 0) => new DateTimeOffset(2030, 3, 4, h, m, 0, TimeSpan.FromHours(3)).ToUniversalTime();

    private sealed class World
    {
        public required TestApi Api;
        public required FakeTimeProvider Time;
        public required Client Rep, W1, W2, W3, Eng, Ao, Ao2, Se, Pa, Hse, Senior, SePa, AoSe, OtherRep;
        public required Guid W1Id, W2Id;
    }

    private async Task<World> SetupAsync()
    {
        var time = new FakeTimeProvider(Tr(9));
        var api = new TestApi(pg, time);
        var admin = await api.AdminAsync();
        var a = await Scenario.CreateCompanyAsync(admin, "Firma A");
        var b = await Scenario.CreateCompanyAsync(admin, "Firma B");

        async Task<Client> U(string email, Role[] roles, Guid? company = null)
        {
            await Scenario.RegisterApprovedAsync(api, admin, email, roles, company);
            return await Scenario.LoginAsync(api, email);
        }

        var w1Id = await Scenario.RegisterApprovedAsync(api, admin, "w1@test.local", [Role.Worker], a);
        var w2Id = await Scenario.RegisterApprovedAsync(api, admin, "w2@test.local", [Role.Worker], a);
        return new World
        {
            Api = api, Time = time, W1Id = w1Id, W2Id = w2Id,
            Rep = await U("rep@test.local", [Role.CompanyRep], a),
            W1 = await Scenario.LoginAsync(api, "w1@test.local"),
            W2 = await Scenario.LoginAsync(api, "w2@test.local"),
            W3 = await U("w3@test.local", [Role.Worker], a),
            Eng = await U("muh@test.local", [Role.Engineer]),
            Ao = await U("alan@test.local", [Role.AreaOwner]),
            Ao2 = await U("alan2@test.local", [Role.AreaOwner]),
            Se = await U("vardiya@test.local", [Role.ShiftEngineer]),
            Pa = await U("yetkili@test.local", [Role.PermitAuthority]),
            Hse = await U("isg@test.local", [Role.HseSpecialist]),
            Senior = await U("direktor@test.local", [Role.SeniorApprover]),
            SePa = await U("ikirol@test.local", [Role.ShiftEngineer, Role.PermitAuthority]),
            AoSe = await U("alanvardiya@test.local", [Role.AreaOwner, Role.ShiftEngineer]),
            OtherRep = await U("rep-b@test.local", [Role.CompanyRep], b),
        };
    }

    // ---------------------------------------------------------------- yardımcılar

    private static string Sig() => "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. RandomNumberGenerator.GetBytes(24)]);
    private static string Photo() => "data:image/jpeg;base64," + Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, .. RandomNumberGenerator.GetBytes(64)]);

    private static async Task<PermitDetailDto> Ok(HttpResponseMessage res)
    {
        if (!res.IsSuccessStatusCode) Assert.Fail($"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<PermitDetailDto>(Client.Json))!;
    }

    private static Task<PermitDetailDto> Get(Client c, PermitDetailDto p) => c.GetJsonAsync<PermitDetailDto>($"/api/permits/{p.Id}");

    private static Task<HttpResponseMessage> Post(Client c, PermitDetailDto p, string path, Dictionary<string, object?> body)
    {
        body["stateVersion"] = p.Workflow.StateVersion;
        return c.PostAsync($"/api/permits/{p.Id}/{path}", body);
    }

    private static Task<HttpResponseMessage> Review(Client c, PermitDetailDto p, string decision, string? comment = null) =>
        Post(c, p, "review", new() { ["decision"] = decision, ["comment"] = comment });

    private static Task<HttpResponseMessage> Sign(Client c, PermitDetailDto p) =>
        Post(c, p, "sign", new() { ["confirm"] = true, ["signature"] = Sig() });

    private static Task<HttpResponseMessage> Approve(Client c, PermitDetailDto p, ApprovalKind kind, object? measurements = null, string[]? photos = null) =>
        Post(c, p, "approve", new() { ["kind"] = kind, ["signature"] = Sig(), ["photos"] = photos ?? [Photo()], ["measurements"] = measurements });

    private static Task<HttpResponseMessage> CloseSign(Client c, PermitDetailDto p) =>
        Post(c, p, "close", new() { ["signature"] = Sig(), ["photos"] = new[] { Photo() } });

    /// <summary>Firma yetkilisi kartı açar, tüm formları doldurur ve gönderir.</summary>
    private static async Task<PermitDetailDto> SubmitAsync(World w, Action<JsonObject>? main = null, string start = "10:00", string end = "17:00")
    {
        var p = await w.Rep.PostJsonAsync<PermitDetailDto>("/api/permits", new { title = "Kazan bakımı", workDate = Day, startTime = start, endTime = end });
        p = await Ok(await w.Rep.PutAsync($"/api/permits/{p.Id}", new
        {
            revision = p.Revision, title = p.Title, workDate = p.WorkDate, startTime = p.StartTime, endTime = p.EndTime,
            memberIds = new[] { w.W1Id, w.W2Id }, leaderId = w.W1Id,
        }));
        var mainForm = p.Forms[0];
        var data = FormFiller.Fill(mainForm.Schema.Deserialize<FormSchema>(FormSchema.Json)!);
        main?.Invoke(data);
        p = await Ok(await w.Rep.PutAsync($"/api/permits/{p.Id}/forms/{mainForm.Id}", new { revision = p.Revision, data }));
        foreach (var f in p.Forms.Where(f => f.Kind == TemplateKind.Supplement).ToList())
        {
            var sd = FormFiller.Fill(f.Schema.Deserialize<FormSchema>(FormSchema.Json)!);
            p = await Ok(await w.Rep.PutAsync($"/api/permits/{p.Id}/forms/{f.Id}", new { revision = p.Revision, data = sd }));
        }
        Assert.Empty(p.Issues);
        return await Ok(await w.Rep.PostAsync($"/api/permits/{p.Id}/submit", new { revision = p.Revision }));
    }

    private static void Supplements(JsonObject d, params string[] values) =>
        d["ekIzinler"] = new JsonObject { ["selected"] = new JsonArray(values.Select(v => (JsonNode?)v).ToArray()) };

    /// <summary>Mühendis kontrolü + ekip imzaları.</summary>
    private static async Task<PermitDetailDto> ToSiteApprovalAsync(World w, PermitDetailDto p)
    {
        p = await Ok(await Review(w.Eng, p, "approve"));
        p = await Ok(await Sign(w.W1, p));
        return await Ok(await Sign(w.W2, p));
    }

    /// <summary>Gerekli tüm saha onayları (ilave İSG ve üst onay dahil).</summary>
    private static async Task<PermitDetailDto> ApproveAllAsync(World w, PermitDetailDto p, object? measurements = null)
    {
        p = await ToSiteApprovalAsync(w, p);
        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner, measurements));
        p = await Ok(await Approve(w.Se, p, ApprovalKind.ShiftEngineer));
        p = await Ok(await Approve(w.Pa, p, ApprovalKind.PermitAuthority));
        if (p.Status == PermitStatus.SiteApproval && p.Workflow.Steps.Any(s => s.Key == "Hse")) p = await Ok(await Approve(w.Hse, p, ApprovalKind.Hse));
        if (p.Status == PermitStatus.SiteApproval && p.Workflow.Steps.Any(s => s.Key == "Senior")) p = await Ok(await Approve(w.Senior, p, ApprovalKind.Senior));
        return p;
    }

    private static async Task<PermitDetailDto> ActiveAsync(World w, Action<JsonObject>? main = null)
    {
        var p = await ApproveAllAsync(w, await SubmitAsync(w, main));
        Assert.Equal(PermitStatus.Ready, p.Status);
        w.Time.SetUtcNow(Tr(10));
        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Active, p.Status);
        return p;
    }

    // ---------------------------------------------------------------- testler

    [Fact]
    public async Task Full_day_from_review_to_activation_expiry_extension_and_closure()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await SubmitAsync(w);
        Assert.Equal(PermitStatus.Submitted, p.Status);
        Assert.Equal("current", p.Workflow.Steps[0].Status);
        Assert.Equal(["EngineerReview", "WorkerSign", "AreaOwner", "ShiftEngineer", "PermitAuthority"], p.Workflow.Steps.Select(s => s.Key));

        var inbox = await w.Eng.GetJsonAsync<List<InboxItem>>("/api/inbox");
        Assert.Contains(inbox, i => i.Permit.Id == p.Id && i.Actions.Contains(WorkflowActions.Review));

        p = await Ok(await Review(w.Eng, p, "approve", "Uygun"));
        Assert.Equal(PermitStatus.TeamSigning, p.Status);
        Assert.Contains((await w.W1.GetJsonAsync<List<InboxItem>>("/api/inbox")), i => i.Actions.Contains(WorkflowActions.Sign));

        p = await Ok(await Sign(w.W1, p));
        Assert.Equal(PermitStatus.TeamSigning, p.Status);
        Assert.Equal(["Test Kişi w2@test.local"], p.Workflow.Steps[1].Waiting);
        p = await Ok(await Sign(w.W2, p));
        Assert.Equal(PermitStatus.SiteApproval, p.Status);

        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner));
        p = await Ok(await Approve(w.Se, p, ApprovalKind.ShiftEngineer));
        p = await Ok(await Approve(w.Pa, p, ApprovalKind.PermitAuthority));
        Assert.Equal(PermitStatus.Ready, p.Status); // 09:00, başlangıç 10:00

        w.Time.SetUtcNow(Tr(10, 0));
        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Active, p.Status);
        Assert.Equal(Tr(10), p.Workflow.ActivatedAt);

        // 17:00'de onaylı uzatma yoksa izin kendiliğinden pasife düşer; kayıt bitiş anına yazılır.
        w.Time.SetUtcNow(Tr(17, 5));
        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Expired, p.Status);
        Assert.Equal(Tr(17), p.Workflow.Events.Single(e => e.Type == PermitEventType.Expired).At);

        // 30 dakikalık pencerede: alan sorumlusu talep eder, vardiya mühendisi onaylar.
        p = await Ok(await Post(w.Ao, p, "extend", new() { ["newEndTime"] = "18:30", ["reason"] = "Kaynak tamamlanmadı", ["signature"] = Sig() }));
        Assert.Equal("18:30", p.Workflow.PendingExtension!.NewEndTime);
        Assert.Equal(PermitStatus.Expired, p.Status);
        p = await Ok(await Post(w.Se, p, "extend/confirm", new() { ["signature"] = Sig() }));
        Assert.Equal(PermitStatus.Active, p.Status);
        Assert.Equal("18:30", p.EndTime);
        Assert.Equal("17:00", p.Workflow.OriginalEndTime);

        // Kapanış: işi yapacak yetkili ve alan sorumlusu, iki ayrı kişi.
        w.Time.SetUtcNow(Tr(18));
        p = await Ok(await CloseSign(w.Pa, p));
        Assert.Equal(PermitStatus.Active, p.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await CloseSign(w.Pa, p)).StatusCode);
        p = await Ok(await CloseSign(w.Ao, p));
        Assert.Equal(PermitStatus.Closed, p.Status);
        Assert.Equal(Tr(18), p.Workflow.ClosedAt);

        Assert.Equal(
            [PermitEventType.Submitted, PermitEventType.Reviewed, PermitEventType.WorkerSigned, PermitEventType.WorkerSigned,
             PermitEventType.Approved, PermitEventType.Approved, PermitEventType.Approved, PermitEventType.Activated, PermitEventType.Expired,
             PermitEventType.ExtensionRequested, PermitEventType.Extended, PermitEventType.Activated,
             PermitEventType.CloseSigned, PermitEventType.CloseSigned, PermitEventType.Closed],
            p.Workflow.Events.Select(e => e.Type));
    }

    [Fact]
    public async Task Approvals_follow_order_roles_evidence_and_distinct_people()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await SubmitAsync(w);

        Assert.Equal("not_allowed", await (await Approve(w.Ao, p, ApprovalKind.AreaOwner)).ErrorCode());
        Assert.Equal("not_allowed", await (await Review(w.W1, p, "approve")).ErrorCode());
        p = await Ok(await Review(w.Eng, p, "approve"));

        // Ekipte olmayan çalışan kartı göremez bile.
        Assert.Equal(HttpStatusCode.NotFound, (await Sign(w.W3, p)).StatusCode);
        p = await Ok(await Sign(w.W1, p));
        Assert.Equal("not_allowed", await (await Sign(w.W1, p)).ErrorCode());
        var noConfirm = await Post(w.W2, p, "sign", new() { ["confirm"] = false, ["signature"] = Sig() });
        Assert.Equal("confirm_required", await noConfirm.ErrorCode());
        p = await Ok(await Sign(w.W2, p));

        var outOfOrder = await Approve(w.Se, p, ApprovalKind.ShiftEngineer);
        Assert.Contains("Sıra", await outOfOrder.ErrorTitle());
        Assert.Equal("photo_required", await (await Approve(w.Ao, p, ApprovalKind.AreaOwner, photos: [])).ErrorCode());

        var photo = Photo();
        var stale = p;
        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner, photos: [photo]));
        Assert.Equal("stale_state", await (await Approve(w.Se, stale, ApprovalKind.ShiftEngineer)).ErrorCode());
        Assert.Equal("duplicate_photo", await (await Approve(w.Se, p, ApprovalKind.ShiftEngineer, photos: [photo])).ErrorCode());

        // Aynı kişi aynı kartta iki rolü üstlenemez.
        p = await Ok(await Approve(w.SePa, p, ApprovalKind.ShiftEngineer));
        var twoRoles = await Approve(w.SePa, p, ApprovalKind.PermitAuthority);
        Assert.Contains("iki rolü", await twoRoles.ErrorTitle());
        p = await Ok(await Approve(w.Pa, p, ApprovalKind.PermitAuthority));
        Assert.Equal(PermitStatus.Ready, p.Status);
    }

    [Fact]
    public async Task Engineer_return_resets_all_approvals_and_reject_is_final()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ToSiteApprovalAsync(w, await SubmitAsync(w));
        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner));

        Assert.Equal("reason_required", await (await Review(w.Eng, p, "return", " ")).ErrorCode());
        p = await Ok(await Review(w.Eng, p, "return", "Kazan numarası yanlış"));
        Assert.Equal(PermitStatus.Draft, p.Status);

        var rep = await w.Rep.GetJsonAsync<PermitDetailDto>($"/api/permits/{p.Id}");
        Assert.True(rep.CanEdit);
        Assert.Equal("Kazan numarası yanlış", rep.Workflow.ReturnReason);
        Assert.Contains(await w.Rep.GetJsonAsync<List<InboxItem>>("/api/inbox"), i => i.Permit.Id == p.Id && i.Actions.Contains("fix"));

        rep = await Ok(await w.Rep.PutAsync($"/api/permits/{p.Id}", new
        {
            revision = rep.Revision, title = "Kazan K-2 bakımı", workDate = rep.WorkDate, startTime = rep.StartTime, endTime = rep.EndTime,
            memberIds = new[] { w.W1Id, w.W2Id }, leaderId = w.W1Id,
        }));
        p = await Ok(await w.Rep.PostAsync($"/api/permits/{p.Id}/submit", new { revision = rep.Revision }));
        Assert.Equal(PermitStatus.Submitted, p.Status);
        Assert.Equal(2, p.Workflow.Cycle);
        Assert.Null(p.Workflow.ReturnReason);
        Assert.All(p.Workflow.Steps, s => Assert.Empty(s.Approvals)); // önceki turun onayları sayılmaz

        p = await Ok(await Review(w.Eng, p, "reject", "Kapsam bu izinle yapılamaz"));
        Assert.Equal(PermitStatus.Rejected, p.Status);
        Assert.Empty((await Get(w.Eng, p)).Workflow.Actions);
    }

    [Fact]
    public async Task High_risk_hot_work_needs_hse_and_senior_approval()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await SubmitAsync(w, d =>
        {
            Supplements(d, "sicak-islem");
            d["riskSkoru"] = new JsonObject { ["kazaSonucu"] = 6, ["siklik"] = 2, ["karmasiklik"] = 1 };
            d["kontrolYontemi"] = new JsonObject { ["selected"] = new JsonArray("sop") };
        });
        Assert.Equal(["EngineerReview", "WorkerSign", "AreaOwner", "ShiftEngineer", "PermitAuthority", "Hse", "Senior"], p.Workflow.Steps.Select(s => s.Key));
        Assert.Contains("Risk skoru 9", p.Workflow.Steps.Single(s => s.Key == "Hse").Reason);
        Assert.Contains("RDS 9–10", p.Workflow.Steps.Single(s => s.Key == "Senior").Reason);

        p = await ToSiteApprovalAsync(w, p);
        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner));
        p = await Ok(await Approve(w.Se, p, ApprovalKind.ShiftEngineer));
        p = await Ok(await Approve(w.Pa, p, ApprovalKind.PermitAuthority));
        Assert.Equal(PermitStatus.SiteApproval, p.Status);
        p = await Ok(await Approve(w.Hse, p, ApprovalKind.Hse));
        Assert.Contains("yetkisi gerekir", await (await Approve(w.Eng, p, ApprovalKind.Senior)).ErrorTitle());
        p = await Ok(await Approve(w.Senior, p, ApprovalKind.Senior));
        Assert.Equal(PermitStatus.Ready, p.Status);
    }

    [Fact]
    public async Task Confined_space_requires_safe_measurements_from_area_owner()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ToSiteApprovalAsync(w, await SubmitAsync(w, d => Supplements(d, "sinirlandirilmis-alan")));
        Assert.True(p.Workflow.NeedsMeasurements);

        Assert.Equal("measurements_required", await (await Approve(w.Ao, p, ApprovalKind.AreaOwner)).ErrorCode());
        var lowO2 = await Approve(w.Ao, p, ApprovalKind.AreaOwner, new { oksijen = 18.2, sicaklik = 22 });
        Assert.Equal("unsafe_measurement", await lowO2.ErrorCode());
        Assert.Contains("18.2", await lowO2.ErrorTitle());
        var hot = await Approve(w.Ao, p, ApprovalKind.AreaOwner, new { oksijen = 20.9, sicaklik = 41 });
        Assert.Equal("unsafe_measurement", await hot.ErrorCode());

        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner, new { oksijen = 20.9, lel = 0, sicaklik = 22 }));
        var m = p.Workflow.Steps.Single(s => s.Key == "AreaOwner").Approvals.Single().Measurements!.Value;
        Assert.Equal(20.9, m.GetProperty("oksijen").GetDouble());
        Assert.False(p.Workflow.NeedsMeasurements);
    }

    [Fact]
    public async Task Stop_and_restart_need_correction_and_two_different_people()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ActiveAsync(w);

        Assert.Equal("not_allowed", await (await Post(w.W1, p, "stop", new() { ["reason"] = "x" })).ErrorCode());
        Assert.Equal("reason_required", await (await Post(w.Hse, p, "stop", new() { ["reason"] = "" })).ErrorCode());
        p = await Ok(await Post(w.Hse, p, "stop", new() { ["reason"] = "Bariyer eksik" }));
        Assert.Equal(PermitStatus.Stopped, p.Status);
        Assert.Contains(WorkflowActions.Restart, (await Get(w.Ao, p)).Workflow.Actions);

        Assert.Equal("reason_required", await (await Post(w.Ao, p, "restart", new() { ["signature"] = Sig(), ["photos"] = new[] { Photo() } })).ErrorCode());
        Assert.Equal("photo_required", await (await Post(w.Ao, p, "restart", new() { ["correction"] = "Bariyer kondu", ["signature"] = Sig() })).ErrorCode());
        p = await Ok(await Post(w.Ao, p, "restart", new() { ["correction"] = "Bariyer kondu", ["signature"] = Sig(), ["photos"] = new[] { Photo() } }));
        Assert.Equal(PermitStatus.Stopped, p.Status);
        Assert.Equal("Bariyer kondu", p.Workflow.Stop!.Correction);

        // İkinci imza durduran İSG uzmanından gelmeli; başka bir alan sorumlusu yetmez.
        var wrong = await Post(w.Ao2, p, "restart", new() { ["signature"] = Sig() });
        Assert.Contains("durduran kişiden", await wrong.ErrorTitle());
        p = await Ok(await Post(w.Hse, p, "restart", new() { ["signature"] = Sig() }));
        Assert.Equal(PermitStatus.Active, p.Status);
        Assert.Null(p.Workflow.Stop);
    }

    [Fact]
    public async Task Emergency_alarm_stops_everything_and_locks_until_area_and_hse_restart()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ActiveAsync(w);

        Assert.Equal(HttpStatusCode.Forbidden, (await w.Ao.PostAsync("/api/alarm/start", new { reason = "Amonyak kaçağı" })).StatusCode);
        (await w.Hse.PostAsync("/api/alarm/start", new { reason = "Amonyak kaçağı" })).EnsureSuccessStatusCode();
        var alarm = await w.W1.GetJsonAsync<AlarmDto>("/api/alarm");
        Assert.True(alarm.Active);

        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Stopped, p.Status);
        Assert.True(p.Workflow.Stop!.ByAlarm);
        var locked = await Post(w.Ao, p, "restart", new() { ["correction"] = "Alan kontrol edildi", ["signature"] = Sig(), ["photos"] = new[] { Photo() } });
        Assert.Contains("alarmı açık", await locked.ErrorTitle());

        (await w.Hse.PostAsync("/api/alarm/end", new { note = "Kaçak giderildi" })).EnsureSuccessStatusCode();
        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Stopped, p.Status); // alarm bitince kendiliğinden başlamaz

        p = await Ok(await Post(w.Ao, p, "restart", new() { ["correction"] = "Alan kontrol edildi", ["signature"] = Sig(), ["photos"] = new[] { Photo() } }));
        // Alarm sonrası ikinci imza bir İSG uzmanından gelmeli; ikinci bir alan sorumlusu yetmez.
        var secondAreaOwner = await Post(w.Ao2, p, "restart", new() { ["signature"] = Sig() });
        Assert.Contains("İSG uzmanının", await secondAreaOwner.ErrorTitle());
        p = await Ok(await Post(w.Hse, p, "restart", new() { ["signature"] = Sig() }));
        Assert.Equal(PermitStatus.Active, p.Status);
    }

    [Fact]
    public async Task Extension_window_and_unapproved_permits_expire()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var neverApproved = await SubmitAsync(w);
        var p = await ActiveAsync(w);

        // Talep eden kişi aynı zamanda vardiya mühendisi olsa da kendi talebini onaylayamaz.
        p = await Ok(await Post(w.AoSe, p, "extend", new() { ["newEndTime"] = "18:00", ["reason"] = "Gecikme", ["signature"] = Sig() }));
        Assert.Contains("iki ayrı onay", await (await Post(w.AoSe, p, "extend/confirm", new() { ["signature"] = Sig() })).ErrorTitle());

        w.Time.SetUtcNow(Tr(17, 31));
        p = await Get(w.Ao, p);
        Assert.Equal(PermitStatus.Expired, p.Status);
        Assert.Contains("30 dakikalık", await (await Post(w.Se, p, "extend/confirm", new() { ["signature"] = Sig() })).ErrorTitle());

        var never = await Get(w.Eng, neverApproved);
        Assert.Equal(PermitStatus.Expired, never.Status);
        Assert.Null(never.Workflow.ActivatedAt);
        Assert.Contains("hiç aktifleşmedi", never.Workflow.Events.Last().Note);
        Assert.DoesNotContain(WorkflowActions.Close, (await Get(w.Pa, neverApproved)).Workflow.Actions);
    }

    [Fact]
    public async Task Hot_work_requires_fire_watch_checks_after_60_minutes_and_3_hours()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ActiveAsync(w, d => Supplements(d, "sicak-islem"));
        w.Time.SetUtcNow(Tr(11));
        p = await Ok(await CloseSign(w.Pa, p));
        p = await Ok(await CloseSign(w.Ao, p));
        Assert.Equal(PermitStatus.Closed, p.Status);
        Assert.Equal([false, false], p.Workflow.PostChecks.Select(c => c.Done));

        w.Time.SetUtcNow(Tr(11, 30));
        Assert.Contains("60 dakika", await (await Post(w.Hse, p, "post-check", new() { ["minutes"] = 60, ["signature"] = Sig() })).ErrorTitle());

        w.Time.SetUtcNow(Tr(12, 1));
        Assert.Contains(await w.Hse.GetJsonAsync<List<InboxItem>>("/api/inbox"), i => i.Actions.Contains(WorkflowActions.PostCheck60));
        p = await Ok(await Post(w.Hse, (await Get(w.Hse, p)), "post-check", new() { ["minutes"] = 60, ["signature"] = Sig() }));
        Assert.Equal("not_allowed", await (await Post(w.Hse, p, "post-check", new() { ["minutes"] = 60, ["signature"] = Sig() })).ErrorCode());

        w.Time.SetUtcNow(Tr(14, 1));
        p = await Ok(await Post(w.Ao, (await Get(w.Ao, p)), "post-check", new() { ["minutes"] = 180, ["signature"] = Sig() }));
        Assert.Equal([true, true], p.Workflow.PostChecks.Select(c => c.Done));
    }

    [Fact]
    public async Task Evidence_files_are_served_only_to_people_who_can_see_the_permit()
    {
        var w = await SetupAsync();
        await using var _ = w.Api;
        var p = await ToSiteApprovalAsync(w, await SubmitAsync(w));
        p = await Ok(await Approve(w.Ao, p, ApprovalKind.AreaOwner));
        var approval = p.Workflow.Steps.Single(s => s.Key == "AreaOwner").Approvals.Single();

        var sig = await w.Eng.GetAsync($"/api/permits/{p.Id}/files/{approval.SignatureId}");
        Assert.Equal(HttpStatusCode.OK, sig.StatusCode);
        Assert.Equal("image/png", sig.Content.Headers.ContentType!.MediaType);
        var photo = await w.Rep.GetAsync($"/api/permits/{p.Id}/files/{approval.Photos.Single()}");
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.NotFound, (await w.OtherRep.GetAsync($"/api/permits/{p.Id}/files/{approval.SignatureId}")).StatusCode);
    }
}
