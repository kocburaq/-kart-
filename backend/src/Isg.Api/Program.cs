using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Isg.Api.Auth;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Isg.Api.Features;
using Isg.Api.Forms;
using Isg.Api.Permits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default tanımlı değil.");

builder.Services.AddDbContext<IsgDbContext>(o => o
    .UseNpgsql(connectionString)
    .UseSnakeCaseNamingConvention());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<PermitService>();
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddScoped<FileStore>();
builder.Services.AddSingleton<PermitTimeWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PermitTimeWorker>());

// İmza ve fotoğraflar JSON içinde base64 gelir (en fazla 3 × 5 MB fotoğraf + imza).
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 25 * 1024 * 1024);
builder.Services.AddIsgAuth();

// Oturum çerezlerini imzalayan anahtarlar kalıcı olmalı; aksi halde her yeniden başlatmada herkes çıkış yapar.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection()
        .SetApplicationName("isg-platform")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.AddProblemDetails();

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Bozuk JSON veya geçersiz parametre her ortamda 500 değil 400 döner.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);

// Giriş/kayıt uçlarında kaba kuvvet denemelerine karşı IP başına sınır.
var authPerMinute = builder.Configuration.GetValue("RateLimit:AuthPerMinute", 20);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear(); // Nginx aynı compose ağında çalışır
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMustChangePasswordGate();
app.UseAuthorization();

app.MapGet("/health", async (IsgDbContext db) =>
    await db.Database.CanConnectAsync()
        ? Results.Ok(new { status = "ok" })
        : Results.Problem(statusCode: 503, title: "Veritabanına bağlanılamıyor."));

app.MapAuthEndpoints();
app.MapAdminUserEndpoints();
app.MapCompanyEndpoints();
app.MapTemplateEndpoints();
app.MapPermitEndpoints();
app.MapWorkflowEndpoints();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
        await scope.ServiceProvider.GetRequiredService<IsgDbContext>().Database.MigrateAsync();

    var seed = app.Configuration.GetSection("Seed").Get<SeedOptions>() ?? new SeedOptions();
    await DbSeeder.SeedAsync(scope.ServiceProvider, seed, logger);
    await TemplateSeeder.SeedAsync(
        scope.ServiceProvider.GetRequiredService<IsgDbContext>(), scope.ServiceProvider.GetRequiredService<TimeProvider>(), logger);
}

app.Run();

public partial class Program;
