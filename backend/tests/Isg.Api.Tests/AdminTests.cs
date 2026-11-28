using System.Net;
using System.Net.Http.Json;
using Isg.Api.Domain;
using Isg.Api.Features;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Tests;

public class AdminTests(PostgresFixture pg)
{
    [Fact]
    public async Task Non_admin_cannot_use_admin_endpoints()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        await Scenario.RegisterApprovedAsync(api, admin, "isg@test.local", [Role.HseSpecialist]);
        var isg = await Scenario.LoginAsync(api, "isg@test.local");

        Assert.Equal(HttpStatusCode.Forbidden, (await isg.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await isg.PostAsync("/api/companies", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.NewClient().GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Company_and_factory_roles_cannot_be_combined()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var companyId = await Scenario.CreateCompanyAsync(admin, "Firma A");
        var anon = api.NewClient();
        await anon.PostAsync("/api/auth/register", new
        {
            email = "w@test.local", fullName = "Çalışan Bir", password = Scenario.Password, requestedRole = Role.Worker, companyId,
        });
        var id = (await admin.GetJsonAsync<List<UserListItem>>("/api/admin/users?status=Pending")).Single().Id;

        var mixed = await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles = new[] { Role.Worker, Role.Engineer }, companyId });
        Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);
        Assert.Equal("invalid_roles", await mixed.ErrorCode());

        var factoryWithCompany = await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles = new[] { Role.Engineer }, companyId });
        Assert.Equal("invalid_roles", await factoryWithCompany.ErrorCode());

        var workerNoCompany = await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles = new[] { Role.Worker } });
        Assert.Equal("invalid_roles", await workerNoCompany.ErrorCode());

        var noRoles = await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles = Array.Empty<Role>() });
        Assert.Equal(HttpStatusCode.BadRequest, noRoles.StatusCode);
    }

    [Fact]
    public async Task Factory_staff_can_hold_multiple_roles()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        await Scenario.RegisterApprovedAsync(api, admin, "cok@test.local", [Role.AreaOwner, Role.ShiftEngineer]);
        var me = await (await Scenario.LoginAsync(api, "cok@test.local")).GetJsonAsync<MeDto>("/api/auth/me");
        Assert.Equal([Role.ShiftEngineer, Role.AreaOwner], me.Roles.OrderByDescending(r => r));
    }

    [Fact]
    public async Task Reject_requires_reason_and_reason_is_shown_at_login()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var anon = api.NewClient();
        await anon.PostAsync("/api/auth/register", new
        {
            email = "r@test.local", fullName = "Red Edilen", password = Scenario.Password, requestedRole = Role.Engineer,
        });
        var id = (await admin.GetJsonAsync<List<UserListItem>>("/api/admin/users?status=Pending")).Single().Id;

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/admin/users/{id}/reject", new { reason = " " })).StatusCode);
        (await admin.PostAsync($"/api/admin/users/{id}/reject", new { reason = "Fabrika personeli değil" })).EnsureSuccessStatusCode();

        var login = await anon.LoginAsync("r@test.local", Scenario.Password);
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal("account_rejected", await login.ErrorCode());
        Assert.Contains("Fabrika personeli değil", await login.Content.ReadAsStringAsync());

        // Reddedilen hesap tekrar onaylanamaz.
        var approve = await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles = new[] { Role.Engineer } });
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
    }

    [Fact]
    public async Task Suspension_ends_active_session_immediately()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var id = await Scenario.RegisterApprovedAsync(api, admin, "s@test.local", [Role.Engineer]);
        var user = await Scenario.LoginAsync(api, "s@test.local");
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/admin/users/{id}/suspend", new { reason = "" })).StatusCode);
        (await admin.PostAsync($"/api/admin/users/{id}/suspend", new { reason = "Görev değişikliği" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/auth/me")).StatusCode);
        var relogin = await api.NewClient().LoginAsync("s@test.local", Scenario.Password);
        Assert.Equal("account_suspended", await relogin.ErrorCode());

        (await admin.PostAsync($"/api/admin/users/{id}/reactivate")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await api.NewClient().LoginAsync("s@test.local", Scenario.Password)).StatusCode);
    }

    [Fact]
    public async Task Role_change_requires_new_login()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var id = await Scenario.RegisterApprovedAsync(api, admin, "rol@test.local", [Role.Engineer]);
        var user = await Scenario.LoginAsync(api, "rol@test.local");

        (await admin.PutAsync($"/api/admin/users/{id}/roles", new { roles = new[] { Role.Engineer, Role.HseSpecialist } }))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/auth/me")).StatusCode);
        var me = await (await Scenario.LoginAsync(api, "rol@test.local")).GetJsonAsync<MeDto>("/api/auth/me");
        Assert.Contains(Role.HseSpecialist, me.Roles);
    }

    [Fact]
    public async Task Last_active_admin_is_protected()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var me = await admin.GetJsonAsync<MeDto>("/api/auth/me");

        var removeOwn = await admin.PutAsync($"/api/admin/users/{me.Id}/roles", new { roles = new[] { Role.Manager } });
        Assert.Equal(HttpStatusCode.Conflict, removeOwn.StatusCode);
        Assert.Equal("last_admin", await removeOwn.ErrorCode());

        var selfSuspend = await admin.PostAsync($"/api/admin/users/{me.Id}/suspend", new { reason = "deneme" });
        Assert.Equal(HttpStatusCode.Conflict, selfSuspend.StatusCode);

        // İkinci admin varken ilk adminin yetkisi kaldırılabilir.
        await Scenario.RegisterApprovedAsync(api, admin, "admin2@test.local", [Role.Manager, Role.Admin]);
        var ok = await admin.PutAsync($"/api/admin/users/{me.Id}/roles", new { roles = new[] { Role.Manager } });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        // Şimdi tek admin olan ikinci admin de korunur.
        var admin2 = await Scenario.LoginAsync(api, "admin2@test.local");
        var admin2Me = await admin2.GetJsonAsync<MeDto>("/api/auth/me");
        var last = await admin2.PutAsync($"/api/admin/users/{admin2Me.Id}/roles", new { roles = new[] { Role.Manager } });
        Assert.Equal("last_admin", await last.ErrorCode());
    }

    [Fact]
    public async Task Reset_password_issues_temporary_password_that_must_be_changed()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var id = await Scenario.RegisterApprovedAsync(api, admin, "unut@test.local", [Role.Engineer]);
        var oldSession = await Scenario.LoginAsync(api, "unut@test.local");

        var temp = await admin.PostJsonAsync<TemporaryPasswordResponse>($"/api/admin/users/{id}/reset-password");
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/auth/me")).StatusCode);

        var c = api.NewClient();
        var me = await (await c.LoginAsync("unut@test.local", temp.TemporaryPassword)).Content.ReadFromJsonAsync<MeDto>(Client.Json);
        Assert.True(me!.MustChangePassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/companies")).StatusCode);
    }

    [Fact]
    public async Task Admin_created_account_starts_with_temporary_password()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var created = await admin.PostJsonAsync<TemporaryPasswordResponse>("/api/admin/users", new
        {
            email = "yeni@test.local", fullName = "Yeni Mühendis", roles = new[] { Role.PermitAuthority },
        });

        var login = await api.NewClient().LoginAsync("yeni@test.local", created.TemporaryPassword);
        var me = await login.Content.ReadFromJsonAsync<MeDto>(Client.Json);
        Assert.True(me!.MustChangePassword);
        Assert.Equal([Role.PermitAuthority], me.Roles);
    }

    [Fact]
    public async Task Admin_actions_are_written_to_audit_log_which_cannot_be_altered()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var id = await Scenario.RegisterApprovedAsync(api, admin, "a@test.local", [Role.Engineer]);
        await admin.PostAsync($"/api/admin/users/{id}/suspend", new { reason = "Denetim" });

        var actions = await api.WithDbAsync(db => db.AuditEntries.Where(a => a.EntityId == id.ToString())
            .OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());
        Assert.Equal(["user.registered", "user.approved", "user.suspended"], actions);

        // Ayrıntılar okunabilir olmalı: roller sayı değil ad olarak yazılır.
        var approved = await api.WithDbAsync(db => db.AuditEntries
            .Where(a => a.EntityId == id.ToString() && a.Action == "user.approved").Select(a => a.Details).SingleAsync());
        Assert.Contains("\"Engineer\"", approved);

        // Uygulama katmanı engeli
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.WithDbAsync(async db =>
        {
            var entry = await db.AuditEntries.FirstAsync();
            entry.Action = "değiştirildi";
            return await db.SaveChangesAsync();
        }));

        // Veritabanı tetikleyici engeli
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM audit_log")));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE audit_log SET action = 'x'")));
    }
}
