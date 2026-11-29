using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Isg.Api.Tests.PostgresFixture))]

namespace Isg.Api.Tests;

/// <summary>
/// Tüm testler için tek bir PostgreSQL 17 sunucusu; her test kendi veritabanını alır.
/// <c>ISG_TEST_CONNECTION</c> tanımlıysa o sunucu kullanılır (docker compose içindeki testler),
/// değilse Testcontainers ile geçici bir konteyner açılır.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly string? _external = Environment.GetEnvironmentVariable("ISG_TEST_CONNECTION");
    private readonly PostgreSqlContainer? _container;

    public PostgresFixture()
    {
        if (string.IsNullOrEmpty(_external))
            _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    }

    public string ConnectionStringFor(string database) =>
        new Npgsql.NpgsqlConnectionStringBuilder(_external ?? _container!.GetConnectionString()) { Database = database }.ToString();

    public ValueTask InitializeAsync() => _container is null ? ValueTask.CompletedTask : new(_container.StartAsync());
    public ValueTask DisposeAsync() => _container?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>Her örnek boş bir veritabanı ve tohumlanmış bir admin ile ayağa kalkan API.</summary>
public sealed class TestApi : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@test.local";
    public const string AdminSeedPassword = "IlkSifre12345";
    public const string AdminPassword = "AdminYeni12345";

    private readonly string _connectionString;
    private readonly string _filesRoot = Path.Combine(Path.GetTempPath(), "isg-test-files", Guid.NewGuid().ToString("N"));

    /// <summary>Verilirse uygulamanın saati bu sahte saattir; testler zamanı ileri alarak süre kurallarını dener.</summary>
    public FakeTimeProvider? Time { get; }

    public TestApi(PostgresFixture pg, FakeTimeProvider? time = null)
    {
        _connectionString = pg.ConnectionStringFor("isg_" + Guid.NewGuid().ToString("N"));
        Time = time;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
        builder.UseSetting("Seed:AdminEmail", AdminEmail);
        builder.UseSetting("Seed:AdminPassword", AdminSeedPassword);
        builder.UseSetting("Seed:DemoCompanies", "false");
        builder.UseSetting("RateLimit:AuthPerMinute", "10000");
        builder.UseSetting("Workflow:RefreshSeconds", "0");
        builder.UseSetting("Files:Root", _filesRoot);
        if (Time is not null)
            builder.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(Time));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(_filesRoot, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    public Client NewClient() => new(CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true }));

    /// <summary>Şifresini değiştirmiş, kullanıma hazır admin oturumu.</summary>
    public async Task<Client> AdminAsync()
    {
        var c = NewClient();
        var login = await c.PostAsync("/api/auth/login", new { email = AdminEmail, password = AdminSeedPassword });
        if (login.StatusCode != HttpStatusCode.OK)
        {
            // İlk şifre zaten değiştirilmiş olabilir.
            login = await c.PostAsync("/api/auth/login", new { email = AdminEmail, password = AdminPassword });
            login.EnsureSuccessStatusCode();
            return c;
        }
        (await c.PostAsync("/api/auth/change-password", new { currentPassword = AdminSeedPassword, newPassword = AdminPassword }))
            .EnsureSuccessStatusCode();
        return c;
    }

    public async Task<T> WithDbAsync<T>(Func<IsgDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IsgDbContext>());
    }
}

public sealed class Client(HttpClient http)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public HttpClient Http { get; } = http;

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);
    public Task<HttpResponseMessage> PostAsync(string url, object? body = null) => Http.PostAsJsonAsync(url, body ?? new { }, Json);
    public Task<HttpResponseMessage> PutAsync(string url, object body) => Http.PutAsJsonAsync(url, body, Json);

    public async Task<T> GetJsonAsync<T>(string url)
    {
        var res = await Http.GetAsync(url);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task<T> PostJsonAsync<T>(string url, object? body = null)
    {
        var res = await PostAsync(url, body);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        await PostAsync("/api/auth/login", new { email, password });
}

public static class Http
{
    // Gövde metin olarak (tamponlanmış) okunur; böylece aynı yanıttan hem kod hem başlık alınabilir.
    private static async Task<JsonElement> Problem(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

    public static async Task<string?> ErrorCode(this HttpResponseMessage res) =>
        (await Problem(res)).TryGetProperty("code", out var code) ? code.GetString() : null;

    public static async Task<string?> ErrorTitle(this HttpResponseMessage res) =>
        (await Problem(res)).TryGetProperty("title", out var t) ? t.GetString() : null;
}

/// <summary>Senaryo kurulumunu kısaltan yardımcılar.</summary>
public static class Scenario
{
    public const string Password = "Calisan12345";

    public static async Task<Guid> CreateCompanyAsync(Client admin, string name)
    {
        var c = await admin.PostJsonAsync<CompanyDto>("/api/companies", new { name });
        return c.Id;
    }

    /// <summary>Kayıt olur ve admin onaylar; kullanıcının kimliğini döner.</summary>
    public static async Task<Guid> RegisterApprovedAsync(TestApi api, Client admin, string email, Role[] roles, Guid? companyId = null)
    {
        var anon = api.NewClient();
        var reg = await anon.PostAsync("/api/auth/register", new
        {
            email,
            fullName = "Test Kişi " + email,
            password = Password,
            requestedRole = roles[0],
            companyId,
        });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        var users = await admin.GetJsonAsync<List<UserListItem>>("/api/admin/users?status=Pending");
        var id = users.Single(u => u.Email == email).Id;
        (await admin.PostAsync($"/api/admin/users/{id}/approve", new { roles, companyId })).EnsureSuccessStatusCode();
        return id;
    }

    public static async Task<Client> LoginAsync(TestApi api, string email, string password = Password)
    {
        var c = api.NewClient();
        (await c.LoginAsync(email, password)).EnsureSuccessStatusCode();
        return c;
    }
}
