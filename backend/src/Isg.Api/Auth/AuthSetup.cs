using System.Security.Claims;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Auth;

public static class Policies
{
    public const string Admin = "admin";
    public const string FactoryStaff = "factory-staff";
}

public static class AuthSetup
{
    public const string CookieName = "isg.auth";

    public static IServiceCollection AddIsgAuth(this IServiceCollection services)
    {
        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromHours(10);
                o.SlidingExpiration = true;

                // SPA için yönlendirme yerine durum kodu dön.
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };

                // Her istekte hesabın hâlâ aktif olduğunu ve güvenlik damgasının eşleştiğini doğrula.
                // Şifre değişimi, rol değişimi veya askıya alma damgayı yeniler ve eski oturumları kapatır.
                o.Events.OnValidatePrincipal = async ctx =>
                {
                    var idText = ctx.Principal?.FindFirstValue(ClaimNames.UserId);
                    var stamp = ctx.Principal?.FindFirstValue(ClaimNames.Stamp);
                    if (!Guid.TryParse(idText, out var id) || stamp is null)
                    {
                        await Reject(ctx);
                        return;
                    }

                    var db = ctx.HttpContext.RequestServices.GetRequiredService<IsgDbContext>();
                    var current = await db.Users.AsNoTracking()
                        .Where(u => u.Id == id)
                        .Select(u => new { u.Status, u.SecurityStamp })
                        .FirstOrDefaultAsync();

                    if (current is null || current.Status != UserStatus.Active || current.SecurityStamp != stamp)
                        await Reject(ctx);
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Admin, p => p.RequireRole(nameof(Role.Admin)))
            .AddPolicy(Policies.FactoryStaff, p => p.RequireAssertion(c => c.User.IsFactoryStaff()));

        return services;
    }

    private static async Task Reject(CookieValidatePrincipalContext ctx)
    {
        ctx.RejectPrincipal();
        await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    public static ClaimsPrincipal BuildPrincipal(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimNames.UserId, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimNames.Stamp, user.SecurityStamp),
        };
        if (user.MustChangePassword)
            claims.Add(new Claim(ClaimNames.MustChangePassword, "true"));
        if (user.CompanyId is { } companyId)
            claims.Add(new Claim(ClaimNames.CompanyId, companyId.ToString()));
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r.Role.ToString())));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// Geçici şifreyle giriş yapan kullanıcı, şifresini değiştirene kadar yalnızca kendi bilgisini
    /// görebilir, şifre değiştirebilir ve çıkış yapabilir.
    /// </summary>
    public static IApplicationBuilder UseMustChangePasswordGate(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true
                && ctx.User.HasClaim(ClaimNames.MustChangePassword, "true")
                && ctx.Request.Path.StartsWithSegments("/api")
                && !IsAllowedDuringPasswordChange(ctx.Request.Path))
            {
                await Err.Forbidden("Devam etmek için şifrenizi değiştirmelisiniz.", "password_change_required")
                    .ExecuteAsync(ctx);
                return;
            }
            await next();
        });

    /// <summary>Kimlik uçları (giriş, kayıt, çıkış, şifre değişimi) serbest; yalnızca profil düzenleme kapalı.</summary>
    private static bool IsAllowedDuringPasswordChange(PathString path) =>
        path.StartsWithSegments("/api/auth") && !path.StartsWithSegments("/api/auth/profile");
}
