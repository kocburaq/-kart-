using System.Net;
using System.Net.Http.Json;
using Isg.Api.Domain;
using Isg.Api.Features;

namespace Isg.Api.Tests;

public class AuthTests(PostgresFixture pg)
{
    [Fact]
    public async Task Health_reports_ok()
    {
        await using var api = new TestApi(pg);
        var res = await api.NewClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Seeded_admin_must_change_password_before_using_api()
    {
        await using var api = new TestApi(pg);
        var c = api.NewClient();

        var login = await c.LoginAsync(TestApi.AdminEmail, TestApi.AdminSeedPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var me = await login.Content.ReadFromJsonAsync<MeDto>(Client.Json);
        Assert.True(me!.MustChangePassword);
        Assert.Contains(Role.Admin, me.Roles);

        var blocked = await c.GetAsync("/api/admin/users");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("password_change_required", await blocked.ErrorCode());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsync("/api/auth/profile", new { fullName = "Başka Ad" })).StatusCode);

        // Aynı tarayıcıda yeniden giriş denemesi kapıya takılmamalı.
        Assert.Equal(HttpStatusCode.OK, (await c.LoginAsync(TestApi.AdminEmail, TestApi.AdminSeedPassword)).StatusCode);

        var change = await c.PostAsync("/api/auth/change-password",
            new { currentPassword = TestApi.AdminSeedPassword, newPassword = TestApi.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Registered_user_cannot_log_in_until_admin_approves()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var companyId = await Scenario.CreateCompanyAsync(admin, "Firma A");

        var anon = api.NewClient();
        var reg = await anon.PostAsync("/api/auth/register", new
        {
            email = "Calisan@Test.Local", fullName = "Ali Veli", password = Scenario.Password,
            requestedRole = Role.Worker, companyId,
        });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        var pending = await anon.LoginAsync("calisan@test.local", Scenario.Password);
        Assert.Equal(HttpStatusCode.Forbidden, pending.StatusCode);
        Assert.Equal("account_pending", await pending.ErrorCode());

        var users = await admin.GetJsonAsync<List<UserListItem>>("/api/admin/users?status=Pending");
        var u = users.Single(x => x.Email == "calisan@test.local");
        Assert.Equal(Role.Worker, u.RequestedRole);
        Assert.Equal(companyId, u.RequestedCompany!.Id);

        (await admin.PostAsync($"/api/admin/users/{u.Id}/approve", new { roles = new[] { Role.Worker }, companyId }))
            .EnsureSuccessStatusCode();

        var ok = await anon.LoginAsync("calisan@test.local", Scenario.Password);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var me = await ok.Content.ReadFromJsonAsync<MeDto>(Client.Json);
        Assert.Equal(["Worker"], me!.Roles.Select(r => r.ToString()));
        Assert.Equal(companyId, me.Company!.Id);
    }

    [Theory]
    [InlineData("gecersiz", "Ali Veli", Scenario.Password, "Engineer", false)] // e-posta
    [InlineData("a@b.local", "Ali Veli", "kisa1", "Engineer", false)] // zayıf şifre
    [InlineData("a@b.local", "Ali Veli", "sadeceharfler", "Engineer", false)] // rakam yok
    [InlineData("a@b.local", "Ali Veli", Scenario.Password, "Admin", false)] // admin talep edilemez
    [InlineData("a@b.local", "Ali Veli", Scenario.Password, "Worker", false)] // firma zorunlu
    public async Task Register_rejects_invalid_input(string email, string name, string password, string role, bool withCompany)
    {
        await using var api = new TestApi(pg);
        var res = await api.NewClient().PostAsync("/api/auth/register", new
        {
            email, fullName = name, password, requestedRole = role, companyId = withCompany ? Guid.NewGuid() : (Guid?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_is_a_bad_request_not_a_server_error()
    {
        await using var api = new TestApi(pg);
        var c = api.NewClient();
        var bytes = new byte[] { (byte)'{', (byte)'"', (byte)'a', (byte)'"', (byte)':', (byte)'"', 0xD6, (byte)'"', (byte)'}' };
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var res = await c.Http.PostAsync("/api/auth/register", content);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var badEnum = await c.PostAsync("/api/auth/register", new { email = "a@b.local", requestedRole = "Patron" });
        Assert.Equal(HttpStatusCode.BadRequest, badEnum.StatusCode);
    }

    [Fact]
    public async Task Register_rejects_duplicate_email_case_insensitively()
    {
        await using var api = new TestApi(pg);
        var c = api.NewClient();
        var body = new { email = "kisi@test.local", fullName = "Ayşe Kaya", password = Scenario.Password, requestedRole = Role.Engineer };
        Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsync("/api/auth/register", body)).StatusCode);

        var dup = await c.PostAsync("/api/auth/register", body with { email = "KISI@test.local" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_return_same_error()
    {
        await using var api = new TestApi(pg);
        var c = api.NewClient();
        var wrong = await c.LoginAsync(TestApi.AdminEmail, "YanlisSifre123");
        var unknown = await c.LoginAsync("yok@test.local", "YanlisSifre123");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(await wrong.ErrorTitle(), await unknown.ErrorTitle());
    }

    [Fact]
    public async Task Account_locks_after_repeated_failures_even_for_correct_password()
    {
        await using var api = new TestApi(pg);
        var c = api.NewClient();
        for (var i = 0; i < AuthEndpoints.MaxFailedLogins; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.LoginAsync(TestApi.AdminEmail, "YanlisSifre123")).StatusCode);

        var locked = await c.LoginAsync(TestApi.AdminEmail, TestApi.AdminSeedPassword);
        Assert.Equal((HttpStatusCode)423, locked.StatusCode);
        Assert.Equal("locked_out", await locked.ErrorCode());
    }

    [Fact]
    public async Task Password_change_ends_sessions_on_other_devices()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        await Scenario.RegisterApprovedAsync(api, admin, "muh@test.local", [Role.Engineer]);

        var phone = await Scenario.LoginAsync(api, "muh@test.local");
        var pc = await Scenario.LoginAsync(api, "muh@test.local");
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/auth/me")).StatusCode);

        (await pc.PostAsync("/api/auth/change-password", new { currentPassword = Scenario.Password, newPassword = "YeniSifre98765" }))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pc.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.NewClient().LoginAsync("muh@test.local", Scenario.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.NewClient().LoginAsync("muh@test.local", "YeniSifre98765")).StatusCode);
    }

    [Fact]
    public async Task Change_password_requires_correct_current_password()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var res = await admin.PostAsync("/api/auth/change-password", new { currentPassword = "Yanlis123456", newPassword = "BaskaSifre12345" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("wrong_password", await res.ErrorCode());
    }

    [Fact]
    public async Task Logout_clears_session()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync("/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task User_can_update_own_profile()
    {
        await using var api = new TestApi(pg);
        var admin = await api.AdminAsync();
        var res = await admin.PutAsync("/api/auth/profile", new { fullName = "Yeni Ad Soyad", phone = "0555 000 00 00" });
        var me = await res.Content.ReadFromJsonAsync<MeDto>(Client.Json);
        Assert.Equal("Yeni Ad Soyad", me!.FullName);
        Assert.Equal("0555 000 00 00", me.Phone);
    }
}
