using Isg.Api.Auth;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Features;

public static class AuthEndpoints
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapGet("/companies", ListActiveCompanies).AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/register", Register).AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/login", Login).AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/logout", (Delegate)Logout).RequireAuthorization();
        g.MapGet("/me", Me).RequireAuthorization();
        g.MapPost("/change-password", ChangePassword).RequireAuthorization();
        g.MapPut("/profile", UpdateProfile).RequireAuthorization();
    }

    /// <summary>Kayıt ekranındaki firma seçimi için yalnızca aktif firmaların adları.</summary>
    private static async Task<IResult> ListActiveCompanies(IsgDbContext db) =>
        Results.Ok(await db.Companies.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CompanyRef(c.Id, c.Name))
            .ToListAsync());

    private static async Task<IResult> Register(
        RegisterRequest req, IsgDbContext db, IPasswordHasher<User> hasher, AuditLog audit, TimeProvider clock)
    {
        if (!Text.LooksLikeEmail(req.Email)) return Err.Bad("Geçerli bir e-posta adresi girin.");
        var fullName = Text.Clean(req.FullName);
        if (fullName is null || fullName.Length < 3) return Err.Bad("Ad soyad girin.");
        if (Passwords.Validate(req.Password) is { } pwError) return Err.Bad(pwError);
        if (req.RequestedRole is not { } role || !RoleRules.Requestable.Contains(role))
            return Err.Bad("Geçerli bir rol seçin.");

        Guid? companyId = null;
        if (RoleRules.CompanyBound.Contains(role))
        {
            if (req.CompanyId is not { } cid || !await db.Companies.AnyAsync(c => c.Id == cid && c.IsActive))
                return Err.Bad("Firma yetkilisi ve çalışan kayıtlarında aktif bir firma seçilmelidir.");
            companyId = cid;
        }

        var email = Text.NormalizeEmail(req.Email!);
        if (await db.Users.AnyAsync(u => u.Email == email))
            return Err.Conflict("Bu e-posta adresiyle bir hesap zaten var.", "email_taken");

        var user = new User
        {
            Email = email,
            FullName = fullName,
            Phone = Text.Clean(req.Phone),
            Status = UserStatus.Pending,
            RequestedRole = role,
            RequestedCompanyId = companyId,
            CreatedAt = clock.GetUtcNow(),
        };
        user.PasswordHash = hasher.HashPassword(user, req.Password!);
        db.Users.Add(user);
        audit.Add(user.Id, "user.registered", "user", user.Id, new { role, companyId });
        await db.SaveChangesAsync();

        return Results.Accepted(value: new { message = "Kaydınız alındı. Hesabınız admin onayından sonra açılacaktır." });
    }

    private static async Task<IResult> Login(
        LoginRequest req, HttpContext http, IsgDbContext db, IPasswordHasher<User> hasher, AuditLog audit, TimeProvider clock)
    {
        const string generic = "E-posta veya şifre hatalı.";
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrEmpty(req.Password))
            return Err.Unauthorized(generic, "invalid_credentials");

        var email = Text.NormalizeEmail(req.Email);
        var user = await db.Users.Include(u => u.Roles).Include(u => u.Company).FirstOrDefaultAsync(u => u.Email == email);
        var now = clock.GetUtcNow();

        if (user is null)
        {
            // Kullanıcının var olup olmadığını süre farkından sızdırmamak için yine de hash doğrula.
            hasher.VerifyHashedPassword(new User { Email = "", FullName = "" }, DummyHash.Value, req.Password);
            return Err.Unauthorized(generic, "invalid_credentials");
        }

        if (user.LockoutUntil is { } until && until > now)
            return Err.Problem(423, "Çok sayıda hatalı deneme. Hesap geçici olarak kilitlendi, daha sonra tekrar deneyin.", "locked_out");

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= MaxFailedLogins)
            {
                user.LockoutUntil = now + LockoutDuration;
                user.FailedLoginCount = 0;
                audit.Add(null, "user.locked_out", "user", user.Id);
            }
            await db.SaveChangesAsync();
            return Err.Unauthorized(generic, "invalid_credentials");
        }

        // Şifre doğru; durum kontrolü ancak bundan sonra açıklanır.
        switch (user.Status)
        {
            case UserStatus.Pending:
                return Err.Forbidden("Hesabınız henüz admin tarafından onaylanmadı.", "account_pending");
            case UserStatus.Rejected:
                return Err.Forbidden("Kayıt talebiniz reddedildi." + Reason(user), "account_rejected");
            case UserStatus.Suspended:
                return Err.Forbidden("Hesabınız askıya alındı." + Reason(user), "account_suspended");
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, req.Password);
        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        user.LastLoginAt = now;
        audit.Add(user.Id, "user.login", "user", user.Id);
        await db.SaveChangesAsync();

        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthSetup.BuildPrincipal(user));
        return Results.Ok(MeDto.From(user));
    }

    private static string Reason(User u) => u.StatusReason is { Length: > 0 } r ? $" Gerekçe: {r}" : "";

    private static async Task<IResult> Logout(HttpContext http)
    {
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext http, IsgDbContext db)
    {
        var id = http.User.UserId();
        var user = await db.Users.AsNoTracking().Include(u => u.Roles).Include(u => u.Company).FirstOrDefaultAsync(u => u.Id == id);
        return user is null ? Err.NotFound() : Results.Ok(MeDto.From(user));
    }

    private static async Task<IResult> ChangePassword(
        ChangePasswordRequest req, HttpContext http, IsgDbContext db, IPasswordHasher<User> hasher, AuditLog audit)
    {
        var id = http.User.UserId();
        var user = await db.Users.Include(u => u.Roles).Include(u => u.Company).FirstAsync(u => u.Id == id);

        if (string.IsNullOrEmpty(req.CurrentPassword)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword) == PasswordVerificationResult.Failed)
            return Err.Bad("Mevcut şifre hatalı.", "wrong_password");
        if (Passwords.Validate(req.NewPassword) is { } pwError) return Err.Bad(pwError);
        if (req.NewPassword == req.CurrentPassword) return Err.Bad("Yeni şifre mevcut şifreyle aynı olamaz.");

        user.PasswordHash = hasher.HashPassword(user, req.NewPassword!);
        user.MustChangePassword = false;
        user.RotateSecurityStamp(); // diğer cihazlardaki oturumlar kapanır
        audit.Add(user.Id, "user.password_changed", "user", user.Id);
        await db.SaveChangesAsync();

        // Bu cihazdaki oturumu yeni damga ile sürdür.
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthSetup.BuildPrincipal(user));
        return Results.Ok(MeDto.From(user));
    }

    private static async Task<IResult> UpdateProfile(UpdateProfileRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var fullName = Text.Clean(req.FullName);
        if (fullName is null || fullName.Length < 3) return Err.Bad("Ad soyad girin.");

        var id = http.User.UserId();
        var user = await db.Users.Include(u => u.Roles).Include(u => u.Company).FirstAsync(u => u.Id == id);
        user.FullName = fullName;
        user.Phone = Text.Clean(req.Phone);
        audit.Add(id, "user.profile_updated", "user", id);
        await db.SaveChangesAsync();
        return Results.Ok(MeDto.From(user));
    }

    private static class DummyHash
    {
        public static readonly string Value =
            new PasswordHasher<User>().HashPassword(new User { Email = "", FullName = "" }, Guid.NewGuid().ToString());
    }
}
