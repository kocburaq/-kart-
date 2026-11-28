using System.Net;
using Isg.Api.Domain;
using Isg.Api.Features;

namespace Isg.Api.Tests;

public class CompanyTests(PostgresFixture pg)
{
    [Fact]
    public async Task Admin_manages_companies_and_names_are_unique()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var id = await Scenario.CreateCompanyAsync(admin, "Örnek Montaj");

        var dup = await admin.PostAsync("/api/companies", new { name = "örnek montaj" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        (await admin.PutAsync($"/api/companies/{id}", new { name = "Örnek Montaj Ltd.", isActive = false })).EnsureSuccessStatusCode();

        var active = await admin.GetJsonAsync<List<CompanyDto>>("/api/companies");
        Assert.DoesNotContain(active, c => c.Id == id);
        var all = await admin.GetJsonAsync<List<CompanyDto>>("/api/companies?includeInactive=true");
        Assert.Contains(all, c => c.Id == id && c.Name == "Örnek Montaj Ltd." && !c.IsActive);

        // Pasif firma kayıt ekranında görünmez ve kayıt için seçilemez.
        var anon = api.NewClient();
        var publicList = await anon.GetJsonAsync<List<CompanyRef>>("/api/auth/companies");
        Assert.DoesNotContain(publicList, c => c.Id == id);
        var reg = await anon.PostAsync("/api/auth/register", new
        {
            email = "x@test.local", fullName = "Ali Veli", password = Scenario.Password, requestedRole = Role.Worker, companyId = id,
        });
        Assert.Equal(HttpStatusCode.BadRequest, reg.StatusCode);
    }

    [Fact]
    public async Task Company_rep_sees_only_own_staff()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var a = await Scenario.CreateCompanyAsync(admin, "Firma A");
        var b = await Scenario.CreateCompanyAsync(admin, "Firma B");
        await Scenario.RegisterApprovedAsync(api, admin, "rep-a@test.local", [Role.CompanyRep], a);
        await Scenario.RegisterApprovedAsync(api, admin, "w-a@test.local", [Role.Worker], a);
        await Scenario.RegisterApprovedAsync(api, admin, "w-b@test.local", [Role.Worker], b);

        var rep = await Scenario.LoginAsync(api, "rep-a@test.local");
        var mine = await rep.GetJsonAsync<List<StaffDto>>("/api/my-company/staff");
        Assert.Equal(["rep-a@test.local", "w-a@test.local"], mine.Select(s => s.Email).Order());

        Assert.Equal(HttpStatusCode.OK, (await rep.GetAsync($"/api/companies/{a}/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rep.GetAsync($"/api/companies/{b}/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rep.GetAsync("/api/companies")).StatusCode);

        var worker = await Scenario.LoginAsync(api, "w-a@test.local");
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.GetAsync($"/api/companies/{a}/staff")).StatusCode);
    }

    [Fact]
    public async Task Factory_staff_can_view_all_companies()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var a = await Scenario.CreateCompanyAsync(admin, "Firma A");
        await Scenario.RegisterApprovedAsync(api, admin, "w@test.local", [Role.Worker], a);
        await Scenario.RegisterApprovedAsync(api, admin, "mudur@test.local", [Role.Manager]);

        var manager = await Scenario.LoginAsync(api, "mudur@test.local");
        var list = await manager.GetJsonAsync<List<CompanyDto>>("/api/companies");
        Assert.Equal(1, list.Single(c => c.Id == a).StaffCount);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/companies/{a}/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/companies", new { name = "X" })).StatusCode);
    }
}
